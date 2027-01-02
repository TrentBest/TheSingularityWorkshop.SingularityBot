@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\tools\Sync-LatestLocalMatchResults.ps1"
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo Results sync failed. Copy the full output and the log path above into ChatGPT.
if "%result%"=="0" echo Latest match diagnostics were published to remote development.
pause
exit /b %result%
