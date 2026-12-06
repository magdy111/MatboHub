@echo off
setlocal EnableExtensions
title Transfer - build and run

set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"
set "PROJ=%ROOT%\Transfer.Native.csproj"
set "OUT=%ROOT%\publish"
set "LOG=%ROOT%\build-log.txt"

if exist "%LOG%" move /y "%LOG%" "%LOG%.previous" >nul 2>&1
type nul >>"%LOG%" 2>nul

echo.
echo Transfer - build and run
echo ========================
echo.

if not exist "%PROJ%" (
  echo ERROR: Transfer.Native.csproj was not found next to this file.
  echo Extract the whole zip first, then double-click this file inside the folder.
  goto end_fail
)

set "DOTNET="
where dotnet >nul 2>&1 && set "DOTNET=dotnet"
if not defined DOTNET if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if not defined DOTNET (
  echo [1/3] .NET SDK not found. Installing the .NET 10 SDK...
  powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\install-dotnet.ps1" >>"%LOG%" 2>&1
  if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
)
if not defined DOTNET (
  echo ERROR: could not install the .NET SDK. The log is next to this file.
  goto end_fail
)

echo [2/3] Building...
"%DOTNET%" build "%PROJ%" -c Release -r win-x64 --self-contained false -o "%OUT%" >>"%LOG%" 2>&1
if errorlevel 1 (
  echo.
  echo BUILD FAILED. The errors are at the end of build-log.txt:
  echo.
  powershell -NoProfile -Command "Get-Content '%LOG%' -Tail 40"
  goto end_fail
)

echo [3/3] Starting Transfer...
start "" "%OUT%\Transfer.exe"
echo.
echo Done. The window should be open, and the icon should be in the tray.
goto end_ok

:end_fail
echo.
pause
exit /b 1

:end_ok
timeout /t 4 >nul
exit /b 0
