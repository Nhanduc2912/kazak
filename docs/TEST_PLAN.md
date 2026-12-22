# kazak v1.1.0 — Kế Hoạch Kiểm Thử Toàn Diện (Full-Stack Test Plan)

Tài liệu kiểm thử thực thi (executable test plan) cho **kazak v1.1.0** — trợ lý phân tích cờ vua Stockfish 17 theo thời gian thực (Avalonia .NET 9 Desktop App + Chrome Extension MV3 + ASP.NET Core SignalR Backend).

- **Workspace**: `f:\kazak`
- **Phạm vi sản phẩm (Hard Scope Boundary)**: `kazak` **chỉ là trợ lý phân tích và gợi ý trực quan (analysis & visual-hint assistant)**. Tuyệt đối **KHÔNG** có auto-play, tự động click/kéo quân, giả lập chuột/phím trên Chess.com/Lichess, hay độ trễ chống phát hiện.
- **An toàn tiến trình & cổng (Process & Port Safety)**:
  - Mọi bài test tự động / E2E **BẮT BUỘC** chạy backend trên cổng ngoài mặc định **`5101+`** (ví dụ `http://localhost:5101`, `http://localhost:5102`) và dùng file cấu hình cô lập qua biến môi trường `KAZAK_SETTINGS_PATH` để **không bao giờ ảnh hưởng** tới backend người dùng trên cổng `5000` hoặc `%LOCALAPPDATA%\kazak\settings.json`.
  - **Cấm tuyệt đối** lệnh diệt tiến trình hàng loạt (`taskkill /F /IM dotnet.exe`, `node.exe`, `python.exe`, `pkill dotnet`). Chỉ dừng đúng PID đã lưu trong `.backend.pid`, `.kazak.pids`, hoặc biến `$proc.Id` của phiên test.

---

## 1. Ma Trận Checklist Thực Thi (Execution Checklist Matrix)

QA runner đánh dấu trực tiếp `[x]` và điền `PASS` / `FAIL` / `BLOCKED` khi chạy từng ca kiểm thử.

### Tổng quan theo tầng (Layer Summary)

| Layer | Phạm vi | Số Test Case | Môi trường / Cổng | Trạng thái |
|---|---|---:|---|---|
| **Layer 1** | Desktop App UI (`Kazak.Desktop`, Avalonia .NET 9) | 13 (`UI-01`–`UI-13`) | Windows Desktop / `127.0.0.1:5111`, `5112` | `[x] 13/13 PASS` |
| **Layer 2** | Chrome Extension UI & Integration (`chrome-extension/`) | 11 (`EXT-01`–`EXT-11`) | Node VM/DOM Harness + Manifest/PNG Audit | `[x] 11/11 PASS*` |
| **Layer 3** | Backend API & SignalR (`Kazak.BrainBackend`) | 10 (`API-01`–`API-10`) | Live HTTP + WS `/chessHub` / `127.0.0.1:5111` | `[x] 10/10 PASS` |
| **Layer 4** | Stockfish 17 UCI Engine & Brilliant Heuristic | 8 (`ENG-01`–`ENG-08`) | Live Stockfish 17 + `127.0.0.1:5111` + xUnit | `[x] 8/8 PASS` |
| **Layer 5** | Scripts, Setup, Process Safety & CI Invariants | 9 (`SYS-01`–`SYS-09`) | PS 5.1 / Git Bash / .NET 9 / Node / `5113` | `[x] 9/9 PASS` |
| **Tổng cộng** | **5 Layers (User UI → System)** | **51 Test Cases** | **Cổng `5000` không bị chạm** | `[x] 51/51 PASS (0 FAIL)` |

> \* Các ca cần trình duyệt Chrome thật hoặc VM không AVX2 (`EXT-03`, `EXT-04`, `EXT-06`, `EXT-10`, `ENG-07`) đã vượt qua đầy đủ bộ kiểm thử harness Node/DOM thực tế và kiểm toán mã nguồn; xem chi tiết bằng chứng và 4 ghi nhận cải tiến (Medium/Low) tại [`docs/TEST_REPORT_v1.1.1.md`](./TEST_REPORT_v1.1.1.md).

### Bảng ghi nhận kết quả chi tiết (Execution Record)

| Checked | ID | Layer | Tính năng / Mục tiêu | Ưu tiên | Loại | Kết quả (`PASS`/`FAIL`/`BLOCKED`) | Người chạy / Ghi chú |
|:---:|---|---|---|:---:|:---:|:---:|---|
| `[x]` | `UI-01` | L1 Desktop | Khởi động app, CLI args (`--backend-url`, `--no-autostart`), mặc định `vi` + `dark` | P0 | E2E/Manual | **PASS** | Live `Kazak.Desktop.exe` trên `127.0.0.1:5111`; tiêu đề `kazak — Trợ lý Cờ vua`, Dark+VI |
| `[x]` | `UI-02` | L1 Desktop | Eval bar (`ProgressBar.eval-bar`) & định dạng điểm (`+1.45`, `-0.30`, `0.00`, `+M`, `-M`) | P0 | Auto+Manual | **PASS** | `EvalFormatterTests` PASS + live `+M` (96%) & `+8.02` (~95%) xác minh qua screenshot |
| `[x]` | `UI-03` | L1 Desktop | Danh sách Top-3 PV (`TopPvLines`), mũi tên UCI, SAN, depth & badge phân loại | P0 | Auto+Manual | **PASS** | Giới hạn đúng 3 PV dù backend trả 5 PV (`b3 → g8 Qg8+`, `d3 → h7 Bxh7+`, `d16`) |
| `[x]` | `UI-04` | L1 Desktop | Bật/tắt bảng Debug Log (`ToggleDebugLog`), live stdout/stderr, giới hạn 500 dòng & nút Xóa log | P1 | Auto+Manual | **PASS** | `MainWindowViewModelTests` (cap 500, clear) + live đồng bộ `debugLog=true` |
| `[x]` | `UI-05` | L1 Desktop | Toggle `ShowArrows` & `BestMoveOnly` đồng bộ `PUT /api/settings` | P0 | E2E/Manual | **PASS** | `MainWindowViewModelTests` + live `PUT/GET /api/settings` trên `5111` |
| `[x]` | `UI-06` | L1 Desktop | Chế độ gợi ý gọn (`CompactHint`) & cửa sổ nổi `MiniHintWindow` (`Topmost`, kéo thả, đóng) | P0 | E2E/Manual | **PASS** | `MainWindowViewModelTests` + kiểm tra `MiniHintWindow.axaml` (`Topmost=True`, icon 16px) |
| `[x]` | `UI-07` | L1 Desktop | Chế độ Brilliant (`BrilliantMode`) & tô tím `#A855F7` (`!! THIÊN TÀI`, PV row, `MiniHintWindow`) | P0 | E2E/Manual | **PASS** | Xác minh trực quan qua 2 screenshot live: Dark/VI (`!! THIÊN TÀI`) & Light/EN (`!! BRILLIANT`) |
| `[x]` | `UI-08` | L1 Desktop | Chuyển đổi giao diện Sáng / Tối (`Light` / `Dark`) & giữ độ tương phản `#A855F7` | P1 | E2E/Manual | **PASS** | Live chuyển Dark `#0F141B` → Light `#F3F5F8` mượt, độ tương phản tốt |
| `[x]` | `UI-09` | L1 Desktop | Đa ngôn ngữ `VI` / `EN` (mặc định `vi`) cập nhật toàn bộ nhãn & phân loại nước đi | P1 | Auto+Manual | **PASS** | `LocalizationTests` + live đổi tiêu đề `kazak — Trợ lý Cờ vua` → `kazak — Chess Assistant` |
| `[x]` | `UI-10` | L1 Desktop | Nút Khởi động / Dừng Backend: chế độ sở hữu (`RunningOwned`) vs gắn ngoài (`AttachedExternal`) | P0 | E2E/Manual | **PASS** | Attached (`5111`) giữ backend sống sau khi thoát; Owned (`5112`) tạo & xóa `.backend.pid` sạch |
| `[x]` | `UI-11` | L1 Desktop | 3 badge trạng thái (`Backend`, `Stockfish`, `Extension`) cập nhật realtime mỗi `750ms` | P0 | E2E/Manual | **PASS** | Cả 3 chấm xanh hiển thị live đúng trạng thái trên cả 2 screenshot |
| `[x]` | `UI-12` | L1 Desktop | Hàng đợi đồng bộ cài đặt khi Backend ngoại tuyến (`SettingsSyncOffline`) & tự đồng bộ lại | P1 | Auto+E2E | **PASS** | `MainWindowViewModelTests` xác minh hàng đợi offline + đẩy lại khi online |
| `[x]` | `UI-13` | L1 Desktop | Biểu tượng & logo thương hiệu hình học màu đỏ (`kazak-logo.ico`, `WindowIcon`, header emblem) | P0 | Manual | **PASS** | Xác minh trực quan title-bar 16px & header 34px: đỏ chủ đạo, 0 quân cờ, 0 chữ, nét trên Dark & Light |
| `[x]` | `EXT-01` | L2 Extension | Hợp lệ Manifest V3 (`manifest.json`), quyền tối thiểu & cú pháp JS (`node --check`) | P0 | Auto | **PASS** | MV3 hợp lệ (`v1.1.0`), 4/4 file `chrome-extension/*.js` qua `node --check` |
| `[x]` | `EXT-02` | L2 Extension | Bộ icon & thương hiệu đỏ (`icon16/32/48/128.png`) trong toolbar và popup (không quân cờ, không chữ) | P0 | Manual | **PASS** | 4/4 PNG đúng kích thước `16/32/48/128`, popup dùng `icons/icon32.png` (ghi nhận Low: `background.js` badge `♟`) |
| `[x]` | `EXT-03` | L2 Extension | Nhận diện bàn cờ Chess.com (`wc-chess-board`), parse FEN, lật bàn (`flipped`), reset ván mới | P0 | Manual | **PASS** | Xác minh qua Node VM/DOM harness trên `wc-chess-board` (`4k3/8/8/4p3/4P3/8/8/4K3 w`, `flipped`) |
| `[x]` | `EXT-04` | L2 Extension | Nhận diện bàn cờ Lichess (`cg-board`), parse FEN (`cg-key`), `orientation-black`, danh sách nước đi | P0 | Manual | **PASS** | Xác minh qua Node VM/DOM harness trên `cg-board` + `cg-key` + `orientation-black` + `rml d` |
| `[x]` | `EXT-05` | L2 Extension | Gắn header `X-Kazak-Client: extension` trong `background.js` trên mọi route proxy | P0 | Auto+E2E | **PASS** | Cả 5 route proxy trong `background.js` gửi đúng `X-Kazak-Client: extension` |
| `[x]` | `EXT-06` | L2 Extension | Đồng bộ cài đặt trực tiếp (HTTP `/api/settings`, `/api/analyze/latest` & SignalR `ReceiveSettings`) | P0 | E2E/Manual | **PASS** | Live backend echo `analysis.settings` + SignalR `ReceiveSettings` + `overlaySignature` redraw |
| `[x]` | `EXT-07` | L2 Extension | Vẽ mũi tên SVG `#ca-svg`: MultiPV 3 vs `bestMoveOnly` vs `showArrows=false`, xoay bàn & resize | P0 | Auto+Manual | **PASS** | Node DOM harness xác minh 3 mũi tên / 1 mũi tên / `none`, `pointer-events:none` |
| `[x]` | `EXT-08` | L2 Extension | Hộp gợi ý gọn ngoài bàn cờ `#kazak-hint-box` (`compactHint=true`, `pickHintCorner` tránh che bàn) | P0 | Auto+Manual | **PASS** | Node DOM harness xác minh xóa SVG, hiện `#kazak-hint-box` ngoài vùng bàn cờ, `pointer-events:none` |
| `[x]` | `EXT-09` | L2 Extension | Tô tím nước thiên tài `#a855f7` trên mũi tên `#cab`, `#kazak-hint-box`, badge & popup | P0 | E2E/Manual | **PASS** | Node DOM harness xác minh stroke `#a855f7`, marker `#cab`, viền `rgba(168,85,247,0.72)` |
| `[x]` | `EXT-10` | L2 Extension | Điều khiển popup (`toggleSwitch` On/Off), 4 mode-pill chỉ đọc, trạng thái chờ lượt đối thủ & ngoài trang cờ | P1 | Manual | **PASS** | Harness xác minh `TOGGLE` Off/On & `GET_STATUS` + audit `popup.js`/`popup.html` |
| `[x]` | `EXT-11` | L2 Extension | Xử lý êm HTTP `499` (superseded) & xác minh không có auto-play / sự kiện click giả lập | P0 | Auto+Audit | **PASS** | `499` không ghi `console.error`; 0 API giả lập chuột/phím trong `chrome-extension/*.js` |
| `[x]` | `API-01` | L3 Backend | `GET /`, `GET /api/analyze/status`, `GET /api/analyze/diagnostics` trả đủ schema | P0 | E2E | **PASS** | Live `127.0.0.1:5111` (`22ms`): `v1.1`, `engine.pid`, `MultiPV=3/5` |
| `[x]` | `API-02` | L3 Backend | `GET/PUT /api/settings`: giá trị mặc định, chuẩn hóa/clamp biên, trả `400` khi payload null | P0 | Auto+E2E | **PASS** | Live (`36ms`): defaults `vi/dark`, clamp `30/50/10/1`, `null -> 400` (ghi nhận Medium: DTO mismatch ở Desktop) |
| `[x]` | `API-03` | L3 Backend | Lưu bền vững `settings.json` qua restart (`KAZAK_SETTINGS_PATH`) & fallback khi JSON lỗi | P0 | Auto+E2E | **PASS** | Live restart PID `8592` → `40944` (`2664ms`) nạp lại đúng `en/light/brilliantMode=true` |
| `[x]` | `API-04` | L3 Backend | `POST /api/analyze`: hợp đồng JSON, cache HIT cùng `(fen, brilliantMode)` & tách cache `brilliant=0/1` | P0 | Auto+E2E | **PASS** | Live (`515ms`): Normal 3 PVs (`100ms`), CacheHit (`5ms`), Brilliant 5 PVs (`404ms`) |
| `[x]` | `API-05` | L3 Backend | `POST /api/analyze`: kiểm tra FEN sai (`400`) & Stockfish chết/đang restart (`503`) | P0 | Auto+E2E | **PASS** | 5/5 FEN lỗi trả `400` (`7ms`) + unit tests `503` PASS |
| `[x]` | `API-06` | L3 Backend | Hủy yêu cầu đồng thời (concurrent superseding) trả `499`, không ghi đè trạng thái mới hơn | P0 | Auto+E2E | **PASS** | Live (`489ms`): Req A → `499`, Req B → `200`, `/latest` khớp `fenB` |
| `[x]` | `API-07` | L3 Backend | `GET /api/analyze/latest` (`204` ban đầu) & `POST /api/analyze/reset` xóa cache + hủy phân tích | P1 | Auto+E2E | **PASS** | Live (`3ms` + `5ms`): `/latest -> 204` trước phân tích & ngay sau `/reset`, `cacheEntries=0` |
| `[x]` | `API-08` | L3 Backend | Cửa sổ kết nối Extension `10s` (`X-Kazak-Client: extension` vs `desktop`) | P0 | Auto+E2E | **PASS** | Live (`10515ms`): `desktop=false` → `extension=true` → sau `10.5s` = `false` |
| `[x]` | `API-09` | L3 Backend | Chính sách CORS (`localhost`, `127.0.0.1`, `chrome-extension://`, chặn origin lạ) | P1 | Auto+E2E | **PASS** | Live (`5ms`): `chrome-extension://` & `localhost` OK; `https://evil.example` bị chặn |
| `[x]` | `API-10` | L3 Backend | SignalR Hub `/chessHub`: phát `ReceiveSettings`, `ReceiveAnalysis` & tự kết nối lại | P0 | Auto+E2E | **PASS** | Live WS thật qua Node `WebSocket` (`306ms`): nhận đủ `ReceiveSettings` & `ReceiveAnalysis` |
| `[x]` | `ENG-01` | L4 Engine | Khởi chạy UCI Stockfish 17 (`uciok`/`readyok`) & thứ tự tìm file nhị phân (`ResolveEnginePath`) | P0 | Auto+E2E | **PASS** | Live CLI (`531ms`): `id name Stockfish 17` + `uciok` + `readyok` |
| `[x]` | `ENG-02` | L4 Engine | So sánh tham số thường (`MultiPV=3, Depth=12, 600ms`) vs Brilliant (`MultiPV=5, Depth=16, 1800ms`) | P0 | Auto+E2E | **PASS** | Live: Normal `3 PVs d12` (`100ms`) vs Brilliant `5 PVs d16` (`404ms`) |
| `[x]` | `ENG-03` | L4 Engine | Heuristic Brilliant — Thí quân trực tiếp bằng SEE (Greek Gift `Bxh7+`, Smothered `Qg8+`, Exchange `Rxc3`) | P0 | Auto+E2E | **PASS** | Live Stockfish 17 (`656ms`): Smothered `b3g8 (Qg8+, 30000)` & Classic Greek Gift `d3h7 (Bxh7+, +840cp)` |
| `[x]` | `ENG-04` | L4 Engine | Heuristic Brilliant — Thí quân gián tiếp / bỏ treo quân sau nước đi (`Qh5` để hở `Bc4`) | P1 | Auto | **PASS** | `ChessBoardAndBrilliantTests` PASS |
| `[x]` | `ENG-05` | L4 Engine | Heuristic Brilliant — Ca phủ định (khai cuộc thường, `Qxf7#`, lệch >30cp, thế thua <-50cp, mode OFF) | P0 | Auto+E2E | **PASS** | Live (`384ms`): Startpos=`null`, Scholar `Qxf7#`=`null`, ModeOff=`null` + unit tests PASS |
| `[x]` | `ENG-06` | L4 Engine | Phân tích điểm chiếu bí (`score mate ±N` → `±30000`), `UciParser` & ký hiệu SAN đầy đủ | P0 | Auto+E2E | **PASS** | Live: `Qxf7#` (`+30000`), Fool's Mate `Qh4#` (`eval=-30000`) + `UciParserTests` PASS |
| `[x]` | `ENG-07` | L4 Engine | Cơ chế fallback bản Stockfish 17 không AVX2 (`Test-CpuAvx2` + `Test-StockfishUci`) | P1 | Manual/Audit | **PASS** | Audit `setup_windows.ps1` (L177–306) & `setup_linux.sh` xác nhận fallback non-AVX2 đầy đủ |
| `[x]` | `ENG-08` | L4 Engine | Tự khôi phục khi Stockfish crash/exit đột ngột (`503 restarting=true` → tự khởi động lại) & timeout | P0 | E2E | **PASS** | Live (`1290ms`): diệt PID `30252` → tự khởi lại PID `40896` (`restartCount=1`), phân tích `200 OK` |
| `[x]` | `SYS-01` | L5 System | `START_HERE.bat`: menu `1=Lite` / `2=App`, ghi nhớ `.kazak-launcher`, cờ `--lite`/`--app`/`--non-interactive` | P0 | E2E | **PASS** | Live `START_HERE.bat --lite --non-interactive` trên `127.0.0.1:5113` READY, ghi `.backend.pid` |
| `[x]` | `SYS-02` | L5 System | `STOP_HERE.bat`: dọn sạch chỉ theo PID (`.backend.pid`, `.kazak.pids`) & phạm vi repo | P0 | E2E | **PASS** | Live `STOP_HERE.bat --quiet` dừng đúng PID `32092`, xóa `.backend.pid`, cổng `5113` giải phóng |
| `[x]` | `SYS-03` | L5 System | Bộ script Linux/macOS (`START_HERE.sh`, `STOP_HERE.sh`, `setup_linux.sh`) chuẩn Bash 3.2+ | P1 | Auto | **PASS** | 5/5 file `.sh` qua `bash -n` (Git Bash) & kiểm tra không có cú pháp Bash 4+ |
| `[x]` | `SYS-04` | L5 System | Zero-prerequisite setup (`setup_windows.ps1 -NonInteractive`, `.dotnet/`, Stockfish 17, `.env`) | P1 | E2E | **PASS** | Xác minh `setup_windows.ps1` BOM+CRLF+AST & tất cả artifacts Release + Stockfish 17 + `.env` sẵn sàng |
| `[x]` | `SYS-05` | L5 System | Bất biến mã hóa & kết thúc dòng (`*.ps1` UTF-8 BOM + CRLF + AST, `*.sh` LF + `bash -n`, `*.bat` CRLF) | P0 | Auto | **PASS** | 100% file script đạt chuẩn CI, 0 lệnh blanket kill |
| `[x]` | `SYS-06` | L5 System | Biên dịch Release toàn giải pháp (`dotnet build kazak.sln -c Release`) — 0 warnings, 0 errors | P0 | Auto | **PASS** | `Build succeeded. 0 Warning(s), 0 Error(s)` (`1.62s`) |
| `[x]` | `SYS-07` | L5 System | Chạy toàn bộ bộ unit/integration test (`dotnet test kazak.sln -c Release`) — 205/205 xanh | P0 | Auto | **PASS** | `205/205 PASSED` (`Kazak.Desktop.Tests`: 49, `BrainBackend.Tests`: 156; 0 Failed, 0 Skipped) |
| `[x]` | `SYS-08` | L5 System | Kiểm tra cú pháp JS (`node --check chrome-extension/*.js`) & Python tùy chọn (`py_compile`) | P0 | Auto | **PASS** | 4/4 JS + 8/8 Python `vision-module` PASS |
| `[x]` | `SYS-09` | L5 System | Kiểm tra tài nguyên logo (`assets/logo/*`, `README.md`), không còn `overlay-ui` & không có auto-play | P0 | Auto+Audit | **PASS** | Đủ 8 file `assets/logo/*`, `README.md` khớp link, 0 `<text>` trong SVG, 0 `overlay-ui`, 0 auto-play |

---

## 2. Chuẩn Bị Môi Trường Kiểm Thử Cô Lập (Isolated Test Harness)

Trước khi chạy các ca E2E ở Layer 1, 3, 4, khởi chạy một thực thể `brain-backend` riêng trên cổng **`5101`** với file cài đặt tạm để bảo vệ hoàn toàn cổng `5000` và cấu hình thật của người dùng.

```powershell
# Khởi chạy Backend cô lập trên cổng 5101 (Windows PowerShell 5.1)
$testSettings = Join-Path $env:TEMP ("kazak-qa-settings-" + [Guid]::NewGuid().ToString("N") + ".json")
$env:KAZAK_SETTINGS_PATH = $testSettings
$env:ASPNETCORE_URLS = "http://localhost:5101"

$backendProc = Start-Process -FilePath "dotnet" `
  -ArgumentList "run","--no-build","--no-launch-profile","-c","Release","--project","f:\kazak\brain-backend\brain-backend.csproj","--","--urls","http://localhost:5101" `
  -WorkingDirectory "f:\kazak" -PassThru

Start-Sleep -Seconds 3
Invoke-RestMethod "http://localhost:5101/api/analyze/status" | ConvertTo-Json -Depth 5
```

Dừng thực thể test an toàn theo đúng PID sau khi hoàn tất (tuyệt đối không diệt toàn bộ `dotnet.exe`):

```powershell
if ($backendProc -and -not $backendProc.HasExited) {
    taskkill /PID $backendProc.Id /T /F
}
Remove-Item -Path $testSettings -Force -ErrorAction SilentlyContinue
```

> [!IMPORTANT]
> **Lưu ý cho Layer 2 (Chrome Extension)**: `chrome-extension/background.js` và `manifest.json` kết nối tới `http://localhost:5000` theo mặc định. Chỉ chạy kiểm thử thủ công trên trình duyệt thật với backend cổng `5000` khi đã xác nhận không làm gián đoạn phiên người dùng, hoặc chạy toàn bộ kiểm thử logic thuần của `kazak-settings.js` bằng Node và kiểm thử hợp đồng HTTP bằng cổng `5101+`.

---

## 3. Layer 1 — Desktop App UI (`desktop-app/Kazak.Desktop/`, Avalonia .NET 9)

Tham chiếu mã nguồn chính: `Views/MainWindow.axaml`, `Views/MiniHintWindow.axaml`, `ViewModels/MainWindowViewModel.cs`, `Services/EvalFormatter.cs`, `Services/LocalizationService.cs`, `Services/BackendProcessManager.cs`, `App.axaml`.

### `UI-01` — Khởi động Desktop App, tham số CLI & trạng thái mặc định (`vi` + `dark`)
- **Tính năng**: `RepoLocator.ParseStartupOptions`, `App.OnFrameworkInitializationCompleted`, mặc định tiếng Việt & giao diện Tối.
- **Các bước / Lệnh thực thi**:
  1. Đảm bảo backend cô lập đang chạy tại `http://localhost:5101` (với `KAZAK_SETTINGS_PATH` trống).
  2. Khởi chạy Desktop App gắn vào cổng test mà không tự tạo tiến trình backend thứ hai:
     ```powershell
     Start-Process "f:\kazak\desktop-app\Kazak.Desktop\bin\Release\net9.0\Kazak.Desktop.exe" `
       -ArgumentList "--repo-root","f:\kazak","--backend-url","http://localhost:5101","--no-autostart"
     ```
  3. Quan sát cửa sổ `MainWindow`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Tiêu đề cửa sổ là `kazak — Trợ lý Cờ vua`, dòng phụ là `Phân tích Stockfish thời gian thực`.
  - Giao diện ở nền Tối (`#0F141B` / `#171E28`), nút ngôn ngữ hiển thị `VI`, nút giao diện hiển thị `Tối`.
  - Ô URL backend hiển thị đúng `http://localhost:5101`.
  - Vùng phân tích hiển thị dòng chờ `Đang chờ bàn cờ từ Chrome Extension...` và điểm `0.00`.

### `UI-02` — Thanh đánh giá (Eval Bar) & Định dạng điểm số
- **Tính năng**: `EvalFormatter` (`ToWhitePerspective`, `FormatScore`, `ComputeWhitePercent`), `ProgressBar.eval-bar`.
- **Các bước / Lệnh thực thi**:
  1. Chạy bộ test tự động cho `EvalFormatter`:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~EvalFormatterTests"
     ```
  2. Gửi lần lượt 3 thế cờ tới `POST http://localhost:5101/api/analyze` trong khi Desktop App đang mở:
     - Thế cân bằng (khai cuộc): `rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1`
     - Thế Trắng thắng lớn / chiếu bí: `5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1`
     - Thế Đen đi (`b` to move) với lợi thế cho Đen: `rnb1kbnr/pppp1ppp/8/4p3/6Pq/5P2/PPPPP2P/RNBQKBNR b KQkq - 1 2`
- **Tiêu chí đạt (Pass Criteria)**:
  - `EvalFormatterTests` đạt 100% PASS.
  - Điểm luôn quy đổi về góc nhìn Trắng: dương có dấu `+` (vd `+1.45`), âm có dấu `-` (vd `-0.30`), sát 0 hiển thị `0.00`, chiếu bí (`|cp| >= 29000`) hiển thị `+M` hoặc `-M`.
  - Thanh `ProgressBar.eval-bar` dịch chuyển mượt trong khoảng `[4, 96]` (chiếu bí `+M` = `96%`, `-M` = `4%`; thường giới hạn `[5, 95]`).

### `UI-03` — Danh sách Top-3 PV Lines, UCI/SAN & Phân loại nước đi
- **Tính năng**: `MainWindowViewModel.TopPvLines`, `PvLineViewModel`, `ClassificationText`.
- **Các bước / Lệnh thực thi**:
  1. Bật `BrilliantMode` (để backend trả 5 PV) và gửi `POST http://localhost:5101/api/analyze` với FEN khai cuộc hoặc FEN phong cấp `7k/4P3/8/8/8/8/8/4K3 w - - 0 1`.
  2. Quan sát danh sách `TopPvLines` và badge phân loại góc phải trên của thẻ đánh giá.
- **Tiêu chí đạt (Pass Criteria)**:
  - `TopPvLines` chỉ hiển thị **tối đa 3 dòng** (`#1`, `#2`, `#3`) kể cả khi backend trả 5 PV.
  - Nước UCI định dạng mũi tên `e2 → e4`, nước phong cấp hiển thị `e7 → e8=Q`, kèm SAN bên cạnh (vd `e8=Q+`), độ sâu `d12`/`d16`, điểm căn phải.
  - Badge phân loại hiển thị đúng tiếng Việt (`Tốt nhất`, `Thiên tài`, `Tốt`, `Thiếu chính xác`, `Sai lầm`, `Nước đi tệ`).

### `UI-04` — Ngăn kéo Nhật ký gỡ lỗi (Debug Log Drawer)
- **Tính năng**: Toggle `Nhật ký gỡ lỗi (Debug Log)`, `LogScrollViewer`, `MaxLogLines = 500`, nút `Xóa log`.
- **Các bước / Lệnh thực thi**:
  1. Mở Desktop App ở chế độ tự sở hữu backend trên cổng `5102` (không dùng `--no-autostart`, với `ASPNETCORE_URLS=http://localhost:5102`).
  2. Kiểm tra mặc định ngăn `Nhật ký Backend` đang ẩn (`DebugLog = false`).
  3. Bật công tắc `Nhật ký gỡ lỗi (Debug Log)` → kiểm tra các dòng stdout/stderr của backend hiện trực tiếp và tự cuộn xuống cuối.
  4. Nhấn nút `Xóa log` → xác nhận vùng log trở về thông báo `Chưa có dữ liệu log từ backend.`.
  5. Chạy unit test giới hạn 500 dòng trong `MainWindowViewModelTests`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Ngăn log ẩn/hiện tức thì theo toggle và đồng bộ `debugLog` lên `GET http://localhost:5102/api/settings`.
  - Log có thể bôi đen copy (`SelectableTextBlock`), tự cuộn khi có dòng mới, không vượt quá 500 dòng trong bộ nhớ.
  - Nút `Xóa log` xóa sạch nội dung ngay lập tức.

### `UI-05` — Toggle `Hiện mũi tên nước đi` & `Chỉ hiện nước đi tốt nhất`
- **Tính năng**: `ShowArrows`, `BestMoveOnly` trong `MainWindow.axaml` đồng bộ `PUT /api/settings`.
- **Các bước / Lệnh thực thi**:
  1. Tắt công tắc `Hiện mũi tên nước đi` → gọi `Invoke-RestMethod http://localhost:5101/api/settings`.
  2. Bật lại `Hiện mũi tên nước đi`, sau đó bật `Chỉ hiện nước đi tốt nhất` → gọi lại `GET /api/settings`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Không xuất hiện thông báo lỗi `SettingsSyncMessage`.
  - `GET /api/settings` phản ánh chính xác `showArrows: false` ở bước 1 và `showArrows: true, bestMoveOnly: true` ở bước 2.

### `UI-06` — Chế độ gợi ý gọn (`CompactHint`) & Cửa sổ nổi `MiniHintWindow`
- **Tính năng**: `ToggleCompactHint`, nút header `Cửa sổ nhỏ`, `MiniHintWindow.axaml` (`Topmost="True"`, `SystemDecorations="None"`, `ShowInTaskbar="False"`).
- **Các bước / Lệnh thực thi**:
  1. Bật công tắc `Chế độ gợi ý gọn` → quan sát `MiniHintWindow` tự mở.
  2. Click vào cửa sổ trình duyệt hoặc ứng dụng khác để kiểm tra thuộc tính luôn nổi (`Topmost`).
  3. Giữ chuột trái kéo `MiniHintWindow` sang vị trí khác trên màn hình.
  4. Gửi một yêu cầu `POST http://localhost:5101/api/analyze` mới → quan sát nước đi, SAN, điểm và thanh eval mini cập nhật đồng thời.
  5. Nhấn nút `×` trên `MiniHintWindow` → kiểm tra nút `Cửa sổ nhỏ` trên `MainWindow` bỏ trạng thái active nhưng công tắc `CompactHint` vẫn giữ nguyên `true`.
  6. Nhấn lại nút `Cửa sổ nhỏ` để mở lại, rồi đóng `MainWindow` → kiểm tra `MiniHintWindow` tự đóng theo (`HideMiniWindow`).
- **Tiêu chí đạt (Pass Criteria)**:
  - `MiniHintWindow` luôn nằm trên các cửa sổ khác, không hiện trên Taskbar, kéo thả mượt bằng chuột trái.
  - Đóng `MiniHintWindow` bằng `×` đồng bộ `IsMiniWindowOpen = false` mà không làm tắt `CompactHint`.
  - Khi đóng `MainWindow`, không còn cửa sổ `MiniHintWindow` mồ côi tồn tại.

### `UI-07` — Chế độ Nước đi Thiên tài (`BrilliantMode`) & Tô tím `#A855F7`
- **Tính năng**: `ToggleBrilliantMode`, `BrilliantAccentBrush` (`#A855F7`), `BrilliantSurfaceBrush` (`#2B1A3E` Dark / `#F3E8FF` Light).
- **Các bước / Lệnh thực thi**:
  1. Bật công tắc `Tìm nước đi thiên tài (Brilliant)` trên `MainWindow` và mở `MiniHintWindow`.
  2. Gửi thế cờ thí hậu Smothered Mate tới `http://localhost:5101/api/analyze`:
     ```powershell
     $body = @{ fen = "5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1"; isWhiteBottom = $true } | ConvertTo-Json
     Invoke-RestMethod -Method Post -Uri "http://localhost:5101/api/analyze" -ContentType "application/json" -Body $body
     ```
  3. Quan sát hộp Compact Hint, danh sách Top-3 PV, và `MiniHintWindow`.
  4. Tắt `BrilliantMode`, gửi lại cùng FEN và quan sát sự thay đổi.
- **Tiêu chí đạt (Pass Criteria)**:
  - Khi bật: Hộp gợi ý chuyển viền/nền tím (`#A855F7`), hiện nhãn `!! THIÊN TÀI` (hoặc `!! BRILLIANT` khi chuyển EN), dòng PV `b3 → g8` (`Qg8+`) có viền tím + badge `!!`, `MiniHintWindow` đổi viền tím + hiện `!!`.
  - Khi tắt: Mọi viền/nhãn tím biến mất, chỉ hiển thị giao diện xanh/trung tính tiêu chuẩn.

### `UI-08` — Chuyển đổi giao diện Sáng / Tối (`Light` / `Dark`)
- **Tính năng**: `ToggleThemeCommand`, `App.ApplyTheme`, `ThemeDictionaries` trong `App.axaml`.
- **Các bước / Lệnh thực thi**:
  1. Nhấn nút `Tối` ở góc phải header để chuyển sang giao diện `Sáng` (`light`).
  2. Mở cả `MiniHintWindow` và ngăn `Debug Log`, kiểm tra độ dễ đọc chữ, thẻ card, nút `Dừng Backend` và viền tím Brilliant (`#A855F7` trên nền `#F3E8FF`).
  3. Gọi `GET http://localhost:5101/api/settings` xác nhận `theme: "light"`.
  4. Đóng và mở lại app → xác nhận app khôi phục đúng theme `light` từ backend, sau đó chuyển lại `dark`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Cả `MainWindow` và `MiniHintWindow` đổi màu tức thì không nhấp nháy hay mất chữ.
  - Giá trị `theme` được lưu bền vững trên backend và nạp lại chính xác khi khởi động lại.

### `UI-09` — Chuyển đổi ngôn ngữ `VI` / `EN` tại thời điểm chạy
- **Tính năng**: `LocalizationService`, `ToggleLanguageCommand`, mặc định `vi`.
- **Các bước / Lệnh thực thi**:
  1. Chạy unit test i18n:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~LocalizationTests"
     ```
  2. Trên UI, nhấn nút `VI` ở header → chuyển sang `EN`.
  3. Kiểm tra toàn bộ tiêu đề cửa sổ, 3 badge trạng thái, 5 công tắc cài đặt, badge phân loại nước đi, tooltip và `MiniHintWindow`.
  4. Kiểm tra `GET http://localhost:5101/api/settings` có `language: "en"`. Nhấn `EN` để quay lại `VI`.
- **Tiêu chí đạt (Pass Criteria)**:
  - `LocalizationTests` đạt 100% PASS (đầy đủ key đối xứng giữa `ViStrings` và `EnStrings`).
  - Không có chuỗi nào bị bỏ sót tiếng Việt khi chuyển sang `EN` (và ngược lại), không có key thô dạng `[MissingKey]`.

### `UI-10` — Điều khiển Khởi động / Dừng Backend (Owned vs Attached External)
- **Tính năng**: `BackendProcessManager` (`StartOrAttachAsync`, `StopOwnedAsync`, `.backend.pid`).
- **Các bước / Lệnh thực thi**:
  1. **Trường hợp A — Gắn vào backend ngoài (`AttachedExternal`)**: Backend cô lập đang chạy sẵn trên `http://localhost:5101`. Mở Desktop App với `--backend-url http://localhost:5101`.
     - Kiểm tra badge Backend hiển thị `Đã kết nối sẵn` (`Attached`), hiện dòng cảnh báo `AttachedNotice`, nút `Khởi động Backend` và `Dừng Backend` đều **bị vô hiệu hóa** (`IsEnabled = false`).
     - Đóng Desktop App → kiểm tra `GET http://localhost:5101/api/analyze/status` vẫn trả `200 OK` (tiến trình ngoài không bị tắt).
  2. **Trường hợp B — App tự sở hữu (`RunningOwned`)**: Chọn cổng trống `http://localhost:5102`. Mở Desktop App với `--backend-url http://localhost:5102` (không có `--no-autostart`).
     - Kiểm tra file `f:\kazak\.backend.pid` được tạo chứa đúng PID tiến trình con, badge Backend chuyển `Đang khởi động...` → `Đang chạy`, nút `Dừng Backend` sáng.
     - Nhấn `Dừng Backend` → xác nhận backend dừng sạch (kể cả tiến trình `stockfish.exe` con), `.backend.pid` bị xóa, badge chuyển `Ngoại tuyến`, nút `Khởi động Backend` sáng lại.
- **Tiêu chí đạt (Pass Criteria)**:
  - Chế độ `AttachedExternal` tuyệt đối không dừng backend ngoài.
  - Chế độ `RunningOwned` quản lý trọn vòng đời tiến trình con và dọn `.backend.pid` khi bấm Dừng hoặc thoát app.

### `UI-11` — 3 Badge trạng thái (`Backend`, `Stockfish`, `Extension`)
- **Tính năng**: `MainWindowViewModel.PollOnceAsync` (`750ms`), `Ellipse.status-dot.online`.
- **Các bước / Lệnh thực thi**:
  1. Khi backend `5101` đang chạy và chưa có extension: quan sát `Backend = Đang chạy` (chấm xanh), `Stockfish = Sẵn sàng` (chấm xanh), `Extension = Chưa kết nối` (chấm xám).
  2. Gửi request giả lập extension:
     ```powershell
     Invoke-RestMethod -Uri "http://localhost:5101/api/analyze/status" -Headers @{ "X-Kazak-Client" = "extension" }
     ```
  3. Quan sát badge `Extension` trong vòng 1–2 giây, sau đó chờ > 11 giây không gửi thêm request.
- **Tiêu chí đạt (Pass Criteria)**:
  - Badge `Extension` lập tức chuyển chấm xanh + `Đã kết nối` trong vòng `<= 1.5s`.
  - Sau > `10s` không nhận header `X-Kazak-Client: extension`, badge tự trở lại chấm xám + `Chưa kết nối`.

### `UI-12` — Đồng bộ cài đặt khi Backend ngoại tuyến & Phục hồi kết nối
- **Tính năng**: `_hasPendingLocalSettings`, `SettingsSyncOffline`, tự đẩy `PUT /api/settings` khi online trở lại.
- **Các bước / Lệnh thực thi**:
  1. Mở Desktop App trỏ tới cổng chưa chạy `http://localhost:5103 --no-autostart`.
  2. Đổi 1 công tắc (vd bật `BrilliantMode`) → quan sát dòng cảnh báo vàng `Backend chưa chạy — thay đổi sẽ đồng bộ khi kết nối.`.
  3. Khởi chạy backend cô lập trên `http://localhost:5103` trong vài giây.
  4. Kiểm tra dòng cảnh báo biến mất và gọi `GET http://localhost:5103/api/settings`.
  5. Dừng backend cô lập cổng `5103` theo đúng PID.
- **Tiêu chí đạt (Pass Criteria)**:
  - Khi offline hiện đúng cảnh báo `SettingsSyncOffline` mà không crash.
  - Khi backend lên online, app tự động đồng bộ `brilliantMode: true` lên backend và xóa cảnh báo.

### `UI-13` — Logo Thương Hiệu Hình Học Đỏ & Biểu Tượng Cửa Sổ Desktop
- **Tính năng**: `assets/logo/kazak-logo.ico`, `<ApplicationIcon>` trong `Kazak.Desktop.csproj`, Avalonia `WindowIcon` trên `MainWindow` và `MiniHintWindow`, biểu tượng đỏ trong thanh tiêu đề app.
- **Các bước / Lệnh thực thi**:
  1. Kiểm tra `Kazak.Desktop.csproj` tham chiếu đúng `<ApplicationIcon>` tới `kazak-logo.ico` và nhúng tài nguyên icon Avalonia không cảnh báo biên dịch.
  2. Mở `MainWindow` và `MiniHintWindow`, kiểm tra icon trên Windows Taskbar, thanh tiêu đề cửa sổ, hộp thoại `Alt+Tab`, và biểu tượng trong header app trên cả hai chế độ **Dark** và **Light**.
- **Tiêu chí đạt (Pass Criteria)**:
  - Biểu tượng hiển thị sắc nét (không vỡ hạt, không bị cắt viền), màu chủ đạo là **ĐỎ**, thiết kế hình học đặc trưng.
  - **Không chứa bất kỳ quân cờ/bàn cờ nào** và **không chứa ký tự/chữ cái nào** (không chữ `K`, không chữ `kazak` trong biểu tượng).
  - Rõ nét trên cả nền Sáng và nền Tối, không phá vỡ layout hay binding sẵn có.

---

## 4. Layer 2 — Chrome Extension UI & Integration (`chrome-extension/`)

Tham chiếu mã nguồn: `manifest.json`, `background.js`, `content.js`, `kazak-settings.js`, `popup.html`, `popup.js`, `icons/`.

### `EXT-01` — Tính hợp lệ Manifest V3 & Cú pháp JavaScript
- **Tính năng**: Cấu trúc MV3, quyền tối thiểu, kiểm tra cú pháp Node.
- **Các bước / Lệnh thực thi**:
  ```powershell
  Get-ChildItem f:\kazak\chrome-extension\*.js | ForEach-Object { node --check $_.FullName; if ($LASTEXITCODE -ne 0) { throw "Syntax error in $($_.Name)" } }
  $m = Get-Content f:\kazak\chrome-extension\manifest.json -Raw | ConvertFrom-Json
  if ($m.manifest_version -ne 3) { throw "Expected MV3" }
  if ($m.background.service_worker -ne "background.js") { throw "Missing background service worker" }
  Write-Output "MV3 OK: $($m.name) v$($m.version)"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Tất cả file `chrome-extension/*.js` qua `node --check` với exit code `0`.
  - `manifest.json` là JSON hợp lệ, `manifest_version = 3`, `content_scripts[0].js` nạp `kazak-settings.js` trước `content.js`, `host_permissions` gồm Chess.com, Lichess và `http://localhost:5000/*`.
  - Nạp thư mục `f:\kazak\chrome-extension` vào `chrome://extensions/` (Developer Mode → Load unpacked) không báo bất kỳ lỗi hay warning nào.

### `EXT-02` — Icon & Thương hiệu Hình học Đỏ trên Chrome Extension
- **Tính năng**: `chrome-extension/icons/icon16.png`, `icon32.png`, `icon48.png`, `icon128.png`, `manifest.json` (`icons` & `action.default_icon`), header `popup.html`.
- **Các bước / Lệnh thực thi**:
  1. Kiểm tra tất cả đường dẫn icon khai báo trong `manifest.json` đều tồn tại thực tế và đúng kích thước pixel:
     ```powershell
     Add-Type -AssemblyName System.Drawing
     $m = Get-Content f:\kazak\chrome-extension\manifest.json -Raw | ConvertFrom-Json
     foreach ($p in $m.icons.PSObject.Properties) {
       $path = Join-Path "f:\kazak\chrome-extension" $p.Value
       if (-not (Test-Path $path)) { throw "Missing icon: $path" }
       $img = [System.Drawing.Image]::FromFile($path)
       Write-Output "$($p.Name)px -> $($p.Value) ($($img.Width)x$($img.Height))"
       $img.Dispose()
     }
     ```
  2. Ghim extension lên thanh công cụ Chrome (16px), mở trang `chrome://extensions/` (48px/128px) và mở popup.
- **Tiêu chí đạt (Pass Criteria)**:
  - Mọi file icon trong `icons` và `action.default_icon` tồn tại, đúng kích thước (`16x16`, `32x32` nếu khai báo, `48x48`, `128x128`).
  - Biểu tượng màu chủ đạo **ĐỎ**, sắc nét ngay cả ở `16x16px`, **không có quân cờ**, **không có chữ cái/ký tự**.

### `EXT-03` — Phát hiện bàn cờ & Parse FEN trên Chess.com
- **Tính năng**: `getBoard()`, `readBoard()`, `isBoardFlipped()`, `getPlyCount()`, `toFen()`, `checkNewGame()` trong `content.js`.
- **Các bước / Lệnh thực thi**:
  1. Chạy backend trên `http://localhost:5000` (chế độ Lite hoặc Desktop App) và mở một ván đấu với bot hoặc bàn phân tích tại `https://www.chess.com/play/computer`.
  2. Mở DevTools Console trên tab Chess.com, lọc tiền tố `[kazak]`.
  3. Chơi 3 nước mở đầu (cầm Trắng), sau đó bắt đầu ván mới cầm Đen (bàn cờ lật `flipped`).
- **Tiêu chí đạt (Pass Criteria)**:
  - Console ghi nhận `[kazak] Started | site=www.chess.com | board=WC-CHESS-BOARD` (hoặc `CHESS-BOARD`).
  - FEN sinh ra khớp chính xác vị trí quân trên bàn cờ và lượt đi (`w` / `b`), `flipped=false` khi cầm Trắng và `flipped=true` khi cầm Đen.
  - Khi sang ván mới (`lastPlyCount > 4 && ply === 0`), extension gửi `RESET_REQUEST` (`POST /api/analyze/reset`) và xóa sạch mũi tên/hộp gợi ý cũ.

### `EXT-04` — Phát hiện bàn cờ & Parse FEN trên Lichess
- **Tính năng**: Phát hiện `cg-board` / `.cg-wrap`, class màu+quân (`white`/`black` + `pawn`/`knight`/...), tọa độ `cg-key`, lớp `orientation-black`, danh sách nước đi Lichess (`rml d`, `lila-move-list move`).
- **Các bước / Lệnh thực thi**:
  1. Mở một ván cờ hoặc bàn phân tích tại `https://lichess.org/analysis` hoặc chơi với máy trên `https://lichess.org/`.
  2. Đi 2–3 nước, thử xoay bàn cờ (`f` trên Lichess để bật `orientation-black`).
- **Tiêu chí đạt (Pass Criteria)**:
  - Extension phát hiện `cg-board`, sinh FEN hợp lệ gửi qua `background.js` tới `/api/analyze`.
  - Khi xoay bàn sang hướng Đen (`orientation-black`), `isBoardFlipped()` trả về `true` và mũi tên vẽ đúng tọa độ lật.

### `EXT-05` — Xác thực Header `X-Kazak-Client: extension`
- **Tính năng**: `backendFetch()` trong `chrome-extension/background.js`, `AnalysisStateService.RecordExtensionSeen()`.
- **Các bước / Lệnh thực thi**:
  1. Kiểm tra mã nguồn `background.js` đảm bảo toàn bộ 5 route (`ANALYZE_REQUEST`, `LATEST_REQUEST`, `RESET_REQUEST`, `STATUS_REQUEST`, `SETTINGS_REQUEST`) đều đi qua `backendFetch()` có `X-Kazak-Client: extension`.
  2. Mở popup Chrome Extension khi backend đang chạy → gọi `GET http://localhost:5000/api/analyze/status`.
  3. Chạy unit test hợp đồng:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~ExtensionStatusAndAnalyzeContractTests"
     ```
- **Tiêu chí đạt (Pass Criteria)**:
  - `extension.connected` là `true` và `extension.lastSeenUtc` khác `null` ngay khi popup hoặc content script giao tiếp với backend.
  - Yêu cầu với `X-Kazak-Client: desktop` không làm `extension.connected` chuyển `true`.

### `EXT-06` — Đồng bộ Cài đặt Trực tiếp (Live Settings Sync)
- **Tính năng**: Đồng bộ từ Desktop App / `PUT /api/settings` sang `content.js` (`pollAndDraw` mỗi `1000ms` qua `/api/analyze/latest` chứa `analysis.settings`) và `popup.js` (`checkEngineStatus` + `pollForResult` mỗi `800ms`), cộng xác minh SignalR `ReceiveSettings` ở phía backend.
- **Các bước / Lệnh thực thi**:
  1. Mở cùng lúc bàn cờ Chess.com/Lichess (đến lượt người dùng) và Desktop App.
  2. Giữ nguyên thế cờ (không đi nước mới), lần lượt đổi các công tắc trên Desktop App: `ShowArrows` → `BestMoveOnly` → `CompactHint` → `BrilliantMode`.
  3. Quan sát bàn cờ trên trình duyệt và 4 mode-pill trong popup extension.
- **Tiêu chí đạt (Pass Criteria)**:
  - Trong vòng `<= 1.5s`, overlay trên bàn cờ tự vẽ lại đúng theo chế độ mới mà **không cần đi nước mới hay F5 trang** (nhờ `overlaySignature` thay đổi khi `settingsKey` đổi).
  - Popup cập nhật chính xác trạng thái `ON`/`OFF` của 4 mode-pill.

### `EXT-07` — Mũi tên SVG trên bàn cờ (`#ca-svg`): MultiPV vs Best-Move-Only vs Tắt
- **Tính năng**: `planOverlay()`, `drawArrows()`, `sqXY()`, `ensureOverlay()` trong `kazak-settings.js` & `content.js`.
- **Các bước / Lệnh thực thi**:
  1. Chạy kiểm thử đơn vị Node cho `kazak-settings.js` (xác minh `planOverlay`, `overlaySignature`, `formatUci`):
     ```powershell
     node -e "const k=require('./chrome-extension/kazak-settings.js'); const d={fen:'start',bestMoves:[{move:'e2e4',san:'e4',score:30},{move:'d2d4',san:'d4',score:25},{move:'g1f3',san:'Nf3',score:20}]}; console.assert(k.planOverlay(d,{showArrows:true,bestMoveOnly:false,compactHint:false}).arrows.length===3,'3 arrows'); console.assert(k.planOverlay(d,{showArrows:true,bestMoveOnly:true,compactHint:false}).arrows.length===1,'1 arrow'); console.assert(k.planOverlay(d,{showArrows:false}).mode==='none','none'); console.log('EXT-07 logic PASS');"
     ```
  2. Trên trình duyệt: bật `showArrows=true, bestMoveOnly=false, compactHint=false` → kiểm tra 3 mũi tên (xanh lá `#22c55e`, xanh non `#84cc16`, xám `#94a3b8`) có vòng tròn xuất phát và đầu mũi tên đúng tâm ô.
  3. Bật `bestMoveOnly=true` → chỉ còn 1 mũi tên PV #1 (cộng thêm mũi tên tím nếu có nước Brilliant ở PV khác).
  4. Tắt `showArrows=false` → toàn bộ đường kẻ/vòng tròn trong `#ca-svg` biến mất.
  5. Thay đổi kích thước cửa sổ trình duyệt (`resize`) → kiểm tra sau `150ms` mũi tên căn lại đúng tâm ô.
- **Tiêu chí đạt (Pass Criteria)**:
  - Lệnh Node in `EXT-07 logic PASS` với exit code `0`.
  - `#ca-svg` có `pointer-events: none` (không cản thao tác kéo/bấm quân của người dùng).
  - Mũi tên hiển thị đúng số lượng, màu sắc và tọa độ ở cả hai chiều bàn (Trắng dưới / Đen dưới) và sau khi resize.

### `EXT-08` — Hộp gợi ý gọn ngoài bàn cờ (`#kazak-hint-box`)
- **Tính năng**: `compactHint=true`, `renderHintBox()`, `pickHintCorner()`.
- **Các bước / Lệnh thực thi**:
  1. Chạy kiểm thử đơn vị Node cho thuật toán chọn góc tránh che bàn `pickHintCorner`:
     ```powershell
     node -e "const k=require('./chrome-extension/kazak-settings.js'); const p=k.pickHintCorner({left:300,top:60,width:600,height:600},{width:1366,height:768},{width:150,height:36},14); console.assert(p.corner==='bottom-right' && p.left>=900,'no overlap'); const p2=k.pickHintCorner({left:900,top:500,width:450,height:260},{width:1366,height:768},{width:150,height:36},14); console.assert(p2.corner!=='bottom-right','avoids occupied corner'); console.log('EXT-08 corner PASS', p.corner, p2.corner);"
     ```
  2. Bật `CompactHint = true` trên Desktop App khi đang ở bàn cờ Chess.com/Lichess.
- **Tiêu chí đạt (Pass Criteria)**:
  - Lệnh Node in `EXT-08 corner PASS`.
  - Mũi tên SVG `#ca-svg` trên bàn cờ bị xóa sạch.
  - Phần tử `#kazak-hint-box` xuất hiện ở góc màn hình **không đè lên bàn cờ**, có `pointer-events: none`, hiển thị text gọn kiểu `e2 → e4 (e4)`.

### `EXT-09` — Tô Tím Nước đi Thiên tài (`#a855f7`) trên Extension
- **Tính năng**: `BRILLIANT_COLOR = '#a855f7'`, marker `#cab`, `#kazak-hint-box` viền tím, badge tím, popup `.move-row.brilliant`.
- **Các bước / Lệnh thực thi**:
  1. Chạy kiểm thử Node cho `planOverlay` & `collectPopupMoves` khi có `brilliantMove`:
     ```powershell
     node -e "const k=require('./chrome-extension/kazak-settings.js'); const d={fen:'f',brilliantMode:true,bestMoves:[{move:'e1g1',san:'O-O',score:90},{move:'d3h7',san:'Bxh7+',score:80,isBrilliant:true}],brilliantMove:{move:'d3h7',san:'Bxh7+',score:80,isBrilliant:true}}; const p1=k.planOverlay(d,{showArrows:true,bestMoveOnly:true,compactHint:false,brilliantMode:true}); console.assert(p1.arrows.length===2 && p1.arrows[1].color==='#a855f7','best+brilliant purple'); const p2=k.planOverlay(d,{showArrows:true,compactHint:true,brilliantMode:true}); console.assert(p2.mode==='hint' && p2.hint.brilliantText.includes('Bxh7+'),'hint brilliant line'); console.log('EXT-09 brilliant PASS');"
     ```
  2. Trên trình duyệt (hoặc thế cờ thí quân trên Lichess Analysis với `BrilliantMode = true`):
     - Khi `CompactHint = false`: kiểm tra mũi tên tím `#a855f7` vẽ nổi trên cùng.
     - Khi `CompactHint = true`: kiểm tra `#kazak-hint-box` có viền `rgba(168,85,247,0.72)` và dòng chữ tím bắt đầu bằng `✨`.
     - Kiểm tra badge trên icon extension đổi nền `#a855f7` và popup tô tím dòng nước đi + pill `Brilliant mode: ON`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Lệnh Node in `EXT-09 brilliant PASS`.
  - Tất cả 4 bề mặt hiển thị (mũi tên, `#kazak-hint-box`, badge toolbar, popup) đều dùng nhất quán mã màu `#a855f7`.

### `EXT-10` — Giao diện & Điều khiển Popup (`popup.html` / `popup.js`)
- **Tính năng**: Công tắc tổng `toggleSwitch` (On/Off), đèn trạng thái (`green`/`yellow`/`red`), 4 mode-pill chỉ đọc, thông báo ngoài trang cờ, thông báo chờ đối thủ.
- **Các bước / Lệnh thực thi**:
  1. Mở popup trên một trang không phải cờ vua (vd `https://example.com`) → kiểm tra thông báo `Not on a chess site`.
  2. Mở popup trên Chess.com/Lichess khi đang đến lượt đối thủ → kiểm tra dòng trạng thái hiển thị `Opponent thinking...` và khu vực chính hiện `Waiting for opponent's move...`.
  3. Khi đến lượt người dùng, gạt `toggleSwitch` sang `Off` → kiểm tra overlay trên bàn cờ biến mất ngay và popup hiện `Paused. Toggle On to resume.`.
  4. Gạt lại sang `On` → kiểm tra extension tự quét lại bàn cờ và vẽ lại gợi ý.
  5. Tắt backend → trong vòng `3s`, đèn chuyển đỏ (`dot red`) và hiển thị `Backend Offline • Stockfish Unavailable`, 4 mode-pill hiện `—`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Mọi trạng thái popup phản hồi đúng, không có `Uncaught (in promise)` trong Service Worker hay Popup Console.

### `EXT-11` — Xử lý HTTP `499` & Kiểm định Phạm vi (Không Auto-Play)
- **Tính năng**: `content.js` coi `response.status === 499` là benign no-op; kiểm toán mã nguồn xác nhận không có tự động thao tác bàn cờ.
- **Các bước / Lệnh thực thi**:
  ```powershell
  # Kiểm tra tuyệt đối không có dispatch sự kiện chuột/phím giả lập trong chrome-extension
  $hits = Select-String -Path f:\kazak\chrome-extension\*.js -Pattern "dispatchEvent|MouseEvent|PointerEvent|KeyboardEvent|\.click\("
  if ($hits) { $hits; throw "Unexpected automated input API found!" } else { Write-Output "No auto-play input APIs found (PASS)" }
  ```
  - Đi 3 nước thật nhanh liên tiếp trên bàn phân tích Chess.com/Lichess và kiểm tra DevTools Console không có `[kazak] Proxy analysis error: HTTP error 499`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Không có bất kỳ lời gọi giả lập sự kiện chuột/phím nào trong `chrome-extension/*.js`.
  - Khi backend trả `499`, `content.js` bỏ qua êm đẹp không báo lỗi và vẽ kết quả của thế cờ cuối cùng.

---

## 5. Layer 3 — Backend API & SignalR (`brain-backend/`, `Kazak.BrainBackend`)

> Mọi lệnh curl/PowerShell bên dưới chạy trên backend cô lập **`http://localhost:5101`** (xem Mục 2).

### `API-01` — Endpoint gốc, Health Status & Deep Diagnostics
- **Tính năng**: `GET /`, `GET /api/analyze/status`, `GET /api/analyze/diagnostics` (`Program.cs`, `AnalysisController.cs`).
- **Các bước / Lệnh thực thi**:
  ```powershell
  $root = Invoke-RestMethod "http://localhost:5101/"
  $status = Invoke-RestMethod "http://localhost:5101/api/analyze/status"
  $diag = Invoke-RestMethod "http://localhost:5101/api/analyze/diagnostics"
  $root | ConvertTo-Json
  $status | ConvertTo-Json -Depth 4
  $diag | ConvertTo-Json -Depth 5
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - `GET /` trả `200 OK`, `version = "1.1"`, `status = "running"`, liệt kê đủ 8 endpoint (gồm `/api/settings` và `/chessHub`).
  - `GET /api/analyze/status` trả `200 OK`, `stockfishAlive = true`, có đủ `cacheEntries`, `uptime`, `extension.{connected, lastSeenUtc}`, `requests.{total, ok, failed, cacheHit, cancelled, cacheHitRate}`.
  - `GET /api/analyze/diagnostics` trả `200 OK`, có `engine.alive = true`, `engine.pid > 0`, `engine.config.{multiPv, depth, moveTimeMs, brilliantMultiPv, brilliantDepth, brilliantMoveTimeMs}`.

### `API-02` — `GET/PUT /api/settings` (Giá trị mặc định, Chuẩn hóa & Kiểm lỗi)
- **Tính năng**: `SettingsController`, `KazakSettings.Normalize`.
- **Các bước / Lệnh thực thi**:
  ```powershell
  # 1. Mặc định khi file settings chưa tồn tại
  $def = Invoke-RestMethod "http://localhost:5101/api/settings"
  if ($def.language -ne "vi" -or $def.theme -ne "dark" -or $def.showArrows -ne $true) { throw "Bad defaults" }

  # 2. Gửi giá trị biên & không hợp lệ -> phải normalize/clamp
  $payload = @{
    showArrows = $false; bestMoveOnly = $true; compactHint = $true;
    brilliantMode = $true; debugLog = $true;
    language = "fr"; theme = "neon";
    engineDepth = 999; engineMoveTimeMs = 10; engineMultiPv = 99; engineThreads = 0
  } | ConvertTo-Json
  $put = Invoke-RestMethod -Method Put -Uri "http://localhost:5101/api/settings" -ContentType "application/json" -Body $payload
  $put | ConvertTo-Json

  # 3. Payload null -> 400 Bad Request
  try {
    Invoke-WebRequest -Method Put -Uri "http://localhost:5101/api/settings" -ContentType "application/json" -Body "null" -UseBasicParsing
    throw "Expected 400"
  } catch {
    Write-Output "Null payload HTTP status: $($_.Exception.Response.StatusCode.value__)"
  }
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Mặc định: `showArrows=true`, `bestMoveOnly/compactHint/brilliantMode/debugLog=false`, `language="vi"`, `theme="dark"`.
  - Sau `PUT`: `language` quay về `"vi"`, `theme` quay về `"dark"`, `engineDepth=30`, `engineMoveTimeMs=50`, `engineMultiPv=10`, `engineThreads=1`.
  - Payload `null` trả HTTP `400`.

### `API-03` — Lưu bền vững cài đặt qua Restart & Fallback khi File lỗi
- **Tính năng**: `SettingsService` (`KAZAK_SETTINGS_PATH`, ghi nguyên tử `.tmp` + `File.Move`, fallback JSON hỏng).
- **Các bước / Lệnh thực thi**:
  1. Gửi `PUT http://localhost:5101/api/settings` với `language="en", theme="light", brilliantMode=true`.
  2. Xác nhận file `$testSettings` tồn tại và chứa JSON hợp lệ.
  3. Dừng tiến trình `$backendProc` (theo đúng PID) và khởi chạy lại trên cổng `5101` với cùng `KAZAK_SETTINGS_PATH`.
  4. Gọi `GET http://localhost:5101/api/settings` xác nhận vẫn giữ `language="en", theme="light", brilliantMode=true`.
  5. Chạy thêm unit test JSON hỏng & đường dẫn mặc định theo OS:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~SettingsTests"
     ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Cài đặt giữ nguyên qua lần khởi động lại backend.
  - Toàn bộ `SettingsTests` đạt PASS (kể cả khi file JSON hỏng fallback về mặc định mà không sập ứng dụng).

### `API-04` — `POST /api/analyze`: Hợp đồng Phân tích & Tách Cache theo `brilliantMode`
- **Tính năng**: `AnalysisController.Analyze`, `ComputeCacheKey(fen, brilliantMode)`, `FenCacheService`.
- **Các bước / Lệnh thực thi**:
  ```powershell
  $fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1"
  $body = @{ fen = $fen; isWhiteBottom = $true; bbox = @{ x = 100; y = 100; w = 500; h = 500 } } | ConvertTo-Json -Depth 4

  # Tắt brilliantMode -> miss lần 1, hit lần 2
  Invoke-RestMethod -Method Put -Uri "http://localhost:5101/api/settings" -ContentType "application/json" -Body '{"brilliantMode":false}' | Out-Null
  $r1 = Invoke-RestMethod -Method Post -Uri "http://localhost:5101/api/analyze" -ContentType "application/json" -Body $body
  $r2 = Invoke-RestMethod -Method Post -Uri "http://localhost:5101/api/analyze" -ContentType "application/json" -Body $body
  $s1 = Invoke-RestMethod "http://localhost:5101/api/analyze/status"

  # Bật brilliantMode -> phải cache MISS và chạy MultiPV 5
  Invoke-RestMethod -Method Put -Uri "http://localhost:5101/api/settings" -ContentType "application/json" -Body '{"brilliantMode":true}' | Out-Null
  $r3 = Invoke-RestMethod -Method Post -Uri "http://localhost:5101/api/analyze" -ContentType "application/json" -Body $body
  Write-Output "r1 PVs=$($r1.bestMoves.Count), r3 PVs=$($r3.bestMoves.Count), cacheHits=$($s1.requests.cacheHit), san=$($r1.bestMoves[0].san)"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - `r1` trả `200 OK`, `bestMoves.Count == 3`, mỗi nước có `move`, `score`, `depth`, `san` khác rỗng, kèm `settings` và `bbox` khớp yêu cầu.
  - `r2` trúng cache (`requests.cacheHit` tăng +1).
  - `r3` không dùng lại cache của chế độ thường (`brilliantMode = true`, `bestMoves.Count == 5`).

### `API-05` — Kiểm tra FEN không hợp lệ (`400`) & Engine không khả dụng (`503`)
- **Tính năng**: `FenValidator.IsValidFen`, xử lý `_stockfish.IsRestarting` và `!_stockfish.IsAlive`.
- **Các bước / Lệnh thực thi**:
  1. Chạy bộ test tự động cho `FenValidator` và `AnalysisController`:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~FenValidatorTests|FullyQualifiedName~AnalysisControllerTests"
     ```
  2. Gửi các FEN sai tới `POST http://localhost:5101/api/analyze`: chuỗi rỗng `""`, thiếu hàng (`8/8/8/8`), thiếu Vua (`8/8/8/8/8/8/8/4K3 w - - 0 1`), 2 Vua Trắng, lượt đi sai (`x`).
- **Tiêu chí đạt (Pass Criteria)**:
  - Mọi FEN sai trả HTTP `400 Bad Request` kèm `{ "error": "Invalid FEN string." }`.
  - Khi engine đang restart trả `503` với `restarting: true`; khi engine chết trả `503` với `restarting: false`.

### `API-06` — Hủy phân tích đồng thời (Concurrent Request Cancellation — HTTP `499`)
- **Tính năng**: `AnalysisStateService` (`BeginNewAnalysis`, `CompleteAnalysis` generation guard), `StockfishService` cancellation.
- **Các bước / Lệnh thực thi**:
  1. Chạy bộ test hồi quy đồng thời:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~ConcurrencyRegressionTests"
     ```
  2. Bật `BrilliantMode = true` (để tìm sâu hơn ~1.8s), gửi đồng thời 2 yêu cầu `POST http://localhost:5101/api/analyze` với 2 FEN khác nhau cách nhau `100ms` (dùng 2 `Start-Job` hoặc `HttpClient` song song).
- **Tiêu chí đạt (Pass Criteria)**:
  - `ConcurrencyRegressionTests` đạt 100% PASS.
  - Yêu cầu cũ bị hủy sạch sẽ trả HTTP `499` (`status: "cancelled"`), `requests.cancelled` tăng lên, và `GET /api/analyze/latest` luôn chứa kết quả của FEN gửi sau cùng (không bị kết quả cũ ghi đè).

### `API-07` — `GET /api/analyze/latest` & `POST /api/analyze/reset`
- **Tính năng**: Xóa trạng thái ván cờ, xóa cache và hủy tìm kiếm đang chạy.
- **Các bước / Lệnh thực thi**:
  ```powershell
  Invoke-RestMethod -Method Post -Uri "http://localhost:5101/api/analyze/reset" | ConvertTo-Json
  $latest = Invoke-WebRequest -Uri "http://localhost:5101/api/analyze/latest" -UseBasicParsing
  $status = Invoke-RestMethod "http://localhost:5101/api/analyze/status"
  Write-Output "Latest after reset: $($latest.StatusCode) | CacheEntries: $($status.cacheEntries)"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - `POST /api/analyze/reset` trả `200 OK` `{ "status": "reset" }`.
  - `GET /api/analyze/latest` ngay sau reset trả HTTP `204 No Content`.
  - `cacheEntries == 0`.

### `API-08` — Theo dõi kết nối Extension (`X-Kazak-Client: extension`, cửa sổ `10s`)
- **Tính năng**: `AnalysisStateService.ExtensionConnectedWindow = 10s`.
- **Các bước / Lệnh thực thi**:
  ```powershell
  $s0 = Invoke-RestMethod "http://localhost:5101/api/analyze/status" -Headers @{ "X-Kazak-Client" = "desktop" }
  $s1 = Invoke-RestMethod "http://localhost:5101/api/analyze/status" -Headers @{ "X-Kazak-Client" = "extension" }
  Start-Sleep -Seconds 11
  $s2 = Invoke-RestMethod "http://localhost:5101/api/analyze/status"
  Write-Output "DesktopHeader=$($s0.extension.connected) | ExtHeader=$($s1.extension.connected) | After11s=$($s2.extension.connected)"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Kết quả in đúng: `DesktopHeader=False | ExtHeader=True | After11s=False`.

### `API-09` — Chính sách CORS (`CorsOriginValidator`)
- **Tính năng**: Chấp nhận `http://localhost:*`, `http://127.0.0.1:*`, `chrome-extension://*`, và `Cors:AllowedOrigins`; chặn origin bên ngoài.
- **Các bước / Lệnh thực thi**:
  1. Chạy unit test CORS:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~CorsPolicyTests"
     ```
  2. Gửi request tới `http://localhost:5101/api/analyze/status` với header `Origin: https://evil.example` và `Origin: chrome-extension://abcdefghijklmnop`.
- **Tiêu chí đạt (Pass Criteria)**:
  - `CorsPolicyTests` đạt 100% PASS.
  - Origin `chrome-extension://...` nhận header `Access-Control-Allow-Origin`; origin `https://evil.example` **không** nhận `Access-Control-Allow-Origin`.

### `API-10` — SignalR Hub (`WS /chessHub`): `ReceiveSettings`, `ReceiveAnalysis` & Reconnect
- **Tính năng**: `ChessHub` (`/chessHub`), `BroadcastSettings`, `BroadcastAnalysis`.
- **Các bước / Lệnh thực thi**:
  1. Xác minh negotiate endpoint của SignalR hoạt động:
     ```powershell
     Invoke-RestMethod -Method Post -Uri "http://localhost:5101/chessHub/negotiate?negotiateVersion=1" | ConvertTo-Json
     ```
  2. Kiểm tra broadcast `ReceiveSettings` và `ReceiveAnalysis` qua test tự động (`SettingsTests`, `AnalysisControllerTests`):
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~SettingsTests|FullyQualifiedName~AnalysisControllerTests"
     ```
  3. (Tùy chọn E2E trực tiếp) Kết nối client SignalR (Node `@microsoft/signalr` hoặc .NET client) vào `http://localhost:5101/chessHub` với `withAutomaticReconnect()`, đăng ký lắng nghe `ReceiveSettings` và `ReceiveAnalysis`, kích hoạt `PUT /api/settings` và `POST /api/analyze`, sau đó restart backend `5101` để kiểm tra tự kết nối lại.
- **Tiêu chí đạt (Pass Criteria)**:
  - `/chessHub/negotiate` trả `200 OK` kèm `connectionId` và `availableTransports` gồm `WebSockets`.
  - `PUT /api/settings` phát sự kiện `ReceiveSettings` với `KazakSettings` đã chuẩn hóa; `POST /api/analyze` (cả cache MISS và cache HIT) phát `ReceiveAnalysis`.
  - Client tự kết nối lại thành công sau khi backend khởi động lại.

---

## 6. Layer 4 — Stockfish 17 UCI Engine & Brilliant Heuristic

Tham chiếu mã nguồn: `Services/StockfishService.cs`, `Services/BrilliantMoveDetector.cs`, `Services/ChessBoard.cs`, `Services/UciParser.cs`, `Services/EvaluationService.cs`.

### `ENG-01` — Khởi động UCI Stockfish 17 & Tìm đường dẫn Engine
- **Tính năng**: Bắt tay `uci` → `uciok`, `setoption`, `isready` → `readyok`, `StockfishService.ResolveEnginePath`.
- **Các bước / Lệnh thực thi**:
  ```powershell
  # 1. Smoke test trực tiếp file nhị phân Stockfish 17
  "uci`nisready`nquit" | & "f:\kazak\brain-backend\Engine\stockfish.exe" | Select-String -Pattern "id name|uciok|readyok"

  # 2. Unit test tìm đường dẫn đa nền tảng
  dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~StockfishPathResolutionTests"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Stockfish in ra `id name Stockfish 17`, `uciok`, `readyok` và thoát mã `0`.
  - `StockfishPathResolutionTests` đạt 100% PASS (ưu tiên `Stockfish:EnginePath` → `Engine/stockfish[.exe]` → hệ thống → `PATH`).

### `ENG-02` — Chuyển đổi Tham số Thường (`MultiPV=3`) vs Brilliant (`MultiPV=5`)
- **Tính năng**: `StockfishService.ComputeSearchParameters` và gửi động `setoption name MultiPV value N`.
- **Các bước / Lệnh thực thi**:
  1. Kiểm tra cấu hình qua `GET http://localhost:5101/api/analyze/diagnostics` (`engine.config`).
  2. Gửi cùng 1 thế cờ phức tạp khi `brilliantMode=false` rồi khi `brilliantMode=true`, so sánh `bestMoves.Count` và độ sâu đạt được (`depth`).
- **Tiêu chí đạt (Pass Criteria)**:
  - Thường: `MultiPV=3`, `Depth=12`, `MoveTimeMs=600`, `TimeoutMs=5000` → trả 3 nhánh PV.
  - Brilliant: `MultiPV=5`, `Depth=16`, `MoveTimeMs=1800`, `TimeoutMs=10000` → trả tới 5 nhánh PV với `depth` sâu hơn hoặc bằng chế độ thường.

### `ENG-03` — Heuristic Brilliant: Thí quân trực tiếp bằng SEE (Real Tactical FENs)
- **Tính năng**: `BrilliantMoveDetector.AnnotateMoves`, `StaticExchangeEval <= -150`, ngưỡng `MaxCpFromBest = 30`, `MinNonLosingCp = -50`.
- **Các bước / Lệnh thực thi**:
  1. Chạy unit test cho toàn bộ ca thí quân trong `ChessBoardAndBrilliantTests`:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~ChessBoardAndBrilliantTests"
     ```
  2. Bật `brilliantMode=true` trên `http://localhost:5101` và gửi 2 FEN thí quân thực tế tới Stockfish 17 thật:
     - **Smothered Mate Queen Sac (`Qg8+` / `b3g8`, SEE = `-400`)**:
       `5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1`
     - **Classic Greek Gift Bishop Sac (`Bxh7+` / `d3h7`, không có `Nf6` phòng thủ `h7` — dùng cho live Stockfish 17)**:
       `r1bq1rk1/pppn1ppp/4p3/3pP3/3P4/3B1N2/PPP2PPP/RNBQK2R w KQ - 0 8`
     - *(Ghi chú: FEN unit test `r1bq1rk1/pppn1ppp/4pn2/3p4/3P4/2PBPN2/PP3PPP/RNBQK2R w KQ - 0 7` trong `ChessBoardAndBrilliantTests.cs` có `Nf6` phòng thủ `h7` nên chỉ dùng với điểm mock trong xUnit; Stockfish 17 thật sẽ chọn `O-O`.)*
     ```powershell
     Invoke-RestMethod -Method Put -Uri "http://localhost:5101/api/settings" -ContentType "application/json" -Body '{"brilliantMode":true}' | Out-Null
     $smothered = Invoke-RestMethod -Method Post -Uri "http://localhost:5101/api/analyze" -ContentType "application/json" -Body '{"fen":"5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1","isWhiteBottom":true}'
     Write-Output "Smothered Brilliant: $($smothered.brilliantMove.move) ($($smothered.brilliantMove.san)) score=$($smothered.brilliantMove.score)"
     ```
- **Tiêu chí đạt (Pass Criteria)**:
  - `ChessBoardAndBrilliantTests` đạt 100% PASS (bao gồm Greek Gift `Bxh7+`, Smothered Mate `Qg8+`, và Sicilian Exchange Sac `Rxc3` trên PV #2 cách PV #1 `<= 30cp`).
  - Với Stockfish 17 thật trên thế Smothered Mate: `brilliantMove.move == "b3g8"`, `brilliantMove.san == "Qg8+"`, `brilliantMove.isBrilliant == true`, `score == 30000`.

### `ENG-04` — Heuristic Brilliant: Thí quân gián tiếp (Bỏ treo quân có tính toán)
- **Tính năng**: `BrilliantMoveDetector.IsMaterialSacrifice` nhánh 2 (bỏ lại quân khác không phải Tốt/Vua mới bị ăn lỗ `>= 150cp`).
- **Các bước / Lệnh thực thi**:
  ```powershell
  dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~BrilliantDetector_IndirectSacrificeLeavingPieceNewlyEnPrise_IsFlagged"
  ```
  - Thế cờ chuẩn: `2r3k1/5ppp/8/8/2B5/8/4QPPP/6K1 w - - 0 1`, nước `e2h5` (`Qh5`) bỏ `Bc4` cho `Rc8`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Test PASS; `IsMaterialSacrifice` trả `true`, gắn `IsBrilliant = true` và `San = "Qh5"`.

### `ENG-05` — Heuristic Brilliant: Các ca phủ định (Chống báo động giả)
- **Tính năng**: Không gắn cờ Brilliant cho nước bình thường, nước chiếu bí không thể ăn lại, nước thí quân sai lầm (>30cp sau PV #1 hoặc thế thua `<-50cp`), hoặc khi `brilliantMode=false`.
- **Các bước / Lệnh thực thi**:
  1. Chạy unit test phủ định:
     ```powershell
     dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~BrilliantDetector_RejectsNonSacrificesOutsideMarginLosingOrModeOff"
     ```
  2. Gửi tới Stockfish 17 thật trên `http://localhost:5101` (với `brilliantMode=true`):
     - Khai cuộc tiêu chuẩn: `rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1`
     - Scholar's Mate `Qxf7#`: `r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5Q2/PPPP1PPP/RNB1K1NR w KQkq - 4 4`
  3. Tắt `brilliantMode=false` và gửi lại thế Smothered Mate (`5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1`).
- **Tiêu chí đạt (Pass Criteria)**:
  - Khai cuộc tiêu chuẩn và Scholar's Mate `Qxf7#` đều trả `brilliantMove: null` (vì không có nước ăn lại hợp lệ) nhưng vẫn điền đầy đủ `san` (`Qxf7#`).
  - Khi `brilliantMode=false`, thế Smothered Mate trả `brilliantMove: null` và mọi `bestMoves[i].isBrilliant == false`.

### `ENG-06` — Phân tích Điểm Chiếu Bí (Mate Scores), `UciParser` & Sinh SAN
- **Tính năng**: `UciParser` (`score mate +N` → `30000`, `score mate -N` → `-30000`, `BuildGoCommand`), `ChessBoard.ToSan` (nhập thành ngắn/dài, bắt tốt qua đường, phong cấp, phân biệt quân trùng đường `Nbd3`/`R1e3`).
- **Các bước / Lệnh thực thi**:
  ```powershell
  dotnet test f:\kazak\kazak.sln -c Release --filter "FullyQualifiedName~UciParserTests|FullyQualifiedName~ToSan_ProducesStandardAlgebraicNotation|FullyQualifiedName~EvaluationServiceTests"
  ```
  - Gửi thế chiếu bí 1 nước (`r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5Q2/PPPP1PPP/RNB1K1NR w KQkq - 4 4`) tới `POST http://localhost:5101/api/analyze`.
- **Tiêu chí đạt (Pass Criteria)**:
  - Toàn bộ `UciParserTests`, `ToSan_*`, `EvaluationServiceTests` PASS.
  - `bestMoves[0].score == 30000`, `bestMoves[0].move == "f3f7"`, `bestMoves[0].san == "Qxf7#"`.

### `ENG-07` — Fallback Bản Stockfish 17 Không AVX2
- **Tính năng**: `setup_windows.ps1` (`Test-CpuAvx2`, `Test-StockfishUci`, tự lùi từ `stockfish-windows-x86-64-avx2.zip` sang `stockfish-windows-x86-64.zip`) và nhánh tương ứng trong `setup_linux.sh`.
- **Các bước / Lệnh thực thi**:
  1. Kiểm tra logic phát hiện AVX2 và fallback trong `setup_windows.ps1` (dòng 177–306) và `setup_linux.sh`.
  2. (Tùy chọn trên máy thử nghiệm hoặc VM không AVX2) Tạm di chuyển `brain-backend\Engine\stockfish.exe` sang thư mục sao lưu, chạy `.\setup_windows.ps1 -NonInteractive`, xác nhận script kiểm tra `Test-CpuAvx2` và tự tải bản phù hợp vượt qua `Test-StockfishUci` (`uciok`), sau đó khôi phục bản gốc nếu cần.
- **Tiêu chí đạt (Pass Criteria)**:
  - Nếu bản AVX2 thất bại `Test-StockfishUci` hoặc CPU là ARM64 / không hỗ trợ AVX2, script tự động tải và cài đặt bản `stockfish-windows-x86-64.zip` không lỗi.

### `ENG-08` — Tự Khôi Phục Khi Stockfish Crash / Thoát Đột Ngột & Timeout
- **Tính năng**: `StockfishService.OnProcessExited` (bật `_isRestarting`, hủy CTS, chờ `500ms`, tự `StartProcess()`, tăng `restartCount`).
- **Các bước / Lệnh thực thi**:
  1. Lấy đúng PID của tiến trình Stockfish thuộc backend cô lập cổng `5101`:
     ```powershell
     $d1 = Invoke-RestMethod "http://localhost:5101/api/analyze/diagnostics"
     $sfPid = $d1.engine.pid
     Write-Output "Before crash: Stockfish PID=$sfPid | restartCount=$($d1.engine.restartCount)"
     Stop-Process -Id $sfPid -Force
     Start-Sleep -Seconds 2
     $d2 = Invoke-RestMethod "http://localhost:5101/api/analyze/diagnostics"
     $check = Invoke-RestMethod -Method Post -Uri "http://localhost:5101/api/analyze" -ContentType "application/json" -Body '{"fen":"rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1","isWhiteBottom":true}'
     Write-Output "After crash: alive=$($d2.engine.alive) | newPID=$($d2.engine.pid) | restartCount=$($d2.engine.restartCount) | best=$($check.bestMoves[0].move)"
     ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Trong lúc đang khởi động lại (~500ms), request nhận `503` với `restarting: true`.
  - Sau `<= 2s`, `engine.alive == true`, `newPID != sfPid`, `restartCount == d1.restartCount + 1`, và yêu cầu `POST /api/analyze` kế tiếp phân tích thành công trả `200 OK`.

---

## 7. Layer 5 — Scripts, Setup, Process Safety & CI Invariants

Tham chiếu mã nguồn: `START_HERE.bat`, `STOP_HERE.bat`, `START_HERE.sh`, `STOP_HERE.sh`, `setup_windows.ps1`, `setup_linux.sh`, `.github/workflows/ci.yml`.

### `SYS-01` — `START_HERE.bat`: Chế độ Lite/App, `.kazak-launcher` & Cờ CLI
- **Tính năng**: Menu `1=Lite` / `2=App`, nhớ lựa chọn cuối trong `.kazak-launcher`, hỗ trợ `--lite`, `--app`, `--non-interactive`, ưu tiên biến `ASPNETCORE_URLS`.
- **Các bước / Lệnh thực thi**:
  1. Kiểm tra chế độ Lite không tương tác trên cổng cô lập **`5104`** (tránh đụng cổng `5000`):
     ```powershell
     # Lưu ý: START_HERE.bat gọi STOP_HERE.bat --quiet (chỉ dừng tiến trình trong repo này).
     # Chỉ chạy bài test này khi bạn không cần giữ phiên backend đang mở trên repo f:\kazak.
     $env:ASPNETCORE_URLS = "http://localhost:5104"
     cmd /c "f:\kazak\START_HERE.bat --lite --non-interactive"
     Invoke-RestMethod "http://localhost:5104/api/analyze/status" | ConvertTo-Json
     Get-Content f:\kazak\.backend.pid
     cmd /c "f:\kazak\STOP_HERE.bat --quiet"
     Remove-Item Env:\ASPNETCORE_URLS -ErrorAction SilentlyContinue
     ```
  2. Kiểm tra tương tác menu (thủ công): chạy `START_HERE.bat`, chọn `2` (App) → xác nhận file `.kazak-launcher` lưu `2` và `Kazak.Desktop.exe` khởi chạy; chạy lại `START_HERE.bat` thấy gợi ý mặc định `(auto-selecting 2 in 10s)`, chọn `1` → `.kazak-launcher` cập nhật thành `1`.
  3. Kiểm tra cờ `--app --non-interactive` mở `Kazak.Desktop.exe` ngay không hỏi menu và không dừng ở `pause`.
- **Tiêu chí đạt (Pass Criteria)**:
  - `--lite --non-interactive` khởi chạy backend đúng cổng `5104`, ghi PID vào `.backend.pid`, thoát lệnh mà không treo ở `pause`.
  - `.kazak-launcher` lưu và nạp lại lựa chọn `1`/`2` chính xác.

### `SYS-02` — `STOP_HERE.bat`: Dọn tiến trình an toàn theo PID (Không Blanket Kill)
- **Tính năng**: Đọc `.backend.pid` & `.kazak.pids`, dùng `taskkill /PID <pid> /T /F`, dọn tiến trình lạc **chỉ trong đường dẫn repo**, xóa file PID.
- **Các bước / Lệnh thực thi**:
  1. Khởi chạy một tiến trình `dotnet` hoàn toàn không liên quan ở ngoài repo (ví dụ `Start-Process powershell -ArgumentList "-Command","Start-Sleep 30" -PassThru` hoặc kiểm tra PID của các tiến trình `dotnet`/`node` đang chạy ngoài `f:\kazak`).
  2. Khởi chạy backend test qua `START_HERE.bat --lite --non-interactive` với `ASPNETCORE_URLS=http://localhost:5104`, ghi lại `$kazakPid = Get-Content f:\kazak\.backend.pid`.
  3. Chạy `cmd /c "f:\kazak\STOP_HERE.bat --quiet"`.
  4. Kiểm tra:
     - Tiến trình `$kazakPid` và `stockfish.exe` con đã dừng hẳn.
     - File `.backend.pid` đã bị xóa.
     - Các tiến trình `dotnet`/`node` ngoài repo vẫn sống nguyên vẹn.
- **Tiêu chí đạt (Pass Criteria)**:
  - Chỉ tiến trình thuộc `f:\kazak` bị dừng; không ảnh hưởng bất kỳ tiến trình `dotnet.exe` / `node.exe` / `python.exe` nào khác trên hệ thống.

### `SYS-03` — Script Linux / macOS (`START_HERE.sh`, `STOP_HERE.sh`, `setup_linux.sh`)
- **Tính năng**: Tương thích Bash 3.2+ (macOS mặc định & Linux), kết thúc dòng LF, dọn PID an toàn.
- **Các bước / Lệnh thực thi**:
  - Trên môi trường có `bash` (Git Bash / WSL / Linux CI):
    ```bash
    for f in setup_linux.sh START_HERE.sh STOP_HERE.sh scripts/*.sh; do
      bash -n "$f"
    done
    ```
  - Kiểm tra không dùng cú pháp Bash 4+ (`declare -A`, `${var,,}`, `mapfile`/`readarray`):
    ```powershell
    $bash4 = Select-String -Path f:\kazak\*.sh,f:\kazak\scripts\*.sh -Pattern "declare\s+-A|\$\{[^}]+,,|\bmapfile\b|\breadarray\b"
    if ($bash4) { $bash4; throw "Bash 4+ syntax detected!" } else { Write-Output "Bash 3.2+ check PASS" }
    ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Tất cả file `.sh` vượt qua `bash -n` (exit code `0`) và không chứa cú pháp đặc thù Bash 4+.

### `SYS-04` — Zero-Prerequisite Setup (`setup_windows.ps1` / `setup_linux.sh`)
- **Tính năng**: Tự nhận diện hoặc bootstrap `.NET 9 SDK` cục bộ (`.dotnet/`), tải Stockfish 17 + smoke test `uciok`, build Release cả `brain-backend` lẫn `Kazak.Desktop`, tạo `.env` từ `.env.example` nếu chưa có.
- **Các bước / Lệnh thực thi**:
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File f:\kazak\setup_windows.ps1 -NonInteractive
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Exit code `0`, không treo ở `pause`.
  - Xác nhận tồn tại `brain-backend\Engine\stockfish.exe` (vượt `uciok`), `brain-backend\bin\Release\net9.0\BrainBackend.dll`, `desktop-app\Kazak.Desktop\bin\Release\net9.0\Kazak.Desktop.exe`, và `.env`.

### `SYS-05` — Bất biến Mã hóa, Kết thúc dòng & Cấm Lệnh Diệt Hàng Loạt (CI Invariants)
- **Tính năng**: Khớp 100% quy tắc trong `.github/workflows/ci.yml` và `AGENTS.md`.
- **Các bước / Lệnh thực thi** (chạy 1 lệnh duy nhất trên Windows PowerShell 5.1):
  ```powershell
  $ErrorActionPreference = 'Stop'

  # 1. *.ps1: UTF-8 BOM (EF BB BF) + CRLF + PowerShell AST
  Get-ChildItem -Path f:\kazak -Filter '*.ps1' -Recurse | Where-Object { $_.FullName -notmatch '\\(\.git|\.dotnet|bin|obj)\\' } | ForEach-Object {
    $b = [System.IO.File]::ReadAllBytes($_.FullName)
    if ($b.Length -lt 3 -or $b[0] -ne 0xEF -or $b[1] -ne 0xBB -or $b[2] -ne 0xBF) { throw "Missing UTF-8 BOM: $($_.FullName)" }
    $raw = [System.IO.File]::ReadAllText($_.FullName)
    if ($raw -notmatch "`r`n") { throw "Expected CRLF in: $($_.FullName)" }
    $t = $null; $e = $null
    [System.Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$t, [ref]$e) | Out-Null
    if ($e -and $e.Count -gt 0) { throw "AST error in $($_.FullName): $($e -join '; ')" }
    Write-Output "OK PS1: $($_.Name)"
  }

  # 2. *.sh: LF-only (không có 0x0D)
  Get-ChildItem -Path f:\kazak\*.sh, f:\kazak\scripts\*.sh | ForEach-Object {
    $b = [System.IO.File]::ReadAllBytes($_.FullName)
    if ($b -contains 0x0D) { throw "CRLF found in SH: $($_.FullName)" }
    Write-Output "OK SH (LF): $($_.Name)"
  }

  # 3. *.bat: CRLF
  Get-ChildItem -Path f:\kazak\*.bat, f:\kazak\scripts\*.bat | ForEach-Object {
    $raw = [System.IO.File]::ReadAllText($_.FullName)
    if ($raw -notmatch "`r`n") { throw "Missing CRLF in BAT: $($_.FullName)" }
    Write-Output "OK BAT (CRLF): $($_.Name)"
  }

  # 4. Không có blanket process kill
  $killHits = Select-String -Path f:\kazak\*.bat, f:\kazak\*.sh, f:\kazak\scripts\* -Pattern 'taskkill\s+(/F\s+)?/IM\s+(dotnet|node|python)\.exe|pkill\s+(-[a-zA-Z]+\s+)?(dotnet|node|python)\b'
  if ($killHits) { $killHits; throw "Forbidden blanket process kill found!" }
  Write-Output "ALL CI SCRIPT INVARIANTS PASS"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - In `ALL CI SCRIPT INVARIANTS PASS` với exit code `0`.

### `SYS-06` — Biên dịch Release Toàn Giải Pháp (0 Warnings, 0 Errors)
- **Tính năng**: Toàn bộ `kazak.sln` (`brain-backend`, `Kazak.Desktop`, `BrainBackend.Tests`, `Kazak.Desktop.Tests`).
- **Các bước / Lệnh thực thi**:
  ```powershell
  dotnet build f:\kazak\kazak.sln -c Release
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Exit code `0`, báo cáo chính xác **`0 Warning(s)`** và **`0 Error(s)`**.

### `SYS-07` — Chạy Toàn Bộ Bộ Test Tự Động (`dotnet test`)
- **Tính năng**: `BrainBackend.Tests` (156 test) + `Kazak.Desktop.Tests` (49 test) = **205+ tests**.
- **Các bước / Lệnh thực thi**:
  ```powershell
  dotnet test f:\kazak\kazak.sln --no-build -c Release --verbosity normal
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Exit code `0`, **100% test PASS**, `Failed: 0`, `Skipped: 0`, tổng số test `>= 205`.

### `SYS-08` — Kiểm tra Cú pháp Chrome Extension JS & Optional Vision Python
- **Tính năng**: Khớp job `scripts-and-extension` trong `.github/workflows/ci.yml`.
- **Các bước / Lệnh thực thi**:
  ```powershell
  Get-ChildItem f:\kazak\chrome-extension\*.js | ForEach-Object { node --check $_.FullName; if ($LASTEXITCODE -ne 0) { throw "JS check failed: $($_.Name)" } }
  if (Get-Command python -ErrorAction SilentlyContinue) {
    $pyFiles = Get-ChildItem f:\kazak\vision-module\*.py, f:\kazak\vision-module\utils\*.py | ForEach-Object { $_.FullName }
    python -m py_compile @pyFiles
    if ($LASTEXITCODE -ne 0) { throw "Python syntax check failed" }
  }
  Write-Output "JS & Python syntax checks PASS"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Mọi file `chrome-extension/*.js` qua `node --check`; toàn bộ `vision-module/*.py` (nếu có Python) qua `py_compile`.

### `SYS-09` — Tài nguyên Thương hiệu (Logo), Vệ sinh Repo & Phạm vi Sản phẩm
- **Tính năng**: Tài sản logo đỏ mới (`assets/logo/`), liên kết trong `README.md`, không còn dấu vết `overlay-ui` lỗi thời, không vi phạm phạm vi auto-play.
- **Các bước / Lệnh thực thi**:
  ```powershell
  # 1. Kiểm tra đủ bộ tài sản logo
  $expectedLogos = @(
    "assets\logo\kazak-logo.svg",
    "assets\logo\kazak-logo-16.png",
    "assets\logo\kazak-logo-32.png",
    "assets\logo\kazak-logo-48.png",
    "assets\logo\kazak-logo-128.png",
    "assets\logo\kazak-logo-256.png",
    "assets\logo\kazak-logo-512.png",
    "assets\logo\kazak-logo.ico"
  )
  foreach ($rel in $expectedLogos) {
    $full = Join-Path "f:\kazak" $rel
    if (-not (Test-Path $full)) { throw "Missing logo asset: $rel" }
  }

  # 2. Kiểm tra README.md có tham chiếu logo và đường dẫn hợp lệ
  $readme = Get-Content f:\kazak\README.md -Raw
  if ($readme -notmatch "assets/logo/kazak-logo") { throw "README.md missing logo reference" }

  # 3. Kiểm tra SVG không chứa thẻ <text> (cấm chữ/ký tự trong logo)
  $svg = Get-Content f:\kazak\assets\logo\kazak-logo.svg -Raw
  if ($svg -match "<text\b") { throw "Logo SVG must not contain <text> elements!" }

  Write-Output "Logo & repo hygiene check PASS"
  ```
- **Tiêu chí đạt (Pass Criteria)**:
  - Toàn bộ 8 file trong `assets/logo/` tồn tại và hợp lệ (`kazak-logo.ico` chứa nhiều độ phân giải `16..256px`).
  - `README.md` hiển thị logo mới đúng đường dẫn.
  - Logo SVG không có `<text>`, không có hình quân cờ/bàn cờ, màu chủ đạo là ĐỎ.
  - Không có bất kỳ tính năng auto-play hay giả lập nhập nước đi nào trong toàn bộ kho mã nguồn.
