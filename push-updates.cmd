@echo off
cd /d "%~dp0"
git status -s
echo.
set /p MSG="Commit message [Update Niri + Noctalia rice]: "
if "%MSG%"=="" set MSG=Update Niri + Noctalia rice
git add .
git commit -m "%MSG%"
git push
echo.
pause
