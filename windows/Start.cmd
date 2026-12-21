@echo off
cd /d "%~dp0publish"
if not defined HR_ADMIN_PASSWORD if not exist data\database.json (
  set /p HR_ADMIN_PASSWORD=Admin password for first run (12+ chars^): 
)
start "" http://localhost:5000
InjectionServer.exe --urls http://localhost:5000
