# Fetches a random HD landscape wallpaper from Konachan (konachan.net, rating:safe),
# saves it into D:\.gemini\antigravity\scratch\niri-noctalia-win\wallpaper-selector,
# and triggers WallpaperSelector.exe for the smooth radial reveal + dynamic theme update.
param(
    [string]$Tags = "",
    [string]$OutDir = "D:\.gemini\antigravity\scratch\niri-noctalia-win\wallpaper-selector",
    [switch]$DownloadOnly
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

# Build safe landscape query (end-4 style konachan.net/post.json)
$queryTags = "rating:safe width:>=1920"
if (-not [string]::IsNullOrWhiteSpace($Tags)) {
    $queryTags = "$queryTags $($Tags.Trim())"
}
$encodedTags = [System.Uri]::EscapeDataString($queryTags)

$headers = @{
    "User-Agent" = "Noctalia-Win-WallpaperFetcher/1.0"
    "Accept"     = "application/json"
}

$chosen = $null
$rng = New-Object System.Random

# Try up to 5 random pages to guarantee a fresh HD landscape wallpaper
for ($attempt = 0; $attempt -lt 5 -and $null -eq $chosen; $attempt++) {
    $maxPage = if ([string]::IsNullOrWhiteSpace($Tags)) { 250 } else { 15 }
    $page = if ($attempt -eq 4) { 1 } else { $rng.Next(1, $maxPage + 1) }
    $url = "https://konachan.net/post.json?limit=25&page=$page&tags=$encodedTags"

    try {
        $posts = Invoke-RestMethod -Uri $url -Headers $headers -TimeoutSec 15
        if (-not $posts -or $posts.Count -eq 0) { continue }

        # Filter for landscape (width > height), HD (>= 1920px wide), valid file_url
        $candidates = @($posts | Where-Object {
            $_.file_url -and
            $_.width -ge 1920 -and
            $_.width -gt $_.height -and
            $_.rating -eq "s"
        })

        if ($candidates.Count -eq 0) { continue }

        # Prefer posts not already downloaded
        $fresh = @($candidates | Where-Object {
            $id = $_.id
            $existing = Get-ChildItem -Path $OutDir -Filter "konachan-$id.*" -ErrorAction SilentlyContinue
            -not $existing
        })

        $pool = if ($fresh.Count -gt 0) { $fresh } else { $candidates }
        $chosen = $pool[$rng.Next(0, $pool.Count)]
    } catch {
        if ($attempt -eq 4) { throw }
    }
}

if ($null -eq $chosen) {
    Write-Error "Could not find a matching HD landscape wallpaper on Konachan."
    exit 1
}

$fileUrl = $chosen.file_url
if ($fileUrl.StartsWith("//")) { $fileUrl = "https:$fileUrl" }

$ext = [System.IO.Path]::GetExtension(([System.Uri]$fileUrl).AbsolutePath)
if ([string]::IsNullOrWhiteSpace($ext)) { $ext = ".jpg" }

$fileName = "konachan-$($chosen.id)$ext"
$destPath = Join-Path $OutDir $fileName

if (-not (Test-Path $destPath)) {
    Write-Host "Downloading Konachan #$($chosen.id) ($($chosen.width)x$($chosen.height))..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $fileUrl -OutFile $destPath -Headers $headers -UseBasicParsing -TimeoutSec 30
}

Write-Host "[OK] Saved wallpaper: $destPath" -ForegroundColor Green

if (-not $DownloadOnly) {
    $selectorExe = Join-Path $env:USERPROFILE ".config\noctalia\WallpaperSelector.exe"
    if (Test-Path $selectorExe) {
        Start-Process -FilePath $selectorExe -ArgumentList @("apply", $destPath) -WindowStyle Hidden
    }
}
