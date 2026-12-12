@echo off
setlocal
cd /d "%~dp0"
rem Armor Set Studio: adds and edits your own Catacombs armor sets (client textures and the Bounty Reskin Master).
if not exist "%~dp0runtime\armor-set-studio\ArmorSetStudio.exe" (
  echo Armor Set Studio is not installed: install the dashboard component.
  pause
  exit /b 1
)
start "" "%~dp0runtime\armor-set-studio\ArmorSetStudio.exe"
