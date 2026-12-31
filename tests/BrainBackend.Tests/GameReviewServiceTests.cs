using System.Net;
using System.Net.Http.Json;
using BrainBackend.Controllers;
using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class GameReviewServiceTests
{
    private const string FenStart = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string FenE4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string FenE4Short = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b - - 0 1";
    private const string FenE4E5 = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2";
    private const string FenNf3 = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R b KQkq - 1 2";
    private const string FenNc6 = "r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 2 3";
    private const string FenBc4 = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3";
    private const string FenBc5 = "r1bqk1nr/pppp1ppp/2n5/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w KQkq - 4 4";
    private const string FenC3 = "r1bqk1nr/pppp1ppp/2n5/2b1p3/2B1P3/2P2N2/PP1P1PPP/RNBQK2R b KQkq - 0 4";
    private const string FenNf6 = "r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/2P2N2/PP1P1PPP/RNBQK2R w KQkq - 1 5";
    private const string FenD4 = "r1bqk2r/pppp1ppp/2n2n2/2b1p3/2BPP3/2P2N2/PP3PPP/RNBQK2R b KQkq d3 0 5";
    private const string FenExd4 = "r1bqk2r/pppp1ppp/2n2n2/2b5/2BpP3/2P2N2/PP3PPP/RNBQK2R w KQkq - 0 6";
    private const string FenCxd4 = "r1bqk2r/pppp1ppp/2n2n2/2b5/2BPP3/5N2/PP3PPP/RNBQK2R b KQkq - 0 6";
    private const string FenBb4 = "r1bqk2r/pppp1ppp/2n2n2/8/1bBPP3/5N2/PP3PPP/RNBQK2R w KQkq - 1 7";

    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public FakeTimeProvider(DateTimeOffset initialUtc)
        {
            _utcNow = initialUtc;
        }

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class StubStockfishService : IStockfishService
    {
        public bool IsAlive => true;
        public bool IsRestarting => false;
        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => Task.FromResult<List<MoveInfo>?>([]);
        public object GetDiagnostics() => new { alive = true };
    }

    private sealed class RecordingClientProxy : IClientProxy
    {
        public List<(string Method, object?[] Args)> Calls { get; } = [];

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Calls.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHubContext : IHubContext<ChessHub>
    {
        public RecordingClientProxy Proxy { get; } = new();
        public IHubClients Clients { get; }
        public IGroupManager Groups => throw new NotSupportedException();

        public RecordingHubContext()
        {
            Clients = new SingleProxyHubClients(Proxy);
        }

        private sealed class SingleProxyHubClients(IClientProxy proxy) : IHubClients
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

    private sealed class ReviewBackendFactory : WebApplicationFactory<Program>
    {
        public GameReviewService ReviewService { get; } = new();
        public RecordingHubContext HubContext { get; } = new();
        private readonly string _settingsPath = Path.Combine(
            Path.GetTempPath(), $"kazak-review-settings-{Guid.NewGuid():N}.json");
        private readonly string _dbPath = Path.Combine(
            Path.GetTempPath(), $"kazak-review-games-{Guid.NewGuid():N}.db");
        private GameArchiveRepository? _repo;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<StockfishService>();
                services.RemoveAll<IStockfishService>();
                services.AddSingleton<IStockfishService>(new StubStockfishService());
                services.RemoveAll<SettingsService>();
                services.AddSingleton(new SettingsService(NullLogger<SettingsService>.Instance, _settingsPath));
                services.RemoveAll<GameReviewService>();
                services.AddSingleton(ReviewService);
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
            try { if (File.Exists(_settingsPath)) File.Delete(_settingsPath); } catch { }
            try { if (File.Exists(_dbPath)) File.Delete(_dbPath); } catch { }
            try { if (File.Exists(_dbPath + "-wal")) File.Delete(_dbPath + "-wal"); } catch { }
            try { if (File.Exists(_dbPath + "-shm")) File.Delete(_dbPath + "-shm"); } catch { }
        }
    }

    private static AnalysisResult MakeResult(
        string fen,
        int evalWhiteCp,
        bool isWhiteBottom = true,
        string? bestMove = "e2e4",
        string? bestSan = "e4",
        MoveInfo? brilliantMove = null,
        OpeningInfo? opening = null)
    {
        var moves = new List<MoveInfo>();
        if (!string.IsNullOrEmpty(bestMove))
        {
            moves.Add(new MoveInfo { Move = bestMove, San = bestSan, Score = evalWhiteCp, Depth = 12 });
        }

        return new AnalysisResult
        {
            Fen = fen,
            Evaluation = evalWhiteCp,
            IsWhiteBottom = isWhiteBottom,
            BestMoves = moves,
            BrilliantMove = brilliantMove,
            BrilliantMode = brilliantMove != null,
            Opening = opening
        };
    }

    [Fact]
    public void GetCurrentSummary_InitiallyEmpty_AndLastCompletedIsNull()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 17, 10, 43, TimeSpan.Zero));
        var sut = new GameReviewService(time);

        var current = sut.GetCurrentSummary();

        Assert.False(string.IsNullOrWhiteSpace(current.GameId));
        Assert.Equal(time.GetUtcNow().UtcDateTime, current.StartedAtUtc);
        Assert.Null(current.EndedAtUtc);
        Assert.False(current.IsCompleted);
        Assert.Null(current.Opening);
        Assert.Equal(0, current.TotalPositionsRecorded);
        Assert.Equal(0, current.UserMovesCount);
        Assert.Equal(0.0, current.UserAccuracyPercent);
        Assert.Equal(0.0, current.AverageCentipawnLoss);
        Assert.Equal(0, current.Counts.Total);
        Assert.Empty(current.KeyMoments);
        Assert.Null(sut.GetLastCompletedSummary());
    }

    [Theory]
    [InlineData(FenE4, "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b")]
    [InlineData(FenE4Short, "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b")]
    [InlineData("  rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR   W  ", "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR", "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR x - - 0 1", null)]
    public void NormalizePositionKey_ExtractsTwoFieldKey(string? fen, string? expected)
    {
        Assert.Equal(expected, GameReviewService.NormalizePositionKey(fen));
    }

    [Fact]
    public void RecordPosition_DeduplicatesConsecutiveIdentical2FieldFens_AllowsNonConsecutiveRepetition()
    {
        var sut = new GameReviewService();

        Assert.False(sut.RecordPosition(null));
        Assert.False(sut.RecordPosition(MakeResult("", 0)));

        // Position 1 (baseline)
        Assert.True(sut.RecordPosition(MakeResult(FenStart, 20), isUserMove: false));
        // Position 2 (user move)
        Assert.True(sut.RecordPosition(MakeResult(FenE4, 25), isUserMove: true));
        // Consecutive duplicate with stripped castling/en-passant clocks (like Chrome extension poll)
        Assert.False(sut.RecordPosition(MakeResult(FenE4Short, 25), isUserMove: true));
        Assert.False(sut.RecordPosition(MakeResult(FenE4, -500), isUserMove: true));

        var afterDedup = sut.GetCurrentSummary();
        Assert.Equal(2, afterDedup.TotalPositionsRecorded);
        Assert.Equal(1, afterDedup.UserMovesCount);
        Assert.Equal(1, afterDedup.Counts.Best);
        Assert.Equal(0, afterDedup.Counts.Blunder);

        // Non-consecutive return to FenStart (e.g. repetition) IS recorded
        Assert.True(sut.RecordPosition(MakeResult(FenStart, 10), isUserMove: true));
        var afterRepeat = sut.GetCurrentSummary();
        Assert.Equal(3, afterRepeat.TotalPositionsRecorded);
        Assert.Equal(2, afterRepeat.UserMovesCount);
    }

    [Fact]
    public void RecordPosition_TracksAllSixClassifications_Opening_Accuracy_AndAcpl()
    {
        var sut = new GameReviewService();

        var openingEarly = new OpeningInfo { Eco = "C20", Name = "King's Pawn Game", IsBookPosition = true, MatchedPly = 2 };
        var openingItalian = new OpeningInfo { Eco = "C50", Name = "Italian Game", IsBookPosition = true, MatchedPly = 5 };
        var openingItalianOut = openingItalian.CloneOutOfBook();

        // Baseline P0 (White to move, +20 cp)
        sut.RecordPosition(MakeResult(FenStart, 20, bestMove: "e2e4", bestSan: "e4"), isUserMove: false);

        // 1) Best: delta = 0 (+20 -> +20)
        sut.RecordPosition(MakeResult(FenE4, 20, opening: openingEarly), isUserMove: true);

        // Opponent move -> sets eval +50 and flags a Brilliant sacrifice candidate
        sut.RecordPosition(MakeResult(
            FenE4E5,
            50,
            bestMove: "g1f3",
            bestSan: "Nf3",
            brilliantMove: new MoveInfo { Move = "f3e5", San = "Nxe5", Score = 50, IsBrilliant = true }), isUserMove: false);

        // 2) Brilliant: previousHadBrilliant == true, delta = -10 (+50 -> +40 >= -15)
        sut.RecordPosition(MakeResult(FenNf3, 40), isUserMove: true);

        // Opponent move -> eval +100
        sut.RecordPosition(MakeResult(FenNc6, 100, bestMove: "f1c4", bestSan: "Bc4", opening: openingItalian), isUserMove: false);

        // 3) Good: delta = -30 (+100 -> +70)
        sut.RecordPosition(MakeResult(FenBc4, 70, opening: openingItalianOut), isUserMove: true);

        // Opponent move -> eval +70 (shallower opening should NOT overwrite C50)
        sut.RecordPosition(MakeResult(FenBc5, 70, bestMove: "c2c3", bestSan: "c3", opening: openingEarly), isUserMove: false);

        // 4) Inaccuracy: delta = -100 (+70 -> -30)
        sut.RecordPosition(MakeResult(FenC3, -30), isUserMove: true);

        // Opponent move -> eval +20
        sut.RecordPosition(MakeResult(FenNf6, 20, bestMove: "e1g1", bestSan: "O-O"), isUserMove: false);

        // 5) Mistake: delta = -200 (+20 -> -180)
        sut.RecordPosition(MakeResult(FenD4, -180), isUserMove: true);

        // Opponent move -> eval 0
        sut.RecordPosition(MakeResult(FenExd4, 0, bestMove: "c3d4", bestSan: "cxd4"), isUserMove: false);

        // 6) Blunder: delta = -400 (0 -> -400)
        sut.RecordPosition(MakeResult(FenCxd4, -400), isUserMove: true);

        var summary = sut.GetCurrentSummary();

        Assert.Equal(12, summary.TotalPositionsRecorded);
        Assert.Equal(6, summary.UserMovesCount);
        Assert.Equal(1, summary.Counts.Brilliant);
        Assert.Equal(1, summary.Counts.Best);
        Assert.Equal(1, summary.Counts.Good);
        Assert.Equal(1, summary.Counts.Inaccuracy);
        Assert.Equal(1, summary.Counts.Mistake);
        Assert.Equal(1, summary.Counts.Blunder);
        Assert.Equal(6, summary.Counts.Total);

        // Opening retained deepest matched ply (C50) and reflects out-of-book state
        Assert.NotNull(summary.Opening);
        Assert.Equal("C50", summary.Opening!.Eco);
        Assert.Equal("Italian Game", summary.Opening.Name);
        Assert.False(summary.Opening.IsBookPosition);
        Assert.Equal(5, summary.Opening.MatchedPly);

        // ACPL = (0 + 10 + 30 + 100 + 200 + 400) / 6 = 740 / 6 = 123.333... -> 123.3
        Assert.Equal(123.3, summary.AverageCentipawnLoss, precision: 1);
        Assert.InRange(summary.UserAccuracyPercent, 1.0, 99.9);

        // KeyMoments contains Blunder, Brilliant, Mistake (3 items) prioritized Blunder -> Brilliant -> Mistake
        Assert.Equal(3, summary.KeyMoments.Count);
        Assert.Equal("Blunder", summary.KeyMoments[0].Classification);
        Assert.Equal("c3d4", summary.KeyMoments[0].SuggestedMove);
        Assert.Equal("cxd4", summary.KeyMoments[0].SuggestedSan);
        Assert.Equal(-400, summary.KeyMoments[0].DeltaCp);

        Assert.Equal("Brilliant", summary.KeyMoments[1].Classification);
        Assert.Equal("f3e5", summary.KeyMoments[1].SuggestedMove);
        Assert.Equal("Nxe5", summary.KeyMoments[1].SuggestedSan);

        Assert.Equal("Mistake", summary.KeyMoments[2].Classification);
        Assert.Equal("e1g1", summary.KeyMoments[2].SuggestedMove);
        Assert.Equal("O-O", summary.KeyMoments[2].SuggestedSan);
    }

    [Fact]
    public void RecordPosition_BlackBottomPerspective_ComputesDeltaFromBlackSide()
    {
        var sut = new GameReviewService();

        // User plays Black (IsWhiteBottom = false); Evaluation is in White's perspective.
        // Baseline: White eval = 0 -> Black eval = 0
        sut.RecordPosition(MakeResult(FenE4, evalWhiteCp: 0, isWhiteBottom: false), isUserMove: false);

        // Black blunders: White eval jumps to +450 -> Black eval drops to -450 (delta = -450)
        sut.RecordPosition(MakeResult(FenE4E5, evalWhiteCp: 450, isWhiteBottom: false), isUserMove: true);

        // Opponent (White) plays: White eval = +450 -> Black eval = -450
        sut.RecordPosition(MakeResult(FenNf3, evalWhiteCp: 450, isWhiteBottom: false), isUserMove: false);

        // Black finds strong move: White eval drops to +300 -> Black eval improves to -300 (delta = +150 -> Best, not Brilliant)
        sut.RecordPosition(MakeResult(FenNc6, evalWhiteCp: 300, isWhiteBottom: false), isUserMove: true);

        var summary = sut.GetCurrentSummary();
        Assert.Equal(2, summary.UserMovesCount);
        Assert.Equal(1, summary.Counts.Blunder);
        Assert.Equal(1, summary.Counts.Best);
        Assert.Equal(0, summary.Counts.Brilliant);
        Assert.Single(summary.KeyMoments);
        Assert.Equal(-450, summary.KeyMoments[0].DeltaCp);
        Assert.Equal(-450, summary.KeyMoments[0].EvalAfterCp);
    }

    [Fact]
    public void RecordPosition_MateScores_CapsCentipawnLossAt1000AndNeverProducesNaN()
    {
        var sut = new GameReviewService();

        sut.RecordPosition(MakeResult(FenStart, 30000), isUserMove: false);
        // Missed forced mate -> getting mated (-30000), raw loss = 60000 cp
        sut.RecordPosition(MakeResult(FenE4, -30000), isUserMove: true);

        var summary = sut.GetCurrentSummary();
        Assert.Equal(1, summary.UserMovesCount);
        Assert.Equal(1, summary.Counts.Blunder);
        Assert.True(double.IsFinite(summary.UserAccuracyPercent));
        Assert.InRange(summary.UserAccuracyPercent, 0.0, 100.0);
        Assert.True(double.IsFinite(summary.AverageCentipawnLoss));
        Assert.Equal(GameReviewService.MaxPerMoveCentipawnLoss, summary.AverageCentipawnLoss);
    }

    [Fact]
    public void RecordPosition_KeyMoments_CapsAtFiveAndPrioritizesHighestImpact()
    {
        var sut = new GameReviewService();
        string[] fens =
        [
            FenStart, FenE4, FenE4E5, FenNf3, FenNc6, FenBc4,
            FenBc5, FenC3, FenNf6, FenD4, FenExd4, FenCxd4, FenBb4
        ];

        // Baseline: +1000 cp
        sut.RecordPosition(MakeResult(fens[0], 1000), isUserMove: false);

        // Feed 4 Blunders (deltas: -350, -600, -450, -320), 2 Mistakes (-200, -250), 1 Brilliant (+0)
        // Using opponent resets between user moves so each delta is exact
        int idx = 1;
        void AddUserMove(int startEval, int endEval, bool hadBrilliant = false)
        {
            sut.RecordPosition(MakeResult(
                fens[idx++],
                startEval,
                brilliantMove: hadBrilliant ? new MoveInfo { Move = "e2e4", San = "e4", Score = startEval, IsBrilliant = true } : null),
                isUserMove: false);
            sut.RecordPosition(MakeResult(fens[idx++], endEval), isUserMove: true);
        }

        AddUserMove(500, 150);                  // Blunder -350
        AddUserMove(500, -100);                 // Blunder -600
        AddUserMove(500, 300);                  // Mistake -200
        AddUserMove(500, 500, hadBrilliant: true); // Brilliant 0
        AddUserMove(500, 50);                   // Blunder -450
        AddUserMove(500, 250);                  // Mistake -250

        var summary = sut.GetCurrentSummary();
        Assert.Equal(5, summary.KeyMoments.Count);

        // Top 3 must be the 3 Blunders ordered by largest loss (-600, -450, -350),
        // followed by the Brilliant move, then the worst Mistake (-250).
        Assert.Equal("Blunder", summary.KeyMoments[0].Classification);
        Assert.Equal(-600, summary.KeyMoments[0].DeltaCp);

        Assert.Equal("Blunder", summary.KeyMoments[1].Classification);
        Assert.Equal(-450, summary.KeyMoments[1].DeltaCp);

        Assert.Equal("Blunder", summary.KeyMoments[2].Classification);
        Assert.Equal(-350, summary.KeyMoments[2].DeltaCp);

        Assert.Equal("Brilliant", summary.KeyMoments[3].Classification);

        Assert.Equal("Mistake", summary.KeyMoments[4].Classification);
        Assert.Equal(-250, summary.KeyMoments[4].DeltaCp);
    }

    [Fact]
    public void ArchiveAndStartNewGame_TransfersCurrentToLast_AndIgnoresEmptyGameArchive()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 18, 0, 0, TimeSpan.Zero));
        var sut = new GameReviewService(clock);

        // Archiving an empty game returns null and leaves LastCompleted null
        Assert.Null(sut.ArchiveAndStartNewGame());
        Assert.Null(sut.GetLastCompletedSummary());

        // Record a game
        sut.RecordPosition(MakeResult(FenStart, 20), isUserMove: false);
        sut.RecordPosition(MakeResult(FenE4, 20), isUserMove: true);
        var originalGameId = sut.GetCurrentSummary().GameId;

        clock.Advance(TimeSpan.FromMinutes(7));
        var archived = sut.ArchiveAndStartNewGame();

        Assert.NotNull(archived);
        Assert.Equal(originalGameId, archived!.GameId);
        Assert.True(archived.IsCompleted);
        Assert.Equal(clock.GetUtcNow().UtcDateTime, archived.EndedAtUtc);
        Assert.Equal(1, archived.UserMovesCount);
        Assert.Equal(100.0, archived.UserAccuracyPercent);

        // LastCompleted matches archived snapshot
        var last = sut.GetLastCompletedSummary();
        Assert.NotNull(last);
        Assert.Equal(originalGameId, last!.GameId);
        Assert.True(last.IsCompleted);

        // Current is fresh and clean
        var current = sut.GetCurrentSummary();
        Assert.NotEqual(originalGameId, current.GameId);
        Assert.False(current.IsCompleted);
        Assert.Null(current.EndedAtUtc);
        Assert.Equal(0, current.TotalPositionsRecorded);
        Assert.Equal(0, current.UserMovesCount);

        // Archiving again immediately while current is empty preserves previous LastCompleted
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(sut.ArchiveAndStartNewGame());
        Assert.Equal(originalGameId, sut.GetLastCompletedSummary()!.GameId);
    }

    [Fact]
    public void ResetCurrent_ClearsCurrentGameWithoutAffectingLastCompleted()
    {
        var sut = new GameReviewService();

        sut.RecordPosition(MakeResult(FenStart, 20), isUserMove: false);
        sut.RecordPosition(MakeResult(FenE4, -350), isUserMove: true);
        var archived = sut.ArchiveAndStartNewGame();
        Assert.NotNull(archived);

        // Record into new current game, then reset current
        sut.RecordPosition(MakeResult(FenStart, 0), isUserMove: false);
        sut.RecordPosition(MakeResult(FenE4, 0), isUserMove: true);
        Assert.Equal(1, sut.GetCurrentSummary().UserMovesCount);

        var fresh = sut.ResetCurrent();
        Assert.Equal(0, fresh.TotalPositionsRecorded);
        Assert.Equal(0, fresh.UserMovesCount);
        Assert.Equal(archived!.GameId, sut.GetLastCompletedSummary()!.GameId);
    }

    [Fact]
    public async Task ConcurrentOperations_AreThreadSafe()
    {
        var sut = new GameReviewService();
        string[] fens = [FenStart, FenE4, FenE4E5, FenNf3, FenNc6, FenBc4];

        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 40; i++)
            {
                var fen = fens[(worker + i) % fens.Length];
                sut.RecordPosition(MakeResult(fen, (i % 5) * 30 - 60), isUserMove: i % 2 == 1);
                var current = sut.GetCurrentSummary();
                Assert.True(current.TotalPositionsRecorded >= current.UserMovesCount);
                Assert.True(double.IsFinite(current.UserAccuracyPercent));
                if (i == 20 && worker % 2 == 0)
                    sut.ArchiveAndStartNewGame();
                if (i == 35 && worker % 2 == 1)
                    sut.ResetCurrent();
            }
        }));

        await Task.WhenAll(tasks);
        Assert.NotNull(sut.GetCurrentSummary());
    }

    [Fact]
    public async Task ReviewController_DirectUnitTests_HandlesCurrentLastAndResetWithBroadcast()
    {
        var service = new GameReviewService();
        var hub = new RecordingHubContext();
        var controller = new ReviewController(service, hub, NullLogger<ReviewController>.Instance);

        // Initial GET /current -> 200 OK (empty)
        var currentRes = Assert.IsType<OkObjectResult>(controller.GetCurrent().Result);
        var currentSummary = Assert.IsType<GameReviewSummary>(currentRes.Value);
        Assert.Equal(0, currentSummary.UserMovesCount);

        // Initial GET /last -> 204 No Content
        Assert.IsType<NoContentResult>(controller.GetLast().Result);

        // Record & archive a game -> GET /last -> 200 OK
        service.RecordPosition(MakeResult(FenStart, 20), isUserMove: false);
        service.RecordPosition(MakeResult(FenE4, 20), isUserMove: true);
        var archived = service.ArchiveAndStartNewGame();

        var lastRes = Assert.IsType<OkObjectResult>(controller.GetLast().Result);
        var lastSummary = Assert.IsType<GameReviewSummary>(lastRes.Value);
        Assert.Equal(archived!.GameId, lastSummary.GameId);
        Assert.True(lastSummary.IsCompleted);

        // Record into current then POST /reset -> 200 OK + broadcasts ReceiveReviewSummary
        service.RecordPosition(MakeResult(FenStart, 10), isUserMove: false);
        service.RecordPosition(MakeResult(FenE4, -400), isUserMove: true);

        var resetRes = Assert.IsType<OkObjectResult>((await controller.Reset(CancellationToken.None)).Result);
        var freshSummary = Assert.IsType<GameReviewSummary>(resetRes.Value);
        Assert.Equal(0, freshSummary.UserMovesCount);
        Assert.Single(hub.Proxy.Calls);
        Assert.Equal("ReceiveReviewSummary", hub.Proxy.Calls[0].Method);
        Assert.Same(freshSummary, hub.Proxy.Calls[0].Args[0]);
    }

    [Fact]
    public async Task ReviewEndpoints_HttpIntegration_ReturnsExpectedStatusCodesAndJson()
    {
        using var factory = new ReviewBackendFactory();
        using var client = factory.CreateClient();

        // GET /api/review/current -> 200 OK
        var currentResp = await client.GetAsync("/api/review/current");
        Assert.Equal(HttpStatusCode.OK, currentResp.StatusCode);
        var current = await currentResp.Content.ReadFromJsonAsync<GameReviewSummary>();
        Assert.NotNull(current);
        Assert.Equal(0, current!.UserMovesCount);

        // GET /api/review/last -> 204 No Content
        var lastEmptyResp = await client.GetAsync("/api/review/last");
        Assert.Equal(HttpStatusCode.NoContent, lastEmptyResp.StatusCode);

        // Populate and archive a game
        factory.ReviewService.RecordPosition(MakeResult(FenStart, 30), isUserMove: false);
        factory.ReviewService.RecordPosition(MakeResult(FenE4, -350), isUserMove: true);
        factory.ReviewService.ArchiveAndStartNewGame();

        // GET /api/review/last -> 200 OK with completed game
        var lastResp = await client.GetAsync("/api/review/last");
        Assert.Equal(HttpStatusCode.OK, lastResp.StatusCode);
        var last = await lastResp.Content.ReadFromJsonAsync<GameReviewSummary>();
        Assert.NotNull(last);
        Assert.True(last!.IsCompleted);
        Assert.NotNull(last.EndedAtUtc);
        Assert.Equal(1, last.Counts.Blunder);

        // Record into new current game, then POST /api/review/reset -> 200 OK
        factory.ReviewService.RecordPosition(MakeResult(FenStart, 10), isUserMove: false);
        factory.ReviewService.RecordPosition(MakeResult(FenE4, 10), isUserMove: true);

        var resetResp = await client.PostAsync("/api/review/reset", content: null);
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);
        var resetBody = await resetResp.Content.ReadFromJsonAsync<GameReviewSummary>();
        Assert.NotNull(resetBody);
        Assert.Equal(0, resetBody!.UserMovesCount);
        Assert.Contains(factory.HubContext.Proxy.Calls, c => c.Method == "ReceiveReviewSummary");
    }
}
