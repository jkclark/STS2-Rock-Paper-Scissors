@echo off
rem Launches a local multiplayer test of Rock Paper Scissors: a host plus clients, each on its own
rem test profile and log, all with --rps-test (every room is a treasure chest, starting with the
rem first one) and auto-embark, so the run opens straight onto a chest.
rem Usage: launch-test.bat [players] [extra game args]
rem   launch-test.bat                     host + 1 client
rem   launch-test.bat 3                   host + 2 clients
rem   launch-test.bat 2 --rps-test-vote 0 everyone opens the chest and votes for the first relic
rem Extra arguments are passed to every copy. Set STS2_DIR to use a game install other than the
rem default Steam location.

setlocal EnableDelayedExpansion
if "%STS2_DIR%"=="" set "STS2_DIR=C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2"
set "PLAYERS=%~1"
if "%PLAYERS%"=="" set "PLAYERS=2"
set "EXTRA="
shift
:collect
if not "%~1"=="" (
  set "EXTRA=!EXTRA! %1"
  shift
  goto collect
)
set "LOGS=%APPDATA%\SlayTheSpire2\logs"
set "COMMON=--force-steam off --rps-test --rps-test-embark %PLAYERS%%EXTRA%"

cd /d "%STS2_DIR%" || (echo Game not found at "%STS2_DIR%" & exit /b 1)

echo Starting host...
start "" SlayTheSpire2.exe %COMMON% --fastmp host_standard --log-file "%LOGS%\rps_test_host.log"
rem Give the host time to start listening before anyone joins.
timeout /t 8 /nobreak >nul

set /a LAST=%PLAYERS%-1
for /l %%i in (1,1,%LAST%) do (
  echo Starting client %%i000...
  start "" SlayTheSpire2.exe %COMMON% --fastmp join --clientId %%i000 --log-file "%LOGS%\rps_test_client%%i000.log"
  rem Copies starting at the same moment can trip over each other's startup.
  timeout /t 5 /nobreak >nul
)
echo Started %PLAYERS% copies. Logs: %LOGS%\rps_test_*.log
