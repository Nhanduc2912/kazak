# kazak Roadmap & Project Plan

Central tracking document for `kazak` planning and development inside the `f:\kazak` workspace.

- **Repository**: `https://github.com/Nhanduc2912/kazak` (MIT License)
- **Current Release**: `v3.0.1` (`main` — Current Stable)
- **Download Page**: `https://nhanduc2912.github.io/kazak/`
- **Planning & QA Docs**:
  - Multi-version implementation plan: [`docs/NEXT_VERSIONS_PLAN.md`](docs/NEXT_VERSIONS_PLAN.md)
  - Full-stack 5-layer test plan: [`docs/TEST_PLAN.md`](docs/TEST_PLAN.md)
  - QA execution report: [`docs/TEST_REPORT_v1.1.1.md`](docs/TEST_REPORT_v1.1.1.md)

---

## Shipped Releases

### v1.0.0 — Clean-Slate Core & Zero-Prerequisite Setup
- Clean .NET 9 `brain-backend` + Manifest V3 `chrome-extension` architecture.
- Automated `.NET 9` local SDK bootstrap (`.dotnet/`) and Stockfish 17 download with non-AVX2 fallback.
- Cross-platform scripts (`setup_windows.ps1`, `setup_linux.sh`, `START_HERE.*`, `STOP_HERE.*`).
- MIT license, CI workflow, contributor docs, and automated backend test suite.

### v1.1.0 — Windows Desktop App (Avalonia) & Brilliant Move Mode
- New **Avalonia (.NET 9)** Windows desktop app (`desktop-app/Kazak.Desktop/`):
  - Debug log drawer toggle, move-arrow toggle, best-move-only toggle.
  - Compact hint mode + always-on-top `MiniHintWindow` and extension outside-board `#kazak-hint-box`.
  - Brilliant-move search mode (deeper MultiPV 5 + material-sacrifice SEE heuristic, `#a855f7` purple highlight).
  - Live eval bar, score, top-3 PV, Backend/Stockfish/Extension status badges, Start/Stop backend controls.
  - Light/Dark theme and Vietnamese/English UI (default `vi`).
- Persisted `GET/PUT /api/settings` with SignalR `ReceiveSettings` sync and `X-Kazak-Client: extension` detection.
- Interactive `START_HERE.bat` launcher menu (`1=Lite`, `2=App`, remembers last choice in `.kazak-launcher`, supports `--lite`/`--app`/`--non-interactive`).
- Removed legacy Electron `overlay-ui/` while keeping `vision-module/` optional.
- Test suite expanded to **205 tests** (`BrainBackend.Tests`: 156, `Kazak.Desktop.Tests`: 49).

### v1.1.1 — Brand Identity Polish & Full-Stack QA
- Designed and integrated bespoke red geometric brand mark (`assets/logo/`, zero chess pieces, zero letters) across `Kazak.Desktop`, `chrome-extension`, and `README.md`.
- Executed 51/51 full-stack 5-layer QA checks ([`docs/TEST_PLAN.md`](docs/TEST_PLAN.md) / [`docs/TEST_REPORT_v1.1.1.md`](docs/TEST_REPORT_v1.1.1.md)) and fixed all 4 discovered polish defects (Desktop/Backend `KazakSettings` DTO alignment, legacy `♟` extension badge cleanup, settings polling refresh during `204`, and nullable `_lastScore` baseline in `AnalysisStateService`).

### v1.2.0 — Engine Control, Opening Intelligence & Post-Game Review
- [x] **Stockfish Engine Settings UI**: Dynamic Threads, Hash MB, Depth, MoveTime, and Presets (`fast`/`balanced`/`deep`/`custom`) in `EngineSettingsCard`, persisted via `GET/PUT /api/settings`, broadcast via SignalR `ReceiveSettings`, applied live via UCI `setoption` in `StockfishService` (with safe hardware bounds & cache-key isolation), and surfaced read-only in Chrome Extension popup.
- [x] **Opening Book / ECO Name Display**: Embedded `eco-openings.tsv` (**1,101 verified ECO A00–E99 positions**) matched via 2-field position-only FEN key with sticky out-of-book tracking, displayed in Desktop App header, `MiniHintWindow` ECO pill/tooltip, Chrome Extension `#kazak-hint-box`, and popup.
- [x] **Post-Game Review Summary**: Passive in-session game tracker (`GameReviewService`) computing Win%/Accuracy%, ACPL, 6 classification counts, and top-5 `KeyMoments` via `/api/review/{current,last,reset}` + SignalR `ReceiveReviewSummary`, with toggleable `GameReviewPanel` drawer in Desktop App.

### v1.3.0 — Distribution & Cross-Platform Packaging
- [x] **GitHub Releases Packaging**: Automated `.github/workflows/release.yml` + `scripts/package_windows_release.ps1` + `scripts/package_extension.sh` producing Windows (`win-x64`), Chrome Extension, and Unix (`linux-x64`, `osx-arm64`) archives with `SHA256SUMS.txt` and `THIRD_PARTY_LICENSES.md`.
- [x] **Packaged-Binary Runtime Support**: `RepoLocator`, `BackendProcessManager`, `StockfishService`, and `START_HERE.{bat,sh}` seamlessly launch packaged binaries without requiring `.NET SDK`.
- [x] **Cross-Platform Desktop Packaging**: Optional Avalonia desktop launcher support (`--app`, `--fallback-lite`, TTY+GUI menu) in Bash 3.2+ `START_HERE.sh` (keeping Lite terminal mode as default), optional desktop build in `setup_linux.sh`, cross-platform icons/fonts in `Kazak.Desktop`, and 3-OS CI matrix (`ubuntu-latest`, `windows-latest`, `macos-latest`).
- Test suite expanded to **310 tests** (`BrainBackend.Tests`: 248, `Kazak.Desktop.Tests`: 62).

### v1.4.0 — Native Windows Installer & Zero-Script Onboarding
- [x] **Inno Setup 6 Per-User Installer (`installer/windows/kazak.iss`)**: Zero-UAC `kazak-Setup-v*-win-x64.exe` with pure C# first-run Stockfish 17 provisioning (`StockfishProvisionerService`), writable `%LOCALAPPDATA%\kazak\` data dir, and 1-click Chrome Extension onboarding.
- [x] **Official GitHub Pages Download Site (`site/index.html`)**: Bilingual VI/EN landing page dynamically linking latest release artifacts.

### v1.5.0 — 1-Click In-App Auto-Updater & Desktop UI Redesign
- [x] **In-App Auto-Updater (`Reset to update`)**: Corner button in `Kazak.Desktop` checking GitHub Releases, downloading `kazak-Setup-v*-win-x64.exe` into `%TEMP%` with PE/HTTPS verification, and running `/SILENT /CLOSEAPPLICATIONS` in-place while preserving `%LOCALAPPDATA%\kazak\` settings and Stockfish 17.
- [x] **Precision Chess Instrument UI Redesign (`ui-ux-pro-max`)**: Full 3-zone Avalonia App Shell redesign with vector SVG `PathIcon` iconography, smooth transitions, keyboard focus rings, hero evaluation gauge with equilibrium marker, unified segmented preset selector, and elevated Game Review KPI cards while preserving all existing features.

### v1.5.1 — Smart Update Button Visibility
- Auto-hide bottom-right `Reset to update` button until a newer GitHub Release is detected.

### v3.0.1 — Stockfish Restart Reliability & FEN Hardening *(Current Stable)*
- [x] **Non-Blocking Restart Loop & Lazy Recovery**: Fixed permanent `restarting: true` hang in `StockfishService` with bounded lock waits, force-kill recovery, guaranteed `finally` cleanup, `EnsureSearchStoppedAsync`, and `TryEnsureAlive()` recovery hooks across `AnalysisController` and `GamesController`.
- [x] **Strict FEN Validation & UCI Injection Guard**: Hardened `FenValidator.IsValidFen` against `\r\n\t` injection, extra tokens, non-moving king in check / adjacent kings, missing-rook castling rights, pawns on rank 1/8, ghost piece overflow, invalid en-passant squares, and signed counters.

### v3.0.0 — Monolithic Desktop Suite, Live Virtual Board, Unified Match Engine & Tactical Insights
- [x] **Antigravity-Style Monolithic Window Chrome**: Frameless `NoChrome` desktop shell with unified 42px `"kazak"` titlebar, drag/double-click maximize, readiness chip, `VI/EN` + `Light/Dark` toggles, and custom vector caption buttons.
- [x] **Expandable 2-Column Live Virtual Board & Mini Floating Board**: `980px` side-by-side Live Virtual Board companion (`Bàn cờ ảo`) with best-move/PV/brilliant/threat arrows, live ply playback scrubber (`|<`, `<`, `● Trực tiếp`, `>`, `>|`), 2-column 10-tier move feed, and expandable `236px` board inside `MiniHintWindow`.
- [x] **Clean-by-Default Web Board & `Alt+K` Instant Focus Hotkey**: Default `ShowArrows = false` keeps Chess.com/Lichess boards clean unless toggled ON or `Bullet 1'` is active during `"playing"`; `Alt+K` hides/restores web overlays instantly without mutating saved settings.
- [x] **Unified Live Match Engine (DOM SAN Figurine + VI/EN/Bot Lifecycle)**: `detectGamePhase` (`lobby` | `playing` | `ended`), `[data-figurine]` SAN reconstruction (`extractSanFromMoveNode`) with backend multi-ply Bot catch-up replay, bilingual VI/EN/Bot `normalizeGameResult`, incremental SQLite auto-save, and unified 2-player `Tổng kết`.
- [x] **5 Tactical & Performance Intelligence Upgrades**:
  1. **WDL % Win-Probability Bar & Material Imbalance** (`WdlInfo` + `MaterialBalanceInfo`).
  2. **Live Clocks & `<15s` Time-Trouble Turbo** (`parseClockSeconds` + non-destructive bullet-budget turbo).
  3. **Live Momentum Graph & Counter-Attack Alerts** (`EvalGraphControl` + `⚡ Cơ hội phản công` banner on opponent slips).
  4. **Contextual Review Board Navigation** (2 persistent tabs `Trực tiếp` & `Lịch sử ván đấu`, opening `Bàn cờ & Xem lại` on demand).
  5. **Player Performance Insights** (`GET /api/games/insights` + SignalR `ReceiveArchivedGameUpdate` strip in `Lịch sử ván đấu`).
- [x] **Seamless In-Place Auto-Update (`v1.5.x` / `v2.0.x` → `v3.0.0`)**: Preserved Inno Setup `AppId` and `%LOCALAPPDATA%\kazak\` user settings, SQLite `games.db`, and Stockfish 17 binaries across silent upgrades.

### v2.0.3 — Null-Safe `PlayerProfile.Username` & Extension HTTP 400 Root-Cause Fix
- [x] **Nullable `PlayerProfile.Username`**: Fixed ASP.NET Core `[ApiController]` HTTP 400 validation error when `gameMeta` has `username: null`, plus `content.js` `''` fallback and HTTP contract regression test (**625/625** automated checks).

### v2.0.2 — Chrome Extension FEN & Proxy Error Hardening
- [x] **King-Count DOM Guard (`hasValidKings`)**: Skips mid-drag/animation DOM frames missing either king before sending FENs to `/api/analyze`, preventing `HTTP error 400` noise.
- [x] **Resilient Proxy Retries**: Clean backoff on transient `503`/`networkError` and non-spam warning handling in `chrome-extension/content.js` (**624/624** automated checks).

### v2.0.1 — Smart Browser & Extension Setup Assistant
- [x] **Default Browser & Profile Picker**: Detects Windows default Chromium browser (`Chrome`, `Edge`, `Brave`, `Cốc Cốc`, `Vivaldi`, `Opera`), lists real browser profiles read-only from `Local State` alongside kazak's isolated auto-preloaded profile, and supports 1-click manual setup copying the selected browser's exact extensions URL.
- [x] **Live 5-Step Link Diagnostics Checklist**: Read-only check of `manifest.json` and profile `Preferences`/`Secure Preferences` highlighting missing Developer mode, missing extension install, outdated version, or waiting Chess.com/Lichess tab, with **Re-check** button (**622/622** automated checks).

### v2.0.0 — 3-Tab Analysis Suite, Bullet 1' Mode, SQLite Archive & 1-Click Chrome Launcher
- [x] **Bullet 1' Mode (`⚡ Cờ chớp 1'`)**: 18ms DOM observer + `MultiPV=1`, `80ms`, zero Hash flush, instant SVG redraw.
- [x] **1-Click Hybrid Chrome Extension Launcher**: `--load-extension` in isolated `%LOCALAPPDATA%\kazak\browser-profile` + optional Chrome Web Store `HKCU` Registry hook in `installer/windows/kazak.iss`.
- [x] **Stockfish Intelligence**: 5-tier strength presets (`Beginner ~1350`, `Club ~1800`, `Master ~2200`, `GM ~2600`, `Max Full Stockfish 17`) + `UCI_Elo`/`Skill Level` controls in Advanced.
- [x] **3-Tab App Shell + Virtual Board (Tab 2) & Virtualized SQLite Archive (Tab 3)**: Interactive 2D board, 10-tier destination badges (`!!`, `!`, `★`, `Book`, `?!`, `?`, `Miss`, `??`), Eval Graph click-to-jump, clickable White/Black player profile links (Chess.com/Lichess), Accuracy % & Estimated ELO, Game Summary Badges, Retry Mistake, What-If Sandbox, Batch Deep Review, PGN Import/Export (strictly NO coach prose, NO auto-play).
- [x] **SignalR Real-Time Push Client**: Live `ReceiveAnalysis`, `ReceiveSettings`, and `ReceiveReviewSummary` updates in Desktop App with REST polling fallback.
- [x] **277 Bilingual VI/EN Openings**: Vietnamese/English localization map layered on top of the 1,101-position ECO book.
- [x] **Arrow Themes, Threat Arrow & Configurable Backend Port**: Synced color palettes/opacity, opponent threat arrow, and user-configurable localhost port in Chrome Extension.
- [x] **Expanded Verification Suite**: **617 automated checks** (**593 .NET tests**: `BrainBackend.Tests` 309 + `Kazak.Desktop.Tests` 284; **24 JS Extension tests**).

---

## Immediate Next Actions

- [x] Remove leftover `overlay-ui` mentions in `.github/ISSUE_TEMPLATE/bug_report.md` and `.github/pull_request_template.md`.
- [x] Ship all `v1.5.0+` backlog items into `v2.0.0` (Threat Arrow, PGN Import/Export, Arrow Style & Opacity presets, Bilingual VI/EN openings, SignalR push client, Configurable backend port).
- [x] Ship `v3.0.0` flagship overhaul (Monolithic Antigravity chrome, 2-column Live Virtual Board + Mini Floating Board, Clean-by-default web board + `Alt+K`, Unified DOM SAN Figurine Match Engine, WDL % + Material, `<15s` Time-Trouble Turbo, Live Momentum + Counter-Attack alerts, Contextual Review Board, and Player Performance Insights).

---

## Strategic Backlog (`v3.1+`)

Future releases remain strictly passive and 100% local-first (zero external cloud APIs, zero coach prose, zero auto-play):

- **v3.1 — Personal Opening Repertoire & Mistake Drill Expansion**:
  - Passive opening deviation explorer cross-referencing live ECO transitions against your historical win-rate and accuracy by color in local `games.db`.
  - Multi-position puzzle drill queue generated locally from archived `Mistake` / `Miss` / `Blunder` key moments (building on `Retry Mistake` & `What-If Sandbox`).
  - Optional offline Syzygy 3–5 piece endgame tablebase probing when local `.rtbw`/`.rtbz` files are present.
- **v3.2 — Cross-Platform Desktop Packaging & Signed Store Onboarding**:
  - Native Linux (`AppImage` / `.deb`) and macOS Apple Silicon (`.dmg`) desktop bundles with platform-native frameless window chrome parity.
  - Official Chrome Web Store extension listing activating the per-user `HKCU` Registry onboarding hook in `installer/windows/kazak.iss` (`/DChromeWebStoreId`).
  - Multi-game PGN tournament archive import/export and customizable SQLite tag/folder filters.

---

## Out of Scope (Permanent)

- Auto-play, automatic move input, simulated clicks/keystrokes on Chess.com or Lichess, or anti-cheat evasion delays.
