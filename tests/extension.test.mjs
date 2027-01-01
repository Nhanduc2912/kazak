import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';
import KazakSettings from '../chrome-extension/kazak-settings.js';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const EXT_DIR = path.resolve(__dirname, '..', 'chrome-extension');

const STARTPOS_FEN = 'rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1';
const MIDGAME_FEN = 'r1bq1rk1/ppp2ppp/2np1n2/2b1p3/2B1P3/2NP1N2/PPP2PPP/R1BQ1RK1 w - - 0 8';

const SAMPLE_ANALYSIS = Object.freeze({
  fen: MIDGAME_FEN,
  evaluation: 85,
  classification: 'Best',
  brilliantMode: true,
  bestMoves: [
    { move: 'c1g5', san: 'Bg5', score: 85, depth: 14, isBrilliant: false },
    { move: 'h2h3', san: 'h3', score: 62, depth: 14, isBrilliant: false },
    { move: 'c3d5', san: 'Nd5', score: 45, depth: 14, isBrilliant: false },
  ],
  brilliantMove: { move: 'c4f7', san: 'Bxf7+', score: 110, depth: 14, isBrilliant: true },
  threatMove: 'c5f2',
  opening: { eco: 'C50', name: 'Italian Game', isBookPosition: true },
});

describe('manifest.json & v3.0.1 version sync contract', () => {
  it('syncs version 3.0.1 across manifest.json, background.js, and popup.html', () => {
    const manifest = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'manifest.json'), 'utf8'));
    assert.equal(manifest.version, '3.0.1');
    assert.deepEqual(manifest.optional_host_permissions, [
      'http://localhost:*/*',
      'http://127.0.0.1:*/*',
    ]);
    assert.ok(manifest.host_permissions.includes('http://localhost:5000/*'));

    const bgSrc = fs.readFileSync(path.join(EXT_DIR, 'background.js'), 'utf8');
    assert.match(bgSrc, /'3\.0\.1'/);
    assert.doesNotMatch(bgSrc, /3\.0\.0/);

    const popupHtml = fs.readFileSync(path.join(EXT_DIR, 'popup.html'), 'utf8');
    assert.match(popupHtml, /v3\.0\.1/);
    assert.match(popupHtml, /Alt\+K/);
    assert.doesNotMatch(popupHtml, /3\.0\.0/);
  });
});

describe('v3.0.0 default clean web board & Bullet override', () => {
  it('defaults showArrows to false so web board stays clean until enabled or bulletMode is active', () => {
    assert.equal(KazakSettings.DEFAULT_SETTINGS.showArrows, false);
    assert.equal(KazakSettings.normalizeSettings(null).showArrows, false);
    assert.equal(KazakSettings.normalizeSettings({}).showArrows, false);

    const defaultPlan = KazakSettings.planOverlay(SAMPLE_ANALYSIS, null);
    assert.equal(defaultPlan.mode, 'none');
    assert.equal(defaultPlan.arrows.length, 0);

    const bulletOverrideEff = KazakSettings.resolveEffectiveOverlaySettings({ bulletMode: true });
    assert.equal(bulletOverrideEff.raw.showArrows, false);
    assert.equal(bulletOverrideEff.effectiveShowArrows, true);
    assert.equal(bulletOverrideEff.effectiveBestMoveOnly, true);

    const bulletPlan = KazakSettings.planOverlay(SAMPLE_ANALYSIS, { bulletMode: true });
    assert.equal(bulletPlan.mode, 'arrows');
    assert.equal(bulletPlan.instant, true);
    assert.equal(bulletPlan.arrows.length, 1);
    assert.equal(bulletPlan.arrows[0].move, 'c1g5');
    assert.equal(bulletPlan.threatArrow, null);
  });
});

describe('hasValidKings', () => {
  const makeEmptyGrid = () => Array.from({ length: 8 }, () => Array(8).fill('.'));

  it('returns true only when exactly one white king and one black king exist', () => {
    const grid = makeEmptyGrid();
    grid[7][4] = 'K';
    grid[0][4] = 'k';
    assert.equal(KazakSettings.hasValidKings(grid), true);
  });

  it('returns false when a king is missing (e.g. mid-drag/animation DOM) or duplicated', () => {
    const missingBlack = makeEmptyGrid();
    missingBlack[7][4] = 'K';
    assert.equal(KazakSettings.hasValidKings(missingBlack), false);

    const dupWhite = makeEmptyGrid();
    dupWhite[7][4] = 'K';
    dupWhite[6][4] = 'K';
    dupWhite[0][4] = 'k';
    assert.equal(KazakSettings.hasValidKings(dupWhite), false);

    assert.equal(KazakSettings.hasValidKings(null), false);
    assert.equal(KazakSettings.hasValidKings([]), false);
  });
});

describe('resolveObserverDebounceMs', () => {
  it('returns 18ms when bulletMode is true', () => {
    assert.equal(KazakSettings.resolveObserverDebounceMs({ bulletMode: true }), 18);
  });

  it('returns 100ms when bulletMode is false or settings are missing', () => {
    assert.equal(KazakSettings.resolveObserverDebounceMs({ bulletMode: false }), 100);
    assert.equal(KazakSettings.resolveObserverDebounceMs(null), 100);
    assert.equal(KazakSettings.resolveObserverDebounceMs(undefined), 100);
  });
});

describe('resolveEffectiveOverlaySettings parent-child matrix', () => {
  it('enforces full Cartesian parent-child invariants across all boolean combinations', () => {
    const bools = [false, true];
    for (const bulletMode of bools) {
      for (const showArrows of bools) {
        for (const bestMoveOnly of bools) {
          for (const showThreatArrow of bools) {
            for (const brilliantMode of bools) {
              for (const compactHint of bools) {
                const input = {
                  bulletMode,
                  showArrows,
                  bestMoveOnly,
                  showThreatArrow,
                  brilliantMode,
                  compactHint,
                };
                const snapshot = { ...input };
                const eff = KazakSettings.resolveEffectiveOverlaySettings(input);

                // Input preferences are never mutated
                assert.deepEqual(input, snapshot);

                const expectedEffectiveArrows = showArrows || bulletMode;
                assert.equal(eff.effectiveBulletMode, bulletMode);
                assert.equal(eff.effectiveShowArrows, expectedEffectiveArrows);
                assert.equal(eff.effectiveCompactHint, compactHint);
                assert.equal(eff.disableAnimations, bulletMode);
                assert.equal(eff.observerDebounceMs, bulletMode ? 18 : 100);
                assert.equal(eff.isSuspendedByBullet, bulletMode);
                assert.equal(eff.isSuspendedByArrowsOff, !expectedEffectiveArrows);

                if (!expectedEffectiveArrows) {
                  assert.equal(eff.effectiveBestMoveOnly, false);
                  assert.equal(eff.effectiveShowThreatArrow, false);
                } else if (bulletMode) {
                  assert.equal(eff.effectiveBestMoveOnly, true);
                  assert.equal(eff.effectiveShowThreatArrow, false);
                } else {
                  assert.equal(eff.effectiveBestMoveOnly, bestMoveOnly);
                  assert.equal(eff.effectiveShowThreatArrow, showThreatArrow);
                }

                assert.equal(eff.effectiveBrilliantMode, bulletMode ? false : brilliantMode);
              }
            }
          }
        }
      }
    }
  });

  it('restores original child preferences cleanly when toggling bulletMode or showArrows back', () => {
    const prefs = {
      showArrows: true,
      bestMoveOnly: false,
      showThreatArrow: true,
      brilliantMode: true,
      bulletMode: false,
    };

    const before = KazakSettings.resolveEffectiveOverlaySettings(prefs);
    assert.equal(before.effectiveBestMoveOnly, false);
    assert.equal(before.effectiveShowThreatArrow, true);
    assert.equal(before.effectiveBrilliantMode, true);

    const duringBullet = KazakSettings.resolveEffectiveOverlaySettings({ ...prefs, bulletMode: true });
    assert.equal(duringBullet.effectiveBestMoveOnly, true);
    assert.equal(duringBullet.effectiveShowThreatArrow, false);
    assert.equal(duringBullet.effectiveBrilliantMode, false);
    assert.equal(duringBullet.disableAnimations, true);

    const afterBullet = KazakSettings.resolveEffectiveOverlaySettings({ ...prefs, bulletMode: false });
    assert.equal(afterBullet.effectiveBestMoveOnly, false);
    assert.equal(afterBullet.effectiveShowThreatArrow, true);
    assert.equal(afterBullet.effectiveBrilliantMode, true);
    assert.equal(afterBullet.disableAnimations, false);

    const arrowsOff = KazakSettings.resolveEffectiveOverlaySettings({ ...prefs, showArrows: false });
    assert.equal(arrowsOff.effectiveShowArrows, false);
    assert.equal(arrowsOff.effectiveBestMoveOnly, false);
    assert.equal(arrowsOff.effectiveShowThreatArrow, false);
    assert.equal(arrowsOff.isSuspendedByArrowsOff, true);

    const arrowsBackOn = KazakSettings.resolveEffectiveOverlaySettings({ ...prefs, showArrows: true });
    assert.equal(arrowsBackOn.effectiveShowThreatArrow, true);
    assert.equal(arrowsBackOn.isSuspendedByArrowsOff, false);
  });
});

describe('ARROW_THEMES and planOverlay', () => {
  it('exposes classic, high-contrast, and Okabe-Ito colorblind themes', () => {
    assert.ok(KazakSettings.ARROW_THEMES.classic);
    assert.ok(KazakSettings.ARROW_THEMES['high-contrast']);
    assert.ok(KazakSettings.ARROW_THEMES.colorblind);

    const cb = KazakSettings.ARROW_THEMES.colorblind;
    assert.equal(cb.moves[0].color, '#0072B2');
    assert.equal(cb.moves[1].color, '#E69F00');
    assert.equal(cb.moves[2].color, '#56B4E9');
    assert.equal(cb.threat.color, '#D55E00');

    assert.equal(KazakSettings.ARROW_THEMES.classic.threat.color, '#EF4444');
    assert.equal(KazakSettings.ARROW_THEMES['high-contrast'].threat.color, '#EF4444');
  });

  it('clamps arrowOpacity to 0.4..1.0 and scales arrow alpha accordingly', () => {
    const low = KazakSettings.planOverlay(SAMPLE_ANALYSIS, {
      showArrows: true,
      arrowTheme: 'classic',
      arrowOpacity: 0.1,
      brilliantMode: false,
    });
    assert.equal(low.opacity, 0.4);
    assert.equal(low.arrows[0].alpha, 0.4);

    const high = KazakSettings.planOverlay(SAMPLE_ANALYSIS, {
      showArrows: true,
      arrowTheme: 'high-contrast',
      arrowOpacity: 2.5,
      brilliantMode: false,
    });
    assert.equal(high.opacity, 1.0);
    assert.equal(high.arrows[0].alpha, 1.0);
    assert.equal(high.arrows[0].color, KazakSettings.ARROW_THEMES['high-contrast'].moves[0].color);

    const def = KazakSettings.planOverlay(SAMPLE_ANALYSIS, {
      showArrows: true,
      arrowOpacity: Number.NaN,
      brilliantMode: false,
    });
    assert.equal(def.opacity, 0.85);
    assert.equal(def.arrows[0].alpha, 0.85);
  });

  it('renders dashed opponent threat arrow when showArrows && showThreatArrow && !bulletMode', () => {
    const planClassic = KazakSettings.planOverlay(SAMPLE_ANALYSIS, {
      showArrows: true,
      showThreatArrow: true,
      bulletMode: false,
      brilliantMode: true,
      arrowTheme: 'classic',
      arrowOpacity: 0.85,
    });
    assert.equal(planClassic.mode, 'arrows');
    assert.equal(planClassic.instant, false);
    assert.equal(planClassic.arrows.length, 4); // 3 PV + 1 separate brilliant arrow
    assert.ok(planClassic.threatArrow);
    assert.equal(planClassic.threatArrow.move, 'c5f2');
    assert.equal(planClassic.threatArrow.isThreat, true);
    assert.equal(planClassic.threatArrow.dashed, true);
    assert.equal(planClassic.threatArrow.color, '#EF4444');

    // Supports MoveInfo object for threatMove as well as UCI string
    const planCb = KazakSettings.planOverlay(
      { ...SAMPLE_ANALYSIS, threatMove: { move: 'd6d5', san: 'd5' } },
      { showArrows: true, showThreatArrow: true, bulletMode: false, arrowTheme: 'colorblind' }
    );
    assert.ok(planCb.threatArrow);
    assert.equal(planCb.threatArrow.move, 'd6d5');
    assert.equal(planCb.threatArrow.color, '#D55E00');
  });

  it('enforces Bullet 1-min instant mode: 1 best arrow, instant=true, no threat arrow, no brilliant purple', () => {
    const plan = KazakSettings.planOverlay(SAMPLE_ANALYSIS, {
      showArrows: true,
      bestMoveOnly: false,
      showThreatArrow: true,
      brilliantMode: true,
      bulletMode: true,
      arrowTheme: 'colorblind',
    });

    assert.equal(plan.mode, 'arrows');
    assert.equal(plan.instant, true);
    assert.equal(plan.arrows.length, 1);
    assert.equal(plan.arrows[0].move, 'c1g5');
    assert.equal(plan.arrows[0].brilliant, false);
    assert.equal(plan.arrows[0].color, '#0072B2');
    assert.equal(plan.threatArrow, null);
  });

  it('returns mode=none when showArrows is false, and mode=hint when compactHint is true', () => {
    const hidden = KazakSettings.planOverlay(SAMPLE_ANALYSIS, { showArrows: false, showThreatArrow: true });
    assert.equal(hidden.mode, 'none');
    assert.equal(hidden.arrows.length, 0);
    assert.equal(hidden.threatArrow, null);

    const compact = KazakSettings.planOverlay(SAMPLE_ANALYSIS, {
      showArrows: true,
      compactHint: true,
      brilliantMode: true,
      bulletMode: false,
    });
    assert.equal(compact.mode, 'hint');
    assert.equal(compact.arrows.length, 0);
    assert.equal(compact.threatArrow, null);
    assert.equal(compact.hint.text, 'c1 → g5 (Bg5)');
    assert.equal(compact.hint.brilliantText, 'c4 → f7 (Bxf7+)');
    assert.equal(compact.hint.openingText, 'C50 · Italian Game');
  });
});

describe('extractGameIdFromUrl', () => {
  it('parses Chess.com live, daily, analysis, play/online, query, and legacy hash URLs', () => {
    assert.equal(
      KazakSettings.extractGameIdFromUrl('https://www.chess.com/game/live/123456789012'),
      '123456789012'
    );
    assert.equal(
      KazakSettings.extractGameIdFromUrl('https://www.chess.com/game/daily/987654321?tab=moves'),
      '987654321'
    );
    assert.equal(
      KazakSettings.extractGameIdFromUrl('https://www.chess.com/analysis/game/live/555444333'),
      '555444333'
    );
    assert.equal(
      KazakSettings.extractGameIdFromUrl('https://www.chess.com/play/online/777888999'),
      '777888999'
    );
    assert.equal(
      KazakSettings.extractGameIdFromUrl('https://www.chess.com/play/online/game/11223344'),
      '11223344'
    );
    assert.equal(
      KazakSettings.extractGameIdFromUrl('https://www.chess.com/play/online?gameId=99887766'),
      '99887766'
    );
    assert.equal(
      KazakSettings.extractGameIdFromUrl('https://www.chess.com/live#g=44556677'),
      '44556677'
    );
    assert.equal(KazakSettings.extractGameIdFromUrl('https://www.chess.com/play/online/new'), null);
    assert.equal(KazakSettings.extractGameIdFromUrl('https://www.chess.com/puzzles'), null);
  });

  it('parses Lichess 8-char and 12-char player URLs while ignoring non-game routes', () => {
    assert.equal(KazakSettings.extractGameIdFromUrl('https://lichess.org/AbCd1234'), 'AbCd1234');
    assert.equal(KazakSettings.extractGameIdFromUrl('https://lichess.org/XyZ98765/black'), 'XyZ98765');
    assert.equal(KazakSettings.extractGameIdFromUrl('https://lichess.org/AbCd1234wxyz'), 'AbCd1234');
    assert.equal(KazakSettings.extractGameIdFromUrl('https://lichess.org/training'), null);
    assert.equal(KazakSettings.extractGameIdFromUrl('https://lichess.org/analysis'), null);
    assert.equal(KazakSettings.extractGameIdFromUrl('https://lichess.org/@/DrNykterstein'), null);
    assert.equal(KazakSettings.extractGameIdFromUrl('https://lichess.org/'), null);
  });

  it('returns null for unsupported domains or invalid URLs', () => {
    assert.equal(KazakSettings.extractGameIdFromUrl('https://example.com/game/live/12345'), null);
    assert.equal(KazakSettings.extractGameIdFromUrl('not-a-url'), null);
    assert.equal(KazakSettings.extractGameIdFromUrl(''), null);
    assert.equal(KazakSettings.extractGameIdFromUrl(null), null);
  });
});

describe('buildProfileUrl', () => {
  it('builds canonical profile URLs for valid Chess.com and Lichess usernames', () => {
    assert.equal(
      KazakSettings.buildProfileUrl('chess.com', 'Hikaru_99-GM'),
      'https://www.chess.com/member/Hikaru_99-GM'
    );
    assert.equal(
      KazakSettings.buildProfileUrl('lichess', 'DrNykterstein'),
      'https://lichess.org/@/DrNykterstein'
    );
  });

  it('rejects XSS, path traversal, query/hash injection, whitespace, and invalid platforms', () => {
    const badUsers = [
      '',
      '   ',
      '<script>alert(1)</script>',
      'user"onclick=alert(1)',
      "user' OR 1=1--",
      '../admin',
      'foo/bar',
      'user?tab=evil',
      'user#frag',
      'user name',
      'javascript:alert(1)',
      'user%2Fadmin',
      'a'.repeat(51),
      null,
      undefined,
    ];
    for (const u of badUsers) {
      assert.equal(KazakSettings.buildProfileUrl('chess.com', u), null, `Expected null for chess.com user: ${String(u)}`);
      assert.equal(KazakSettings.buildProfileUrl('lichess', u), null, `Expected null for lichess user: ${String(u)}`);
    }
    assert.equal(KazakSettings.buildProfileUrl('unknown', 'ValidUser'), null);
    assert.equal(KazakSettings.buildProfileUrl(null, 'ValidUser'), null);
  });
});

describe('detectNewGameTransition', () => {
  it('(a) detects externalGameId change to a new non-empty id', () => {
    const prev = { externalGameId: '1001', moveCount: 14, userColor: 'w', fen: MIDGAME_FEN };
    const curr = { externalGameId: '1002', moveCount: 0, userColor: 'b', fen: STARTPOS_FEN };
    assert.equal(KazakSettings.detectNewGameTransition(prev, curr), true);

    // Also detects switching directly into another live/daily game mid-game
    const currMid = { externalGameId: '1002', moveCount: 22, userColor: 'w', fen: MIDGAME_FEN };
    assert.equal(KazakSettings.detectNewGameTransition(prev, currMid), true);
  });

  it('(b) detects rematch returning to startpos after prevMoveCount >= 4 on same URL', () => {
    const prev = { externalGameId: 'same-id', moveCount: 12, userColor: 'w', fen: MIDGAME_FEN };
    const curr = { externalGameId: 'same-id', moveCount: 0, userColor: 'w', fen: STARTPOS_FEN };
    assert.equal(KazakSettings.detectNewGameTransition(prev, curr), true);
  });

  it('(c) detects move-count drop to <= 1 from >= 4 even if 1st move already played', () => {
    const prev = { externalGameId: 'same-id', moveCount: 18, userColor: 'w', fen: MIDGAME_FEN };
    const afterE4 = 'rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1';
    const curr = { externalGameId: 'same-id', moveCount: 1, userColor: 'w', fen: afterE4 };
    assert.equal(KazakSettings.detectNewGameTransition(prev, curr), true);
  });

  it('(d) detects userColor flip with reset move count (e.g. fast abort/rematch)', () => {
    const prev = { externalGameId: 'same-id', moveCount: 2, userColor: 'w', fen: MIDGAME_FEN };
    const curr = { externalGameId: 'same-id', moveCount: 0, userColor: 'b', fen: STARTPOS_FEN };
    assert.equal(KazakSettings.detectNewGameTransition(prev, curr), true);
  });

  it('guards against false positives during mid-game reload, normal moves, takebacks, and manual board flips', () => {
    // Mid-game page reload (prevSnapshot is null)
    const midgame = { externalGameId: 'game-9', moveCount: 24, userColor: 'w', fen: MIDGAME_FEN };
    assert.equal(KazakSettings.detectNewGameTransition(null, midgame), false);
    assert.equal(KazakSettings.detectNewGameTransition(undefined, midgame), false);

    // Normal mid-game move progression
    assert.equal(
      KazakSettings.detectNewGameTransition(
        midgame,
        { externalGameId: 'game-9', moveCount: 25, userColor: 'w', fen: MIDGAME_FEN }
      ),
      false
    );

    // Lichess takeback (move count drops from 24 to 22, not <= 1 and not startpos)
    assert.equal(
      KazakSettings.detectNewGameTransition(
        midgame,
        { externalGameId: 'game-9', moveCount: 22, userColor: 'w', fen: MIDGAME_FEN }
      ),
      false
    );

    // Manual board flip mid-game without move count reset
    assert.equal(
      KazakSettings.detectNewGameTransition(
        midgame,
        { externalGameId: 'game-9', moveCount: 24, userColor: 'b', fen: MIDGAME_FEN }
      ),
      false
    );

    // Early opening moves (0 -> 1 -> 2 -> 3)
    assert.equal(
      KazakSettings.detectNewGameTransition(
        { externalGameId: 'game-9', moveCount: 0, userColor: 'w', fen: STARTPOS_FEN },
        { externalGameId: 'game-9', moveCount: 1, userColor: 'w', fen: MIDGAME_FEN }
      ),
      false
    );
  });
});

describe('overlaySignature', () => {
  it('changes whenever bulletMode, showThreatArrow, arrowTheme, arrowOpacity, or threatMove changes', () => {
    const baseSettings = {
      showArrows: true,
      bestMoveOnly: false,
      compactHint: false,
      brilliantMode: true,
      bulletMode: false,
      showThreatArrow: true,
      arrowTheme: 'classic',
      arrowOpacity: 0.85,
    };

    const baseSig = KazakSettings.overlaySignature(SAMPLE_ANALYSIS, baseSettings, false);
    assert.equal(baseSig, KazakSettings.overlaySignature(SAMPLE_ANALYSIS, { ...baseSettings }, false));

    assert.notEqual(baseSig, KazakSettings.overlaySignature(SAMPLE_ANALYSIS, { ...baseSettings, bulletMode: true }, false));
    assert.notEqual(baseSig, KazakSettings.overlaySignature(SAMPLE_ANALYSIS, { ...baseSettings, showThreatArrow: false }, false));
    assert.notEqual(baseSig, KazakSettings.overlaySignature(SAMPLE_ANALYSIS, { ...baseSettings, arrowTheme: 'colorblind' }, false));
    assert.notEqual(baseSig, KazakSettings.overlaySignature(SAMPLE_ANALYSIS, { ...baseSettings, arrowOpacity: 0.6 }, false));
    assert.notEqual(baseSig, KazakSettings.overlaySignature({ ...SAMPLE_ANALYSIS, threatMove: 'd6d5' }, baseSettings, false));
    assert.notEqual(baseSig, KazakSettings.overlaySignature(SAMPLE_ANALYSIS, baseSettings, true));
  });
});

describe('backend port clamping & popup descriptors', () => {
  it('clamps backendPort to 1024..65535 with 5000 fallback', () => {
    assert.equal(KazakSettings.clampBackendPort(5000), 5000);
    assert.equal(KazakSettings.clampBackendPort('5105'), 5105);
    assert.equal(KazakSettings.clampBackendPort(80), 1024);
    assert.equal(KazakSettings.clampBackendPort(70000), 65535);
    assert.equal(KazakSettings.clampBackendPort('abc'), 5000);
    assert.equal(KazakSettings.clampBackendPort(null), 5000);
  });

  it('formats Skill Profile and Bullet engine summaries cleanly', () => {
    assert.equal(KazakSettings.formatSkillProfile({ engineSkillProfile: 'max' }), 'Max (SF17)');
    assert.equal(KazakSettings.formatSkillProfile({ engineSkillProfile: 'club' }), 'Club (~1800)');
    assert.equal(
      KazakSettings.formatSkillProfile({ engineSkillProfile: 'custom', engineLimitStrength: true, engineUciElo: 2050 }),
      'Custom (~2050)'
    );
    assert.equal(
      KazakSettings.formatSkillProfile({ engineSkillProfile: 'custom', engineLimitStrength: false, engineSkillLevel: 12 }),
      'Custom (Skill 12)'
    );
    assert.match(KazakSettings.formatEngineSummary({ bulletMode: true, engineThreads: 4 }), /Bullet 1'/);
  });

  it('includes Bullet 1\' and Threat arrow in describeModes with accurate suspension flags', () => {
    const modes = KazakSettings.describeModes({
      showArrows: true,
      bulletMode: true,
      brilliantMode: true,
      showThreatArrow: true,
    });
    const byKey = Object.fromEntries(modes.map(m => [m.key, m]));
    assert.equal(byKey.bulletMode.label, "Bullet 1'");
    assert.equal(byKey.bulletMode.effectiveOn, true);
    assert.equal(byKey.brilliantMode.effectiveOn, false);
    assert.equal(byKey.brilliantMode.suspended, true);
    assert.equal(byKey.showThreatArrow.effectiveOn, false);
    assert.equal(byKey.showThreatArrow.suspended, true);
  });
});

describe('cleanDisplayName', () => {
  it('strips chess title prefixes and trailing ratings while preserving Unicode, Bot, and ASCII names', () => {
    assert.equal(KazakSettings.cleanDisplayName('GM Hikaru (3215)'), 'Hikaru');
    assert.equal(KazakSettings.cleanDisplayName('IM Levy_Rozman (2410)'), 'Levy_Rozman');
    assert.equal(KazakSettings.cleanDisplayName('WGM Anna-Maja'), 'Anna-Maja');
    assert.equal(KazakSettings.cleanDisplayName('BOT Nelson (1300)'), 'Nelson');
    assert.equal(KazakSettings.cleanDisplayName('[BOT] Martin (250)'), 'Martin');
    assert.equal(KazakSettings.cleanDisplayName('Cô giáo Mai (1500)'), 'Cô giáo Mai');
    assert.equal(KazakSettings.cleanDisplayName('Cô giáo Mai'), 'Cô giáo Mai');
    assert.equal(KazakSettings.cleanDisplayName('Nhanduc2912'), 'Nhanduc2912');
    assert.equal(KazakSettings.cleanDisplayName('Dr. Wolf'), 'Dr. Wolf');
    assert.equal(KazakSettings.cleanDisplayName('Guest849201'), 'Guest849201');
  });

  it('truncates overlong names to 50 chars and rejects placeholders or unsafe markup', () => {
    const longName = 'A'.repeat(65);
    assert.equal(KazakSettings.cleanDisplayName(longName).length, 50);

    const placeholders = [
      '',
      '   ',
      'Opponent',
      'opponent',
      'Đối thủ',
      'Waiting',
      'Waiting...',
      'Waiting…',
      'Đang chờ',
      'Đang chờ...',
      'Choose a Bot',
      'Chọn máy',
      'Player',
      'Guest',
      '...',
      '<script>alert(1)</script>',
      null,
      undefined,
    ];
    for (const p of placeholders) {
      assert.equal(KazakSettings.cleanDisplayName(p), '', `Expected empty string for placeholder: ${String(p)}`);
    }
  });
});

describe('extractProfileSlug', () => {
  it('extracts safe ASCII username slugs from Chess.com /member/, Lichess /@/, or plain usernames', () => {
    assert.equal(KazakSettings.extractProfileSlug('/member/Nhanduc2912'), 'Nhanduc2912');
    assert.equal(
      KazakSettings.extractProfileSlug('https://www.chess.com/member/Hikaru_99-GM?tab=games'),
      'Hikaru_99-GM'
    );
    assert.equal(KazakSettings.extractProfileSlug('/@/DrNykterstein'), 'DrNykterstein');
    assert.equal(
      KazakSettings.extractProfileSlug('https://lichess.org/@/DrNykterstein/all'),
      'DrNykterstein'
    );
    assert.equal(KazakSettings.extractProfileSlug('Nhanduc2912'), 'Nhanduc2912');
  });

  it('returns null for Bot/Unicode/spaced display names, placeholders, and unsafe URLs', () => {
    const nonSlugs = [
      'Cô giáo Mai',
      'Coach Danny',
      'BOT Nelson',
      'Dr. Wolf',
      'Opponent',
      'Waiting...',
      'Đối thủ',
      'Choose a Bot',
      '/member/../admin',
      'https://evil.com/member/Nhanduc2912',
      'javascript:alert(1)',
      '<script>alert(1)</script>',
      '',
      null,
      undefined,
    ];
    for (const raw of nonSlugs) {
      assert.equal(KazakSettings.extractProfileSlug(raw), null, `Expected null slug for: ${String(raw)}`);
    }
  });
});

describe('normalizeGameResult', () => {
  it('parses explicit scores, English results, and Vietnamese results', () => {
    assert.equal(KazakSettings.normalizeGameResult('1-0'), '1-0');
    assert.equal(KazakSettings.normalizeGameResult('0-1'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('1/2-1/2'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('½-½'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('White won by checkmate'), '1-0');
    assert.equal(KazakSettings.normalizeGameResult('Black won on time'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Draw by repetition'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('Stalemate'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('Insufficient material'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('TimeVsInsufficient'), '1/2-1/2');

    assert.equal(KazakSettings.normalizeGameResult('Trắng thắng'), '1-0');
    assert.equal(KazakSettings.normalizeGameResult('Đen thắng do đầu hàng'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Hòa'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('Cờ hòa'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('Bế tắc'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('Hòa do lặp nước'), '1/2-1/2');
    assert.equal(KazakSettings.normalizeGameResult('Không đủ quân chiếu hết'), '1/2-1/2');
  });

  it('maps relative outcomes (You won/lost, Bạn thắng/thua) via userColor', () => {
    assert.equal(KazakSettings.normalizeGameResult('You won!', 'w'), '1-0');
    assert.equal(KazakSettings.normalizeGameResult('You Win', 'b'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Victory', 'b'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('You lost', 'w'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Defeat', 'b'), '1-0');

    assert.equal(KazakSettings.normalizeGameResult('Bạn thắng!', 'w'), '1-0');
    assert.equal(KazakSettings.normalizeGameResult('Bạn thắng!', 'b'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Bạn đã thắng • Chiếu hết', 'b'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Chiến thắng', 'w'), '1-0');
    assert.equal(KazakSettings.normalizeGameResult('Bạn thua', 'w'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Bạn đã thua • Hết giờ', 'b'), '1-0');
    assert.equal(KazakSettings.normalizeGameResult('Thất bại', 'w'), '0-1');
  });

  it('returns * for ambiguous reason-only text unless paired with winner/score', () => {
    assert.equal(KazakSettings.normalizeGameResult('Chiếu hết', 'w'), '*');
    assert.equal(KazakSettings.normalizeGameResult('Hết giờ', 'b'), '*');
    assert.equal(KazakSettings.normalizeGameResult('Đầu hàng', 'w'), '*');
    assert.equal(KazakSettings.normalizeGameResult('Checkmate', 'w'), '*');

    assert.equal(KazakSettings.normalizeGameResult('Chiếu hết • 0-1', 'w'), '0-1');
    assert.equal(KazakSettings.normalizeGameResult('Bạn thắng! bằng Chiếu hết', 'b'), '0-1');
    assert.equal(
      KazakSettings.normalizeGameResult('Nelson Thắng bằng Chiếu hết', 'w', {
        whiteName: 'Nhanduc2912',
        blackName: 'Nelson',
      }),
      '0-1'
    );
  });
});

describe('parseClockSeconds', () => {
  it('parses MM:SS, M:SS.t, and H:MM:SS clocks into integer seconds', () => {
    assert.equal(KazakSettings.parseClockSeconds('10:00'), 600);
    assert.equal(KazakSettings.parseClockSeconds('0:14.2'), 14);
    assert.equal(KazakSettings.parseClockSeconds('00:09'), 9);
    assert.equal(KazakSettings.parseClockSeconds('1:05:30'), 3930);
    assert.equal(KazakSettings.parseClockSeconds('09:42'), 582);
    assert.equal(KazakSettings.parseClockSeconds('00 : 14 . 8'), 14);
  });

  it('returns null for invalid clock strings', () => {
    assert.equal(KazakSettings.parseClockSeconds(''), null);
    assert.equal(KazakSettings.parseClockSeconds('1500'), null);
    assert.equal(KazakSettings.parseClockSeconds('10:75'), null);
    assert.equal(KazakSettings.parseClockSeconds('-0:10'), null);
    assert.equal(KazakSettings.parseClockSeconds(null), null);
    assert.equal(KazakSettings.parseClockSeconds(undefined), null);
  });
});

describe('extractSanFromMoveNode', () => {
  it('reconstructs piece SAN with figurinePiece, pawn promotions, castling, and avoids double-prefixing', () => {
    assert.equal(KazakSettings.extractSanFromMoveNode('f3', 'N'), 'Nf3');
    assert.equal(KazakSettings.extractSanFromMoveNode('xd5+', 'Q'), 'Qxd5+');
    assert.equal(KazakSettings.extractSanFromMoveNode('ae1', 'R'), 'Rae1');
    assert.equal(KazakSettings.extractSanFromMoveNode('xf7+', 'B'), 'Bxf7+');
    assert.equal(KazakSettings.extractSanFromMoveNode('Nf3', 'N'), 'Nf3');
    assert.equal(KazakSettings.extractSanFromMoveNode('Qxd5+', 'Q'), 'Qxd5+');
    assert.equal(KazakSettings.extractSanFromMoveNode('O-O', ''), 'O-O');
    assert.equal(KazakSettings.extractSanFromMoveNode('O-O-O+', ''), 'O-O-O+');
    assert.equal(KazakSettings.extractSanFromMoveNode('0-0'), 'O-O');
    assert.equal(KazakSettings.extractSanFromMoveNode('e8=Q#'), 'e8=Q#');
    assert.equal(KazakSettings.extractSanFromMoveNode('e8=+', 'Q'), 'e8=Q+');
    assert.equal(KazakSettings.extractSanFromMoveNode('exd8=#', 'N'), 'exd8=N#');
    assert.equal(KazakSettings.extractSanFromMoveNode('e4'), 'e4');
    assert.equal(KazakSettings.extractSanFromMoveNode('1. e4'), 'e4');
    assert.equal(KazakSettings.extractSanFromMoveNode('♘f3!'), 'Nf3');
  });

  it('returns null for illegal or non-move tokens', () => {
    assert.equal(KazakSettings.extractSanFromMoveNode('xd5+', ''), null);
    assert.equal(KazakSettings.extractSanFromMoveNode('NNf3', ''), null);
    assert.equal(KazakSettings.extractSanFromMoveNode('1-0', ''), null);
    assert.equal(KazakSettings.extractSanFromMoveNode('...', ''), null);
    assert.equal(KazakSettings.extractSanFromMoveNode('e8', ''), null);
    assert.equal(KazakSettings.extractSanFromMoveNode('', ''), null);
    assert.equal(KazakSettings.extractSanFromMoveNode(null, 'N'), null);
  });
});

describe('detectGamePhase', () => {
  it('classifies lobby, playing, and ended phases across home, bot picker, matchmaking, live, and finished games', () => {
    // Ended via result or banner
    assert.equal(
      KazakSettings.detectGamePhase({ pathname: '/game/live/123', plyCount: 42, isStartpos: false, gameResult: '1-0' }),
      'ended'
    );
    assert.equal(
      KazakSettings.detectGamePhase({ pathname: '/play/computer', plyCount: 30, isStartpos: false, gameResult: '*', hasGameOverBanner: true }),
      'ended'
    );

    // Home routes
    assert.equal(
      KazakSettings.detectGamePhase({ pathname: '/', plyCount: 0, isStartpos: true, gameResult: '*' }),
      'lobby'
    );
    assert.equal(
      KazakSettings.detectGamePhase({ pathname: '/home', plyCount: 0, isStartpos: true, gameResult: '*' }),
      'lobby'
    );

    // Bot picker open on /play/computer before clicking Play
    assert.equal(
      KazakSettings.detectGamePhase({
        pathname: '/play/computer',
        externalGameId: null,
        plyCount: 0,
        isStartpos: true,
        gameResult: '*',
        hasGameOverBanner: false,
        hasBotPickerOpen: true,
        hasMoveListDom: false,
        hasActiveClocks: false,
        whiteName: 'Nhanduc2912',
        blackName: 'Nelson',
      }),
      'lobby'
    );

    // Unpaired seek / decorative startpos board without move list or clocks or game ID
    assert.equal(
      KazakSettings.detectGamePhase({
        pathname: '/play/online',
        externalGameId: null,
        plyCount: 0,
        isStartpos: true,
        gameResult: '*',
        hasGameOverBanner: false,
        hasBotPickerOpen: false,
        hasMoveListDom: false,
        hasActiveClocks: false,
        whiteName: 'Nhanduc2912',
        blackName: 'Hikaru',
      }),
      'lobby'
    );

    // Matchmaking preview with clock visible, but opponent still unseated ("Opponent" / "Waiting...")
    assert.equal(
      KazakSettings.detectGamePhase({
        pathname: '/play/online',
        externalGameId: null,
        plyCount: 0,
        isStartpos: true,
        gameResult: '*',
        hasGameOverBanner: false,
        hasBotPickerOpen: false,
        hasMoveListDom: false,
        hasActiveClocks: true,
        whiteName: 'Nhanduc2912',
        blackName: 'Waiting...',
      }),
      'lobby'
    );

    // Bot game after clicking Play (bot picker closed, move list mounted, both names seated)
    assert.equal(
      KazakSettings.detectGamePhase({
        pathname: '/play/computer',
        externalGameId: null,
        plyCount: 0,
        isStartpos: true,
        gameResult: '*',
        hasGameOverBanner: false,
        hasBotPickerOpen: false,
        hasMoveListDom: true,
        hasActiveClocks: false,
        whiteName: 'Nhanduc2912',
        blackName: 'Cô giáo Mai',
      }),
      'playing'
    );

    // Live game URL at move 0
    assert.equal(
      KazakSettings.detectGamePhase({
        pathname: '/game/live/9988776655',
        externalGameId: '9988776655',
        plyCount: 0,
        isStartpos: true,
        gameResult: '*',
      }),
      'playing'
    );

    // Mid-game
    assert.equal(
      KazakSettings.detectGamePhase({
        pathname: '/play/computer',
        externalGameId: null,
        plyCount: 2,
        isStartpos: false,
        gameResult: '*',
      }),
      'playing'
    );
  });
});

describe('content.js v3.0.0 runtime contracts (overlay gate, Alt+K focus hotkey, gameMeta fields)', () => {
  it('includes strict overlay gating, Alt+K focus toast, and v3.0.0 gameMeta payload fields without auto-play', () => {
    const contentSrc = fs.readFileSync(path.join(EXT_DIR, 'content.js'), 'utf8');
    assert.match(contentSrc, /KeyK/);
    assert.match(contentSrc, /kazak-focus-toast/);
    assert.match(contentSrc, /kazak • Đã ẩn gợi ý web \(Alt\+K\)/);
    assert.match(contentSrc, /kazak • Đã hiện gợi ý web \(Alt\+K\)/);
    assert.match(contentSrc, /isContentEditable/);
    assert.match(contentSrc, /gamePhase/);
    assert.match(contentSrc, /moveHistorySan/);
    assert.match(contentSrc, /whiteClockSeconds/);
    assert.match(contentSrc, /blackClockSeconds/);
    assert.match(contentSrc, /timeTroubleTurbo/);

    // Hard scope boundary: never dispatch synthetic clicks or mouse events on boards
    assert.doesNotMatch(contentSrc, /dispatchEvent\s*\(\s*new\s+(?:Mouse|Pointer|Keyboard)Event/);
  });

  it('executes Alt+K focus toggle, strict phase overlay gating, figurine SAN scraping, and <15s turbo in VM harness', async () => {
    const windowListeners = new Map();
    const sentMessages = [];
    const appendedEls = new Map();

    const makeStubEl = (tag = 'DIV', opts = {}) => {
      const children = [];
      const attrs = new Map(Object.entries(opts.attrs || {}));
      const el = {
        nodeType: 1,
        tagName: tag.toUpperCase(),
        id: opts.id || '',
        className: opts.className || '',
        textContent: opts.textContent || '',
        isContentEditable: !!opts.isContentEditable,
        style: {},
        dataset: {},
        classList: {
          contains: (cls) => (opts.classes || []).includes(cls),
          [Symbol.iterator]: function* () { yield* (opts.classes || []); },
        },
        parentElement: null,
        childNodes: opts.childNodes || [],
        children,
        getAttribute: (k) => (attrs.has(k) ? attrs.get(k) : null),
        setAttribute: (k, v) => { if (k === 'id') el.id = String(v); attrs.set(k, String(v)); },
        appendChild: (c) => { c.parentElement = el; children.push(c); if (c.id) appendedEls.set(c.id, c); return c; },
        remove: () => {
          if (el.parentElement) {
            const idx = el.parentElement.children.indexOf(el);
            if (idx >= 0) el.parentElement.children.splice(idx, 1);
          }
          if (el.id) appendedEls.delete(el.id);
        },
        querySelectorAll: (sel) => {
          if (sel.includes('line,circle')) {
            return children.filter(c => c.tagName === 'LINE' || c.tagName === 'CIRCLE');
          }
          return opts.queryAll ? (opts.queryAll(sel) || []) : [];
        },
        querySelector: (sel) => (opts.query ? opts.query(sel) : null),
        matches: (sel) => (opts.matches ? opts.matches(sel) : false),
        closest: () => null,
        getBoundingClientRect: () => ({ left: 100, top: 100, width: 400, height: 400 }),
      };
      return el;
    };

    // Build 4-ply board (1. e4 e5 2. Nf3 Nc6) with both kings + pieces
    const boardPieces = [
      makeStubEl('DIV', { classes: ['piece', 'wk', 'square-51'] }),
      makeStubEl('DIV', { classes: ['piece', 'bk', 'square-58'] }),
      makeStubEl('DIV', { classes: ['piece', 'wp', 'square-54'] }),
      makeStubEl('DIV', { classes: ['piece', 'bp', 'square-55'] }),
      makeStubEl('DIV', { classes: ['piece', 'wn', 'square-63'] }),
      makeStubEl('DIV', { classes: ['piece', 'bn', 'square-36'] }),
    ];
    const boardEl = makeStubEl('WC-CHESS-BOARD', {
      queryAll: (sel) => (sel.includes('piece') ? boardPieces : []),
    });

    const makeMoveNode = (ply, text, fig = '') => {
      const figSpan = fig ? makeStubEl('SPAN', { attrs: { 'data-figurine': fig } }) : null;
      const textNode = { nodeType: 3, nodeValue: text };
      return makeStubEl('DIV', {
        attrs: { 'data-ply': String(ply) },
        textContent: text,
        childNodes: figSpan ? [figSpan, textNode] : [textNode],
        query: (sel) => (sel === '[data-figurine]' ? figSpan : null),
      });
    };
    const moveNodes = [
      makeMoveNode(1, 'e4'),
      makeMoveNode(2, 'e5'),
      makeMoveNode(3, 'f3', 'N'),
      makeMoveNode(4, 'c6', 'N'),
    ];

    const topPlayer = makeStubEl('DIV', {
      textContent: 'BOT Cô giáo Mai (1500)',
      query: (sel) => {
        if (sel.includes('bot-name')) return makeStubEl('SPAN', { textContent: 'Cô giáo Mai' });
        if (sel.includes('rating')) return makeStubEl('SPAN', { textContent: '(1500)' });
        if (sel.includes('clock')) return makeStubEl('SPAN', { textContent: '04:52', matches: () => true });
        return null;
      },
    });
    const bottomPlayer = makeStubEl('DIV', {
      textContent: 'Nhanduc2912 (1620)',
      query: (sel) => {
        if (sel.includes('user-tagline-username')) return makeStubEl('A', { textContent: 'Nhanduc2912', attrs: { href: '/member/Nhanduc2912' } });
        if (sel.includes('href*="/member/"')) return makeStubEl('A', { textContent: 'Nhanduc2912', attrs: { href: '/member/Nhanduc2912' } });
        if (sel.includes('rating')) return makeStubEl('SPAN', { textContent: '(1620)' });
        if (sel.includes('clock')) return makeStubEl('SPAN', { textContent: '0:12.4', matches: () => true });
        return null;
      },
    });
    const moveListContainer = makeStubEl('WC-SIMPLE-MOVE-LIST', { textContent: '1. e4 e5 2. Nf3 Nc6' });
    let gameOverModal = null;

    const documentStub = {
      activeElement: null,
      body: {
        contains: (el) => !!el && (el === boardEl || appendedEls.has(el.id)),
        appendChild: (el) => { if (el.id) appendedEls.set(el.id, el); return el; },
      },
      getElementById: (id) => appendedEls.get(id) || null,
      createElement: (tag) => makeStubEl(tag),
      createElementNS: (_ns, tag) => makeStubEl(tag),
      querySelector: (sel) => {
        if (sel === 'wc-chess-board') return boardEl;
        if (sel === '#board-layout-player-top') return topPlayer;
        if (sel === '#board-layout-player-bottom') return bottomPlayer;
        if (sel.includes('wc-simple-move-list')) return moveListContainer;
        if (sel === '.game-over-modal-content' && gameOverModal) return gameOverModal;
        return null;
      },
      querySelectorAll: (sel) => {
        if (sel.includes('.main-line-row .node')) return moveNodes;
        if (sel.includes('[data-ply]')) return moveNodes;
        return [];
      },
    };

    let analyzeHandlerSettings = { showArrows: false, bulletMode: true };
    let runtimeListener = null;
    let nextTimerId = 1;
    const pendingTimers = new Map();
    const flushTimers = () => {
      const entries = [...pendingTimers.entries()];
      pendingTimers.clear();
      for (const [, fn] of entries) fn();
    };

    const sandbox = {
      KazakSettings,
      Node: { TEXT_NODE: 3, ELEMENT_NODE: 1 },
      MutationObserver: class { observe() {} disconnect() {} },
      location: { href: 'https://www.chess.com/play/computer', hostname: 'www.chess.com', pathname: '/play/computer' },
      window: {
        innerWidth: 1280,
        innerHeight: 800,
        screenX: 0,
        screenY: 0,
        getComputedStyle: () => ({ display: 'block', visibility: 'visible', opacity: '1' }),
        addEventListener: (ev, fn) => windowListeners.set(ev, fn),
      },
      document: documentStub,
      console: { log() {}, warn() {}, error() {} },
      setTimeout: (fn) => {
        const id = nextTimerId++;
        pendingTimers.set(id, fn);
        return id;
      },
      clearTimeout: (id) => pendingTimers.delete(id),
      setInterval: () => 1,
      clearInterval: () => {},
      chrome: {
        runtime: {
          id: 'kazak-test-ext-id',
          lastError: null,
          onMessage: { addListener: (fn) => { runtimeListener = fn; } },
          sendMessage: (msg, cb) => {
            sentMessages.push(msg);
            if (msg.type === 'ANALYZE_REQUEST' && cb) {
              cb({
                ok: true,
                data: {
                  fen: msg.fen,
                  evaluation: 45,
                  bestMoves: [{ move: 'f1c4', san: 'Bc4', score: 45, depth: 12 }],
                  settings: analyzeHandlerSettings,
                },
              });
            }
            return Promise.resolve();
          },
        },
      },
    };
    sandbox.globalThis = sandbox;

    const contentCode = fs.readFileSync(path.join(EXT_DIR, 'content.js'), 'utf8');
    vm.runInNewContext(contentCode, sandbox);

    // Flush start() timer, then flush debounced onBoardChanged() timer + microtasks
    flushTimers();
    flushTimers();
    await Promise.resolve();
    await Promise.resolve();

    const analyzeReq = sentMessages.find((m) => m.type === 'ANALYZE_REQUEST');
    assert.ok(analyzeReq, 'Expected ANALYZE_REQUEST to be sent');
    assert.equal(analyzeReq.gameMeta.gamePhase, 'playing');
    assert.deepEqual([...analyzeReq.gameMeta.moveHistorySan], ['e4', 'e5', 'Nf3', 'Nc6']);
    assert.equal(analyzeReq.gameMeta.whitePlayer.username, 'Nhanduc2912');
    assert.equal(analyzeReq.gameMeta.whitePlayer.profileUrl, 'https://www.chess.com/member/Nhanduc2912');
    assert.equal(analyzeReq.gameMeta.blackPlayer.username, 'Cô giáo Mai');
    assert.equal(analyzeReq.gameMeta.blackPlayer.profileUrl, null);
    assert.equal(analyzeReq.gameMeta.whiteClockSeconds, 12);
    assert.equal(analyzeReq.gameMeta.blackClockSeconds, 292);
    assert.equal(analyzeReq.gameMeta.timeTroubleTurbo, true);

    // Bullet override drew 1 arrow even though showArrows=false
    const svg = appendedEls.get('ca-svg');
    assert.ok(svg, 'Expected ca-svg overlay during active Bullet game');
    assert.ok(svg.querySelectorAll('line,circle').length > 0, 'Expected drawn arrow elements');

    // Alt+K inside an INPUT must be ignored
    const keydown = windowListeners.get('keydown');
    assert.ok(keydown, 'Expected keydown listener');
    keydown({
      altKey: true, ctrlKey: false, metaKey: false, code: 'KeyK', repeat: false,
      target: { tagName: 'INPUT', isContentEditable: false },
      preventDefault() {},
    });
    assert.ok(svg.querySelectorAll('line,circle').length > 0, 'Alt+K in INPUT must not hide arrows');

    // Alt+K on board hides web overlay and shows focus toast
    let prevented = false;
    keydown({
      altKey: true, ctrlKey: false, metaKey: false, code: 'KeyK', repeat: false,
      target: { tagName: 'DIV', isContentEditable: false },
      preventDefault() { prevented = true; },
    });
    assert.equal(prevented, true);
    assert.equal(svg.querySelectorAll('line,circle').length, 0, 'Alt+K must immediately clear arrows');
    assert.equal(appendedEls.get('kazak-focus-toast')?.textContent, 'kazak • Đã ẩn gợi ý web (Alt+K)');

    // Second Alt+K un-hides overlay and shows restore toast
    keydown({
      altKey: true, ctrlKey: false, metaKey: false, code: 'KeyK', repeat: false,
      target: { tagName: 'DIV', isContentEditable: false },
      preventDefault() {},
    });
    assert.ok(svg.querySelectorAll('line,circle').length > 0, 'Second Alt+K must restore arrows during playing');
    assert.equal(appendedEls.get('kazak-focus-toast')?.textContent, 'kazak • Đã hiện gợi ý web (Alt+K)');

    // Game-over modal ("Bạn thắng! bằng Chiếu hết") appears without board pieces moving
    sentMessages.length = 0;
    gameOverModal = makeStubEl('DIV', { textContent: 'Bạn thắng! bằng Chiếu hết' });
    let statusReply = null;
    runtimeListener({ type: 'GET_STATUS' }, {}, (res) => { statusReply = res; });
    assert.equal(statusReply.gamePhase, 'ended');
    assert.equal(statusReply.gameResult, '1-0');

    // Trigger poll/board check -> sends ended gameMeta & clears overlay strictly
    sandbox.onBoardChanged();
    flushTimers();
    await Promise.resolve();
    await Promise.resolve();

    const endReq = sentMessages.find((m) => m.type === 'ANALYZE_REQUEST');
    assert.ok(endReq, 'Expected ANALYZE_REQUEST when game-over modal appears on unchanged board');
    assert.equal(endReq.gameMeta.gamePhase, 'ended');
    assert.equal(endReq.gameMeta.gameResult, '1-0');
    assert.equal(svg.querySelectorAll('line,circle').length, 0, 'Ended phase must strictly clear web overlay');
  });
});
