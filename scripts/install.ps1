<#
.SYNOPSIS
    Builds and installs Harbor for the current user.

.DESCRIPTION
    Publishes a Release single-file win-x64 build, stops any running Harbor cleanly
    (restoring the Windows taskbar and appearance first), copies Harbor.exe and the
    emergency recovery scripts to %LOCALAPPDATA%\Harbor, optionally adds Start menu
    shortcuts, and launches Harbor.
    Start with Windows is opt-in: the installer does not write the Run key; Harbor only
    registers HKCU\...\Run\Harbor after the user enables "Start with Windows" in its menu
    or settings.json. No administrator rights are needed and nothing outside the current
    user's profile and registry hive is touched.

.PARAMETER SkipPublish
    Reuse the existing artifacts\publish\win-x64\Harbor.exe instead of publishing.

.PARAMETER NoStartMenu
    Do not create the Start menu shortcuts.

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
. (Join-Path $PSScriptRoot "harbor-recovery.ps1")

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot "src\Harbor.App\Harbor.App.csproj"
$publishDir = Join-Path $repoRoot "artifacts\publish\win-x64"
$installDir = Join-Path $env:LOCALAPPDATA "Harbor"
$exePath = Join-Path $installDir "Harbor.exe"
$startMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$shortcutPath = Join-Path $startMenuDir "Harbor.lnk"
$recoveryShortcutPath = Join-Path $startMenuDir "Restore Harbor.lnk"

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
if (Test-HarborRecoveryPending) {
    throw "Harbor's Windows taskbar or appearance could not be fully restored. Run the Restore Harbor shortcut or scripts\restore-harbor.ps1, then try installing again."
}

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -LiteralPath $sourceExe -Destination $exePath -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "harbor-recovery.ps1") -Destination (Join-Path $installDir "harbor-recovery.ps1") -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "restore-harbor.ps1") -Destination (Join-Path $installDir "restore-harbor.ps1") -Force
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

    $recoveryShortcut = $shell.CreateShortcut($recoveryShortcutPath)
    $recoveryShortcut.TargetPath = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
    $recoveryShortcut.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$installDir\restore-harbor.ps1`""
    $recoveryShortcut.WorkingDirectory = $installDir
    $recoveryShortcut.IconLocation = "$exePath,0"
    $recoveryShortcut.Description = "Restore the Windows taskbar and appearance after a Harbor crash"
    $recoveryShortcut.Save()
    Write-Host "Recovery shortcut: $recoveryShortcutPath"
}

if (-not $NoLaunch) {
    Start-Process -FilePath $exePath -WorkingDirectory $installDir
    Write-Host "Harbor started."
}

Write-Host ""
Write-Host "Harbor is installed for the current user."
Write-Host "Start with Windows stays off until enabled in Harbor's tray/dock menu or settings.json."
Write-Host "Emergency recovery: Harbor.exe --restore-taskbar, or the Restore Harbor Start menu shortcut."
Write-Host "Settings: $env:APPDATA\Harbor\settings.json"
