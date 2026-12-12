@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\tools\Run-LocalMatch.ps1" -Mode Assistant
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo SingularityBot run stopped or failed. Review the PowerShell output above.
pause
exit /b %result%
