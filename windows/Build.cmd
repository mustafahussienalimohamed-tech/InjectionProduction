@echo off
cd /d "%~dp0Desktop"
dotnet publish Desktop.csproj -c Release -r win-x64 --self-contained true -o ..\publish
if errorlevel 1 (echo Build failed. Install .NET 8 SDK first. & pause & exit /b 1)
echo Done: windows\publish\InjectionProduction.exe
pause
