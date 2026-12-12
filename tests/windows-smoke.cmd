@echo off
setlocal
cd /d "%~dp0.."
if not exist artifacts\win-x64\AI_CAD_Assistant.exe exit /b 1
if not exist artifacts\test mkdir artifacts\test
xcopy /E /Y /I artifacts\win-x64 artifacts\test >nul || exit /b 1
cd artifacts\test
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /r:Microsoft.Web.WebView2.Core.dll /r:Microsoft.Web.WebView2.WinForms.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /out:WindowsSmoke.exe ..\..\tests\WindowsSmoke.cs ..\..\tests\BridgeSmoke.cs || exit /b 1
WindowsSmoke.exe
if errorlevel 1 exit /b 1
if not "%GITHUB_ACTIONS%"=="true" exit /b 0

rem The build overwrites dist. Also exercise the matching archive from the
rem checked-out commit, using the same smoke test and a fresh profile.
cd /d "%~dp0.."
git show HEAD:dist/AI_CAD_Assistant-win-x64.zip > artifacts\checked-in.zip || exit /b 1
git show HEAD:dist/SHA256SUMS > artifacts\checked-in.sha || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $zip='artifacts\checked-in.zip'; if ((Get-FileHash $zip).Hash -ne ((Get-Content artifacts\checked-in.sha -Raw) -split '\s+')[0]) { throw 'ZIP digest mismatch' }; Expand-Archive $zip artifacts\published -Force; if ((Get-Item artifacts\published\AI_CAD_Assistant.exe).VersionInfo.FileVersion -ne (Get-Item artifacts\win-x64\AI_CAD_Assistant.exe).VersionInfo.FileVersion) {exit 2}"
if errorlevel 3 exit /b 1
if errorlevel 2 (
  echo Checked-in ZIP is a different release. Only the new build was tested.
  exit /b 0
)
if errorlevel 1 exit /b 1
copy /Y artifacts\test\WindowsSmoke.exe artifacts\published\ >nul || exit /b 1
cd artifacts\published
echo Testing checked-in ZIP
WindowsSmoke.exe
exit /b %ERRORLEVEL%
