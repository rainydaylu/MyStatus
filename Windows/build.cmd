@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist build mkdir build
"%FX%\csc.exe" /nologo /codepage:65001 /langversion:5 /optimize+ /platform:anycpu /target:winexe /win32manifest:app.manifest /win32icon:MyStatus.ico /out:build\MyStatus.exe /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Xaml.dll @platform.rsp /r:"%FX%\WPF\WindowsBase.dll" /r:"%FX%\WPF\PresentationCore.dll" /r:"%FX%\WPF\PresentationFramework.dll" src\*.cs
set "result=%ERRORLEVEL%"
popd
exit /b %result%
