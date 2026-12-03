# Compiles NoctaliaLauncher.cs into a native zero-dependency NoctaliaLauncher.exe
param(
    [string]$OutDir = $PSScriptRoot,
    [switch]$Launch
)

$ErrorActionPreference = "Stop"

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Could not find .NET Framework C# compiler at $csc"
}

$wpfDir = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF"
$source = Join-Path $PSScriptRoot "NoctaliaLauncher.cs"
$outExe = Join-Path $OutDir "NoctaliaLauncher.exe"

if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

Get-Process -Name "NoctaliaLauncher" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 120

Write-Host "Building NoctaliaLauncher.exe..." -ForegroundColor Magenta

& $csc `
    /nologo `
    /target:winexe `
    /optimize+ `
    /out:"$outExe" `
    /r:"$wpfDir\PresentationFramework.dll" `
    /r:"$wpfDir\PresentationCore.dll" `
    /r:"$wpfDir\WindowsBase.dll" `
    /r:"System.Xaml.dll" `
    /r:"System.Core.dll" `
    /r:"System.Drawing.dll" `
    /r:"System.Data.dll" `
    "$source"

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Built successfully: $outExe" -ForegroundColor Green

if ($Launch) {
    Start-Process $outExe -ArgumentList "--daemon" -WindowStyle Hidden
}
