@echo off
setlocal
cd /d "%~dp0.."
if not exist artifacts\win-x64\AI_CAD_Assistant.exe exit /b 1
if not exist artifacts\test mkdir artifacts\test
xcopy /E /Y /I artifacts\win-x64 artifacts\test >nul || exit /b 1
cd artifacts\test
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /r:Microsoft.Web.WebView2.Core.dll /r:Microsoft.Web.WebView2.WinForms.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /out:WindowsSmoke.exe ..\..\tests\WindowsSmoke.cs ..\..\tests\BridgeSmoke.cs || exit /b 1
WindowsSmoke.exe
exit /b %ERRORLEVEL%
