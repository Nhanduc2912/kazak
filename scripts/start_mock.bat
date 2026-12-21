@echo off
setlocal

cd /d "%~dp0.."
set "KAZAK_REPO_ROOT=%CD%"

set "NON_INTERACTIVE=0"
if /I "%~1"=="--non-interactive" set "NON_INTERACTIVE=1"
if /I "%CI%"=="true" set "NON_INTERACTIVE=1"

echo ===================================================
echo  kazak - Mock Vision Stack Launcher
echo  (Core brain-backend + mock_vision)
echo ===================================================

set "PRESET_URLS=%ASPNETCORE_URLS%"
if exist ".env" (
    for /f "usebackq eol=# tokens=1,* delims==" %%A in (".env") do (
        if not "%%~A"=="" (
            set "%%~A=%%~B"
        )
    )
)
if defined PRESET_URLS set "ASPNETCORE_URLS=%PRESET_URLS%"

if not defined ASPNETCORE_URLS (
    set "ASPNETCORE_URLS=http://localhost:5000"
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

echo [1/4] Stopping any previous kazak processes...
call "%~dp0..\STOP_HERE.bat" --quiet
timeout /t 1 /nobreak >nul 2>&1 || ping -n 2 127.0.0.1 >nul

if exist ".kazak.pids" del /f /q ".kazak.pids" >nul 2>&1

if not exist "brain-backend\bin\Release\net9.0\BrainBackend.dll" (
    echo [2/4] Building brain-backend ^(Release^)...
    dotnet build "brain-backend\brain-backend.csproj" -c Release
    if errorlevel 1 (
        echo [ERR] brain-backend build failed.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
) else (
    echo [2/4] Using existing Release build of brain-backend.
)

if not exist "vision-module\venv\Scripts\python.exe" (
    echo [3/4] Creating vision-module Python venv on demand...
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
    echo [3/4] vision-module Python venv ready.
)

echo [4/4] Starting brain-backend and mock_vision...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "$repo = $env:KAZAK_REPO_ROOT;" ^
    "$proj = Join-Path $repo 'brain-backend\brain-backend.csproj';" ^
    "$urls = $env:ASPNETCORE_URLS;" ^
    "$b = Start-Process -FilePath 'dotnet' -ArgumentList 'run','--no-build','--no-launch-profile','-c','Release','--project',$proj,'--','--urls',$urls -WorkingDirectory $repo -PassThru;" ^
    "Set-Content -Path (Join-Path $repo '.backend.pid') -Value $b.Id -Encoding ASCII;" ^
    "Add-Content -Path (Join-Path $repo '.kazak.pids') -Value $b.Id -Encoding ASCII;" ^
    "Start-Sleep -Seconds 3;" ^
    "$v = Start-Process -FilePath (Join-Path $repo 'vision-module\venv\Scripts\python.exe') -ArgumentList 'mock_vision.py' -WorkingDirectory (Join-Path $repo 'vision-module') -PassThru;" ^
    "Add-Content -Path (Join-Path $repo '.kazak.pids') -Value $v.Id -Encoding ASCII"

if errorlevel 1 (
    echo [ERR] Failed to launch mock vision stack.
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

echo.
echo ===================================================
echo  kazak MOCK VISION STACK STARTED!
echo  Backend:     %ASPNETCORE_URLS%
echo  Mock Vision: vision-module/mock_vision.py
echo  Stop all:    STOP_HERE.bat
echo ===================================================

if "%NON_INTERACTIVE%"=="0" pause
endlocal
