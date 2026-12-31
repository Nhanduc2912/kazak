using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

/// <summary>
/// TDD contract suite covering all kazak v3.0.0 backend requirements:
/// 1. Default Clean Web Board (ShowArrows = false; BulletMode forces EffectiveShowArrows = true).
/// 2. LiveGameMeta v3 fields (GamePhase, MoveHistorySan, clocks, TimeTroubleTurbo).
/// 3. WdlInfo &amp; MaterialBalanceInfo (summing to 100.0, mate clamping, promotion clamping, Clone/CloneWithContext).
/// 4. Time-Trouble Turbo (&lt; 15s) fast bullet budget without mutating persisted settings.
/// 5. Unified Single-Source Live Session (opponent-move bug fix, Lobby Guard, fast Bot 2-ply+ SAN catch-up,
///    rematch divergence, incremental SQLite auto-save + ReceiveArchivedGameUpdate, Counter-Attack alert, LiveMoves).
/// 6. Player Performance Insights (GET /api/games/insights + GetPlayerInsightsAsync).
/// 7. Root / version bump to "3.0.0".
/// </summary>
public sealed class V3BackendContractsTests
{
    private const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string AfterE4Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string AfterE5Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2";
    private const string AfterNf3Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R b KQkq - 1 2";
    private const string AfterNc6Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 2 3";
    private const string AfterBc4Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3";
    private const string AfterBlunderF6Fen = "r1bqkbnr/pppp2pp/2n2p2/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w KQkq - 0 4";
    private const string AfterNh4Fen = "r1bqkbnr/pppp2pp/2n2p2/4p3/2B1P2N/8/PPPP1PPP/RNBQK2R b KQkq - 1 4";
    private const string AfterD4Fen = "rnbqkbnr/pppppppp/8/8/3P4/8/PPP1PPPP/RNBQKBNR b KQkq d3 0 1";
    private const string AfterD5Fen = "rnbqkbnr/ppp1pppp/8/3p4/3P4/8/PPP1PPPP/RNBQKBNR w KQkq d6 0 2";

    private sealed class RecordingClientProxy : IClientProxy
    {
        private readonly object _sync = new();
        private readonly List<(string Method, object?[] Args)> _calls = [];

        public IReadOnlyList<(string Method, object?[] Args)> SnapshotCalls()
        {
            lock (_sync)
                return [.. _calls];
        }

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            lock (_sync)
                _calls.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHubContext : IHubContext<ChessHub>
    {
        public RecordingClientProxy Proxy { get; } = new();
        public IHubClients Clients { get; }
        public IGroupManager Groups => throw new NotSupportedException();

        public RecordingHubContext() => Clients = new SingleProxyClients(Proxy);

        private sealed class SingleProxyClients(IClientProxy proxy) : IHubClients
        {
            public IClientProxy All => proxy;
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => proxy;
            public IClientProxy Client(string connectionId) => proxy;
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => proxy;
            public IClientProxy Group(string groupName) => proxy;
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => proxy;
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => proxy;
            public IClientProxy User(string userId) => proxy;
            public IClientProxy Users(IReadOnlyList<string> userIds) => proxy;
        }
    }

    private sealed class V3FakeStockfish : IStockfishService
    {
        private EngineOptions _activeOptions = EngineOptions.Default;

        public bool IsAlive => true;
        public bool IsRestarting => false;
        public List<(string Fen, bool BrilliantMode, bool BulletMode)> AnalyzeCalls { get; } = [];
        public List<string> ThreatCalls { get; } = [];
        public Func<string, bool, bool, List<MoveInfo>>? CustomHandler { get; set; }

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => AnalyzeAsync(fen, brilliantMode: false, bulletMode: false, ct);

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
            => AnalyzeAsync(fen, brilliantMode, bulletMode: false, ct);

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, bool bulletMode, CancellationToken ct = default)
        {
            AnalyzeCalls.Add((fen, brilliantMode, bulletMode));
            if (CustomHandler != null)
                return Task.FromResult<List<MoveInfo>?>(CustomHandler(fen, brilliantMode, bulletMode));

            var activeBlack = fen.Contains(" b ", StringComparison.Ordinal);
            var score = activeBlack ? -25 : 25;
            var best = activeBlack ? "e7e5" : "e2e4";
            return Task.FromResult<List<MoveInfo>?>(
            [
                new MoveInfo { Move = best, Score = score, Depth = bulletMode ? EngineOptions.BulletDepth : _activeOptions.Depth }
            ]);
        }

        public Task<string?> AnalyzeThreatAsync(string fen, CancellationToken ct = default)
        {
            ThreatCalls.Add(fen);
            return Task.FromResult<string?>("d7d5");
        }

        public Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)
        {
            _activeOptions = options.Clamp();
            return Task.CompletedTask;
        }

        public EngineOptions GetActiveOptions() => _activeOptions;
        public object GetDiagnostics() => new { alive = true };
    }

    private sealed class V3BackendFactory : WebApplicationFactory<Program>
    {
        private readonly string _tempDir;
        private readonly string _settingsPath;
        private readonly string _dbPath;
        private GameArchiveRepository? _repo;

        public V3FakeStockfish FakeStockfish { get; } = new();
        public RecordingHubContext HubContext { get; } = new();

        public V3BackendFactory()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"kazak-v3-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            _settingsPath = Path.Combine(_tempDir, "settings.json");
            _dbPath = Path.Combine(_tempDir, "games.db");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<StockfishService>();
                services.RemoveAll<IStockfishService>();
                services.AddSingleton<IStockfishService>(FakeStockfish);

                services.RemoveAll<SettingsService>();
                services.AddSingleton(new SettingsService(NullLogger<SettingsService>.Instance, _settingsPath));

                services.RemoveAll<IGameArchiveRepository>();
                _repo = new GameArchiveRepository(NullLogger<GameArchiveRepository>.Instance, _dbPath);
                services.AddSingleton<IGameArchiveRepository>(_repo);

                services.RemoveAll<IHubContext<ChessHub>>();
                services.AddSingleton<IHubContext<ChessHub>>(HubContext);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            _repo?.Dispose();
            try
            {
                if (Directory.Exists(_tempDir))
                    Directory.Delete(_tempDir, recursive: true);
            }
            catch { }
        }
    }

    [Fact]
    public void DefaultCleanWebBoard_ShowArrowsFalseByDefault_AndBulletModeForcesEffectiveShowArrowsTrue()
    {
        var fresh = new KazakSettings();
        Assert.False(fresh.ShowArrows);

        var defaultPolicy = EffectiveAnalysisPolicy.Resolve(fresh);
        Assert.False(defaultPolicy.EffectiveShowArrows);
        Assert.False(defaultPolicy.EffectiveBulletMode);

        // Enabling BulletMode with ShowArrows = false activates fast single-arrow mode non-destructively
        fresh.BulletMode = true;
        var bulletPolicy = EffectiveAnalysisPolicy.Resolve(fresh);
        Assert.True(bulletPolicy.EffectiveBulletMode);
        Assert.True(bulletPolicy.EffectiveShowArrows);
        Assert.True(bulletPolicy.EffectiveBestMoveOnly);
        Assert.False(bulletPolicy.EffectiveBrilliantMode);
        Assert.False(bulletPolicy.EffectiveShowThreatArrow);
        Assert.False(fresh.ShowArrows); // Stored preference untouched

        // Disabling BulletMode restores clean web board (EffectiveShowArrows == false)
        fresh.BulletMode = false;
        var restoredPolicy = EffectiveAnalysisPolicy.Resolve(fresh);
        Assert.False(restoredPolicy.EffectiveShowArrows);
    }

    [Fact]
    public void ComputeWdl_SumsTo100_HandlesForcedMates_Symmetry_AndEndgamePhase()
    {
        // Forced mates
        var whiteMate = EvaluationService.ComputeWdl(20000, StartFen);
        Assert.Equal(100.0, whiteMate.WhiteWinPercent);
        Assert.Equal(0.0, whiteMate.DrawPercent);
        Assert.Equal(0.0, whiteMate.BlackWinPercent);

        var blackMate = EvaluationService.ComputeWdl(-20000, StartFen);
        Assert.Equal(0.0, blackMate.WhiteWinPercent);
        Assert.Equal(0.0, blackMate.DrawPercent);
        Assert.Equal(100.0, blackMate.BlackWinPercent);

        // Equal 0cp position: symmetric, positive draw rate, sums to 100.0
        var equalStart = EvaluationService.ComputeWdl(0, StartFen);
        Assert.Equal(equalStart.WhiteWinPercent, equalStart.BlackWinPercent);
        Assert.True(equalStart.DrawPercent > 20.0);
        Assert.Equal(100.0, Math.Round(equalStart.WhiteWinPercent + equalStart.DrawPercent + equalStart.BlackWinPercent, 1));

        // Low-material endgame at 0cp is more drawish than full-material startpos at 0cp
        const string rookEndgameFen = "4k3/8/8/8/8/8/8/4K2R w - - 0 45";
        var equalEndgame = EvaluationService.ComputeWdl(0, rookEndgameFen);
        Assert.True(equalEndgame.DrawPercent > equalStart.DrawPercent);
        Assert.Equal(100.0, Math.Round(equalEndgame.WhiteWinPercent + equalEndgame.DrawPercent + equalEndgame.BlackWinPercent, 1));

        // Monotonicity & exact 100.0 sum across eval spectrum
        double prevWhite = -1.0;
        foreach (var cp in new[] { -1500, -600, -250, -80, 0, 80, 250, 600, 1500 })
        {
            var wdl = EvaluationService.ComputeWdl(cp, AfterE5Fen);
            Assert.InRange(wdl.WhiteWinPercent, 0.0, 100.0);
            Assert.InRange(wdl.DrawPercent, 0.0, 100.0);
            Assert.InRange(wdl.BlackWinPercent, 0.0, 100.0);
            Assert.Equal(100.0, Math.Round(wdl.WhiteWinPercent + wdl.DrawPercent + wdl.BlackWinPercent, 1));
            Assert.True(wdl.WhiteWinPercent >= prevWhite);
            prevWhite = wdl.WhiteWinPercent;
        }
    }

    [Fact]
    public void ComputeMaterialBalance_OrdersCapturesQrbnp_AndClampsPromotionsSafely()
    {
        // Standard starting position: 39 vs 39, net 0, no captures
        var startMat = EvaluationService.ComputeMaterialBalance(StartFen);
        Assert.Equal(39, startMat.WhitePoints);
        Assert.Equal(39, startMat.BlackPoints);
        Assert.Equal(0, startMat.NetWhiteAdvantage);
        Assert.Empty(startMat.CapturedByWhite);
        Assert.Empty(startMat.CapturedByBlack);

        // White captured Black's Queen (q), 1 Rook (r), 1 Knight (n), 2 Pawns (p);
        // Black captured White's 1 Bishop (B) and 1 Pawn (P).
        // White has: Q(9)+2R(10)+B(3)+2N(6)+7P(7) = 35
        // Black has: R(5)+2B(6)+N(3)+6P(6) = 20 -> NetWhiteAdvantage = +15
        const string midGameFen = "r1b1kb2/pppppp2/5n2/8/8/8/PPPPPPP1/RNBQK1NR w KQq - 0 10";
        var midMat = EvaluationService.ComputeMaterialBalance(midGameFen);
        Assert.Equal(35, midMat.WhitePoints);
        Assert.Equal(20, midMat.BlackPoints);
        Assert.Equal(15, midMat.NetWhiteAdvantage);
        Assert.Equal(["q", "r", "n", "p", "p"], midMat.CapturedByWhite);
        Assert.Equal(["B", "P"], midMat.CapturedByBlack);

        // Promotion clamping: White promoted 1 pawn to a 2nd Queen (2 White Queens, 7 White Pawns, all other pieces intact)
        const string promoFen = "rnbqkbnr/pppppppp/8/8/8/7Q/PPPPPPP1/RNBQKBNR w KQkq - 0 1";
        var promoMat = EvaluationService.ComputeMaterialBalance(promoFen);
        Assert.Equal(47, promoMat.WhitePoints);
        Assert.Equal(39, promoMat.BlackPoints);
        Assert.Equal(8, promoMat.NetWhiteAdvantage);
        Assert.Empty(promoMat.CapturedByWhite);
        Assert.Empty(promoMat.CapturedByBlack); // Promoted pawn is NOT falsely counted as captured by Black!
    }

    [Fact]
    public void AnalysisResult_CloneAndCloneWithContext_DeepCloneV3Fields()
    {
        var original = new AnalysisResult
        {
            Fen = AfterE4Fen,
            Evaluation = 35,
            Wdl = new WdlInfo { WhiteWinPercent = 37.5, DrawPercent = 33.5, BlackWinPercent = 29.0 },
            Material = new MaterialBalanceInfo
            {
                WhitePoints = 39,
                BlackPoints = 38,
                NetWhiteAdvantage = 1,
                CapturedByWhite = ["p"],
                CapturedByBlack = []
            },
            IsTimeTroubleTurbo = true,
            GamePhase = "playing"
        };

        var clone = original.Clone();
        var withCtx = original.CloneWithContext(new BoardBBox { X = 12, Y = 24, W = 480, H = 480 }, isWhiteBottom: false);

        original.Material.CapturedByWhite.Add("q");
        original.Wdl.WhiteWinPercent = 99.0;

        Assert.Equal(37.5, clone.Wdl.WhiteWinPercent);
        Assert.Equal(["p"], clone.Material.CapturedByWhite);
        Assert.True(clone.IsTimeTroubleTurbo);
        Assert.Equal("playing", clone.GamePhase);

        Assert.Equal(37.5, withCtx.Wdl.WhiteWinPercent);
        Assert.Equal(["p"], withCtx.Material.CapturedByWhite);
        Assert.True(withCtx.IsTimeTroubleTurbo);
        Assert.Equal("playing", withCtx.GamePhase);
        Assert.False(withCtx.IsWhiteBottom);
    }

    [Fact]
    public async Task TimeTroubleTurbo_Under15sUserClock_UsesBulletBudgetWithoutMutatingPersistedSettings()
    {
        using var factory = new V3BackendFactory();
        using var client = factory.CreateClient();

        // User enabled BrilliantMode + ShowThreatArrow + Deep preset, with BulletMode = false
        var putResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            ShowArrows = true,
            BulletMode = false,
            BrilliantMode = true,
            ShowThreatArrow = true,
            EnginePreset = "deep",
            EngineDepth = 18,
            EngineMoveTimeMs = 2000,
            EngineMultiPv = 3
        });
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        // 1. User is White (isWhiteBottom = true) with 12s left during "playing" -> Time-Trouble Turbo activates!
        var turboResp = await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterE5Fen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                gamePhase = "playing",
                whiteClockSeconds = 12,
                blackClockSeconds = 140,
                timeTroubleTurbo = false
            }
        });
        Assert.Equal(HttpStatusCode.OK, turboResp.StatusCode);
        var turboResult = await turboResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(turboResult);
        Assert.True(turboResult.IsTimeTroubleTurbo);
        Assert.Equal("playing", turboResult.GamePhase);
        Assert.Equal(100.0, Math.Round(turboResult.Wdl.WhiteWinPercent + turboResult.Wdl.DrawPercent + turboResult.Wdl.BlackWinPercent, 1));
        Assert.Equal(39, turboResult.Material.WhitePoints);

        // Engine ran with bulletMode=true (fast path) and skipped threat search
        Assert.Single(factory.FakeStockfish.AnalyzeCalls);
        Assert.True(factory.FakeStockfish.AnalyzeCalls[0].BulletMode);
        Assert.Empty(factory.FakeStockfish.ThreatCalls);

        // Saved settings on disk were NOT mutated!
        Assert.False(turboResult.Settings.BulletMode);
        var persistedSettings = await client.GetFromJsonAsync<KazakSettings>("/api/settings");
        Assert.NotNull(persistedSettings);
        Assert.False(persistedSettings.BulletMode);
        Assert.Equal("deep", persistedSettings.EnginePreset);

        // 2. Opponent has 9s left while user has 120s left -> NOT user time trouble!
        var normalResp = await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterNf3Fen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                gamePhase = "playing",
                whiteClockSeconds = 120,
                blackClockSeconds = 9,
                timeTroubleTurbo = false
            }
        });
        Assert.Equal(HttpStatusCode.OK, normalResp.StatusCode);
        var normalResult = await normalResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(normalResult);
        Assert.False(normalResult.IsTimeTroubleTurbo);
        Assert.False(factory.FakeStockfish.AnalyzeCalls[1].BulletMode);
    }

    [Fact]
    public void GameReviewService_RecordPosition_DefaultInferredMover_NeverCountsOpponentMovesAsUserMoves()
    {
        var sut = new GameReviewService();

        // User is White (IsWhiteBottom = true)
        // Baseline startpos (w to move)
        sut.RecordPosition(new AnalysisResult { Fen = StartFen, Evaluation = 20, IsWhiteBottom = true });
        // Ply 1: White plays e4 (StartFen 'w' -> AfterE4Fen 'b') -> USER move!
        sut.RecordPosition(new AnalysisResult { Fen = AfterE4Fen, Evaluation = 25, IsWhiteBottom = true });
        // Ply 2: Black plays e5 (AfterE4Fen 'b' -> AfterE5Fen 'w') -> OPPONENT move! Even with big swing, must NOT count as user move
        sut.RecordPosition(new AnalysisResult { Fen = AfterE5Fen, Evaluation = 450, IsWhiteBottom = true });
        // Ply 3: White blunders (AfterE5Fen 'w' -> AfterNf3Fen 'b', eval drops +450 -> +50 = -400cp) -> USER move!
        sut.RecordPosition(new AnalysisResult { Fen = AfterNf3Fen, Evaluation = 50, IsWhiteBottom = true });
        // Ply 4: Black plays Nc6 (AfterNf3Fen 'b' -> AfterNc6Fen 'w') -> OPPONENT move!
        sut.RecordPosition(new AnalysisResult { Fen = AfterNc6Fen, Evaluation = 60, IsWhiteBottom = true });

        var summary = sut.GetCurrentSummary();
        Assert.Equal(5, summary.TotalPositionsRecorded);
        Assert.Equal(2, summary.UserMovesCount);
        Assert.Equal(2, summary.Counts.Total);
        Assert.Equal(1, summary.Counts.Best);
        Assert.Equal(1, summary.Counts.Blunder);
    }

    [Fact]
    public async Task UnifiedLiveSession_LobbyGuard_FastBotSanCatchUp_CounterAttack_AutoSave_SignalR_AndRematch()
    {
        using var factory = new V3BackendFactory();
        using var client = factory.CreateClient();

        // Custom deterministic evals: Black's 3...f6 is a serious blunder (+40 -> +380 White advantage!)
        factory.FakeStockfish.CustomHandler = (fen, _, _) =>
        {
            var activeBlack = fen.Contains(" b ", StringComparison.Ordinal);
            if (fen.StartsWith("r1bqkbnr/pppp2pp/2n2p2/4p3/2B1P3/5N2", StringComparison.Ordinal))
            {
                // After Black played 3...f6? (White to move, +380 cp for White!)
                return [new MoveInfo { Move = "f3h4", Score = 380, Depth = 12 }];
            }
            if (fen.StartsWith("r1bqkbnr/pppp2pp/2n2p2/4p3/2B1P2N/8", StringComparison.Ordinal))
            {
                // After White replied 4. Nh4 (Black to move, -375 cp from Black POV = +375 cp White)
                return [new MoveInfo { Move = "g8e7", Score = -375, Depth = 12 }];
            }

            return
            [
                new MoveInfo
                {
                    Move = activeBlack ? "g8f6" : "f1c4",
                    Score = activeBlack ? -35 : 35,
                    Depth = 12
                }
            ];
        };

        // 1. LOBBY GUARD: Decorative /play/computer board before clicking Play -> 0 moves, 0 SQLite rows!
        var lobbyResp = await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = StartFen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                gamePhase = "lobby",
                moveCount = 0,
                moveHistorySan = Array.Empty<string>(),
                gameResult = "*"
            }
        });
        Assert.Equal(HttpStatusCode.OK, lobbyResp.StatusCode);
        var lobbyAnalysis = await lobbyResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(lobbyAnalysis);
        Assert.Equal("lobby", lobbyAnalysis.GamePhase);

        var lobbyReview = await client.GetFromJsonAsync<GameReviewSummary>("/api/review/current");
        Assert.NotNull(lobbyReview);
        Assert.Equal("lobby", lobbyReview.GamePhase);
        Assert.Empty(lobbyReview.LiveMoves);
        Assert.Empty(await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games") ?? []);

        // 2. FAST BOT REPLY (<30ms) 4-PLY SAN CATCH-UP:
        //    Extension polls once after 1. e4 e5 2. Nf3 Nc6 (skipping 3 intermediate polls!).
        var catchUpResp = await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterNc6Fen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                externalGameId = "bot-match-101",
                gamePhase = "playing",
                userColor = "w",
                whitePlayer = new { username = "Nhanduc2912", rating = 1650 },
                blackPlayer = new { username = "Cô giáo Mai", rating = 1500 },
                whiteClockSeconds = 295,
                blackClockSeconds = 298,
                moveCount = 4,
                moveHistorySan = new[] { "e4", "e5", "Nf3", "Nc6" },
                gameResult = "*"
            }
        });
        Assert.Equal(HttpStatusCode.OK, catchUpResp.StatusCode);

        // Incremental auto-save persisted immediately to SQLite (>= 2 plies) and broadcast ReceiveArchivedGameUpdate!
        var liveGames = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(liveGames);
        Assert.Single(liveGames);
        Assert.Equal("bot-match-101", liveGames[0].ExternalGameId);
        Assert.Equal("Nhanduc2912", liveGames[0].WhitePlayer.Username);
        Assert.Equal("Cô giáo Mai", liveGames[0].BlackPlayer.Username);
        Assert.Equal(4, liveGames[0].TotalPlies);
        Assert.Equal("*", liveGames[0].Result);

        var callsAfterCatchUp = factory.HubContext.Proxy.SnapshotCalls();
        Assert.Contains(callsAfterCatchUp, c => c.Method == "ReceiveArchivedGameUpdate");
        Assert.Contains(callsAfterCatchUp, c => c.Method == "ReceiveReviewSummary");

        var currentAfter4 = await client.GetFromJsonAsync<GameReviewSummary>("/api/review/current");
        Assert.NotNull(currentAfter4);
        Assert.Equal("playing", currentAfter4.GamePhase);
        Assert.Equal(liveGames[0].GameId, currentAfter4.ArchivedGameId);
        Assert.Equal(4, currentAfter4.LiveMoves.Count);
        Assert.Equal(2, currentAfter4.UserMovesCount); // Only White's 2 moves (e4, Nf3), NOT Black's moves!
        Assert.Equal(["e4", "e5", "Nf3", "Nc6"], currentAfter4.LiveMoves.Select(m => m.San).ToArray());
        Assert.Equal(["e2e4", "e7e5", "g1f3", "b8c6"], currentAfter4.LiveMoves.Select(m => m.Uci).ToArray());
        Assert.Equal(["w", "b", "w", "b"], currentAfter4.LiveMoves.Select(m => m.Color).ToArray());
        Assert.Equal(295, currentAfter4.WhiteClockSeconds);
        Assert.Equal(298, currentAfter4.BlackClockSeconds);

        // 3. Ply 5 (White plays 3. Bc4) + Ply 6 (Black blunders 3...f6? -> Counter-Attack Alert!)
        await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterBc4Fen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                externalGameId = "bot-match-101",
                gamePhase = "playing",
                userColor = "w",
                moveHistorySan = new[] { "e4", "e5", "Nf3", "Nc6", "Bc4" },
                gameResult = "*"
            }
        });

        await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterBlunderF6Fen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                externalGameId = "bot-match-101",
                gamePhase = "playing",
                userColor = "w",
                moveHistorySan = new[] { "e4", "e5", "Nf3", "Nc6", "Bc4", "f6" },
                gameResult = "*"
            }
        });

        var afterOppBlunder = await client.GetFromJsonAsync<GameReviewSummary>("/api/review/current");
        Assert.NotNull(afterOppBlunder);
        Assert.Equal(6, afterOppBlunder.LiveMoves.Count);
        Assert.Equal(3, afterOppBlunder.UserMovesCount); // Still 3 White moves; Black's blunder didn't pollute UserMovesCount!
        Assert.Equal(0, afterOppBlunder.Counts.Blunder); // User has 0 blunders!
        Assert.True(afterOppBlunder.BlackTenTierCounts.Blunder >= 1 || afterOppBlunder.BlackTenTierCounts.Mistake >= 1);
        Assert.True(afterOppBlunder.HasCounterAttackOpportunity);
        Assert.False(string.IsNullOrWhiteSpace(afterOppBlunder.CounterAttackReason));
        Assert.Equal(afterOppBlunder.CounterAttackReason, afterOppBlunder.CounterAttackText);
        Assert.Null(PlayerProfile.SanitizeProfileUrl("javascript:alert(1)"));

        // 4. User replies 4. Nh4 -> Counter-Attack Opportunity clears because latest move is now by user!
        await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterNh4Fen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                externalGameId = "bot-match-101",
                gamePhase = "playing",
                userColor = "w",
                moveHistorySan = new[] { "e4", "e5", "Nf3", "Nc6", "Bc4", "f6", "Nh4" },
                gameResult = "*"
            }
        });

        var afterUserReply = await client.GetFromJsonAsync<GameReviewSummary>("/api/review/current");
        Assert.NotNull(afterUserReply);
        Assert.False(afterUserReply.HasCounterAttackOpportunity);
        Assert.Null(afterUserReply.CounterAttackReason);

        // 5. Game ends ("Bạn thắng!" -> "1-0", gamePhase = "ended") -> finalizes SQLite & populates /api/review/last!
        await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterNh4Fen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                externalGameId = "bot-match-101",
                gamePhase = "ended",
                userColor = "w",
                moveHistorySan = new[] { "e4", "e5", "Nf3", "Nc6", "Bc4", "f6", "Nh4" },
                gameResult = "1-0"
            }
        });

        var endedReview = await client.GetFromJsonAsync<GameReviewSummary>("/api/review/current");
        Assert.NotNull(endedReview);
        Assert.Equal("ended", endedReview.GamePhase);
        Assert.True(endedReview.IsCompleted);
        Assert.Equal("1-0", endedReview.Result);
        Assert.NotNull(endedReview.ArchivedGameId);
        Assert.NotNull(endedReview.EstimatedWhiteElo);
        Assert.NotNull(endedReview.EstimatedBlackElo);

        var lastReview = await client.GetFromJsonAsync<GameReviewSummary>("/api/review/last");
        Assert.NotNull(lastReview);
        Assert.Equal("1-0", lastReview.Result);
        Assert.Equal(endedReview.ArchivedGameId, lastReview.ArchivedGameId);

        // 6. REMATCH / SAN DIVERGENCE without isNewGame=true (new game starts 1. d4 d5):
        await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterD5Fen,
            isWhiteBottom = false,
            gameMeta = new
            {
                platform = "chess.com",
                externalGameId = "bot-match-102",
                gamePhase = "playing",
                userColor = "b",
                whitePlayer = new { username = "Cô giáo Mai", rating = 1500 },
                blackPlayer = new { username = "Nhanduc2912", rating = 1650 },
                moveHistorySan = new[] { "d4", "d5" },
                gameResult = "*",
                isNewGame = false
            }
        });

        var allArchived = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(allArchived);
        Assert.Equal(2, allArchived.Count);
        Assert.Contains(allArchived, g => g.ExternalGameId == "bot-match-101" && g.TotalPlies == 7 && g.Result == "1-0");
        Assert.Contains(allArchived, g => g.ExternalGameId == "bot-match-102" && g.TotalPlies == 2 && g.Result == "*");
    }

    [Fact]
    public async Task PlayerPerformanceInsights_ComputesWinDrawLossAccuracyAndBestOpening()
    {
        using var factory = new V3BackendFactory();
        using var client = factory.CreateClient();
        var repo = factory.Services.GetRequiredService<IGameArchiveRepository>();

        // Initially empty DB -> clean zeros
        var emptyInsights = await client.GetFromJsonAsync<PlayerInsightsDto>("/api/games/insights");
        Assert.NotNull(emptyInsights);
        Assert.Equal(0, emptyInsights.TotalGames);
        Assert.Equal(0, emptyInsights.CompletedGames);
        Assert.Equal(0.0, emptyInsights.WinRatePercent);
        Assert.Null(emptyInsights.BestOpeningEco);

        // Seed 5 games:
        // G1: User White, 1-0 (WIN), C50 Italian Game, Acc 92.0%
        // G2: User Black, 0-1 (WIN), C50 Italian Game, Acc 88.0%
        // G3: User White, 1/2-1/2 (DRAW), B20 Sicilian Defense, Acc 80.0%
        // G4: User Black, 1-0 (LOSS), B20 Sicilian Defense, Acc 70.0%
        // G5: User White, * (IN-PROGRESS), D06 Queen's Gambit, Acc 85.0%
        await repo.SaveOrUpdateGameAsync(MakeInsightGame("ins-1", "w", "1-0", "C50", "Italian Game", 92.0));
        await repo.SaveOrUpdateGameAsync(MakeInsightGame("ins-2", "b", "0-1", "C50", "Italian Game", 88.0));
        await repo.SaveOrUpdateGameAsync(MakeInsightGame("ins-3", "w", "1/2-1/2", "B20", "Sicilian Defense", 80.0));
        await repo.SaveOrUpdateGameAsync(MakeInsightGame("ins-4", "b", "1-0", "B20", "Sicilian Defense", 70.0));
        await repo.SaveOrUpdateGameAsync(MakeInsightGame("ins-5", "w", "*", "D06", "Queen's Gambit", 85.0));

        var insights = await client.GetFromJsonAsync<PlayerInsightsDto>("/api/games/insights");
        Assert.NotNull(insights);
        Assert.Equal(5, insights.TotalGames);
        Assert.Equal(4, insights.CompletedGames);
        Assert.Equal(1, insights.InProgressGames);
        Assert.Equal(2, insights.Wins);
        Assert.Equal(1, insights.Draws);
        Assert.Equal(1, insights.Losses);
        Assert.Equal(50.0, insights.WinRatePercent); // 2 wins / 4 completed = 50.0%
        Assert.Equal(83.0, insights.AverageUserAccuracyPercent); // (92+88+80+70+85)/5 = 83.0%
        Assert.Equal("C50", insights.BestOpeningEco);
        Assert.Equal("Italian Game", insights.BestOpeningName);
        Assert.Equal(2, insights.BestOpeningGames);
        Assert.Equal(100.0, insights.BestOpeningWinRatePercent);
    }

    [Fact]
    public async Task RootEndpoint_ReportsVersion3_0_0_AndInsightsEndpoint()
    {
        using var factory = new V3BackendFactory();
        using var client = factory.CreateClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync("/"));
        Assert.Equal("3.0.0", doc.RootElement.GetProperty("version").GetString());

        var endpoints = doc.RootElement.GetProperty("endpoints")
            .EnumerateArray()
            .Select(e => e.GetString() ?? string.Empty)
            .ToList();
        Assert.Contains(endpoints, e => e.Contains("/api/games/insights", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Analyze_TerminalCheckmateAndStalemateFen_Returns200AndFinalizesGame()
    {
        using var factory = new V3BackendFactory();
        using var client = factory.CreateClient();

        // 4. Qxf7# (Scholar's Mate — Black to move, in check, 0 legal moves)
        var mateFen = "r1bqkb1r/pppp1Qpp/2n2n2/4p3/2B1P3/8/PPPP1PPP/RNB1K1NR b KQkq - 0 4";
        var mateResp = await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = mateFen,
            isWhiteBottom = true,
            gameMeta = new
            {
                platform = "chess.com",
                externalGameId = "terminal-mate-1",
                gamePhase = "playing",
                userColor = "w",
                whitePlayer = new { username = "WhiteHero", rating = 1500 },
                blackPlayer = new { username = "BlackBot", rating = 1400 },
                moveCount = 7,
                moveHistorySan = new[] { "e4", "e5", "Bc4", "Nc6", "Qh5", "Nf6", "Qxf7#" },
                gameResult = "*"
            }
        });
        Assert.Equal(HttpStatusCode.OK, mateResp.StatusCode);
        var mateBody = await mateResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(mateBody);
        Assert.Empty(mateBody!.BestMoves);
        Assert.Equal(30000, mateBody.Evaluation);
        Assert.Equal("ended", mateBody.GamePhase);

        var games = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(games);
        var saved = Assert.Single(games!);
        Assert.Equal("1-0", saved.Result);
        Assert.Equal(7, saved.TotalPlies);

        // Stalemate FEN (Black to move, not in check, 0 legal moves)
        var stalemateFen = "7k/5Q2/6K1/8/8/8/8/8 b - - 0 1";
        var staleResp = await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = stalemateFen,
            isWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, staleResp.StatusCode);
        var staleBody = await staleResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(staleBody);
        Assert.Empty(staleBody!.BestMoves);
        Assert.Equal(0, staleBody.Evaluation);
        Assert.Equal("ended", staleBody.GamePhase);
    }

    private static ArchivedGameDetail MakeInsightGame(
        string id,
        string userColor,
        string result,
        string eco,
        string openingName,
        double userAcc)
    {
        return new ArchivedGameDetail
        {
            Summary = new ArchivedGameSummary
            {
                GameId = id,
                Platform = "chess.com",
                StartedAtUtc = DateTime.UtcNow,
                EndedAtUtc = result == "*" ? null : DateTime.UtcNow,
                WhitePlayer = new PlayerProfile { Username = "PlayerW", Rating = 1600 },
                BlackPlayer = new PlayerProfile { Username = "PlayerB", Rating = 1600 },
                UserColor = userColor,
                Result = result,
                OpeningEco = eco,
                OpeningName = openingName,
                TotalPlies = 10,
                WhiteAccuracyPercent = userColor == "w" ? userAcc : 80.0,
                BlackAccuracyPercent = userColor == "b" ? userAcc : 80.0,
                UserAccuracyPercent = userAcc,
                IsDeepReviewed = true
            }
        };
    }
}
