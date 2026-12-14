@echo off
setlocal
cd /d "%~dp0.."
if not exist artifacts\win-x64\AI_CAD_Assistant.exe exit /b 1
node runtime\test.mjs || exit /b 1
dotnet run --project tests\Harness --configuration Release -- --fixtures artifacts\harness || exit /b 1
if not exist artifacts\test mkdir artifacts\test
xcopy /E /Y /I artifacts\win-x64 artifacts\test >nul || exit /b 1
cd artifacts\test
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /r:Microsoft.Web.WebView2.Core.dll /r:Microsoft.Web.WebView2.WinForms.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /out:WindowsSmoke.exe ..\..\tests\WindowsSmoke.cs ..\..\tests\BridgeSmoke.cs || exit /b 1
WindowsSmoke.exe
if errorlevel 1 exit /b 1
if not "%GITHUB_ACTIONS%"=="true" exit /b 0

rem The build overwrites dist. Also exercise the matching archive from the
rem checked-out commit, using the same smoke test and a fresh profile.
cd /d "%~dp0.."
git show HEAD:dist/AI_CAD_Assistant-win-x64.zip > artifacts\checked-in.zip || exit /b 1
git show HEAD:dist/SHA256SUMS > artifacts\checked-in.sha || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $zip='artifacts\checked-in.zip'; $h=[System.Security.Cryptography.SHA256]::Create(); $hash=[System.BitConverter]::ToString($h.ComputeHash([System.IO.File]::ReadAllBytes($zip))).Replace('-',''); $h.Dispose(); if ($hash -ne [System.IO.File]::ReadAllText('artifacts\checked-in.sha').Substring(0,64)) { throw 'ZIP digest mismatch' }; [void][System.Reflection.Assembly]::LoadWithPartialName('System.IO.Compression.FileSystem'); [System.IO.Compression.ZipFile]::ExtractToDirectory($zip,'artifacts\published'); if ([System.Diagnostics.FileVersionInfo]::GetVersionInfo([System.IO.Path]::GetFullPath('artifacts\published\AI_CAD_Assistant.exe')).FileVersion -ne [System.Diagnostics.FileVersionInfo]::GetVersionInfo([System.IO.Path]::GetFullPath('artifacts\win-x64\AI_CAD_Assistant.exe')).FileVersion) {exit 2}"
if errorlevel 3 exit /b 1
if errorlevel 2 (
  if "%GITHUB_REF%"=="refs/heads/main" (
    echo Main must include the matching Windows ZIP.
    exit /b 1
  )
  echo Checked-in ZIP is a different release. Only the new build was tested.
  exit /b 0
)
if errorlevel 1 exit /b 1
rem Exercise the published EXE through the official client in a separate test-only npm project.
call npm.cmd --prefix tests\mcp ci --ignore-scripts --no-fund --no-audit || exit /b 1
node tests\mcp\compat.mjs artifacts\published\AI_CAD_Assistant.exe || exit /b 1
copy /Y artifacts\test\WindowsSmoke.exe artifacts\published\ >nul || exit /b 1
cd artifacts\published
echo Testing checked-in ZIP
WindowsSmoke.exe
exit /b %ERRORLEVEL%
