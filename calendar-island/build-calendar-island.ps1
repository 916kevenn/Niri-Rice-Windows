param(
    [string]$OutDir = $PSScriptRoot
)

$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$fxDir  = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

$src = Join-Path $PSScriptRoot "CalendarIsland.cs"
$outExe = Join-Path $OutDir "CalendarIsland.exe"

Get-Process -Name "CalendarIsland" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 120

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/out:$outExe",
    "/r:$wpfDir\PresentationCore.dll",
    "/r:$wpfDir\PresentationFramework.dll",
    "/r:$wpfDir\WindowsBase.dll",
    "/r:$fxDir\System.Xaml.dll",
    "/r:$fxDir\System.Web.Extensions.dll",
    $src
)

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation of CalendarIsland.exe failed with exit code $LASTEXITCODE"
}

Write-Host "Built $outExe" -ForegroundColor Green
