# Compiles SpotifastSkinGen.cs into a native zero-dependency SpotifastSkinGen.exe
param(
    [string]$OutDir = $PSScriptRoot,
    [switch]$Run
)

$ErrorActionPreference = "Stop"

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Could not find .NET Framework C# compiler at $csc"
}

$source = Join-Path $PSScriptRoot "SpotifastSkinGen.cs"
$outExe = Join-Path $OutDir "SpotifastSkinGen.exe"

if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

Write-Host "Building SpotifastSkinGen.exe..." -ForegroundColor Magenta

& $csc `
    /nologo `
    /target:winexe `
    /optimize+ `
    /out:"$outExe" `
    /r:"System.Drawing.dll" `
    /r:"System.IO.Compression.dll" `
    "$source"

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Built successfully: $outExe" -ForegroundColor Green

if ($Run) {
    Start-Process $outExe -Wait -WindowStyle Hidden
}
