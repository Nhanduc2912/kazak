# Changelog

All notable changes to **kazak** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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
