#Requires -Version 5.1
<#
.SYNOPSIS
    Packages a ready-to-run Windows release archive and Chrome extension zip for kazak.
.DESCRIPTION
    Publishes brain-backend (backend\) and Kazak.Desktop (root) in Release configuration,
    stages launcher scripts, license notices, and clean chrome-extension files,
    excludes Stockfish binaries from the MIT archive (provisioned by setup_windows.ps1),
    Produces the Windows portable zip archive, compiles the native Windows installer
    (kazak-Setup-<tag>-win-x64.exe) when Inno Setup 6 (ISCC.exe) is available,
    packages the Chrome extension zip, and writes SHA256SUMS.txt.
#>
[CmdletBinding()]
param(
    [string]$Version = "",
    [string]$OutputDir = "artifacts",
    [string]$Runtime = "win-x64",
    [bool]$SelfContained = $true,
    [Nullable[bool]]$BuildInstaller = $null,
    [switch]$SkipExtensionZip
)

$ErrorActionPreference = "Stop"

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = Split-Path -Parent $ScriptDir
Set-Location $RepoRoot

function Write-Info([string]$Msg) { Write-Host "[INFO] $Msg" -ForegroundColor Cyan }
function Write-Ok([string]$Msg)   { Write-Host "[OK]   $Msg" -ForegroundColor Green }
function Write-Warn([string]$Msg) { Write-Host "[WARN] $Msg" -ForegroundColor Yellow }

function Find-InnoSetupCompiler {
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source) {
        return $cmd.Source
    }
    $cmdAlt = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmdAlt -and $cmdAlt.Source) {
        return $cmdAlt.Source
    }
    foreach ($candidate in @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    )) {
        if (Test-Path $candidate) {
            return $candidate
        }
    }
    return $null
}

$backendProj = Join-Path $RepoRoot "brain-backend\brain-backend.csproj"
$desktopProj = Join-Path $RepoRoot "desktop-app\Kazak.Desktop\Kazak.Desktop.csproj"
$manifestPath = Join-Path $RepoRoot "chrome-extension\manifest.json"

foreach ($requiredPath in @($backendProj, $desktopProj, $manifestPath)) {
    if (-not (Test-Path $requiredPath)) {
        throw "Required project/manifest file not found: $requiredPath"
    }
}

$manifestJson = Get-Content -Path $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($Version)) {
    $TagVersion = "v$($manifestJson.version)"
} elseif ($Version.StartsWith("v", [StringComparison]::OrdinalIgnoreCase)) {
    $TagVersion = "v$($Version.Substring(1))"
} else {
    $TagVersion = "v$Version"
}

$resolvedOut = if ([System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir
} else {
    Join-Path $RepoRoot $OutputDir
}
New-Item -ItemType Directory -Force -Path $resolvedOut | Out-Null

$stageParent = Join-Path $resolvedOut ("staging-" + [Guid]::NewGuid().ToString("N"))
$packageName = "kazak-$TagVersion-$Runtime"
$stageRoot = Join-Path $stageParent $packageName
$stageBackend = Join-Path $stageRoot "backend"
$stageEngine = Join-Path $stageBackend "Engine"
$stageExt = Join-Path $stageRoot "chrome-extension"
$stageExtIcons = Join-Path $stageExt "icons"

try {
    New-Item -ItemType Directory -Force -Path $stageRoot, $stageBackend, $stageEngine, $stageExt, $stageExtIcons | Out-Null

    $scArg = if ($SelfContained) { "true" } else { "false" }

    Write-Info "Publishing brain-backend ($Runtime, self-contained=$scArg)..."
    & dotnet publish $backendProj -c Release -r $Runtime --self-contained $scArg -p:PublishSingleFile=false -o $stageBackend
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for brain-backend."
    }

    # Keep MIT release archive clean: never bundle locally downloaded Stockfish GPLv3 binaries.
    Get-ChildItem -Path $stageEngine -Filter "stockfish*" -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    $engineNote = @(
        "Stockfish 17 is provisioned automatically on first run by Kazak.Desktop.exe (or via setup_windows.ps1)."
        "See THIRD_PARTY_LICENSES.md for Stockfish GPL-3.0 details and official source links."
    ) -join "`r`n"
    [System.IO.File]::WriteAllText((Join-Path $stageEngine "README.txt"), $engineNote, (New-Object System.Text.UTF8Encoding($false)))

    Write-Info "Publishing Kazak.Desktop ($Runtime, self-contained=$scArg)..."
    & dotnet publish $desktopProj -c Release -r $Runtime --self-contained $scArg -p:PublishSingleFile=false -o $stageRoot
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for Kazak.Desktop."
    }

    Write-Info "Copying launchers, docs, and license notices..."
    foreach ($rootFile in @(
        "SETUP_WINDOWS.bat",
        "START_HERE.bat",
        "STOP_HERE.bat",
        "setup_windows.ps1",
        ".env.example",
        "README.md",
        "LICENSE",
        "THIRD_PARTY_LICENSES.md"
    )) {
        $src = Join-Path $RepoRoot $rootFile
        if (Test-Path $src) {
            Copy-Item -Path $src -Destination (Join-Path $stageRoot $rootFile) -Force
        } else {
            throw "Expected root release file missing: $rootFile"
        }
    }

    Write-Info "Copying clean Chrome extension files..."
    $extSource = Join-Path $RepoRoot "chrome-extension"
    Copy-Item -Path (Join-Path $extSource "manifest.json") -Destination $stageExt -Force
    Copy-Item -Path (Join-Path $extSource "popup.html") -Destination $stageExt -Force
    $extReadme = Join-Path $extSource "README.md"
    if (Test-Path $extReadme) {
        Copy-Item -Path $extReadme -Destination $stageExt -Force
    }
    Get-ChildItem -Path $extSource -Filter "*.js" -File | ForEach-Object {
        Copy-Item -Path $_.FullName -Destination $stageExt -Force
    }
    Get-ChildItem -Path (Join-Path $extSource "icons") -Filter "*.png" -File | ForEach-Object {
        Copy-Item -Path $_.FullName -Destination $stageExtIcons -Force
    }

    $winZipName = "$packageName-portable.zip"
    $winZipPath = Join-Path $resolvedOut $winZipName
    if (Test-Path $winZipPath) { Remove-Item -Path $winZipPath -Force }

    Write-Info "Creating $winZipName..."
    Compress-Archive -Path $stageRoot -DestinationPath $winZipPath -CompressionLevel Optimal -Force
    Write-Ok "Created $winZipPath"

    $archives = New-Object System.Collections.Generic.List[string]
    $archives.Add($winZipPath)

    $isccPath = Find-InnoSetupCompiler
    $shouldBuildInstaller = if ($null -eq $BuildInstaller) {
        ($null -ne $isccPath)
    } else {
        [bool]$BuildInstaller
    }

    if ($shouldBuildInstaller) {
        if (-not $isccPath) {
            throw "Inno Setup 6 compiler (ISCC.exe) was not found in PATH or standard installation paths. Install Inno Setup 6 or pass -BuildInstaller:`$false."
        }

        $issPath = Join-Path $RepoRoot "installer\windows\kazak.iss"
        if (-not (Test-Path $issPath)) {
            throw "Inno Setup script not found: $issPath"
        }

        $semVersion = $TagVersion.TrimStart("v", "V")
        $installerBaseName = "kazak-Setup-$TagVersion-$Runtime"
        $installerPath = Join-Path $resolvedOut "$installerBaseName.exe"
        if (Test-Path $installerPath) { Remove-Item -Path $installerPath -Force }

        Write-Info "Compiling Windows Installer ($installerBaseName.exe) using $isccPath..."
        & $isccPath `
            "/DAppVersion=$semVersion" `
            "/DSourceDir=$stageRoot" `
            "/DOutputDir=$resolvedOut" `
            "/DOutputBaseFilename=$installerBaseName" `
            $issPath
        if ($LASTEXITCODE -ne 0) {
            throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
        }
        if (-not (Test-Path $installerPath)) {
            throw "Expected Windows Installer was not produced: $installerPath"
        }

        Write-Ok "Created $installerPath"
        $archives.Add($installerPath)
    } elseif ($null -eq $BuildInstaller) {
        Write-Warn "Inno Setup 6 (ISCC.exe) not found; skipping native Windows installer build."
    }

    if (-not $SkipExtensionZip.IsPresent) {
        $extZipName = "kazak-$TagVersion-chrome-extension.zip"
        $extZipPath = Join-Path $resolvedOut $extZipName
        if (Test-Path $extZipPath) { Remove-Item -Path $extZipPath -Force }

        Write-Info "Creating $extZipName..."
        $extItems = Get-ChildItem -Path $stageExt | Select-Object -ExpandProperty FullName
        Compress-Archive -Path $extItems -DestinationPath $extZipPath -CompressionLevel Optimal -Force
        Write-Ok "Created $extZipPath"
        $archives.Add($extZipPath)
    }

    Write-Info "Generating SHA256SUMS.txt..."
    $checksumLines = New-Object System.Collections.Generic.List[string]
    foreach ($archivePath in $archives) {
        $hash = (Get-FileHash -Path $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
        $fileName = Split-Path -Leaf $archivePath
        $checksumLines.Add("$hash  $fileName")
    }
    $checksumFile = Join-Path $resolvedOut "SHA256SUMS.txt"
    $checksumContent = ($checksumLines -join "`n") + "`n"
    [System.IO.File]::WriteAllText($checksumFile, $checksumContent, (New-Object System.Text.UTF8Encoding($false)))
    Write-Ok "Generated $checksumFile"
} finally {
    if (Test-Path $stageParent) {
        Remove-Item -Path $stageParent -Recurse -Force -ErrorAction SilentlyContinue
    }
}
