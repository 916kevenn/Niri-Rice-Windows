# Initializes git, logs into GitHub CLI, and publishes the Niri + Noctalia Windows rice repo
$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

Write-Host "=== Publish Niri + Noctalia Windows Rice to GitHub ===" -ForegroundColor Magenta

# 1. Ensure Git is installed
if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-Host "Installing Git via winget..." -ForegroundColor Cyan
    winget install --id Git.Git -e --source winget --accept-package-agreements --accept-source-agreements
    $env:Path = [System.Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [System.Environment]::GetEnvironmentVariable("Path", "User")
}

# 2. Ensure GitHub CLI (gh) is installed
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Write-Host "Installing GitHub CLI (gh) via winget..." -ForegroundColor Cyan
    winget install --id GitHub.cli -e --source winget --accept-package-agreements --accept-source-agreements
    $env:Path = [System.Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [System.Environment]::GetEnvironmentVariable("Path", "User")
}

# 3. Sign in to GitHub if needed
gh auth status 2>$null
if ($LASTEXITCODE -ne 0) {
    Write-Host ""
    Write-Host "Please sign in to GitHub in your browser:" -ForegroundColor Yellow
    gh auth login --web --git-protocol https
}

# 4. Ensure git user.name and user.email are configured
$gitName = git config --global user.name
if (-not $gitName) {
    $ghUser = (gh api user --jq ".login" 2>$null)
    if (-not $ghUser) { $ghUser = $env:USERNAME }
    git config --global user.name $ghUser
}
$gitEmail = git config --global user.email
if (-not $gitEmail) {
    $ghUser = (gh api user --jq ".login" 2>$null)
    if (-not $ghUser) { $ghUser = $env:USERNAME }
    git config --global user.email "$ghUser@users.noreply.github.com"
}

# 5. Initialize repo & create initial commit
if (-not (Test-Path (Join-Path $RepoRoot ".git"))) {
    git init -b main
}
git add .
$status = git status --porcelain
if ($status) {
    git commit -m "Initial commit: Niri + Noctalia Windows 11 rice"
}

# 6. Ask for repo name and visibility
Write-Host ""
$repoName = Read-Host "GitHub repository name [niri-noctalia-win]"
if ([string]::IsNullOrWhiteSpace($repoName)) { $repoName = "niri-noctalia-win" }

$vis = Read-Host "Visibility: (p)ublic or p(r)ivate [p]"
$visFlag = if ($vis -eq "r" -or $vis -eq "private") { "--private" } else { "--public" }

Write-Host ""
Write-Host "Creating GitHub repository '$repoName' ($visFlag) and pushing..." -ForegroundColor Cyan
gh repo create $repoName $visFlag --source=. --remote=origin --push --description "Niri + Noctalia Windows 11 desktop rice with Dynamic Island popups, Wallpaper Engine integration, and Dynamic Theme Engine"

Write-Host ""
Write-Host "Done! Opening your new GitHub repository..." -ForegroundColor Green
gh repo view --web
