# Changelog

All notable changes to **kazak** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.0.3] - 2026-12-29

### Fixed
- **Root-Cause Fix for `POST /api/analyze` HTTP 400 (`GameMeta.WhitePlayer.Username` / `BlackPlayer.Username`)**:
  - Made `PlayerProfile.Username` nullable (`string?`) in `brain-backend/Models/GameArchiveModels.cs` so ASP.NET Core `[ApiController]` model validation no longer rejects `username: null` when Chess.com/Lichess player names are not yet present in the DOM (before game start or vs bots).
  - Updated `makePlayerInfo` in `chrome-extension/content.js` to emit `username: clean || ''` instead of `null` for backward compatibility with older backends.
  - Added regression test `Analyze_WithNullPlayerUsernamesInGameMeta_ReturnsOkAndDoesNotFailValidation` in `ExtensionStatusAndAnalyzeContractTests` (**625/625** total automated checks passing).

## [2.0.2] - 2026-12-29

### Fixed
- **Chrome Extension FEN & Error Handling Hardening (`chrome-extension`)**:
  - Added `KazakSettings.hasValidKings(grid)` and guarded `readBoard()` in `content.js` so mid-drag/animation DOM frames missing either king no longer emit incomplete FEN strings to `/api/analyze` (eliminating `HTTP error 400` entries in `chrome://extensions/`).
  - Updated `background.js` and `content.js` `sendFen` to distinguish transient network/startup failures (`503`, `networkError`) with clean backoff retries and downgrade transient `400` / context-invalidation warnings instead of polluting the extension Error log.
  - Added 2 unit tests for `hasValidKings` in `tests/extension.test.mjs` (**624/624** total automated checks passing).

## [2.0.1] - 2026-12-27

### Added
- **Interactive Browser & Extension Setup Assistant (`Kazak.Desktop`)**:
  - Automatically detects the OS default Chromium browser (`UserChoice` ProgId on Windows: Chrome, Edge, Brave, Cốc Cốc, Vivaldi, Opera) and prompts the user to use the default browser or pick any installed Chromium browser.
  - Lists real browser profiles read-only from `Local State` (`profile.info_cache`) alongside kazak's isolated auto-preloaded profile, plus a 1-click **Manual Setup (Open Folder)** action copying that browser's exact extensions URL (`chrome://extensions/`, `edge://extensions/`, `brave://extensions/`, `coccoc://extensions/`, ...).
  - Live 5-step **Connection Steps Checklist** inspecting `manifest.json`, `Preferences`, and `Secure Preferences` read-only to identify exact missing steps: folder missing, **Developer mode OFF**, **extension not added**, **outdated extension version**, or waiting for a Chess.com/Lichess tab — with a **Re-check** button.

### Fixed
- Corrected status dot brush keys (`StatusOnlineBrush`, `StatusWarningBrush`, `StatusOfflineBrush`) and mutually-exclusive visibility conditions in the Browser & Extension checklist so green/amber/red/gray indicators render accurately in Dark and Light themes.
- Updated `BrowserLauncherServiceTests` (+4 tests for default browser, profile discovery, real-profile launch, and 6-state diagnostics; **622/622** total automated checks passing).

## [2.0.0] - 2026-12-26

### Added
- **Bullet 1' Mode (`⚡ Cờ chớp 1'`)**:
  - Ultra-responsive 18ms DOM observer fast-path in `chrome-extension` paired with `MultiPV=1`, `80ms` move time, zero Hash flush, and instant SVG arrow redraw with animations disabled for fast time controls.
- **1-Click Hybrid Chrome Extension Launcher**:
  - `BrowserLauncherService` launches Chromium/Chrome directly with `--load-extension` in an isolated `%LOCALAPPDATA%\kazak\browser-profile` (with outdated-extension detection via `X-Kazak-Extension-Version` header), plus optional Chrome Web Store `HKCU` Registry hook in `installer/windows/kazak.iss` (`/DChromeWebStoreId=<id>`).
- **Stockfish Intelligence & Strength Presets**:
  - 5-tier strength presets (`Beginner ~1350`, `Club ~1800`, `Master ~2200`, `GM ~2600`, `Max Full Stockfish 17`) with native `UCI_Elo` / `Skill Level` controls tucked in Advanced settings.
- **3-Tab App Shell, Chess.com-Style Virtual Board (Tab 2) & SQLite Archive (Tab 3)**:
  - **Live Analysis (Tab 1)**: SignalR push client (`ReceiveAnalysis`, `ReceiveSettings`, `ReceiveReviewSummary`) with REST polling fallback, Bullet toggle, Threat Arrow toggle, Arrow Style/Opacity themes, configurable backend port, and non-destructive `EffectiveAnalysisPolicy` parent-child guard.
  - **Board Review (Tab 2)**: Interactive 2D Chess.com-style Virtual Board with 10-tier destination badges (`!!`, `!`, `★`, `Excellent`, `Good`, `Book`, `?!`, `?`, `Miss`, `??`), clickable Eval Graph jump-to-ply, clickable White/Black player profile links (Chess.com/Lichess), Accuracy % & Estimated ELO, Game Summary Badges, Retry Mistake, What-If Sandbox, and PGN Import/Export (strictly NO coach prose, NO auto-play).
  - **Saved Games Archive (Tab 3)**: Virtualized SQLite game archive with search, filters, inline delete confirmation, Batch Deep Review progress/cancel, and PGN Import/Export.
- **277 Bilingual VI/EN Openings**:
  - Localized Vietnamese/English opening names layered over the embedded 1,101-position ECO A00–E99 book.
- **Arrow Themes, Threat Arrow & Configurable Backend Port**:
  - Synced arrow palettes, stroke/opacity presets, opponent threat arrow visualization (via passive null-move check), and user-configurable localhost backend port in `chrome-extension` (`chrome.storage.local` + `optional_host_permissions`).
- **Automated Verification Suite**:
  - Expanded to **617 automated checks**: **593 .NET tests** (`BrainBackend.Tests`: 309, `Kazak.Desktop.Tests`: 284 — including policy matrix fuzz, 100-step toggle/tab/SignalR echo fuzz, and full-stack in-process System E2E) + **24 JS Extension tests** (`tests/extension.test.mjs`).

## [1.5.1] - 2026-12-25

### Changed
- **Auto-Hide `"Reset to update"` Button Until Update Available (`Kazak.Desktop`)**:
  - The bottom-right **`Reset để cập nhật` / `Reset to update`** button now stays hidden while running the latest version (`ShowUpdateActionButton == false`) and appears automatically only when a newer GitHub Release (`releases/latest`) is detected (or while downloading/installing/retrying an update).
  - Synchronized version metadata across backend, desktop app, Chrome extension, Inno Setup installer, website (`site/index.html`), and docs.

## [1.5.0] - 2026-12-25

### Added
- **1-Click In-App Auto-Updater (`Reset to update`) in `Kazak.Desktop`**:
  - Added `AppUpdaterService` (`IAppUpdaterService`) querying `https://api.github.com/repos/Nhanduc2912/kazak/releases/latest`, performing semantic version comparison, streaming `kazak-Setup-v*-win-x64.exe` into `%TEMP%` with trusted HTTPS domain & post-redirect validation, `Content-Length` integrity checks, PE (`MZ`) executable verification, and `SHA256SUMS.txt` cryptographic digest verification.
  - Added a pinned bottom-right **"Reset to update" / "Reset để cập nhật"** button in the Desktop App Shell footer with non-blocking startup update detection, inline download progress bar, clean owned-backend teardown, and in-place Inno Setup execution (`/SILENT /CLOSEAPPLICATIONS`, preserving `%LOCALAPPDATA%\kazak\` settings and Stockfish 17 without uninstalling), plus automatic post-silent-upgrade relaunch in `installer/windows/kazak.iss` (`skipifnotsilent`).
- **Full `ui-ux-pro-max` Precision Chess Instrument Desktop UI Redesign (`Kazak.Desktop`)**:
  - Redesigned `MainWindow`, `MiniHintWindow`, `EngineSettingsCard`, `GameReviewPanel`, and `App.axaml` into a structured 3-zone App Shell (pinned command header, scrollable analysis workspace, pinned status & update footer) retaining 100% of existing features.
  - Added a unified crisp vector SVG `StreamGeometry` icon set (`PathIcon`, zero emojis), smooth `BrushTransition`/`DoubleTransition` micro-interactions, visible `:focus-visible` keyboard focus rings, hero evaluation gauge with 50% equilibrium marker, unified segmented Stockfish preset control, terminal-framed Debug Log console, and elevated KPI review cards in both Dark and Light themes (WCAG AA contrast).

## [1.4.0] - 2026-12-24

### Added
- **Zero-Script Native Windows Installer (`installer/windows/kazak.iss`)**:
  - Inno Setup 6 per-user installer (`PrivilegesRequired=lowest` → `{localappdata}\Programs\kazak`, zero UAC Admin prompts) producing `kazak-Setup-<tag>-win-x64.exe` with Start Menu / Desktop shortcuts, red geometric `kazak-logo.ico`, safe scoped app-close on upgrade/uninstall, and zero `.bat`/`.ps1` requirements for end users.
  - Updated `scripts/package_windows_release.ps1` and `.github/workflows/release.yml` to build and publish `kazak-Setup-<tag>-win-x64.exe`, `kazak-<tag>-win-x64-portable.zip`, `kazak-<tag>-chrome-extension.zip`, Unix tarballs, and `SHA256SUMS.txt`.
- **Pure C# First-Run Stockfish Provisioner & In-App Extension Onboarding (`Kazak.Desktop`)**:
  - `StockfishProvisionerService` automatically downloads Stockfish 17 via .NET `HttpClient` (3x retry + progress bar), detects `Avx2.IsSupported` with automatic non-AVX2 fallback, extracts `.zip`/`.tar`, and runs deadlock-free async UCI `uciok` verification into writable `%LOCALAPPDATA%\kazak\Engine\`.
  - Writable user data directory (`%LOCALAPPDATA%\kazak` / `~/.local/share/kazak`, overridable via `KAZAK_DATA_DIR`) across `SettingsService`, `StockfishService`, and `BackendProcessManager` so installed apps stay read-only without Admin rights.
  - 1-click **Open Extension Folder** and **Copy `chrome://extensions/`** buttons in the Desktop Connection card (VI/EN localized).
- **Official GitHub Pages Download Website (`site/index.html`, `.github/workflows/pages.yml`) & README Download Section**:
  - Responsive bilingual (VI/EN) download page dynamically resolving the latest GitHub Release artifacts, plus a prominent top-of-README Download table separating end-user installation from developer build-from-source scripts.
- **Hardened Developer Windows Setup (`SETUP_WINDOWS.bat` + `setup_windows.ps1`)**:
  - Added `SETUP_WINDOWS.bat` ExecutionPolicy bypass wrapper, `Invoke-DownloadWithRetry`, `$ProgressPreference = "SilentlyContinue"`, `Unblock-File`, packaged-release detection, and async UCI stderr diagnostics.

### Fixed
- **Cross-Platform Linux/macOS CI Reliability**:
  - Fixed `StockfishService.ResolveEnginePath` Windows-rooted path check on POSIX (`IsPathRootedForOs`), normalized `BackendProcessManagerTests` Windows path assertions on Linux/macOS, relaxed CI-sensitive timing assertions in `OpeningBookTests` / `MainWindowViewModelTests`, normalized POSIX `/` paths in `.csproj` files, and added `timeout-minutes` / `--blame-hang-timeout 60s` in `.github/workflows/ci.yml`.

## [1.3.0] - 2026-12-22

### Added
- **Automated GitHub Releases Packaging (`.github/workflows/release.yml`)**:
  - Tag-triggered (`v*.*.*`) and manual dry-run (`workflow_dispatch`) release pipeline producing self-contained Windows (`kazak-<tag>-win-x64.zip`), Chrome Extension (`kazak-<tag>-chrome-extension.zip`), and Unix (`linux-x64`, `osx-arm64`) archives plus verified `SHA256SUMS.txt`.
  - Dedicated packaging scripts: `scripts/package_windows_release.ps1` (UTF-8 BOM, CRLF, PowerShell 5.1+) and `scripts/package_extension.sh` (LF, Bash 3.2+), plus `THIRD_PARTY_LICENSES.md` clearly documenting MIT (`kazak`) vs external GPL-3.0 (`Stockfish 17`) licensing.
  - Automated unpacked Windows release smoke test on isolated port `5120` with PID-only teardown.
- **Packaged-Binary Runtime Support (`Kazak.Desktop` & Launchers)**:
  - `RepoLocator` and `BackendProcessManager` detect packaged release directories (`backend/BrainBackend(.exe)` or adjacent `BrainBackend(.exe)`) even without `kazak.sln` or `.NET SDK`, falling back cleanly to dev-repo `dotnet run`.
  - `StockfishService.ResolveEnginePath` resolves packaged `backend/Engine/`, root `Engine/`, and sibling `brain-backend/Engine/` paths seamlessly.
  - `START_HERE.bat` detects packaged `Kazak.Desktop.exe` and `backend\BrainBackend.exe` to launch directly without requiring `.NET 9 SDK`.
- **Cross-Platform Desktop Packaging & Launchers (Linux & macOS)**:
  - `START_HERE.sh` (Bash 3.2+, LF-only) keeps **Lite terminal mode as default** while adding optional `--app`, `--lite`, `--fallback-lite`, `--non-interactive`, `-h`/`--help`, packaged-binary detection, and an interactive TTY+GUI menu remembering last choice in `.kazak-launcher`.
  - `STOP_HERE.sh` safely stops tracked `.kazak.pids` and `.backend.pid` (including `Kazak.Desktop` and `BrainBackend`) with repo-scoped fallback only.
  - `setup_linux.sh` adds optional `--with-desktop` / `--no-desktop` pre-build support without breaking headless Lite installs.
  - Scoped Win32 `<ApplicationIcon>` / `<ApplicationManifest>` in `Kazak.Desktop.csproj`, unified cross-platform Skia `Window.Icon` (`kazak-logo-128.png`) and UI/mono font fallbacks, and expanded `.github/workflows/ci.yml` to `ubuntu-latest`, `windows-latest`, and `macos-latest`.

## [1.2.0] - 2026-12-22

### Added
- **Dynamic Stockfish Engine Settings UI (`brain-backend`, `Kazak.Desktop`, `chrome-extension`)**:
  - Configurable **Presets** (`fast`, `balanced`, `deep`, `custom`), **Threads** (hardware-clamped to `Environment.ProcessorCount`), **Hash MB** (`16`–`2048`), **Depth** (`1`–`30`), **MoveTime ms** (`50`–`15000`), and **MultiPV** persisted via `GET/PUT /api/settings`, broadcast over SignalR `ReceiveSettings`, and applied at startup.
  - Live UCI `setoption` emission in `StockfishService.ApplyOptionsAsync` (emitting only changed options + `isready`/`readyok` handshake, auto-reapplied after unexpected process restarts) and engine-option-aware cache keys in `AnalysisController`.
  - Collapsible `EngineSettingsCard` in Desktop App (Light/Dark + VI/EN, 300ms debounced save, Reset defaults) and read-only `#engineSummary` badge in Chrome Extension popup.
- **Embedded ECO Opening Book (`brain-backend`, `Kazak.Desktop`, `chrome-extension`)**:
  - Embedded `brain-backend/Data/eco-openings.tsv` (**1,101 legal ECO A00–E99 positions**, loaded into a `FrozenDictionary` in `<15ms`) indexed by 2-field position-only FEN (`<placement> <w|b>`) matching both full FENs and simplified extension FENs (`... - - 0 1`).
  - Sticky opening tracking in `AnalysisStateService` (in-book → sticky out-of-book → cleared on reset/startpos), displayed in Desktop App header, `MiniHintWindow` ECO pill/tooltip, Chrome Extension `#kazak-hint-box` subtitle, and popup `.opening-chip`.
- **Passive Post-Game Review Summary (`brain-backend`, `Kazak.Desktop`)**:
  - `GameReviewService` & `EvaluationService` deterministic Win%/Accuracy% and ACPL tracker across 6 move classifications (`Brilliant`, `Best`, `Good`, `Inaccuracy`, `Mistake`, `Blunder`), FEN deduplication, and top-5 `KeyMoments`.
  - New endpoints `GET /api/review/current`, `GET /api/review/last`, `POST /api/review/reset`, SignalR `ReceiveReviewSummary`, and `POST /api/analyze/reset` auto-archiving completed games.
  - Toggleable `GameReviewPanel` drawer in Desktop App with `Current Game` / `Last Game` tabs, color-coded chips, Key Moments, and Copy FEN button.
- **Expanded Automated Test Suite**: **310 tests** passing (`BrainBackend.Tests`: 248, `Kazak.Desktop.Tests`: 62).

## [1.1.1] - 2026-12-22

### Added
- **Distinctive Red Geometric Brand Identity (`assets/logo/`)**:
  - Bespoke crimson/scarlet/ruby geometric vector mark (`kazak-logo.svg`, `kazak-logo-small.svg`, anti-aliased `16`–`512px` PNGs, and multi-resolution `kazak-logo.ico`) with zero chess pieces and zero text/letters.
  - Integrated across `Kazak.Desktop` (`<ApplicationIcon>`, `Window.Icon`, `MainWindow` & `MiniHintWindow` headers), `chrome-extension` (`manifest.json`, `icons/icon{16,32,48,128}.png`, `popup.html`, `#kazak-hint-box`), and `README.md`.
- **Full-Stack QA Plan & Report**:
  - Added 5-layer executable test plan [`docs/TEST_PLAN.md`](docs/TEST_PLAN.md) (51/51 test cases executed & passing), QA report [`docs/TEST_REPORT_v1.1.1.md`](docs/TEST_REPORT_v1.1.1.md), and multi-version architecture plan [`docs/NEXT_VERSIONS_PLAN.md`](docs/NEXT_VERSIONS_PLAN.md).

### Fixed
- Aligned `Kazak.Desktop` `KazakSettings` engine JSON field names (`enginePreset`, `engineThreads`, `engineHashMb`, `engineDepth`, `engineMoveTimeMs`, `engineMultiPv`) 1:1 with `brain-backend` so Desktop `PUT /api/settings` preserves engine tuning.
- Removed legacy `♟` default badge in `chrome-extension/background.js` so the red 16px geometric toolbar icon is never obscured.
- Fixed `MainWindowViewModel.PollOnceAsync` to refresh external `/api/settings` updates even while `/api/analyze/latest` returns `204 No Content`.
- Fixed `AnalysisStateService` initial `_lastScore` baseline (`int?`, `null` after startup/reset) so the first evaluated position records `delta = 0` (`Best`) instead of spurious `Blunder`/`Brilliant` labels.

## [1.1.0] - 2026-12-21

### Added
- **Windows Desktop Companion App (`desktop-app/Kazak.Desktop`, Avalonia .NET 9)**:
  - Live **Eval bar**, evaluation score, and **Top-3 PV lines** synchronized with `brain-backend`.
  - **Connection status** indicators for Backend, Stockfish, and Chrome Extension, plus **Start / Stop backend** lifecycle controls (PID-tracked via `.backend.pid`, attaches if a backend is already running).
  - Toggleable **Debug Log** panel capturing live backend stdout/stderr.
  - **Compact Hint mode** with an always-on-top **Mini Hint window** displaying the best move as text (e.g. `e2 → e4` with optional SAN).
  - Live toggles for Chrome Extension **Move Arrows**, **Best-Move-Only** arrow mode, **Compact Hint** off-board box, and **Brilliant Search** mode.
  - Switchable & persisted **Light / Dark theme** and **Vietnamese / English** UI (`vi` default).
  - Unit test suite in `tests/Kazak.Desktop.Tests/`.
- **Settings API & Brilliant Search (`brain-backend`)**:
  - `GET /api/settings` and `PUT /api/settings` persisted locally (`%LOCALAPPDATA%\kazak\settings.json` / `$XDG_CONFIG_HOME/kazak/settings.json`, overridable via `KAZAK_SETTINGS_PATH`), broadcast via SignalR `ReceiveSettings`, and echoed in analysis responses.
  - Deeper **Brilliant Search** mode (MultiPV 5) flagging material-sacrifice brilliant candidates (`isBrilliant`, `brilliantMove`) and optional `san` notation.
  - Extension presence tracking (`extension.connected`, `extension.lastSeenUtc`) in `GET /api/analyze/status` via `X-Kazak-Client: extension`.
- **Live Settings Support (`chrome-extension`)**:
  - Sends `X-Kazak-Client: extension` on backend calls and applies echoed settings live (`showArrows`, `bestMoveOnly`, off-board `compactHint` box, and `#a855f7` purple highlight for `brilliantMove`).
  - Read-only active mode flags displayed in the extension popup alongside backend/Stockfish status.
- **Two-Mode Windows Launcher & CI Matrix**:
  - `START_HERE.bat` interactive menu (`1` = Lite, `2` = App) with a 10-second timeout defaulting to the last remembered choice in gitignored `.kazak-launcher`, plus `--lite`, `--app`, and `--non-interactive` flags.
  - `setup_windows.ps1` now restores and builds `Kazak.Desktop` (Release) after `brain-backend`.
  - `.github/workflows/ci.yml` builds and tests the full `kazak.sln` across both `ubuntu-latest` and `windows-latest`.

### Changed
- Updated `scripts/start_full.{bat,sh}` and `scripts/start_mock.{bat,sh}` to launch `brain-backend` + optional `vision-module` without Node.js dependencies.
- Scoped fallback process cleanup in `STOP_HERE.{bat,sh}` strictly to the current repository path and honored pre-set `ASPNETCORE_URLS` environment overrides across launchers.

### Removed
- Removed the deprecated Electron `overlay-ui/` module, its CI job, and its launcher/documentation references (replaced by `desktop-app/Kazak.Desktop`).

## [1.0.0] - 2026-12-21

### Added
- **Zero-prerequisite one-command setup**:
  - `setup_windows.ps1` (UTF-8 BOM, TLS 1.2, `-NonInteractive`) and `setup_linux.sh` (LF, Bash 3.2+ compatible, Linux & macOS x64/ARM64) automatically bootstrap `.NET 9` into `.dotnet/` if missing, download the OS/CPU-appropriate Stockfish 17 binary (with non-AVX2 fallback on Windows), build `brain-backend`, and write a BOM-free `.env`.
- **Core-first architecture & safe lifecycle scripts**:
  - `START_HERE.{bat,sh}` and `STOP_HERE.{bat,sh}` launch and stop only the Core backend using PID tracking (`.backend.pid`, `.kazak.pids`) without blanket `taskkill` commands.
  - Optional `vision-module` (Python OpenCV/ONNX) and legacy Electron overlay decoupled under `scripts/start_full.*` and `scripts/start_mock.*`.
- **Reliable & secure ASP.NET Core 9 `brain-backend`**:
  - `AnalysisStateService` replacing static controller state; cancels superseded in-flight Stockfish searches (`499`) instead of returning `429 Busy`.
  - Immutable cache-hit cloning in `AnalysisController` so cached results are never mutated across requests.
  - Cross-platform Stockfish auto-detection (`StockfishService.ResolveEnginePath`) and configurable `Depth` / `MoveTimeMs` from `appsettings.json` and `.env`.
  - Strict local CORS validation (`CorsOriginValidator`) limited to `chrome-extension://`, `localhost`, and `127.0.0.1`.
  - Consistent `/api/analyze*` routes and `/chessHub` SignalR hub.
- **Manifest V3 `chrome-extension`**:
  - Fixed MV3 `background.js` async `onMessage` return handling and SVG-safe `classList.contains` board flip detection in `content.js`.
- **Automated testing & GitHub Actions CI**:
  - 127 xUnit unit & regression tests in `tests/BrainBackend.Tests/`.
  - `.github/workflows/ci.yml` validating `.NET` build/tests, Chrome extension syntax, `.sh`/`.ps1` encoding & syntax, and `vision-module` compilation.
- **Open-source documentation**:
  - `MIT` `LICENSE`, `README.md`, `CONTRIBUTING.md`, `SECURITY.md`, `.env.example`, and GitHub issue/PR templates.
