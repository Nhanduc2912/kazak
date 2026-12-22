/**
 * kazak — pure display-settings & overlay helpers (no DOM, no chrome.* APIs).
 *
 * Loaded before content.js as a content script, by popup.html via <script>,
 * and loadable in Node (module.exports) for unit/sanity tests.
 */
(function (root) {
  'use strict';

  const BRILLIANT_COLOR = '#a855f7';
  const ARROW_STYLES = [
    { color: '#22c55e', width: 10, alpha: 0.90, marker: 'ca0' },
    { color: '#84cc16', width: 7,  alpha: 0.65, marker: 'ca1' },
    { color: '#94a3b8', width: 5,  alpha: 0.38, marker: 'ca2' },
  ];
  const BRILLIANT_STYLE = { color: BRILLIANT_COLOR, width: 9, alpha: 0.92, marker: 'cab' };

  const ENGINE_PRESETS = Object.freeze({
    fast:     Object.freeze({ label: 'Fast',     engineDepth: 10, engineMoveTimeMs: 300,  engineMultiPv: 3 }),
    balanced: Object.freeze({ label: 'Balanced', engineDepth: 12, engineMoveTimeMs: 600,  engineMultiPv: 3 }),
    deep:     Object.freeze({ label: 'Deep',     engineDepth: 18, engineMoveTimeMs: 2000, engineMultiPv: 3 }),
    custom:   Object.freeze({ label: 'Custom',   engineDepth: 12, engineMoveTimeMs: 600,  engineMultiPv: 3 }),
  });

  const DEFAULT_SETTINGS = Object.freeze({
    showArrows: true,
    bestMoveOnly: false,
    compactHint: false,
    brilliantMode: false,
    enginePreset: 'balanced',
    engineDepth: 12,
    engineMoveTimeMs: 600,
    engineThreads: 4,
    engineHashMb: 256,
    engineMultiPv: 3,
  });

  function clampInt(val, min, max, fallback) {
    if (typeof val !== 'number' || !Number.isFinite(val)) return fallback;
    const rounded = Math.round(val);
    return Math.max(min, Math.min(max, rounded));
  }

  function normalizePreset(raw) {
    if (typeof raw !== 'string') return DEFAULT_SETTINGS.enginePreset;
    const key = raw.trim().toLowerCase();
    return Object.prototype.hasOwnProperty.call(ENGINE_PRESETS, key) ? key : DEFAULT_SETTINGS.enginePreset;
  }

  /** Normalise a (possibly missing / partial) settings object echoed by the backend. */
  function normalizeSettings(s) {
    const src = (s && typeof s === 'object') ? s : {};
    const pick = (k) => (typeof src[k] === 'boolean' ? src[k] : DEFAULT_SETTINGS[k]);
    const presetKey = normalizePreset(src.enginePreset);
    const presetDefaults = ENGINE_PRESETS[presetKey];
    return {
      showArrows: pick('showArrows'),
      bestMoveOnly: pick('bestMoveOnly'),
      compactHint: pick('compactHint'),
      brilliantMode: pick('brilliantMode'),
      enginePreset: presetKey,
      engineDepth: clampInt(src.engineDepth, 1, 30, presetDefaults.engineDepth),
      engineMoveTimeMs: clampInt(src.engineMoveTimeMs, 50, 15000, presetDefaults.engineMoveTimeMs),
      engineThreads: clampInt(src.engineThreads, 1, 64, DEFAULT_SETTINGS.engineThreads),
      engineHashMb: clampInt(src.engineHashMb, 16, 2048, DEFAULT_SETTINGS.engineHashMb),
      engineMultiPv: clampInt(src.engineMultiPv, 1, 10, presetDefaults.engineMultiPv),
    };
  }

  /** Format a compact read-only engine summary (e.g. "Balanced · d12 · 4T · 256MB"). */
  function formatEngineSummary(rawSettings) {
    const n = normalizeSettings(rawSettings);
    const presetLabel = ENGINE_PRESETS[n.enginePreset]?.label || 'Balanced';
    return `${presetLabel} · d${n.engineDepth} · ${n.engineThreads}T · ${n.engineHashMb}MB`;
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
    return `${+n.showArrows}${+n.bestMoveOnly}${+n.compactHint}${+n.brilliantMode}`;
  }

  function isUciMove(mv) {
    return typeof mv === 'string' && /^[a-h][1-8][a-h][1-8][qrbn]?$/i.test(mv);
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

  /**
   * Decide what to draw for an analysis result.
   * Returns { mode: 'none' | 'arrows' | 'hint', arrows: [...], hint: {...}|null }
   *  - showArrows=false              -> nothing at all
   *  - compactHint=true              -> text hint only (no board arrows)
   *  - bestMoveOnly=true             -> only PV #1 arrow (plus brilliant arrow if flagged)
   *  - brilliantMove present         -> purple (#a855f7) highlight (arrow or hint line)
   */
  function planOverlay(data, rawSettings) {
    const s = normalizeSettings(rawSettings !== undefined ? rawSettings : data && data.settings);
    const none = { mode: 'none', arrows: [], hint: null };
    if (!s.showArrows || !data) return none;

    const moves = Array.isArray(data.bestMoves)
      ? data.bestMoves.filter(m => m && isUciMove(m.move))
      : [];
    const bm = data.brilliantMove && isUciMove(data.brilliantMove.move) ? data.brilliantMove : null;
    if (!moves.length && !bm) return none;

    if (s.compactHint) {
      const best = moves[0] || bm;
      const bestIsBrilliant = isBrilliantEntry(best, bm);
      const hint = {
        text: formatHintMove(best),
        brilliant: bestIsBrilliant,
        brilliantText: (bm && !bestIsBrilliant) ? formatHintMove(bm) : '',
        openingText: formatOpening(data.opening),
      };
      return { mode: 'hint', arrows: [], hint };
    }

    const chosen = moves.slice(0, s.bestMoveOnly ? 1 : 3);
    const arrows = chosen.map((m, i) => {
      const brilliant = isBrilliantEntry(m, bm);
      return Object.assign({ move: m.move, brilliant }, brilliant ? BRILLIANT_STYLE : ARROW_STYLES[i]);
    });
    if (bm && !arrows.some(a => a.move.toLowerCase() === bm.move.toLowerCase())) {
      arrows.push(Object.assign({ move: bm.move, brilliant: true }, BRILLIANT_STYLE));
    }
    return { mode: 'arrows', arrows, hint: null };
  }

  /**
   * Stable signature for an overlay render pass. Changes when FEN, settings,
   * top moves, brilliant candidate, or board orientation change.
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
    const op = data.opening && typeof data.opening === 'object'
      ? `${data.opening.eco || ''}:${data.opening.name || ''}`
      : '';
    return `${data.fen || ''}|${sKey}|${+!!data.brilliantMode}|${bm}|${top}|${op}|${+!!flipped}`;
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
    const s = normalizeSettings(rawSettings);
    return [
      { key: 'showArrows',    label: 'Arrows',         on: s.showArrows },
      { key: 'bestMoveOnly',  label: 'Best move only', on: s.bestMoveOnly },
      { key: 'compactHint',   label: 'Compact hint',   on: s.compactHint },
      { key: 'brilliantMode', label: 'Brilliant mode', on: s.brilliantMode },
    ];
  }

  const api = {
    BRILLIANT_COLOR, ARROW_STYLES, BRILLIANT_STYLE, ENGINE_PRESETS, DEFAULT_SETTINGS,
    normalizeSettings, settingsKey, formatEngineSummary, formatOpening,
    isUciMove, formatUci, formatHintMove,
    isBrilliantEntry, planOverlay, overlaySignature, pickHintCorner,
    collectPopupMoves, describeModes,
  };

  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  root.KazakSettings = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
