using System.Collections.Concurrent;
using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class BatchGameReviewTests : IDisposable
{
    private readonly string _tempDir;
    private readonly GameArchiveRepository _repo;
    private readonly OpeningBookService _openingBook = new();
    private readonly PgnService _pgnService;

    public BatchGameReviewTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"kazak-batch-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _repo = new GameArchiveRepository(NullLogger<GameArchiveRepository>.Instance, Path.Combine(_tempDir, "games.db"));
        _pgnService = new PgnService(_openingBook);
    }

    public void Dispose()
    {
        _repo.Dispose();
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class CapturingClientProxy : IClientProxy
    {
        public ConcurrentQueue<(string Method, object?[] Args)> Calls { get; } = new();

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Calls.Enqueue((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingHubContext : IHubContext<ChessHub>
    {
        private readonly CapturingClientProxy _proxy = new();
        public CapturingClientProxy Proxy => _proxy;
        public IHubClients Clients { get; }
        public IGroupManager Groups => throw new NotSupportedException();

        public CapturingHubContext()
        {
            Clients = new CapturingHubClients(_proxy);
        }

        private sealed class CapturingHubClients(IClientProxy proxy) : IHubClients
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

    private sealed class FakeExactStockfish : IStockfishService
    {
        public bool IsAlive { get; set; } = true;
        public bool IsRestarting { get; set; }
        public Func<string, int, int, CancellationToken, Task<AnalysisResult>>? ExactHandler { get; set; }
        public int ExactCallCount => _exactCalls;
        private int _exactCalls;

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => Task.FromResult<List<MoveInfo>?>([new MoveInfo { Move = "e2e4", Score = 25, Depth = 12 }]);

        public Task<AnalysisResult> AnalyzePositionExactAsync(string fen, int depth, int multiPv = 3, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _exactCalls);
            ct.ThrowIfCancellationRequested();
            if (ExactHandler != null)
                return ExactHandler(fen, depth, multiPv, ct);

            return Task.FromResult(new AnalysisResult
            {
                Fen = fen,
                Evaluation = 20,
                BestMoves =
                [
                    new MoveInfo { Move = "e2e4", Score = 20, Depth = depth },
                    new MoveInfo { Move = "d2d4", Score = 10, Depth = depth },
                    new MoveInfo { Move = "g1f3", Score = 5, Depth = depth }
                ]
            });
        }

        public object GetDiagnostics() => new { alive = IsAlive };
    }

    [Fact]
    public async Task StartReviewAsync_FullGameReview_ComputesTenTiersPersistsAndBroadcastsProgress()
    {
        const string pgn = """
            [Site "Chess.com"]
            [White "Alpha"]
            [Black "Beta"]
            [WhiteElo "1600"]
            [BlackElo "1620"]
            [Result "1-0"]

            1. e4 e5 2. Nf3 Nc6 3. Bc4 Nf6 4. Ng5 d5 5. exd5 Nxd5 1-0
            """;

        var imported = _pgnService.ImportPgn(pgn);
        await _repo.SaveOrUpdateGameAsync(imported);
        var gameId = imported.Summary.GameId;

        var fakeSf = new FakeExactStockfish();
        // Map FENs to deterministic evaluations so moves hit Book, Great, Blunder, etc.
        var evalByPos = new Dictionary<string, (int EvalWhite, List<MoveInfo> Lines)>();
        for (int i = 0; i < imported.Moves.Count; i++)
        {
            var m = imported.Moves[i];
            if (i == 7) // 4... d5 -> simulate a Blunder by Black (White jumps from +20 to +450)
            {
                evalByPos[m.FenAfter] = (450,
                [
                    new MoveInfo { Move = "e4d5", Score = 450, Depth = 14 },
                    new MoveInfo { Move = "c4d5", Score = 200, Depth = 14 },
                    new MoveInfo { Move = "d2d3", Score = 100, Depth = 14 }
                ]);
            }
            else if (i == 8) // 5. exd5 -> Great move (matches best with 250cp gap to 2nd best!)
            {
                evalByPos[m.FenAfter] = (460,
                [
                    new MoveInfo { Move = "f6d5", Score = -460, Depth = 14 },
                    new MoveInfo { Move = "c6a5", Score = -500, Depth = 14 }
                ]);
            }
            else
            {
                evalByPos[m.FenAfter] = (20,
                [
                    new MoveInfo { Move = m.PlayedMoveUci, Score = 20, Depth = 14 },
                    new MoveInfo { Move = "a2a3", Score = 0, Depth = 14 }
                ]);
            }
        }

        fakeSf.ExactHandler = (fen, depth, multiPv, ct) =>
        {
            if (evalByPos.TryGetValue(fen, out var entry))
            {
                return Task.FromResult(new AnalysisResult
                {
                    Fen = fen,
                    Evaluation = entry.EvalWhite,
                    BestMoves = entry.Lines.Select(l => l.Clone()).ToList()
                });
            }

            return Task.FromResult(new AnalysisResult
            {
                Fen = fen,
                Evaluation = 20,
                BestMoves =
                [
                    new MoveInfo { Move = "e2e4", Score = 20, Depth = depth },
                    new MoveInfo { Move = "d2d4", Score = 10, Depth = depth }
                ]
            });
        };

        var hub = new CapturingHubContext();
        using var service = new BatchGameReviewService(
            _repo, fakeSf, _pgnService, hub, NullLogger<BatchGameReviewService>.Instance, _openingBook);

        var start = await service.StartReviewAsync(gameId, depth: 14);
        Assert.True(start.Found);
        Assert.True(start.Started);
        Assert.False(start.AlreadyRunning);

        var finalProgress = await service.WaitForCompletionAsync(gameId, TimeSpan.FromSeconds(10) is var t ? new CancellationTokenSource(t).Token : default);
        Assert.NotNull(finalProgress);
        Assert.Equal("completed", finalProgress.Status);
        Assert.Equal(imported.Moves.Count, finalProgress.CompletedPlies);
        Assert.Equal(100.0, finalProgress.PercentComplete);

        // Verify SignalR progress broadcasts
        var broadcasts = hub.Proxy.Calls
            .Where(c => c.Method == "ReceiveBatchReviewProgress")
            .Select(c => (BatchReviewProgress)c.Args[0]!)
            .ToList();
        Assert.True(broadcasts.Count >= imported.Moves.Count + 2);
        Assert.Equal("running", broadcasts[0].Status);
        Assert.Equal("completed", broadcasts[^1].Status);
        Assert.Equal(gameId, broadcasts[^1].GameId);

        // Verify SQLite persistence
        var persisted = await _repo.GetGameDetailAsync(gameId);
        Assert.NotNull(persisted);
        Assert.True(persisted.Summary.IsDeepReviewed);
        Assert.Equal(14, persisted.Summary.ReviewDepth);
        Assert.InRange(persisted.Summary.WhiteAccuracyPercent, 1.0, 100.0);
        Assert.InRange(persisted.Summary.BlackAccuracyPercent, 1.0, 100.0);
        Assert.NotNull(persisted.Summary.EstimatedWhiteElo);
        Assert.NotNull(persisted.Summary.EstimatedBlackElo);
        Assert.InRange(persisted.Summary.EstimatedWhiteElo!.Value, 400, 3200);
        Assert.InRange(persisted.Summary.EstimatedBlackElo!.Value, 400, 3200);
        Assert.Equal(EvaluationService.TierGreat, persisted.Moves[8].Classification);
        Assert.All(persisted.Moves, m => Assert.Null(m.CoachExplanation));
        Assert.Contains("{[%eval", persisted.Pgn);
    }

    [Fact]
    public async Task StartReviewAsync_DuplicateConcurrentCall_IsGuardedAndMidRunCancellationWorks()
    {
        const string pgn = "1. e4 e5 2. Nf3 Nc6 3. Bb5 a6 4. Ba4 Nf6 *";
        var imported = _pgnService.ImportPgn(pgn);
        await _repo.SaveOrUpdateGameAsync(imported);
        var gameId = imported.Summary.GameId;

        var firstPlyEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstPly = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fakeSf = new FakeExactStockfish
        {
            ExactHandler = async (fen, depth, multiPv, ct) =>
            {
                firstPlyEntered.TrySetResult();
                await releaseFirstPly.Task.WaitAsync(ct);
                return new AnalysisResult
                {
                    Fen = fen,
                    Evaluation = 20,
                    BestMoves = [new MoveInfo { Move = "e2e4", Score = 20, Depth = depth }]
                };
            }
        };

        var hub = new CapturingHubContext();
        using var service = new BatchGameReviewService(
            _repo, fakeSf, _pgnService, hub, NullLogger<BatchGameReviewService>.Instance, _openingBook);

        var first = await service.StartReviewAsync(gameId, depth: 12);
        Assert.True(first.Started);

        await firstPlyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Second concurrent start must be guarded
        var duplicate = await service.StartReviewAsync(gameId, depth: 12);
        Assert.True(duplicate.Found);
        Assert.False(duplicate.Started);
        Assert.True(duplicate.AlreadyRunning);

        // Cancel mid-run
        Assert.True(service.CancelReview(gameId));

        using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var finalProgress = await service.WaitForCompletionAsync(gameId, waitCts.Token);
        Assert.NotNull(finalProgress);
        Assert.Equal("cancelled", finalProgress.Status);

        // Game must NOT be marked IsDeepReviewed after mid-run cancellation
        var stored = await _repo.GetGameDetailAsync(gameId);
        Assert.NotNull(stored);
        Assert.False(stored.Summary.IsDeepReviewed);

        // SignalR must have broadcast the cancelled status
        var lastSignal = hub.Proxy.Calls
            .Where(c => c.Method == "ReceiveBatchReviewProgress")
            .Select(c => (BatchReviewProgress)c.Args[0]!)
            .Last();
        Assert.Equal("cancelled", lastSignal.Status);
    }

    [Fact]
    public async Task StartReviewAsync_UnknownGame_ReturnsNotFound()
    {
        var hub = new CapturingHubContext();
        var fakeSf = new FakeExactStockfish();
        using var service = new BatchGameReviewService(
            _repo, fakeSf, _pgnService, hub, NullLogger<BatchGameReviewService>.Instance);

        var res = await service.StartReviewAsync("does-not-exist", 14);
        Assert.False(res.Found);
        Assert.False(res.Started);
        Assert.Null(res.Progress);
    }
}
