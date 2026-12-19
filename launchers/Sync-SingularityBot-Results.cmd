@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\tools\Sync-LocalMatchResults.ps1"
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo Results sync stopped or failed. Review the PowerShell output above.
pause
exit /b %result%
