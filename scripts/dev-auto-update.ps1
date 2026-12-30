<#
.SYNOPSIS
    Watches Harbor's source files and automatically rebuilds and reinstalls Harbor.

.DESCRIPTION
    Development helper for the Win32/GDI+ Harbor app: polls src, assets and the build files for
    changes. After a short debounce it runs build.cmd (the in-box .NET Framework C# compiler) and,
    when the build succeeds, runs bin\Harbor.exe --install, which stops the running copy cleanly,
    copies the new build to %LOCALAPPDATA%\Programs\Harbor and relaunches it. If the build fails,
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
$logDir = Join-Path $repoRoot "artifacts"
$logPath = Join-Path $logDir "dev-auto-update.log"
$buildScript = Join-Path $repoRoot "build.cmd"
$buildExe = Join-Path $repoRoot "bin\Harbor.exe"
$watchedRoots = @(
    (Join-Path $repoRoot "src"),
    (Join-Path $repoRoot "assets")
)
$watchedRootFiles = @(
    (Join-Path $repoRoot "build.cmd"),
    (Join-Path $repoRoot "App.config"),
    (Join-Path $repoRoot "app.manifest")
)

New-Item -ItemType Directory -Force -Path $logDir | Out-Null

function Write-Log {
    param([string]$Message)
    $line = "[{0}] {1}" -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss"), $Message
    Write-Host $line
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
}

function Add-FileEntry {
    param([System.Collections.Generic.List[string]]$Entries, [System.IO.FileInfo]$File)
    $Entries.Add(("{0}|{1}|{2}" -f $File.FullName, $File.LastWriteTimeUtc.Ticks, $File.Length))
}

function Get-SourceSnapshot {
    $entries = [System.Collections.Generic.List[string]]::new()
    foreach ($root in $watchedRoots) {
        if (-not (Test-Path -LiteralPath $root)) {
            continue
        }

        foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File -ErrorAction SilentlyContinue) {
            $full = $file.FullName
            if ($full -match "\\(bin|obj|\.vs)\\" -or $full -match "\\(bin|obj|\.vs)$") {
                continue
            }

            Add-FileEntry $entries $file
        }
    }

    foreach ($path in $watchedRootFiles) {
        if (Test-Path -LiteralPath $path) {
            Add-FileEntry $entries (Get-Item -LiteralPath $path)
        }
    }

    $entries.Sort([StringComparer]::OrdinalIgnoreCase)
    return ($entries -join "`n")
}

function Invoke-Install {
    Write-Log "Change detected - building and installing Harbor..."
    $exitCode = 1
    $previousPreference = $ErrorActionPreference
    # Native tools write build warnings/errors to stderr; with ErrorActionPreference=Stop,
    # redirecting stderr with 2>&1 would turn those into a terminating error and kill the watcher.
    $ErrorActionPreference = "Continue"
    try {
        $output = & cmd.exe /c "`"$buildScript`"" 2>&1
        $exitCode = $LASTEXITCODE
        foreach ($line in $output) {
            Add-Content -LiteralPath $logPath -Value ("    {0}" -f $line) -Encoding UTF8
        }

        if ($exitCode -eq 0) {
            if (-not (Test-Path -LiteralPath $buildExe)) {
                Write-Log "Build reported success but $buildExe was not found."
                $exitCode = 1
            }
            else {
                # Wait only for the installer process itself: --install launches the installed
                # Harbor as a child and exits, so Start-Process -Wait would never return.
                $install = Start-Process -FilePath $buildExe -ArgumentList "--install" `
                    -WorkingDirectory (Join-Path $repoRoot "bin") -PassThru
                if (-not $install.WaitForExit(20000)) {
                    Write-Log "Installer process did not exit within 20 seconds."
                    $exitCode = 1
                }
                elseif ($install.ExitCode -ne 0) {
                    Write-Log "Installer exited with code $($install.ExitCode)."
                    $exitCode = $install.ExitCode
                }

                # Give the freshly installed instance a moment to start (it waits for the old one).
                $running = $false
                for ($i = 0; $i -lt 50 -and $exitCode -eq 0; $i++) {
                    Start-Sleep -Milliseconds 200
                    $procs = @(Get-Process -Name "Harbor" -ErrorAction SilentlyContinue)
                    if ($procs.Count -gt 0) {
                        $running = $true
                        break
                    }
                }

                if ($exitCode -eq 0 -and -not $running) {
                    Write-Log "Installer finished but no running Harbor process was found."
                    $exitCode = 1
                }
            }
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
Write-Log "Watching: $((@($watchedRoots) + @($watchedRootFiles)) -join ', ')"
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
