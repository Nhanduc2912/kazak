@echo off
setlocal

cd /d "%~dp0"

set "NON_INTERACTIVE=0"
if /I "%~1"=="--non-interactive" set "NON_INTERACTIVE=1"
if /I "%CI%"=="true" set "NON_INTERACTIVE=1"

echo ===================================================
echo  kazak - Core Launcher (brain-backend on port 5000)
echo ===================================================

if exist ".env" (
    for /f "usebackq eol=# tokens=1,* delims==" %%A in (".env") do (
        if not "%%~A"=="" (
            set "%%~A=%%~B"
        )
    )
)

if exist "%CD%\.dotnet\dotnet.exe" (
    set "DOTNET_ROOT=%CD%\.dotnet"
    set "PATH=%CD%\.dotnet;%PATH%"
) else (
    where dotnet >nul 2>&1
    if errorlevel 1 (
        if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" (
            set "PATH=%LOCALAPPDATA%\Microsoft\dotnet;%PATH%"
        )
    )
)

where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERR] .NET 9 SDK not found. Run setup_windows.ps1 first.
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

if not defined ASPNETCORE_URLS (
    set "ASPNETCORE_URLS=http://localhost:5000"
)

echo [1/3] Stopping any previous kazak instance...
call "%~dp0STOP_HERE.bat" --quiet
timeout /t 1 /nobreak >nul

if not exist "brain-backend\bin\Release\net9.0\BrainBackend.dll" (
    echo [2/3] Building brain-backend ^(Release^)...
    dotnet build "brain-backend\brain-backend.csproj" -c Release
    if errorlevel 1 (
        echo [ERR] Build failed.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
) else (
    echo [2/3] Using existing Release build of brain-backend.
)

echo [3/3] Starting Core brain-backend ^(http://localhost:5000^)...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "$p = Start-Process -FilePath 'dotnet' -ArgumentList 'run','--no-build','--no-launch-profile','-c','Release','--project','brain-backend\brain-backend.csproj' -WorkingDirectory '%CD%' -PassThru;" ^
    "Set-Content -Path '.backend.pid' -Value $p.Id -Encoding ASCII"

if errorlevel 1 (
    echo [ERR] Failed to start brain-backend.
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

timeout /t 3 /nobreak >nul

echo.
echo ===================================================
echo  kazak CORE BACKEND STARTED!
echo.
echo  Backend URL: http://localhost:5000
echo  Status API:  http://localhost:5000/api/analyze/status
echo  Stop Core:   STOP_HERE.bat
echo.
echo  Chrome Extension:
echo    1. Open chrome://extensions/ and load chrome-extension\
echo    2. Open chess.com and start a game
echo    3. Click the kazak extension icon to confirm "Stockfish Online"
echo ===================================================

if "%NON_INTERACTIVE%"=="0" pause
endlocal
