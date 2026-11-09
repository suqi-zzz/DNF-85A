@echo off
setlocal

set "DOTNET=dotnet"
if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"

"%DOTNET%" build src\Native85Server\Native85Server.csproj -c Release
if errorlevel 1 goto failed

echo.
echo Build succeeded.
echo Output: src\Native85Server\bin\Release\net10.0\
echo Native85Server is the independent Windows mainline.
echo.
echo A21 experiment projects are archived and are not built here.
pause
exit /b 0

:failed
echo.
echo Build failed. Please install the .NET SDK, then run build.bat again.
echo Download: https://aka.ms/dotnet-download
pause
exit /b 1
