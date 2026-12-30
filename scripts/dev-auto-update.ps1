<#
.SYNOPSIS
    Watches Harbor's source files and automatically republishes and reinstalls Harbor.

.DESCRIPTION
    Development helper: polls Harbor.App and Harbor.Core source files for changes. After a
    short debounce it runs scripts\install.ps1 -NoStartMenu, which publishes a fresh Release
    single-file build, stops the running Harbor cleanly (restoring the taskbar and appearance),
    copies the new executable to %LOCALAPPDATA%\Harbor and relaunches it. If the build fails,
    the previously installed/running Harbor is left untouched and the failure is logged.

.PARAMETER DebounceMilliseconds
    How long to wait for additional edits before rebuilding (default 1200 ms).

.PARAMETER PollMilliseconds
    How often the source tree is scanned (default 700 ms).

.PARAMETER NoInitialBuild
    Skip the initial update when the watcher starts; only rebuild on later changes.
#>
[CmdletBinding()]
param(
    [int]$DebounceMilliseconds = 1200,
    [int]$PollMilliseconds = 700,
    [switch]$NoInitialBuild
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$installScript = Join-Path $PSScriptRoot "install.ps1"
$logDir = Join-Path $repoRoot "artifacts"
$logPath = Join-Path $logDir "dev-auto-update.log"
$sourceDirs = @(
    (Join-Path $repoRoot "src\Harbor.App"),
    (Join-Path $repoRoot "src\Harbor.Core")
)
$watchedExtensions = @(
    ".cs", ".xaml", ".csproj", ".props", ".targets",
    ".json", ".png", ".ico", ".ttf", ".svg"
)

New-Item -ItemType Directory -Force -Path $logDir | Out-Null

function Write-Log {
    param([string]$Message)
    $line = "[{0}] {1}" -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss"), $Message
    Write-Host $line
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
}

function Get-SourceSnapshot {
    $entries = [System.Collections.Generic.List[string]]::new()
    foreach ($dir in $sourceDirs) {
        if (-not (Test-Path -LiteralPath $dir)) {
            continue
        }

        foreach ($file in Get-ChildItem -LiteralPath $dir -Recurse -File -ErrorAction SilentlyContinue) {
            $full = $file.FullName
            if ($full -match "\\(bin|obj|\.vs)\\" -or $full -match "\\(bin|obj|\.vs)$") {
                continue
            }

            if ($watchedExtensions -notcontains $file.Extension.ToLowerInvariant()) {
                continue
            }

            $entries.Add(("{0}|{1}|{2}" -f $full, $file.LastWriteTimeUtc.Ticks, $file.Length))
        }
    }

    $entries.Sort([StringComparer]::OrdinalIgnoreCase)
    return ($entries -join "`n")
}

function Invoke-Install {
    Write-Log "Change detected - publishing and installing Harbor..."
    $exitCode = 1
    $previousPreference = $ErrorActionPreference
    # Native tools write build warnings/errors to stderr; with ErrorActionPreference=Stop,
    # redirecting stderr with 2>&1 would turn those into a terminating error and kill the watcher.
    $ErrorActionPreference = "Continue"
    try {
        $output = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $installScript -NoStartMenu 2>&1
        $exitCode = $LASTEXITCODE
        foreach ($line in $output) {
            Add-Content -LiteralPath $logPath -Value ("    {0}" -f $line) -Encoding UTF8
        }
    }
    catch {
        Write-Log "Update threw an error: $($_.Exception.Message)"
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }

    if ($exitCode -eq 0) {
        Write-Log "Update complete; Harbor restarted."
    }
    else {
        Write-Log "Update failed (exit code $exitCode). Previous Harbor was left untouched."
    }
}

Write-Log "Harbor dev auto-update watcher started (PID $PID)."
Write-Log "Watching: $($sourceDirs -join ', ')"
Write-Log "Log: $logPath"

if (-not $NoInitialBuild) {
    Invoke-Install
}

$lastSnapshot = Get-SourceSnapshot
while ($true) {
    Start-Sleep -Milliseconds $PollMilliseconds
    $snapshot = Get-SourceSnapshot
    if ($snapshot -eq $lastSnapshot) {
        continue
    }

    # Absorb rapid successive saves before triggering one build.
    Start-Sleep -Milliseconds $DebounceMilliseconds
    $lastSnapshot = Get-SourceSnapshot
    try {
        Invoke-Install
    }
    catch {
        Write-Log "Unexpected watcher error: $($_.Exception.Message)"
    }
}
