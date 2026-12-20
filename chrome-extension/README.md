# kazak — Chrome Extension (MV3)

Reads live board positions directly from the DOM on **Chess.com** and **Lichess**, sends FEN updates to the local `brain-backend` (`http://localhost:5000`), and draws SVG best-move arrows directly over the board.

## Installation (Load Unpacked)

1. Open Chrome or Edge and navigate to `chrome://extensions/` (or `edge://extensions/`).
2. Enable **Developer mode**.
3. Click **Load unpacked** and select the `chrome-extension` folder inside your `kazak` repository.
4. Pin **kazak — Chess Realtime Assistant** to the toolbar.

## Usage

1. Start the local backend with `START_HERE.bat` (Windows) or `./START_HERE.sh` (Linux/macOS).
2. Open a game on **Chess.com** or **Lichess**.
3. Click the **kazak** extension icon to verify engine status (`Stockfish Online`), evaluation score, and top 3 moves.
4. On your turn, up to 3 recommended move arrows are rendered directly on the board.

## Architecture

```text
Chess.com / Lichess DOM
  → content.js (FEN extraction + SVG arrows)
  → background.js (MV3 service worker proxy)
  → POST http://localhost:5000/api/analyze
  → brain-backend (Stockfish)
```

- `GET http://localhost:5000/api/analyze/status` — Engine health and cache stats (`popup.js`)
- `GET http://localhost:5000/api/analyze/latest` — Latest analysis result (`popup.js` & `background.js`)
- `POST http://localhost:5000/api/analyze/reset` — Reset per-game evaluation state on new game (`background.js`)
