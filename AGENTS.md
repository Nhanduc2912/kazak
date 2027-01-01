# kazak — Project Instructions & Agent Rules

This repository (`f:\kazak`) is the canonical workspace for **kazak** — an open-source (MIT), zero-prerequisite Stockfish chess analysis assistant with an Avalonia (.NET 9) Windows desktop app and Chrome extension.

All planning, architecture decisions, feature development, and testing for `kazak` live in this workspace. See [`ROADMAP.md`](./ROADMAP.md) for current release status and upcoming work.

## Repository Layout

- `brain-backend/` — ASP.NET Core (.NET 9) + SignalR analysis server (`Kazak.BrainBackend`) wrapping Stockfish 17 (`GET/PUT /api/settings`, `POST /api/analyze`, `GET /api/status`, SignalR hub).
- `desktop-app/Kazak.Desktop/` — Avalonia (.NET 9) Windows desktop app (live eval bar, top-3 PV, debug logs, move-arrow toggles, compact hint + always-on-top `MiniHintWindow`, brilliant-move mode `#a855f7`, Light/Dark theme, VI/EN i18n, backend process lifecycle).
- `chrome-extension/` — Manifest V3 Chrome extension for Chess.com and Lichess (`X-Kazak-Client: extension`, live settings sync, board arrows, outside-board compact hint `#kazak-hint-box`, purple brilliant highlight).
- `vision-module/` — Optional Python board-vision module (kept optional; core workflow does not depend on it).
- `tests/` — Unit & integration tests (`BrainBackend.Tests`, `Kazak.Desktop.Tests`).
- `scripts/` — Setup/bootstrap helper scripts.
- Root lifecycle scripts: `setup_windows.ps1`, `setup_linux.sh`, `START_HERE.bat`, `START_HERE.sh`, `STOP_HERE.bat`, `STOP_HERE.sh`.

## Hard Scope Boundaries

- **Never implement auto-play or automated board input**: Do not add automatic move execution, simulated mouse clicks/keystrokes on Chess.com or Lichess, or humanized/anti-cheat evasion delays. `kazak` is strictly an analysis and visual-hint assistant.
- **Version Release & Full-Sync Rule (`origin` → `https://github.com/Nhanduc2912/kazak.git`)**:
  - Whenever planning, bumping, or releasing ANY new version (`vX.Y.Z` — even the smallest patch/hotfix), ALWAYS complete all four release pillars together:
    1. **App, Extension & Installer versions**: `brain-backend/Program.cs`, `desktop-app/Kazak.Desktop/Kazak.Desktop.csproj`, `desktop-app/Kazak.Desktop/Views/MainWindow.axaml`, `desktop-app/Kazak.Desktop/Services/AppUpdaterService.cs` (`FallbackCurrentVersion`), `chrome-extension/manifest.json`, `chrome-extension/background.js`, `chrome-extension/popup.html`, `installer/windows/kazak.iss`, and `tests/extension.test.mjs`.
    2. **In-place auto-updater compatibility (older installed versions → latest)**: Keep GitHub Releases `releases/latest` compatible with `AppUpdaterService` — preserve the `kazak-Setup-vX.Y.Z-win-x64.exe` asset name and `SHA256SUMS.txt`, keep Inno Setup `AppId={{7E8C3B4D-2F91-4A6E-9B5C-81D4F0A3E62C}}` unchanged in `installer/windows/kazak.iss`, ensure silent in-place upgrades (`/SILENT /CLOSEAPPLICATIONS`) preserve `%LOCALAPPDATA%\kazak\` settings & engine, and verify version comparison triggers the update button from older versions.
    3. **Docs & Website**: Update `README.md` (version, new features & download table), `site/index.html` (exact latest version name, fallback badges, highlights & download links), `CHANGELOG.md`, and `ROADMAP.md`.
    4. **Verification, GitHub `[Releases]` & Pages**: Pass all verification gates (`dotnet build -c Release` 0 warnings, `dotnet test -c Release`, `node --check`, `node --test tests/extension.test.mjs`, script/line-ending checks), commit each feature atomically (plus a dedicated release/version-sync commit), tag `vX.Y.Z`, and push `origin main --tags`. NEVER stop at a branch commit without publishing the GitHub Release; confirm the Release workflow publishes all assets (`kazak-Setup-vX.Y.Z-win-x64.exe`, `SHA256SUMS.txt`, etc.) and GitHub Pages (`site/index.html`) deploys with the new version.
  - For routine non-release edits (WIP fixes without a version bump), ask before pushing unless the user requested pushing.

## Engineering & CI Invariants

- **Development workflow (`superpowers` + `ponytail`)**:
  - Use **`ponytail`** (default `full`) for implementation size: make the smallest complete change that reuses existing `kazak` helpers/patterns (e.g., `CombineChild`, `EffectiveAnalysisPolicy`, `KazakHubClient`), avoid unrequested abstractions/options/dependencies, fix bugs once at the shared root cause after checking callers, never cut trust-boundary validation, security, accessibility, or data-loss handling, and close replies with 1–2 lines noting what was skipped/unchecked and any risk.
  - Use **`superpowers`** skills for engineering discipline: `brainstorming` + `writing-plans` before new features/behavior changes, `systematic-debugging` before fixing bugs/test failures, `test-driven-development` for non-trivial logic, `dispatching-parallel-agents` / `subagent-driven-development` for independent workstreams, and `verification-before-completion` before claiming work is done.
  - Keep plans, diffs, and abstractions minimal (`ponytail`) while keeping debugging and verification strict (`superpowers`).
- **Atomic feature commits (Conventional Commits)**:
  - **One cohesive feature, fix, or refactor per commit** — never bundle unrelated features into a single giant per-layer/octopus commit. Include a feature's code and its matching unit tests in the same commit.
  - **Keep every commit valid & reviewable**: never leave broken builds or failing tests on an intermediate commit; split large workstreams cleanly (e.g., `feat(backend): ...`, `feat(extension): ...`, `feat(desktop): ...`, `fix(scope): ...`, `refactor(scope): ...`, `docs(scope): ...`, `chore(release): bump version to vX.Y.Z`).
  - **Use Conventional Commits**: `<type>(<scope>): <concise imperative summary>` (`feat`, `fix`, `refactor`, `test`, `docs`, `chore`, `ci`). Separate pure formatting/refactor, bug fixes, new features, and release/version-sync bumps into distinct commits.
  - **Stage selectively**: use explicit file paths (`git add <files>`) rather than blind `git add -A` when multiple changes exist in the working tree.
  - **Swarm & subagent handoffs**: instruct each worker to commit per feature (not one mega-commit per worktree) before merging.
- **Zero-prerequisite setup**: Running `setup_windows.ps1` / `setup_linux.sh` must bootstrap a local `.NET 9` SDK (`.dotnet/`) and Stockfish 17 (`brain-backend/Engine/`, with non-AVX2 fallback) cleanly on machines without preinstalled toolchains.
- **Script encoding & syntax (enforced by CI)**:
  - `*.ps1`: UTF-8 **with BOM** (`0xEF 0xBB 0xBF`), CRLF line endings, valid PowerShell AST.
  - `*.sh`: LF line endings only (no `\r`), Bash 3.2+ compatible (macOS stock bash), passes `bash -n`.
  - `*.bat`: CRLF line endings.
- **Process & port safety**:
  - Never issue blanket process kills (`taskkill /F /IM dotnet.exe` or `node.exe`). Always manage only PIDs recorded in `.backend.pid` / `.kazak.pids`.
  - Run automated E2E/integration backend instances on non-default ports (`5101+`) so an active user backend on port `5000` is never disrupted.
- **Verification before committing**:
  - `dotnet build kazak.sln -c Release` (0 warnings, 0 errors)
  - `dotnet test kazak.sln -c Release` (all tests green)
  - `node --check` on all `chrome-extension/*.js`
  - PowerShell AST check on `*.ps1`, `bash -n` on `*.sh`
- **Cross-platform path hygiene (Windows + Linux CI)**:
  - Never mix `Path.Combine` with hardcoded Windows (`@"C:\..."`) paths in services or unit tests that run on `ubuntu-latest` (`CI` & `Release / Quality & Version Gates`). Use separator-preserving helpers (e.g., `CombineChild`) in production code and consistent path separators in mocked test fixtures.
  - After pushing any release tag `vX.Y.Z`, poll GitHub Actions (`CI`, `Release`, `Deploy GitHub Pages`) until every job is green and verify the published Release assets before declaring the release complete.
