# Kế Hoạch Phát Triển Các Phiên Bản Tiếp Theo — `kazak` (`v1.1.1` → `v1.4.0+`)

> **Tài liệu kiến trúc & triển khai đa phiên bản** cho dự án `kazak` (`f:\kazak`, MIT License).
> Tài liệu này bổ sung chi tiết kỹ thuật sẵn sàng lập trình cho [`ROADMAP.md`](../ROADMAP.md), bao gồm danh sách file cần tạo/sửa, hợp đồng API/DTO/SignalR/UCI, yêu cầu UI/UX (Light/Dark + VI/EN), kế hoạch kiểm thử tự động và phân chia nhánh làm song song (parallelizable slices) tránh xung đột file.

---

## 0. Nguyên Tắc Cốt Lõi & Giới Hạn Phạm Vi (Hard Scope Boundaries)

1. **Tuyệt đối không tích hợp auto-play hay tự động nhập nước đi**:
   - Không triển khai tự động đánh cờ, giả lập click chuột/bàn phím trên Chess.com hoặc Lichess, hay cơ chế trễ ngẫu nhiên né phát hiện gian lận (anti-cheat evasion).
   - Mọi tính năng trong `v1.1.1`, `v1.2.0`, `v1.3.0`, `v1.4.0+` đều là **trợ lý phân tích và gợi ý trực quan thụ động** (read-only DOM observation + phân tích Stockfish cục bộ).
2. **Bảo toàn các bất biến kỹ thuật & CI (`AGENTS.md` / `.github/workflows/ci.yml`)**:
   - Zero-prerequisite setup: `setup_windows.ps1` và `setup_linux.sh` tiếp tục tự bootstrap `.NET 9` (`.dotnet/`) và Stockfish 17 (`brain-backend/Engine/` có fallback non-AVX2).
   - Mã hóa & xuống dòng script: `*.ps1` dùng UTF-8 có BOM + CRLF + qua PowerShell AST; `*.sh` chỉ dùng LF + tương thích Bash 3.2+ + qua `bash -n`; `*.bat` dùng CRLF.
   - An toàn tiến trình & cổng: không dùng blanket kill (`taskkill /F /IM dotnet.exe`, `pkill dotnet`); test tự động chạy backend trên cổng không mặc định (`5101+`) để không ảnh hưởng cổng `5000`.
   - Cổng kiểm duyệt trước khi merge: `dotnet build kazak.sln -c Release` (0 warnings, 0 errors), `dotnet test kazak.sln -c Release` (100% pass), `node --check` cho mọi `chrome-extension/*.js`.

---

## Tổng Quan Lộ Trình Phiên Bản

| Phiên bản | Chủ đề chính | Trọng tâm kỹ thuật |
| :--- | :--- | :--- |
| **`v1.1.1`** | Brand Polish & Full-Stack QA *(hiện tại)* | Bộ nhận diện logo hình học đỏ (không quân cờ, không chữ) cho App/Extension/Repo + thực thi kế hoạch kiểm thử 5 tầng (`docs/TEST_PLAN.md`) & sửa lỗi phát hiện được. |
| **`v1.2.0`** | Engine Control, Opening Intelligence & Post-Game Review | Giao diện chỉnh Stockfish (Threads/Hash/Depth/MoveTime/Presets) qua UCI động; nhận diện khai cuộc ECO nhúng nội bộ; bảng tổng kết ván đấu thụ động (Accuracy & phân loại 6 mức). |
| **`v1.3.0`** | Distribution & Cross-Platform Packaging | Workflow `.github/workflows/release.yml` tự động xuất gói Windows/Extension + SHA256 trên tag `v*`; hỗ trợ tùy chọn khởi chạy Avalonia Desktop trên Linux/macOS trong `START_HERE.sh` (giữ Lite làm mặc định). |
| **`v1.4.0+`** | Strategic Backlog | Mũi tên đe dọa (Threat Arrow), xuất PGN kèm đánh giá, tùy biến giao diện mũi tên (màu/opacity/colorblind), tên khai cuộc song ngữ VI/EN, SignalR push client trong Desktop App. |

---

## 1. `v1.1.1` — Brand Polish & Full-Stack QA *(Cột mốc hiện tại)*

### Mục tiêu
Hoàn thiện nhận diện thương hiệu thống nhất và kiểm chứng toàn bộ luồng từ UI đến hệ thống trên nền tảng `v1.1.0` trước khi mở rộng tính năng lớn ở `v1.2.0`.

### Phạm vi triển khai
1. **Tích hợp bộ nhận diện logo hình học màu đỏ đặc trưng**:
   - Quy chuẩn thiết kế bắt buộc: tông đỏ chủ đạo, biểu tượng hình học độc bản, **tuyệt đối không có hình quân cờ/bàn cờ** và **không có chữ cái/chữ viết** bên trong icon; sắc nét từ `16x16` đến `512x512` trên cả nền Sáng và Tối.
   - Tài nguyên gốc lưu tại `assets/logo/` (`kazak-logo.svg`, `kazak-logo-{16,32,48,128,256,512}.png`, `kazak-logo.ico` đa độ phân giải).
   - Tích hợp đồng bộ:
     - **Desktop App**: `<ApplicationIcon>` trong `desktop-app/Kazak.Desktop/Kazak.Desktop.csproj`, `WindowIcon` cho `MainWindow` và `MiniHintWindow`, hiển thị emblem ở header trong `desktop-app/Kazak.Desktop/Views/MainWindow.axaml` và `MiniHintWindow.axaml`.
     - **Chrome Extension**: cập nhật `chrome-extension/icons/` (`icon16.png`, `icon32.png`, `icon48.png`, `icon128.png`), khai báo trong `chrome-extension/manifest.json`, và đồng bộ biểu tượng header trong `chrome-extension/popup.html` / `content.js`.
     - **Repository**: hiển thị logo tại đầu `README.md`.
2. **Thực thi kế hoạch kiểm thử toàn diện (`docs/TEST_PLAN.md`) & sửa lỗi**:
   - Chạy và đóng toàn bộ các hạng mục kiểm thử 5 tầng: Desktop UI (Avalonia), Chrome Extension (Chess.com & Lichess DOM + overlay), Backend REST API & SignalR (`/chessHub`), Stockfish UCI & Brilliant SEE heuristic, Scripts/PID/Port safety & CI.
   - Rà soát và khắc phục các lỗi biên (ví dụ: khôi phục đồng bộ settings sau khi restart backend, xử lý đổi hướng bàn cờ, kiểm tra cổng `5101+` trong integration test).
3. **Đồng bộ nhãn phiên bản `v1.1.1`**:
   - Cập nhật đồng nhất tại `brain-backend/Program.cs`, `desktop-app/Kazak.Desktop/Views/MainWindow.axaml`, `chrome-extension/manifest.json`, `chrome-extension/popup.html`, `CHANGELOG.md`, `ROADMAP.md`.

### Definition of Done (`v1.1.1`)
- Logo đỏ hình học đạt chuẩn kiểm tra trực quan ở mọi kích thước (`16px` → `512px`), không quân cờ, không chữ.
- 100% test trong `kazak.sln` pass (0 warnings, 0 errors), tất cả `chrome-extension/*.js` qua `node --check`, toàn bộ script qua kiểm tra CI.
- Mọi lỗi phát hiện trong quá trình chạy `docs/TEST_PLAN.md` đã có regression test đi kèm.

---

## 2. `v1.2.0` — Engine Control, Opening Intelligence & Post-Game Review

> **Lưu ý kiến trúc quan trọng phát hiện từ codebase hiện tại**:
> - `brain-backend/Models/KazakSettings.cs` đã có sẵn 4 field dự phòng `EngineDepth`, `EngineMoveTimeMs`, `EngineMultiPv`, `EngineThreads` (chưa có `EngineHashMb` và `EnginePreset`), nhưng `StockfishService.cs` hiện chỉ đọc `appsettings.json` một lần trong constructor (các field `_threads`, `_hashMb`, `_depth`, `_moveTimeMs`, `_multiPv` đang là `readonly`).
> - `desktop-app/Kazak.Desktop/Models/KazakSettings.cs` hiện đang đặt tên field dự phòng là `Depth`, `MoveTimeMs`, `MultiPv` (**lệch tên JSON** với backend `engineDepth`, `engineMoveTimeMs`, `engineMultiPv` và thiếu `engineThreads`, `engineHashMb`, `enginePreset`).
> - `chrome-extension/content.js` tạo FEN dạng `<piece-placement> <w|b> - - 0 1` (không bao gồm castling rights/en passant/số nước đi), do đó bộ tra cứu khai cuộc ECO **bắt buộc** chuẩn hóa khóa theo 2 trường đầu của FEN (`<piece-placement> <active-color>`).

---

### Tính năng 2.1 — Stockfish Engine Settings UI (Cấu Hình Engine Động)

#### 1. Danh sách file cần tạo / chỉnh sửa

| Thao tác | Đường dẫn file thực tế | Mục đích |
| :--- | :--- | :--- |
| **Tạo mới** | `brain-backend/Models/EngineOptions.cs` | Record `EngineOptions` + hằng số giới hạn an toàn + bảng preset (`fast`, `balanced`, `deep`, `custom`). |
| **Chỉnh sửa** | `brain-backend/Models/KazakSettings.cs` | Bổ sung `EngineHashMb` (`int?`), `EnginePreset` (`string?`), đồng bộ hàm `Normalize(...)` & `Clone()`. |
| **Chỉnh sửa** | `brain-backend/Services/IStockfishService.cs` | Thêm `Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)` và `EngineOptions GetActiveOptions()`. |
| **Chỉnh sửa** | `brain-backend/Services/StockfishService.cs` | Chuyển `_multiPv`, `_depth`, `_moveTimeMs`, `_threads`, `_hashMb` sang trạng thái động có bảo vệ `_lock`; áp dụng `setoption` qua UCI khi thay đổi; tự tái áp dụng giá trị động sau `OnProcessExited` → `StartProcess()`. |
| **Chỉnh sửa** | `brain-backend/Controllers/SettingsController.cs` | Inject `IStockfishService` và `FenCacheService`; khi `PUT /api/settings` thay đổi cấu hình engine thì gọi `ApplyOptionsAsync(...)`, xóa cache nếu tham số tìm kiếm đổi, rồi broadcast `ReceiveSettings`. |
| **Chỉnh sửa** | `brain-backend/Controllers/AnalysisController.cs` | Đưa chữ ký tham số search (`depth`, `moveTimeMs`, `multiPv`, `brilliantMode`) vào `ComputeCacheKey(...)` và đọc effective engine config nhất quán. |
| **Chỉnh sửa** | `brain-backend/Program.cs` | Khi khởi động, đồng bộ `EngineOptions` đã lưu từ `SettingsService` vào `StockfishService` để cấu hình được giữ nguyên sau khi tắt/mở app. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Models/KazakSettings.cs` | **Khắc phục lệch DTO**: đổi sang `EnginePreset`, `EngineThreads`, `EngineHashMb`, `EngineDepth`, `EngineMoveTimeMs`, `EngineMultiPv` khớp 100% camelCase JSON với backend. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Models/AnalysisModels.cs` | Mở rộng `BackendStatusResponse` (hoặc thêm `EngineCapabilitiesDto` gồm `LogicalCores`, `EffectiveThreads`, `EffectiveHashMb`, `EffectiveDepth`, `EffectiveMoveTimeMs`). |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Services/LocalizationService.cs` | Thêm toàn bộ key VI/EN cho phần Engine Settings (presets, labels, tooltips, cảnh báo RAM/CPU). |
| **Tạo mới** | `desktop-app/Kazak.Desktop/Views/Controls/EngineSettingsCard.axaml` (+ `.axaml.cs`) | UserControl gọn, có thể đóng/mở (collapsible) chứa nút preset, slider/numeric cho Threads, Hash MB, Depth, MoveTime, và nút Reset defaults. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/ViewModels/MainWindowViewModel.cs` | Thêm ObservableProperty cho engine settings + debounce save (~300ms) + command `SelectEnginePresetCommand` và `ResetEngineSettingsCommand`. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Views/MainWindow.axaml` | Gắn `<controls:EngineSettingsCard />` bên dưới card Feature Toggles. |
| **Chỉnh sửa** | `chrome-extension/kazak-settings.js` & `chrome-extension/popup.js` | Đọc `enginePreset` / `engineDepth` / `engineThreads` (read-only) để hiển thị thông tin gọn trong phần `Modes` của popup. |
| **Tạo mới** | `tests/BrainBackend.Tests/EngineSettingsTests.cs` | Unit & integration test bounds validation, preset resolution, UCI command generation và cache invalidation. |
| **Chỉnh sửa** | `tests/BrainBackend.Tests/SettingsTests.cs` | Cập nhật test round-trip cho `EngineHashMb`, `EnginePreset` và clamping. |
| **Chỉnh sửa** | `tests/Kazak.Desktop.Tests/MainWindowViewModelTests.cs` & `LocalizationTests.cs` | Test đổi preset, debounce persist, đồng bộ từ remote và parity key VI/EN. |

#### 2. Hợp đồng API / DTO / SignalR / UCI

- **DTO `KazakSettings` (`GET/PUT /api/settings` & SignalR `ReceiveSettings`)**:
  ```json
  {
    "showArrows": true,
    "bestMoveOnly": false,
    "compactHint": false,
    "brilliantMode": false,
    "debugLog": false,
    "language": "vi",
    "theme": "dark",
    "enginePreset": "balanced",
    "engineThreads": 4,
    "engineHashMb": 256,
    "engineDepth": 12,
    "engineMoveTimeMs": 600,
    "engineMultiPv": 3
  }
  ```
- **Bảng giới hạn an toàn (Bounds Validation trong `KazakSettings.Normalize` & `StockfishService`)**:
  - `enginePreset`: `"fast" | "balanced" | "deep" | "custom"` (mặc định `"balanced"` nếu null/không hợp lệ).
  - `engineThreads`: clamp `1..64` ở tầng DTO; khi gửi UCI trong `StockfishService`, clamp thêm theo phần cứng `Math.Clamp(threads, 1, Math.Max(1, Environment.ProcessorCount))` và log mức `Information` nếu vượt số nhân thực tế.
  - `engineHashMb`: clamp `16..2048` (MB); UI cung cấp các nấc chuẩn `16, 32, 64, 128, 256, 512, 1024, 2048`.
  - `engineDepth`: clamp `1..30` ở tầng DTO (UI slider `6..24`).
  - `engineMoveTimeMs`: clamp `50..15000` (ms) ở tầng DTO (UI slider `100..5000`).
  - `engineMultiPv`: clamp `1..10` ở tầng DTO (UI mặc định `3`, khi `BrilliantMode = true` backend vẫn ưu tiên `Math.Max(engineMultiPv, 5)`).
- **Bảng Preset mặc định**:

| Preset | `engineDepth` | `engineMoveTimeMs` | `engineMultiPv` | Ghi chú |
| :--- | :---: | :---: | :---: | :--- |
| `fast` | `10` | `300` | `3` | Phản hồi nhanh cho Bullet / máy cấu hình thấp |
| `balanced` | `12` | `600` | `3` | Cân bằng tốc độ và độ chính xác (mặc định) |
| `deep` | `18` | `2000` | `3` | Phân tích sâu cho Rapid/Classical |
| `custom` | User | User | User | Tự động chuyển sang `custom` khi người dùng chỉnh tay Depth/MoveTime |

- **Luồng lệnh UCI động (`StockfishService.ApplyOptionsAsync`)**:
  1. Hủy phân tích đang chạy (nếu có) và chiếm `_lock`.
  2. Chỉ gửi lệnh UCI khi giá trị thực tế thay đổi so với trạng thái active (`_activeThreads`, `_activeHashMb`, `_activeMultiPv`) để tránh Stockfish xóa sạch bảng băm (transposition table) không cần thiết:
     - `setoption name Threads value <effectiveThreads>`
     - `setoption name Hash value <effectiveHashMb>`
     - `setoption name MultiPV value <effectiveMultiPv>`
  3. Gửi `isready` và chờ `readyok` (timeout `2000ms` — tăng lên `4000ms` khi `Hash >= 512MB`).
  4. Cập nhật timeout tìm kiếm động: `effectiveTimeoutMs = Math.Max(configuredTimeoutMs, effectiveMoveTimeMs + 3000)` để tránh timeout giả khi user đặt `MoveTimeMs` cao.
  5. Phản ánh cả `configured` và `effective` vào `GET /api/analyze/diagnostics` (`engine.config`) và `GET /api/analyze/status` (bổ sung `enginePreset`, `logicalCores`).

#### 3. Chi tiết UI/UX (Light/Dark + VI/EN)
- Card "Cấu hình Stockfish / Stockfish Engine" mặc định **thu gọn** (chỉ hiện tóm tắt 1 dòng: `Cân bằng • 4 luồng • 256 MB • d12`), bấm tiêu đề để mở rộng tránh làm rối bảng điều khiển chính.
- Hàng nút pill chọn Preset (`Nhanh / Cân bằng / Sâu / Tùy chỉnh`) dùng style `Button.pill` + `.active` sẵn có trong `App.axaml` (tự tương thích Light/Dark).
- Slider/NumericUpDown cho Threads (hiển thị gợi ý `Tối đa khuyến nghị: N luồng` lấy từ `Environment.ProcessorCount`), ComboBox/Slider cho Hash MB, Slider cho Depth và MoveTime (ms), kèm nút `Mặc định / Reset`.
- Debounce `300ms` trước khi gọi `PUT /api/settings` để tránh giật engine khi người dùng kéo thanh trượt liên tục.

#### 4. Kế hoạch kiểm thử tự động & Definition of Done
- **Unit tests (`BrainBackend.Tests`)**:
  - `KazakSettings.Normalize` clamp đúng mọi giá trị biên (`0`, âm, vượt ngưỡng) cho Threads/Hash/Depth/MoveTime/MultiPv/Preset.
  - `StockfishService` chỉ phát các lệnh `setoption` thực sự thay đổi và áp dụng lại đúng giá trị sau restart giả lập.
  - `AnalysisController` tạo cache key khác nhau khi đổi `EngineDepth` hoặc `EngineMoveTimeMs`.
- **Integration tests (`BrainBackend.Tests` với `WebApplicationFactory`, cổng cách ly)**:
  - `PUT /api/settings` với `enginePreset: "deep"`, `engineThreads: 2`, `engineHashMb: 128` → lưu xuống file tạm (`KAZAK_SETTINGS_PATH`), phản hồi đúng giá trị chuẩn hóa, và `GET /api/analyze/diagnostics` phản ánh cấu hình mới.
- **Desktop tests (`Kazak.Desktop.Tests`)**:
  - Đổi preset cập nhật đúng Depth/MoveTime; chỉnh tay Depth tự chuyển `EnginePreset = "custom"`; `LocalizationTests` xác nhận 100% key VI và EN khớp nhau.
- **Definition of Done**: Thay đổi Threads/Hash/Depth/MoveTime/Preset trên Desktop App có hiệu lực ngay ở nước đi tiếp theo mà không cần khởi động lại backend, giữ được sau khi tắt mở app, 0 warnings/errors, toàn bộ test xanh.

---

### Tính năng 2.2 — Opening Book / ECO Name Display (Hiển Thị Tên Khai Cuộc & Mã ECO)

#### 1. Danh sách file cần tạo / chỉnh sửa

| Thao tác | Đường dẫn file thực tế | Mục đích |
| :--- | :--- | :--- |
| **Tạo mới** | `brain-backend/Data/eco-openings.tsv` | Cơ sở dữ liệu ECO nhẹ (A00–E99, ~2.500–3.500 dòng từ nguồn CC0/Public Domain dạng `eco\tname\tuci_moves`), nhúng làm `EmbeddedResource`. |
| **Tạo mới** | `brain-backend/Models/OpeningInfo.cs` | Model `OpeningInfo` (`Eco`, `Name`, `IsBookPosition`, `MatchedPly`). |
| **Tạo mới** | `brain-backend/Services/IOpeningBookService.cs` | Interface `LookupByFen(string fen)` và `NormalizePositionKey(string fen)`. |
| **Tạo mới** | `brain-backend/Services/OpeningBookService.cs` | Parse `eco-openings.tsv` một lần lúc startup bằng `ChessBoard` có sẵn (`ChessBoard.TryParseFen` + `MakeMove`) để dựng `FrozenDictionary<string, OpeningBookEntry>` theo position-only FEN key (`<placement> <w|b>`). |
| **Chỉnh sửa** | `brain-backend/brain-backend.csproj` | Khai báo `<EmbeddedResource Include="Data\eco-openings.tsv" />`. |
| **Chỉnh sửa** | `brain-backend/Models/AnalysisResult.cs` | Thêm `public OpeningInfo? Opening { get; set; }` và cập nhật `Clone()` / `CloneWithContext(...)`. |
| **Chỉnh sửa** | `brain-backend/Services/AnalysisStateService.cs` | Lưu `CurrentOpening` theo phiên ván đấu (sticky opening: khi thế cờ ra khỏi sách khai cuộc vẫn giữ tên khai cuộc sâu nhất đã khớp với `IsBookPosition = false`, và xóa sạch khi `Reset()` hoặc phát hiện thế cờ xuất phát mới). |
| **Chỉnh sửa** | `brain-backend/Controllers/AnalysisController.cs` | Inject `IOpeningBookService`; gắn `result.Opening` cho cả luồng phân tích mới và luồng Cache HIT (cập nhật sticky state trong `AnalysisStateService`). |
| **Chỉnh sửa** | `brain-backend/Program.cs` | Đăng ký `builder.Services.AddSingleton<IOpeningBookService, OpeningBookService>();`. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Models/AnalysisModels.cs` | Thêm `OpeningInfo` và property `Opening` trên `AnalysisResult`. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/ViewModels/MainWindowViewModel.cs` | Thêm `HasOpening`, `OpeningEcoCode`, `OpeningName`, `OpeningDisplayText`, `IsInOpeningBook` cập nhật trong `ApplyAnalysis(...)`. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Services/LocalizationService.cs` | Thêm key VI/EN (`OpeningLabel`, `OpeningInBook`, `OpeningOutOfBook`). |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Views/MainWindow.axaml` | Hiển thị badge ECO + tên khai cuộc gọn ngay trong phần Header hoặc đầu card Đánh giá. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Views/MiniHintWindow.axaml` | Hiển thị pill mã ECO ngắn (ví dụ `C50`) kèm `ToolTip.Tip="{Binding OpeningDisplayText}"` khi `HasOpening = true`. |
| **Chỉnh sửa** | `chrome-extension/kazak-settings.js` | Cập nhật `planOverlay(...)` (trả thêm `hint.openingText` rút gọn), `overlaySignature(...)` (đưa `data.opening?.eco` vào signature để redraw khi đổi khai cuộc), và helper `formatOpening(opening)`. |
| **Chỉnh sửa** | `chrome-extension/content.js` | Hiển thị dòng subtitle nhỏ `C50 · Italian Game` trong `#kazak-hint-box` (tự cắt `ellipsis` ở `max-width: 220px`). |
| **Chỉnh sửa** | `chrome-extension/popup.html` & `chrome-extension/popup.js` | Hiển thị dòng Opening gọn trong popup ngay dưới Eval section. |
| **Tạo mới** | `tests/BrainBackend.Tests/OpeningBookTests.cs` | Unit test parse EmbeddedResource, tra cứu khai cuộc kinh điển (Ruy Lopez `C60`, Sicilian `B20`, Queen's Gambit `D06`, Italian `C50`), bỏ qua castling/move counters trong FEN, và sticky out-of-book behavior. |
| **Chỉnh sửa** | `tests/Kazak.Desktop.Tests/MainWindowViewModelTests.cs` | Test binding `OpeningDisplayText`, `OpeningEcoCode`, và ẩn sạch khi `Opening == null`. |

#### 2. Hợp đồng API / DTO / SignalR

- **Mở rộng `AnalysisResult` (`POST /api/analyze`, `GET /api/analyze/latest`, SignalR `ReceiveAnalysis`)**:
  ```json
  {
    "bestMoves": [ ... ],
    "evaluation": 28,
    "classification": "Best",
    "delta": 0,
    "fen": "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b - - 0 1",
    "opening": {
      "eco": "C50",
      "name": "Italian Game",
      "isBookPosition": true,
      "matchedPly": 5
    },
    "settings": { ... }
  }
  ```
- **Chiến lược chuẩn hóa khóa vị trí (Position Key)**:
  - `NormalizePositionKey(string fen)` tách chuỗi FEN và chỉ giữ `parts[0] + " " + parts[1]` (vị trí quân + lượt đi).
  - Bỏ qua các trường castling/en-passant/clock vì `chrome-extension/content.js` không suy luận được lịch sử quyền nhập thành từ DOM.
  - Khi hai nhánh transposition dẫn tới cùng thế cờ, ưu tiên nhánh có tên ngắn/chuẩn hơn hoặc dòng đầu tiên theo thứ tự ECO chuẩn; thời gian nạp startup < 80ms (do `ChessBoard` thuần C# trong bộ nhớ) và tra cứu `O(1)`.
- **Sticky Opening trong `AnalysisStateService`**:
  - Nếu thế cờ mới khớp sách → cập nhật `_currentOpening` với `IsBookPosition = true`.
  - Nếu thế cờ mới là vị trí xuất phát ban đầu (`rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w`) → reset `_currentOpening = null`.
  - Nếu thế cờ mới không khớp sách nhưng `_currentOpening != null` → trả bản sao của `_currentOpening` với `IsBookPosition = false` cho đến khi `POST /api/analyze/reset`.

#### 3. Chi tiết UI/UX (Light/Dark + VI/EN)
- **Desktop App (`MainWindow.axaml`)**:
  - Hiển thị thanh thông tin mảnh với badge mã ECO (`C50`) dùng `AccentTintBrush`/`AccentBrush` và tên khai cuộc dùng `PrimaryTextBrush` (khi `IsInOpeningBook = true`) hoặc `MutedTextBrush` (khi đã rời sách). `TextTrimming="CharacterEllipsis"` kèm Tooltip tên đầy đủ.
- **`MiniHintWindow.axaml`**:
  - Gắn pill mã ECO nhỏ ngay trên hàng tiêu đề cạnh chữ `kazak` (chỉ hiện khi `HasOpening = true`), rê chuột thấy tên đầy đủ, giữ nguyên chiều rộng `270px` gọn gàng.
- **Chrome Extension**:
  - `#kazak-hint-box`: thêm dòng 3 cỡ chữ `11px`, màu `#94a3b8`, `max-width: 220px; overflow: hidden; text-overflow: ellipsis;` để không đẩy hộp gợi ý tràn vào bàn cờ (`pickHintCorner` vẫn tính kích thước thực tế qua `getBoundingClientRect()`).
  - `popup.html`: thêm khối `.opening-chip` hiển thị mã ECO và tên khai cuộc.

#### 4. Kế hoạch kiểm thử tự động & Definition of Done
- **Unit tests**:
  - Kiểm tra dữ liệu nhúng nạp thành công với tối thiểu 500+ vị trí hợp lệ, không có dòng lỗi UCI trong `eco-openings.tsv`.
  - Xác nhận khớp chính xác tối thiểu 10 khai cuộc kinh điển (ví dụ: `1.e4 e5 2.Nf3 Nc6 3.Bb5` → `C60 Ruy Lopez`, `1.e4 c5` → `B20 Sicilian Defense`, `1.d4 d5 2.c4` → `D06 Queen's Gambit`, `1.e4 e6` → `C00 French Defense`, `1.e4 c6` → `B10 Caro-Kann Defense`) ngay cả với FEN rút gọn `- - 0 1` từ Chrome Extension.
  - Xác nhận cơ chế sticky opening giữ tên khi rời sách và xóa sạch sau `POST /api/analyze/reset`.
- **JS sanity tests (`node`)**:
  - Kiểm tra `KazakSettings.planOverlay` và `overlaySignature` trong `chrome-extension/kazak-settings.js` có phản ứng khi `opening` thay đổi.
- **Definition of Done**: Người dùng chơi các nước khai cuộc trên Chess.com/Lichess thấy mã ECO & tên khai cuộc hiển thị tức thì ở Desktop App, MiniHintWindow và Chrome Extension mà không cần internet hay phụ thuộc ngoài.

---

### Tính năng 2.3 — Post-Game Review Summary (Tổng Kết Ván Đấu Thụ Động)

#### 1. Danh sách file cần tạo / chỉnh sửa

| Thao tác | Đường dẫn file thực tế | Mục đích |
| :--- | :--- | :--- |
| **Tạo mới** | `brain-backend/Models/GameReviewModels.cs` | Các DTO: `MoveClassificationCounts`, `ReviewKeyMoment`, `GameReviewMoveRecord`, `GameReviewSummary`. |
| **Tạo mới** | `brain-backend/Services/GameReviewService.cs` | Thread-safe singleton theo dõi lịch sử phân tích trong phiên ván đấu, khử trùng lặp theo position-FEN, tính toán `Accuracy (%)`, `ACPL`, đếm 6 nhóm phân loại, trích xuất `KeyMoments`, và chụp snapshot sang `LastCompletedGame` khi reset ván. |
| **Tạo mới** | `brain-backend/Controllers/ReviewController.cs` | Endpoint `GET /api/review/current`, `GET /api/review/last`, `POST /api/review/reset`. |
| **Chỉnh sửa** | `brain-backend/Services/EvaluationService.cs` | Bổ sung hàm tĩnh thuần toán học: `ComputeWinPercent(int cp)`, `ComputeMoveAccuracy(double winPctBefore, double winPctAfter)`, và phân loại chính xác cho review (phân biệt nước thí quân `Brilliant` thật sự với nhiễu horizon `delta > 0`). |
| **Chỉnh sửa** | `brain-backend/Controllers/AnalysisController.cs` | Ghi nhận kết quả hoàn tất vào `GameReviewService.RecordPosition(...)` (chỉ khi phân tích xong và chưa trùng FEN gần nhất); gọi `GameReviewService.ArchiveAndStartNewGame()` trong `POST /api/analyze/reset`. |
| **Chỉnh sửa** | `brain-backend/Hubs/ChessHub.cs` | Thêm `BroadcastReviewSummary(IHubContext<ChessHub>, GameReviewSummary)` phát sự kiện `"ReceiveReviewSummary"`. |
| **Chỉnh sửa** | `brain-backend/Program.cs` | Đăng ký `GameReviewService` singleton và liệt kê các route `/api/review/*` trong endpoint gốc `/`. |
| **Tạo mới** | `desktop-app/Kazak.Desktop/Models/GameReviewModels.cs` | DTO phía Desktop khớp JSON từ `/api/review/current` và `/api/review/last`. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Services/IKazakApiClient.cs` & `KazakApiClient.cs` | Thêm `GetCurrentReviewAsync(...)`, `GetLastReviewAsync(...)`, `ResetReviewAsync(...)`. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Services/LocalizationService.cs` | Thêm key VI/EN cho tiêu đề drawer, tab Hiện tại / Ván trước, nhãn Accuracy, ACPL, 6 nhãn phân loại, Key Moments, nút Copy FEN / Xóa. |
| **Tạo mới** | `desktop-app/Kazak.Desktop/Views/Controls/GameReviewPanel.axaml` (+ `.axaml.cs`) | Drawer/panel tổng kết ván đấu thụ động: thanh Accuracy %, lưới 6 chip đếm phân loại, tên khai cuộc của ván, và danh sách tối đa 5 khoảnh khắc đáng chú ý (Blunder/Mistake/Brilliant). |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/ViewModels/MainWindowViewModel.cs` | Thêm `IsReviewPanelOpen`, `ReviewScope` (`current` / `last`), `CurrentReview`, `LastReview`, command chuyển tab & copy FEN, cập nhật review khi có phân tích mới hoặc khi mở drawer. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Views/MainWindow.axaml` & `App.axaml` | Thêm nút pill "Tổng kết / Review" trên thanh header, gắn `<controls:GameReviewPanel />` ở cuối dashboard, bổ sung brush màu phân loại (`GoodBrush`, `InaccuracyBrush`, `MistakeBrush`, `BlunderBrush`) cho cả Light & Dark theme. |
| **Tạo mới** | `tests/BrainBackend.Tests/GameReviewServiceTests.cs` | Unit & integration test công thức Win%/Accuracy, khử trùng lặp FEN, chuyển giao `current → last` khi gọi `/api/analyze/reset`, và endpoint `/api/review/*`. |
| **Chỉnh sửa** | `tests/Kazak.Desktop.Tests/KazakApiClientTests.cs` & `MainWindowViewModelTests.cs` | Test gọi API `/api/review/*`, chuyển đổi tab Ván hiện tại / Ván trước, trạng thái rỗng. |

#### 2. Hợp đồng API / DTO / SignalR

- **Endpoints mới**:
  - `GET /api/review/current` → `200 OK` với `GameReviewSummary` (trả summary rỗng `userMovesCount: 0` nếu chưa có nước nào).
  - `GET /api/review/last` → `200 OK` với `GameReviewSummary` của ván vừa chốt trước lần reset gần nhất, hoặc `204 No Content` nếu chưa có ván trước.
  - `POST /api/review/reset` → xóa dữ liệu ván hiện tại đang ghi nhận (không ảnh hưởng `last` nếu chỉ muốn reset bộ đếm review).
- **SignalR Event mới trên `/chessHub`**:
  - `ReceiveReviewSummary(GameReviewSummary summary)` — phát nhẹ sau khi ghi nhận nước đi mới hoặc sau khi chốt ván đấu.
- **DTO `GameReviewSummary`**:
  ```json
  {
    "gameId": "20261222-171043-a1b2",
    "startedAtUtc": "2026-12-22T17:10:43Z",
    "endedAtUtc": null,
    "isCompleted": false,
    "opening": {
      "eco": "C50",
      "name": "Italian Game",
      "isBookPosition": false,
      "matchedPly": 5
    },
    "totalPositionsRecorded": 24,
    "userMovesCount": 12,
    "userAccuracyPercent": 86.4,
    "averageCentipawnLoss": 31.5,
    "counts": {
      "brilliant": 1,
      "best": 5,
      "good": 3,
      "inaccuracy": 2,
      "mistake": 1,
      "blunder": 0
    },
    "keyMoments": [
      {
        "moveIndex": 9,
        "fen": "...",
        "evalAfterCp": -190,
        "deltaCp": -185,
        "classification": "Mistake",
        "suggestedMove": "e1g1",
        "suggestedSan": "O-O"
      }
    ]
  }
  ```
- **Công thức tính Accuracy & Khử nhiễu (Passive & Deterministic)**:
  - Chuyển đổi điểm từ góc nhìn người chơi sang xác suất thắng:
    $$\text{Win\%}(cp) = 50 + 50 \cdot \left(\frac{2}{1 + e^{-0.00368208 \cdot \text{clamp}(cp, -1000, 1000)}} - 1\right)$$
  - Độ chính xác từng nước đi (khi `winDrop = max(0, winBefore - winAfter)`):
    $$\text{MoveAccuracy} = \text{clamp}\left(103.1668 \cdot e^{-0.04354 \cdot \text{winDrop}} - 3.1669,\ 0,\ 100\right)$$
  - Điểm `userAccuracyPercent` là trung bình cộng các nước đi của người chơi (làm tròn 1 chữ số thập phân); `averageCentipawnLoss` là trung bình `max(0, -deltaCp)` (giới hạn mỗi nước tối đa `1000 cp` để các nước mate không làm nổ trung bình).
  - **Phân loại nước cho Review**:
    - Nếu thế cờ trước đó có `BrilliantMove` và thế cờ sau xác nhận người chơi đi nước mạnh tương đương (`delta >= -15`) → `Brilliant` (không cộng nhầm mọi `delta > 0` từ nhiễu độ sâu thành Brilliant).
    - `delta >= -10`: `Best`; `-50 <= delta < -10`: `Good`; `-150 <= delta < -50`: `Inaccuracy`; `-300 <= delta < -150`: `Mistake`; `delta < -300`: `Blunder`.
  - **Khử trùng lặp**: bỏ qua nếu `NormalizePositionKey(fen)` trùng với vị trí vừa ghi nhận liền trước (người dùng đổi setting hoặc poll lại cùng thế cờ không làm tăng số nước đi).

#### 3. Chi tiết UI/UX (Light/Dark + VI/EN)
- Nút pill `Tổng kết / Review` đặt trên Header của `MainWindow.axaml` (cạnh nút `Cửa sổ nhỏ`), có trạng thái `.active` khi đang mở.
- Khi mở, `GameReviewPanel` hiển thị dạng card/drawer gọn gàng:
  - Thanh chuyển 2 tab: `Ván hiện tại / Current Game` và `Ván trước / Last Game` (chỉ bật tab Ván trước khi có dữ liệu).
  - Hàng tổng quan: Điểm `Accuracy` nổi bật (`86.4%`), `ACPL`, tổng số nước đã ghi nhận, và tên khai cuộc của ván.
  - Lưới 2×3 chip phân loại màu chuẩn, đủ tương phản cho cả nền Sáng và nền Tối (`Brilliant #A855F7`, `Best #22C55E`, `Good #84CC16`, `Inaccuracy #EAB308`, `Mistake #F97316`, `Blunder #EF4444`).
  - Mục `Khoảnh khắc nổi bật / Key Moments`: liệt kê tối đa 5 nước Blunder / Mistake / Brilliant kèm nước gợi ý tốt hơn (SAN + UCI) và nút copy FEN để người chơi tự mở bàn cờ phân tích lại.

#### 4. Kế hoạch kiểm thử tự động & Definition of Done
- **Unit tests (`GameReviewServiceTests.cs`)**:
  - Kiểm chứng hàm `ComputeWinPercent` & `ComputeMoveAccuracy` (mất `0 cp` → ~`100%`, mất lớn → giảm đơn điệu về `0%`, điểm mate `±30000` không tràn NaN/Infinity).
  - Ghi nhận chuỗi 10 thế cờ giả lập (có lặp FEN) → đếm đúng số nước, không đếm trùng, phân loại chính xác 6 nhóm.
  - Gọi `ArchiveAndStartNewGame()` (qua `POST /api/analyze/reset`) → ván cũ chuyển sang `GET /api/review/last` với `isCompleted: true`, còn `GET /api/review/current` sạch sẵn sàng cho ván mới.
- **Desktop tests**:
  - `KazakApiClientTests` kiểm tra parse `200 OK` và xử lý `204 No Content` từ `/api/review/last`.
  - `MainWindowViewModelTests` kiểm tra bật/tắt panel, chuyển tab, và cập nhật số đếm.
- **Definition of Done**: Người dùng chơi xong một ván (hoặc đang giữa ván) có thể mở drawer Tổng kết trong Desktop App để xem Accuracy %, số lượng Brilliant/Best/Good/Inaccuracy/Mistake/Blunder và Key Moments trên cả Light/Dark theme và VI/EN; không ảnh hưởng độ trễ phân tích thời gian thực.

---

### Chiến Lược Phân Nhánh Song Song Cho `v1.2.0` (Parallelizable Swarm Slices — Zero File Collisions)

Để nhiều developer hoặc swarm agent triển khai `v1.2.0` đồng thời mà **không chỉnh sửa đè cùng một file**, chia tiến độ thành **3 pha rõ ràng**:

#### Pha 0 — Shared Contracts *(1 agent/PR nhỏ, merge trước — ~15 phút)*
Chốt trước các file hợp đồng dùng chung để toàn bộ nhánh song song compile độc lập:
- `brain-backend/Models/EngineOptions.cs` (mới)
- `brain-backend/Models/OpeningInfo.cs` (mới)
- `brain-backend/Models/GameReviewModels.cs` (mới)
- `brain-backend/Models/KazakSettings.cs` (thêm `EngineHashMb`, `EnginePreset`)
- `brain-backend/Models/AnalysisResult.cs` (thêm `Opening`)
- `brain-backend/Services/IStockfishService.cs` (thêm `ApplyOptionsAsync`, `GetActiveOptions`)
- `brain-backend/Services/IOpeningBookService.cs` (mới)
- `desktop-app/Kazak.Desktop/Models/KazakSettings.cs` (đồng bộ tên `Engine*`)
- `desktop-app/Kazak.Desktop/Models/AnalysisModels.cs` (thêm `OpeningInfo` & `EngineCapabilities`)
- `desktop-app/Kazak.Desktop/Models/GameReviewModels.cs` (mới)

#### Pha 1 — 5 Nhánh Song Song Độc Lập *(0 giao cắt file)*

| Slice | Tên vai trò | File sở hữu độc quyền | Không được chạm |
| :--- | :--- | :--- | :--- |
| **Slice 1A** | `engine-backend` | `brain-backend/Services/StockfishService.cs`, `brain-backend/Controllers/SettingsController.cs`, `tests/BrainBackend.Tests/EngineSettingsTests.cs`, `tests/BrainBackend.Tests/SettingsTests.cs` | `AnalysisController.cs`, `Program.cs`, Desktop, Extension |
| **Slice 1B** | `opening-backend` | `brain-backend/Data/eco-openings.tsv`, `brain-backend/Services/OpeningBookService.cs`, `brain-backend/brain-backend.csproj`, `tests/BrainBackend.Tests/OpeningBookTests.cs` | `StockfishService.cs`, `AnalysisController.cs`, `Program.cs` |
| **Slice 1C** | `review-backend` | `brain-backend/Services/GameReviewService.cs`, `brain-backend/Services/EvaluationService.cs`, `brain-backend/Controllers/ReviewController.cs`, `brain-backend/Hubs/ChessHub.cs`, `tests/BrainBackend.Tests/GameReviewServiceTests.cs`, `tests/BrainBackend.Tests/EvaluationServiceTests.cs` | `StockfishService.cs`, `AnalysisController.cs`, `Program.cs` |
| **Slice 1D** | `extension-ui` | `chrome-extension/kazak-settings.js`, `chrome-extension/content.js`, `chrome-extension/popup.html`, `chrome-extension/popup.js`, `chrome-extension/background.js` | Toàn bộ `.cs` / `.axaml` |
| **Slice 1E** | `desktop-controls` | `desktop-app/Kazak.Desktop/Views/Controls/EngineSettingsCard.axaml(.cs)`, `desktop-app/Kazak.Desktop/Views/Controls/GameReviewPanel.axaml(.cs)`, `desktop-app/Kazak.Desktop/Services/IKazakApiClient.cs`, `desktop-app/Kazak.Desktop/Services/KazakApiClient.cs`, `tests/Kazak.Desktop.Tests/KazakApiClientTests.cs` | `MainWindow.axaml`, `MainWindowViewModel.cs`, `LocalizationService.cs` |

#### Pha 2 — Integration Wiring & Full Verification *(1 integrator sau khi Pha 1 xong)*
Nối các thành phần đã hoàn thiện vào các file đầu mối trung tâm:
- Backend wiring: `brain-backend/Program.cs`, `brain-backend/Services/AnalysisStateService.cs`, `brain-backend/Controllers/AnalysisController.cs`, `tests/BrainBackend.Tests/AnalysisControllerTests.cs`.
- Desktop wiring: `desktop-app/Kazak.Desktop/App.axaml`, `desktop-app/Kazak.Desktop/Services/LocalizationService.cs`, `desktop-app/Kazak.Desktop/ViewModels/MainWindowViewModel.cs`, `desktop-app/Kazak.Desktop/Views/MainWindow.axaml`, `desktop-app/Kazak.Desktop/Views/MiniHintWindow.axaml`, `tests/Kazak.Desktop.Tests/MainWindowViewModelTests.cs`, `tests/Kazak.Desktop.Tests/LocalizationTests.cs`.
- Chạy full build + test + `node --check` + smoke test end-to-end trên cổng `5101+`.

---

## 3. `v1.3.0` — Distribution & Cross-Platform Packaging

> **Lưu ý kiến trúc quan trọng phát hiện từ codebase hiện tại**:
> - `desktop-app/Kazak.Desktop/Services/BackendProcessManager.cs` hiện tìm `brain-backend/brain-backend.csproj` từ `RepoRoot` (tìm qua `kazak.sln` trong `RepoLocator.cs`) rồi chạy `dotnet run --project ...`.
> - Trong gói **GitHub Release zip** cho người dùng cuối (không chứa source `.csproj` hay `kazak.sln`), `BackendProcessManager` **bắt buộc** hỗ trợ chế độ **packaged binary** (tìm và khởi chạy trực tiếp `BrainBackend.exe` / `BrainBackend` nằm cùng thư mục hoặc thư mục con `backend/`), nếu không có mới fallback sang chế độ dev repo (`dotnet run`).

---

### Tính năng 3.1 — GitHub Releases Packaging (Tự Động Đóng Gói Phát Hành)

#### 1. Danh sách file cần tạo / chỉnh sửa

| Thao tác | Đường dẫn file thực tế | Mục đích |
| :--- | :--- | :--- |
| **Tạo mới** | `.github/workflows/release.yml` | Workflow tự động chạy khi push tag `v*` (và hỗ trợ `workflow_dispatch` để dry-run kiểm tra artifact mà không publish). |
| **Tạo mới** | `scripts/package_windows_release.ps1` | Script PowerShell (UTF-8 BOM + CRLF) chạy `dotnet publish` cho `BrainBackend` & `Kazak.Desktop` (`win-x64`), sao chép launcher/extension/docs, tạo `kazak-<tag>-win-x64.zip` và `kazak-<tag>-chrome-extension.zip` + `SHA256SUMS.txt`. |
| **Tạo mới** | `scripts/package_extension.sh` | Script Bash 3.2+ (LF) đóng gói sạch `chrome-extension/` thành `kazak-<tag>-chrome-extension.zip`, xác thực `manifest.json` và chạy `node --check`. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Services/RepoLocator.cs` | Mở rộng `ResolveRepoRoot` / `AppStartupOptions` để nhận diện thư mục packaged release (nhận diện khi tồn tại `backend/BrainBackend(.exe)` hoặc `BrainBackend(.exe)` cạnh executable, ngay cả khi không có `kazak.sln`). |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Services/BackendProcessManager.cs` | Hỗ trợ khởi chạy trực tiếp packaged `BrainBackend.exe` / `BrainBackend` (với `--urls`), ưu tiên packaged binary trước khi fallback sang `dotnet run --project brain-backend/brain-backend.csproj`; vẫn ghi/xóa `.backend.pid` an toàn. |
| **Chỉnh sửa** | `brain-backend/Services/StockfishService.cs` | Đảm bảo `ResolveEnginePath` tìm được `Engine/stockfish(.exe)` khi `BrainBackend` chạy trong thư mục con `backend/` của gói zip. |
| **Chỉnh sửa** | `START_HERE.bat` | Nhận diện môi trường packaged release (nếu có `Kazak.Desktop.exe` / `backend\BrainBackend.exe` sẵn ngay cạnh thì chạy thẳng, không yêu cầu `.NET SDK` hay `dotnet build`). |
| **Tạo mới** | `THIRD_PARTY_LICENSES.md` | Ghi rõ giấy phép MIT của `kazak` và hướng dẫn/thông báo giấy phép GPLv3 cho Stockfish 17 (đảm bảo tuân thủ bản quyền tuyệt đối). |
| **Chỉnh sửa** | `tests/Kazak.Desktop.Tests/BackendProcessManagerTests.cs` & `RepoLocatorTests.cs` | Thêm unit test cho chế độ packaged release (`BuildStartInfo` chạy binary trực tiếp khi có `backend/BrainBackend(.exe)`). |

#### 2. Hợp đồng Artifact & Workflow (`.github/workflows/release.yml`)

- **Trigger**:
  - `on.push.tags: ['v*.*.*']`
  - `on.workflow_dispatch` (tham số `version_override`, `draft: true`).
- **Job 1 (`verify-gates`)**:
  - Chạy lại toàn bộ cổng chất lượng (build/test Release, `node --check`, kiểm tra BOM/CRLF/LF/AST/blanket-kill) + đối chiếu version trong `chrome-extension/manifest.json` khớp với tag `vX.Y.Z` (bỏ tiền tố `v`).
- **Job 2 (`package-windows` trên `windows-latest`)**:
  - `dotnet publish brain-backend/brain-backend.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false` → đặt vào `dist/win-x64/backend/`.
  - `dotnet publish desktop-app/Kazak.Desktop/Kazak.Desktop.csproj -c Release -r win-x64 --self-contained true` → đặt vào `dist/win-x64/`.
  - **Chiến lược Stockfish & Bản quyền (MIT vs GPLv3)**:
    - *Phương án khuyến nghị (sạch bản quyền & nhẹ dung lượng)*: Không nhúng binary Stockfish vào gói MIT mặc định; đóng gói kèm script `setup_windows.ps1` (hoặc một bước khởi tạo đầu tiên trong `START_HERE.bat` tự gọi downloader Stockfish 17 có kiểm tra AVX2 + UCI smoke test).
    - *Hoặc nếu chọn bundle ready-to-run 100% offline*: Đóng gói binary Stockfish 17 vào `backend/Engine/stockfish.exe` **bắt buộc kèm** `THIRD_PARTY_LICENSES/Stockfish-GPL-3.0.txt` và đường dẫn mã nguồn chính thức `https://github.com/official-stockfish/Stockfish/tree/sf_17` trong gói zip và release notes.
  - Cấu trúc gói `kazak-vX.Y.Z-win-x64.zip`:
    ```text
    kazak-vX.Y.Z-win-x64/
    ├── Kazak.Desktop.exe (+ runtime files)
    ├── START_HERE.bat
    ├── STOP_HERE.bat
    ├── setup_windows.ps1
    ├── .env.example
    ├── README.md
    ├── LICENSE
    ├── THIRD_PARTY_LICENSES.md
    ├── backend/
    │   ├── BrainBackend.exe (+ runtime files)
    │   └── Engine/           (trống hoặc kèm stockfish.exe + GPLv3 notice)
    └── chrome-extension/
        ├── manifest.json
        ├── background.js / content.js / kazak-settings.js / popup.html / popup.js
        └── icons/
    ```
  - Chạy smoke test sau khi giải nén zip vào thư mục tạm: khởi chạy `backend/BrainBackend.exe --urls http://localhost:5120`, kiểm tra `GET /api/analyze/status` trả `200`, rồi dừng sạch theo PID.
- **Job 3 (`package-extension` trên `ubuntu-latest`)**:
  - Xuất `kazak-vX.Y.Z-chrome-extension.zip` chỉ chứa các file cần thiết để nạp trực tiếp vào Chrome (`manifest.json`, `*.js`, `popup.html`, `icons/*`).
- **Job 4 (`publish-release`)**:
  - Tổng hợp toàn bộ file nén, tạo `SHA256SUMS.txt` (`sha256sum kazak-* > SHA256SUMS.txt`).
  - Dùng `softprops/action-gh-release@v2` tạo GitHub Release, tự trích nội dung mục `[X.Y.Z]` từ `CHANGELOG.md` làm release notes, đính kèm tất cả `.zip` và `SHA256SUMS.txt`.

#### 3. Kiểm thử & Definition of Done (3.1)
- `workflow_dispatch` chạy thử (dry-run) thành công, xuất đủ artifact trên Actions.
- Giải nén `kazak-vX.Y.Z-win-x64.zip` trên máy Windows sạch không cài `.NET SDK` → chạy `START_HERE.bat --app` mở được `Kazak.Desktop.exe` và backend tự khởi chạy bình thường.
- Giải nén `kazak-vX.Y.Z-chrome-extension.zip` → nạp `Load unpacked` trên Chrome không lỗi manifest/icon.
- Kiểm chứng `sha256sum -c SHA256SUMS.txt` khớp 100%.

---

### Tính năng 3.2 — Cross-Platform Desktop Packaging (Linux & macOS)

#### 1. Danh sách file cần tạo / chỉnh sửa

| Thao tác | Đường dẫn file thực tế | Mục đích |
| :--- | :--- | :--- |
| **Chỉnh sửa** | `START_HERE.sh` | Thêm tùy chọn khởi chạy Avalonia Desktop (`--app`, `--lite`, `--non-interactive`), **giữ `--lite` (terminal mode) làm mặc định**; hỗ trợ menu chọn tương tác trên TTY có GUI và lưu lựa chọn vào `.kazak-launcher`; vẫn tuân thủ Bash 3.2+ và LF. |
| **Chỉnh sửa** | `STOP_HERE.sh` | Hỗ trợ dừng an toàn thêm `Kazak.Desktop` theo PID trong `.kazak.pids` hoặc scoped fallback theo `$SCRIPT_DIR/desktop-app/Kazak.Desktop` (tuyệt đối không blanket `pkill dotnet`). |
| **Chỉnh sửa** | `setup_linux.sh` | Thêm cờ `--with-desktop` (hoặc tự động build `desktop-app/Kazak.Desktop/Kazak.Desktop.csproj` khi phát hiện môi trường GUI và bỏ qua nhẹ nhàng nếu đang chạy trên server headless, không làm hỏng luồng Lite). |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Kazak.Desktop.csproj` | Đảm bảo `<ApplicationIcon>` chỉ áp dụng có điều kiện cho Windows hoặc tương thích build đa nền tảng, và nhúng PNG logo dạng `<AvaloniaResource>` để `WindowIcon` hiển thị sắc nét trên Linux (X11/Wayland) và macOS. |
| **Chỉnh sửa** | `desktop-app/Kazak.Desktop/Views/MainWindow.axaml` & `MiniHintWindow.axaml` | Kiểm tra khả năng hiển thị cross-platform (font fallback `Inter, Segoe UI, SF Pro Text, Ubuntu, sans-serif`, `Topmost` / `SystemDecorations` trên Linux/macOS không gây crash). |
| **Chỉnh sửa** | `.github/workflows/ci.yml` | Mở rộng matrix `dotnet-build-test` thêm `macos-latest` (`[ubuntu-latest, windows-latest, macos-latest]`), thêm bước kiểm thử CLI argument parsing của `START_HERE.sh --help` / dry-run và kiểm tra Avalonia resource compile đa nền tảng. |
| **Chỉnh sửa** | `.github/workflows/release.yml` | Tùy chọn đóng gói thêm `kazak-vX.Y.Z-linux-x64.tar.gz` và `kazak-vX.Y.Z-osx-arm64.tar.gz` (kèm `START_HERE.sh`, `STOP_HERE.sh`, `setup_linux.sh`). |
| **Chỉnh sửa** | `tests/Kazak.Desktop.Tests/BackendProcessManagerTests.cs` | Kiểm tra `ResolveDotnetExecutable` và `BuildStartInfo` trên cả đường dẫn POSIX (`/`) và Windows (`\`), bao gồm tìm `.dotnet/dotnet` và packaged `backend/BrainBackend`. |

#### 2. Hợp đồng CLI & Hành Vi Của `START_HERE.sh` (Bash 3.2+ Compatible)

- **Cờ hỗ trợ**:
  - `./START_HERE.sh` (không cờ):
    - Nếu không có TTY, hoặc `CI=true`, hoặc môi trường headless (Linux không có `$DISPLAY` lẫn `$WAYLAND_DISPLAY`) → **chạy thẳng Lite mode**.
    - Nếu có TTY + có GUI → hiển thị menu chọn nhanh tương tự `START_HERE.bat` (`[1] Lite (mặc định)` / `[2] App (Avalonia Desktop)`), đọc giá trị cũ từ `.kazak-launcher` (mặc định `1`), tự chọn sau 8 giây hoặc theo Enter.
  - `./START_HERE.sh --lite` → luôn chạy Lite mode (terminal backend).
  - `./START_HERE.sh --app` → kiểm tra môi trường GUI; nếu headless thì in cảnh báo rõ ràng và thoát mã lỗi khác 0 (hoặc fallback sang `--lite` nếu kèm `--fallback-lite`); nếu có GUI thì build nếu cần và chạy `Kazak.Desktop --repo-root "$SCRIPT_DIR"` (ghi PID vào `.kazak.pids`).
  - `./START_HERE.sh --non-interactive` → không hỏi menu, mặc định chạy `lite` trừ khi có `--app`.
- **Ràng buộc Bash 3.2+ (macOS stock `/bin/bash`)**:
  - Không dùng mảng kết hợp (`declare -A`), không dùng `${var,,}`, không dùng `readarray`/`mapfile`, dùng `case` + `tr` + `read -r -t 8` có fallback an toàn.

#### 3. Chi tiết UI/UX & Icon Đa Nền Tảng
- **Windows**: dùng `.ico` cho executable taskbar + `AvaloniaResource` PNG cho `WindowIcon`.
- **Linux**: dùng `AvaloniaResource` PNG cho `WindowIcon` (tùy chọn tạo file mẫu `.desktop` trong docs/package cho người dùng muốn ghim launcher).
- **macOS**: dùng `AvaloniaResource` PNG cho `WindowIcon`; lưu ý rõ trong `README.md` về lệnh `xattr -dr com.apple.quarantine` nếu tải zip không ký notarization Apple Developer ID.
- Kiểm tra Light/Dark theme và font tiếng Việt có dấu (Inter font đi kèm `Avalonia.Fonts.Inter` đã hỗ trợ đầy đủ tiếng Việt trên cả 3 hệ điều hành).

#### 4. Kế hoạch kiểm thử tự động & Definition of Done (3.2)
- **CI Matrix**: `dotnet build kazak.sln -c Release` & `dotnet test kazak.sln -c Release` xanh 100% trên cả 3 runner: `windows-latest`, `ubuntu-latest`, `macos-latest`.
- **Script lint & behavior tests**:
  - `bash -n START_HERE.sh STOP_HERE.sh setup_linux.sh scripts/*.sh` pass; 0 ký tự `\r` trong toàn bộ `*.sh`; 0 lệnh blanket kill.
  - Test trên Ubuntu CI headless: `./START_HERE.sh --non-interactive` chọn đúng `lite`, không crash khi thiếu `DISPLAY`.
- **Definition of Done**: Người dùng Linux/macOS mặc định vẫn giữ trải nghiệm Lite terminal mượt mà, đồng thời có thể chạy `./START_HERE.sh --app` để dùng đầy đủ giao diện Avalonia Desktop (với logo đỏ, VI/EN, Light/Dark, Engine Settings, ECO, Game Review).

---

### Chiến Lược Phân Nhánh Song Song Cho `v1.3.0`

| Slice | Tên vai trò | File sở hữu độc quyền |
| :--- | :--- | :--- |
| **Slice 3A** | `packaged-runtime` | `desktop-app/Kazak.Desktop/Services/RepoLocator.cs`, `desktop-app/Kazak.Desktop/Services/BackendProcessManager.cs`, `brain-backend/Services/StockfishService.cs`, `tests/Kazak.Desktop.Tests/BackendProcessManagerTests.cs`, `tests/Kazak.Desktop.Tests/RepoLocatorTests.cs` |
| **Slice 3B** | `unix-launcher` | `START_HERE.sh`, `STOP_HERE.sh`, `setup_linux.sh` |
| **Slice 3C** | `release-pipeline` | `.github/workflows/release.yml`, `.github/workflows/ci.yml`, `scripts/package_windows_release.ps1`, `scripts/package_extension.sh`, `THIRD_PARTY_LICENSES.md` |
| **Slice 3D** | `win-launcher-icon` | `START_HERE.bat`, `desktop-app/Kazak.Desktop/Kazak.Desktop.csproj`, kiểm tra font/icon đa nền tảng trong `MainWindow.axaml` / `MiniHintWindow.axaml` |

---

## 4. `v1.4.0+` — Strategic Backlog (Các Tính Năng Chiến Lược Tiếp Theo)

Mọi hạng mục trong backlog đều giữ vững ranh giới **thuần phân tích & hiển thị trực quan thụ động**:

| # | Tính năng | Mô tả & Giá trị người dùng | Điểm tích hợp chính trong codebase | Độ phức tạp | Phụ thuộc |
| :-: | :--- | :--- | :--- | :---: | :--- |
| **1** | **Threat Arrow Toggle** *(Mũi tên đe dọa)* | Thêm toggle `ShowThreatArrow` để vẽ mũi tên màu đỏ/cam nhạt chỉ nước đe dọa mạnh nhất của đối thủ nếu đến lượt họ đi tiếp (chạy phân tích nhanh với lượt đảo trong FEN). | `KazakSettings.cs`, `AnalysisController.cs`, `AnalysisResult.cs` (`ThreatMove`), `chrome-extension/kazak-settings.js` & `content.js`, `MainWindow.axaml`. | Trung bình | `v1.2.0` |
| **2** | **PGN Export of Analyzed Game** *(Xuất PGN kèm bình luận)* | Xuất ván đấu vừa ghi nhận từ `GameReviewService` thành file `.pgn` chuẩn kèm tag `[ECO]`, `[Opening]`, bình luận `{[%eval +0.45]}` và ký hiệu NAG (`$1`, `$2`, `$3`, `$4`, `$6`) để lưu trữ hoặc mở lại trên phần mềm nghiên cứu cờ. | `brain-backend/Services/GameReviewService.cs`, `Controllers/ReviewController.cs` (`GET /api/review/{scope}/pgn`), `GameReviewPanel.axaml` (nút Export PGN / Copy PGN). | Trung bình | `v1.2.0` (2.2 + 2.3) |
| **3** | **Arrow Style & Opacity Presets** *(Tùy biến mũi tên)* | Cho phép chọn preset bảng màu mũi tên (`Classic Green`, `High Contrast`, `Colorblind-Safe Blue/Orange`), độ dày nét và độ trong suốt (`0.4`–`1.0`) ngay trên Desktop App, đồng bộ xuống Extension. | `KazakSettings.cs` (`ArrowTheme`, `ArrowOpacity`), `chrome-extension/kazak-settings.js` (`ARROW_PRESETS`), `content.js`, `MainWindow.axaml`. | Thấp | `v1.2.0` |
| **4** | **Bilingual Opening Names (VI/EN)** *(Tên khai cuộc song ngữ)* | Ánh xạ tên tiếng Việt tự nhiên cho ~150 khai cuộc phổ biến nhất (ví dụ: *Khai cuộc Ý*, *Phòng thủ Sicilia*, *Gambit Hậu*, *Phòng thủ Pháp*) kèm tên gốc quốc tế khi ngôn ngữ App là `vi`. | `brain-backend/Data/eco-vi-map.json` hoặc bảng ánh xạ phía `Kazak.Desktop/Services/OpeningLocalizer.cs`, `LocalizationService.cs`. | Thấp | `v1.2.0` (2.2) |
| **5** | **SignalR Push Client trong Desktop App** | Bổ sung `Microsoft.AspNetCore.SignalR.Client` vào `Kazak.Desktop` để nhận `ReceiveAnalysis`, `ReceiveSettings`, `ReceiveReviewSummary` theo thời gian thực (<50ms) thay vì chỉ poll REST mỗi `750ms`; giữ REST polling làm fallback tự động khi mất WebSocket. | `Kazak.Desktop.csproj`, `Services/KazakHubClient.cs` (mới), `ViewModels/MainWindowViewModel.cs`. | Trung bình | `v1.2.0` |
| **6** | **Configurable Backend Port trong Extension** | Cho phép cấu hình URL/port backend cục bộ (mặc định `http://localhost:5000`) trong `chrome.storage.local` cho người dùng bị trùng cổng `5000` (ví dụ AirPlay Receiver trên macOS). | `chrome-extension/background.js`, `chrome-extension/popup.html`, `popup.js`, `manifest.json` (`optional_host_permissions`). | Thấp–TB | `v1.3.0` |

---

## 5. Checklist Cắt Phiên Bản Chuẩn (Release Hygiene Checklist)

Áp dụng cho mọi đợt phát hành (`v1.1.1`, `v1.2.0`, `v1.3.0`, ...):

1. **Đồng bộ số phiên bản**:
   - `brain-backend/Program.cs` (`version = "1.x.y"`)
   - `desktop-app/Kazak.Desktop/Views/MainWindow.axaml` (badge version)
   - `chrome-extension/manifest.json` (`"version": "1.x.y"`)
   - `chrome-extension/popup.html` (footer version)
   - `CHANGELOG.md` & `ROADMAP.md`
2. **Xác minh bắt buộc (cục bộ & CI)**:
   - `dotnet build kazak.sln -c Release` → **0 warnings, 0 errors**.
   - `dotnet test kazak.sln -c Release` → **100% tests pass**.
   - `node --check` trên tất cả `chrome-extension/*.js` → **exit code 0**.
   - Kiểm tra PowerShell AST + UTF-8 BOM + CRLF cho `*.ps1`, `bash -n` + LF cho `*.sh`, CRLF cho `*.bat`.
   - Kiểm tra không có bất kỳ logic auto-play / automated input hoặc blanket process kill nào.
3. **Smoke test trên cổng cách ly (`5101+`)**:
   - Khởi chạy backend trên cổng thử nghiệm (ví dụ `http://localhost:5105`), kiểm tra `/api/analyze/status`, `/api/settings`, `/api/analyze`, `/api/review/current`, sau đó dừng đúng PID đã tạo.
4. **Phát hành (chỉ khi người dùng yêu cầu push/tag)**:
   - Commit sạch, gắn tag `vX.Y.Z`, và đẩy lên `origin` khi có chỉ đạo rõ ràng từ người dùng.
