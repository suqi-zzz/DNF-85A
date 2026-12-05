@echo off
setlocal DisableDelayedExpansion
pushd "%~dp0"
if errorlevel 1 exit /b 1
where dotnet.exe >nul 2>&1
if errorlevel 1 goto no_dotnet
if not defined DprotoDirectory set "DprotoDirectory=%CD%\artifacts\dproto85"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tools\restore-dproto85.ps1" "%DprotoDirectory%"
if errorlevel 1 goto failed
dotnet publish "src\Native85Server\Native85Server.csproj" -c Release -r win-x64 --self-contained true -o "artifacts\package\Server"
if errorlevel 1 goto failed
if not exist "artifacts\package\Server\start-server.cmd" goto failed
if not exist "artifacts\package\Server\start-client.cmd" goto failed
artifacts\package\Server\Native85Server.exe --check-runtime
if errorlevel 1 goto failed
> "artifacts\package\Server\VERSION.txt" echo local
if errorlevel 1 goto failed
echo.
echo Package ready: "%CD%\artifacts\package\Server"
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
