/**
 * kazak — Content Script
 *
 * - Reads board DOM on Chess.com and Lichess
 * - Detects board orientation safely via classList.contains
 * - Sends FEN updates through background service worker proxy
 * - Treats superseded 499 responses cleanly as benign no-ops
 * - Applies live backend settings: showArrows, bestMoveOnly, compactHint,
 *   and purple (#a855f7) brilliant move highlighting
 */

const DEBOUNCE_MS = 200;
const DRAW_MS     = 1000;

const SettingsHelper = globalThis.KazakSettings;

let isEnabled         = true;
let lastFen           = '';
let lastPlyCount      = -1;
let lastRenderSig     = '';
let lastAnalysis      = null;
let lastSentOk        = true;
let currentSettings   = SettingsHelper.normalizeSettings(null);
let arrowSvg          = null;
let hintBox           = null;
let debounceTimer     = null;
let resizeTimer       = null;
let boardObserver     = null;
let ancestorObservers = [];
let _cachedBoard      = null;

// ─── Suppress extension lifecycle errors ───────────────────────
window.addEventListener('unhandledrejection', ev => {
  const m = ev.reason?.message || String(ev.reason);
  if (m.includes('Extension context invalidated') ||
      m.includes('Could not establish connection') ||
      m.includes('Receiving end does not exist')) {
    ev.preventDefault();
  }
});

// ─── Extension context guard ───────────────────────────────────
function ctxOk() { try { return !!chrome.runtime?.id; } catch (_) { return false; } }
function safeSend(msg) { if (ctxOk()) chrome.runtime.sendMessage(msg).catch(() => {}); }
function safeInterval(fn, ms) {
  const id = setInterval(() => { if (!ctxOk()) { clearInterval(id); return; } fn(); }, ms);
  return id;
}

// ─── Piece map ─────────────────────────────────────────────────
const PIECE_MAP = {
  'wp':'P','wn':'N','wb':'B','wr':'R','wq':'Q','wk':'K',
  'bp':'p','bn':'n','bb':'b','br':'r','bq':'q','bk':'k',
};

// ─────────────────────────────────────────────────────────────
// FIND BOARD ELEMENT
// ─────────────────────────────────────────────────────────────
function getBoard() {
  if (_cachedBoard && document.body.contains(_cachedBoard)) return _cachedBoard;

  const board = document.querySelector('wc-chess-board') ||
                document.querySelector('chess-board') ||
                document.querySelector('cg-board');
  if (board) {
    _cachedBoard = board;
    return board;
  }

  return document.querySelector('.board') ||
         document.querySelector('.cg-wrap') ||
         document.querySelector('#board-layout-main');
}

// ─────────────────────────────────────────────────────────────
// BOARD FLIP DETECTION
// Uses classList.contains (safe on SVG/WebComponent elements).
// ─────────────────────────────────────────────────────────────
function isBoardFlipped() {
  const board = getBoard();
  if (!board) return false;

  let el = board;
  while (el && el !== document.body) {
    if (el.classList?.contains('flipped') ||
        el.classList?.contains('orientation-black')) {
      return true;
    }
    el = el.parentElement;
  }

  return false;
}

function getUserColor() { return isBoardFlipped() ? 'b' : 'w'; }

// ─── Ply count & active color ──────────────────────────────────
function getPlyCount() {
  // Method 1: [data-ply] elements (live games)
  const plyEls = document.querySelectorAll('[data-ply]');
  if (plyEls.length > 0) return plyEls.length;

  // Method 1.5: Lichess move list elements
  const lichessMoves = document.querySelectorAll('rml d, lila-move-list move, .moves u, .moves m');
  if (lichessMoves.length > 0) return lichessMoves.length;

  // Method 2: .node elements in move list (bot games)
  const nodes = document.querySelectorAll('.move-list .node, .play-controller-scrollable .node');
  if (nodes.length > 0) return nodes.length;

  // Method 3: Vertical move list nodes
  const vertNodes = document.querySelectorAll('vertical-move-list .node');
  if (vertNodes.length > 0) return vertNodes.length;

  // Method 4: Parse move text from move list container
  const moveContainers = document.querySelectorAll(
    '.move-list, .play-controller-scrollable, [class*="move-list"], [class*="moveList"]'
  );
  for (const container of moveContainers) {
    const text = container.textContent || '';
    const moves = text.match(
      /\b(?:[KQRBNP]?[a-h]?[1-8]?x?[a-h][1-8](?:=[QRBN])?[+#]?|O-O(?:-O)?)\b/g
    );
    if (moves && moves.length > 0) return moves.length;
  }

  // Method 5: Highlighted squares fallback
  const board = getBoard();
  if (board) {
    const root = board.shadowRoot || board;
    const highlights = root.querySelectorAll('.highlight, [class*="highlight"]');
    if (highlights.length >= 2) {
      const moveNums = document.querySelectorAll('.move-number, [class*="move-number"]');
      if (moveNums.length > 0) {
        const lastNum = parseInt(moveNums[moveNums.length - 1].textContent, 10);
        if (!isNaN(lastNum)) {
          const lastMoveContainer = moveNums[moveNums.length - 1].closest('.move, [class*="move"]');
          if (lastMoveContainer) {
            const moveTexts = lastMoveContainer.querySelectorAll('.node, [class*="node"]');
            return (lastNum - 1) * 2 + moveTexts.length;
          }
          return lastNum * 2 - 1;
        }
      }
      return 1;
    }
  }

  return 0;
}

function getActiveColor() { return getPlyCount() % 2 === 0 ? 'w' : 'b'; }
function isUserTurn()     { return getActiveColor() === getUserColor(); }

// ─── New game detection ────────────────────────────────────────
function checkNewGame(ply) {
  if (lastPlyCount > 4 && ply === 0) {
    lastFen = ''; lastRenderSig = ''; lastAnalysis = null; lastPlyCount = 0; lastSentOk = true;
    if (ctxOk()) {
      chrome.runtime.sendMessage({ type: 'RESET_REQUEST' }).catch(() => {});
      chrome.runtime.sendMessage({ type: 'CLEAR_BADGE' }).catch(() => {});
    }
    clearOverlay();
    return true;
  }
  return false;
}

// ─────────────────────────────────────────────────────────────
// READ BOARD — parse pieces from DOM
// ─────────────────────────────────────────────────────────────
function readBoard() {
  const boardEl = getBoard();
  if (!boardEl) return null;

  const root = boardEl.shadowRoot || boardEl;
  const pieces = root.querySelectorAll('.piece, piece, [class*="piece"]');
  if (!pieces.length) return null;

  const grid = Array.from({ length: 8 }, () => Array(8).fill('.'));
  let placed = 0;

  pieces.forEach(el => {
    const classList = Array.from(el.classList || []);
    let piece = null;
    let fi = -1, ri = -1;

    // 1. Detect piece type and color
    const caPiece = classList.find(c => PIECE_MAP[c]);
    if (caPiece) {
      piece = PIECE_MAP[caPiece];
    } else {
      const isWhite = classList.includes('white');
      const isBlack = classList.includes('black');
      if (isWhite || isBlack) {
        const type = classList.find(c => ['pawn', 'knight', 'bishop', 'rook', 'queen', 'king'].includes(c));
        if (type) {
          const charMap = { pawn: 'p', knight: 'n', bishop: 'b', rook: 'r', queen: 'q', king: 'k' };
          const pChar = charMap[type];
          piece = isWhite ? pChar.toUpperCase() : pChar.toLowerCase();
        }
      }
    }

    if (!piece) return;

    // 2. Detect square coordinate
    const sqCls = classList.find(c => c.startsWith('square-'));
    if (sqCls) {
      const sq = sqCls.slice(7);
      if (/^\d{2}$/.test(sq)) {
        fi = parseInt(sq[0], 10) - 1;
        ri = parseInt(sq[1], 10) - 1;
      } else if (/^[a-h][1-8]$/.test(sq)) {
        fi = sq.charCodeAt(0) - 97;
        ri = parseInt(sq[1], 10) - 1;
      }
    } else {
      const cgKey = el.getAttribute('cg-key');
      if (cgKey && /^[a-h][1-8]$/.test(cgKey)) {
        fi = cgKey.charCodeAt(0) - 97;
        ri = parseInt(cgKey[1], 10) - 1;
      }
    }

    if (fi < 0 || fi > 7 || ri < 0 || ri > 7) return;

    grid[7 - ri][fi] = piece;
    placed++;
  });

  return placed >= 2 ? { grid, placed } : null;
}

function toFen(grid, activeColor) {
  return grid.map(row => {
    let s = '', e = 0;
    row.forEach(c => {
      if (c === '.') e++;
      else { if (e) { s += e; e = 0; } s += c; }
    });
    return s + (e || '');
  }).join('/') + ` ${activeColor} - - 0 1`;
}

// ─── Board rect helpers ────────────────────────────────────────
function getBoardRect() { return getBoard()?.getBoundingClientRect() ?? null; }
function getBoardBbox() {
  const r = getBoardRect();
  if (!r) return null;
  return {
    x: Math.round(r.left + window.screenX),
    y: Math.round(r.top + window.screenY),
    w: Math.round(r.width),
    h: Math.round(r.height)
  };
}

// ─────────────────────────────────────────────────────────────
// APPLY ANALYSIS + LIVE SETTINGS
// ─────────────────────────────────────────────────────────────
function applyAnalysis(data, forceRedraw) {
  if (!data) return;

  if (data.settings && typeof data.settings === 'object') {
    currentSettings = SettingsHelper.normalizeSettings(data.settings);
  }

  const analysisTurn = (data.fen?.split(' ')[1]) || 'w';
  const userColor    = getUserColor();

  if (analysisTurn !== userColor) {
    clearOverlay();
    lastRenderSig = '';
    lastAnalysis = null;
    return;
  }

  const flipped = isBoardFlipped();
  const sig = SettingsHelper.overlaySignature(data, currentSettings, flipped);
  if (!forceRedraw && sig === lastRenderSig) return;

  lastRenderSig = sig;
  lastAnalysis = data;

  const plan = SettingsHelper.planOverlay(data, currentSettings);
  if (plan.mode === 'none') {
    clearOverlay();
  } else if (plan.mode === 'arrows') {
    clearHintBox();
    const rect = getBoardRect();
    if (rect) drawArrows(plan.arrows, rect, flipped);
    else clearArrows();
  } else if (plan.mode === 'hint') {
    clearArrows();
    renderHintBox(plan.hint, getBoardRect());
  }

  if (data.bestMoves?.length || data.brilliantMove) {
    const userScore = typeof data.evaluation === 'number' ? data.evaluation : 0;
    const s = (Math.abs(userScore) / 100).toFixed(1);
    const hasBrilliant = !!(data.brilliantMove && SettingsHelper.isUciMove(data.brilliantMove.move));
    safeSend({
      type: 'UPDATE_BADGE',
      text: `${userScore >= 0 ? '+' : '-'}${s}`,
      color: hasBrilliant ? SettingsHelper.BRILLIANT_COLOR : (userScore >= 0 ? '#22c55e' : '#ef4444'),
      analysis: { ...data, evaluation: userScore, settings: currentSettings }
    });
  }
}

// ─── Send FEN to backend via background proxy ──────────────────
async function sendFen(fen, isWhiteBottom) {
  for (let attempt = 0; attempt < 4; attempt++) {
    try {
      const response = await new Promise((resolve, reject) => {
        if (!ctxOk()) { reject(new Error('Extension context invalidated')); return; }
        chrome.runtime.sendMessage({
          type: 'ANALYZE_REQUEST',
          fen,
          bbox: getBoardBbox(),
          isWhiteBottom
        }, res => {
          if (chrome.runtime.lastError) {
            reject(new Error(chrome.runtime.lastError.message));
          } else {
            resolve(res);
          }
        });
      });

      if (!response) return;

      // Superseded by a newer board position on the backend: benign no-op
      if (response.status === 499) {
        return;
      }

      if (response.status === 429) {
        await new Promise(r => setTimeout(r, 1000 * (attempt + 1)));
        continue;
      }

      if (response.error) {
        console.error('[kazak] Proxy analysis error:', response.error);
        return;
      }

      applyAnalysis(response.data, false);
      lastSentOk = true;
      return;
    } catch (e) {
      console.error('[kazak] sendFen error:', e);
      await new Promise(r => setTimeout(r, 500));
    }
  }
  lastSentOk = false;
}

// ─────────────────────────────────────────────────────────────
// SVG ARROW OVERLAY
// ─────────────────────────────────────────────────────────────
function ensureOverlay() {
  if (arrowSvg && document.body.contains(arrowSvg)) return arrowSvg;
  document.getElementById('ca-svg')?.remove();

  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.id = 'ca-svg';
  svg.style.cssText = 'position:fixed;top:0;left:0;width:100vw;height:100vh;pointer-events:none;z-index:2147483640;overflow:visible;';

  const defs = document.createElementNS('http://www.w3.org/2000/svg', 'defs');
  const markers = [
    ['ca0', '#22c55e'],
    ['ca1', '#84cc16'],
    ['ca2', '#94a3b8'],
    ['cab', SettingsHelper.BRILLIANT_COLOR],
  ];
  markers.forEach(([id, col]) => {
    const mk = document.createElementNS('http://www.w3.org/2000/svg', 'marker');
    mk.setAttribute('id', id); mk.setAttribute('markerWidth', '8');
    mk.setAttribute('markerHeight', '6'); mk.setAttribute('refX', '7');
    mk.setAttribute('refY', '3'); mk.setAttribute('orient', 'auto');
    mk.setAttribute('markerUnits', 'strokeWidth');
    const p = document.createElementNS('http://www.w3.org/2000/svg', 'polygon');
    p.setAttribute('points', '0 0,8 3,0 6'); p.setAttribute('fill', col);
    mk.appendChild(p); defs.appendChild(mk);
  });
  svg.appendChild(defs);
  document.body.appendChild(svg);
  arrowSvg = svg;
  return svg;
}

function clearArrows() {
  if (!arrowSvg) return;
  [...arrowSvg.querySelectorAll('line,circle')].forEach(e => e.remove());
}

function sqXY(file, rank, rect, flipped) {
  const fi = file.charCodeAt(0) - 97;
  const ri = parseInt(rank, 10) - 1;
  const w  = rect.width / 8, h = rect.height / 8;
  const col = flipped ? 7 - fi : fi;
  const row = flipped ? ri : 7 - ri;
  return { x: rect.left + (col + 0.5) * w, y: rect.top + (row + 0.5) * h };
}

function drawArrows(arrows, rect, flipped) {
  const svg = ensureOverlay();
  clearArrows();

  // Paint secondary arrows first, best & brilliant arrows on top
  const ordered = [
    ...arrows.filter(a => !a.brilliant).reverse(),
    ...arrows.filter(a => a.brilliant),
  ];

  ordered.forEach((a) => {
    const mv = a.move || '';
    if (mv.length < 4) return;
    const from = sqXY(mv[0], mv[1], rect, flipped);
    const to   = sqXY(mv[2], mv[3], rect, flipped);

    const c = document.createElementNS('http://www.w3.org/2000/svg', 'circle');
    c.setAttribute('cx', from.x); c.setAttribute('cy', from.y);
    c.setAttribute('r', rect.width / 16 * 0.48);
    c.setAttribute('fill', 'none'); c.setAttribute('stroke', a.color);
    c.setAttribute('stroke-width', '3'); c.setAttribute('stroke-opacity', a.alpha * 0.7);
    svg.appendChild(c);

    const ln = document.createElementNS('http://www.w3.org/2000/svg', 'line');
    ln.setAttribute('x1', from.x); ln.setAttribute('y1', from.y);
    ln.setAttribute('x2', to.x);   ln.setAttribute('y2', to.y);
    ln.setAttribute('stroke', a.color);
    ln.setAttribute('stroke-width', String(a.width));
    ln.setAttribute('stroke-opacity', String(a.alpha));
    ln.setAttribute('stroke-linecap', 'round');
    ln.setAttribute('marker-end', `url(#${a.marker})`);
    svg.appendChild(ln);
  });
}

// ─────────────────────────────────────────────────────────────
// COMPACT HINT BOX (outside the board, unobtrusive corner text)
// ─────────────────────────────────────────────────────────────
function createHintEmblem() {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('viewBox', '0 0 512 512');
  svg.setAttribute('width', '15');
  svg.setAttribute('height', '15');
  svg.setAttribute('aria-hidden', 'true');
  svg.style.cssText = 'flex-shrink:0;display:block;';
  const shapes = [
    ['256,14 355,134 305,184 256,135 207,184 157,134', '#FF3B4E'],
    ['14,256 134,157 184,207 135,256 184,305 134,355', '#E11D48'],
    ['498,256 378,157 328,207 377,256 328,305 378,355', '#BE123C'],
    ['256,498 157,378 207,328 256,377 305,328 355,378', '#9F1239'],
    ['256,174 338,256 256,338 174,256', '#FF4D5E'],
  ];
  shapes.forEach(([pts, fill]) => {
    const p = document.createElementNS(ns, 'polygon');
    p.setAttribute('points', pts);
    p.setAttribute('fill', fill);
    svg.appendChild(p);
  });
  return svg;
}

function ensureHintBox() {
  if (hintBox && document.body.contains(hintBox)) return hintBox;
  document.getElementById('kazak-hint-box')?.remove();

  const el = document.createElement('div');
  el.id = 'kazak-hint-box';
  el.style.cssText = [
    'position:fixed',
    'pointer-events:none',
    'z-index:2147483641',
    'display:flex',
    'align-items:center',
    'gap:8px',
    'background:rgba(15,17,23,0.92)',
    'color:#f1f5f9',
    'border:1px solid rgba(225,29,72,0.42)',
    'border-radius:8px',
    'padding:6px 10px',
    'font-family:"Segoe UI",system-ui,monospace',
    'font-size:13px',
    'font-weight:600',
    'line-height:1.35',
    'letter-spacing:0.2px',
    'box-shadow:0 4px 14px rgba(0,0,0,0.42)',
    'white-space:nowrap',
    'user-select:none',
  ].join(';');
  document.body.appendChild(el);
  hintBox = el;
  return el;
}

function clearHintBox() {
  if (hintBox) {
    hintBox.remove();
    hintBox = null;
  } else {
    document.getElementById('kazak-hint-box')?.remove();
  }
}

function renderHintBox(hint, boardRect) {
  if (!hint || (!hint.text && !hint.brilliantText)) {
    clearHintBox();
    return;
  }

  const box = ensureHintBox();
  box.textContent = '';

  const hasBrilliant = !!(hint.brilliant || hint.brilliantText);
  box.style.borderColor = hasBrilliant
    ? 'rgba(168,85,247,0.72)'
    : 'rgba(225,29,72,0.45)';

  box.appendChild(createHintEmblem());

  const lines = document.createElement('div');
  lines.style.minWidth = '0';

  if (hint.text) {
    const primary = document.createElement('div');
    primary.textContent = hint.brilliant ? `✨ ${hint.text}` : hint.text;
    primary.style.color = hint.brilliant ? SettingsHelper.BRILLIANT_COLOR : '#86efac';
    lines.appendChild(primary);
  }

  if (hint.brilliantText) {
    const secondary = document.createElement('div');
    secondary.textContent = `✨ ${hint.brilliantText}`;
    secondary.style.color = SettingsHelper.BRILLIANT_COLOR;
    secondary.style.marginTop = '2px';
    lines.appendChild(secondary);
  }

  if (hint.openingText) {
    const opening = document.createElement('div');
    opening.className = 'kazak-hint-opening';
    opening.textContent = hint.openingText;
    opening.style.cssText = [
      'font-size:11px',
      'font-weight:500',
      'color:#94a3b8',
      'margin-top:2px',
      'max-width:220px',
      'overflow:hidden',
      'text-overflow:ellipsis',
      'white-space:nowrap',
    ].join(';');
    lines.appendChild(opening);
  }

  box.appendChild(lines);

  const measured = box.getBoundingClientRect();
  const pos = SettingsHelper.pickHintCorner(
    boardRect,
    { width: window.innerWidth, height: window.innerHeight },
    { width: measured.width || 140, height: measured.height || 34 },
    14
  );
  box.style.left = `${Math.round(pos.left)}px`;
  box.style.top  = `${Math.round(pos.top)}px`;
}

function clearOverlay() {
  clearArrows();
  clearHintBox();
}

// ─────────────────────────────────────────────────────────────
// POLL /latest -> apply live settings & draw for user's moves
// ─────────────────────────────────────────────────────────────
async function pollAndDraw() {
  if (!isEnabled || !ctxOk()) return;

  try {
    const response = await new Promise((resolve, reject) => {
      if (!ctxOk()) { reject(new Error('Extension context invalidated')); return; }
      chrome.runtime.sendMessage({ type: 'LATEST_REQUEST' }, res => {
        if (chrome.runtime.lastError) {
          reject(new Error(chrome.runtime.lastError.message));
        } else {
          resolve(res);
        }
      });
    });

    if (!response || response.status === 204 || response.error || !response.data) return;
    applyAnalysis(response.data, false);
  } catch (_) {}
}

// Reposition arrows / compact hint box cleanly when viewport resizes
window.addEventListener('resize', () => {
  if (!isEnabled || !lastAnalysis) return;
  clearTimeout(resizeTimer);
  resizeTimer = setTimeout(() => {
    if (isEnabled && lastAnalysis) applyAnalysis(lastAnalysis, true);
  }, 150);
});

// ─────────────────────────────────────────────────────────────
// CORE: board changed -> read & send FEN
// ─────────────────────────────────────────────────────────────
function onBoardChanged() {
  if (!isEnabled || !ctxOk()) return;
  clearTimeout(debounceTimer);
  debounceTimer = setTimeout(() => {
    const result = readBoard();
    if (!result) return;

    const activeColor   = getActiveColor();
    const isWhiteBottom = !isBoardFlipped();
    const fen           = toFen(result.grid, activeColor);

    if (fen === lastFen && lastSentOk) return;
    lastFen = fen;
    lastSentOk = false;

    console.log(`[kazak] FEN | active=${activeColor} | user=${getUserColor()} | flipped=${isBoardFlipped()} | ply=${getPlyCount()}`);
    sendFen(fen, isWhiteBottom);
    safeSend({ type: 'FEN_UPDATE', fen });
  }, DEBOUNCE_MS);
}

// ─────────────────────────────────────────────────────────────
// MutationObserver: watch board DOM for changes
// ─────────────────────────────────────────────────────────────
function attachObserver() {
  boardObserver?.disconnect();
  ancestorObservers.forEach(obs => obs.disconnect());
  ancestorObservers = [];

  const boardEl = getBoard();
  if (!boardEl) return false;

  const root = boardEl.shadowRoot || boardEl;
  boardObserver = new MutationObserver(() => {
    if (!ctxOk()) { boardObserver?.disconnect(); boardObserver = null; return; }
    const ply = getPlyCount();
    checkNewGame(ply);
    lastPlyCount = ply;
    onBoardChanged();
  });
  boardObserver.observe(root, {
    childList: true, subtree: true,
    attributes: true, attributeFilter: ['class']
  });

  // Also watch the board and parents for orientation/flipped class changes
  let el = boardEl;
  while (el && el !== document.body) {
    const observer = new MutationObserver(() => {
      if (!ctxOk()) { observer.disconnect(); return; }
      onBoardChanged();
    });
    observer.observe(el, { attributes: true, attributeFilter: ['class'] });
    ancestorObservers.push(observer);
    el = el.parentElement;
  }

  return true;
}

// ─────────────────────────────────────────────────────────────
// Message handler (synchronous replies; do not return true)
// ─────────────────────────────────────────────────────────────
chrome.runtime.onMessage.addListener((msg, _sender, reply) => {
  try {
    if (msg?.type === 'TOGGLE') {
      isEnabled = !!msg.enabled;
      if (!isEnabled) {
        lastFen = '';
        lastRenderSig = '';
        lastAnalysis = null;
        clearOverlay();
        safeSend({ type: 'CLEAR_BADGE' });
      } else {
        lastFen = '';
        lastRenderSig = '';
        onBoardChanged();
        pollAndDraw();
      }
      reply({ ok: true, isEnabled });
    } else if (msg?.type === 'GET_STATUS') {
      const r = readBoard();
      reply({
        isEnabled, lastFen,
        boardDetected : !!r,
        pieceCount    : r?.placed ?? 0,
        flipped       : isBoardFlipped(),
        userColor     : getUserColor(),
        activeColor   : getActiveColor(),
        isUserTurn    : isUserTurn(),
        plyCount      : getPlyCount(),
        settings      : currentSettings,
      });
    }
  } catch (_) {}
  return false;
});

// ─────────────────────────────────────────────────────────────
// START — with retry if board not found yet
// ─────────────────────────────────────────────────────────────
let startAttempts = 0;

function start() {
  if (!ctxOk()) return;
  startAttempts++;

  const boardEl = getBoard();
  if (!boardEl || boardEl.tagName === 'DIV') {
    if (startAttempts < 30) {
      console.log(`[kazak] Board not ready (attempt ${startAttempts}), retrying in 2s...`);
      setTimeout(start, 2000);
      return;
    }
    console.log('[kazak] Giving up waiting for wc-chess-board, using fallback');
  }

  attachObserver();
  safeInterval(pollAndDraw, DRAW_MS);

  // Fallback poll every 2s
  safeInterval(() => {
    if (!_cachedBoard || _cachedBoard.tagName === 'DIV') {
      const newBoard = document.querySelector('wc-chess-board') || document.querySelector('chess-board');
      if (newBoard && newBoard !== _cachedBoard) {
        _cachedBoard = newBoard;
        console.log(`[kazak] Found board: ${newBoard.tagName}, re-attaching observer`);
        attachObserver();
      }
    }

    if (!boardObserver) attachObserver();
    const result = readBoard();
    if (!result) return;
    const fen = toFen(result.grid, getActiveColor());
    if (fen !== lastFen || !lastSentOk) onBoardChanged();
  }, 2000);

  const flipped = isBoardFlipped();
  console.log(
    `[kazak] Started | site=${location.hostname}` +
    ` | board=${boardEl?.tagName ?? 'NOT FOUND'}` +
    ` | flipped=${flipped} | userColor=${getUserColor()}` +
    ` | ply=${getPlyCount()}`
  );
}

setTimeout(start, 2000);
