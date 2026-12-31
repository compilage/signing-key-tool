@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0change-keystore-password.ps1" %*
set "RC=%ERRORLEVEL%"
echo.
pause
exit /b %RC%
