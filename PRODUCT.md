# KAZAK — Product Context

## Product
**kazak** is an open-source (MIT), local-first Stockfish 17 chess analysis assistant composed of:
- An **Avalonia (.NET 9) Desktop App** (`desktop-app/Kazak.Desktop`) for real-time evaluation, top-3 moves, ECO opening recognition, brilliant-move detection, passive post-game review, and an always-on-top compact hint window.
- A **local ASP.NET Core (.NET 9) analysis backend** (`brain-backend`) wrapping Stockfish 17.
- A **Manifest V3 Chrome Extension** (`chrome-extension`) for Chess.com and Lichess.
- A **static GitHub Pages download & landing site** (`site/index.html`).

## Audience & Use Scene
- Chess players studying games or analyzing positions on Chess.com and Lichess alongside the desktop app.
- Bilingual Vietnamese (default) and English users on Windows (primary), Linux, and macOS.
- Ambient context: typically dark-mode desktop beside a chess board (with full Light/Dark theme support in the desktop app).

## Hard Constraints
- **Strictly passive analysis only**: Never implement, depict, or imply auto-play, simulated mouse clicks/keystrokes, or automated board input.
- **Zero-prerequisite experience**: Windows `.exe` installer needs no preinstalled .NET SDK or scripts; Stockfish 17 auto-provisions on first launch.
- **Clean progressive disclosure**:
  - When all systems are healthy (service online, Stockfish ready, extension connected), the desktop app collapses connection status to a single-line `"● Sẵn sàng"` / `"● Ready"` indicator in the header and expands diagnostics only on error/issue.
  - Technical details (`localhost:5000`, `"Backend"`, `"MultiPV"`, `"d16"` depth readouts, Threads/Hash tuning, and Debug Log) belong in the collapsible `"Nâng cao"` / `"Advanced"` section, keeping the primary dashboard focused on chess analysis.

## Surfaces
- **Website (`site/index.html`)** — Mode: **Persuade**. Goal: communicate local-first Stockfish 17 analysis clearly, prove the product interactively, and convert visitors directly to the latest GitHub Release download.
- **Desktop App (`desktop-app/Kazak.Desktop`)** — Mode: **Operate**. Goal: fast, scannable real-time chess evaluation and unobtrusive visual-hint controls with minimal cognitive noise.
