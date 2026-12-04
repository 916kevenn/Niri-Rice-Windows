@echo off
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$startup = [Environment]::GetFolderPath('Startup'); " ^
  "$lnk = Join-Path $startup 'NoctaliaRice.lnk'; " ^
  "$noctaliaDir = Join-Path $env:USERPROFILE '.config\noctalia'; " ^
  "$vbs = Join-Path $noctaliaDir 'start-rice.vbs'; " ^
  "Copy-Item '%~dp0scripts\start-rice.ps1' (Join-Path $noctaliaDir 'start-rice.ps1') -Force; " ^
  "Copy-Item '%~dp0scripts\start-rice.vbs' $vbs -Force; " ^
  "$ws = New-Object -ComObject WScript.Shell; " ^
  "$sc = $ws.CreateShortcut($lnk); " ^
  "$sc.TargetPath = 'wscript.exe'; " ^
  "$sc.Arguments = '\"' + $vbs + '\"'; " ^
  "$sc.WorkingDirectory = $noctaliaDir; " ^
  "$sc.Description = 'Start Niri + Noctalia Windows 11 Rice silently at login'; " ^
  "$sc.Save(); " ^
  "Write-Host '[OK] Auto-start enabled! Created:' $lnk -ForegroundColor Green; " ^
  "Write-Host 'To disable later, run revert-rice.cmd or delete NoctaliaRice.lnk from shell:startup.' -ForegroundColor DarkGray"
pause
