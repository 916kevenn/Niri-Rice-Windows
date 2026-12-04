# Fast silent login launcher for the Niri + Noctalia Windows 11 rice (no recompilation)
$ErrorActionPreference = "SilentlyContinue"
$noctaliaDir = Join-Path $env:USERPROFILE ".config\noctalia"

# Wait briefly for Explorer shell to settle at Windows logon
Start-Sleep -Milliseconds 1500

if (Get-Command "komorebic" -ErrorAction SilentlyContinue) {
    if (-not (Get-Process -Name "komorebi" -ErrorAction SilentlyContinue)) {
        Start-Process komorebic -ArgumentList "start" -WindowStyle Hidden
        Start-Sleep -Milliseconds 500
    }
}

if (Get-Command "whkd" -ErrorAction SilentlyContinue) {
    if (-not (Get-Process -Name "whkd" -ErrorAction SilentlyContinue)) {
        Start-Process whkd -WindowStyle Hidden
    }
}

if (Get-Command "yasbc" -ErrorAction SilentlyContinue) {
    if (-not (Get-Process -Name "yasb" -ErrorAction SilentlyContinue)) {
        Start-Process yasbc -ArgumentList "start" -WindowStyle Hidden
        Start-Sleep -Milliseconds 2500
    }
}

$daemons = @(
    @{ Exe = "NoctaliaPanel.exe";         Args = "--daemon" },
    @{ Exe = "NiriWorkspaceAnimator.exe"; Args = "--daemon" },
    @{ Exe = "WallpaperSelector.exe";     Args = "--daemon" },
    @{ Exe = "NoctaliaLauncher.exe";      Args = "--daemon" },
    @{ Exe = "MediaIsland.exe";           Args = "--daemon" },
    @{ Exe = "CalendarIsland.exe";        Args = "--daemon" },
    @{ Exe = "ExplorerStyler.exe";        Args = "" },
    @{ Exe = "DiscordVoiceWidget.exe";    Args = "" }
)

foreach ($d in $daemons) {
    $fullPath = Join-Path $noctaliaDir $d.Exe
    $procName = [System.IO.Path]::GetFileNameWithoutExtension($d.Exe)
    if ((Test-Path $fullPath) -and -not (Get-Process -Name $procName -ErrorAction SilentlyContinue)) {
        if ($d.Args) {
            Start-Process $fullPath -ArgumentList $d.Args -WindowStyle Hidden
        } else {
            Start-Process $fullPath -WindowStyle Hidden
        }
    }
}
