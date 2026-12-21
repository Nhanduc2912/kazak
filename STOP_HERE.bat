@echo off
setlocal

set "QUIET=0"
if /I "%~1"=="--quiet" set "QUIET=1"
if /I "%~1"=="-q" set "QUIET=1"
if /I "%CI%"=="true" set "QUIET=1"

cd /d "%~dp0"
set "KAZAK_REPO_ROOT=%CD%"

if "%QUIET%"=="0" (
    echo ===================================================
    echo  kazak - Safe Shutdown
    echo ===================================================
)

if exist ".backend.pid" (
    if "%QUIET%"=="0" echo Stopping tracked Core backend PID...
    for /f "usebackq tokens=* delims=" %%P in (".backend.pid") do (
        if not "%%~P"=="" (
            taskkill /PID %%~P /T /F >nul 2>&1
        )
    )
    del /f /q ".backend.pid" >nul 2>&1
)

if exist ".kazak.pids" (
    if "%QUIET%"=="0" echo Stopping tracked optional module PIDs...
    for /f "usebackq tokens=* delims=" %%P in (".kazak.pids") do (
        if not "%%~P"=="" (
            taskkill /PID %%~P /T /F >nul 2>&1
        )
    )
    del /f /q ".kazak.pids" >nul 2>&1
)

if "%QUIET%"=="0" echo Cleaning up stray kazak processes ^(scoped to this directory^)...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "$repoRoot = [IO.Path]::GetFullPath($env:KAZAK_REPO_ROOT).TrimEnd('\') + '\';" ^
    "$repoEngine = [IO.Path]::GetFullPath((Join-Path $repoRoot 'brain-backend\Engine'));" ^
    "$procs = Get-CimInstance Win32_Process -ErrorAction SilentlyContinue;" ^
    "foreach ($p in $procs) {" ^
    "  $name = [string]$p.Name;" ^
    "  $cmd = [string]$p.CommandLine;" ^
    "  $exe = [string]$p.ExecutablePath;" ^
    "  if ($name -ieq 'BrainBackend.exe' -and $exe -and $exe.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {" ^
    "    Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue;" ^
    "  } elseif ($name -ieq 'Kazak.Desktop.exe' -and $exe -and $exe.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {" ^
    "    Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue;" ^
    "  } elseif ($name -ieq 'dotnet.exe' -and $cmd -and ($cmd.IndexOf($repoRoot, [StringComparison]::OrdinalIgnoreCase) -ge 0) -and ($cmd -match 'brain-backend|BrainBackend')) {" ^
    "    Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue;" ^
    "  } elseif ($name -ieq 'stockfish.exe' -and $exe -and $exe.StartsWith($repoEngine, [StringComparison]::OrdinalIgnoreCase)) {" ^
    "    Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue;" ^
    "  }" ^
    "}" >nul 2>&1

if "%QUIET%"=="0" (
    echo ===================================================
    echo  All kazak services stopped safely.
    echo ===================================================
    pause
)

endlocal
