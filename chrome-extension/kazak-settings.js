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
    showArrows: true,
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
    const effectiveShowArrows = s.showArrows;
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
    buildProfileUrl,
    detectNewGameTransition,
    pickHintCorner,
    collectPopupMoves,
    describeModes,
  };

  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  root.KazakSettings = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
