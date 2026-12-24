@echo off
setlocal

cd /d "%~dp0"

if not exist "%~dp0setup_windows.ps1" (
    echo [ERR] setup_windows.ps1 not found in %~dp0
    if /I not "%CI%"=="true" pause
    exit /b 1
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup_windows.ps1" %*
set "EXIT_CODE=%ERRORLEVEL%"

if not "%EXIT_CODE%"=="0" (
    echo.
    echo [ERR] Setup exited with code %EXIT_CODE%.
)

endlocal & exit /b %EXIT_CODE%
