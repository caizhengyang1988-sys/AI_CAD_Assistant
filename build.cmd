@echo off
setlocal
cd /d "%~dp0"
dotnet restore src\AI_CAD_Assistant.csproj --locked-mode || exit /b 1
dotnet build src\AI_CAD_Assistant.csproj --configuration Release --no-restore --output artifacts\win-x64 || exit /b 1
if not exist dist mkdir dist
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; Compress-Archive -Path 'artifacts\win-x64\*' -DestinationPath 'dist\AI_CAD_Assistant-win-x64.zip' -Force" || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $z='dist/AI_CAD_Assistant-win-x64.zip'; $h=[System.Security.Cryptography.SHA256]::Create(); $hash=[System.BitConverter]::ToString($h.ComputeHash([IO.File]::ReadAllBytes($z))).Replace('-','').ToLowerInvariant(); $h.Dispose(); [IO.File]::WriteAllText('dist/SHA256SUMS',$hash+'  '+$z+[char]10,[Text.Encoding]::ASCII)" || exit /b 1
echo Package ready: dist\AI_CAD_Assistant-win-x64.zip
