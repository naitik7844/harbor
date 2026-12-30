<#
.SYNOPSIS
    Removes the per-user Harbor install.

.DESCRIPTION
    Stops Harbor cleanly (restoring the Windows taskbar first), removes
    HKCU\...\Run\Harbor, deletes the Start menu shortcut and (unless -KeepFiles is
    given) the %LOCALAPPDATA%\Harbor folder. Settings and the log in %APPDATA%\Harbor
    are kept unless -RemoveSettings is given.

.PARAMETER KeepFiles
    Leave %LOCALAPPDATA%\Harbor\Harbor.exe in place.

.PARAMETER RemoveSettings
    Also delete %APPDATA%\Harbor (settings.json and harbor.log).
#>
[CmdletBinding()]
param(
    [switch]$KeepFiles,
    [switch]$RemoveSettings
)

$ErrorActionPreference = "Stop"

# Ask a running Harbor to shut down through its named exit event so it can restore the native
# taskbar in an orderly way. If that is not possible (older build or hung process), stop the
# process and restore the saved taskbar backup directly so uninstall never leaves it hidden.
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

$installDir = Join-Path $env:LOCALAPPDATA "Harbor"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$shortcutPath = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Harbor.lnk"
$settingsDir = Join-Path $env:APPDATA "Harbor"

Stop-HarborSafely

if (Test-Path -LiteralPath $runKey) {
    $value = (Get-ItemProperty -Path $runKey -Name "Harbor" -ErrorAction SilentlyContinue).Harbor
    if ($null -ne $value) {
        Remove-ItemProperty -Path $runKey -Name "Harbor"
        Write-Host "Removed the Start with Windows entry."
    }
}

if (Test-Path -LiteralPath $shortcutPath) {
    Remove-Item -LiteralPath $shortcutPath -Force
    Write-Host "Removed the Start menu shortcut."
}

if (-not $KeepFiles) {
    if (Test-Path -LiteralPath $installDir) {
        Remove-Item -LiteralPath $installDir -Recurse -Force
        Write-Host "Removed $installDir"
    }
}

if ($RemoveSettings) {
    if (Test-Path -LiteralPath $settingsDir) {
        Remove-Item -LiteralPath $settingsDir -Recurse -Force
        Write-Host "Removed $settingsDir (settings and log)."
    }
}
else {
    Write-Host "Settings kept at $settingsDir (pass -RemoveSettings to delete them)."
}
