# Changelog

All notable changes to **kazak** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-21

### Added
- **Zero-prerequisite one-command setup**:
  - `setup_windows.ps1` (UTF-8 BOM, TLS 1.2, `-NonInteractive`) and `setup_linux.sh` (LF, Bash 3.2+ compatible, Linux & macOS x64/ARM64) automatically bootstrap `.NET 9` into `.dotnet/` if missing, download the OS/CPU-appropriate Stockfish 17 binary (with non-AVX2 fallback on Windows), build `brain-backend`, and write a BOM-free `.env`.
- **Core-first architecture & safe lifecycle scripts**:
  - `START_HERE.{bat,sh}` and `STOP_HERE.{bat,sh}` launch and stop only the Core backend using PID tracking (`.backend.pid`, `.kazak.pids`) without blanket `taskkill` commands.
  - Optional `overlay-ui` (React 19 + Vite + Electron) and `vision-module` (Python OpenCV/ONNX) decoupled under `scripts/start_full.*` and `scripts/start_mock.*`.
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
  - `.github/workflows/ci.yml` validating `.NET` build/tests, Chrome extension syntax, `.sh`/`.ps1` encoding & syntax, `overlay-ui` ESLint/Vite build, and `vision-module` compilation.
- **Open-source documentation**:
  - `MIT` `LICENSE`, `README.md`, `CONTRIBUTING.md`, `SECURITY.md`, `.env.example`, and GitHub issue/PR templates.
