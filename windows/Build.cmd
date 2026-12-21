@echo off
cd /d "%~dp0..\server"
dotnet publish Server.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o ..\windows\publish
if errorlevel 1 (echo Build failed. Install .NET 8 SDK first. & pause & exit /b 1)
echo Done: windows\publish\InjectionServer.exe
pause
