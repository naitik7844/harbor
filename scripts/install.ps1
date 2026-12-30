<#
.SYNOPSIS
    Builds and installs Harbor for the current user.

.DESCRIPTION
    Publishes a Release single-file win-x64 build, stops any running Harbor cleanly
    (restoring the Windows taskbar first), copies Harbor.exe to %LOCALAPPDATA%\Harbor,
    optionally adds a Start menu shortcut, and launches it.
    Start with Windows is opt-in: the installer does not write the Run key; Harbor only
    registers HKCU\...\Run\Harbor after the user enables "Start with Windows" in its menu
    or settings.json. No administrator rights are needed and nothing outside the current
    user's profile and registry hive is touched.

.PARAMETER SkipPublish
    Reuse the existing artifacts\publish\win-x64\Harbor.exe instead of publishing.

.PARAMETER NoStartMenu
    Do not create the Start menu shortcut.

.PARAMETER NoLaunch
    Do not start Harbor after installing.
#>
[CmdletBinding()]
param(
    [switch]$SkipPublish,
    [switch]$NoStartMenu,
    [switch]$NoLaunch
)

$ErrorActionPreference = "Stop"

# Ask a running Harbor to shut down through its named exit event so it can restore the native
# taskbar in an orderly way. If that is not possible (older build or hung process), stop the
# process and restore the saved taskbar backup directly so install never leaves it hidden.
function Stop-HarborSafely {
    $running = @(Get-Process -Name "Harbor" -ErrorAction SilentlyContinue)
    if ($running.Count -eq 0) {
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
        if (@(Get-Process -Name "Harbor" -ErrorAction SilentlyContinue).Count -eq 0) {
            break
        }
        Start-Sleep -Milliseconds 150
    }

    $remaining = @(Get-Process -Name "Harbor" -ErrorAction SilentlyContinue)
    if ($remaining.Count -eq 0) {
        Write-Host "Harbor closed cleanly."
        return
    }

    Write-Host "Harbor did not exit in time; stopping it."
    $remaining | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    Restore-HarborTaskbarBackup
}

# Put the taskbar back from Harbor's one-time backup without launching the full app. Used only
# after a force-stop, when Harbor had no chance to run its own restore path.
function Restore-HarborTaskbarBackup {
    $backupPath = Join-Path $env:APPDATA "Harbor\taskbar-backup.json"
    if (-not (Test-Path -LiteralPath $backupPath)) {
        return
    }

    try {
        $backup = Get-Content -LiteralPath $backupPath -Raw | ConvertFrom-Json
        if ($backup.stuckRects) {
            $bytes = [Convert]::FromBase64String([string]$backup.stuckRects)
            if ($bytes.Length -gt 12) {
                Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3" -Name "Settings" -Value $bytes -Type Binary
            }
        }

        $advanced = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
        if ($backup.hadLocation) {
            Set-ItemProperty -Path $advanced -Name "TaskbarLocation" -Value ([int]$backup.location) -Type DWord
        }
        else {
            Remove-ItemProperty -Path $advanced -Name "TaskbarLocation" -ErrorAction SilentlyContinue
        }

        if (-not ("HarborTaskbarRecovery" -as [type])) {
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
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

    public static void Restore(bool autoHide)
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
}
"@
        }

        $autoHide = [bool]$backup.autoHide
        [HarborTaskbarRecovery]::Restore($autoHide)
        Remove-Item -LiteralPath $backupPath -Force -ErrorAction SilentlyContinue
        Write-Host "Restored the Windows taskbar from Harbor's backup."
    }
    catch {
        Write-Warning "Could not restore the taskbar from $backupPath. Run 'Harbor.exe --restore-taskbar' or restart Explorer/sign out to recover. $($_.Exception.Message)"
    }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot "src\Harbor.App\Harbor.App.csproj"
$publishDir = Join-Path $repoRoot "artifacts\publish\win-x64"
$installDir = Join-Path $env:LOCALAPPDATA "Harbor"
$exePath = Join-Path $installDir "Harbor.exe"
$startMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$shortcutPath = Join-Path $startMenuDir "Harbor.lnk"

if (-not $SkipPublish) {
    Write-Host "Publishing Harbor (Release, win-x64, single file)..."
    & dotnet publish $project -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }
}

$sourceExe = Join-Path $publishDir "Harbor.exe"
if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "Published executable not found at $sourceExe. Run without -SkipPublish first."
}

# A running copy locks its files and would be replaced by the new install; stop it cleanly first.
Stop-HarborSafely

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -LiteralPath $sourceExe -Destination $exePath -Force
Write-Host "Installed $exePath"

if (-not $NoStartMenu) {
    New-Item -ItemType Directory -Force -Path $startMenuDir | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $exePath
    $shortcut.WorkingDirectory = $installDir
    $shortcut.IconLocation = "$exePath,0"
    $shortcut.Description = "Harbor - dock, top bar and Launchpad for Windows"
    $shortcut.Save()
    Write-Host "Start menu shortcut: $shortcutPath"
}

if (-not $NoLaunch) {
    Start-Process -FilePath $exePath -WorkingDirectory $installDir
    Write-Host "Harbor started."
}

Write-Host ""
Write-Host "Harbor is installed for the current user."
Write-Host "Start with Windows stays off until enabled in Harbor's tray/dock menu or settings.json."
Write-Host "Settings: $env:APPDATA\Harbor\settings.json"
