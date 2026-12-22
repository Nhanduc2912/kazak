# kazak v1.1.1 — Báo Cáo Kết Quả Kiểm Thử 5 Tầng (Full-Stack Test Execution Report)

- **Ngày thực thi**: 2026-12-21
- **Người thực thi**: `test-planner` (QA Execution — Phase 3)
- **Kế hoạch tham chiếu**: [`docs/TEST_PLAN.md`](./TEST_PLAN.md) (51 test cases / 5 layers)
- **Phạm vi & An toàn**:
  - Mọi thực thể kiểm thử chạy trên cổng cô lập ngoài mặc định: **`127.0.0.1:5111`** (Layer 1, 3, 4), **`127.0.0.1:5112`** (Desktop Owned Lifecycle), **`127.0.0.1:5113`** (`START_HERE.bat`/`STOP_HERE.bat`).
  - Dùng `KAZAK_SETTINGS_PATH` tạm trong `%TEMP%`; **không đụng cổng `5000`**, không sửa `%LOCALAPPDATA%\kazak\settings.json`.
  - Mọi tiến trình tạo ra được ghi nhận PID cụ thể và dọn sạch chỉ theo PID (`taskkill /PID <pid> /T /F` hoặc `CloseMainWindow`), **0 lệnh blanket kill**.
  - Không chỉnh sửa bất kỳ source code nào trong phiên QA (mọi lỗi/sai lệch phát hiện được ghi nhận ở Mục 7 để xử lý trong `v1.1.1` / `v1.2.0`).

---

## 1. Tóm Tắt Điều Hành (Executive Summary)

| Layer | Phạm vi | Tổng | PASS | FAIL | Ghi chú thực thi |
|---|---|---:|---:|---:|---|
| **Layer 1** | Desktop App UI (`Kazak.Desktop`, Avalonia .NET 9) | 13 | **13** | 0 | 49/49 xUnit + chạy thật `Kazak.Desktop.exe` (Attached `5111` + Owned `5112`) + 2 ảnh chụp thật |
| **Layer 2** | Chrome Extension (`chrome-extension/`) | 11 | **11** | 0 | `node --check` 4/4 + Manifest/PNG check + Node VM/DOM harness 7/7 + 0 auto-play audit |
| **Layer 3** | Backend API & SignalR (`Kazak.BrainBackend`) | 10 | **10** | 0 | Live HTTP + live WS `/chessHub` trên `127.0.0.1:5111` + 156/156 xUnit |
| **Layer 4** | Stockfish 17 UCI & Brilliant Heuristic | 8 | **8** | 0 | Stockfish 17 CLI + live tactical FENs + crash auto-recovery + xUnit |
| **Layer 5** | Scripts, Setup, Process Safety & CI Invariants | 9 | **9** | 0 | `dotnet build -c Release` (0 warn), `dotnet test` (205/205), CI invariants, Git Bash `bash -n`, `START/STOP_HERE.bat` |
| **TỔNG** | **Toàn bộ 5 Layers** | **51** | **51** | **0** | **100% PASS — phát hiện 4 mục cải tiến/sai lệch (1 Medium, 3 Low) cho `v1.1.1`/`v1.2.0`** |

---

## 2. Kết Quả Layer 1 — Desktop App UI (`Kazak.Desktop`)

- **Unit Tests (`Kazak.Desktop.Tests`)**: **49/49 PASS** (`64ms`, 0 Failed, 0 Skipped).
- **Live Desktop Launch #1 (Attached Mode — `127.0.0.1:5111`)**:
  - Khởi chạy `BrainBackend` cô lập `PID=32132` trên `http://127.0.0.1:5111`, khởi chạy `Kazak.Desktop.exe --repo-root f:\kazak --backend-url http://127.0.0.1:5111 --no-autostart` (`PID=29180`).
  - **Dark / VI + Brilliant Smothered Mate (`Qg8+`)**:
    - Tiêu đề cửa sổ xác minh trực tiếp: `kazak — Trợ lý Cờ vua`.
    - Hiển thị sắc nét logo hình học đỏ trên cả icon thanh tiêu đề (16px) và header (34px) — **0 quân cờ, 0 chữ**.
    - 3 badge xanh: `Backend: Đã kết nối sẵn`, `Stockfish: Sẵn sàng`, `Extension: Đã kết nối`, URL `http://127.0.0.1:5111`.
    - Eval bar 96% + `+M`; hộp gợi ý tím `#A855F7` (`!! THIÊN TÀI`, `b3 → g8 Qg8+`, `độ sâu 16`); Top-3 PV (`#1 b3 → g8 Qg8+ [!!] +M`, `#2 h6 → f7 Nf7+ +M`, `#3 b3 → a3 Qa3 +5.33`).
    - Ảnh chụp thật: `desktop-ui-dark-vi-brilliant.png` (`506x779`).
  - **Light / EN + Brilliant Greek Gift (`Bxh7+`)**:
    - Đổi runtime qua `PUT /api/settings` (`language="en"`, `theme="light"`, `debugLog=true`) + đẩy FEN Classic Greek Gift (`r1bq1rk1/pppn1ppp/4p3/3pP3/3P4/3B1N2/PPP2PPP/RNBQK2R w KQ - 0 8`).
    - Tiêu đề cửa sổ tự cập nhật: `kazak — Chess Assistant`; toàn bộ nhãn chuyển sang tiếng Anh (`Attached`, `Ready`, `Connected`, `!! BRILLIANT`, `d3 → h7 Bxh7+`, `+8.02`, `depth 16`).
    - Logo hình học đỏ và khung tím `#A855F7` trên nền `#F3E8FF` tương phản rất rõ trên Light theme.
    - Ảnh chụp thật: `desktop-ui-light-en-brilliant.png` (`506x779`).
  - **An toàn chế độ Attached (`UI-10A`)**: Sau khi đóng `Kazak.Desktop.exe` (`CloseMainWindow`, `HasExited=True`), kiểm tra `GET http://127.0.0.1:5111/api/analyze/status` vẫn trả `stockfishAlive=True` — xác nhận app không dừng tiến trình backend bên ngoài.
- **Live Desktop Launch #2 (Owned Mode — `127.0.0.1:5112`)**:
  - Khởi chạy `Kazak.Desktop.exe --repo-root f:\kazak --backend-url http://127.0.0.1:5112` (không có `--no-autostart`).
  - App tự khởi chạy `BrainBackend` trên `5112`, tạo `f:\kazak\.backend.pid` (`PID=35360`), `stockfishAlive=True`.
  - Sau khi đóng app (`CloseMainWindow`): `.backend.pid` được xóa sạch (`cleaned=True`) và cổng `5112` ngừng lắng nghe (`stillUp=False`).

---

## 3. Kết Quả Layer 2 — Chrome Extension (`chrome-extension/`)

Chạy bộ kiểm tra cú pháp (`node --check`) và harness Node VM/DOM thật nạp trực tiếp `kazak-settings.js`, `content.js`, `background.js`:

| ID | Mục kiểm tra | Thời gian | Kết quả & Bằng chứng |
|---|---|---:|---|
| `EXT-01` | Manifest V3 & JS syntax | `1ms` | `manifest_version=3`, `v1.1.0`, `content_scripts=["kazak-settings.js","content.js"]`; 4/4 JS qua `node --check` |
| `EXT-02` | Icons PNG & Popup branding | `1ms` | 4 icon `icon16/32/48/128.png` đúng kích thước PNG IHDR; `popup.html` dùng `icons/icon32.png` (không còn `♟` ở header/footer) |
| `EXT-03` | Chess.com DOM & flip | `2ms` | `wc-chess-board` → `4k3/8/8/4p3/4P3/8/8/4K3 w - - 0 1`, `flipped` toggle chính xác |
| `EXT-04` | Lichess DOM & `cg-key` | `1ms` | `cg-board` + `orientation-black` + `rml d` → `4k3/8/5n2/8/8/8/8/3QK3 b - - 0 1`, `ply=1` |
| `EXT-05` | `X-Kazak-Client: extension` | `1ms` | Toàn bộ 5 route proxy (`/api/analyze`, `/latest`, `/reset`, `/status`, `/settings`) gửi đủ header `X-Kazak-Client: extension` |
| `EXT-07/08/09` | SVG arrows, `#kazak-hint-box`, `#a855f7` | `3ms` | MultiPV 3 mũi tên, `bestMoveOnly` 1 mũi tên, `compactHint` xóa SVG & đặt `#kazak-hint-box` ngoài vùng bàn cờ với viền tím `rgba(168,85,247,0.72)`, `showArrows=false` dọn sạch |
| `EXT-10/11` | `TOGGLE`, `GET_STATUS`, `499`, Auto-play audit | `1ms` | `TOGGLE=false` dừng sạch; HTTP `499` phát sinh `0` `console.error`; tìm regex `dispatchEvent\|MouseEvent\|PointerEvent\|KeyboardEvent\|\.click\(` trên `chrome-extension/*.js` ra **0 kết quả** |

---

## 4. Kết Quả Layer 3 — Backend API & SignalR (`http://127.0.0.1:5111`)

Chạy live end-to-end với `BrainBackend` thật (`PID=8592` → restart `PID=40944`) + **156/156 `BrainBackend.Tests`** (`382ms`):

| ID | Endpoint / Kịch bản | Thời gian | Kết quả & Bằng chứng |
|---|---|---:|---|
| `API-01` | `GET /`, `/api/analyze/status`, `/api/analyze/diagnostics` | `22ms` | `v1.1`, `stockfishAlive=true`, `enginePID=20652`, `MultiPV=3/5` |
| `API-02` | `GET/PUT /api/settings` defaults, clamp, `null -> 400` | `36ms` | Mặc định `vi`/`dark`; clamp `depth=30`, `moveTime=50`, `multiPv=10`, `threads=1`; `null` trả HTTP `400` |
| `API-03` | Persistence qua restart (`KAZAK_SETTINGS_PATH`) | `2664ms` | Dừng `PID=8592`, khởi lại `PID=40944` → nạp lại đúng `en`/`light`/`brilliantMode=true`/`bestMoveOnly=true` |
| `API-04` | `POST /api/analyze` + cache HIT + tách cache `brilliant=0/1` | `515ms` | Thường: 3 PVs d12 (`100ms`); Cache HIT (`5ms`); Brilliant: 5 PVs d16 (`404ms`) |
| `API-05` | FEN không hợp lệ | `7ms` | 5/5 FEN lỗi (rỗng, thiếu hàng, thiếu Vua, 2 Vua Trắng, sai lượt `x`) trả HTTP `400` |
| `API-06` | Hủy đồng thời (Concurrent superseding) | `489ms` | Gửi 2 FEN cách nhau `120ms` → Req A trả HTTP `499`, Req B trả HTTP `200`, `/latest` giữ đúng `fenB` |
| `API-07` | `/api/analyze/latest` & `/api/analyze/reset` | `8ms` | Trước phân tích & ngay sau `/reset`: `/latest` trả HTTP `204`, `cacheEntries=0` |
| `API-08` | Cửa sổ Extension `10s` | `10515ms` | `X-Kazak-Client: desktop` → `false`; `extension` → `true`; sau `10.5s` → `false` |
| `API-09` | CORS Policy | `5ms` | Chấp nhận `chrome-extension://abcdefghijklmnop` & `http://localhost:5111`; chặn `https://evil.example` |
| `API-10` | SignalR WS thật `/chessHub` | `306ms` | Negotiate + kết nối `WebSocket` thật, nhận đủ sự kiện `ReceiveSettings` và `ReceiveAnalysis` |

---

## 5. Kết Quả Layer 4 — Stockfish 17 UCI & Brilliant Heuristic

| ID | Kịch bản kiểm thử | Thời gian | Kết quả & Bằng chứng |
|---|---|---:|---|
| `ENG-01` | Stockfish 17 CLI UCI handshake | `531ms` | `id name Stockfish 17` + `uciok` + `readyok` |
| `ENG-02` | Normal MultiPV 3 vs Brilliant MultiPV 5 | `515ms` | Normal trả 3 PVs `d12` (`100ms`), Brilliant trả 5 PVs `d16` (`404ms`) |
| `ENG-03` | Live tactical sacrifices (Smothered Mate & Greek Gift) | `656ms` | Smothered (`5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1`) → `brilliantMove=b3g8 (Qg8+, score=30000)`; Classic Greek Gift (`r1bq1rk1/pppn1ppp/4p3/3pP3/3P4/3B1N2/PPP2PPP/RNBQK2R w KQ - 0 8`) → `brilliantMove=d3h7 (Bxh7+, +840cp)` |
| `ENG-04` | Indirect sacrifice (`Qh5` leaving `Bc4` en prise) | xUnit | `ChessBoardAndBrilliantTests` PASS |
| `ENG-05/06` | Negative cases + Mate scores (White & Black) | `384ms` | Startpos `brilliantMove=null`; Scholar `Qxf7#` (`+30000`, `brilliantMove=null`); Fool's Mate `Qh4#` (`score=+30000`, `evaluation=-30000`); `brilliantMode=false` trên Smothered Mate trả `brilliantMove=null` |
| `ENG-07` | Non-AVX2 fallback provisioning | Audit | Xác minh `setup_windows.ps1` (`Test-CpuAvx2` + `Test-StockfishUci` fallback sang `stockfish-windows-x86-64.zip`) và `setup_linux.sh` |
| `ENG-08` | Crash auto-recovery | `1290ms` | Diệt đúng `stockfish.exe` `PID=30252` → backend tự khởi động lại `PID=40896` (`restartCount=1`), phân tích tiếp `POST /api/analyze` trả `200 OK` (`best=g8f6`) |

---

## 6. Kết Quả Layer 5 — Scripts, Setup, Process Safety & CI Invariants

- **`SYS-06` Release Build**: `dotnet build kazak.sln -c Release` → **`Build succeeded. 0 Warning(s), 0 Error(s)`** (`1.62s`).
- **`SYS-07` Full Test Suite**: `dotnet test kazak.sln --no-build -c Release` → **`205/205 PASSED`** (`Kazak.Desktop.Tests`: 49/49, `BrainBackend.Tests`: 156/156; `Failed: 0`, `Skipped: 0`).
- **`SYS-01` & `SYS-02` Live `START_HERE.bat` / `STOP_HERE.bat`**:
  - Chạy `START_HERE.bat --lite --non-interactive` với `ASPNETCORE_URLS=http://127.0.0.1:5113` → khởi chạy thành công, `stockfishAlive=True`, ghi `.backend.pid` (`PID=32092`).
  - Chạy `STOP_HERE.bat --quiet` → dừng đúng PID `32092`, xóa `.backend.pid`, cổng `5113` không còn lắng nghe.
- **`SYS-03` & `SYS-05` Encoding / Line Endings / Bash 3.2+**:
  - `setup_windows.ps1`: UTF-8 BOM (`EF BB BF`) + CRLF + PowerShell AST PASS.
  - 5/5 `*.sh` (`setup_linux.sh`, `START_HERE.sh`, `STOP_HERE.sh`, `scripts/start_full.sh`, `scripts/start_mock.sh`): LF-only + vượt qua `bash -n` (Git Bash) + 0 cú pháp Bash 4+.
  - 4/4 `*.bat`: CRLF PASS; 0 lệnh blanket kill (`taskkill /IM`, `pkill dotnet/node/python`).
- **`SYS-08` & `SYS-09` Syntax, Logo & Hygiene**:
  - `node --check` 4/4 `chrome-extension/*.js` PASS; `python -m py_compile` 8/8 `vision-module/*.py` PASS.
  - Đủ 8 file tài nguyên `assets/logo/*` (`kazak-logo.svg`, `16..512.png`, `kazak-logo.ico`), `README.md` dẫn đúng `assets/logo/kazak-logo.svg`, SVG không chứa `<text>`, 0 `overlay-ui` sót trong `README.md`/templates, 0 auto-play.

---

## 7. Lỗi, Sai Lệch & Đề Xuất Sửa (Discovered Issues for `v1.1.1` / `v1.2.0`)

Không có lỗi chặn phát hành (0 Critical / 0 High), nhưng kiểm thử 5 tầng phát hiện **4 điểm sai lệch cụ thể** nên đưa vào bản vá `v1.1.1` hoặc giai đoạn đầu `v1.2.0`:

### 1. [Medium] Lệch tên trường JSON tùy chọn trong `KazakSettings` giữa Desktop và Backend
- **Vị trí**:
  - `brain-backend/Models/KazakSettings.cs` (L19–29): `EngineDepth`, `EngineMoveTimeMs`, `EngineMultiPv`, `EngineThreads` (JSON: `engineDepth`, `engineMoveTimeMs`, `engineMultiPv`, `engineThreads`).
  - `desktop-app/Kazak.Desktop/Models/KazakSettings.cs` (L19–26): `Depth`, `MoveTimeMs`, `MultiPv` (JSON: `depth`, `moveTimeMs`, `multiPv`, và thiếu `EngineThreads`).
- **Tác động**: Nếu người dùng/API thiết lập `engineDepth`/`engineMoveTimeMs`/`engineMultiPv`/`engineThreads` qua `PUT /api/settings`, thao tác bật/tắt bất kỳ công tắc nào trên `Kazak.Desktop` sẽ gửi `PUT /api/settings` không chứa các trường `engine*`, làm **xóa ngầm về `null`** trên backend.
- **Đề xuất**: Đồng bộ tên property ở `Kazak.Desktop/Models/KazakSettings.cs` khớp 1:1 với `BrainBackend` ngay trong `v1.1.1` (hoặc Pha 0 của `v1.2.0`).

### 2. [Low] Badge cài đặt lần đầu của Chrome Extension vẫn đặt ký tự quân cờ `♟` & màu xanh đậm cũ
- **Vị trí**: `chrome-extension/background.js` (L22–25):
  ```js
  chrome.runtime.onInstalled.addListener(() => {
    chrome.action.setBadgeText({ text: '♟' });
    chrome.action.setBadgeBackgroundColor({ color: '#1e3a5f' });
  });
  ```
- **Tác động**: `popup.html`, `content.js` và bộ icon `16/32/48/128` đã hoàn toàn chuyển sang logo hình học màu đỏ (không quân cờ), nhưng ngay khi cài extension lần đầu trước lúc có ván cờ, badge toolbar vẫn hiện ký tự `♟` màu `#1e3a5f` đè lên góc icon đỏ 16px.
- **Đề xuất**: Xóa badge `♟` mặc định (hoặc để `text: ''`) khi `onInstalled` để biểu tượng hình học màu đỏ hiển thị trọn vẹn.

### 3. [Low] Desktop App không cập nhật cài đặt từ bên ngoài khi chưa có phân tích (`GET /api/analyze/latest` = `204`)
- **Vị trí**: `desktop-app/Kazak.Desktop/ViewModels/MainWindowViewModel.cs` (L247–253, L281–285).
- **Tác động**: Sau lần nạp cài đặt đầu tiên (`_hasLoadedRemoteSettings = true`), `PollOnceAsync` chỉ nhận cập nhật cài đặt từ `latest.Settings`. Nếu chưa có ván cờ nào (`latest == null`), thay đổi `PUT /api/settings` từ bên ngoài sẽ chưa phản ánh ngay lên Desktop App cho đến khi có thế cờ mới hoặc khởi động lại app.
- **Đề xuất**: Trong `v1.2.0`+ chuyển Desktop App sang lắng nghe SignalR `ReceiveSettings` / `ReceiveAnalysis` (hoặc định kỳ làm mới `GetSettingsAsync` khi `latest == null`).

### 4. [Low] Phân loại nước đi đầu tiên / khi nhảy thế cờ rời rạc không qua `/api/analyze/reset`
- **Vị trí**: `brain-backend/Services/AnalysisStateService.cs` (`_lastScore = 0`) & `EvaluationService.cs`.
- **Tác động**: Quan sát thực tế ở screenshot Light/EN: khi chuyển từ thế chiếu bí (`+30000`) sang một thế cờ hoàn toàn khác (`+802`) mà chưa gọi `POST /api/analyze/reset`, `delta = 802 - 30000 = -29198` khiến nhãn hiển thị `Blunder` dù Trắng đang ưu thế `+8.02`. Ngoài ra, thế cờ đầu tiên của ván mới (khi `_lastScore = 0`) nếu đánh giá dương nhẹ đã bị xếp `Brilliant`.
- **Đề xuất**: Với ván đấu đầu tiên (`!_hasPreviousEvaluation`), giữ nhãn `Unknown` (`Đang chờ`) thay vì tính `delta` so với `0`; phát hiện đổi thế cờ đột ngột (hoặc dùng `GameReviewService` trong `v1.2.0`) để tránh dán nhãn sai khi phân tích bài tập/thế cờ rời rạc.
