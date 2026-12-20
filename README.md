# ♟️ kazak

[![CI](https://github.com/Nhanduc2912/kazak/actions/workflows/ci.yml/badge.svg)](https://github.com/Nhanduc2912/kazak/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![.NET 9](https://img.shields.io/badge/.NET-9.0-purple.svg)](https://dotnet.microsoft.com/download/dotnet/9.0)
[![Stockfish 17](https://img.shields.io/badge/Stockfish-17-orange.svg)](https://stockfishchess.org/)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%7C%20Linux%20%7C%20macOS-blue.svg)](#zero-prerequisite-quickstart-core)

A lean, local-first real-time chess assistant built on **.NET 9**, **Stockfish 17**, and a **Manifest V3 Chrome Extension**. All engine evaluation runs locally on your machine with zero external APIs or telemetry.

## Architecture Overview

- **Core (default install & launch path)**:
  - `brain-backend/`: ASP.NET Core 9 local API (`/api/analyze*`) and SignalR hub (`/chessHub`) backed by Stockfish 17 (MultiPV 3, LRU+TTL FEN cache, automatic cancellation of stale in-flight searches).
  - `chrome-extension/`: Manifest V3 extension supporting Chess.com and Lichess board DOMs, displaying move arrows, evaluation, and classifications directly in the browser.
- **Optional Modules** (excluded from default startup; launched via `scripts/start_full.*` or `scripts/start_mock.*`):
  - `overlay-ui/`: React 19 + Vite + Electron transparent desktop overlay consuming `/chessHub`.
  - `vision-module/`: Python 3.11+ OpenCV / ONNX screen-capture board detector for non-browser chess clients.

## Zero-Prerequisite Quickstart (Core)

The setup scripts automatically bootstrap **.NET 9** (into `.dotnet/` without admin rights if missing) and download the OS/CPU-appropriate **Stockfish 17** binary (with automatic non-AVX2 fallback on older x64 CPUs) into `brain-backend/Engine/`.

### Windows (PowerShell 5.1+ / Windows 10+)

```powershell
# 1. Clone repository
git clone https://github.com/Nhanduc2912/kazak.git
cd kazak

# 2. One-time setup (installs .NET 9 locally if missing, downloads Stockfish 17, builds brain-backend)
.\setup_windows.ps1

# 3. Start Core backend (http://localhost:5000)
.\START_HERE.bat

# Stop cleanly when finished
.\STOP_HERE.bat
```

### Linux & macOS (Bash 3.2+, x64 & ARM64)

```bash
# 1. Clone repository
git clone https://github.com/Nhanduc2912/kazak.git
cd kazak

# 2. One-time setup (verifies dotnet --list-sdks for .NET 9, bootstraps if needed, installs Stockfish 17)
bash setup_linux.sh

# 3. Start Core backend (http://localhost:5000)
bash START_HERE.sh

# Stop cleanly when finished
bash STOP_HERE.sh
```

> Both `setup_windows.ps1 -NonInteractive` and `bash setup_linux.sh --non-interactive` support unattended / CI execution.

## Loading the Chrome Extension

1. Start the backend (`START_HERE.bat` on Windows or `START_HERE.sh` on Linux/macOS).
2. Open Chrome and navigate to `chrome://extensions/`.
3. Enable **Developer mode** (top-right toggle).
4. Click **Load unpacked** and select the `chrome-extension/` folder.
5. Click the **kazak** extension icon to verify **Stockfish Online**, then open a game on Chess.com or Lichess.

## API Endpoints & SignalR Hub

Default base URL: `http://localhost:5000`

| Endpoint | Method | Description |
|---|---|---|
| `/` | `GET` | Root service info and endpoint map |
| `/api/analyze` | `POST` | Analyze a FEN position (cancels any superseded in-flight search; returns `499` if cancelled) |
| `/api/analyze/status` | `GET` | Engine status and request/cache metrics |
| `/api/analyze/diagnostics` | `GET` | Engine diagnostics, resolved Stockfish path, and uptime |
| `/api/analyze/latest` | `GET` | Most recent analysis result |
| `/api/analyze/reset` | `POST` | Cancel active search, reset evaluation baseline, and clear FEN cache |
| `/chessHub` | `WS` | SignalR hub broadcasting live analysis updates |

CORS is restricted to `chrome-extension://` origins, `http(s)://localhost`, `http(s)://127.0.0.1`, and explicitly configured `Cors:AllowedOrigins`.

## Move Classifications

| Classification | Centipawn Delta (`Δ`) |
|---|---|
| Brilliant | `Δ > 0` |
| Best | `Δ = 0` |
| Good | `-50 <= Δ < 0` |
| Inaccuracy | `-150 <= Δ < -50` |
| Mistake | `-300 <= Δ < -150` |
| Blunder | `Δ < -300` |

## Configuration (`appsettings.json` & `.env`)

Defaults live in `brain-backend/appsettings.json` and can be overridden via `.env` (see `.env.example`) or environment variables:

```json
{
  "Stockfish": {
    "EnginePath": "Engine/stockfish.exe",
    "MultiPV": 3,
    "Depth": 12,
    "MoveTimeMs": 600,
    "Threads": 4,
    "HashMB": 256,
    "TimeoutMs": 5000
  },
  "Cache": {
    "MaxSize": 500,
    "TtlMinutes": 5
  },
  "Cors": {
    "AllowedOrigins": "http://localhost:3000,http://localhost:5173,http://localhost:5174,http://localhost:5175"
  },
  "Urls": "http://localhost:5000"
}
```

Environment variable overrides (`.env`):

- `ASPNETCORE_URLS`: Listening URL (default `http://localhost:5000`)
- `Stockfish__EnginePath`: Custom path to Stockfish binary (otherwise auto-detected per OS)
- `Stockfish__Depth`: Search depth limit (default `12`)
- `Stockfish__MoveTimeMs`: Search time limit in milliseconds (default `600`)
- `DOTNET_ROOT`: Path to bootstrapped `.NET 9` directory (`.dotnet`) if not installed globally

## Optional Modules (`overlay-ui` & `vision-module`)

Optional launchers install module dependencies on demand and track all spawned PIDs in `.kazak.pids`:

- **Full stack (Backend + Overlay UI + Vision)**:
  - Windows: `.\scripts\start_full.bat`
  - Linux/macOS: `bash scripts/start_full.sh`
- **Mock vision stack (Backend + Overlay UI + Mock Vision)**:
  - Windows: `.\scripts\start_mock.bat`
  - Linux/macOS: `bash scripts/start_mock.sh`

Stop all running components safely with `STOP_HERE.bat` / `STOP_HERE.sh`.

## Project Structure

```text
kazak/
├── brain-backend/          # .NET 9 ASP.NET Core API & SignalR hub
├── tests/BrainBackend.Tests/ # xUnit unit & integration tests
├── chrome-extension/       # Manifest V3 Chrome extension
├── overlay-ui/             # Optional React 19 + Vite + Electron overlay
├── vision-module/          # Optional Python OpenCV/ONNX detector
├── scripts/                # Optional full/mock stack launchers
├── setup_windows.ps1       # Zero-prereq Windows setup
├── setup_linux.sh          # Zero-prereq Linux/macOS setup
├── START_HERE.bat/.sh      # Core launchers
├── STOP_HERE.bat/.sh       # Safe PID-based stoppers
├── .env.example            # Environment variable template
└── kazak.sln               # .NET solution file
```

## Contributing, Changelog & Security

- **Contributing**: See [CONTRIBUTING.md](CONTRIBUTING.md) for coding standards, script rules, and local CI checks.
- **Changelog**: See [CHANGELOG.md](CHANGELOG.md) for release history.
- **Security**: See [SECURITY.md](SECURITY.md) for local security guarantees and vulnerability reporting.

## License

MIT License — see [LICENSE](LICENSE).

Made by [Nhanduc2912](https://github.com/Nhanduc2912).
