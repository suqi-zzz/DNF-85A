@echo off
cd /d "%~dp0"
if "%~1"=="" (
    pwsh.exe -NoProfile -File "%~dp0tools\run-native.ps1" -Client
) else (
    pwsh.exe -NoProfile -File "%~dp0tools\run-native.ps1" -ClientPath "%~1"
)
if errorlevel 1 pause
