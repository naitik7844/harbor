<#
.SYNOPSIS
    Emergency per-user recovery for Harbor's Windows changes.

.DESCRIPTION
    Stops a running Harbor safely (asking it to exit cleanly first), restores the Windows
    taskbar and appearance from Harbor's backups, and falls back to a safe default taskbar
    when a backup is missing or unreadable. No administrator rights, no network access and
    no Windows security settings are touched. Works even when Harbor.exe or its UI cannot
    start, because it only needs PowerShell and the files in %APPDATA%\Harbor.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "harbor-recovery.ps1")

Stop-HarborSafely
if (Test-HarborRecoveryPending) {
    Write-Warning "Harbor recovery did not finish. Run this script again or use Harbor.exe --restore-taskbar."
    exit 1
}
exit 0
