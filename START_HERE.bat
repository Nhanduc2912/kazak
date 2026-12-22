@echo off
setlocal

cd /d "%~dp0"
set "KAZAK_REPO_ROOT=%CD%"

set "NON_INTERACTIVE=0"
set "MODE="
if /I "%CI%"=="true" set "NON_INTERACTIVE=1"

:parse_args
if "%~1"=="" goto :args_done
if /I "%~1"=="--non-interactive" set "NON_INTERACTIVE=1"
if /I "%~1"=="--lite" set "MODE=lite"
if /I "%~1"=="--app" set "MODE=app"
shift
goto :parse_args
:args_done

echo ===================================================
echo  kazak - Windows Launcher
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

set "PACKAGED_DESKTOP="
if exist "%CD%\Kazak.Desktop.exe" set "PACKAGED_DESKTOP=%CD%\Kazak.Desktop.exe"

set "PACKAGED_BACKEND="
set "PACKAGED_BACKEND_DIR="
if exist "%CD%\backend\BrainBackend.exe" (
    set "PACKAGED_BACKEND=%CD%\backend\BrainBackend.exe"
    set "PACKAGED_BACKEND_DIR=%CD%\backend"
) else if exist "%CD%\BrainBackend.exe" (
    set "PACKAGED_BACKEND=%CD%\BrainBackend.exe"
    set "PACKAGED_BACKEND_DIR=%CD%"
)

set "HAS_PACKAGED=0"
if defined PACKAGED_DESKTOP set "HAS_PACKAGED=1"
if defined PACKAGED_BACKEND set "HAS_PACKAGED=1"

if "%HAS_PACKAGED%"=="0" (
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
)

if defined MODE goto :dispatch_mode
if "%NON_INTERACTIVE%"=="1" (
    set "MODE=lite"
    goto :dispatch_mode
)

set "DEFAULT_CHOICE=1"
if exist ".kazak-launcher" (
    for /f "usebackq tokens=* delims=" %%L in (".kazak-launcher") do (
        if /I "%%~L"=="2" set "DEFAULT_CHOICE=2"
        if /I "%%~L"=="app" set "DEFAULT_CHOICE=2"
        if /I "%%~L"=="1" set "DEFAULT_CHOICE=1"
        if /I "%%~L"=="lite" set "DEFAULT_CHOICE=1"
    )
)

echo.
echo  Select launch mode / Chon che do khoi chay:
echo    [1] Lite - Backend + console log only (lightweight / may yeu)
echo    [2] App  - kazak Desktop App (manages backend automatically)
echo.
choice /C 12 /N /T 10 /D %DEFAULT_CHOICE% /M "Choose [1/2] (auto-selecting %DEFAULT_CHOICE% in 10s): "
if errorlevel 255 goto :choice_default
if errorlevel 2 goto :choice_app
if errorlevel 1 goto :choice_lite
echo Cancelled.
exit /b 130

:choice_default
set "CHOSEN=%DEFAULT_CHOICE%"
goto :save_choice

:choice_app
set "CHOSEN=2"
goto :save_choice

:choice_lite
set "CHOSEN=1"
goto :save_choice

:save_choice
>".kazak-launcher" (echo %CHOSEN%)
if "%CHOSEN%"=="2" (
    set "MODE=app"
) else (
    set "MODE=lite"
)

:dispatch_mode
if /I "%MODE%"=="app" goto :launch_app
goto :launch_lite

:launch_app
echo.
echo Mode: Desktop App ^(Kazak.Desktop^)
if defined PACKAGED_DESKTOP (
    echo [1/1] Starting packaged kazak Desktop App ^(manages backend automatically^)...
    start "" "%PACKAGED_DESKTOP%" --repo-root "%CD%"
    if errorlevel 1 (
        echo [ERR] Failed to start packaged Kazak.Desktop.exe.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
    goto :app_started
)

set "DESKTOP_CSPROJ=desktop-app\Kazak.Desktop\Kazak.Desktop.csproj"
set "DESKTOP_EXE=desktop-app\Kazak.Desktop\bin\Release\net9.0\Kazak.Desktop.exe"

if not exist "%DESKTOP_CSPROJ%" (
    echo [ERR] Desktop app project not found: %DESKTOP_CSPROJ%
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

if not exist "brain-backend\bin\Release\net9.0\BrainBackend.dll" (
    echo [1/3] Building brain-backend ^(Release^)...
    dotnet build "brain-backend\brain-backend.csproj" -c Release
    if errorlevel 1 (
        echo [ERR] brain-backend build failed.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
) else (
    echo [1/3] Using existing Release build of brain-backend.
)

if not exist "%DESKTOP_EXE%" (
    echo [2/3] Building Kazak.Desktop ^(Release^)...
    dotnet build "%DESKTOP_CSPROJ%" -c Release
    if errorlevel 1 (
        echo [ERR] Kazak.Desktop build failed.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
) else (
    echo [2/3] Using existing Release build of Kazak.Desktop.
)

echo [3/3] Starting kazak Desktop App ^(manages backend automatically^)...
start "" "%CD%\%DESKTOP_EXE%" --repo-root "%CD%"
if errorlevel 1 (
    echo [ERR] Failed to start Kazak.Desktop.exe.
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

:app_started
echo.
echo ===================================================
echo  kazak DESKTOP APP LAUNCHED!
echo  The desktop app manages brain-backend automatically.
echo  Backend URL: %ASPNETCORE_URLS%
echo  Stop all:    STOP_HERE.bat
echo ===================================================
endlocal
exit /b 0

:launch_lite
echo.
echo Mode: Lite ^(brain-backend on %ASPNETCORE_URLS%^)
echo [1/3] Stopping any previous kazak instance...
call "%~dp0STOP_HERE.bat" --quiet
timeout /t 1 /nobreak >nul 2>&1 || ping -n 2 127.0.0.1 >nul

if defined PACKAGED_BACKEND (
    echo [2/3] Using packaged BrainBackend binary.
    echo [3/3] Starting packaged Core brain-backend ^(%ASPNETCORE_URLS%^)...
    powershell -NoProfile -ExecutionPolicy Bypass -Command ^
        "$repo = $env:KAZAK_REPO_ROOT;" ^
        "$exe = $env:PACKAGED_BACKEND;" ^
        "$workdir = $env:PACKAGED_BACKEND_DIR;" ^
        "$urls = $env:ASPNETCORE_URLS;" ^
        "$p = Start-Process -FilePath $exe -ArgumentList '--urls',$urls -WorkingDirectory $workdir -PassThru;" ^
        "Set-Content -Path (Join-Path $repo '.backend.pid') -Value $p.Id -Encoding ASCII"
    if errorlevel 1 (
        echo [ERR] Failed to start packaged BrainBackend.exe.
        if "%NON_INTERACTIVE%"=="0" pause
        exit /b 1
    )
    goto :lite_started
)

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

echo [3/3] Starting Core brain-backend ^(%ASPNETCORE_URLS%^)...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "$repo = $env:KAZAK_REPO_ROOT;" ^
    "$proj = Join-Path $repo 'brain-backend\brain-backend.csproj';" ^
    "$urls = $env:ASPNETCORE_URLS;" ^
    "$p = Start-Process -FilePath 'dotnet' -ArgumentList 'run','--no-build','--no-launch-profile','-c','Release','--project',$proj,'--','--urls',$urls -WorkingDirectory $repo -PassThru;" ^
    "Set-Content -Path (Join-Path $repo '.backend.pid') -Value $p.Id -Encoding ASCII"

if errorlevel 1 (
    echo [ERR] Failed to start brain-backend.
    if "%NON_INTERACTIVE%"=="0" pause
    exit /b 1
)

:lite_started

timeout /t 3 /nobreak >nul 2>&1 || ping -n 4 127.0.0.1 >nul

echo.
echo ===================================================
echo  kazak CORE BACKEND STARTED! ^(Lite Mode^)
echo.
echo  Backend URL: %ASPNETCORE_URLS%
echo  Status API:  %ASPNETCORE_URLS%/api/analyze/status
echo  Stop Core:   STOP_HERE.bat
echo.
echo  Chrome Extension:
echo    1. Open chrome://extensions/ and load chrome-extension\
echo    2. Open chess.com or lichess.org and start a game
echo    3. Click the kazak extension icon to confirm "Stockfish Online"
echo ===================================================

if "%NON_INTERACTIVE%"=="0" pause
endlocal
