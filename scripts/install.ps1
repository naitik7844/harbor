<#
.SYNOPSIS
    Builds and installs Harbor for the current user.

.DESCRIPTION
    Publishes a Release single-file win-x64 build, copies Harbor.exe to
    %LOCALAPPDATA%\Harbor, registers it under HKCU\...\Run\Harbor (Start with
    Windows), optionally adds a Start menu shortcut, and launches it.
    No administrator rights are needed and nothing outside the current user's
    profile and registry hive is touched.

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

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot "src\Harbor.App\Harbor.App.csproj"
$publishDir = Join-Path $repoRoot "artifacts\publish\win-x64"
$installDir = Join-Path $env:LOCALAPPDATA "Harbor"
$exePath = Join-Path $installDir "Harbor.exe"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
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

# A running copy locks its files and would be replaced by the new install; stop it first.
$running = @(Get-Process -Name "Harbor" -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    Write-Host "Stopping the running Harbor instance..."
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 700
}

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -LiteralPath $sourceExe -Destination $exePath -Force
Write-Host "Installed $exePath"

# Start with Windows for this user only (HKCU Run). Harbor re-syncs this value with the
# general.startWithWindows setting on every launch.
if (-not (Test-Path -LiteralPath $runKey)) {
    New-Item -Path $runKey -Force | Out-Null
}
Set-ItemProperty -Path $runKey -Name "Harbor" -Value ('"' + $exePath + '"')
Write-Host "Registered Start with Windows: HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor"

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
Write-Host "Settings: $env:APPDATA\Harbor\settings.json"
