@echo off
rem Builds SigningKeyTool.exe with the C# compiler included in Windows.
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ ^
  /win32icon:"%~dp0app\app.ico" /win32manifest:"%~dp0app\app.manifest" ^
  /out:"%~dp0SigningKeyTool.exe" "%~dp0app\KeystoreService.cs" "%~dp0app\MainForm.cs"
if errorlevel 1 (echo Build failed. & exit /b 1)
echo Built %~dp0SigningKeyTool.exe
