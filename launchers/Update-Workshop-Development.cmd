@echo off
setlocal
set "SCRIPT=%~dp0..\tools\Update-WorkshopDevelopmentBranches.ps1"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%"
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo Some repositories could not be updated. Review the report above.
pause
exit /b %result%
