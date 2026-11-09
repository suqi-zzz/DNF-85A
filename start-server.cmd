@echo off
cd /d "%~dp0"
pwsh.exe -NoProfile -File "%~dp0tools\run-native.ps1"
if errorlevel 1 pause
