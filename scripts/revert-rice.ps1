# Restores the most recent backup created by apply-rice.ps1
$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$LatestFile = Join-Path $RepoRoot "backups\latest-backup.txt"

if (-not (Test-Path $LatestFile)) {
    throw "No backup record found at $LatestFile. Nothing to revert."
}

$BackupDir = (Get-Content $LatestFile -Raw).Trim()
if (-not (Test-Path $BackupDir)) {
    throw "Backup directory not found: $BackupDir"
}

Write-Host "=== Reverting Niri + Noctalia Windows Rice ===" -ForegroundColor Yellow
Write-Host "Restoring from: $BackupDir" -ForegroundColor DarkGray

# Stop Noctalia Panel, Niri Workspace Animator & Komorebi/WHKD cleanly
$startupLnk = Join-Path ([Environment]::GetFolderPath("Startup")) "NoctaliaRice.lnk"
if (Test-Path $startupLnk) { Remove-Item $startupLnk -Force -ErrorAction SilentlyContinue }
Get-Process -Name "NoctaliaPanel" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "NiriWorkspaceAnimator" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "WallpaperSelector" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "NoctaliaLauncher" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "DiscordVoiceWidget" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "MediaIsland" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "CalendarIsland" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "NoctaliaShot" -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name "ExplorerStyler" -ErrorAction SilentlyContinue | Stop-Process -Force
$explorerStylerExe = Join-Path $env:USERPROFILE ".config\noctalia\ExplorerStyler.exe"
if (Test-Path $explorerStylerExe) {
    Start-Process $explorerStylerExe -ArgumentList "--restore" -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue
}
if (Get-Command "komorebic" -ErrorAction SilentlyContinue) {
    komorebic stop --whkd 2>$null
}

function Restore-IfBackedUp {
    param([string]$BackupName, [string]$TargetPath)
    $src = Join-Path $BackupDir $BackupName
    if (Test-Path $src) {
        Copy-Item $src $TargetPath -Force
        Write-Host "  [Restored] $TargetPath" -ForegroundColor Green
    }
}

Restore-IfBackedUp "komorebi.json" (Join-Path $env:USERPROFILE "komorebi.json")
Restore-IfBackedUp "applications.json" (Join-Path $env:USERPROFILE "applications.json")
Restore-IfBackedUp "whkdrc" (Join-Path $env:USERPROFILE ".config\whkdrc")
Restore-IfBackedUp "yasb\config.yaml" (Join-Path $env:USERPROFILE ".config\yasb\config.yaml")
Restore-IfBackedUp "yasb\styles.css" (Join-Path $env:USERPROFILE ".config\yasb\styles.css")

$wtPathFile = Join-Path $BackupDir "wt-path.txt"
if (Test-Path $wtPathFile) {
    $wtTarget = (Get-Content $wtPathFile -Raw).Trim()
    Restore-IfBackedUp "wt\settings.json" $wtTarget
}

if (Get-Command "yasbc" -ErrorAction SilentlyContinue) {
    Start-Process yasbc -ArgumentList "reload" -WindowStyle Hidden -ErrorAction SilentlyContinue
}

Write-Host "Revert complete!" -ForegroundColor Green
