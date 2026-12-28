@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
"%FX%\csc.exe" /nologo /codepage:65001 /langversion:5 /out:MetricsTests.exe src\Metrics.cs tests\MetricsTests.cs || exit /b 1
MetricsTests.exe --live || exit /b 1
"%FX%\csc.exe" /nologo /codepage:65001 /langversion:5 /platform:anycpu /target:exe /main:UiSmoke /win32manifest:app.manifest /win32icon:MyStatus.ico /out:UiTest.exe /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Xaml.dll @platform.rsp /r:"%FX%\WPF\WindowsBase.dll" /r:"%FX%\WPF\PresentationCore.dll" /r:"%FX%\WPF\PresentationFramework.dll" src\*.cs tests\UiSmoke.cs tests\Checks.cs || exit /b 1
"%FX%\csc.exe" /nologo /codepage:65001 /target:library /r:UiTest.exe,System.Xaml.dll /r:"%FX%\WPF\WindowsBase.dll" /r:"%FX%\WPF\PresentationCore.dll" /r:"%FX%\WPF\PresentationFramework.dll" /out:ClockPlugin.dll examples\ClockPlugin.cs || exit /b 1
if not "%~1"=="" (
    "%FX%\csc.exe" /nologo /codepage:65001 /out:Inspect.exe /r:System.Drawing.dll tests\Inspect.cs || exit /b 1
)
UiTest.exe %*
set "result=%ERRORLEVEL%"
popd
exit /b %result%
