<#
.SYNOPSIS
    Removes the per-user Harbor install.

.DESCRIPTION
    Stops Harbor cleanly (restoring the Windows taskbar and appearance first), removes
    HKCU\...\Run\Harbor, deletes the Start menu shortcuts and (unless -KeepFiles is
    given) the %LOCALAPPDATA%\Harbor folder. Settings and the log in %APPDATA%\Harbor
    are kept unless -RemoveSettings is given.

.PARAMETER KeepFiles
    Leave %LOCALAPPDATA%\Harbor\Harbor.exe in place.

.PARAMETER RemoveSettings
    Also delete %APPDATA%\Harbor (settings.json, backups and harbor.log).
#>
[CmdletBinding()]
param(
    [switch]$KeepFiles,
    [switch]$RemoveSettings
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "harbor-recovery.ps1")

$installDir = Join-Path $env:LOCALAPPDATA "Harbor"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$shortcutPath = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Harbor.lnk"
$recoveryShortcutPath = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Restore Harbor.lnk"
$settingsDir = Join-Path $env:APPDATA "Harbor"

Stop-HarborSafely
if (Test-HarborRecoveryPending) {
    throw "Harbor's Windows taskbar or appearance could not be fully restored. Uninstall stopped so the recovery shortcut, scripts and backups remain available; run Restore Harbor or Harbor.exe --restore-taskbar and try again."
}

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

if (Test-Path -LiteralPath $recoveryShortcutPath) {
    Remove-Item -LiteralPath $recoveryShortcutPath -Force
    Write-Host "Removed the Restore Harbor shortcut."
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
