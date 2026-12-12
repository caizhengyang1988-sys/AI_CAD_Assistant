@echo off
setlocal
cd /d "%~dp0"
dotnet restore src\AI_CAD_Assistant.csproj --locked-mode || exit /b 1
dotnet build src\AI_CAD_Assistant.csproj --configuration Release --no-restore --output artifacts\win-x64 || exit /b 1
if not exist dist mkdir dist
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; Compress-Archive -Path 'artifacts\win-x64\*' -DestinationPath 'dist\AI_CAD_Assistant-win-x64.zip' -Force" || exit /b 1
echo Package ready: dist\AI_CAD_Assistant-win-x64.zip
