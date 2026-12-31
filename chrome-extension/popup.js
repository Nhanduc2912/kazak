/**
 * kazak — Popup JS
 * Displays backend/Stockfish status, read-only mode flags (including Bullet 1' & Skill Profile),
 * configurable localhost backend port, and live analysis.
 * All backend requests are proxied via background.js (which attaches X-Kazak-Client
 * and X-Kazak-Extension-Version headers).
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
let activeBackendPort = SettingsHelper.DEFAULT_BACKEND_PORT;
let lastAnalysisSig = '';

// ─────────────────────────────────────────────────────────────
// DOM elements
// ─────────────────────────────────────────────────────────────
const engineDot          = document.getElementById('engineDot');
const engineStatus       = document.getElementById('engineStatus');
const gamePhaseBadge     = document.getElementById('gamePhaseBadge');
const boardStatus        = document.getElementById('boardStatus');
const modesGrid          = document.getElementById('modesGrid');
const engineSummary      = document.getElementById('engineSummary');
const engineSummaryValue = document.getElementById('engineSummaryValue');
const skillSummary       = document.getElementById('skillSummary');
const skillSummaryValue  = document.getElementById('skillSummaryValue');
const portBadge          = document.getElementById('portBadge');
const portInput          = document.getElementById('portInput');
const portSaveBtn        = document.getElementById('portSaveBtn');
const portResetBtn       = document.getElementById('portResetBtn');
const portFeedback       = document.getElementById('portFeedback');
const footerVersion      = document.getElementById('footerVersion');
const mainContent        = document.getElementById('mainContent');
const toggleSwitch       = document.getElementById('toggleSwitch');
const toggleLabel        = document.getElementById('toggleLabel');
const waitingMsg         = document.getElementById('waitingMsg');

function renderGamePhaseBadge(phase, gameResult) {
  if (!gamePhaseBadge) return;
  if (!phase || !['lobby', 'playing', 'ended'].includes(phase)) {
    gamePhaseBadge.hidden = true;
    return;
  }
  gamePhaseBadge.hidden = false;
  gamePhaseBadge.className = `phase-badge ${phase}`;
  if (phase === 'ended' && gameResult && gameResult !== '*') {
    gamePhaseBadge.textContent = `Ended • ${gameResult}`;
  } else if (phase === 'playing') {
    gamePhaseBadge.textContent = 'Playing';
  } else if (phase === 'ended') {
    gamePhaseBadge.textContent = 'Ended';
  } else {
    gamePhaseBadge.textContent = 'Lobby';
  }
}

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

function setPortFeedback(text, kind) {
  if (!portFeedback) return;
  portFeedback.textContent = text || '';
  portFeedback.className = 'port-feedback' + (kind ? ` ${kind}` : '');
}

function renderPortDisplay(port) {
  activeBackendPort = SettingsHelper.clampBackendPort(port);
  if (portBadge) portBadge.textContent = `:${activeBackendPort}`;
  if (portInput) portInput.value = String(activeBackendPort);
}

async function loadBackendPort() {
  const res = await sendBg({ type: 'GET_BACKEND_PORT' });
  renderPortDisplay(res?.ok ? res.port : SettingsHelper.DEFAULT_BACKEND_PORT);
}

async function requestPortHostPermission(port) {
  if (port === SettingsHelper.DEFAULT_BACKEND_PORT) return true;
  if (!chrome.permissions?.request) return true;

  const origins = [
    `http://localhost:${port}/*`,
    `http://127.0.0.1:${port}/*`,
  ];
  try {
    const already = await chrome.permissions.contains({ origins });
    if (already) return true;
    return await chrome.permissions.request({ origins });
  } catch (_) {
    return false;
  }
}

async function saveBackendPort(rawPort, isReset) {
  const port = isReset
    ? SettingsHelper.DEFAULT_BACKEND_PORT
    : SettingsHelper.clampBackendPort(rawPort);

  if (!isReset && String(rawPort).trim() === '') {
    setPortFeedback('Enter a port between 1024 and 65535', 'err');
    return;
  }

  const granted = await requestPortHostPermission(port);
  if (!granted) {
    setPortFeedback(`Host permission denied for :${port}`, 'err');
    if (portInput) portInput.value = String(activeBackendPort);
    return;
  }

  const res = await sendBg({ type: 'SET_BACKEND_PORT', port });
  if (res?.ok) {
    renderPortDisplay(res.port);
    setPortFeedback(isReset ? `Reset to :${res.port}` : `Saved :${res.port}`, 'ok');
    lastAnalysisSig = '';
    await checkEngineStatus();
    await pollForResult();
  } else {
    setPortFeedback('Failed to save port', 'err');
  }
}

if (portSaveBtn) {
  portSaveBtn.addEventListener('click', () => {
    saveBackendPort(portInput?.value, false);
  });
}

if (portResetBtn) {
  portResetBtn.addEventListener('click', () => {
    saveBackendPort(SettingsHelper.DEFAULT_BACKEND_PORT, true);
  });
}

if (portInput) {
  portInput.addEventListener('keydown', (ev) => {
    if (ev.key === 'Enter') {
      ev.preventDefault();
      saveBackendPort(portInput.value, false);
    }
  });
}

// ─────────────────────────────────────────────────────────────
// Render read-only mode flags, Engine summary, & Skill Profile
// ─────────────────────────────────────────────────────────────
function renderModes(settings, available) {
  if (!modesGrid) return;
  const items = SettingsHelper.describeModes(settings);
  modesGrid.innerHTML = items.map((item) => {
    const accentClass =
      item.key === 'brilliantMode' ? 'brilliant ' :
      item.key === 'bulletMode' ? 'bullet ' :
      item.key === 'showThreatArrow' ? 'threat ' : '';
    const effective = available && item.effectiveOn;
    const stateClass = !available ? 'off' : (effective ? 'on' : 'off');
    const suspendedClass = (available && item.suspended) ? ' suspended' : '';
    const stateText = !available
      ? '—'
      : (effective ? 'ON' : (item.suspended && item.on ? 'PAUSED' : 'OFF'));
    const titleNote = (available && item.suspended)
      ? `${item.label} (temporarily suspended by active parent mode)`
      : `${item.label} (read-only)`;
    return `
      <div class="mode-pill ${accentClass}${stateClass}${suspendedClass}" title="${escapeHtml(titleNote)}">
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

  if (skillSummary && skillSummaryValue) {
    if (available && settings) {
      skillSummary.hidden = false;
      skillSummaryValue.textContent = SettingsHelper.formatSkillProfile(settings);
    } else {
      skillSummary.hidden = true;
      skillSummaryValue.textContent = '—';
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
      ? `Backend :${activeBackendPort} • Stockfish Ready (${data.cacheEntries ?? 0} cached)`
      : `Backend :${activeBackendPort} • Stockfish Starting...`;

    const settingsRes = await sendBg({ type: 'SETTINGS_REQUEST' });
    if (settingsRes?.ok && settingsRes.data) {
      renderModes(settingsRes.data, true);
    }
    return;
  }

  backendOnline = false;
  engineOnline = false;
  engineDot.className = 'dot red';
  engineStatus.textContent = `Backend :${activeBackendPort} Offline • Unavailable`;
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
    if (msg.gameMeta?.gamePhase) {
      renderGamePhaseBadge(msg.gameMeta.gamePhase, msg.gameMeta.gameResult);
    }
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
      renderGamePhaseBadge(null);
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

    renderGamePhaseBadge(response.gamePhase, response.gameResult);

    if (response.boardDetected) {
      const focusSuffix = response.isFocusHidden ? ' • Focus hidden (Alt+K)' : '';
      if (response.gamePhase === 'lobby') {
        boardStatus.textContent = `Lobby • Start a game to analyze${focusSuffix}`;
        mainContent.innerHTML = `
          <div class="waiting">
            <div style="color:#94a3b8">Lobby detected — start a match to stream live analysis.</div>
          </div>`;
      } else if (response.gamePhase === 'ended') {
        const resSuffix = (response.gameResult && response.gameResult !== '*') ? ` (${response.gameResult})` : '';
        boardStatus.textContent = `Match ended${resSuffix} • Web overlay cleared`;
      } else {
        const colorIcon  = response.userColor === 'w' ? '♞' : '♚';
        const colorLabel = response.userColor === 'w' ? 'White' : 'Black';
        const turnLabel  = response.isUserTurn ? '🟢 Your turn' : '⏳ Opponent thinking...';
        const turboSuffix = response.timeTroubleTurbo ? ' • ⚡ <15s Turbo' : '';
        boardStatus.textContent = `Playing ${colorLabel} ${colorIcon} • ${turnLabel}${turboSuffix}${focusSuffix}`;

        if (!response.isUserTurn) {
          mainContent.innerHTML = `
            <div class="waiting">
              <div style="font-size:24px;margin-bottom:8px">⏳</div>
              <div style="color:#94a3b8">Waiting for opponent's move...</div>
            </div>`;
        }
      }
    } else {
      renderGamePhaseBadge(null);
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
  try {
    const manifestVersion = chrome.runtime.getManifest?.()?.version;
    if (manifestVersion && footerVersion) {
      footerVersion.textContent = `kazak v${manifestVersion} • Powered by Stockfish`;
    }
  } catch (_) {}

  renderModes(null, false);
  await loadBackendPort();
  await checkEngineStatus();
  await checkBoardStatus();
  await pollForResult();

  setInterval(checkEngineStatus, 3000);
  setInterval(pollForResult, 800);
})();
