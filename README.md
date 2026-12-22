<p align="center">
  <img src="assets/logo/kazak-logo.svg" alt="kazak logo" width="120" height="120" />
</p>

<h1 align="center">kazak</h1>

<p align="center">
  <a href="https://github.com/Nhanduc2912/kazak/actions/workflows/ci.yml"><img src="https://github.com/Nhanduc2912/kazak/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green.svg" alt="License: MIT" /></a>
  <a href="https://dotnet.microsoft.com/download/dotnet/9.0"><img src="https://img.shields.io/badge/.NET-9.0-purple.svg" alt=".NET 9" /></a>
  <a href="https://stockfishchess.org/"><img src="https://img.shields.io/badge/Stockfish-17-orange.svg" alt="Stockfish 17" /></a>
  <a href="https://avaloniaui.net/"><img src="https://img.shields.io/badge/Avalonia-Desktop%20App-0d6efd.svg" alt="Avalonia UI" /></a>
  <a href="#zero-prerequisite-quickstart"><img src="https://img.shields.io/badge/Platform-Windows%20%7C%20Linux%20%7C%20macOS-blue.svg" alt="Platform" /></a>
</p>

A lean, local-first real-time chess assistant built on **.NET 9**, **Stockfish 17**, an **Avalonia Windows Desktop App**, and a **Manifest V3 Chrome Extension**. All engine evaluation runs 100% locally on your machine with zero external APIs or telemetry.

## Architecture Overview

- **Core (default install & launch path)**:
  - `brain-backend/`: ASP.NET Core 9 local API (`/api/analyze*`, `/api/settings`) and SignalR hub (`/chessHub`) backed by Stockfish 17 (MultiPV 3 / Brilliant MultiPV 5, LRU+TTL FEN cache, automatic cancellation of stale in-flight searches).
  - `desktop-app/Kazak.Desktop/`: Lightweight Avalonia (.NET 9) desktop companion app (wired into Windows `START_HERE.bat`) for live evaluation, top-3 PV lines, mode toggles, mini hint window, connection status, and backend lifecycle control.
  - `chrome-extension/`: Manifest V3 extension supporting Chess.com and Lichess board DOMs, displaying move arrows or compact off-board hints synchronized live with app settings.
- **Optional Module** (excluded from default startup; launched via `scripts/start_full.*` or `scripts/start_mock.*`):
  - `vision-module/`: Python 3.11+ OpenCV / ONNX screen-capture board detector for non-browser chess clients.

## Hai chế độ khởi chạy & Ứng dụng Desktop (Windows) / Two Launch Modes & Desktop App

Trên Windows, chạy `START_HERE.bat` sẽ hiện menu chọn chế độ (tự nhớ lựa chọn gần nhất trong tệp `.kazak-launcher`, mặc định `1` ở lần đầu, và tự động chọn sau **10 giây** nếu không bấm phím):

| Chế độ / Mode | Cờ dòng lệnh / CLI Flag | Mô tả / Description |
|---|---|---|
| **1 — Lite** | `START_HERE.bat --lite` | Chỉ chạy `brain-backend` + log terminal (hành vi gọn nhẹ như v1.0, tối ưu cho máy yếu). |
| **2 — App** | `START_HERE.bat --app` | Mở **kazak Desktop App** (`Kazak.Desktop.exe`). Ứng dụng tự khởi động, gắn kết (attach) hoặc dừng backend khi cần. |

- Chạy không tương tác / CI: `START_HERE.bat --non-interactive` (hoặc `CI=true`) mặc định vào **Lite** trừ khi truyền thêm `--app`.
- Linux & macOS (`START_HERE.sh`) giữ luồng terminal-only gọn nhẹ.

### Tính năng nổi bật của ứng dụng Desktop (v1.1.0)

- **Bật/Tắt Debug Log**: Ẩn/hiện bảng log trực tiếp (stdout/stderr của `brain-backend`) ngay trong giao diện app.
- **Bật/Tắt mũi tên nước đi (Move Arrows)**: Điều khiển tức thì việc vẽ mũi tên trên Chrome Extension.
- **Chế độ gợi ý gọn (Compact Hint)**: Tắt mũi tên trên bàn cờ, thay bằng văn bản nước đi tốt nhất (ví dụ `e2 → e4`, kèm ký hiệu SAN nếu có) — hiển thị đồng thời trong app (hỗ trợ **cửa sổ mini luôn nổi / always-on-top**) và trong một khung chữ nhỏ gọn đặt ở góc trang cờ (nằm ngoài bàn cờ).
- **Chỉ hiện nước tốt nhất (Best-move-only)**: Chỉ vẽ mũi tên cho nhánh PV #1 thay vì toàn bộ MultiPV.
- **Chế độ tìm nước thiên tài (Brilliant Search)**: Khi bật, Stockfish phân tích sâu hơn (MultiPV 5) và đánh dấu nước đi hy sinh quân (bỏ quân/trao đổi bất lợi tĩnh) nhưng vẫn giữ đánh giá sát tuyến tối ưu bằng màu **tím (`#a855f7`)** trên cả ứng dụng lẫn Chrome Extension.
- **Thanh đánh giá (Eval bar) + Điểm số + Top-3 PV**: Quan sát ưu thế và 3 nhánh biến tốt nhất theo thời gian thực.
- **Trạng thái kết nối & Quản lý Backend**: Theo dõi trực tiếp trạng thái **Backend / Stockfish / Chrome Extension** cùng nút **Start / Stop backend**.
- **Giao diện Sáng / Tối & Song ngữ Việt / Anh**: Chuyển đổi tức thì giữa Light/Dark theme và Tiếng Việt / English, tự động lưu thiết lập cục bộ.

### Ảnh chụp màn hình / Screenshots

> *Screenshot placeholders — replace with captured PNGs before publishing release notes.*

| Giao diện Tối (Dark Mode) | Giao diện Sáng (Light Mode) | Cửa sổ Mini Gợi Ý (Always-on-Top) |
|---|---|---|
| `![kazak Desktop Dark](docs/screenshots/desktop-dark.png)` *(coming soon)* | `![kazak Desktop Light](docs/screenshots/desktop-light.png)` *(coming soon)* | `![kazak Mini Hint](docs/screenshots/mini-hint.png)` *(coming soon)* |

## Zero-Prerequisite Quickstart

The setup scripts automatically bootstrap **.NET 9** (into `.dotnet/` without admin rights if missing) and download the OS/CPU-appropriate **Stockfish 17** binary (with automatic non-AVX2 fallback on older x64 CPUs) into `brain-backend/Engine/`.

### Windows (PowerShell 5.1+ / Windows 10+)

```powershell
# 1. Clone repository
git clone https://github.com/Nhanduc2912/kazak.git
cd kazak

# 2. One-time setup (installs .NET 9 locally if missing, downloads Stockfish 17, builds brain-backend & Kazak.Desktop)
.\setup_windows.ps1

# 3. Start kazak (interactive menu: 1=Lite, 2=App; or skip menu with --lite / --app)
.\START_HERE.bat

# Stop cleanly when finished
.\STOP_HERE.bat
```

### Linux & macOS (Bash 3.2+, x64 & ARM64 — Terminal-Only)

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

1. Start kazak (`START_HERE.bat` on Windows in Lite or App mode, or `START_HERE.sh` on Linux/macOS).
2. Open Chrome and navigate to `chrome://extensions/`.
3. Enable **Developer mode** (top-right toggle).
4. Click **Load unpacked** and select the `chrome-extension/` folder.
5. Click the **kazak** extension icon to verify **Stockfish Online** and inspect active mode flags, then open a game on Chess.com or Lichess.

## API Endpoints & SignalR Hub

Default base URL: `http://localhost:5000`

| Endpoint | Method | Description |
|---|---|---|
| `/` | `GET` | Root service info and endpoint map |
| `/api/analyze` | `POST` | Analyze a FEN position (cancels any superseded in-flight search; returns `499` if cancelled; echoes active `settings` and optional `brilliantMove` / `san`) |
| `/api/analyze/status` | `GET` | Engine status, request/cache metrics, and Chrome extension presence (`extension.connected` / `lastSeenUtc` via `X-Kazak-Client: extension`) |
| `/api/analyze/diagnostics` | `GET` | Engine diagnostics, resolved Stockfish path, and uptime |
| `/api/analyze/latest` | `GET` | Most recent analysis result (includes echoed `settings`) |
| `/api/analyze/reset` | `POST` | Cancel active search, reset evaluation baseline, and clear FEN cache |
| `/api/settings` | `GET` | Fetch current persisted `KazakSettings` |
| `/api/settings` | `PUT` | Validate, persist, and broadcast updated `KazakSettings` via SignalR `ReceiveSettings` |
| `/chessHub` | `WS` | SignalR hub broadcasting live analysis (`ReceiveAnalysis`) and setting updates (`ReceiveSettings`) |

CORS is restricted to `chrome-extension://` origins, `http(s)://localhost`, `http(s)://127.0.0.1`, and explicitly configured `Cors:AllowedOrigins`.

## Move Classifications

| Classification | Centipawn Delta (`Δ`) |
|---|---|
| Brilliant | Material sacrifice staying within tight margin of best line (highlighted `#a855f7` in Brilliant mode) |
| Best | `Δ = 0` |
| Good | `-50 <= Δ < 0` |
| Inaccuracy | `-150 <= Δ < -50` |
| Mistake | `-300 <= Δ < -150` |
| Blunder | `Δ < -300` |

## Configuration (`appsettings.json`, `.env` & Settings JSON)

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
- `KAZAK_SETTINGS_PATH`: Optional custom path for persisted settings JSON (defaults to `%LOCALAPPDATA%\kazak\settings.json` on Windows, `$XDG_CONFIG_HOME/kazak/settings.json` or `~/.config/kazak/settings.json` on Linux/macOS)

## Optional Module (`vision-module`)

Optional launchers install Python dependencies on demand and track all spawned PIDs in `.kazak.pids`:

- **Vision stack (Backend + Vision)**:
  - Windows: `.\scripts\start_full.bat`
  - Linux/macOS: `bash scripts/start_full.sh`
- **Mock vision stack (Backend + Mock Vision)**:
  - Windows: `.\scripts\start_mock.bat`
  - Linux/macOS: `bash scripts/start_mock.sh`

Stop all running components safely with `STOP_HERE.bat` / `STOP_HERE.sh`.

## Project Structure

```text
kazak/
├── assets/
│   └── logo/                   # Brand emblem SVG, multi-size PNGs & Windows ICO
├── brain-backend/              # .NET 9 ASP.NET Core API & SignalR hub
├── desktop-app/
│   └── Kazak.Desktop/          # Avalonia (.NET 9) Windows desktop companion app
├── tests/
│   ├── BrainBackend.Tests/     # xUnit backend unit & integration tests
│   └── Kazak.Desktop.Tests/    # xUnit desktop view-model, i18n & helper tests
├── chrome-extension/           # Manifest V3 Chrome extension
├── vision-module/              # Optional Python OpenCV/ONNX detector
├── scripts/                    # Optional vision/mock stack launchers
├── setup_windows.ps1           # Zero-prereq Windows setup (backend + desktop app)
├── setup_linux.sh              # Zero-prereq Linux/macOS setup
├── START_HERE.bat/.sh          # Windows (Lite/App menu) & POSIX (Lite) launchers
├── STOP_HERE.bat/.sh           # Safe repo-scoped PID stoppers
├── .env.example                # Environment variable template
└── kazak.sln                   # .NET solution file
```

## Contributing, Changelog & Security

- **Contributing**: See [CONTRIBUTING.md](CONTRIBUTING.md) for coding standards, script rules, and local CI checks.
- **Changelog**: See [CHANGELOG.md](CHANGELOG.md) for release history.
- **Security**: See [SECURITY.md](SECURITY.md) for local security guarantees and vulnerability reporting.

## License

MIT License — see [LICENSE](LICENSE).

Made by [Nhanduc2912](https://github.com/Nhanduc2912).
