@echo off
cd /d "%~dp0"
dotnet publish InjectionProduction.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
if errorlevel 1 (echo Build failed. Install .NET 8 SDK first. & pause & exit /b 1)
echo EXE is in the publish folder.
pause
