@echo off
rem Builds SigningKeyTool.exe with the C# compiler and UI libraries (WPF) included in Windows.
setlocal
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "APP=%~dp0app"
"%FW%\csc.exe" /nologo /target:winexe /optimize+ ^
  /win32icon:"%APP%\app.ico" /win32manifest:"%APP%\app.manifest" ^
  /reference:"%FW%\WPF\PresentationFramework.dll" /reference:"%FW%\WPF\PresentationCore.dll" ^
  /reference:"%FW%\WPF\WindowsBase.dll" /reference:"%FW%\System.Xaml.dll" ^
  /resource:"%APP%\MainWindow.xaml",MainWindow.xaml /resource:"%APP%\Styles.xaml",Styles.xaml /resource:"%APP%\app.ico",app.ico ^
  /out:"%~dp0SigningKeyTool.exe" "%APP%\*.cs"
if errorlevel 1 (echo Build failed. & exit /b 1)
echo Built %~dp0SigningKeyTool.exe
