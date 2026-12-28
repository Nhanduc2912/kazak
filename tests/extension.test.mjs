import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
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

describe('manifest.json contract', () => {
  it('keeps version at 2.0.2 and declares localhost optional_host_permissions', () => {
    const manifest = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'manifest.json'), 'utf8'));
    assert.equal(manifest.version, '2.0.2');
    assert.deepEqual(manifest.optional_host_permissions, [
      'http://localhost:*/*',
      'http://127.0.0.1:*/*',
    ]);
    assert.ok(manifest.host_permissions.includes('http://localhost:5000/*'));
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

                assert.equal(eff.effectiveBulletMode, bulletMode);
                assert.equal(eff.effectiveShowArrows, showArrows);
                assert.equal(eff.effectiveCompactHint, compactHint);
                assert.equal(eff.disableAnimations, bulletMode);
                assert.equal(eff.observerDebounceMs, bulletMode ? 18 : 100);
                assert.equal(eff.isSuspendedByBullet, bulletMode);
                assert.equal(eff.isSuspendedByArrowsOff, !showArrows);

                if (!showArrows) {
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
