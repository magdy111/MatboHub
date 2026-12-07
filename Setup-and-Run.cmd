@echo off
setlocal EnableExtensions
title MatboHub - setup and run

set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"
set "PROJ=%ROOT%\src\MatboHub.Windows\MatboHub.Windows.csproj"
set "OUT=%ROOT%\publish"
set "LOG=%ROOT%\setup-log.txt"

type nul >>"%LOG%" 2>nul
if not exist "%LOG%" set "LOG=%TEMP%\matbohub-setup-log.txt"

rem Keep one previous run for reference and start this run with a clean log,
rem so the errors printed at the end belong to this run only.
if exist "%LOG%" move /y "%LOG%" "%LOG%.previous" >nul 2>&1
type nul >>"%LOG%" 2>nul

>>"%LOG%" echo.
>>"%LOG%" echo ==================== %DATE% %TIME% ====================
>>"%LOG%" echo Folder: %ROOT%

echo.
call :say "MatboHub - setup and run"
call :say "========================"
call :say ""

if not exist "%PROJ%" (
  call :say "ERROR: MatboHub.Windows.csproj was not found next to this file."
  call :say "Extract the whole zip first, then double-click this file inside the folder."
  goto :end_fail
)

call :say "[1/4] Looking for the .NET 10 SDK..."
call :resolve
if defined DOTNET goto :build

call :install
call :resolve
if not defined DOTNET goto :fail_install

:build
call :say "      Using %DOTNET%"
call :say ""
call :say "[2/4] Building. The first build downloads packages, so give it a few minutes..."
"%DOTNET%" publish "%PROJ%" -c Release -o "%OUT%" >>"%LOG%" 2>&1
if errorlevel 1 goto :fail_build
if not exist "%OUT%\MatboHub.exe" goto :fail_build
call :say "      Build finished."
call :say ""
set "DLLCOUNT=0"
for /f %%c in ('dir /b "%OUT%\*.dll" 2^>nul ^| find /c /v ""') do set "DLLCOUNT=%%c"
call :say "      Publish folder: %DLLCOUNT% dll files."

rem Known Windows App SDK bug: dotnet publish forgets the app PRI for unpackaged apps,
rem and without it the app dies at startup. Copy it over from the build output.
if not exist "%OUT%\resources.pri" (
  for /f "delims=" %%f in ('dir /s /b "%ROOT%\src\MatboHub.Windows\bin\resources.pri" 2^>nul') do copy /y "%%f" "%OUT%\resources.pri" >nul 2>&1
)
if not exist "%OUT%\resources.pri" (
  for /f "delims=" %%f in ('dir /s /b "%ROOT%\src\MatboHub.Windows\bin\MatboHub.pri" 2^>nul') do copy /y "%%f" "%OUT%\resources.pri" >nul 2>&1
)
if exist "%OUT%\resources.pri" (
  call :say "      resources.pri: present."
) else (
  call :say "      resources.pri: MISSING. XAML will probably fail to load."
)
call :say ""

rem ---- Windows App Runtime 2.7 -------------------------------------------------
rem This build is framework-dependent: WinUI itself lives in the Windows App Runtime,
rem which is installed on the machine instead of inside the publish folder.
rem Automatic here, but not smaller: it is a one-time download of about 120 MB.
call :say "[3/4] Checking the Windows App Runtime..."
call :runtime_ready
if not errorlevel 1 goto :runtime_ok
call :say "      Not installed. Getting it now, one time, about 120 MB."
call :install_runtime
call :runtime_ready
if errorlevel 1 goto :fail_runtime
call :say "      Windows App Runtime 2.7: installed."
goto :runtime_ok2
:runtime_ok
call :say "      Windows App Runtime 2.7: already present."
:runtime_ok2
call :say ""

call :say "[4/4] Starting MatboHub in this window."
call :say "      This window stays busy until MatboHub closes."
call :say "      If nothing appears after a minute, close this window and send me the log."
call :say ""

"%OUT%\MatboHub.exe"
set "APPCODE=%ERRORLEVEL%"

call :say ""
call :say "MatboHub exited with code %APPCODE%."
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\explain-exit.ps1" -Code %APPCODE%
call :say ""
if not "%APPCODE%"=="0" goto :fail_launch

call :say "If you did not see the MatboHub window and its icon near the clock,"
call :say "send me these two files:"
call :say "  %LOG%"
call :say "  %USERPROFILE%\Documents\Instinct Logs\hub.log"
goto :end_ok

:install
call :say "      Not found. Installing it now."
where winget >nul 2>&1
if errorlevel 1 goto :install_script
call :say "      Windows may ask for permission. Click Yes."
call :say "      This can take a few minutes..."
winget install --id Microsoft.DotNet.SDK.10 -e --source winget --accept-package-agreements --accept-source-agreements >>"%LOG%" 2>&1
call :resolve
if defined DOTNET exit /b 0
call :say "      winget did not finish it. Trying a per-user install with no admin rights..."
:install_script
call :say "      Downloading the .NET installer..."
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\install-dotnet.ps1" >>"%LOG%" 2>&1
call :resolve
exit /b 0

:resolve
set "DOTNET="
call :try "dotnet"
if defined DOTNET exit /b 0
call :try "%ProgramFiles%\dotnet\dotnet.exe"
if defined DOTNET exit /b 0
call :try "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe"
exit /b 0

:try
set "CAND=%~1"
if /i "%CAND%"=="dotnet" (
  where dotnet >nul 2>&1
  if errorlevel 1 exit /b 0
) else (
  if not exist "%CAND%" exit /b 0
)
"%CAND%" --list-sdks 2>nul | findstr /b /c:"10." >nul
if errorlevel 1 exit /b 0
set "DOTNET=%CAND%"
exit /b 0

rem ---- runtime helpers --------------------------------------------------------
:runtime_ready
powershell -NoProfile -ExecutionPolicy Bypass -Command "if (Get-AppxPackage -Name 'Microsoft.WindowsAppRuntime.2.7*') { exit 0 } else { exit 1 }" >nul 2>&1
exit /b %ERRORLEVEL%

:install_runtime
set "RTURL=https://aka.ms/windowsappsdk/2.7/2.7.0/windowsappruntimeinstall-x64.exe"
set "RTEXE=%LOCALAPPDATA%\MatboHub\cache\WindowsAppRuntimeInstall-x64.exe"
where winget >nul 2>&1
if errorlevel 1 goto :runtime_download
call :say "      Trying winget first. This can take a few minutes..."
winget install --id Microsoft.WindowsAppRuntime.2 -e --source winget --accept-package-agreements --accept-source-agreements >>"%LOG%" 2>&1
call :runtime_ready
if not errorlevel 1 exit /b 0
call :say "      winget did not finish it. Downloading the installer instead..."
:runtime_download
if not exist "%LOCALAPPDATA%\MatboHub\cache" mkdir "%LOCALAPPDATA%\MatboHub\cache" >nul 2>&1
set "RTSIZE="
if exist "%RTEXE%" for %%s in ("%RTEXE%") do set "RTSIZE=%%~zs"
if "%RTSIZE%"=="125486904" (
  call :say "      Already downloaded, reusing it."
  goto :runtime_run
)
where curl >nul 2>&1
if errorlevel 1 goto :runtime_ps_download
call :say "      Downloading. It resumes if the connection drops."
curl.exe -L -C - --retry 2 -o "%RTEXE%" "%RTURL%"
if errorlevel 1 goto :runtime_download_failed
goto :runtime_run
:runtime_ps_download
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ProgressPreference='Continue'; try { Invoke-WebRequest -Uri '%RTURL%' -OutFile '%RTEXE%' -UseBasicParsing } catch { exit 1 }"
if errorlevel 1 goto :runtime_download_failed
:runtime_run
if not exist "%RTEXE%" goto :runtime_download_failed
call :say "      Installing the runtime quietly..."
"%RTEXE%" --quiet >>"%LOG%" 2>&1
call :runtime_ready
if not errorlevel 1 exit /b 0
call :say "      That needs admin. Windows will ask once, click Yes."
powershell -NoProfile -ExecutionPolicy Bypass -Command "try { $p = Start-Process -FilePath '%RTEXE%' -ArgumentList '--quiet' -Verb RunAs -Wait -PassThru; exit $p.ExitCode } catch { exit 1 }"
set "RTCODE=%ERRORLEVEL%"
call :runtime_ready
if not errorlevel 1 exit /b 0
call :say "      The installer returned %RTCODE%."
exit /b 1
:runtime_download_failed
call :say "      The download did not finish."
exit /b 1

:fail_runtime
call :say ""
call :say "ERROR: MatboHub cannot start without the Windows App Runtime 2.7."
call :say "It is a one-time download of about 120 MB. Automatic, not smaller."
call :say "If you are offline, run this again when you have a connection. Or get it by hand:"
call :say "  %RTURL%"
call :say "Run that file once, then double-click this file again."
goto :end_fail

:say
echo(%~1
>>"%LOG%" echo(%~1
exit /b 0

:fail_install
call :say ""
call :say "ERROR: the .NET 10 SDK could not be installed automatically."
call :say "Install it by hand, then run this file again:"
call :say "    winget install --id Microsoft.DotNet.SDK.10 -e"
goto :end_fail

:fail_build
call :say ""
call :say "ERROR: the build failed. The first compiler errors are below."
findstr /i /c:"error CS" /c:"error WMC" /c:"error MSB" "%LOG%" > "%TEMP%\matbohub-errors.txt" 2>nul
if exist "%TEMP%\matbohub-errors.txt" type "%TEMP%\matbohub-errors.txt"
call :say ""
call :say "Send me setup-log.txt and I will fix it."
goto :end_fail

:fail_launch
call :say "MatboHub closed with an error, so something went wrong."
call :say ""
if exist "%LOCALAPPDATA%\MatboHub\startup-error.txt" (
  call :say "MatboHub wrote this error report:"
  echo ------------------------------------------------------------
  type "%LOCALAPPDATA%\MatboHub\startup-error.txt"
  echo ------------------------------------------------------------
  call :say ""
)
if exist "%USERPROFILE%\Documents\Instinct Logs\hub.log" (
  call :say "Last lines of the app log:"
  echo ------------------------------------------------------------
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -LiteralPath '%USERPROFILE%\Documents\Instinct Logs\hub.log' -Tail 25"
  echo ------------------------------------------------------------
) else (
  call :say "No app log exists, so MatboHub stopped before it could write anything."
)
call :say ""
call :say "Send me setup-log.txt, plus startup-error.txt and hub.log if they exist."
goto :end_fail

:end_fail
echo.
echo ------------------------------------------------------------
echo Log file: %LOG%
echo ------------------------------------------------------------
pause
exit /b 1

:end_ok
echo.
echo ------------------------------------------------------------
echo Done.
echo ------------------------------------------------------------
pause
exit /b 0
