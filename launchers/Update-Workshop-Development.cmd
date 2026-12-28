@echo off
setlocal
set "REPO=%~dp0.."
for %%I in ("%REPO%") do set "REPO=%%~fI"

rem Bootstrap the updater from origin/development so this command can repair
rem an out-of-date or damaged local updater instead of executing stale code.
git -C "%REPO%" fetch origin +refs/heads/development:refs/remotes/origin/development
if errorlevel 1 (
    echo [UPDATE STOPPED] Could not fetch origin/development.
    pause
    exit /b 1
)

set "SCRIPT=%TEMP%\WorkshopDevelopmentUpdater-%RANDOM%-%RANDOM%.ps1"
git -C "%REPO%" show origin/development:tools/Update-WorkshopDevelopmentBranches.ps1 > "%SCRIPT%"
if errorlevel 1 (
    echo [UPDATE STOPPED] Could not retrieve the updater from origin/development.
    if exist "%SCRIPT%" del "%SCRIPT%"
    pause
    exit /b 1
)

powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" -SourceRoot "%REPO%\.."
set "result=%ERRORLEVEL%"
del "%SCRIPT%" >nul 2>nul
echo.
if not "%result%"=="0" echo Some repositories could not be updated. Review the report above.
pause
exit /b %result%
