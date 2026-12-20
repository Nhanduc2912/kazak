@echo off
setlocal

cd /d "%~dp0.."

set "NON_INTERACTIVE=0"
if /I "%~1"=="--non-interactive" set "NON_INTERACTIVE=1"
if /I "%CI%"=="true" set "NON_INTERACTIVE=1"

echo ===================================================
echo  kazak - Mock Optional Modules Launcher
echo  (Core brain-backend + overlay-ui dev + mock_vision)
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

where npm >nul 2>&1
if errorlevel 1 (
    echo [ERR] Node.js / npm not found. Install Node.js 20+ to use overlay-ui.
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

if not defined ASPNETCORE_URLS (
    set "ASPNETCORE_URLS=http://localhost:5000"
)

echo [1/5] Stopping any previous kazak processes...
call "%~dp0..\STOP_HERE.bat" --quiet
timeout /t 1 /nobreak >nul

if exist ".kazak.pids" del /f /q ".kazak.pids" >nul 2>&1

if not exist "brain-backend\bin\Release\net9.0\BrainBackend.dll" (
    echo [2/5] Building brain-backend ^(Release^)...
    dotnet build "brain-backend\brain-backend.csproj" -c Release
    if errorlevel 1 (
        echo [ERR] brain-backend build failed.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
) else (
    echo [2/5] Using existing Release build of brain-backend.
)

if not exist "overlay-ui\node_modules" (
    echo [3/5] Installing overlay-ui dependencies on demand...
    pushd "overlay-ui"
    call npm install
    if errorlevel 1 (
        popd
        echo [ERR] npm install failed in overlay-ui.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
    popd
) else (
    echo [3/5] overlay-ui dependencies ready.
)

if not exist "vision-module\venv\Scripts\python.exe" (
    echo [4/5] Creating vision-module Python venv on demand...
    where python >nul 2>&1
    if errorlevel 1 (
        echo [ERR] Python not found on PATH. Install Python 3.11+ for vision-module.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
    pushd "vision-module"
    python -m venv venv
    if errorlevel 1 (
        popd
        echo [ERR] Failed to create Python venv.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
    venv\Scripts\python.exe -m pip install -r requirements.txt
    if errorlevel 1 (
        popd
        echo [ERR] Failed to install vision-module Python dependencies.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
    popd
) else (
    echo [4/5] vision-module Python venv ready.
)

echo [5/5] Starting brain-backend, overlay-ui dev, and mock_vision...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "$b = Start-Process -FilePath 'dotnet' -ArgumentList 'run','--no-build','--no-launch-profile','-c','Release','--project','brain-backend\brain-backend.csproj' -WorkingDirectory '%CD%' -PassThru;" ^
    "Set-Content -Path '.backend.pid' -Value $b.Id -Encoding ASCII;" ^
    "Add-Content -Path '.kazak.pids' -Value $b.Id -Encoding ASCII;" ^
    "Start-Sleep -Seconds 3;" ^
    "$u = Start-Process -FilePath 'cmd.exe' -ArgumentList '/k','npm run dev' -WorkingDirectory (Join-Path '%CD%' 'overlay-ui') -PassThru;" ^
    "Add-Content -Path '.kazak.pids' -Value $u.Id -Encoding ASCII;" ^
    "Start-Sleep -Seconds 2;" ^
    "$v = Start-Process -FilePath (Join-Path '%CD%' 'vision-module\venv\Scripts\python.exe') -ArgumentList 'mock_vision.py' -WorkingDirectory (Join-Path '%CD%' 'vision-module') -PassThru;" ^
    "Add-Content -Path '.kazak.pids' -Value $v.Id -Encoding ASCII"

if errorlevel 1 (
    echo [ERR] Failed to launch mock stack.
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

echo.
echo ===================================================
echo  kazak MOCK STACK STARTED!
echo  Backend:     http://localhost:5000
echo  Overlay UI:  http://localhost:5173
echo  Mock Vision: vision-module/mock_vision.py
echo  Stop all:    STOP_HERE.bat
echo ===================================================

if "%NON_INTERACTIVE%"=="0" pause
endlocal
