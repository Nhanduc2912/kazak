/**
 * kazak — pure display-settings, overlay & game-state helpers (no DOM, no chrome.* APIs).
 *
 * Loaded before content.js as a content script, by popup.html via <script>,
 * and loadable in Node (CommonJS / ESM default import via module.exports) for unit tests.
 */
(function (root) {
  'use strict';

  const BRILLIANT_COLOR = '#a855f7';
  const DEFAULT_BACKEND_PORT = 5000;
  const MIN_BACKEND_PORT = 1024;
  const MAX_BACKEND_PORT = 65535;
  const DEFAULT_OBSERVER_DEBOUNCE_MS = 100;
  const BULLET_OBSERVER_DEBOUNCE_MS = 18;
  const MIN_ARROW_OPACITY = 0.4;
  const MAX_ARROW_OPACITY = 1.0;
  const DEFAULT_ARROW_OPACITY = 0.85;
  const STARTPOS_PLACEMENT = 'rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR';

  const ARROW_THEMES = Object.freeze({
    classic: Object.freeze({
      label: 'Classic',
      moves: Object.freeze([
        Object.freeze({ color: '#10b981', width: 10, alpha: 0.90, alphaFactor: 1.00, marker: 'ca-classic-0' }),
        Object.freeze({ color: '#06b6d4', width: 7,  alpha: 0.68, alphaFactor: 0.76, marker: 'ca-classic-1' }),
        Object.freeze({ color: '#f59e0b', width: 5,  alpha: 0.48, alphaFactor: 0.56, marker: 'ca-classic-2' }),
      ]),
      threat: Object.freeze({
        color: '#EF4444',
        width: 7,
        alpha: 0.85,
        alphaFactor: 0.92,
        dasharray: '10 6',
        marker: 'ca-classic-t',
      }),
    }),
    'high-contrast': Object.freeze({
      label: 'High Contrast',
      moves: Object.freeze([
        Object.freeze({ color: '#a3e635', width: 10, alpha: 0.95, alphaFactor: 1.00, marker: 'ca-high-contrast-0' }),
        Object.freeze({ color: '#facc15', width: 7,  alpha: 0.80, alphaFactor: 0.84, marker: 'ca-high-contrast-1' }),
        Object.freeze({ color: '#ffffff', width: 5,  alpha: 0.65, alphaFactor: 0.70, marker: 'ca-high-contrast-2' }),
      ]),
      threat: Object.freeze({
        color: '#EF4444',
        width: 7,
        alpha: 0.92,
        alphaFactor: 0.96,
        dasharray: '10 6',
        marker: 'ca-high-contrast-t',
      }),
    }),
    colorblind: Object.freeze({
      label: 'Colorblind (Okabe-Ito)',
      moves: Object.freeze([
        Object.freeze({ color: '#0072B2', width: 10, alpha: 0.92, alphaFactor: 1.00, marker: 'ca-colorblind-0' }),
        Object.freeze({ color: '#E69F00', width: 7,  alpha: 0.78, alphaFactor: 0.82, marker: 'ca-colorblind-1' }),
        Object.freeze({ color: '#56B4E9', width: 5,  alpha: 0.62, alphaFactor: 0.66, marker: 'ca-colorblind-2' }),
      ]),
      threat: Object.freeze({
        color: '#D55E00',
        width: 7,
        alpha: 0.88,
        alphaFactor: 0.92,
        dasharray: '10 6',
        marker: 'ca-colorblind-t',
      }),
    }),
  });

  // Backward-compatible alias for classic move arrow styles
  const ARROW_STYLES = ARROW_THEMES.classic.moves;
  const BRILLIANT_STYLE = Object.freeze({
    color: BRILLIANT_COLOR,
    width: 9,
    alpha: 0.92,
    alphaFactor: 1.00,
    marker: 'cab',
  });

  const ENGINE_PRESETS = Object.freeze({
    bullet:   Object.freeze({ label: 'Bullet',   engineDepth: 9,  engineMoveTimeMs: 80,   engineMultiPv: 1 }),
    fast:     Object.freeze({ label: 'Fast',     engineDepth: 10, engineMoveTimeMs: 300,  engineMultiPv: 3 }),
    balanced: Object.freeze({ label: 'Balanced', engineDepth: 12, engineMoveTimeMs: 600,  engineMultiPv: 3 }),
    deep:     Object.freeze({ label: 'Deep',     engineDepth: 18, engineMoveTimeMs: 2000, engineMultiPv: 3 }),
    custom:   Object.freeze({ label: 'Custom',   engineDepth: 12, engineMoveTimeMs: 600,  engineMultiPv: 3 }),
  });

  const SKILL_PROFILES = Object.freeze({
    beginner: Object.freeze({ label: 'Beginner (~1350)', shortLabel: 'Beginner 1350', uciElo: 1350, limitStrength: true }),
    club:     Object.freeze({ label: 'Club (~1800)',     shortLabel: 'Club 1800',     uciElo: 1800, limitStrength: true }),
    master:   Object.freeze({ label: 'Master (~2200)',   shortLabel: 'Master 2200',   uciElo: 2200, limitStrength: true }),
    gm:       Object.freeze({ label: 'GM (~2600)',       shortLabel: 'GM 2600',       uciElo: 2600, limitStrength: true }),
    max:      Object.freeze({ label: 'Max (SF17)',       shortLabel: 'Max SF17',      uciElo: null, limitStrength: false }),
    custom:   Object.freeze({ label: 'Custom',           shortLabel: 'Custom',        uciElo: null, limitStrength: null }),
  });

  const DEFAULT_SETTINGS = Object.freeze({
    showArrows: false,
    bestMoveOnly: false,
    compactHint: false,
    brilliantMode: false,
    bulletMode: false,
    showThreatArrow: false,
    arrowTheme: 'classic',
    arrowOpacity: DEFAULT_ARROW_OPACITY,
    backendPort: DEFAULT_BACKEND_PORT,
    enginePreset: 'balanced',
    engineDepth: 12,
    engineMoveTimeMs: 600,
    engineThreads: 4,
    engineHashMb: 256,
    engineMultiPv: 3,
    engineSkillProfile: 'max',
    engineLimitStrength: false,
    engineUciElo: 1800,
    engineSkillLevel: 20,
  });

  const LICHESS_RESERVED_ROUTES = new Set([
    'about', 'account', 'analysis', 'api', 'blog', 'broadcast', 'calendar',
    'coach', 'contact', 'dasher', 'editor', 'faq', 'forum', 'import', 'inbox',
    'insights', 'learn', 'login', 'logout', 'mobile', 'mod', 'notify', 'paste',
    'patron', 'player', 'practice', 'privacy', 'puzzles', 'racer', 'report',
    'settings', 'signup', 'simul', 'source', 'storm', 'streak', 'streamer',
    'study', 'swiss', 'team', 'terms', 'timeline', 'tournament', 'tournaments',
    'training', 'tv', 'video', 'watch',
  ]);

  const CHESS_TITLE_PREFIX_RE = /^(?:\[?(?:GM|IM|FM|CM|NM|WGM|WIM|WFM|WCM|WNM|LM|AGM|AIM|AFM|ACM|BOT)\]?\s+)+(?=\S)/iu;
  const TRAILING_RATING_RE = /\s*(?:\((?:\d{2,4}\??|unrated|chưa\s+xếp\s+hạng)\)|\[\d{2,4}\??\])\s*$/iu;

  const UNSEATED_PLACEHOLDERS = new Set([
    'opponent',
    'đối thủ',
    'waiting',
    'waiting for opponent',
    'đang chờ',
    'đang chờ đối thủ',
    'choose a bot',
    'select a bot',
    'chọn máy',
    'chọn bot',
    'player',
    'người chơi',
    'guest',
    'bot',
  ]);

  const UNICODE_FIGURINE_MAP = Object.freeze({
    '♔': 'K', '♚': 'K',
    '♕': 'Q', '♛': 'Q',
    '♖': 'R', '♜': 'R',
    '♗': 'B', '♝': 'B',
    '♘': 'N', '♞': 'N',
    '♙': '',  '♟': '',
  });

  const LEGAL_SAN_RE = /^(?:O-O(?:-O)?|[KQRBN](?:[a-h]|[1-8]|[a-h][1-8])?x?[a-h][1-8]|(?:[a-h]x)?[a-h](?:[2-7]|[18]=[QRBN]))[+#]?$/;

  const CHESSCOM_RESERVED_PLAY_SEGMENTS = new Set([
    'computer', 'friend', 'friends', 'lobby', 'new', 'tournaments', 'watch',
  ]);

  function clampInt(val, min, max, fallback) {
    if (typeof val !== 'number' || !Number.isFinite(val)) return fallback;
    const rounded = Math.round(val);
    return Math.max(min, Math.min(max, rounded));
  }

  function round2(val) {
    return Math.round(val * 100) / 100;
  }

  function clampOpacity(val, fallback) {
    const fb = typeof fallback === 'number' ? fallback : DEFAULT_ARROW_OPACITY;
    if (typeof val !== 'number' || !Number.isFinite(val)) return fb;
    return round2(Math.max(MIN_ARROW_OPACITY, Math.min(MAX_ARROW_OPACITY, val)));
  }

  function clampBackendPort(val) {
    const num = typeof val === 'string' && val.trim() !== '' ? Number(val.trim()) : val;
    if (typeof num !== 'number' || !Number.isFinite(num)) return DEFAULT_BACKEND_PORT;
    const rounded = Math.round(num);
    return Math.max(MIN_BACKEND_PORT, Math.min(MAX_BACKEND_PORT, rounded));
  }

  function normalizePreset(raw) {
    if (typeof raw !== 'string') return DEFAULT_SETTINGS.enginePreset;
    const key = raw.trim().toLowerCase();
    return Object.prototype.hasOwnProperty.call(ENGINE_PRESETS, key) ? key : DEFAULT_SETTINGS.enginePreset;
  }

  function normalizeArrowTheme(raw) {
    if (typeof raw !== 'string') return DEFAULT_SETTINGS.arrowTheme;
    const key = raw.trim().toLowerCase();
    return Object.prototype.hasOwnProperty.call(ARROW_THEMES, key) ? key : DEFAULT_SETTINGS.arrowTheme;
  }

  function normalizeSkillProfile(raw) {
    if (typeof raw !== 'string') return DEFAULT_SETTINGS.engineSkillProfile;
    const key = raw.trim().toLowerCase();
    return Object.prototype.hasOwnProperty.call(SKILL_PROFILES, key) ? key : DEFAULT_SETTINGS.engineSkillProfile;
  }

  /** Normalise a (possibly missing / partial) settings object echoed by the backend. */
  function normalizeSettings(s) {
    const src = (s && typeof s === 'object') ? s : {};
    const pick = (k) => (typeof src[k] === 'boolean' ? src[k] : DEFAULT_SETTINGS[k]);
    const presetKey = normalizePreset(src.enginePreset);
    const presetDefaults = ENGINE_PRESETS[presetKey];
    const skillProfile = normalizeSkillProfile(src.engineSkillProfile);
    const profileDefaults = SKILL_PROFILES[skillProfile];
    const defaultLimitStrength = typeof profileDefaults.limitStrength === 'boolean'
      ? profileDefaults.limitStrength
      : DEFAULT_SETTINGS.engineLimitStrength;
    const defaultUciElo = typeof profileDefaults.uciElo === 'number'
      ? profileDefaults.uciElo
      : DEFAULT_SETTINGS.engineUciElo;

    return {
      showArrows: pick('showArrows'),
      bestMoveOnly: pick('bestMoveOnly'),
      compactHint: pick('compactHint'),
      brilliantMode: pick('brilliantMode'),
      bulletMode: pick('bulletMode'),
      showThreatArrow: pick('showThreatArrow'),
      arrowTheme: normalizeArrowTheme(src.arrowTheme),
      arrowOpacity: clampOpacity(src.arrowOpacity, DEFAULT_ARROW_OPACITY),
      backendPort: clampBackendPort(src.backendPort),
      enginePreset: presetKey,
      engineDepth: clampInt(src.engineDepth, 1, 30, presetDefaults.engineDepth),
      engineMoveTimeMs: clampInt(src.engineMoveTimeMs, 50, 15000, presetDefaults.engineMoveTimeMs),
      engineThreads: clampInt(src.engineThreads, 1, 64, DEFAULT_SETTINGS.engineThreads),
      engineHashMb: clampInt(src.engineHashMb, 16, 2048, DEFAULT_SETTINGS.engineHashMb),
      engineMultiPv: clampInt(src.engineMultiPv, 1, 10, presetDefaults.engineMultiPv),
      engineSkillProfile: skillProfile,
      engineLimitStrength: typeof src.engineLimitStrength === 'boolean' ? src.engineLimitStrength : defaultLimitStrength,
      engineUciElo: clampInt(src.engineUciElo, 1320, 3190, defaultUciElo),
      engineSkillLevel: clampInt(src.engineSkillLevel, 0, 20, DEFAULT_SETTINGS.engineSkillLevel),
    };
  }

  /**
   * Resolve DOM mutation observer debounce interval (ms).
   * Bullet 1-minute fast-path lowers debounce to 18ms; normal mode uses 100ms.
   */
  function resolveObserverDebounceMs(rawSettings) {
    const s = normalizeSettings(rawSettings);
    return s.bulletMode ? BULLET_OBSERVER_DEBOUNCE_MS : DEFAULT_OBSERVER_DEBOUNCE_MS;
  }

  /**
   * Non-destructive effective overlay policy (mirrors backend EffectiveAnalysisPolicy).
   * Never mutates user preferences: turning Bullet or ShowArrows back restores originals.
   */
  function resolveEffectiveOverlaySettings(rawSettings) {
    const s = normalizeSettings(rawSettings);
    const effectiveBulletMode = s.bulletMode;
    const effectiveShowArrows = s.showArrows || effectiveBulletMode;
    const effectiveCompactHint = s.compactHint;

    const isSuspendedByBullet = effectiveBulletMode;
    const isSuspendedByArrowsOff = !effectiveShowArrows;

    const effectiveBestMoveOnly = effectiveShowArrows
      ? (effectiveBulletMode ? true : s.bestMoveOnly)
      : false;
    const effectiveShowThreatArrow = effectiveShowArrows
      ? (effectiveBulletMode ? false : s.showThreatArrow)
      : false;
    const effectiveBrilliantMode = effectiveBulletMode ? false : s.brilliantMode;
    const disableAnimations = effectiveBulletMode;

    return {
      effectiveBulletMode,
      effectiveShowArrows,
      effectiveBestMoveOnly,
      effectiveCompactHint,
      effectiveShowThreatArrow,
      effectiveBrilliantMode,
      effectiveArrowTheme: s.arrowTheme,
      effectiveArrowOpacity: s.arrowOpacity,
      disableAnimations,
      observerDebounceMs: resolveObserverDebounceMs(s),
      isSuspendedByBullet,
      isSuspendedByArrowsOff,
      raw: s,
    };
  }

  /** Format a compact read-only engine summary (e.g. "Balanced · d12 · 4T · 256MB"). */
  function formatEngineSummary(rawSettings) {
    const n = normalizeSettings(rawSettings);
    if (n.bulletMode) {
      return `Bullet 1' · d9 · 80ms · ${n.engineThreads}T`;
    }
    const presetLabel = ENGINE_PRESETS[n.enginePreset]?.label || 'Balanced';
    return `${presetLabel} · d${n.engineDepth} · ${n.engineThreads}T · ${n.engineHashMb}MB`;
  }

  /** Format a compact read-only skill profile summary (e.g. "Max (SF17)", "Club (~1800)"). */
  function formatSkillProfile(rawSettings) {
    const n = normalizeSettings(rawSettings);
    const profile = SKILL_PROFILES[n.engineSkillProfile] || SKILL_PROFILES.max;
    if (n.engineSkillProfile !== 'custom') {
      return profile.label;
    }
    if (n.engineLimitStrength) {
      return `Custom (~${n.engineUciElo})`;
    }
    return `Custom (Skill ${n.engineSkillLevel})`;
  }

  /** Format an OpeningInfo DTO into "C50 · Italian Game" (or empty string if absent). */
  function formatOpening(opening) {
    if (!opening || typeof opening !== 'object') return '';
    const eco = typeof opening.eco === 'string' ? opening.eco.trim().toUpperCase() : '';
    const name = typeof opening.name === 'string' ? opening.name.trim() : '';
    if (eco && name) return `${eco} · ${name}`;
    return name || eco || '';
  }

  /** Stable signature so callers can redraw when settings change for the same FEN. */
  function settingsKey(s) {
    const n = normalizeSettings(s);
    return `${+n.showArrows}${+n.bestMoveOnly}${+n.compactHint}${+n.brilliantMode}${+n.bulletMode}${+n.showThreatArrow}|${n.arrowTheme}|${n.arrowOpacity.toFixed(2)}`;
  }

  function isUciMove(mv) {
    return typeof mv === 'string' && /^[a-h][1-8][a-h][1-8][qrbn]?$/i.test(mv);
  }

  function extractUciMove(val) {
    if (typeof val === 'string') {
      const trimmed = val.trim();
      return isUciMove(trimmed) ? trimmed.toLowerCase() : null;
    }
    if (val && typeof val === 'object' && typeof val.move === 'string') {
      const trimmed = val.move.trim();
      return isUciMove(trimmed) ? trimmed.toLowerCase() : null;
    }
    return null;
  }

  /** Verify a parsed 8x8 board grid has exactly 1 white king ('K') and 1 black king ('k'). */
  function hasValidKings(grid) {
    if (!Array.isArray(grid) || grid.length !== 8) return false;
    let whiteKings = 0;
    let blackKings = 0;
    for (let r = 0; r < 8; r++) {
      const row = grid[r];
      if (!Array.isArray(row) || row.length !== 8) return false;
      for (let c = 0; c < 8; c++) {
        if (row[c] === 'K') whiteKings++;
        else if (row[c] === 'k') blackKings++;
      }
    }
    return whiteKings === 1 && blackKings === 1;
  }

  /** "e2e4" -> "e2 → e4", "e7e8q" -> "e7 → e8=Q". Invalid -> ''. */
  function formatUci(mv) {
    if (!isUciMove(mv)) return '';
    const promo = mv.length === 5 ? `=${mv[4].toUpperCase()}` : '';
    return `${mv.slice(0, 2).toLowerCase()} → ${mv.slice(2, 4).toLowerCase()}${promo}`;
  }

  /** Text for one move entry: "e2 → e4 (e4)" when SAN is provided, else "e2 → e4". */
  function formatHintMove(entry) {
    if (!entry) return '';
    const base = formatUci(entry.move);
    if (!base) return '';
    const san = typeof entry.san === 'string' ? entry.san.trim() : '';
    return san ? `${base} (${san})` : base;
  }

  /** Check whether a move entry matches the flagged brilliant move. */
  function isBrilliantEntry(entry, brilliantMove) {
    if (!entry || !isUciMove(entry.move)) return false;
    if (entry.isBrilliant === true) return true;
    return !!(brilliantMove && isUciMove(brilliantMove.move) &&
      entry.move.toLowerCase() === brilliantMove.move.toLowerCase());
  }

  function scaleAlpha(opacity, factor) {
    return round2(Math.max(0.15, Math.min(1.0, opacity * factor)));
  }

  /**
   * Decide what to draw for an analysis result.
   * Returns { mode: 'none' | 'arrows' | 'hint', arrows: [...], threatArrow: {...}|null, hint: {...}|null, instant, theme, opacity }
   *  - showArrows=false                      -> nothing at all
   *  - compactHint=true                      -> text hint only (no board arrows)
   *  - bulletMode=true                       -> single best arrow, instant (0ms transitions), no threat arrow, no brilliant purple
   *  - bestMoveOnly=true                     -> only PV #1 arrow (plus brilliant arrow if allowed)
   *  - showThreatArrow && !bulletMode        -> dashed opponent threat arrow when data.threatMove is present
   *  - brilliantMove present (non-bullet)    -> purple (#a855f7) highlight (arrow or hint line)
   */
  function planOverlay(data, rawSettings) {
    const effectiveSource = rawSettings !== undefined ? rawSettings : (data && data.settings);
    const eff = resolveEffectiveOverlaySettings(effectiveSource);
    const themeKey = eff.effectiveArrowTheme;
    const theme = ARROW_THEMES[themeKey] || ARROW_THEMES.classic;
    const opacity = eff.effectiveArrowOpacity;
    const none = {
      mode: 'none',
      arrows: [],
      threatArrow: null,
      hint: null,
      instant: eff.disableAnimations,
      theme: themeKey,
      opacity,
    };

    if (!eff.effectiveShowArrows || !data) return none;

    const moves = Array.isArray(data.bestMoves)
      ? data.bestMoves.filter(m => m && isUciMove(m.move))
      : [];

    // Brilliant mode is strictly disabled in bullet mode, and honors explicit brilliantMode=false when provided
    const explicitBrilliantOff = !!(effectiveSource && typeof effectiveSource === 'object' && effectiveSource.brilliantMode === false);
    const allowBrilliant = !eff.effectiveBulletMode && !explicitBrilliantOff;
    const bm = (allowBrilliant && data.brilliantMove && isUciMove(data.brilliantMove.move))
      ? data.brilliantMove
      : null;

    const threatUci = (eff.effectiveShowThreatArrow && !eff.effectiveBulletMode)
      ? extractUciMove(data.threatMove)
      : null;

    if (!moves.length && !bm && !threatUci) return none;

    if (eff.effectiveCompactHint) {
      const best = moves[0] || bm;
      if (!best) return none;
      const bestIsBrilliant = allowBrilliant && isBrilliantEntry(best, bm);
      const hint = {
        text: formatHintMove(best),
        brilliant: bestIsBrilliant,
        brilliantText: (bm && !bestIsBrilliant) ? formatHintMove(bm) : '',
        openingText: formatOpening(data.opening),
      };
      return {
        mode: 'hint',
        arrows: [],
        threatArrow: null,
        hint,
        instant: eff.disableAnimations,
        theme: themeKey,
        opacity,
      };
    }

    const chosen = moves.slice(0, eff.effectiveBestMoveOnly ? 1 : 3);
    const arrows = chosen.map((m, i) => {
      const brilliant = allowBrilliant && isBrilliantEntry(m, bm);
      const style = brilliant ? BRILLIANT_STYLE : (theme.moves[i] || theme.moves[theme.moves.length - 1]);
      return {
        move: m.move,
        brilliant,
        isThreat: false,
        color: style.color,
        width: style.width,
        alpha: scaleAlpha(opacity, style.alphaFactor),
        marker: style.marker,
      };
    });

    if (bm && !arrows.some(a => a.move.toLowerCase() === bm.move.toLowerCase())) {
      arrows.push({
        move: bm.move,
        brilliant: true,
        isThreat: false,
        color: BRILLIANT_STYLE.color,
        width: BRILLIANT_STYLE.width,
        alpha: scaleAlpha(opacity, BRILLIANT_STYLE.alphaFactor),
        marker: BRILLIANT_STYLE.marker,
      });
    }

    const threatArrow = threatUci ? {
      move: threatUci,
      brilliant: false,
      isThreat: true,
      dashed: true,
      dasharray: theme.threat.dasharray,
      color: theme.threat.color,
      width: theme.threat.width,
      alpha: scaleAlpha(opacity, theme.threat.alphaFactor),
      marker: theme.threat.marker,
    } : null;

    return {
      mode: 'arrows',
      arrows,
      threatArrow,
      hint: null,
      instant: eff.disableAnimations,
      theme: themeKey,
      opacity,
    };
  }

  /**
   * Stable signature for an overlay render pass. Changes when FEN, settings
   * (including bulletMode, showThreatArrow, arrowTheme, arrowOpacity),
   * top moves, brilliant candidate, threatMove, opening, or board orientation change.
   */
  function overlaySignature(data, rawSettings, flipped) {
    if (!data) return '';
    const sKey = settingsKey(rawSettings !== undefined ? rawSettings : data.settings);
    const top = Array.isArray(data.bestMoves)
      ? data.bestMoves.slice(0, 3).map(m =>
          `${m?.move || ''}:${m?.san || ''}:${m?.isBrilliant ? 1 : 0}`
        ).join(',')
      : '';
    const bm = data.brilliantMove?.move ? `${data.brilliantMove.move}:${data.brilliantMove.san || ''}` : '';
    const threat = extractUciMove(data.threatMove) || '';
    const op = data.opening && typeof data.opening === 'object'
      ? `${data.opening.eco || ''}:${data.opening.name || ''}`
      : '';
    return `${data.fen || ''}|${sKey}|${+!!data.brilliantMode}|${bm}|${threat}|${top}|${op}|${+!!flipped}`;
  }

  /** Check whether a FEN string has standard starting piece placement. */
  function isStartPositionFen(fen) {
    if (typeof fen !== 'string') return false;
    const firstField = fen.trim().split(/\s+/)[0];
    return firstField === STARTPOS_PLACEMENT;
  }

  /**
   * Parse external game ID from Chess.com or Lichess URLs.
   * Returns null if URL is invalid or does not identify a specific game.
   */
  function extractGameIdFromUrl(url) {
    if (typeof url !== 'string' || !url.trim()) return null;
    let parsed;
    try {
      parsed = new URL(url.trim());
    } catch (_) {
      return null;
    }

    const host = parsed.hostname.toLowerCase();
    const pathname = parsed.pathname || '';

    // Chess.com
    if (host === 'chess.com' || host.endsWith('.chess.com')) {
      // /game/live/<id>, /game/daily/<id>, /game/computer/<id>, /analysis/game/live/<id>
      const direct = pathname.match(/^\/(?:analysis\/)?game\/(?:live|daily|computer)\/([A-Za-z0-9_-]+)/i);
      if (direct && direct[1]) return direct[1];

      // /play/online/<id> or /play/online/game/<id>
      const playMatch = pathname.match(/^\/play\/online\/(?:game\/)?([A-Za-z0-9_-]+)/i);
      if (playMatch && playMatch[1]) {
        const candidate = playMatch[1];
        if (!CHESSCOM_RESERVED_PLAY_SEGMENTS.has(candidate.toLowerCase())) {
          return candidate;
        }
      }

      // /play/online?gameId=<id>
      const qGameId = parsed.searchParams.get('gameId') || parsed.searchParams.get('game');
      if (qGameId && /^[A-Za-z0-9_-]{4,64}$/.test(qGameId)) {
        return qGameId;
      }

      // Legacy /live#g=<id>
      const hashMatch = (parsed.hash || '').match(/[#&](?:g|game)=([A-Za-z0-9_-]{4,64})/i);
      if (hashMatch && hashMatch[1]) return hashMatch[1];

      return null;
    }

    // Lichess
    if (host === 'lichess.org' || host.endsWith('.lichess.org')) {
      const segMatch = pathname.match(/^\/([A-Za-z0-9]{8}|[A-Za-z0-9]{12})(?:\/(?:white|black)?)?\/?$/i);
      if (segMatch && segMatch[1]) {
        const token = segMatch[1];
        if (LICHESS_RESERVED_ROUTES.has(token.toLowerCase())) return null;
        // Lichess player URLs append 4 secret chars to the 8-char game ID
        return token.slice(0, 8);
      }
      return null;
    }

    return null;
  }

  /**
   * Clean a scraped player display name (human or Bot, EN or VI).
   * Strips chess title badges (GM, IM, FM, BOT, ...) and trailing rating suffixes "(1500)",
   * preserves Unicode letters/marks, digits, spaces, '.', '-', '_' up to 50 chars,
   * and returns '' for empty, unsafe markup, or unseated placeholders.
   */
  function cleanDisplayName(raw) {
    if (typeof raw !== 'string') return '';
    if (/[<>]/.test(raw) || /javascript\s*:/i.test(raw)) return '';

    let s = raw.normalize('NFC').replace(/[\r\n\t\u00A0]+/g, ' ').replace(/\s+/g, ' ').trim();
    if (!s) return '';

    s = s.replace(CHESS_TITLE_PREFIX_RE, '').trim();
    while (TRAILING_RATING_RE.test(s)) {
      s = s.replace(TRAILING_RATING_RE, '').trim();
    }
    s = s.replace(CHESS_TITLE_PREFIX_RE, '').trim();

    s = s.replace(/[^\p{L}\p{M}\p{N} ._-]/gu, '').replace(/\s+/g, ' ').trim();
    if (!s || !/[\p{L}\p{N}]/u.test(s)) return '';

    const placeholderKey = s.replace(/[.…]+$/u, '').trim().toLowerCase();
    if (!placeholderKey || UNSEATED_PLACEHOLDERS.has(placeholderKey)) return '';

    return s.length > 50 ? s.slice(0, 50).trim() : s;
  }

  /**
   * Extract a safe ASCII profile slug [A-Za-z0-9_-]{1,50} from a Chess.com /member/<slug>,
   * Lichess /@/<slug>, or plain ASCII username. Returns null for Bots/Unicode/spaced names.
   */
  function extractProfileSlug(rawOrHref) {
    if (typeof rawOrHref !== 'string') return null;
    const s = rawOrHref.trim();
    if (!s || /[<>]/.test(s) || /^javascript\s*:/i.test(s)) return null;

    const ccMatch = s.match(/^(?:https?:\/\/(?:[a-z0-9-]+\.)?chess\.com)?\/member\/([A-Za-z0-9_-]{1,50})(?:[/?#]|$)/i);
    if (ccMatch && ccMatch[1]) {
      return cleanDisplayName(ccMatch[1]) ? ccMatch[1] : null;
    }

    const liMatch = s.match(/^(?:https?:\/\/(?:[a-z0-9-]+\.)?lichess\.org)?\/@\/([A-Za-z0-9_-]{1,50})(?:[/?#]|$)/i);
    if (liMatch && liMatch[1]) {
      return cleanDisplayName(liMatch[1]) ? liMatch[1] : null;
    }

    if (/^[A-Za-z0-9_-]{1,50}$/.test(s)) {
      return cleanDisplayName(s) ? s : null;
    }

    return null;
  }

  function escapeRegex(str) {
    return str.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  }

  /**
   * Normalize game-over banner/modal text (explicit score, EN, VI, relative userColor, or named winner)
   * into '1-0' | '0-1' | '1/2-1/2' | '*'.
   */
  function normalizeGameResult(text, userColor = 'w', players = null) {
    if (typeof text !== 'string' || !text.trim()) return '*';
    const t = text.normalize('NFC').replace(/\s+/g, ' ').trim();
    const uColor = userColor === 'b' ? 'b' : 'w';
    const userWin = uColor === 'b' ? '0-1' : '1-0';
    const userLoss = uColor === 'b' ? '1-0' : '0-1';

    // 1. Explicit scores
    if (/(?:^|[^\d/])1\/2\s*[-–—]\s*1\/2(?:$|[^\d/])/.test(t) || /½\s*[-–—]\s*½/.test(t)) {
      return '1/2-1/2';
    }
    if (/(?:^|[^\d/])1\s*[-–—]\s*0(?:$|[^\d/])/.test(t)) return '1-0';
    if (/(?:^|[^\d/])0\s*[-–—]\s*1(?:$|[^\d/])/.test(t)) return '0-1';

    // 2. Explicit White / Black outcomes (EN + VI)
    if (/\bwhite\s+(?:won|wins|win|is\s+victorious)\b/i.test(t) || /\bblack\s+resigned\b/i.test(t)) {
      return '1-0';
    }
    if (/\bblack\s+(?:won|wins|win|is\s+victorious)\b/i.test(t) || /\bwhite\s+resigned\b/i.test(t)) {
      return '0-1';
    }
    if (/(?:^|[^\p{L}\p{N}])(?:(?:quân\s+)?trắng\s+(?:đã\s+)?thắng|(?:quân\s+)?đen\s+(?:đã\s+)?(?:đầu\s+hàng|xin\s+thua))(?=[^\p{L}\p{N}]|$)/iu.test(t)) {
      return '1-0';
    }
    if (/(?:^|[^\p{L}\p{N}])(?:(?:quân\s+)?đen\s+(?:đã\s+)?thắng|(?:quân\s+)?trắng\s+(?:đã\s+)?(?:đầu\s+hàng|xin\s+thua))(?=[^\p{L}\p{N}]|$)/iu.test(t)) {
      return '0-1';
    }

    // 3. Relative outcomes (You won/lost, Bạn thắng/thua) mapped via userColor
    if (/\b(?:you\s+(?:won|win|are\s+victorious)|victory)\b/i.test(t)) return userWin;
    if (/(?:^|[^\p{L}\p{N}])(?:bạn\s+(?:đã\s+)?thắng|chiến\s+thắng)(?=[^\p{L}\p{N}]|$)/iu.test(t)) {
      return userWin;
    }
    if (/\b(?:you\s+(?:lost|lose)|defeat|opponent\s+(?:won|wins))\b/i.test(t)) return userLoss;
    if (/(?:^|[^\p{L}\p{N}])(?:bạn\s+(?:đã\s+)?thua|thất\s+bại|đối\s+thủ\s+(?:đã\s+)?thắng)(?=[^\p{L}\p{N}]|$)/iu.test(t)) {
      return userLoss;
    }

    // 4. Draw outcomes (EN + VI)
    if (/\b(?:draw|drawn|stalemate|agreed\s+draw|threefold\s+repetition|repetition|insufficient\s+material|time\s*vs\.?\s*insufficient|timevsinsufficient|50-move\s+rule|fifty-move\s+rule|dead\s+position)\b/i.test(t)) {
      return '1/2-1/2';
    }
    if (/(?:^|[^\p{L}\p{N}])(?:cờ\s+hòa|hòa\s+cờ|hòa\s+do\s+lặp\s+nước|lặp\s+lại\s+3\s+lần|bế\s+tắc|không\s+đủ\s+quân(?:\s+chiếu\s+hết)?|bất\s+phân\s+thắng\s+bại|hòa)(?=[^\p{L}\p{N}]|$)/iu.test(t)) {
      return '1/2-1/2';
    }

    // 5. Named player/Bot winner fallback (e.g. "Nelson Thắng", "Cô giáo Mai Thắng", "Martin Won")
    if (players && typeof players === 'object') {
      const wName = cleanDisplayName(players.whiteName);
      const bName = cleanDisplayName(players.blackName);
      if (wName && (!bName || wName.toLowerCase() !== bName.toLowerCase())) {
        const wRe = new RegExp(`(?:^|[^\\p{L}\\p{N}])${escapeRegex(wName)}\\s+(?:đã\\s+)?(?:thắng|won|wins)(?=[^\\p{L}\\p{N}]|$)`, 'iu');
        if (wRe.test(t)) return '1-0';
      }
      if (bName && (!wName || wName.toLowerCase() !== bName.toLowerCase())) {
        const bRe = new RegExp(`(?:^|[^\\p{L}\\p{N}])${escapeRegex(bName)}\\s+(?:đã\\s+)?(?:thắng|won|wins)(?=[^\\p{L}\\p{N}]|$)`, 'iu');
        if (bRe.test(t)) return '0-1';
      }
    }

    return '*';
  }

  /**
   * Parse live clock strings ("10:00", "0:14.2", "00:09", "1:05:30") into integer seconds, or null.
   */
  function parseClockSeconds(raw) {
    if (typeof raw !== 'string') return null;
    const cleaned = raw
      .replace(/[\u200B-\u200D\uFEFF]/g, '')
      .trim()
      .replace(/\s*([:.])\s*/g, '$1');
    if (!cleaned) return null;

    const hms = cleaned.match(/^(\d{1,2}):([0-5]\d):([0-5]\d)(?:\.\d+)?$/);
    if (hms) {
      return parseInt(hms[1], 10) * 3600 + parseInt(hms[2], 10) * 60 + parseInt(hms[3], 10);
    }

    const ms = cleaned.match(/^(\d{1,3}):([0-5]\d)(?:\.\d+)?$/);
    if (ms) {
      return parseInt(ms[1], 10) * 60 + parseInt(ms[2], 10);
    }

    return null;
  }

  function normalizeFigurineLetter(rawFig) {
    if (typeof rawFig !== 'string' || !rawFig.trim()) return '';
    const ch = rawFig.trim();
    if (Object.prototype.hasOwnProperty.call(UNICODE_FIGURINE_MAP, ch)) {
      return UNICODE_FIGURINE_MAP[ch];
    }
    const upper = ch.toUpperCase();
    return /^[KQRBN]$/.test(upper) ? upper : '';
  }

  /**
   * Reconstruct an exact validated SAN move from a DOM move node's text and optional [data-figurine] piece.
   * Handles piece figurines, promotion figurines ("e8=+" + "Q" -> "e8=Q+"), castling, Unicode glyphs,
   * move-number prefixes, and avoids double-prefixing when text already starts with [KQRBN].
   */
  function extractSanFromMoveNode(rawText, figurinePiece = '') {
    if (typeof rawText !== 'string') return null;

    let s = rawText.replace(/[♔♚♕♛♖♜♗♝♘♞♙♟]/g, (m) => UNICODE_FIGURINE_MAP[m] ?? '');
    // Strip Private-Use icon font glyphs & non-SAN noise
    s = s.replace(/[^A-Za-z0-9+#=O0.!?\s-]/g, '').trim();
    if (!s) return null;

    // Strip leading move number ("1. e4", "12... Nf6") and trailing NAGs ("!", "!!", "?!")
    s = s.replace(/^\d+\s*\.{1,3}\s*/, '').trim();
    s = s.replace(/\s*e\.p\.?$/i, '').replace(/[!?]+$/, '').trim();
    if (!s) return null;

    // Normalize numeric castling
    s = s.replace(/^0-0-0([+#]?)$/, 'O-O-O$1').replace(/^0-0([+#]?)$/, 'O-O$1');

    const fig = normalizeFigurineLetter(figurinePiece);
    if (fig && !/^O-O/.test(s)) {
      if (s.includes('=')) {
        // Figurine promotion DOM: e.g. "e8=+" + data-figurine="Q" -> "e8=Q+"
        const promoMissing = s.match(/^([a-h](?:x[a-h])?[18]=)([+#]?)$/);
        if (promoMissing && /^[QRBN]$/.test(fig)) {
          s = `${promoMissing[1]}${fig}${promoMissing[2]}`;
        }
      } else if (!/^[KQRBN]/.test(s)) {
        s = `${fig}${s}`;
      }
    }

    return LEGAL_SAN_RE.test(s) ? s : null;
  }

  /**
   * Classify current page lifecycle state into "lobby" | "playing" | "ended".
   */
  function detectGamePhase(ctx) {
    const c = (ctx && typeof ctx === 'object') ? ctx : {};
    const gameResult = typeof c.gameResult === 'string' ? c.gameResult.trim() : '*';
    const isDecisiveOrDraw =
      gameResult === '1-0' ||
      gameResult === '0-1' ||
      gameResult === '1/2-1/2' ||
      gameResult === '½-½';

    if (isDecisiveOrDraw || c.hasGameOverBanner === true) {
      return 'ended';
    }

    const rawPath = typeof c.pathname === 'string' ? c.pathname.trim() : '';
    const normPath = rawPath.length > 1 ? rawPath.replace(/\/+$/, '') : rawPath;
    if (normPath === '/' || normPath === '/home') {
      return 'lobby';
    }

    const plyCount = (typeof c.plyCount === 'number' && Number.isFinite(c.plyCount))
      ? Math.max(0, Math.floor(c.plyCount))
      : 0;
    const isStartpos = c.isStartpos !== undefined ? Boolean(c.isStartpos) : (plyCount === 0);
    const externalGameId = (typeof c.externalGameId === 'string' && c.externalGameId.trim())
      ? c.externalGameId.trim()
      : null;
    const hasBotPickerOpen = c.hasBotPickerOpen === true;
    const hasMoveListDom = c.hasMoveListDom === true;
    const hasActiveClocks = c.hasActiveClocks === true;
    const whiteName = cleanDisplayName(c.whiteName);
    const blackName = cleanDisplayName(c.blackName);

    if (hasBotPickerOpen && plyCount === 0 && isStartpos) {
      return 'lobby';
    }
    if (plyCount === 0 && isStartpos && !externalGameId && !hasMoveListDom && !hasActiveClocks) {
      return 'lobby';
    }
    if (plyCount === 0 && isStartpos && (!whiteName || !blackName) && !externalGameId && !hasMoveListDom) {
      return 'lobby';
    }

    return 'playing';
  }

  /**
   * Build a safe profile URL for a validated username on Chess.com or Lichess.
   * Strictly accepts alphanumeric, '_' and '-' usernames (1..50 chars); returns null otherwise.
   */
  function buildProfileUrl(platform, username) {
    if (typeof platform !== 'string' || typeof username !== 'string') return null;
    const cleanPlatform = platform.trim().toLowerCase();
    const cleanUser = username.trim();
    if (!/^[A-Za-z0-9_-]{1,50}$/.test(cleanUser)) return null;

    if (cleanPlatform === 'chess.com') {
      return `https://www.chess.com/member/${cleanUser}`;
    }
    if (cleanPlatform === 'lichess') {
      return `https://lichess.org/@/${cleanUser}`;
    }
    return null;
  }

  /**
   * Multi-signal new-game / rematch detector.
   * Detects transition when:
   *  (a) externalGameId changes to a new non-empty id, OR
   *  (b) board returns to startpos after prevMoveCount >= 4, OR
   *  (c) currMoveCount <= 1 while prevMoveCount >= 4, OR
   *  (d) userColor flips with a reset move count.
   * Returns false when prevSnapshot is missing (e.g., mid-game page load / reload).
   */
  function detectNewGameTransition(prevSnapshot, currSnapshot) {
    if (!prevSnapshot || !currSnapshot || typeof prevSnapshot !== 'object' || typeof currSnapshot !== 'object') {
      return false;
    }

    const prevId = typeof prevSnapshot.externalGameId === 'string' ? prevSnapshot.externalGameId.trim() : '';
    const currId = typeof currSnapshot.externalGameId === 'string' ? currSnapshot.externalGameId.trim() : '';
    const prevMoveCount = (typeof prevSnapshot.moveCount === 'number' && Number.isFinite(prevSnapshot.moveCount))
      ? prevSnapshot.moveCount
      : 0;
    const currMoveCount = (typeof currSnapshot.moveCount === 'number' && Number.isFinite(currSnapshot.moveCount))
      ? currSnapshot.moveCount
      : 0;
    const prevColor = (prevSnapshot.userColor === 'w' || prevSnapshot.userColor === 'b') ? prevSnapshot.userColor : null;
    const currColor = (currSnapshot.userColor === 'w' || currSnapshot.userColor === 'b') ? currSnapshot.userColor : null;
    const currIsStartpos = currSnapshot.isStartpos === true || isStartPositionFen(currSnapshot.fen);

    // (a) externalGameId changed to a new non-empty id
    if (prevId && currId && prevId !== currId) return true;

    // (b) board returned to startpos after prevMoveCount >= 4
    if (prevMoveCount >= 4 && currIsStartpos) return true;

    // (c) currMoveCount <= 1 while prevMoveCount >= 4
    if (prevMoveCount >= 4 && currMoveCount <= 1) return true;

    // (d) userColor flipped with a reset move count
    if (prevColor && currColor && prevColor !== currColor && currMoveCount <= 1 && prevMoveCount > 0) {
      return true;
    }

    return false;
  }

  /**
   * Pick a viewport corner for the hint box that does not overlap the board.
   * If every corner overlaps on a cramped viewport, picks the corner with minimal overlap area.
   * boardRect: {left, top, width, height}|null; viewport/box: {width, height}.
   * Returns { corner, left, top }.
   */
  function pickHintCorner(boardRect, viewport, box, margin) {
    const m = typeof margin === 'number' ? margin : 12;
    const vw = Math.max(0, viewport?.width ?? 0);
    const vh = Math.max(0, viewport?.height ?? 0);
    const bw = Math.max(0, box?.width ?? 0);
    const bh = Math.max(0, box?.height ?? 0);

    const clampX = (x) => Math.max(m, Math.min(x, Math.max(m, vw - bw - m)));
    const clampY = (y) => Math.max(m, Math.min(y, Math.max(m, vh - bh - m)));

    const candidates = [
      { corner: 'bottom-right', left: clampX(vw - bw - m), top: clampY(vh - bh - m) },
      { corner: 'top-right',    left: clampX(vw - bw - m), top: clampY(m) },
      { corner: 'bottom-left',  left: clampX(m),           top: clampY(vh - bh - m) },
      { corner: 'top-left',     left: clampX(m),           top: clampY(m) },
    ];
    if (!boardRect) return candidates[0];

    const overlapArea = (c) => {
      const ix = Math.max(0, Math.min(c.left + bw, boardRect.left + boardRect.width) - Math.max(c.left, boardRect.left));
      const iy = Math.max(0, Math.min(c.top + bh, boardRect.top + boardRect.height) - Math.max(c.top, boardRect.top));
      return ix * iy;
    };

    let best = candidates[0];
    let bestArea = overlapArea(best);
    if (bestArea === 0) return best;

    for (let i = 1; i < candidates.length; i++) {
      const area = overlapArea(candidates[i]);
      if (area < bestArea) {
        best = candidates[i];
        bestArea = area;
        if (bestArea === 0) break;
      }
    }
    return best;
  }

  /** Collect moves to display in popup (top 3 + separate brilliantMove if outside top 3). */
  function collectPopupMoves(data) {
    if (!data) return [];
    const bm = data.brilliantMove && isUciMove(data.brilliantMove.move) ? data.brilliantMove : null;
    const moves = Array.isArray(data.bestMoves) ? data.bestMoves.slice(0, 3) : [];
    const out = moves.map((m, i) => ({
      move: m.move || '',
      san: typeof m.san === 'string' ? m.san.trim() : '',
      score: typeof m.score === 'number' ? m.score : 0,
      isBest: i === 0,
      isBrilliant: isBrilliantEntry(m, bm),
    }));
    if (bm && !out.some(x => x.move.toLowerCase() === bm.move.toLowerCase())) {
      out.push({
        move: bm.move,
        san: typeof bm.san === 'string' ? bm.san.trim() : '',
        score: typeof bm.score === 'number' ? bm.score : 0,
        isBest: false,
        isBrilliant: true,
      });
    }
    return out;
  }

  /** Read-only mode flag descriptors for the popup. */
  function describeModes(rawSettings) {
    const eff = resolveEffectiveOverlaySettings(rawSettings);
    const s = eff.raw;
    return [
      { key: 'bulletMode',      label: "Bullet 1'",     on: s.bulletMode,      effectiveOn: eff.effectiveBulletMode,      suspended: false },
      { key: 'showArrows',      label: 'Arrows',        on: s.showArrows,      effectiveOn: eff.effectiveShowArrows,      suspended: false },
      { key: 'bestMoveOnly',    label: 'Best move only',on: s.bestMoveOnly,    effectiveOn: eff.effectiveBestMoveOnly,    suspended: eff.isSuspendedByArrowsOff || (eff.isSuspendedByBullet && !s.bestMoveOnly) },
      { key: 'compactHint',     label: 'Compact hint',  on: s.compactHint,     effectiveOn: eff.effectiveCompactHint,     suspended: false },
      { key: 'brilliantMode',   label: 'Brilliant mode',on: s.brilliantMode,   effectiveOn: eff.effectiveBrilliantMode,   suspended: eff.isSuspendedByBullet },
      { key: 'showThreatArrow', label: 'Threat arrow',  on: s.showThreatArrow, effectiveOn: eff.effectiveShowThreatArrow, suspended: eff.isSuspendedByArrowsOff || eff.isSuspendedByBullet },
    ];
  }

  const api = {
    BRILLIANT_COLOR,
    DEFAULT_BACKEND_PORT,
    MIN_BACKEND_PORT,
    MAX_BACKEND_PORT,
    DEFAULT_OBSERVER_DEBOUNCE_MS,
    BULLET_OBSERVER_DEBOUNCE_MS,
    MIN_ARROW_OPACITY,
    MAX_ARROW_OPACITY,
    DEFAULT_ARROW_OPACITY,
    STARTPOS_PLACEMENT,
    ARROW_THEMES,
    ARROW_STYLES,
    BRILLIANT_STYLE,
    ENGINE_PRESETS,
    SKILL_PROFILES,
    DEFAULT_SETTINGS,
    clampBackendPort,
    clampOpacity,
    normalizeArrowTheme,
    normalizeSkillProfile,
    normalizeSettings,
    resolveObserverDebounceMs,
    resolveEffectiveOverlaySettings,
    settingsKey,
    formatEngineSummary,
    formatSkillProfile,
    formatOpening,
    isUciMove,
    hasValidKings,
    extractUciMove,
    formatUci,
    formatHintMove,
    isBrilliantEntry,
    planOverlay,
    overlaySignature,
    isStartPositionFen,
    extractGameIdFromUrl,
    cleanDisplayName,
    extractProfileSlug,
    normalizeGameResult,
    parseClockSeconds,
    extractSanFromMoveNode,
    detectGamePhase,
    buildProfileUrl,
    detectNewGameTransition,
    pickHintCorner,
    collectPopupMoves,
    describeModes,
  };

  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  root.KazakSettings = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
