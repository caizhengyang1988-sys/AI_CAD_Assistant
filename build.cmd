@echo off
setlocal
cd /d "%~dp0"
dotnet restore src\AI_CAD_Assistant.csproj --locked-mode || exit /b 1
dotnet build src\AI_CAD_Assistant.csproj --configuration Release --no-restore --output artifacts\win-x64 || exit /b 1
if not exist dist mkdir dist
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; Compress-Archive -Path 'artifacts\win-x64\*' -DestinationPath 'dist\AI_CAD_Assistant-win-x64.zip' -Force" || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $z='dist/AI_CAD_Assistant-win-x64.zip'; $hash=(Get-FileHash -Path $z -Algorithm SHA256).Hash.ToLowerInvariant(); Set-Content -Path 'dist/SHA256SUMS' -Encoding ascii -Value ($hash + '  ' + $z)" || exit /b 1
echo Package ready: dist\AI_CAD_Assistant-win-x64.zip
