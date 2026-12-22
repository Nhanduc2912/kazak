/**
 * kazak — Popup JS
 * Displays backend/Stockfish status, read-only mode flags, and live analysis.
 * All backend requests are proxied via background.js (which attaches X-Kazak-Client: extension).
 */

const SettingsHelper = globalThis.KazakSettings;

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

let backendOnline = false;
let engineOnline  = false;
let lastAnalysisSig = '';

// ─────────────────────────────────────────────────────────────
// DOM elements
// ─────────────────────────────────────────────────────────────
const engineDot          = document.getElementById('engineDot');
const engineStatus       = document.getElementById('engineStatus');
const boardStatus        = document.getElementById('boardStatus');
const modesGrid          = document.getElementById('modesGrid');
const engineSummary      = document.getElementById('engineSummary');
const engineSummaryValue = document.getElementById('engineSummaryValue');
const mainContent        = document.getElementById('mainContent');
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

function sendBg(msg) {
  return new Promise((resolve) => {
    try {
      chrome.runtime.sendMessage(msg, (res) => {
        if (chrome.runtime.lastError) {
          resolve({ error: chrome.runtime.lastError.message });
        } else {
          resolve(res || null);
        }
      });
    } catch (err) {
      resolve({ error: err?.message || String(err) });
    }
  });
}

// ─────────────────────────────────────────────────────────────
// Render read-only mode flags
// ─────────────────────────────────────────────────────────────
function renderModes(settings, available) {
  if (!modesGrid) return;
  const items = SettingsHelper.describeModes(settings);
  modesGrid.innerHTML = items.map((item) => {
    const isBrilliant = item.key === 'brilliantMode';
    const stateClass = !available ? 'off' : (item.on ? 'on' : 'off');
    const stateText  = !available ? '—' : (item.on ? 'ON' : 'OFF');
    return `
      <div class="mode-pill ${isBrilliant ? 'brilliant ' : ''}${stateClass}" title="${escapeHtml(item.label)} (read-only)">
        <span>${escapeHtml(item.label)}</span>
        <span class="mode-state">${stateText}</span>
      </div>`;
  }).join('');

  if (engineSummary && engineSummaryValue) {
    if (available && settings) {
      engineSummary.hidden = false;
      engineSummaryValue.textContent = SettingsHelper.formatEngineSummary(settings);
    } else {
      engineSummary.hidden = true;
      engineSummaryValue.textContent = '—';
    }
  }
}

// ─────────────────────────────────────────────────────────────
// Check backend & Stockfish health + current settings
// ─────────────────────────────────────────────────────────────
async function checkEngineStatus() {
  const res = await sendBg({ type: 'STATUS_REQUEST' });
  if (res?.ok && res.data) {
    const data = res.data;
    backendOnline = true;
    engineOnline = !!data.stockfishAlive;
    engineDot.className = 'dot ' + (engineOnline ? 'green' : 'yellow');
    engineStatus.textContent = engineOnline
      ? `Backend Online • Stockfish Ready (${data.cacheEntries ?? 0} cached)`
      : 'Backend Online • Stockfish Starting...';

    const settingsRes = await sendBg({ type: 'SETTINGS_REQUEST' });
    if (settingsRes?.ok && settingsRes.data) {
      renderModes(settingsRes.data, true);
    }
    return;
  }

  backendOnline = false;
  engineOnline = false;
  engineDot.className = 'dot red';
  engineStatus.textContent = 'Backend Offline • Stockfish Unavailable';
  renderModes(null, false);
}

// ─────────────────────────────────────────────────────────────
// Render analysis results
// ─────────────────────────────────────────────────────────────
function renderAnalysis(analysis) {
  if (!analysis) return;

  if (analysis.settings) {
    renderModes(analysis.settings, true);
  }

  const color = CLASS_COLORS[analysis.classification] || '#94a3b8';
  const emoji = CLASS_EMOJI[analysis.classification] || '';
  const evalCp = typeof analysis.evaluation === 'number' ? analysis.evaluation : 0;
  const scorePawns = (evalCp / 100).toFixed(2);
  const sign = evalCp >= 0 ? '+' : '';

  const moves = SettingsHelper.collectPopupMoves(analysis);
  const movesHtml = moves.map((m) => {
    const rowClass = m.isBrilliant ? 'brilliant' : (m.isBest ? 'best' : 'alt');
    const moveColor = m.isBrilliant
      ? SettingsHelper.BRILLIANT_COLOR
      : (m.isBest ? '#86efac' : '#cbd5e1');
    const prefix = m.isBrilliant ? '✨ ' : '';
    const uciText = SettingsHelper.formatUci(m.move) || m.move;
    const sanHtml = m.san ? `<span class="move-san">(${escapeHtml(m.san)})</span>` : '';
    return `
      <div class="move-row ${rowClass}">
        <span class="move-name" style="color: ${moveColor}">${prefix}${escapeHtml(uciText)}${sanHtml}</span>
        <span class="move-score">${m.score >= 0 ? '+' : ''}${(m.score / 100).toFixed(2)}</span>
      </div>`;
  }).join('');

  const openingText = SettingsHelper.formatOpening(analysis.opening);
  let openingHtml = '';
  if (openingText) {
    const eco = typeof analysis.opening?.eco === 'string' ? analysis.opening.eco.trim().toUpperCase() : '';
    const name = typeof analysis.opening?.name === 'string' ? analysis.opening.name.trim() : '';
    const outClass = analysis.opening?.isBookPosition === false ? ' out-of-book' : '';
    const ecoBadge = eco ? `<span class="opening-eco">${escapeHtml(eco)}</span>` : '';
    const nameSpan = name ? `<span class="opening-name">${escapeHtml(name)}</span>` : '';
    openingHtml = `
      <div class="opening-chip${outClass}" title="${escapeHtml(openingText)}">
        ${ecoBadge}${nameSpan}
      </div>`;
  }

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

      ${openingHtml}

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
// Listen for real-time analysis from background/content (sync)
// ─────────────────────────────────────────────────────────────
chrome.runtime.onMessage.addListener((msg) => {
  if (!toggleSwitch.checked) return false;
  if (msg?.type === 'ANALYSIS_RESULT' || msg?.type === 'FEN_UPDATE') {
    if (msg.analysis) {
      lastAnalysisSig = SettingsHelper.overlaySignature(msg.analysis, msg.analysis.settings, false);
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
      boardStatus.textContent = '';
      mainContent.innerHTML = `
        <div class="no-board">
          <strong>⚠️ Not on a chess site</strong>
          Please open Chess.com or Lichess.
        </div>`;
      return;
    }

    const response = await chrome.tabs.sendMessage(tab.id, { type: 'GET_STATUS' });
    if (!response) return;

    if (typeof response.isEnabled === 'boolean') {
      toggleSwitch.checked = response.isEnabled;
      toggleLabel.textContent = response.isEnabled ? 'On' : 'Off';
    }

    if (response.settings && backendOnline) {
      renderModes(response.settings, true);
    }

    if (response.boardDetected) {
      const colorIcon  = response.userColor === 'w' ? '♞' : '♚';
      const colorLabel = response.userColor === 'w' ? 'White' : 'Black';
      const turnLabel  = response.isUserTurn ? '🟢 Your turn' : '⏳ Opponent thinking...';
      boardStatus.textContent = `Playing ${colorLabel} ${colorIcon} • ${turnLabel}`;

      if (!response.isUserTurn) {
        mainContent.innerHTML = `
          <div class="waiting">
            <div style="font-size:24px;margin-bottom:8px">⏳</div>
            <div style="color:#94a3b8">Waiting for opponent's move...</div>
          </div>`;
      }
    } else {
      boardStatus.textContent = '';
      mainContent.innerHTML = `
        <div class="no-board">
          <strong>⚠️ Board not detected</strong>
          Open a game page on Chess.com or Lichess.
        </div>`;
    }
  } catch (_) {
    boardStatus.textContent = '';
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
async function pollForResult() {
  if (!engineOnline || !toggleSwitch.checked) return;
  const res = await sendBg({ type: 'LATEST_REQUEST' });
  if (!res?.ok || !res.data) return;

  const analysis = res.data;
  if (analysis.settings) {
    renderModes(analysis.settings, true);
  }

  const sig = SettingsHelper.overlaySignature(analysis, analysis.settings, false);
  if (sig && sig !== lastAnalysisSig) {
    lastAnalysisSig = sig;
    renderAnalysis(analysis);
  }
}

// ─────────────────────────────────────────────────────────────
// Init
// ─────────────────────────────────────────────────────────────
(async function init() {
  renderModes(null, false);
  await checkEngineStatus();
  await checkBoardStatus();
  await pollForResult();

  setInterval(checkEngineStatus, 3000);
  setInterval(pollForResult, 800);
})();
