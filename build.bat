@echo off
setlocal DisableDelayedExpansion
rem Let Windows PowerShell load its own modules when launched from PowerShell 7.
set "PSModulePath="
pushd "%~dp0"
if errorlevel 1 exit /b 1
where dotnet.exe >nul 2>&1
if errorlevel 1 goto no_dotnet
if not defined DprotoDirectory set "DprotoDirectory=%CD%\artifacts\dproto85"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tools\restore-dproto85.ps1" "%DprotoDirectory%"
if errorlevel 1 goto failed
if not defined ClientComponentsDirectory set "ClientComponentsDirectory=%CD%\artifacts\client85-v1.0.12"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tools\restore-dproto85.ps1" "%ClientComponentsDirectory%" -Client
if errorlevel 1 goto failed
dotnet publish "src\Native85Server\Native85Server.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "artifacts\package\Server"
if errorlevel 1 goto failed
if not exist "artifacts\package\Server\start-server.cmd" goto failed
if not exist "artifacts\package\Server\start-client.cmd" goto failed
if exist "artifacts\package\Server\*.dll" (
    echo Unexpected DLL in publish directory. Check artifacts\package\Server for files left by an older build.
    goto failed
)
artifacts\package\Server\Native85Server.exe --check-runtime
if errorlevel 1 goto failed
> "artifacts\package\Server\VERSION.txt" echo local
if errorlevel 1 goto failed
if not exist "artifacts\package\Run\" mkdir "artifacts\package\Run"
if errorlevel 1 goto failed
for %%F in (dbghelp.dll db_ghelp.dll DNFServer.dll DNFServer.ini) do (
    copy /b /y "%ClientComponentsDirectory%\%%F" "artifacts\package\Run\%%F" >nul
    if errorlevel 1 goto failed
)
echo.
echo Game directory overlay ready: "%CD%\artifacts\package"
if /i not "%~1"=="--ci" pause
popd
exit /b 0
:no_dotnet
echo Install the .NET 10 SDK and reopen your terminal.
:failed
echo Build failed. Check the error above and the build requirements in README.md.
if /i not "%~1"=="--ci" pause
popd
exit /b 1
