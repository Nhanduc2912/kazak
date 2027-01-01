<p align="center">
  <img src="assets/logo/kazak-logo.svg" alt="kazak logo" width="120" height="120" />
</p>

<h1 align="center">kazak</h1>

<p align="center">
  <a href="https://github.com/Nhanduc2912/kazak/releases/tag/v3.0.1"><img src="https://img.shields.io/badge/Release-v3.0.1-e11d48.svg" alt="Release v3.0.1" /></a>
  <a href="https://github.com/Nhanduc2912/kazak/actions/workflows/ci.yml"><img src="https://github.com/Nhanduc2912/kazak/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green.svg" alt="License: MIT" /></a>
  <a href="https://dotnet.microsoft.com/download/dotnet/9.0"><img src="https://img.shields.io/badge/.NET-9.0-purple.svg" alt=".NET 9" /></a>
  <a href="https://stockfishchess.org/"><img src="https://img.shields.io/badge/Stockfish-17-orange.svg" alt="Stockfish 17" /></a>
  <a href="https://avaloniaui.net/"><img src="https://img.shields.io/badge/Avalonia-Desktop%20App-0d6efd.svg" alt="Avalonia UI" /></a>
  <a href="#download--tải-xuống"><img src="https://img.shields.io/badge/Platform-Windows%20%7C%20Linux%20%7C%20macOS-blue.svg" alt="Platform" /></a>
</p>

A lean, local-first real-time chess analysis companion built on **.NET 9**, **Stockfish 17**, an **Avalonia Desktop App**, and a **Manifest V3 Chrome Extension**. All engine evaluation runs 100% locally on your machine with zero external APIs, zero telemetry, clean-by-default web boards (`Alt+K` focus toggle), and strictly passive visual analysis only (no auto-play).

## Download / Tải xuống (`v3.0.1`)

> **Official Download Page / Trang tải chính thức:** **[https://nhanduc2912.github.io/kazak/](https://nhanduc2912.github.io/kazak/)**
> **All GitHub Releases & Checksums (`SHA256SUMS.txt`):** **[GitHub Release v3.0.1](https://github.com/Nhanduc2912/kazak/releases/tag/v3.0.1)** · **[`SHA256SUMS.txt`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/SHA256SUMS.txt)**

| Gói tải / Package | Tệp phát hành / Direct Download (`v3.0.1`) | Ghi chú / Notes |
|---|---|---|
| **Windows Installer (`.exe`)** *(Khuyên dùng / Recommended)* | [`kazak-Setup-v3.0.1-win-x64.exe`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/kazak-Setup-v3.0.1-win-x64.exe) | **Không cần `.bat`/`.ps1` hay `.NET SDK`**, không cần quyền Admin. Cài đặt 1 chạm (hỗ trợ nâng cấp giữ nguyên cấu hình từ `v1.5.x`/`v2.0.x`/`v3.0.0`), tự tải Stockfish 17 lần đầu và liên kết Chrome Extension ngay trong app. |
| **Windows Portable (`.zip`)** | [`kazak-v3.0.1-win-x64-portable.zip`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/kazak-v3.0.1-win-x64-portable.zip) | Bản giải nén chạy ngay (self-contained) gồm `Kazak.Desktop.exe`, `backend\BrainBackend.exe`, và `chrome-extension\`. |
| **Chrome Extension (`.zip`)** | [`kazak-v3.0.1-chrome-extension.zip`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/kazak-v3.0.1-chrome-extension.zip) | Tiện ích Manifest V3 cho Chess.com & Lichess (đã đi kèm sẵn trong gói Windows). |
| **Linux x64 (`.tar.gz`)** | [`kazak-v3.0.1-linux-x64.tar.gz`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/kazak-v3.0.1-linux-x64.tar.gz) | Gói tự chứa cho Linux x64 gồm Desktop App, Backend và launcher `START_HERE.sh`. |
| **macOS Apple Silicon (`.tar.gz`)** | [`kazak-v3.0.1-osx-arm64.tar.gz`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/kazak-v3.0.1-osx-arm64.tar.gz) | Gói tự chứa cho macOS ARM64 (M1/M2/M3/M4) gồm Desktop App, Backend và launcher `START_HERE.sh`. |
| **SHA-256 Checksums** | [`SHA256SUMS.txt`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/SHA256SUMS.txt) | Bảng mã băm SHA-256 xác thực toàn vẹn mọi gói phát hành `v3.0.1` (dùng bởi `Reset để cập nhật`). |

**3 bước bắt đầu trên Windows / 3-Step Windows Quickstart:**
1. Tải & chạy **[`kazak-Setup-v3.0.1-win-x64.exe`](https://github.com/Nhanduc2912/kazak/releases/download/v3.0.1/kazak-Setup-v3.0.1-win-x64.exe)** từ [trang tải chính thức](https://nhanduc2912.github.io/kazak/).
2. Mở **kazak** từ Desktop / Start Menu — ứng dụng tự tải **Stockfish 17** đúng kiến trúc CPU ở lần chạy đầu tiên (không cần mở PowerShell).
3. Dùng trợ lý liên kết trình duyệt ngay trong app (hoặc nạp thư mục `chrome-extension` tại `chrome://extensions` → Developer mode → Load unpacked).

## Architecture Overview

- **Core (default install & launch path)**:
  - `brain-backend/`: ASP.NET Core 9 local API (`/api/analyze*`, `/api/settings`, `/api/review/*`, `/api/games*`) and SignalR hub (`/chessHub`) backed by Stockfish 17, unified live session & SQLite game archiving (`LiveGameArchiveSession`), SAN catch-up replay, WDL % & material tracking, and `<15s` Time-Trouble Turbo.
  - `desktop-app/Kazak.Desktop/`: Monolithic frameless Avalonia (.NET 9) desktop companion app (`START_HERE.bat`) featuring an expandable 2-column Live Virtual Board + Mini Floating Board, live clocks, WDL/material bars, momentum graph, counter-attack alerts, contextual Board Review workspace, and SQLite Player Performance Insights.
  - `chrome-extension/`: Manifest V3 extension for Chess.com and Lichess with strict lifecycle phase detection (`lobby` | `playing` | `ended`), clean-by-default web board (`ShowArrows = false`), `Alt+K` instant focus hotkey, DOM SAN `[data-figurine]` parser, live clock scraping, and bilingual VI/EN/Bot game-over detection.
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

### Bản vá độ ổn định `v3.0.1`
- **Chống kẹt `restarting: true` & tự phục hồi Stockfish**: Thiết kế lại vòng lặp restart trong `StockfishService` với lock timeout `5s`, force-kill tiến trình treo + khởi động lại ngay, backoff tối đa `5s`, `finally` luôn giải phóng cờ `restarting`, và `TryEnsureAlive()` tự đánh thức engine trên request tiếp theo.
- **Siết kiểm tra `FenValidator`**: Chặn ký tự điều khiển (`\r`, `\n`, `\t`), token thừa, bên không đi đang bị chiếu / 2 Vua cạnh nhau, quyền nhập thành thiếu Vua/Xe, tốt ở hàng 1/8, số quân `>16`, và en-passant / bộ đếm nước đi sai trước khi đưa vào Stockfish 17.

### Tính năng nổi bật của phiên bản v3.0.0

- **Khung cửa sổ nguyên khối phong cách Antigravity (Monolithic Custom Chrome)**:
  - Cửa sổ không viền hệ điều hành (`NoChrome`), thanh tiêu đề 42px liền khối mang tên **`kazak`** gọn sạch, pill trạng thái **`● Sẵn sàng`**, chuyển ngôn ngữ `VI/EN`, giao diện `Sáng/Tối` và cụm nút điều khiển cửa sổ vector sắc nét.
- **Bàn cờ ảo trực tiếp 2 cột (`Bàn cờ ảo`) & Bàn cờ nổi thu gọn (`MiniHintWindow`)**:
  - Mở rộng mượt sang bố cục 2 cột (`980px`) ngay trong tab **`Trực tiếp`**: hiển thị mũi tên nước tối ưu, Top-3 PV, nước Thiên tài `#a855f7` và mũi tên đe dọa ngay trên Bàn cờ ảo Desktop kể cả khi bàn cờ web tắt mũi tên.
  - Tích hợp thanh tua lại nước đi ngay giữa trận (`|<`, `<`, `● Trực tiếp`, `>`, `>|`), bảng chấm điểm 10 cấp độ theo cặp nước đi Trắng/Đen và nút bung nhanh bàn cờ ảo `236px` ngay trong cửa sổ nổi luôn trên cùng (`Cửa sổ nổi`).
- **Bàn cờ Web sạch mặc định & Phím tắt tập trung tức thì `Alt+K`**:
  - Mặc định mới giữ bàn cờ Chess.com/Lichess sạch hoàn toàn (`ShowArrows = false`), chỉ vẽ mũi tên trên web khi bạn chủ động bật **`Mũi tên trên bàn cờ web`** hoặc kích hoạt **`⚡ Cờ chớp 1'`** trong lúc đang đấu (`playing`).
  - Bấm **`Alt+K`** ngay trên tab trình duyệt để ẩn/hiện tức thì toàn bộ lớp phủ gợi ý kèm thông báo nhỏ tự mờ sau 1,4 giây mà không làm thay đổi cài đặt đã lưu.
- **Bộ máy theo dõi ván đấu hợp nhất (Unified Live Match Engine)**:
  - Khôi phục đầy đủ biên bản SAN từ DOM (bao gồm ký hiệu quân `[data-figurine]` trên Chess.com như `Nf3`, `Bb5+`) và tự bắt kịp cả các nước Bot phản hồi siêu nhanh (`<30ms`).
  - Phân tách chặt 3 trạng thái vòng đời (`lobby` | `playing` | `ended`) để không vẽ nhầm gợi ý hay lưu rác ở trang chủ / màn chọn Bot; nhận diện chính xác kết quả tiếng Việt, tiếng Anh và đấu Bot (`"Bạn thắng!"`, `"Trắng thắng"`, `"Đen thắng"`, `"Hòa"`), tự lưu tăng dần vào SQLite `games.db` và tự mở **`Tổng kết`** 2 người chơi khi ván kết thúc.
- **Tỉ lệ Thắng/Hòa/Thua (`WDL %`) & Chênh lệch chất (Material Imbalance)**:
  - Thanh xác suất **Trắng % • Hòa % • Đen %** theo điểm centipawn và giai đoạn ván cờ, đi kèm dải quân đã ăn và điểm ưu thế chất (`+N`) cập nhật trực tiếp theo từng nước.
- **Đồng hồ trực tiếp & `⚡ Turbo <15s` khi cạn giờ (Time-Trouble Turbo)**:
  - Đọc đồng hồ hai bên theo thời gian thực; khi đồng hồ của bạn xuống dưới **15 giây**, backend tự chuyển sang ngân sách phân tích tốc độ cao tương đương Bullet (`IsTimeTroubleTurbo = true`) để phản hồi tức thì mà không ghi đè cấu hình Engine gốc.
- **Biểu đồ thế trận trực tiếp (Live Momentum Graph) & Cảnh báo `⚡ Cơ hội phản công`**:
  - Vẽ đường biến thiên thế trận ngay trong lúc đấu (bấm vào điểm bất kỳ để xem lại thế cờ) và bật băng rôn cảnh báo ngay khi đối thủ vừa đi nước `Inaccuracy`, `Mistake`, `Miss` hoặc `Blunder`.
- **Điều hướng theo ngữ cảnh & Thống kê phong độ người chơi (Player Performance Insights)**:
  - Thanh điều hướng chính tinh gọn còn 2 tab (**`Trực tiếp`** và **`Lịch sử ván đấu`**); không gian **`Bàn cờ & Xem lại`** (hỗ trợ 10 cấp độ badge `!!`, `!`, `★`, `Book`, `?!`, `?`, `Miss`, `??`, `Retry Mistake`, `What-If Sandbox`, `Batch Deep Review`, `PGN Import/Export`) chỉ mở ra đúng lúc bạn chọn ván cờ hoặc bấm từ bảng `Tổng kết`, kèm nút **`← Quay lại Lịch sử`**.
  - Đầu mục **`Lịch sử ván đấu`** bổ sung dải **Player Performance Insights** (`/api/games/insights`): tổng số ván, tỉ lệ Thắng/Hòa/Thua, độ chính xác trung bình và khai cuộc ECO hiệu quả nhất.
- **Chế độ Cờ chớp 1' (`⚡ Bullet 1'`), 5 mức sức mạnh Stockfish 17 & 277 khai cuộc VI/EN**:
  - Quan sát DOM **18ms** + `MultiPV=1`, `80ms` cho cờ chớp; 5 preset sức mạnh (`Beginner ~1350` đến `Max Full Stockfish 17`); nhận diện ngoại tuyến 1.101 thế cờ ECO A00–E99 kèm 277 tên khai cuộc song ngữ Việt/Anh.
- **Trợ lý liên kết Trình duyệt & Cập nhật 1-Click (`Reset để cập nhật`)**:
  - Tự phát hiện trình duyệt Chromium mặc định (Chrome, Edge, Brave, Cốc Cốc, Vivaldi, Opera) với danh sách chẩn đoán 5 bước; tự tải Stockfish 17 (AVX2 / non-AVX2) ở lần mở đầu; tự kiểm tra bản mới trên GitHub Releases, đối chiếu `SHA256SUMS.txt` và nâng cấp tại chỗ giữ nguyên dữ liệu `%LOCALAPPDATA%\kazak\`.
- **Kiểm thử tự động toàn diện**: **Hơn 630 kiểm thử tự động** bao phủ `.NET 9 Backend`, `Avalonia Desktop` và `Chrome Extension` trên cả Windows và Linux CI.

### Ảnh chụp màn hình / Screenshots

> *Screenshot placeholders — replace with captured PNGs before publishing release notes.*

| Giao diện Tối (Dark Mode) | Giao diện Sáng (Light Mode) | Cửa sổ Mini Gợi Ý (Always-on-Top) |
|---|---|---|
| `![kazak Desktop Dark](docs/screenshots/desktop-dark.png)` *(coming soon)* | `![kazak Desktop Light](docs/screenshots/desktop-light.png)` *(coming soon)* | `![kazak Mini Hint](docs/screenshots/mini-hint.png)` *(coming soon)* |

## Build from Source (For Developers / Dành cho lập trình viên)

> **Người dùng cuối (End Users):** Bạn không cần làm các bước bên dưới — hãy tải trực tiếp bộ cài đặt tại **[https://nhanduc2912.github.io/kazak/](https://nhanduc2912.github.io/kazak/)** hoặc mục [Download / Tải xuống](#download--tải-xuống).

The developer setup scripts automatically bootstrap **.NET 9** (into `.dotnet/` without admin rights if missing) and download the OS/CPU-appropriate **Stockfish 17** binary (with automatic non-AVX2 fallback on older x64 CPUs) into `brain-backend/Engine/`.

### Windows (Windows 10 / 11 — PowerShell 5.1+)

```powershell
# 1. Clone repository (or extract downloaded ZIP)
git clone https://github.com/Nhanduc2912/kazak.git
cd kazak

# 2. One-time setup (recommended: works even when Windows blocks unsigned .ps1 scripts; you can also double-click SETUP_WINDOWS.bat)
.\SETUP_WINDOWS.bat
# Or invoke PowerShell directly with Bypass:
# powershell -NoProfile -ExecutionPolicy Bypass -File .\setup_windows.ps1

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
| `/api/analyze` | `POST` | Analyze a FEN position + optional `gameMeta` (`gamePhase`, `moveHistorySan`, clocks, players); returns evaluation, `wdl`, `material`, `isTimeTroubleTurbo`, echoed `settings`, and optional `brilliantMove` / `san` |
| `/api/analyze/status` | `GET` | Engine status, request/cache metrics, and Chrome extension presence (`extension.connected` / `lastSeenUtc` via `X-Kazak-Client: extension`) |
| `/api/analyze/diagnostics` | `GET` | Engine diagnostics, resolved Stockfish path, and uptime |
| `/api/analyze/latest` | `GET` | Most recent analysis result (includes echoed `settings`) |
| `/api/analyze/reset` | `POST` | Cancel active search, reset evaluation baseline, and clear FEN cache |
| `/api/settings` | `GET` | Fetch current persisted `KazakSettings` (including live engine options; fresh default `showArrows: false`) |
| `/api/settings` | `PUT` | Validate, persist, apply UCI options, and broadcast updated `KazakSettings` via SignalR `ReceiveSettings` |
| `/api/review/current` | `GET` | Unified 2-player live game review summary (White/Black Accuracy%, Est. ELO, 10-tier counts, WDL, Material, Counter-Attack alert, `liveMoves`) |
| `/api/review/last` | `GET` | Most recently completed game review summary |
| `/api/review/reset` | `POST` | Reset the active game review tracker |
| `/api/games` | `GET` | List archived games from SQLite (paginated, searchable, filterable) |
| `/api/games/insights` | `GET` | Aggregated Player Performance Insights (total/completed games, W/D/L win rate %, avg user accuracy %, strongest ECO opening) |
| `/api/games/{id}` | `GET` | Fetch full archived game detail (10-tier counts, evals, player links) |
| `/api/games/{id}/analyze` | `POST` / `DELETE` | Start or cancel Batch Deep Review for an archived game |
| `/api/games/import-pgn` | `POST` | Import a PGN game into the local SQLite archive |
| `/api/games/{id}/pgn` | `GET` | Export an archived game as annotated PGN |
| `/api/games/sandbox-analyze` | `POST` | Analyze a What-If Sandbox position without mutating archived game state |
| `/api/games/{id}` | `DELETE` | Delete an archived game from SQLite |
| `/chessHub` | `WS` | SignalR hub broadcasting live analysis (`ReceiveAnalysis`), settings (`ReceiveSettings`), unified review (`ReceiveReviewSummary`), and SQLite archive updates (`ReceiveArchivedGameUpdate`) |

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
├── site/                       # Official GitHub Pages download website (index.html, logo.svg)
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
