@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0verify-keystore.ps1" %*
set "RC=%ERRORLEVEL%"
echo.
pause
exit /b %RC%
