/**
 * kazak — Popup JS
 * Handles UI updates and communicates with content script.
 */

const BACKEND_STATUS_URL = 'http://localhost:5000/api/analyze/status';
const BACKEND_LATEST_URL = 'http://localhost:5000/api/analyze/latest';

// Suppress known Chrome extension lifecycle errors in popup context
window.addEventListener('unhandledrejection', ev => {
  const msg = ev.reason?.message || String(ev.reason);
  if (msg.includes('Extension context invalidated') ||
      msg.includes('Could not establish connection') ||
      msg.includes('Receiving end does not exist')) {
    ev.preventDefault();
  }
});

const CLASS_COLORS = {
  'Brilliant': '#a855f7', 'Best': '#22c55e', 'Good': '#84cc16',
  'Inaccuracy': '#eab308', 'Mistake': '#f97316', 'Blunder': '#ef4444',
};
const CLASS_EMOJI = {
  'Brilliant': '✨', 'Best': '✅', 'Good': '👍',
  'Inaccuracy': '⚠️', 'Mistake': '❌', 'Blunder': '💀',
};

let engineOnline = false;

// ─────────────────────────────────────────────────────────────
// DOM elements
// ─────────────────────────────────────────────────────────────
const engineDot    = document.getElementById('engineDot');
const engineStatus = document.getElementById('engineStatus');
const mainContent  = document.getElementById('mainContent');
const toggleSwitch = document.getElementById('toggleSwitch');
const toggleLabel  = document.getElementById('toggleLabel');
const waitingMsg   = document.getElementById('waitingMsg');

function escapeHtml(str) {
  return String(str)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

// ─────────────────────────────────────────────────────────────
// Check backend health
// ─────────────────────────────────────────────────────────────
async function checkEngineStatus() {
  try {
    const resp = await fetch(BACKEND_STATUS_URL, { signal: AbortSignal.timeout(1500) });
    if (resp.ok) {
      const data = await resp.json();
      engineOnline = !!data.stockfishAlive;
      engineDot.className = 'dot ' + (engineOnline ? 'green' : 'yellow');
      engineStatus.textContent = engineOnline
        ? `Stockfish Online • ${data.cacheEntries} cached`
        : 'Backend reachable — Stockfish starting...';
      return;
    }
  } catch (_) {
    // Backend offline
  }
  engineOnline = false;
  engineDot.className = 'dot red';
  engineStatus.textContent = 'Backend offline — run START_HERE';
}

// ─────────────────────────────────────────────────────────────
// Render analysis results
// ─────────────────────────────────────────────────────────────
function renderAnalysis(analysis) {
  if (!analysis) return;

  const color = CLASS_COLORS[analysis.classification] || '#94a3b8';
  const emoji = CLASS_EMOJI[analysis.classification] || '';
  const scorePawns = (analysis.evaluation / 100).toFixed(2);
  const sign = analysis.evaluation >= 0 ? '+' : '';

  const movesHtml = (analysis.bestMoves || []).slice(0, 3).map((m, i) => `
    <div class="move-row ${i === 0 ? 'best' : 'alt'}">
      <span class="move-name" style="color: ${i === 0 ? '#86efac' : '#cbd5e1'}">${escapeHtml(m.move)}</span>
      <span class="move-score">${m.score >= 0 ? '+' : ''}${(m.score / 100).toFixed(2)}</span>
    </div>
  `).join('');

  mainContent.innerHTML = `
    <div class="content">
      <div class="eval-section">
        <div class="section-label">Evaluation</div>
        <div class="eval-row">
          <span class="eval-score">${sign}${scorePawns}</span>
          ${analysis.classification ? `
          <span class="class-badge" style="background:${color}22; color:${color}; border:1px solid ${color}44;">
            ${emoji} ${escapeHtml(analysis.classification)}
          </span>` : ''}
        </div>
      </div>

      <div class="moves-section">
        <div class="section-label">Top Moves</div>
        ${movesHtml || '<div style="color:#475569;font-size:12px">No moves found</div>'}
      </div>

      <div class="section-label" style="margin-bottom:6px">Current Position</div>
      <div class="fen-box">${escapeHtml(analysis.fen || '—')}</div>
    </div>
  `;
}

// ─────────────────────────────────────────────────────────────
// Toggle enable/disable
// ─────────────────────────────────────────────────────────────
toggleSwitch.addEventListener('change', async () => {
  const enabled = toggleSwitch.checked;
  toggleLabel.textContent = enabled ? 'On' : 'Off';

  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (tab) {
      await chrome.tabs.sendMessage(tab.id, { type: 'TOGGLE', enabled });
    }
  } catch (_) {
    // Content script might not be ready yet
  }

  if (!enabled) {
    mainContent.innerHTML = `<div class="waiting"><div>Paused. Toggle On to resume.</div></div>`;
  }
});

// ─────────────────────────────────────────────────────────────
// Listen for real-time analysis from background/content
// ─────────────────────────────────────────────────────────────
chrome.runtime.onMessage.addListener((msg) => {
  if (msg?.type === 'ANALYSIS_RESULT' || msg?.type === 'FEN_UPDATE') {
    if (msg.analysis) {
      renderAnalysis(msg.analysis);
    } else if (msg.fen && waitingMsg) {
      waitingMsg.textContent = 'Position detected. Analyzing...';
    }
  }
  return false;
});

// ─────────────────────────────────────────────────────────────
// Check board status from content script
// ─────────────────────────────────────────────────────────────
async function checkBoardStatus() {
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (!tab) return;

    const url = tab.url || '';
    const isChessSite = url.includes('chess.com') || url.includes('lichess.org');

    if (!isChessSite) {
      mainContent.innerHTML = `
        <div class="no-board">
          <strong>⚠️ Not on a chess site</strong>
          Please open Chess.com or Lichess.
        </div>`;
      return;
    }

    const response = await chrome.tabs.sendMessage(tab.id, { type: 'GET_STATUS' });
    if (!response) return;

    if (response.boardDetected) {
      const colorIcon  = response.userColor === 'w' ? '♞' : '♚';
      const colorLabel = response.userColor === 'w' ? 'White' : 'Black';
      const turnLabel  = response.isUserTurn ? '🟢 Your turn' : '⏳ Opponent thinking...';
      engineStatus.textContent = `Stockfish Online • Playing ${colorLabel} ${colorIcon} • ${turnLabel}`;

      if (!response.isUserTurn) {
        mainContent.innerHTML = `
          <div class="waiting">
            <div style="font-size:24px;margin-bottom:8px">⏳</div>
            <div style="color:#94a3b8">Waiting for opponent's move...</div>
          </div>`;
      }
    } else {
      mainContent.innerHTML = `
        <div class="no-board">
          <strong>⚠️ Board not detected</strong>
          Open a game page on Chess.com or Lichess.
        </div>`;
    }
  } catch (_) {
    mainContent.innerHTML = `
      <div class="no-board">
        <strong>⚠️ Not ready</strong>
        Please refresh (F5) the Chess.com or Lichess page.
      </div>`;
  }
}

// ─────────────────────────────────────────────────────────────
// Poll /api/analyze/latest every 800ms for fresh analysis
// ─────────────────────────────────────────────────────────────
let lastFenSeen = '';

async function pollForResult() {
  if (!engineOnline) return;
  try {
    const resp = await fetch(BACKEND_LATEST_URL, {
      signal: AbortSignal.timeout(1000)
    });
    if (resp.status === 204 || !resp.ok) return;
    const analysis = await resp.json();
    if (analysis && analysis.fen !== lastFenSeen) {
      lastFenSeen = analysis.fen;
      renderAnalysis(analysis);
    }
  } catch (_) {
    // Backend offline
  }
}

// ─────────────────────────────────────────────────────────────
// Init
// ─────────────────────────────────────────────────────────────
(async function init() {
  await checkEngineStatus();
  await checkBoardStatus();

  setInterval(checkEngineStatus, 3000);
  setInterval(pollForResult, 800);
})();
