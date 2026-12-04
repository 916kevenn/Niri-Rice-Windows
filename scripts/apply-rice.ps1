# Safely backs up existing configs and applies the Niri + Noctalia Windows rice
param(
    [switch]$SkipStart
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$Timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$BackupDir = Join-Path $RepoRoot "backups\$Timestamp"
New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null

function Backup-IfExists {
    param([string]$SourcePath, [string]$BackupName)
    if (Test-Path $SourcePath) {
        $dest = Join-Path $BackupDir $BackupName
        $destParent = Split-Path -Parent $dest
        if (-not (Test-Path $destParent)) { New-Item -ItemType Directory -Path $destParent -Force | Out-Null }
        Copy-Item -Path $SourcePath -Destination $dest -Force
        Write-Host "  [Backup] $SourcePath -> $BackupName" -ForegroundColor DarkGray
    }
}

Write-Host "=== Applying Niri + Noctalia Windows Rice ===" -ForegroundColor Magenta
Write-Host "Backup directory: $BackupDir" -ForegroundColor DarkGray

# 1. Komorebi + WHKD
$komorebiDest = Join-Path $env:USERPROFILE "komorebi.json"
$appsDest = Join-Path $env:USERPROFILE "applications.json"
$whkdDir = Join-Path $env:USERPROFILE ".config"
$whkdDest = Join-Path $whkdDir "whkdrc"

Backup-IfExists $komorebiDest "komorebi.json"
Backup-IfExists $appsDest "applications.json"
Backup-IfExists $whkdDest "whkdrc"

if (-not (Test-Path $whkdDir)) { New-Item -ItemType Directory -Path $whkdDir -Force | Out-Null }
Copy-Item (Join-Path $RepoRoot "komorebi\komorebi.json") $komorebiDest -Force
Copy-Item (Join-Path $RepoRoot "komorebi\applications.json") $appsDest -Force
Copy-Item (Join-Path $RepoRoot "komorebi\whkdrc") $whkdDest -Force
Write-Host "[OK] Komorebi & WHKD configs applied." -ForegroundColor Green

# 2. YASB Top Bar
$yasbDir = Join-Path $env:USERPROFILE ".config\yasb"
if (-not (Test-Path $yasbDir)) { New-Item -ItemType Directory -Path $yasbDir -Force | Out-Null }
Backup-IfExists (Join-Path $yasbDir "config.yaml") "yasb\config.yaml"
Backup-IfExists (Join-Path $yasbDir "styles.css") "yasb\styles.css"

Copy-Item (Join-Path $RepoRoot "yasb\config.yaml") (Join-Path $yasbDir "config.yaml") -Force
Copy-Item (Join-Path $RepoRoot "yasb\styles.css") (Join-Path $yasbDir "styles.css") -Force
Write-Host "[OK] YASB floating pill bar config & stylesheet applied." -ForegroundColor Green

# 3. Noctalia Control Center & Niri Workspace Animator (build native exes into ~/.config/noctalia)
$noctaliaDir = Join-Path $env:USERPROFILE ".config\noctalia"
if (-not (Test-Path $noctaliaDir)) { New-Item -ItemType Directory -Path $noctaliaDir -Force | Out-Null }
# Record where this repo lives so the apps can sync start page / configs on ANY PC (no hardcoded paths)
[System.IO.File]::WriteAllText((Join-Path $noctaliaDir "repo-path.txt"), $RepoRoot, (New-Object System.Text.UTF8Encoding($false)))
& (Join-Path $RepoRoot "noctalia-panel\build-panel.ps1") -OutDir $noctaliaDir
Copy-Item (Join-Path $RepoRoot "noctalia-panel\toggle-panel.vbs") (Join-Path $noctaliaDir "toggle-panel.vbs") -Force
Write-Host "[OK] Noctalia Control Center compiled to $noctaliaDir\NoctaliaPanel.exe" -ForegroundColor Green

& (Join-Path $RepoRoot "workspace-animator\build-animator.ps1") -OutDir $noctaliaDir
Write-Host "[OK] Niri Workspace Animator compiled to $noctaliaDir\NiriWorkspaceAnimator.exe" -ForegroundColor Green

$wallpapersDir = Join-Path $noctaliaDir "wallpapers"
if (-not (Test-Path $wallpapersDir)) { New-Item -ItemType Directory -Path $wallpapersDir -Force | Out-Null }
& (Join-Path $RepoRoot "wallpaper-selector\build-selector.ps1") -OutDir $noctaliaDir
Copy-Item (Join-Path $RepoRoot "scripts\random-konachan-wall.ps1") (Join-Path $noctaliaDir "random-konachan-wall.ps1") -Force
Write-Host "[OK] Noctalia Wallpaper Selector & Konachan Fetcher deployed to $noctaliaDir" -ForegroundColor Green

& (Join-Path $RepoRoot "launcher\build-launcher.ps1") -OutDir $noctaliaDir
Write-Host "[OK] Noctalia Floating Search Launcher compiled to $noctaliaDir\NoctaliaLauncher.exe" -ForegroundColor Green

& (Join-Path $RepoRoot "explorer-styler\build-explorer-styler.ps1") -OutDir $noctaliaDir
Write-Host "[OK] File Explorer Dynamic Glass Styler compiled to $noctaliaDir\ExplorerStyler.exe" -ForegroundColor Green

& (Join-Path $RepoRoot "spotifast-skin\build-skin-gen.ps1") -OutDir $noctaliaDir -Run
Write-Host "[OK] Spotifast Dynamic Skin generated (Noctalia-Dynamic.wsz)" -ForegroundColor Green

& (Join-Path $RepoRoot "discord-widget\build-discord-widget.ps1") -OutDir $noctaliaDir
Write-Host "[OK] Discord Voice Widget compiled to $noctaliaDir\DiscordVoiceWidget.exe" -ForegroundColor Green

& (Join-Path $RepoRoot "media-island\build-media-island.ps1") -OutDir $noctaliaDir
Write-Host "[OK] Noctalia Media Island (Synced Lyrics) compiled to $noctaliaDir\MediaIsland.exe" -ForegroundColor Green

& (Join-Path $RepoRoot "screenshot\build-screenshot.ps1") -OutDir $noctaliaDir
Write-Host "[OK] NoctaliaShot Screenshot Studio compiled to $noctaliaDir\NoctaliaShot.exe" -ForegroundColor Green

& (Join-Path $RepoRoot "calendar-island\build-calendar-island.ps1") -OutDir $noctaliaDir
Write-Host "[OK] Noctalia Calendar Island compiled to $noctaliaDir\CalendarIsland.exe" -ForegroundColor Green

Copy-Item (Join-Path $RepoRoot "scripts\start-rice.ps1") (Join-Path $noctaliaDir "start-rice.ps1") -Force
Copy-Item (Join-Path $RepoRoot "scripts\start-rice.vbs") (Join-Path $noctaliaDir "start-rice.vbs") -Force

# Deploy Helium / Browser Dynamic Start Page
$startPageDir = Join-Path $noctaliaDir "startpage"
if (-not (Test-Path $startPageDir)) { New-Item -ItemType Directory -Path $startPageDir -Force | Out-Null }
Copy-Item (Join-Path $RepoRoot "startpage\index.html") (Join-Path $startPageDir "index.html") -Force
Copy-Item (Join-Path $RepoRoot "startpage\app.js") (Join-Path $startPageDir "app.js") -Force
Copy-Item (Join-Path $RepoRoot "startpage\manifest.json") (Join-Path $startPageDir "manifest.json") -Force
if (-not (Test-Path (Join-Path $startPageDir "theme.js"))) {
    Copy-Item (Join-Path $RepoRoot "startpage\theme.js") (Join-Path $startPageDir "theme.js") -Force
}
try {
    $wpCandidates = @(
        (Get-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name WallPaper -ErrorAction SilentlyContinue).WallPaper,
        (Join-Path $env:APPDATA "Microsoft\Windows\Themes\TranscodedWallpaper")
    )
    $wpSource = $wpCandidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $wpSource) {
        $fallbackImg = Get-ChildItem -Path (Join-Path $RepoRoot "wallpaper-selector") -File -Include *.jpg,*.jpeg,*.png,*.webp -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($fallbackImg) { $wpSource = $fallbackImg.FullName }
    }
    if ($wpSource) {
        Copy-Item $wpSource (Join-Path $startPageDir "wallpaper.jpg") -Force
        Copy-Item $wpSource (Join-Path $RepoRoot "startpage\wallpaper.jpg") -Force -ErrorAction SilentlyContinue
    }
} catch {}
Write-Host "[OK] Browser Dynamic Start Page deployed to $startPageDir\index.html" -ForegroundColor Green
Write-Host "     -> In your browser (chrome://extensions > Load unpacked) select: $startPageDir" -ForegroundColor Yellow

# Deploy Helium / Chromium Dynamic Browser Theme extension
$browserThemeDir = Join-Path $noctaliaDir "browser-theme"
if (-not (Test-Path $browserThemeDir)) { New-Item -ItemType Directory -Path $browserThemeDir -Force | Out-Null }
if (-not (Test-Path (Join-Path $browserThemeDir "manifest.json"))) {
    Copy-Item (Join-Path $RepoRoot "browser-theme\manifest.json") (Join-Path $browserThemeDir "manifest.json") -Force
}
Write-Host "[OK] Browser Dynamic Theme extension deployed to $browserThemeDir" -ForegroundColor Green

# 4. Windows Terminal (merge Noctalia scheme + Noctalia Frosted profile safely)
$wtCandidates = @(
    "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminal_8wekyb3d8bbwe\LocalState\settings.json",
    "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\LocalState\settings.json",
    "$env:LOCALAPPDATA\Microsoft\Windows Terminal\settings.json"
)
$wtPath = $wtCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($wtPath) {
    Backup-IfExists $wtPath "wt\settings.json"
    Set-Content -Path (Join-Path $BackupDir "wt-path.txt") -Value $wtPath -Encoding UTF8

    $wtJson = Get-Content $wtPath -Raw | ConvertFrom-Json
    $noctaliaTerm = Get-Content (Join-Path $RepoRoot "terminal\noctalia-terminal.json") -Raw | ConvertFrom-Json

    # Merge scheme
    if (-not ($wtJson.PSObject.Properties.Name -contains "schemes")) {
        $wtJson | Add-Member -NotePropertyName "schemes" -NotePropertyValue @()
    }
    $schemesList = @($wtJson.schemes | Where-Object { $_ -and $_.name -ne "Noctalia" })
    $schemesList += $noctaliaTerm.scheme
    $wtJson.schemes = $schemesList

    # Merge profile
    if (-not ($wtJson.PSObject.Properties.Name -contains "profiles")) {
        $wtJson | Add-Member -NotePropertyName "profiles" -NotePropertyValue ([PSCustomObject]@{ list = @() })
    }
    if (-not ($wtJson.profiles.PSObject.Properties.Name -contains "list")) {
        $wtJson.profiles | Add-Member -NotePropertyName "list" -NotePropertyValue @()
    }
    $profilesList = @($wtJson.profiles.list | Where-Object { $_ -and $_.name -ne "Noctalia Frosted" })
    $profilesList += $noctaliaTerm.profile
    $wtJson.profiles.list = $profilesList

    $wtJson | ConvertTo-Json -Depth 12 | Set-Content -Path $wtPath -Encoding UTF8
    Write-Host "[OK] Added 'Noctalia' scheme & 'Noctalia Frosted' profile to Windows Terminal." -ForegroundColor Green
} else {
    Write-Host "[WARN] Windows Terminal settings.json not found — skipping terminal merge." -ForegroundColor Yellow
}

# Save pointer to latest backup for revert-rice.ps1
Set-Content -Path (Join-Path $RepoRoot "backups\latest-backup.txt") -Value $BackupDir -Encoding UTF8

if (-not $SkipStart) {
    Write-Host ""
    Write-Host "Starting rice components..." -ForegroundColor Cyan
    if (Get-Command "komorebic" -ErrorAction SilentlyContinue) {
        # Cleanly restart komorebi so any stuck/paused state is cleared and the new komorebi.json loads fresh
        Start-Process komorebic -ArgumentList "stop" -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue
        Get-Process -Name "komorebi" -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 300
        Start-Process komorebic -ArgumentList "start" -WindowStyle Hidden -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 600
    }
    if (Get-Command "yasbc" -ErrorAction SilentlyContinue) {
        # Full restart of YASB (hot-reload does not re-initialize the systray widget)
        $stylerExe = Join-Path $noctaliaDir "ExplorerStyler.exe"
        if (Test-Path $stylerExe) {
            Start-Process $stylerExe -ArgumentList "--restore" -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue
        }
        Start-Process yasbc -ArgumentList "stop" -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 300
        Start-Process yasbc -ArgumentList "start" -WindowStyle Hidden -ErrorAction SilentlyContinue
        # Wait 3s for YASB's Python/Qt runtime to finish initializing its systray listener before broadcasting TaskbarCreated
        Start-Sleep -Milliseconds 3000

        # Broadcast TaskbarCreated so already-running apps (Steam, Discord, etc.) re-register their tray icons with YASB
        try {
            Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class TrayRefresh {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32.dll")]
    public static extern bool SendNotifyMessage(IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam);
}
"@ -ErrorAction SilentlyContinue
            $msg = [TrayRefresh]::RegisterWindowMessage("TaskbarCreated")
            if ($msg -ne 0) {
                [TrayRefresh]::SendNotifyMessage([IntPtr]0xFFFF, $msg, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
            }
        } catch {}
    }
    if (Get-Command "whkd" -ErrorAction SilentlyContinue) {
        Get-Process -Name "whkd" -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 150
        Start-Process whkd -WindowStyle Hidden -ErrorAction SilentlyContinue
    }
    Start-Process (Join-Path $noctaliaDir "NoctaliaPanel.exe") -ArgumentList "--daemon" -WindowStyle Hidden
    Start-Process (Join-Path $noctaliaDir "NiriWorkspaceAnimator.exe") -ArgumentList "--daemon" -WindowStyle Hidden
    Start-Process (Join-Path $noctaliaDir "WallpaperSelector.exe") -ArgumentList "--daemon" -WindowStyle Hidden
    Start-Process (Join-Path $noctaliaDir "NoctaliaLauncher.exe") -ArgumentList "--daemon" -WindowStyle Hidden
    Start-Process (Join-Path $noctaliaDir "ExplorerStyler.exe") -WindowStyle Hidden
    Start-Process (Join-Path $noctaliaDir "DiscordVoiceWidget.exe") -WindowStyle Hidden
    Start-Process (Join-Path $noctaliaDir "MediaIsland.exe") -ArgumentList "--daemon" -WindowStyle Hidden
    Start-Process (Join-Path $noctaliaDir "CalendarIsland.exe") -ArgumentList "--daemon" -WindowStyle Hidden
}

Write-Host ""
Write-Host "Done! Tip: Turn on 'Automatically hide the taskbar' in Windows Taskbar settings for the full Niri look." -ForegroundColor Magenta
Write-Host "Press Win+N for Noctalia Control Center, Win+1..4 / Win+PgUp/PgDn for Niri vertical workspace slide, and Win+W for Niri Overview Mode." -ForegroundColor Yellow
