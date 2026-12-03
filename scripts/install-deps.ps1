# Installs Komorebi, WHKD, JetBrainsMono Nerd Font (and YASB if missing) via winget
$ErrorActionPreference = "Stop"

function Install-WingetPackage {
    param([string]$Id, [string]$CheckCmd)
    if ($CheckCmd -and (Get-Command $CheckCmd -ErrorAction SilentlyContinue)) {
        Write-Host "[OK] $Id already installed ($CheckCmd found)." -ForegroundColor Green
        return
    }
    Write-Host "[..] Installing $Id..." -ForegroundColor Cyan
    winget install --id $Id --exact --accept-source-agreements --accept-package-agreements
}

Install-WingetPackage -Id "LGUG2Z.komorebi" -CheckCmd "komorebic"
Install-WingetPackage -Id "LGUG2Z.whkd" -CheckCmd "whkd"
Install-WingetPackage -Id "AmN.yasb" -CheckCmd "yasbc"
Install-WingetPackage -Id "DEVCOM.JetBrainsMonoNerdFont" -CheckCmd $null

Write-Host ""
Write-Host "Dependencies installed! You may need to open a new terminal so PATH picks up komorebi & whkd." -ForegroundColor Magenta
Write-Host "Next step: run .\scripts\apply-rice.ps1" -ForegroundColor Yellow
