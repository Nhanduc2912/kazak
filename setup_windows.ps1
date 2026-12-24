#Requires -Version 5.1
<#
.SYNOPSIS
    Zero-prerequisite Windows setup script for kazak (Chess Realtime Assistant).
.DESCRIPTION
    Detects or installs .NET 9 SDK, downloads OS/CPU-appropriate Stockfish 17
    (with AVX2 detection and automatic non-AVX2 fallback), builds brain-backend
    and Kazak.Desktop in Release configuration, and generates .env if absent.
#>
[CmdletBinding()]
param(
    [switch]$NonInteractive
)

$ErrorActionPreference = "Stop"
# Disable PowerShell 5.1 progress bar (speeds up Invoke-WebRequest 5-10x and avoids timeouts)
$ProgressPreference = "SilentlyContinue"

# Ensure TLS 1.2+ is enabled for Invoke-WebRequest on Windows 10 PowerShell 5.1
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
} catch { }

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $ScriptDir

# Remove Mark-of-the-Web (Zone.Identifier) when extracted from a downloaded ZIP
try {
    Get-ChildItem -Path $ScriptDir -File -ErrorAction SilentlyContinue | Where-Object {
        $_.Extension -in @(".ps1", ".bat", ".exe", ".dll")
    } | Unblock-File -ErrorAction SilentlyContinue
} catch { }

$IsCiOrNonInteractive = $NonInteractive.IsPresent -or (-not [Environment]::UserInteractive) -or ($env:CI -eq "true")

function Invoke-DownloadWithRetry {
    param(
        [Parameter(Mandatory = $true)][string]$Uri,
        [Parameter(Mandatory = $true)][string]$OutFile,
        [int]$TimeoutSec = 120,
        [int]$MaxAttempts = 3
    )
    $headers = @{ "User-Agent" = "kazak-windows-setup/1.3" }
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        try {
            if (Test-Path $OutFile) {
                Remove-Item -Path $OutFile -Force -ErrorAction SilentlyContinue
            }
            Invoke-WebRequest -Uri $Uri -OutFile $OutFile -Headers $headers -UseBasicParsing -TimeoutSec $TimeoutSec
            if ((Test-Path $OutFile) -and ((Get-Item $OutFile).Length -gt 0)) {
                return
            }
            throw "Downloaded file is missing or empty."
        } catch {
            if (Test-Path $OutFile) {
                Remove-Item -Path $OutFile -Force -ErrorAction SilentlyContinue
            }
            if ($attempt -ge $MaxAttempts) {
                throw
            }
            $delaySec = $attempt * 2
            Write-WARN "Download attempt $attempt/$MaxAttempts failed ($($_.Exception.Message)). Retrying in ${delaySec}s..."
            Start-Sleep -Seconds $delaySec
        }
    }
}

$backendCsprojPath = Join-Path $ScriptDir "brain-backend\brain-backend.csproj"
$packagedBackendSub = Join-Path $ScriptDir "backend\BrainBackend.exe"
$packagedBackendRoot = Join-Path $ScriptDir "BrainBackend.exe"
$IsPackagedRelease = (-not (Test-Path $backendCsprojPath)) -and ((Test-Path $packagedBackendSub) -or (Test-Path $packagedBackendRoot))

function Invoke-PauseIfInteractive {
    if (-not $script:IsCiOrNonInteractive) {
        pause
    }
}

function Write-Step([string]$Msg) {
    Write-Host ""
    Write-Host "==========================================" -ForegroundColor Magenta
    Write-Host "  $Msg" -ForegroundColor Cyan
    Write-Host "==========================================" -ForegroundColor Magenta
}
function Write-OK([string]$Msg)   { Write-Host "[OK]   $Msg" -ForegroundColor Green }
function Write-INFO([string]$Msg) { Write-Host "[INFO] $Msg" -ForegroundColor Cyan }
function Write-WARN([string]$Msg) { Write-Host "[WARN] $Msg" -ForegroundColor Yellow }
function Write-ERR([string]$Msg)  { Write-Host "[ERR]  $Msg" -ForegroundColor Red }

if (-not $IsCiOrNonInteractive) {
    try { Clear-Host } catch { }
}

Write-Host ""
Write-Host "  kazak - Chess Realtime Assistant (Windows Setup)" -ForegroundColor Cyan
Write-Host "  Zero-prerequisite setup for Windows 10 / 11" -ForegroundColor Green
Write-Host ""

# -----------------------------------------------------------------------------
# Step 1: OS & Architecture check
# -----------------------------------------------------------------------------
Write-Step "1/5 - System & Architecture Check"

$OSVersion = [System.Environment]::OSVersion.Version
Write-INFO "Windows version: $($OSVersion.Major).$($OSVersion.Minor) (Build $($OSVersion.Build))"
if ($OSVersion.Major -lt 10) {
    Write-ERR "Windows 10 or newer is required."
    Invoke-PauseIfInteractive
    exit 1
}

$rawArch = $env:PROCESSOR_ARCHITECTURE
if ($env:PROCESSOR_ARCHITEW6432) {
    $rawArch = $env:PROCESSOR_ARCHITEW6432
}
$isArm64 = ($rawArch -match "ARM64")
Write-INFO "Architecture: $rawArch"

# -----------------------------------------------------------------------------
# Step 2: .NET 9 SDK detection & zero-prereq bootstrap
# -----------------------------------------------------------------------------
Write-Step "2/5 - .NET 9 SDK Detection & Bootstrap"

function Find-Dotnet9Exe {
    $candidates = New-Object System.Collections.Generic.List[string]
    $pathCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($pathCmd -and $pathCmd.Source) {
        $candidates.Add($pathCmd.Source)
    }
    $localRepoDotnet = Join-Path $ScriptDir ".dotnet\dotnet.exe"
    if (-not $candidates.Contains($localRepoDotnet)) { $candidates.Add($localRepoDotnet) }

    if ($env:LOCALAPPDATA) {
        $userDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
        if (-not $candidates.Contains($userDotnet)) { $candidates.Add($userDotnet) }
    }
    if ($env:ProgramFiles) {
        $pfDotnet = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
        if (-not $candidates.Contains($pfDotnet)) { $candidates.Add($pfDotnet) }
    }

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) {
            $sdks = & $candidate --list-sdks 2>$null
            if ($LASTEXITCODE -eq 0 -and (($sdks -join "`n") -match "(?m)^9\.")) {
                return $candidate
            }
        }
    }
    return $null
}

$dotnetExe = $null
$usedLocalDotnet = $false

if ($IsPackagedRelease) {
    Write-OK "Packaged release detected (BrainBackend.exe present); skipping .NET 9 SDK bootstrap."
} else {
    $dotnetExe = Find-Dotnet9Exe

    if ($dotnetExe) {
        Write-OK "Found .NET 9 SDK via: $dotnetExe"
    } else {
        Write-INFO ".NET 9 SDK not found. Bootstrapping automatically..."
        $localDotnetDir = Join-Path $ScriptDir ".dotnet"
        $installScriptPath = Join-Path $env:TEMP ("dotnet-install-" + [Guid]::NewGuid().ToString("N") + ".ps1")
        $bootstrapSucceeded = $false

        try {
            Write-INFO "Downloading official dotnet-install.ps1..."
            Invoke-DownloadWithRetry -Uri "https://dot.net/v1/dotnet-install.ps1" -OutFile $installScriptPath -TimeoutSec 60 -MaxAttempts 3
            Unblock-File -Path $installScriptPath -ErrorAction SilentlyContinue
            Write-INFO "Installing .NET 9.0 SDK into $localDotnetDir ..."
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $installScriptPath -Channel 9.0 -InstallDir $localDotnetDir -NoPath
            if (($LASTEXITCODE -eq 0) -and (Test-Path (Join-Path $localDotnetDir "dotnet.exe"))) {
                $bootstrapSucceeded = $true
            }
        } catch {
            Write-WARN "dotnet-install.ps1 bootstrap failed: $_"
        } finally {
            Remove-Item -Path $installScriptPath -ErrorAction SilentlyContinue
        }

        if (-not $bootstrapSucceeded) {
            $wingetCmd = Get-Command winget -ErrorAction SilentlyContinue
            if ($wingetCmd) {
                Write-INFO "Falling back to winget install Microsoft.DotNet.SDK.9..."
                & winget install Microsoft.DotNet.SDK.9 --silent --accept-package-agreements --accept-source-agreements
                $machinePath = [Environment]::GetEnvironmentVariable("PATH", "Machine")
                $userPath = [Environment]::GetEnvironmentVariable("PATH", "User")
                $env:PATH = (@($machinePath, $userPath) | Where-Object { $_ }) -join ";"
            }
        }

        if (Test-Path (Join-Path $localDotnetDir "dotnet.exe")) {
            $env:PATH = "$localDotnetDir;$env:PATH"
            $env:DOTNET_ROOT = $localDotnetDir
            $env:DOTNET_MULTILEVEL_LOOKUP = "0"
            $usedLocalDotnet = $true
        } elseif ($env:ProgramFiles -and (Test-Path (Join-Path $env:ProgramFiles "dotnet\dotnet.exe"))) {
            $pfDir = Join-Path $env:ProgramFiles "dotnet"
            if ($env:PATH -notlike "*$pfDir*") {
                $env:PATH = "$pfDir;$env:PATH"
            }
        }

        $dotnetExe = Find-Dotnet9Exe
        if (-not $dotnetExe) {
            Write-ERR "Failed to install or locate .NET 9 SDK."
            Write-ERR "Install manually from https://dotnet.microsoft.com/download/dotnet/9.0 and re-run SETUP_WINDOWS.bat."
            Invoke-PauseIfInteractive
            exit 1
        }

        if ($dotnetExe -eq (Join-Path $localDotnetDir "dotnet.exe")) {
            $usedLocalDotnet = $true
            $env:DOTNET_ROOT = $localDotnetDir
            $env:DOTNET_MULTILEVEL_LOOKUP = "0"
        }
        Write-OK ".NET 9 SDK ready: $dotnetExe"
    }

    $dotnetDir = Split-Path -Parent $dotnetExe
    if ($env:PATH -notlike "*$dotnetDir*") {
        $env:PATH = "$dotnetDir;$env:PATH"
    }
    if ($dotnetExe -eq (Join-Path $ScriptDir ".dotnet\dotnet.exe")) {
        $usedLocalDotnet = $true
        $env:DOTNET_ROOT = $dotnetDir
        $env:DOTNET_MULTILEVEL_LOOKUP = "0"
    }
}

# -----------------------------------------------------------------------------
# Step 3: Stockfish 17 auto-download with AVX2 detection & UCI smoke test
# -----------------------------------------------------------------------------
Write-Step "3/5 - Stockfish 17 Engine Provisioning"

function Test-StockfishUci([string]$ExePath) {
    if (-not (Test-Path $ExePath)) {
        return $false
    }
    $proc = $null
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $ExePath
        $psi.RedirectStandardInput = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true

        $proc = [System.Diagnostics.Process]::Start($psi)
        $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
        $stderrTask = $proc.StandardError.ReadToEndAsync()
        $proc.StandardInput.WriteLine("uci")
        $proc.StandardInput.WriteLine("quit")
        $proc.StandardInput.Close()

        if (-not $proc.WaitForExit(5000)) {
            try { $proc.Kill() } catch { }
            Write-WARN "Stockfish UCI smoke test timed out after 5s."
            return $false
        }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        $ok = ($proc.ExitCode -eq 0) -and ($stdout -match "uciok")
        if (-not $ok) {
            $errHint = if (-not [string]::IsNullOrWhiteSpace($stderr)) { ($stderr -split "`r?`n" | Select-Object -First 1) } else { "no stderr output" }
            Write-WARN "Stockfish UCI test failed (exit=$($proc.ExitCode)): $errHint"
        }
        return $ok
    } catch {
        Write-WARN "Stockfish UCI test threw an exception (antivirus/Defender may be blocking stockfish.exe): $($_.Exception.Message)"
        if ($proc -and -not $proc.HasExited) {
            try { $proc.Kill() } catch { }
        }
        return $false
    } finally {
        if ($proc) { $proc.Dispose() }
    }
}

function Test-CpuAvx2 {
    try {
        if (-not ("KazakNative.CpuInfo" -as [type])) {
            Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
namespace KazakNative {
    public static class CpuInfo {
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsProcessorFeaturePresent(int ProcessorFeature);
    }
}
"@
        }
        return [KazakNative.CpuInfo]::IsProcessorFeaturePresent(40)
    } catch {
        return $false
    }
}

function Install-StockfishArchive([string]$Url, [string]$DestExe) {
    $guid = [Guid]::NewGuid().ToString("N")
    $zipPath = Join-Path $env:TEMP "stockfish-$guid.zip"
    $tmpDir = Join-Path $env:TEMP "stockfish-extract-$guid"
    try {
        Write-INFO "Downloading Stockfish: $Url"
        Invoke-DownloadWithRetry -Uri $Url -OutFile $zipPath -TimeoutSec 180 -MaxAttempts 3
        New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null
        Expand-Archive -Path $zipPath -DestinationPath $tmpDir -Force
        $exeFound = Get-ChildItem -Path $tmpDir -Recurse -Filter "stockfish*.exe" | Select-Object -First 1
        if ($null -eq $exeFound) {
            throw "stockfish*.exe not found inside archive."
        }
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $DestExe) | Out-Null
        Copy-Item -Path $exeFound.FullName -Destination $DestExe -Force
        Unblock-File -Path $DestExe -ErrorAction SilentlyContinue
    } finally {
        Remove-Item -Path $zipPath -ErrorAction SilentlyContinue
        Remove-Item -Path $tmpDir -Recurse -ErrorAction SilentlyContinue
    }
}

$engineDir = if ($IsPackagedRelease) {
    if (Test-Path $packagedBackendSub) {
        Join-Path $ScriptDir "backend\Engine"
    } else {
        Join-Path $ScriptDir "Engine"
    }
} else {
    Join-Path $ScriptDir "brain-backend\Engine"
}
$stockfishExe = Join-Path $engineDir "stockfish.exe"
$urlAvx2 = "https://github.com/official-stockfish/Stockfish/releases/download/sf_17/stockfish-windows-x86-64-avx2.zip"
$urlBase = "https://github.com/official-stockfish/Stockfish/releases/download/sf_17/stockfish-windows-x86-64.zip"

if ((Test-Path $stockfishExe) -and (Test-StockfishUci $stockfishExe)) {
    Write-OK "Existing stockfish.exe passed UCI smoke test: $stockfishExe"
} else {
    if (Test-Path $stockfishExe) {
        Write-WARN "Existing stockfish.exe failed UCI smoke test; re-downloading..."
        Remove-Item -Path $stockfishExe -Force -ErrorAction SilentlyContinue
    }

    $hasAvx2 = (-not $isArm64) -and (Test-CpuAvx2)
    $primaryUrl = if ($hasAvx2) { $urlAvx2 } else { $urlBase }
    Write-INFO ("AVX2 supported: " + $hasAvx2)

    $stockfishReady = $false
    try {
        Install-StockfishArchive -Url $primaryUrl -DestExe $stockfishExe
        if (Test-StockfishUci $stockfishExe) {
            $stockfishReady = $true
        } elseif ($hasAvx2) {
            Write-WARN "AVX2 Stockfish build failed UCI smoke test; falling back to non-AVX2 build..."
            Remove-Item -Path $stockfishExe -Force -ErrorAction SilentlyContinue
            Install-StockfishArchive -Url $urlBase -DestExe $stockfishExe
            if (Test-StockfishUci $stockfishExe) {
                $stockfishReady = $true
            }
        }
    } catch {
        Write-WARN "Primary Stockfish download failed: $_"
        if ($hasAvx2) {
            try {
                Write-WARN "Attempting non-AVX2 fallback build..."
                Install-StockfishArchive -Url $urlBase -DestExe $stockfishExe
                if (Test-StockfishUci $stockfishExe) {
                    $stockfishReady = $true
                }
            } catch {
                Write-ERR "Fallback Stockfish download failed: $_"
            }
        }
    }

    if (-not $stockfishReady) {
        Write-ERR "Stockfish provisioning failed UCI verification."
        Write-WARN "Download manually from https://github.com/official-stockfish/Stockfish/releases/tag/sf_17 and place stockfish.exe in brain-backend\Engine\"
        Invoke-PauseIfInteractive
        exit 1
    }
    Write-OK "Stockfish 17 installed and verified (uciok): $stockfishExe"
}

# -----------------------------------------------------------------------------
# Step 4: Restore & Build brain-backend & Kazak.Desktop (Release)
# -----------------------------------------------------------------------------
Write-Step "4/5 - Restore & Build brain-backend & Kazak.Desktop (Release)"

if ($IsPackagedRelease) {
    Write-OK "Packaged release binaries already present; skipping dotnet restore/build."
} else {
    $csprojPath = Join-Path $ScriptDir "brain-backend\brain-backend.csproj"
    Write-INFO "Running dotnet restore for brain-backend..."
    & $dotnetExe restore $csprojPath
    if ($LASTEXITCODE -ne 0) {
        Write-ERR "dotnet restore failed for brain-backend."
        Invoke-PauseIfInteractive
        exit 1
    }

    Write-INFO "Running dotnet build -c Release --no-restore for brain-backend..."
    & $dotnetExe build $csprojPath -c Release --no-restore
    if ($LASTEXITCODE -ne 0) {
        Write-ERR "dotnet build failed for brain-backend."
        Invoke-PauseIfInteractive
        exit 1
    }
    Write-OK "brain-backend Release build succeeded."

    $desktopCsprojPath = Join-Path $ScriptDir "desktop-app\Kazak.Desktop\Kazak.Desktop.csproj"
    if (Test-Path $desktopCsprojPath) {
        Write-INFO "Running dotnet restore for Kazak.Desktop..."
        & $dotnetExe restore $desktopCsprojPath
        if ($LASTEXITCODE -ne 0) {
            Write-ERR "dotnet restore failed for Kazak.Desktop."
            Invoke-PauseIfInteractive
            exit 1
        }

        Write-INFO "Running dotnet build -c Release --no-restore for Kazak.Desktop..."
        & $dotnetExe build $desktopCsprojPath -c Release --no-restore
        if ($LASTEXITCODE -ne 0) {
            Write-ERR "dotnet build failed for Kazak.Desktop."
            Invoke-PauseIfInteractive
            exit 1
        }
        Write-OK "Kazak.Desktop Release build succeeded."
    } else {
        Write-WARN "Desktop app project not found at $desktopCsprojPath; skipping desktop build."
    }
}

# -----------------------------------------------------------------------------
# Step 5: Generate .env if absent
# -----------------------------------------------------------------------------
Write-Step "5/5 - Environment Configuration & Summary"

$envFile = Join-Path $ScriptDir ".env"
$envExample = Join-Path $ScriptDir ".env.example"

if (Test-Path $envFile) {
    Write-OK "Existing .env preserved."
} else {
    $localDotnetDir = Join-Path $ScriptDir ".dotnet"
    $lines = New-Object System.Collections.Generic.List[string]
    $hasDotnetRoot = $false
    if (Test-Path $envExample) {
        $exampleLines = Get-Content -Path $envExample
        foreach ($line in $exampleLines) {
            if ($line -match "^Stockfish__EnginePath=") {
                $lines.Add("Stockfish__EnginePath=Engine/stockfish.exe")
            } elseif ($line -match "^DOTNET_ROOT=") {
                $hasDotnetRoot = $true
                if ($usedLocalDotnet -and ($line -match "^DOTNET_ROOT=\s*$")) {
                    $lines.Add("DOTNET_ROOT=$localDotnetDir")
                } else {
                    $lines.Add($line)
                }
            } else {
                $lines.Add($line)
            }
        }
    } else {
        $lines.Add("# kazak environment configuration")
        $lines.Add("Stockfish__EnginePath=Engine/stockfish.exe")
    }
    if ($usedLocalDotnet -and (-not $hasDotnetRoot)) {
        $lines.Add("DOTNET_ROOT=$localDotnetDir")
    }
    [System.IO.File]::WriteAllLines($envFile, $lines, (New-Object System.Text.UTF8Encoding($false)))
    Write-OK "Generated .env at: $envFile"
}

Write-Host ""
Write-Host "Setup complete!" -ForegroundColor Green
Write-Host "  1. Start kazak (Lite or Desktop App): START_HERE.bat" -ForegroundColor Cyan
Write-Host "  2. Stop kazak:                        STOP_HERE.bat" -ForegroundColor Cyan
Write-Host "  3. Chrome Extension:                  chrome://extensions/ -> Load unpacked -> chrome-extension\" -ForegroundColor Cyan
Write-Host ""

Invoke-PauseIfInteractive
