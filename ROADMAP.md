# kazak Roadmap & Project Plan

Central tracking document for `kazak` planning and development inside the `f:\kazak` workspace.

- **Repository**: `https://github.com/Nhanduc2912/kazak` (MIT License)
- **Current Release**: `v1.1.0` (`main`)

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

---

## Immediate Next Actions

- [x] Remove leftover `overlay-ui` mentions in `.github/ISSUE_TEMPLATE/bug_report.md` and `.github/pull_request_template.md`.
- [ ] Create empty GitHub repository `Nhanduc2912/kazak` and push `main` + tags (`v1.0.0`, `v1.1.0`):
  ```powershell
  git push -u origin main --tags
  ```

---

## Planned / Backlog (`v1.2.0`+)

- [ ] **Opening Book / ECO Name Display**: Show opening name and ECO code in the desktop app & extension header.
- [ ] **Post-Game Review Summary**: Lightweight accuracy / mistake / blunder / brilliant recap per game.
- [ ] **GitHub Releases Packaging**: Automated release workflow publishing ready-to-run Windows zip artifacts.
- [ ] **Cross-Platform Desktop Packaging**: Optional Avalonia desktop launcher support for Linux and macOS (while keeping Lite terminal mode as default).
- [ ] **Stockfish Engine Settings UI**: Threads, Hash MB, and depth/movetime presets configurable directly from the desktop app.

---

## Out of Scope (Permanent)

- Auto-play, automatic move input, simulated clicks/keystrokes on Chess.com or Lichess, or anti-cheat evasion delays.
