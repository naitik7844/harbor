<#
.SYNOPSIS
    Removes the per-user Harbor install.

.DESCRIPTION
    Stops Harbor, removes HKCU\...\Run\Harbor, deletes the Start menu shortcut
    and (unless -KeepFiles is given) the %LOCALAPPDATA%\Harbor folder.
    Settings and the log in %APPDATA%\Harbor are kept unless -RemoveSettings is given.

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

$installDir = Join-Path $env:LOCALAPPDATA "Harbor"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$shortcutPath = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Harbor.lnk"
$settingsDir = Join-Path $env:APPDATA "Harbor"

$running = @(Get-Process -Name "Harbor" -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 700
    Write-Host "Stopped the running Harbor instance."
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
