@echo off
rem Opens ITACHI. If it is already open, this brings its cockpit back.
cd /d "%~dp0"
if exist "D:\Tools\dotnet\dotnet.exe" (
    set "DOTNET_ROOT=D:\Tools\dotnet"
    set "PATH=D:\Tools\dotnet;%PATH%"
)
if not exist "dist\v2\ItachiSpatial.exe" (echo ITACHI henuz derlenmedi. Once setup.ps1 calistirin. & pause & exit /b 1)
tasklist /fi "imagename eq Itachi.exe" | find /i "Itachi.exe" >nul && "dist\app\itachi-cli.exe" quit >nul
start "" "dist\v2\ItachiSpatial.exe"
