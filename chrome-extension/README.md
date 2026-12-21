# kazak — Chrome Extension (MV3)

Reads live board positions directly from the DOM on **Chess.com** and **Lichess**, sends FEN updates to the local `brain-backend` (`http://localhost:5000`), and displays move hints according to the live settings configured in the kazak desktop app.

## Installation (Load Unpacked)

1. Open Chrome or Edge and navigate to `chrome://extensions/` (or `edge://extensions/`).
2. Enable **Developer mode**.
3. Click **Load unpacked** and select the `chrome-extension` folder inside your `kazak` repository.
4. Pin **kazak — Chess Realtime Assistant** to the toolbar.

## Usage

1. Start kazak with `START_HERE.bat` (Windows — Lite or Desktop App mode) or `./START_HERE.sh` (Linux/macOS).
2. Open a game on **Chess.com** or **Lichess**.
3. Click the **kazak** extension icon to verify Backend/Stockfish status, read-only mode flags, evaluation score, and top moves.
4. Live display modes (echoed by the backend from the desktop app settings):
   - **Show Arrows**: off hides all board arrows and hints.
   - **Best Move Only**: draws only the PV #1 arrow instead of MultiPV arrows.
   - **Compact Hint**: draws no board arrows; displays an unobtrusive text box in a page corner outside the board (e.g. `e2 → e4 (e4)`).
   - **Brilliant Mode**: highlights any flagged `brilliantMove` in purple (`#a855f7`) on the board arrow or compact hint text.

## Architecture

```text
Chess.com / Lichess DOM
  → kazak-settings.js (pure settings & overlay planner)
  → content.js (FEN extraction + SVG arrows / corner hint box)
  → background.js (MV3 service worker proxy, adds X-Kazak-Client: extension)
  → http://localhost:5000/api/*
  → brain-backend (Stockfish)
```

All backend calls go through `background.js` with the `X-Kazak-Client: extension` header:
- `POST http://localhost:5000/api/analyze` — Analyze current FEN
- `GET http://localhost:5000/api/analyze/latest` — Latest analysis result + echoed `settings`
- `POST http://localhost:5000/api/analyze/reset` — Reset per-game state on new game
- `GET http://localhost:5000/api/analyze/status` — Backend & Stockfish health (`popup.js`)
- `GET http://localhost:5000/api/settings` — Read-only mode flags (`popup.js`)
