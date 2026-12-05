@echo off
setlocal DisableDelayedExpansion
set "server=%~dp0Native85Server.exe"
if not exist "%server%" set "server=%~dp0artifacts\package\Server\Native85Server.exe"
if not exist "%server%" (
    echo Native85Server.exe is missing. Run build.bat or extract the Windows x64 build first.
    pause
    exit /b 1
)
"%server%" --launch-client %*
set "status=%errorlevel%"
if not "%status%"=="0" if "%~1"=="" pause
exit /b %status%
