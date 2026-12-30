# Shared per-user Harbor recovery helpers. No administrator rights, no network access.
# Dot-source this file from install.ps1, uninstall.ps1 or restore-harbor.ps1.

$script:HarborTaskbarBackupPath = Join-Path $env:APPDATA "Harbor\taskbar-backup.json"
$script:HarborTaskbarAppliedMarkerPath = Join-Path $env:APPDATA "Harbor\taskbar-applied.marker"
$script:HarborAppearanceBackupPath = Join-Path $env:APPDATA "Harbor\appearance-backup.json"
$script:HarborDesktopIconsBackupPath = Join-Path $env:APPDATA "Harbor\desktop-icons-backup.json"

function Ensure-HarborRecoveryType {
    if ("HarborTaskbarRecovery" -as [type]) {
        return
    }

    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class HarborTaskbarRecovery
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string windowName);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    public static bool IsTaskbarHidden()
    {
        var primary = FindWindow("Shell_TrayWnd", null);
        return primary != IntPtr.Zero && !IsWindowVisible(primary);
    }

    public static bool IsTaskbarVisible()
    {
        var primary = FindWindow("Shell_TrayWnd", null);
        return primary != IntPtr.Zero && IsWindowVisible(primary);
    }

    public static void Apply(bool autoHide)
    {
        var data = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), lParam = new IntPtr(autoHide ? 1 : 2) };
        SHAppBarMessage(0x000A, ref data);
        EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
        {
            var name = new StringBuilder(64);
            GetClassName(hwnd, name, name.Capacity);
            var value = name.ToString();
            if (value == "Shell_TrayWnd" || value == "Shell_SecondaryTrayWnd")
            {
                ShowWindow(hwnd, 4);
            }
            return true;
        }, IntPtr.Zero);
    }

    public static void BroadcastThemeChange()
    {
        IntPtr result;
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "ImmersiveColorSet", 0x0002, 1000, out result);
    }
}
"@
}

function Get-HarborCorruptArchivePath {
    param([string]$Path)

    $stamp = [DateTime]::UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", [System.Globalization.CultureInfo]::InvariantCulture)
    $candidate = "$Path.corrupt-$stamp"
    $suffix = 1
    while (Test-Path -LiteralPath $candidate) {
        $candidate = "$Path.corrupt-$stamp-$suffix"
        $suffix++
    }
    return $candidate
}

function Preserve-HarborCorruptFile {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $true
    }

    $archive = Get-HarborCorruptArchivePath -Path $Path
    try {
        Move-Item -LiteralPath $Path -Destination $archive -ErrorAction Stop
        Write-Warning "Preserved an unreadable backup as $(Split-Path -Leaf $archive)."
        return $true
    }
    catch {
        Write-Warning "Could not preserve unreadable backup $Path. $($_.Exception.Message)"
        return $false
    }
}

function Test-HarborTaskbarHidden {
    try {
        Ensure-HarborRecoveryType
        return [HarborTaskbarRecovery]::IsTaskbarHidden()
    }
    catch {
        Write-Warning "Could not check whether the Windows taskbar is hidden. $($_.Exception.Message)"
        return $false
    }
}

function Test-HarborTaskbarPendingFiles {
    $backupPath = $script:HarborTaskbarBackupPath
    return (Test-Path -LiteralPath $backupPath -PathType Leaf) -or
        (Test-Path -LiteralPath ($backupPath + ".tmp") -PathType Leaf) -or
        (Test-Path -LiteralPath $script:HarborTaskbarAppliedMarkerPath -PathType Leaf)
}

function Test-HarborRecoveryPending {
    if (Test-HarborTaskbarPendingFiles) {
        return $true
    }

    $appearancePath = $script:HarborAppearanceBackupPath
    if ((Test-Path -LiteralPath $appearancePath -PathType Leaf) -or
        (Test-Path -LiteralPath ($appearancePath + ".tmp") -PathType Leaf)) {
        return $true
    }

    return (Test-HarborTaskbarHidden)
}

function Read-HarborTaskbarBackupFile {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $null
    }

    try {
        $backup = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
        if ($null -eq $backup) {
            return $null
        }

        $names = @($backup.PSObject.Properties.Name)
        foreach ($name in @("hadLocation", "location", "stuckRects", "autoHide", "edge")) {
            if ($names -notcontains $name) {
                return $null
            }
        }

        if (-not ($backup.hadLocation -is [bool]) -or -not ($backup.autoHide -is [bool])) {
            return $null
        }

        $location = [int]$backup.location
        $edge = [int]$backup.edge
        $autoHide = [bool]$backup.autoHide
        if ($location -lt 0 -or $location -gt 3 -or $edge -lt 0 -or $edge -gt 3) {
            return $null
        }

        $bytes = $null
        if ($null -ne $backup.stuckRects -and [string]$backup.stuckRects -ne "") {
            $bytes = [Convert]::FromBase64String([string]$backup.stuckRects)
            if ($bytes.Length -le 12) {
                return $null
            }

            if ([int]$bytes[12] -ne $edge) {
                return $null
            }

            if (([int]$bytes[8] -eq 3) -ne $autoHide) {
                return $null
            }
        }
        elseif ($autoHide -or $edge -ne 3) {
            return $null
        }

        return @{
            HadLocation = [bool]$backup.hadLocation
            Location = $location
            StuckRects = $bytes
            AutoHide = $autoHide
            Edge = $edge
        }
    }
    catch {
        return $null
    }
}

function Restore-HarborTaskbarBackup {
    $backupPath = $script:HarborTaskbarBackupPath
    $tempPath = $backupPath + ".tmp"
    $markerPath = $script:HarborTaskbarAppliedMarkerPath
    $hadMain = Test-Path -LiteralPath $backupPath -PathType Leaf
    $hadTemp = Test-Path -LiteralPath $tempPath -PathType Leaf
    $hadMarker = Test-Path -LiteralPath $markerPath -PathType Leaf

    $backup = Read-HarborTaskbarBackupFile -Path $backupPath
    $mainUsable = $null -ne $backup
    if (-not $mainUsable -and $hadTemp) {
        $backup = Read-HarborTaskbarBackupFile -Path $tempPath
    }

    try {
        Ensure-HarborRecoveryType

        if ($null -ne $backup) {
            if ($null -ne $backup.StuckRects) {
                Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3" -Name "Settings" -Value $backup.StuckRects -Type Binary
            }

            $advanced = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
            if ($backup.HadLocation) {
                Set-ItemProperty -Path $advanced -Name "TaskbarLocation" -Value $backup.Location -Type DWord
            }
            else {
                Remove-ItemProperty -Path $advanced -Name "TaskbarLocation" -ErrorAction SilentlyContinue
            }

            [HarborTaskbarRecovery]::Apply($backup.AutoHide)
            if (-not [HarborTaskbarRecovery]::IsTaskbarVisible()) {
                Write-Warning "The Windows taskbar window was not available to show; keeping Harbor's backup for a later recovery attempt."
                return
            }
            if (-not $mainUsable -and $hadMain) {
                if (-not (Preserve-HarborCorruptFile -Path $backupPath)) {
                    Write-Warning "Could not archive the damaged taskbar backup; keeping the recovery files for a later retry."
                    return
                }
            }
            Remove-Item -LiteralPath $backupPath -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $markerPath -Force -ErrorAction SilentlyContinue
            Write-Host "Restored the Windows taskbar from Harbor's backup."
            return
        }

        # No usable backup. Only reset to a safe default when there is evidence Harbor left the
        # taskbar modified (hidden window, damaged/partial backup, or Harbor's applied-state
        # marker), so running this on a clean system never changes a user's own taskbar
        # preference. Registry auto-hide values alone are not evidence: a user without Harbor can
        # have the same bottom auto-hide setup.
        $taskbarHidden = [HarborTaskbarRecovery]::IsTaskbarHidden()
        if (-not ($hadMain -or $hadTemp -or $hadMarker -or $taskbarHidden)) {
            return
        }

        $stuckKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3"
        if (Test-Path -LiteralPath $stuckKey) {
            $settings = (Get-ItemProperty -Path $stuckKey -Name "Settings" -ErrorAction SilentlyContinue).Settings
            if ($null -ne $settings -and $settings.Length -gt 12) {
                $bytes = [byte[]]$settings.Clone()
                $bytes[8] = 2
                $bytes[12] = 3
                Set-ItemProperty -Path $stuckKey -Name "Settings" -Value $bytes -Type Binary
            }
        }

        $advanced = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
        if (Test-Path -LiteralPath $advanced) {
            $existingLocation = (Get-ItemProperty -Path $advanced -Name "TaskbarLocation" -ErrorAction SilentlyContinue).TaskbarLocation
            if ($null -ne $existingLocation) {
                Set-ItemProperty -Path $advanced -Name "TaskbarLocation" -Value 3 -Type DWord
            }
        }

        [HarborTaskbarRecovery]::Apply($false)
        if (-not [HarborTaskbarRecovery]::IsTaskbarVisible()) {
            Write-Warning "The Windows taskbar window was not available to show; keeping the recovery files for a later attempt."
            return
        }
        if ($hadMain) {
            if (-not (Preserve-HarborCorruptFile -Path $backupPath)) {
                Write-Warning "Could not archive the damaged taskbar backup; keeping the recovery files for a later retry."
                return
            }
        }
        if ($hadTemp) {
            Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
        }
        Remove-Item -LiteralPath $markerPath -Force -ErrorAction SilentlyContinue
        Write-Warning "Harbor's taskbar backup was missing or unreadable; restored a safe default taskbar (bottom edge, auto-hide off)."
    }
    catch {
        Write-Warning "Could not restore the taskbar from $backupPath. Run 'Harbor.exe --restore-taskbar' or restart Explorer/sign out to recover. $($_.Exception.Message)"
    }
}

function Restore-HarborAppearanceBackup {
    $backupPath = $script:HarborAppearanceBackupPath
    $tempPath = $backupPath + ".tmp"
    $hadMain = Test-Path -LiteralPath $backupPath -PathType Leaf
    $hadTemp = Test-Path -LiteralPath $tempPath -PathType Leaf
    if (-not ($hadMain -or $hadTemp)) {
        return
    }

    $backup = $null
    $backupFromMain = $false
    foreach ($candidate in @($backupPath, $tempPath)) {
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            continue
        }

        try {
            $parsed = Get-Content -LiteralPath $candidate -Raw | ConvertFrom-Json
            if ($null -eq $parsed -or [int]$parsed.version -ne 1) {
                continue
            }

            if ($null -eq $parsed.appliedApps -or $null -eq $parsed.appliedSystem) {
                continue
            }

            $appliedApps = [int]$parsed.appliedApps
            $appliedSystem = [int]$parsed.appliedSystem
            if (($appliedApps -ne 0 -and $appliedApps -ne 1) -or ($appliedSystem -ne 0 -and $appliedSystem -ne 1)) {
                continue
            }

            if (-not ($parsed.hadApps -is [bool]) -or -not ($parsed.hadSystem -is [bool])) {
                continue
            }

            if ($parsed.hadApps -and ([int]$parsed.apps -ne 0 -and [int]$parsed.apps -ne 1)) {
                continue
            }

            if ($parsed.hadSystem -and ([int]$parsed.system -ne 0 -and [int]$parsed.system -ne 1)) {
                continue
            }

            $backup = $parsed
            $backupFromMain = ($candidate -eq $backupPath)
            break
        }
        catch {
        }
    }

    if ($null -eq $backup) {
        if ($hadMain) {
            if (-not (Preserve-HarborCorruptFile -Path $backupPath)) {
                Write-Warning "Harbor's appearance backup was unreadable and could not be archived; keeping the recovery files."
                return
            }
        }
        if ($hadTemp) {
            Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
        }
        Write-Warning "Harbor's appearance backup was unreadable and was not applied."
        return
    }

    try {
        Ensure-HarborRecoveryType
        $key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
        $changed = $false
        if (Test-Path -LiteralPath $key) {
            $specs = @(
                @{ Name = "AppsUseLightTheme"; Had = [bool]$backup.hadApps; Value = [int]$backup.apps; Applied = [int]$backup.appliedApps },
                @{ Name = "SystemUsesLightTheme"; Had = [bool]$backup.hadSystem; Value = [int]$backup.system; Applied = [int]$backup.appliedSystem }
            )

            foreach ($spec in $specs) {
                $properties = Get-ItemProperty -Path $key -Name $spec.Name -ErrorAction SilentlyContinue
                if ($null -eq $properties) {
                    continue
                }

                $current = $properties.($spec.Name)
                if ($null -eq $current -or [int]$current -ne $spec.Applied) {
                    continue
                }

                if ($spec.Had) {
                    Set-ItemProperty -Path $key -Name $spec.Name -Value $spec.Value -Type DWord
                }
                else {
                    Remove-ItemProperty -Path $key -Name $spec.Name -ErrorAction SilentlyContinue
                }

                $changed = $true
            }
        }

        if ($changed) {
            [HarborTaskbarRecovery]::BroadcastThemeChange()
            Write-Host "Restored the Windows appearance from Harbor's backup."
        }

        if (-not $backupFromMain -and $hadMain) {
            if (-not (Preserve-HarborCorruptFile -Path $backupPath)) {
                Write-Warning "Could not archive the damaged appearance backup; keeping the recovery files for a later retry."
                return
            }
        }
        Remove-Item -LiteralPath $backupPath -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
    }
    catch {
        Write-Warning "Could not restore the Windows appearance from $backupPath. $($_.Exception.Message)"
    }
}

function Get-HarborSessionProcesses {
    $sessionId = (Get-Process -Id $PID).SessionId
    return @(Get-Process -Name "Harbor" -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $sessionId })
}

function Stop-HarborSafely {
    $running = @(Get-HarborSessionProcesses)
    if ($running.Count -eq 0) {
        if ((Test-HarborTaskbarPendingFiles) -or (Test-HarborTaskbarHidden)) {
            Restore-HarborTaskbarBackup
        }

        Restore-HarborAppearanceBackup
        return
    }

    Write-Host "Asking the running Harbor instance to quit..."
    $signalled = $false
    try {
        $exitEvent = [System.Threading.EventWaitHandle]::OpenExisting("Local\Harbor.Exit")
        try {
            [void]$exitEvent.Set()
            $signalled = $true
        }
        finally {
            $exitEvent.Dispose()
        }
    }
    catch {
        # Older builds do not listen for the exit event; fall through to the short timeout.
    }

    $waitSeconds = if ($signalled) { 6 } else { 1.5 }
    $deadline = (Get-Date).AddSeconds($waitSeconds)
    while ((Get-Date) -lt $deadline) {
        if (@(Get-HarborSessionProcesses).Count -eq 0) {
            break
        }
        Start-Sleep -Milliseconds 150
    }

    $remaining = @(Get-HarborSessionProcesses)
    if ($remaining.Count -eq 0) {
        Write-Host "Harbor closed cleanly."
        # A successful clean exit removes its backups; restore anything still pending (for example
        # if the in-app restore failed and kept the backup for a retry), and also catch the case
        # where the taskbar window is still hidden even though the files were already removed.
        if ((Test-HarborTaskbarPendingFiles) -or (Test-HarborTaskbarHidden)) {
            Restore-HarborTaskbarBackup
        }

        Restore-HarborAppearanceBackup
        return
    }

    Write-Host "Harbor did not exit in time; stopping it."
    $remaining | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    $stillRunning = @(Get-HarborSessionProcesses)
    if ($stillRunning.Count -gt 0) {
        Write-Warning "Harbor is still running; its Windows changes were not restored. Close Harbor and run recovery again."
        return
    }

    Restore-HarborTaskbarBackup
    Restore-HarborAppearanceBackup
}
