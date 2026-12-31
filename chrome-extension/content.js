/**
 * kazak — Content Script (strictly passive read-only board observer & overlay renderer)
 *
 * - Reads board DOM and game metadata passively on Chess.com and Lichess
 * - Detects board orientation safely via classList.contains
 * - Sends FEN + gameMeta updates through background service worker proxy
 * - Bullet 1-minute fast-path: 18ms observer debounce + 0ms instant SVG redraw
 * - Supports arrow themes (classic / high-contrast / colorblind), arrowOpacity,
 *   dashed opponent threat arrow, compact hint, and brilliant (#a855f7) highlight
 */

const DRAW_MS = 1000;

const SettingsHelper = globalThis.KazakSettings;

let isEnabled         = true;
let isFocusHidden     = false;
let currentGamePhase  = 'lobby';
let currentGameResult = '*';
let lastFen           = '';
let lastPlyCount      = -1;
let lastHref          = location.href;
let lastGameSnapshot  = null;
let lastRenderSig     = '';
let lastAnalysis      = null;
let lastSentOk        = true;
let lastSentGamePhase = '';
let lastSentGameResult = '*';
let lastSentMoveCount = -1;
let lastSentTimeTroubleTurbo = false;
let currentSettings   = SettingsHelper.normalizeSettings(null);
let arrowSvg          = null;
let hintBox           = null;
let focusToast        = null;
let focusToastTimer   = null;
let debounceTimer     = null;
let resizeTimer       = null;
let phaseMutTimer     = null;
let boardObserver     = null;
let pagePhaseObserver = null;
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
// PLATFORM & PASSIVE METADATA SCRAPING
// ─────────────────────────────────────────────────────────────
function detectPlatform() {
  const host = (location.hostname || '').toLowerCase();
  if (host === 'chess.com' || host.endsWith('.chess.com')) return 'chess.com';
  if (host === 'lichess.org' || host.endsWith('.lichess.org')) return 'lichess';
  return null;
}

function isVisibleEl(el) {
  if (!el) return false;
  try {
    const st = window.getComputedStyle(el);
    if (st.display === 'none' || st.visibility === 'hidden' || st.opacity === '0') return false;
  } catch (_) {}
  return true;
}

function parseRatingText(raw, requireParens = false) {
  if (typeof raw !== 'string') return null;
  const m = requireParens
    ? raw.match(/\((\d{3,4})\??\)/)
    : raw.match(/\b(\d{3,4})\b/);
  if (!m) return null;
  const val = parseInt(m[1], 10);
  return (val >= 100 && val <= 4000) ? val : null;
}

function makePlayerInfo(platform, rawName, rawHrefOrSlug, rating, isBot = false) {
  const displayName = SettingsHelper.cleanDisplayName(rawName);
  let slug = SettingsHelper.extractProfileSlug(rawHrefOrSlug);
  if (!slug && !isBot && displayName) {
    slug = SettingsHelper.extractProfileSlug(displayName);
  }
  return {
    username: displayName,
    rating: typeof rating === 'number' && Number.isFinite(rating) ? rating : null,
    profileUrl: slug ? SettingsHelper.buildProfileUrl(platform, slug) : null,
  };
}

function isChessComBotContainer(container) {
  if (!container) return false;
  if (container.querySelector('.bot-name, [data-cy="bot-tagline"], [class*="bot-component"]')) {
    return true;
  }
  const titleBadge = container.querySelector('.user-chess-title, [data-cy="user-chess-title"], .cc-user-title-component');
  if (titleBadge && /\bBOT\b/i.test(titleBadge.textContent || '')) {
    return true;
  }
  return false;
}

function scrapeChessComPlayerFromContainer(container) {
  if (!container) return { name: '', href: '', rating: null, isBot: false };
  const nameEl =
    container.querySelector('[data-test-element="user-tagline-username"]') ||
    container.querySelector('[data-cy="user-tagline-username"]') ||
    container.querySelector('.cc-user-username-component') ||
    container.querySelector('.user-username-component') ||
    container.querySelector('.bot-name') ||
    container.querySelector('a[href*="/member/"]') ||
    container.querySelector('.user-tagline-component a, .user-tagline-component span') ||
    container.querySelector('.player-tagline a, .player-tagline span');

  const linkEl = container.querySelector('a[href*="/member/"]') || (nameEl?.tagName === 'A' ? nameEl : null);
  const href = linkEl?.getAttribute?.('href') || '';
  const name = nameEl ? (nameEl.textContent || '') : '';
  const isBot = isChessComBotContainer(container);

  const ratingEl =
    container.querySelector('[data-test-element="user-tagline-rating"]') ||
    container.querySelector('[data-cy="user-tagline-rating"]') ||
    container.querySelector('.cc-user-rating-white, .cc-user-rating-black') ||
    container.querySelector('.user-tagline-rating, [class*="user-tagline-rating"]') ||
    container.querySelector('.bot-rating, .rating');
  const rating = ratingEl
    ? parseRatingText(ratingEl.textContent || '', false)
    : parseRatingText(container.textContent || '', true);

  return { name, href, rating, isBot };
}

function extractClockFromEl(el) {
  if (!el || !isVisibleEl(el)) return null;
  const inner = el.matches?.('[data-cy="clock-time"], .clock-time-monospace, .time')
    ? el
    : (el.querySelector?.('[data-cy="clock-time"], .clock-time-monospace, .time') || el);
  return SettingsHelper.parseClockSeconds(inner.textContent || '');
}

function scrapeChessComClocks(topContainer, bottomContainer, userColor) {
  let topClockEl =
    topContainer?.querySelector('[data-cy="clock-time"], .clock-time-monospace, .clock-component') ||
    document.querySelector('#board-layout-player-top [data-cy="clock-time"], #board-layout-player-top .clock-time-monospace, #board-layout-player-top .clock-component, .clock-top [data-cy="clock-time"], .clock-top .clock-time-monospace, .clock-top.clock-component, .clock-top');
  let bottomClockEl =
    bottomContainer?.querySelector('[data-cy="clock-time"], .clock-time-monospace, .clock-component') ||
    document.querySelector('#board-layout-player-bottom [data-cy="clock-time"], #board-layout-player-bottom .clock-time-monospace, #board-layout-player-bottom .clock-component, .clock-bottom [data-cy="clock-time"], .clock-bottom .clock-time-monospace, .clock-bottom.clock-component, .clock-bottom');

  if (!topClockEl || !bottomClockEl) {
    const allClocks = document.querySelectorAll('.clock-component, [data-cy="clock-time"], .clock-time-monospace');
    if (allClocks.length >= 2) {
      topClockEl = topClockEl || allClocks[0];
      bottomClockEl = bottomClockEl || allClocks[allClocks.length - 1];
    }
  }

  const topSec = extractClockFromEl(topClockEl);
  const bottomSec = extractClockFromEl(bottomClockEl);
  return {
    whiteClockSeconds: userColor === 'w' ? bottomSec : topSec,
    blackClockSeconds: userColor === 'w' ? topSec : bottomSec,
  };
}

function scrapeLichessClocks(userColor) {
  const whiteExplicit = document.querySelector('.rclock-white .time, .rclock-white');
  const blackExplicit = document.querySelector('.rclock-black .time, .rclock-black');
  if (whiteExplicit || blackExplicit) {
    return {
      whiteClockSeconds: extractClockFromEl(whiteExplicit),
      blackClockSeconds: extractClockFromEl(blackExplicit),
    };
  }

  const topSec = extractClockFromEl(document.querySelector('.rclock-top .time, .rclock-top'));
  const bottomSec = extractClockFromEl(document.querySelector('.rclock-bottom .time, .rclock-bottom'));
  return {
    whiteClockSeconds: userColor === 'w' ? bottomSec : topSec,
    blackClockSeconds: userColor === 'w' ? topSec : bottomSec,
  };
}

function scrapeChessComGameOver(userColor, players) {
  const candidates = [
    document.querySelector('.game-over-modal-content'),
    document.querySelector('[data-cy="game-over-modal"]'),
    document.querySelector('.game-over-header-component'),
    document.querySelector('.game-over-header-header'),
    document.querySelector('.board-modal-container-container .header-title-component'),
    document.querySelector('.result-row'),
    document.querySelector('.move-list-result'),
  ];

  let hasGameOverBanner = false;
  let gameResult = '*';

  for (const el of candidates) {
    if (!el || !isVisibleEl(el)) continue;
    const text = (el.textContent || '').trim();
    if (!text) continue;
    hasGameOverBanner = true;
    const parsed = SettingsHelper.normalizeGameResult(text, userColor, players);
    if (parsed !== '*') {
      gameResult = parsed;
      break;
    }
  }

  if (gameResult === '*') {
    const titleEl = document.querySelector('.header-title-component');
    if (titleEl && isVisibleEl(titleEl)) {
      const parsed = SettingsHelper.normalizeGameResult(titleEl.textContent || '', userColor, players);
      if (parsed !== '*') {
        gameResult = parsed;
        hasGameOverBanner = true;
      }
    }
  }

  if (gameResult === '*') {
    const modalContainer = document.querySelector('.board-modal-container-container');
    if (modalContainer && isVisibleEl(modalContainer)) {
      const parsed = SettingsHelper.normalizeGameResult(modalContainer.textContent || '', userColor, players);
      if (parsed !== '*') {
        gameResult = parsed;
        hasGameOverBanner = true;
      }
    }
  }

  return { gameResult, hasGameOverBanner };
}

function scrapeChessComMeta(userColor) {
  let topContainer = document.querySelector('#board-layout-player-top');
  let bottomContainer = document.querySelector('#board-layout-player-bottom');

  if (!topContainer || !bottomContainer) {
    const rows = document.querySelectorAll('.player-component, .player-row-component, .user-tagline-component');
    if (rows.length >= 2) {
      topContainer = topContainer || rows[0];
      bottomContainer = bottomContainer || rows[rows.length - 1];
    }
  }

  const top = scrapeChessComPlayerFromContainer(topContainer);
  const bottom = scrapeChessComPlayerFromContainer(bottomContainer);

  const isComputerRoute = /^\/(?:play|game)\/computer/i.test(location.pathname || '');
  if (isComputerRoute) {
    if (top && !top.href) top.isBot = true;
    if (bottom && !bottom.href) bottom.isBot = true;
  }

  const whiteRaw = userColor === 'w' ? bottom : top;
  const blackRaw = userColor === 'w' ? top : bottom;

  const whitePlayer = makePlayerInfo('chess.com', whiteRaw.name, whiteRaw.href, whiteRaw.rating, whiteRaw.isBot);
  const blackPlayer = makePlayerInfo('chess.com', blackRaw.name, blackRaw.href, blackRaw.rating, blackRaw.isBot);

  const { gameResult, hasGameOverBanner } = scrapeChessComGameOver(userColor, {
    whiteName: whitePlayer.username,
    blackName: blackPlayer.username,
  });

  const clocks = scrapeChessComClocks(topContainer, bottomContainer, userColor);

  // Time control
  let timeControl = null;
  const tcEl =
    document.querySelector('[data-cy="game-time-control"]') ||
    document.querySelector('.live-game-start-component') ||
    document.querySelector('.game-over-header-subtitle');
  const tcMatch = (tcEl?.textContent || '').match(/\b(\d+\s*(?:\+\s*\d+|min|m))\b/i);
  if (tcMatch) {
    timeControl = tcMatch[1].replace(/\s+/g, '');
  } else {
    const clockEl = document.querySelector('.clock-component, [data-cy="clock-time"], .clock-time-monospace');
    const clockText = (clockEl?.textContent || '').trim();
    if (/^\d{1,2}:\d{2}/.test(clockText)) timeControl = clockText;
  }

  const botPickerEl = document.querySelector(
    '.bot-selection-component, .bot-selection-scroll, [data-cy="bot-selection"], [class*="bot-selection"], [data-cy="choose-bot-button"]'
  );
  const moveListEl = document.querySelector(
    'wc-simple-move-list, vertical-move-list, .move-list-component, .play-controller-moves-container'
  );

  return {
    whitePlayer,
    blackPlayer,
    gameResult,
    hasGameOverBanner,
    hasBotPickerOpen: isVisibleEl(botPickerEl) && !isVisibleEl(moveListEl),
    hasMoveListDom: isVisibleEl(moveListEl),
    whiteClockSeconds: clocks.whiteClockSeconds,
    blackClockSeconds: clocks.blackClockSeconds,
    timeControl,
  };
}

function scrapeLichessPlayerFromContainer(container) {
  if (!container) return { name: '', href: '', rating: null, isBot: false };
  const linkEl = container.querySelector('a.user-link, .user-link, a[href*="/@/"], .name');
  const href = linkEl?.getAttribute?.('href') || linkEl?.getAttribute?.('data-href') || '';
  const name = linkEl ? (linkEl.textContent || '') : (container.querySelector('.user')?.textContent || '');
  const titleEl = container.querySelector('.utitle');
  const isBot = !!(titleEl && /\bBOT\b/i.test(titleEl.textContent || '')) || /stockfish\s+level/i.test(name);
  const ratingEl = container.querySelector('rating');
  const rating = ratingEl
    ? parseRatingText(ratingEl.textContent || '', false)
    : parseRatingText(container.textContent || '', true);
  return { name, href, rating, isBot };
}

function scrapeLichessMeta(userColor) {
  let whiteRaw = null;
  let blackRaw = null;

  const topEl = document.querySelector('.ruser-top');
  const bottomEl = document.querySelector('.ruser-bottom');
  if (topEl || bottomEl) {
    const top = scrapeLichessPlayerFromContainer(topEl);
    const bottom = scrapeLichessPlayerFromContainer(bottomEl);
    whiteRaw = userColor === 'w' ? bottom : top;
    blackRaw = userColor === 'w' ? top : bottom;
  }

  const metaWhite = document.querySelector('.game__meta__players .player.white');
  const metaBlack = document.querySelector('.game__meta__players .player.black');
  if ((!whiteRaw?.name && metaWhite) || (!blackRaw?.name && metaBlack)) {
    const mw = scrapeLichessPlayerFromContainer(metaWhite);
    const mb = scrapeLichessPlayerFromContainer(metaBlack);
    if (!whiteRaw?.name) whiteRaw = mw;
    if (!blackRaw?.name) blackRaw = mb;
  }

  const whitePlayer = makePlayerInfo('lichess', whiteRaw?.name || '', whiteRaw?.href || '', whiteRaw?.rating, whiteRaw?.isBot);
  const blackPlayer = makePlayerInfo('lichess', blackRaw?.name || '', blackRaw?.href || '', blackRaw?.rating, blackRaw?.isBot);
  const players = { whiteName: whitePlayer.username, blackName: blackPlayer.username };

  let gameResult = '*';
  let hasGameOverBanner = false;
  const resultWrap = document.querySelector('.result-wrap');
  if (resultWrap && isVisibleEl(resultWrap) && (resultWrap.textContent || '').trim()) {
    hasGameOverBanner = true;
    gameResult = SettingsHelper.normalizeGameResult(resultWrap.textContent || '', userColor, players);
  }
  if (gameResult === '*') {
    const metaStatus = document.querySelector('.game__meta .result, .game__meta .status');
    if (metaStatus && isVisibleEl(metaStatus)) {
      const txt = (metaStatus.textContent || '').trim();
      const parsed = SettingsHelper.normalizeGameResult(txt, userColor, players);
      if (parsed !== '*') {
        gameResult = parsed;
        hasGameOverBanner = true;
      } else if (/\b(?:aborted|checkmate|resigned|time\s*out|stalemate|draw|victorious|won|hết\s+giờ|chiếu\s+hết|đầu\s+hàng|hủy)\b/i.test(txt)) {
        hasGameOverBanner = true;
      }
    }
  }

  const clocks = scrapeLichessClocks(userColor);

  let timeControl = null;
  const setupEl = document.querySelector('.game__meta .setup, .game__meta__infos .header .setup');
  const tcMatch = (setupEl?.textContent || '').match(/\b(\d+(?:\/2|\/4)?\s*\+\s*\d+)\b/);
  if (tcMatch) {
    timeControl = tcMatch[1].replace(/\s+/g, '');
  }

  const moveListEl = document.querySelector('l4x, rml, .rmoves, .replay');

  return {
    whitePlayer,
    blackPlayer,
    gameResult,
    hasGameOverBanner,
    hasBotPickerOpen: false,
    hasMoveListDom: isVisibleEl(moveListEl),
    whiteClockSeconds: clocks.whiteClockSeconds,
    blackClockSeconds: clocks.blackClockSeconds,
    timeControl,
  };
}

function readCleanMoveNodeText(el) {
  if (!el) return '';
  const target = el.querySelector?.('.node-highlight-content') || el;
  let out = '';
  for (const child of target.childNodes || []) {
    if (child.nodeType === Node.TEXT_NODE) {
      out += child.nodeValue || '';
    } else if (child.nodeType === Node.ELEMENT_NODE) {
      const cls = typeof child.className === 'string' ? child.className : '';
      if (/\b(?:move-time|time|clock|glyph|eval)\b/i.test(cls)) continue;
      out += child.textContent || '';
    }
  }
  return out || (target.textContent || '');
}

function scrapeMoveHistorySan(platform) {
  const sanList = [];
  try {
    if (platform === 'chess.com') {
      let nodes = Array.from(
        document.querySelectorAll('wc-simple-move-list .main-line-row .node, vertical-move-list .main-line-row .node, .main-line-row .node')
      );

      if (nodes.length === 0) {
        const plyEls = Array.from(
          document.querySelectorAll('wc-simple-move-list [data-ply], vertical-move-list [data-ply], .move-list [data-ply], [data-ply]')
        ).filter(el => !el.querySelector('[data-ply]') && !el.closest('.variation, .sub-line'));

        if (plyEls.length > 0) {
          const seenPlies = new Set();
          plyEls.sort((a, b) => {
            const pa = parseInt(a.getAttribute('data-ply') || '0', 10);
            const pb = parseInt(b.getAttribute('data-ply') || '0', 10);
            return pa - pb;
          });
          nodes = plyEls.filter(el => {
            const p = el.getAttribute('data-ply');
            if (!p || seenPlies.has(p)) return false;
            seenPlies.add(p);
            return true;
          });
        }
      }

      if (nodes.length === 0) {
        nodes = Array.from(
          document.querySelectorAll('wc-simple-move-list .node, vertical-move-list .node, .move-list .node, .play-controller-scrollable .node')
        ).filter(el => !el.querySelector('.node') && !el.closest('.variation, .sub-line'));
      }

      for (const node of nodes) {
        const contentEl = node.querySelector?.('.node-highlight-content') || node;
        const figEl = contentEl.querySelector?.('[data-figurine]') || node.querySelector?.('[data-figurine]');
        const fig = figEl?.getAttribute?.('data-figurine') || '';
        const rawText = readCleanMoveNodeText(contentEl);
        const san = SettingsHelper.extractSanFromMoveNode(rawText, fig);
        if (san) sanList.push(san);
      }
      return sanList;
    }

    if (platform === 'lichess') {
      let nodes = Array.from(document.querySelectorAll('l4x kwdb, kwdb'))
        .filter(el => !el.closest('lines, interrupt, .variation'));

      if (nodes.length === 0) {
        nodes = Array.from(document.querySelectorAll('rml d, lila-move-list move, .moves m, .moves u'))
          .filter(el => !el.closest('lines, interrupt, .variation'));
      }

      if (nodes.length === 0) {
        const l4x = document.querySelector('l4x');
        if (l4x) {
          nodes = Array.from(l4x.children).filter(
            el => !['I5Z', 'INTERRUPT', 'LINES'].includes(el.tagName)
          );
        }
      }

      for (const node of nodes) {
        const fig = node.getAttribute?.('data-figurine') || node.querySelector?.('[data-figurine]')?.getAttribute?.('data-figurine') || '';
        const san = SettingsHelper.extractSanFromMoveNode(node.textContent || '', fig);
        if (san) sanList.push(san);
      }
      return sanList;
    }
  } catch (_) {}
  return sanList;
}

function parseSquareNameFromEl(el) {
  if (!el) return null;
  const cgKey = el.getAttribute?.('cg-key');
  if (cgKey && /^[a-h][1-8]$/.test(cgKey)) return cgKey;

  const classes = Array.from(el.classList || []);
  const sqCls = classes.find(c => c.startsWith('square-'));
  if (!sqCls) return null;
  const sq = sqCls.slice(7);
  if (/^\d{2}$/.test(sq)) {
    const fi = parseInt(sq[0], 10) - 1;
    const ri = parseInt(sq[1], 10);
    if (fi >= 0 && fi <= 7 && ri >= 1 && ri <= 8) {
      return `${String.fromCharCode(97 + fi)}${ri}`;
    }
  } else if (/^[a-h][1-8]$/.test(sq)) {
    return sq;
  }
  return null;
}

function scrapeLastMoveUci(grid) {
  try {
    const board = getBoard();
    if (!board) return null;
    const root = board.shadowRoot || board;
    const highlights = Array.from(
      root.querySelectorAll('.highlight[class*="square-"], square.last-move[cg-key]')
    );
    if (highlights.length !== 2) return null;

    const sqA = parseSquareNameFromEl(highlights[0]);
    const sqB = parseSquareNameFromEl(highlights[1]);
    if (!sqA || !sqB || sqA === sqB) return null;

    if (grid) {
      const hasPiece = (sq) => {
        const fi = sq.charCodeAt(0) - 97;
        const ri = parseInt(sq[1], 10) - 1;
        return grid[7 - ri]?.[fi] && grid[7 - ri][fi] !== '.';
      };
      const aHas = hasPiece(sqA);
      const bHas = hasPiece(sqB);
      if (aHas && !bHas) return `${sqB}${sqA}`;
      if (bHas && !aHas) return `${sqA}${sqB}`;
    }
    return null;
  } catch (_) {
    return null;
  }
}

function resetGameState() {
  lastFen = '';
  lastRenderSig = '';
  lastAnalysis = null;
  lastSentOk = true;
  lastSentGamePhase = '';
  lastSentGameResult = '*';
  lastSentMoveCount = -1;
  lastSentTimeTroubleTurbo = false;
  if (ctxOk()) {
    chrome.runtime.sendMessage({ type: 'RESET_REQUEST' }).catch(() => {});
    chrome.runtime.sendMessage({ type: 'CLEAR_BADGE' }).catch(() => {});
  }
  clearOverlay();
}

function scrapeLiveDomState(userColor, isStartposFallback = false) {
  const platform = detectPlatform();
  const externalGameId = SettingsHelper.extractGameIdFromUrl(location.href);
  const moveHistorySan = scrapeMoveHistorySan(platform);
  const plyCount = moveHistorySan.length || getPlyCount();

  let scraped = {
    whitePlayer: { username: '', rating: null, profileUrl: null },
    blackPlayer: { username: '', rating: null, profileUrl: null },
    gameResult: '*',
    hasGameOverBanner: false,
    hasBotPickerOpen: false,
    hasMoveListDom: moveHistorySan.length > 0,
    whiteClockSeconds: null,
    blackClockSeconds: null,
    timeControl: null,
  };
  try {
    if (platform === 'chess.com') scraped = scrapeChessComMeta(userColor);
    else if (platform === 'lichess') scraped = scrapeLichessMeta(userColor);
  } catch (_) {}

  const hasActiveClocks =
    typeof scraped.whiteClockSeconds === 'number' ||
    typeof scraped.blackClockSeconds === 'number';
  const hasMoveListDom = scraped.hasMoveListDom || moveHistorySan.length > 0;

  const gamePhase = SettingsHelper.detectGamePhase({
    pathname: location.pathname || '/',
    externalGameId,
    plyCount,
    isStartpos: isStartposFallback,
    gameResult: scraped.gameResult,
    hasGameOverBanner: scraped.hasGameOverBanner,
    hasBotPickerOpen: scraped.hasBotPickerOpen,
    hasMoveListDom,
    hasActiveClocks,
    whiteName: scraped.whitePlayer?.username || '',
    blackName: scraped.blackPlayer?.username || '',
  });

  const userClockSeconds = userColor === 'w' ? scraped.whiteClockSeconds : scraped.blackClockSeconds;
  const timeTroubleTurbo = (
    gamePhase === 'playing' &&
    typeof userClockSeconds === 'number' &&
    userClockSeconds > 0 &&
    userClockSeconds < 15
  );

  currentGamePhase = gamePhase;
  currentGameResult = scraped.gameResult;

  return {
    platform,
    externalGameId,
    moveHistorySan,
    plyCount,
    scraped,
    gamePhase,
    userClockSeconds,
    timeTroubleTurbo,
  };
}

function refreshLiveGamePhase() {
  const userColor = getUserColor();
  const isStartpos = lastFen ? SettingsHelper.isStartPositionFen(lastFen) : (getPlyCount() === 0);
  return scrapeLiveDomState(userColor, isStartpos);
}

function collectGameMeta(fen, userColor, grid, liveState) {
  const isStartpos = SettingsHelper.isStartPositionFen(fen);
  const state = liveState || scrapeLiveDomState(userColor, isStartpos);
  const plyCount = state.plyCount;

  const currSnapshot = {
    externalGameId: state.externalGameId,
    moveCount: plyCount,
    userColor,
    fen,
    isStartpos,
  };

  const isNewGame = SettingsHelper.detectNewGameTransition(lastGameSnapshot, currSnapshot);
  if (isNewGame) {
    resetGameState();
  }
  lastGameSnapshot = currSnapshot;
  lastHref = location.href;

  return {
    platform: state.platform,
    externalGameId: state.externalGameId,
    gamePhase: state.gamePhase,
    whitePlayer: state.scraped.whitePlayer,
    blackPlayer: state.scraped.blackPlayer,
    userColor,
    moveCount: plyCount,
    moveHistorySan: state.moveHistorySan,
    lastMoveUci: scrapeLastMoveUci(grid),
    gameResult: state.scraped.gameResult,
    timeControl: state.scraped.timeControl,
    whiteClockSeconds: state.scraped.whiteClockSeconds,
    blackClockSeconds: state.scraped.blackClockSeconds,
    timeTroubleTurbo: state.timeTroubleTurbo,
    isNewGame,
  };
}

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
  const nonEmptyCount = (nodeList) => {
    let count = 0;
    for (const el of nodeList) {
      if ((el.textContent || '').trim().length > 0 || el.querySelector?.('[data-figurine]')) count++;
    }
    return count;
  };

  // Method 1: [data-ply] elements (live games)
  const plyCount1 = nonEmptyCount(document.querySelectorAll('[data-ply]'));
  if (plyCount1 > 0) return plyCount1;

  // Method 1.5: Lichess move list elements
  const lichessCount = nonEmptyCount(document.querySelectorAll('l4x kwdb, kwdb, rml d, lila-move-list move, .moves u, .moves m'));
  if (lichessCount > 0) return lichessCount;

  // Method 2: .node elements in move list (live & bot games)
  const nodeCount = nonEmptyCount(document.querySelectorAll('wc-simple-move-list .node, .main-line-row .node, .move-list .node, .play-controller-scrollable .node'));
  if (nodeCount > 0) return nodeCount;

  // Method 3: Vertical move list nodes
  const vertCount = nonEmptyCount(document.querySelectorAll('vertical-move-list .node'));
  if (vertCount > 0) return vertCount;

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

function getCurrentPlyCount() {
  const san = scrapeMoveHistorySan(detectPlatform());
  return san.length || getPlyCount();
}

function getActiveColor() { return getCurrentPlyCount() % 2 === 0 ? 'w' : 'b'; }
function isUserTurn()     { return getActiveColor() === getUserColor(); }

// ─── Early new-game check on ply drop ──────────────────────────
function checkNewGame(ply) {
  if (lastPlyCount >= 4 && ply <= 1) {
    resetGameState();
    lastPlyCount = ply;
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

  return (placed >= 2 && SettingsHelper.hasValidKings(grid)) ? { grid, placed } : null;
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

  // STRICT OVERLAY GATE: never draw web arrows or #kazak-hint-box outside active 'playing' phase
  if (currentGamePhase !== 'playing') {
    clearOverlay();
    lastRenderSig = '';
    lastAnalysis = null;
    safeSend({ type: 'CLEAR_BADGE' });
    return;
  }

  const analysisTurn = (data.fen?.split(' ')[1]) || 'w';
  const userColor    = getUserColor();

  if (analysisTurn !== userColor) {
    clearOverlay();
    lastRenderSig = '';
    lastAnalysis = null;
    return;
  }

  lastAnalysis = data;

  if (isFocusHidden) {
    clearOverlay();
    lastRenderSig = '';
    return;
  }

  const flipped = isBoardFlipped();
  const sig = SettingsHelper.overlaySignature(data, currentSettings, flipped);
  if (!forceRedraw && sig === lastRenderSig) return;

  lastRenderSig = sig;

  const plan = SettingsHelper.planOverlay(data, currentSettings);
  if (plan.mode === 'none') {
    clearOverlay();
  } else if (plan.mode === 'arrows') {
    clearHintBox();
    const rect = getBoardRect();
    if (rect) drawArrows(plan.arrows, rect, flipped, plan.threatArrow, plan.instant);
    else clearArrows();
  } else if (plan.mode === 'hint') {
    clearArrows();
    renderHintBox(plan.hint, getBoardRect(), plan.instant);
  }

  if (data.bestMoves?.length || data.brilliantMove) {
    const eff = SettingsHelper.resolveEffectiveOverlaySettings(currentSettings);
    const userScore = typeof data.evaluation === 'number' ? data.evaluation : 0;
    const s = (Math.abs(userScore) / 100).toFixed(1);
    const hasBrilliant = !eff.effectiveBulletMode &&
      !!(data.brilliantMove && SettingsHelper.isUciMove(data.brilliantMove.move));
    safeSend({
      type: 'UPDATE_BADGE',
      text: `${userScore >= 0 ? '+' : '-'}${s}`,
      color: hasBrilliant ? SettingsHelper.BRILLIANT_COLOR : (userScore >= 0 ? '#22c55e' : '#ef4444'),
      analysis: { ...data, evaluation: userScore, settings: currentSettings }
    });
  }
}

// ─── Send FEN + gameMeta to backend via background proxy ───────
async function sendFen(fen, isWhiteBottom, gameMeta) {
  for (let attempt = 0; attempt < 4; attempt++) {
    try {
      const response = await new Promise((resolve, reject) => {
        if (!ctxOk()) { reject(new Error('Extension context invalidated')); return; }
        chrome.runtime.sendMessage({
          type: 'ANALYZE_REQUEST',
          fen,
          bbox: getBoardBbox(),
          isWhiteBottom,
          gameMeta,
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

      if (response.status === 429 || response.status === 503) {
        await new Promise(r => setTimeout(r, 1000 * (attempt + 1)));
        continue;
      }

      if (response.networkError) {
        if (attempt < 3) {
          await new Promise(r => setTimeout(r, 400 * (attempt + 1)));
          continue;
        }
        console.warn('[kazak] Backend unreachable (retry pending):', response.error);
        lastSentOk = false;
        return;
      }

      if (response.status === 400) {
        // Transient DOM/FEN mismatch during board transition; wait for next stable mutation.
        console.warn('[kazak] Ignored transient invalid FEN (HTTP 400)');
        lastSentOk = false;
        return;
      }

      if (response.error) {
        console.warn('[kazak] Proxy analysis warning:', response.error);
        lastSentOk = false;
        return;
      }

      applyAnalysis(response.data, false);
      lastSentOk = true;
      return;
    } catch (e) {
      const msg = e?.message || String(e);
      if (!msg.includes('Extension context invalidated') &&
          !msg.includes('Could not establish connection') &&
          !msg.includes('Receiving end does not exist')) {
        console.warn('[kazak] sendFen retry:', msg);
      }
      await new Promise(r => setTimeout(r, 500));
    }
  }
  lastSentOk = false;
}

// ─────────────────────────────────────────────────────────────
// SVG ARROW OVERLAY (supports Arrow Themes, Opacity, Threat Arrow, Bullet 0ms)
// ─────────────────────────────────────────────────────────────
function ensureOverlay() {
  if (arrowSvg && document.body.contains(arrowSvg)) return arrowSvg;
  document.getElementById('ca-svg')?.remove();

  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.id = 'ca-svg';
  svg.style.cssText = 'position:fixed;top:0;left:0;width:100vw;height:100vh;pointer-events:none;z-index:2147483640;overflow:visible;';

  const defs = document.createElementNS(ns, 'defs');
  const markers = [];

  Object.values(SettingsHelper.ARROW_THEMES).forEach(theme => {
    theme.moves.forEach(st => markers.push([st.marker, st.color]));
    if (theme.threat) markers.push([theme.threat.marker, theme.threat.color]);
  });
  markers.push([SettingsHelper.BRILLIANT_STYLE.marker, SettingsHelper.BRILLIANT_COLOR]);

  markers.forEach(([id, col]) => {
    const mk = document.createElementNS(ns, 'marker');
    mk.setAttribute('id', id);
    mk.setAttribute('markerWidth', '8');
    mk.setAttribute('markerHeight', '6');
    mk.setAttribute('refX', '7');
    mk.setAttribute('refY', '3');
    mk.setAttribute('orient', 'auto');
    mk.setAttribute('markerUnits', 'strokeWidth');
    const p = document.createElementNS(ns, 'polygon');
    p.setAttribute('points', '0 0,8 3,0 6');
    p.setAttribute('fill', col);
    mk.appendChild(p);
    defs.appendChild(mk);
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

function paintSingleArrow(svg, arrow, rect, flipped, instant) {
  const mv = arrow?.move || '';
  if (mv.length < 4) return;
  const ns = 'http://www.w3.org/2000/svg';
  const from = sqXY(mv[0], mv[1], rect, flipped);
  const to   = sqXY(mv[2], mv[3], rect, flipped);

  const c = document.createElementNS(ns, 'circle');
  c.setAttribute('cx', from.x);
  c.setAttribute('cy', from.y);
  c.setAttribute('r', rect.width / 16 * (arrow.isThreat ? 0.42 : 0.48));
  c.setAttribute('fill', 'none');
  c.setAttribute('stroke', arrow.color);
  c.setAttribute('stroke-width', arrow.isThreat ? '2.5' : '3');
  c.setAttribute('stroke-opacity', String(Math.round(arrow.alpha * 70) / 100));
  if (arrow.isThreat) {
    c.setAttribute('stroke-dasharray', '4 3');
  }
  if (instant) {
    c.style.transition = 'none';
    c.style.animation = 'none';
  }
  svg.appendChild(c);

  const ln = document.createElementNS(ns, 'line');
  ln.setAttribute('x1', from.x);
  ln.setAttribute('y1', from.y);
  ln.setAttribute('x2', to.x);
  ln.setAttribute('y2', to.y);
  ln.setAttribute('stroke', arrow.color);
  ln.setAttribute('stroke-width', String(arrow.width));
  ln.setAttribute('stroke-opacity', String(arrow.alpha));
  ln.setAttribute('stroke-linecap', arrow.isThreat ? 'butt' : 'round');
  if (arrow.dashed || arrow.isThreat) {
    ln.setAttribute('stroke-dasharray', arrow.dasharray || '10 6');
  }
  ln.setAttribute('marker-end', `url(#${arrow.marker})`);
  if (instant) {
    ln.style.transition = 'none';
    ln.style.animation = 'none';
  }
  svg.appendChild(ln);
}

function drawArrows(arrows, rect, flipped, threatArrow, instant) {
  const svg = ensureOverlay();
  if (instant) {
    svg.style.transition = 'none';
    svg.style.animation = 'none';
    svg.dataset.bulletInstant = '1';
  } else {
    svg.style.transition = '';
    svg.style.animation = '';
    delete svg.dataset.bulletInstant;
  }

  clearArrows();

  // Paint opponent threat arrow underneath player arrows so it never collides visually
  if (threatArrow) {
    paintSingleArrow(svg, threatArrow, rect, flipped, !!instant);
  }

  // Paint secondary arrows first, best & brilliant arrows on top
  const ordered = [
    ...arrows.filter(a => !a.brilliant).reverse(),
    ...arrows.filter(a => a.brilliant),
  ];

  ordered.forEach((a) => paintSingleArrow(svg, a, rect, flipped, !!instant));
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

function renderHintBox(hint, boardRect, instant) {
  if (!hint || (!hint.text && !hint.brilliantText)) {
    clearHintBox();
    return;
  }

  const box = ensureHintBox();
  box.style.transition = instant ? 'none' : '';
  box.style.animation = instant ? 'none' : '';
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

function showFocusToast(message) {
  clearTimeout(focusToastTimer);
  if (!focusToast || !document.body.contains(focusToast)) {
    document.getElementById('kazak-focus-toast')?.remove();
    const el = document.createElement('div');
    el.id = 'kazak-focus-toast';
    el.style.cssText = [
      'position:fixed',
      'top:16px',
      'right:16px',
      'pointer-events:none',
      'user-select:none',
      'z-index:2147483646',
      'background:rgba(15,17,23,0.94)',
      'color:#f1f5f9',
      'border:1px solid rgba(225,29,72,0.52)',
      'border-radius:999px',
      'padding:6px 14px',
      'font-family:"Segoe UI",system-ui,sans-serif',
      'font-size:12px',
      'font-weight:600',
      'letter-spacing:0.2px',
      'box-shadow:0 4px 14px rgba(0,0,0,0.45)',
      'transition:opacity 0.2s ease',
      'opacity:1',
    ].join(';');
    document.body.appendChild(el);
    focusToast = el;
  }
  focusToast.textContent = message;
  focusToast.style.opacity = '1';
  focusToastTimer = setTimeout(() => {
    if (focusToast) {
      focusToast.remove();
      focusToast = null;
    }
  }, 1400);
}

// ─── Alt+K Instant Focus Hotkey (temporary web overlay hide/show) ───
window.addEventListener('keydown', (ev) => {
  if (!isEnabled || !ctxOk()) return;
  if (!ev.altKey || ev.ctrlKey || ev.metaKey || ev.code !== 'KeyK' || ev.repeat) return;

  const target = ev.target;
  const active = document.activeElement;
  for (const node of [target, active]) {
    if (!node) continue;
    const tag = (node.tagName || '').toUpperCase();
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || node.isContentEditable) {
      return;
    }
  }

  ev.preventDefault();
  isFocusHidden = !isFocusHidden;
  lastRenderSig = '';

  if (isFocusHidden) {
    clearOverlay();
    showFocusToast('kazak • Đã ẩn gợi ý web (Alt+K)');
  } else {
    refreshLiveGamePhase();
    if (currentGamePhase === 'playing') {
      if (lastAnalysis) applyAnalysis(lastAnalysis, true);
      else pollAndDraw();
    } else {
      clearOverlay();
    }
    showFocusToast('kazak • Đã hiện gợi ý web (Alt+K)');
  }
});

// ─────────────────────────────────────────────────────────────
// POLL /latest -> apply live settings & draw for user's moves
// ─────────────────────────────────────────────────────────────
async function pollAndDraw() {
  if (!isEnabled || !ctxOk()) return;

  const live = refreshLiveGamePhase();
  if (
    live.gamePhase !== lastSentGamePhase ||
    (live.scraped.gameResult !== '*' && live.scraped.gameResult !== lastSentGameResult) ||
    live.moveHistorySan.length !== lastSentMoveCount ||
    (live.timeTroubleTurbo && !lastSentTimeTroubleTurbo)
  ) {
    onBoardChanged();
  }

  // STRICT OVERLAY GATE
  if (currentGamePhase !== 'playing' || isFocusHidden) {
    clearOverlay();
    return;
  }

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
  if (!isEnabled || !lastAnalysis || currentGamePhase !== 'playing' || isFocusHidden) return;
  clearTimeout(resizeTimer);
  resizeTimer = setTimeout(() => {
    if (isEnabled && lastAnalysis && currentGamePhase === 'playing' && !isFocusHidden) {
      applyAnalysis(lastAnalysis, true);
    }
  }, 150);
});

// ─────────────────────────────────────────────────────────────
// CORE: board or lifecycle changed -> read & send FEN + gameMeta
// ─────────────────────────────────────────────────────────────
function onBoardChanged() {
  if (!isEnabled || !ctxOk()) return;
  const debounceMs = SettingsHelper.resolveObserverDebounceMs(currentSettings);
  clearTimeout(debounceTimer);
  debounceTimer = setTimeout(() => {
    const result = readBoard();
    if (!result) return;

    const isWhiteBottom = !isBoardFlipped();
    const userColor     = isWhiteBottom ? 'w' : 'b';
    const prelimFen     = toFen(result.grid, 'w');
    const isStartpos    = SettingsHelper.isStartPositionFen(prelimFen);
    const liveState     = scrapeLiveDomState(userColor, isStartpos);
    const plyCount      = liveState.plyCount;
    const activeColor   = plyCount % 2 === 0 ? 'w' : 'b';
    const fen           = toFen(result.grid, activeColor);
    const urlChanged    = location.href !== lastHref;

    if (currentGamePhase !== 'playing' || isFocusHidden) {
      clearOverlay();
    }

    const phaseChanged  = liveState.gamePhase !== lastSentGamePhase;
    const resultChanged = liveState.scraped.gameResult !== '*' && liveState.scraped.gameResult !== lastSentGameResult;
    const movesChanged  = liveState.moveHistorySan.length !== lastSentMoveCount;
    const turboActivated = liveState.timeTroubleTurbo && !lastSentTimeTroubleTurbo;

    if (
      fen === lastFen &&
      lastSentOk &&
      !urlChanged &&
      !phaseChanged &&
      !resultChanged &&
      !movesChanged &&
      !turboActivated
    ) {
      return;
    }

    const gameMeta = collectGameMeta(fen, userColor, result.grid, liveState);
    lastFen = fen;
    lastPlyCount = plyCount;
    lastSentGamePhase = gameMeta.gamePhase;
    lastSentGameResult = gameMeta.gameResult;
    lastSentMoveCount = gameMeta.moveHistorySan.length;
    lastSentTimeTroubleTurbo = gameMeta.timeTroubleTurbo;
    lastSentOk = false;

    console.log(
      `[kazak] FEN | phase=${gameMeta.gamePhase} | active=${activeColor} | user=${userColor}` +
      ` | ply=${plyCount} | result=${gameMeta.gameResult} | turbo=${gameMeta.timeTroubleTurbo}` +
      ` | debounce=${debounceMs}ms | newGame=${gameMeta.isNewGame}`
    );
    sendFen(fen, isWhiteBottom, gameMeta);
    safeSend({ type: 'FEN_UPDATE', fen, gameMeta });
  }, debounceMs);
}

// ─────────────────────────────────────────────────────────────
// MutationObserver: watch board DOM for changes
// ─────────────────────────────────────────────────────────────
const LIFECYCLE_MUTATION_SELECTOR = [
  '.game-over-modal-content',
  '[data-cy="game-over-modal"]',
  '.game-over-header-component',
  '.header-title-component',
  '.board-modal-container-container',
  '.result-row',
  '.move-list-result',
  '.result-wrap',
  '.game__meta .status',
  'wc-simple-move-list',
  'vertical-move-list',
  'l4x',
  'kwdb',
  '.bot-selection-component',
].join(',');

function nodeTouchesLifecycleDom(node) {
  if (!node || node.nodeType !== Node.ELEMENT_NODE) return false;
  if (node.id === 'ca-svg' || node.id === 'kazak-hint-box' || node.id === 'kazak-focus-toast') return false;
  return !!(node.matches?.(LIFECYCLE_MUTATION_SELECTOR) || node.querySelector?.(LIFECYCLE_MUTATION_SELECTOR));
}

function attachPagePhaseObserver() {
  if (pagePhaseObserver || !document.body) return;
  pagePhaseObserver = new MutationObserver((mutations) => {
    if (!ctxOk()) { pagePhaseObserver?.disconnect(); pagePhaseObserver = null; return; }
    let relevant = false;
    for (const m of mutations) {
      for (const n of m.addedNodes) {
        if (nodeTouchesLifecycleDom(n)) { relevant = true; break; }
      }
      if (relevant) break;
      for (const n of m.removedNodes) {
        if (nodeTouchesLifecycleDom(n)) { relevant = true; break; }
      }
      if (relevant) break;
    }
    if (!relevant) return;
    clearTimeout(phaseMutTimer);
    phaseMutTimer = setTimeout(() => {
      onBoardChanged();
    }, 80);
  });
  pagePhaseObserver.observe(document.body, { childList: true, subtree: true });
}

function attachObserver() {
  boardObserver?.disconnect();
  ancestorObservers.forEach(obs => obs.disconnect());
  ancestorObservers = [];
  attachPagePhaseObserver();

  const boardEl = getBoard();
  if (!boardEl) return false;

  const root = boardEl.shadowRoot || boardEl;
  boardObserver = new MutationObserver(() => {
    if (!ctxOk()) { boardObserver?.disconnect(); boardObserver = null; return; }
    const ply = getCurrentPlyCount();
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
      const live = refreshLiveGamePhase();
      reply({
        isEnabled,
        isFocusHidden,
        lastFen,
        boardDetected : !!r,
        pieceCount    : r?.placed ?? 0,
        flipped       : isBoardFlipped(),
        userColor     : getUserColor(),
        activeColor   : getActiveColor(),
        isUserTurn    : isUserTurn(),
        plyCount      : live.plyCount,
        gamePhase     : live.gamePhase,
        gameResult    : live.scraped.gameResult,
        timeTroubleTurbo: live.timeTroubleTurbo,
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

  // Fallback poll every 2s (also detects SPA URL changes / rematches)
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
    const live = refreshLiveGamePhase();
    const activeColor = live.plyCount % 2 === 0 ? 'w' : 'b';
    const fen = toFen(result.grid, activeColor);
    if (
      fen !== lastFen ||
      !lastSentOk ||
      location.href !== lastHref ||
      live.gamePhase !== lastSentGamePhase ||
      (live.scraped.gameResult !== '*' && live.scraped.gameResult !== lastSentGameResult) ||
      live.moveHistorySan.length !== lastSentMoveCount
    ) {
      onBoardChanged();
    }
  }, 2000);

  onBoardChanged();

  const flipped = isBoardFlipped();
  console.log(
    `[kazak] Started | site=${location.hostname}` +
    ` | board=${boardEl?.tagName ?? 'NOT FOUND'}` +
    ` | flipped=${flipped} | userColor=${getUserColor()}` +
    ` | ply=${getPlyCount()}`
  );
}

setTimeout(start, 2000);
