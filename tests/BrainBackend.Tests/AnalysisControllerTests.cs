using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BrainBackend.Controllers;
using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class AnalysisControllerTests
{
    private const string InitialFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string SecondFen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1";

    private sealed class FakeStockfishService : IStockfishService
    {
        public bool IsAlive { get; set; } = true;
        public bool IsRestarting { get; set; }
        public int AnalyzeCallCount { get; private set; }
        public int TryEnsureAliveCallCount { get; private set; }
        public Action? OnTryEnsureAlive { get; set; }
        public EngineOptions ActiveOptions { get; set; } = EngineOptions.Default;

        public void TryEnsureAlive()
        {
            TryEnsureAliveCallCount++;
            OnTryEnsureAlive?.Invoke();
        }

        public Func<string, CancellationToken, Task<List<MoveInfo>?>>? Handler { get; set; }

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
        {
            AnalyzeCallCount++;
            if (Handler != null)
                return Handler(fen, ct);

            return Task.FromResult<List<MoveInfo>?>(
            [
                new MoveInfo { Move = "e2e4", Score = 35, Depth = ActiveOptions.Depth }
            ]);
        }

        public Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)
        {
            ActiveOptions = options.Clamp();
            return Task.CompletedTask;
        }

        public EngineOptions GetActiveOptions() => ActiveOptions;

        public object GetDiagnostics() => new { alive = IsAlive, restarting = IsRestarting };
    }

    private sealed class NoOpClientProxy : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class NoOpHubClients : IHubClients
    {
        private static readonly IClientProxy Proxy = new NoOpClientProxy();
        public IClientProxy All => Proxy;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => Proxy;
        public IClientProxy Client(string connectionId) => Proxy;
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => Proxy;
        public IClientProxy Group(string groupName) => Proxy;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Proxy;
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => Proxy;
        public IClientProxy User(string userId) => Proxy;
        public IClientProxy Users(IReadOnlyList<string> userIds) => Proxy;
    }

    private sealed class NoOpHubContext : IHubContext<ChessHub>
    {
        public IHubClients Clients { get; } = new NoOpHubClients();
        public IGroupManager Groups => throw new NotSupportedException();
    }

    private sealed class TestBackendFactory : WebApplicationFactory<Program>
    {
        public FakeStockfishService FakeStockfish { get; } = new();
        private readonly string _settingsPath = Path.Combine(
            Path.GetTempPath(), $"kazak-test-settings-{Guid.NewGuid():N}.json");
        private readonly string _dbPath = Path.Combine(
            Path.GetTempPath(), $"kazak-test-games-{Guid.NewGuid():N}.db");
        private GameArchiveRepository? _repo;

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

    private static (AnalysisController Controller, FakeStockfishService Stockfish, FenCacheService Cache, AnalysisStateService State)
        CreateController()
    {
        var stockfish = new FakeStockfishService();
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var cache = new FenCacheService(config);
        var evaluator = new EvaluationService();
        var state = new AnalysisStateService();
        var settingsPath = Path.Combine(Path.GetTempPath(), $"kazak-ctrl-settings-{Guid.NewGuid():N}.json");
        var settings = new SettingsService(NullLogger<SettingsService>.Instance, settingsPath);
        var controller = new AnalysisController(
            stockfish,
            cache,
            evaluator,
            state,
            settings,
            new NoOpHubContext(),
            NullLogger<AnalysisController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };

        return (controller, stockfish, cache, state);
    }

    [Fact]
    public async Task Analyze_StaleInFlightRequest_IsCancelledWith499WhenNewerRequestArrives_Never429()
    {
        using var factory = new TestBackendFactory();
        var firstRequestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        factory.FakeStockfish.Handler = async (fen, ct) =>
        {
            if (fen == InitialFen)
            {
                firstRequestStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }

            return
            [
                new MoveInfo { Move = "e7e5", Score = -20, Depth = 12 }
            ];
        };

        using var client = factory.CreateClient();

        var request1Task = client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = new BoardBBox { X = 0, Y = 0, W = 400, H = 400 },
            IsWhiteBottom = true
        });

        await firstRequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var response2 = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = SecondFen,
            Bbox = new BoardBBox { X = 0, Y = 0, W = 400, H = 400 },
            IsWhiteBottom = true
        });

        var response1 = await request1Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotEqual((HttpStatusCode)429, response1.StatusCode);
        Assert.NotEqual((HttpStatusCode)429, response2.StatusCode);
        Assert.Equal((HttpStatusCode)499, response1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response2.StatusCode);

        var body2 = await response2.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(body2);
        Assert.Equal(SecondFen, body2!.Fen);
        Assert.Equal("e7e5", body2.BestMoves[0].Move);

        var latestResponse = await client.GetAsync("/api/analyze/latest");
        Assert.Equal(HttpStatusCode.OK, latestResponse.StatusCode);
        var latestBody = await latestResponse.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.Equal(SecondFen, latestBody!.Fen);
    }

    [Fact]
    public async Task Analyze_CacheHit_ReturnsUpdatedContextWithoutMutatingPriorOrCachedObjects()
    {
        var (controller, stockfish, _, state) = CreateController();

        var bbox1 = new BoardBBox { X = 10, Y = 20, W = 400, H = 400 };
        var action1 = await controller.Analyze(new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = bbox1,
            IsWhiteBottom = true
        });

        var ok1 = Assert.IsType<OkObjectResult>(action1);
        var result1 = Assert.IsType<AnalysisResult>(ok1.Value);

        var bbox2 = new BoardBBox { X = 150, Y = 250, W = 640, H = 640 };
        var action2 = await controller.Analyze(new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = bbox2,
            IsWhiteBottom = false
        });

        var ok2 = Assert.IsType<OkObjectResult>(action2);
        var result2 = Assert.IsType<AnalysisResult>(ok2.Value);

        // Cache was hit on second call; Stockfish only ran once
        Assert.Equal(1, stockfish.AnalyzeCallCount);
        Assert.Equal(1, state.CacheHits);

        // Second response reflects updated context
        Assert.False(result2.IsWhiteBottom);
        Assert.Equal(150, result2.Bbox.X);
        Assert.Equal(250, result2.Bbox.Y);
        Assert.Equal(640, result2.Bbox.W);

        // First response was NOT mutated
        Assert.True(result1.IsWhiteBottom);
        Assert.Equal(10, result1.Bbox.X);
        Assert.Equal(20, result1.Bbox.Y);
        Assert.Equal(400, result1.Bbox.W);

        // Mutating result2 does not affect subsequent cache hit
        result2.Bbox.X = 9999;
        result2.BestMoves[0].Move = "mutated";

        var action3 = await controller.Analyze(new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = new BoardBBox { X = 1, Y = 2, W = 3, H = 4 },
            IsWhiteBottom = true
        });

        var ok3 = Assert.IsType<OkObjectResult>(action3);
        var result3 = Assert.IsType<AnalysisResult>(ok3.Value);
        Assert.Equal(1, result3.Bbox.X);
        Assert.True(result3.IsWhiteBottom);
        Assert.Equal("e2e4", result3.BestMoves[0].Move);
    }

    [Fact]
    public async Task Analyze_InvalidFenOrNullRequest_Returns400()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        var invalidResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = "invalid-fen"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResp.StatusCode);

        var (controller, _, _, _) = CreateController();
        var nullResult = await controller.Analyze(null);
        var badRequest = Assert.IsType<BadRequestObjectResult>(nullResult);
        Assert.Equal(400, badRequest.StatusCode);
    }

    [Fact]
    public async Task Analyze_RestartingOrDeadEngine_Returns503()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        factory.FakeStockfish.IsRestarting = true;
        factory.FakeStockfish.IsAlive = false;

        var restartingResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = InitialFen });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, restartingResp.StatusCode);
        var restartingJson = await restartingResp.Content.ReadAsStringAsync();
        Assert.Contains("\"restarting\":true", restartingJson);

        factory.FakeStockfish.IsRestarting = false;
        factory.FakeStockfish.IsAlive = false;

        var deadResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = InitialFen });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, deadResp.StatusCode);
        var deadJson = await deadResp.Content.ReadAsStringAsync();
        Assert.Contains("\"restarting\":false", deadJson);
        Assert.Equal(1, factory.FakeStockfish.TryEnsureAliveCallCount);

        factory.FakeStockfish.OnTryEnsureAlive = () => factory.FakeStockfish.IsRestarting = true;
        var recoveringResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = InitialFen });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, recoveringResp.StatusCode);
        var recoveringJson = await recoveringResp.Content.ReadAsStringAsync();
        Assert.Contains("\"restarting\":true", recoveringJson);
        Assert.Equal(2, factory.FakeStockfish.TryEnsureAliveCallCount);
    }

    [Fact]
    public async Task LatestAndResetLifecycle_ClearsLatestAndCacheAndLastScore()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        // Initially no analysis -> 204 NoContent
        var initialLatest = await client.GetAsync("/api/analyze/latest");
        Assert.Equal(HttpStatusCode.NoContent, initialLatest.StatusCode);

        // Run an analysis -> 200 OK and /latest returns it
        var analyzeResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = new BoardBBox { X = 5, Y = 5, W = 500, H = 500 },
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, analyzeResp.StatusCode);
        Assert.Equal(1, factory.FakeStockfish.AnalyzeCallCount);

        var latestAfterAnalyze = await client.GetAsync("/api/analyze/latest");
        Assert.Equal(HttpStatusCode.OK, latestAfterAnalyze.StatusCode);
        var latestBody = await latestAfterAnalyze.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.Equal(InitialFen, latestBody!.Fen);

        // Reset -> 200 OK, /latest returns 204, cache cleared so next identical FEN re-invokes engine
        var resetResp = await client.PostAsync("/api/analyze/reset", content: null);
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        var latestAfterReset = await client.GetAsync("/api/analyze/latest");
        Assert.Equal(HttpStatusCode.NoContent, latestAfterReset.StatusCode);

        var secondAnalyzeResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = new BoardBBox { X = 5, Y = 5, W = 500, H = 500 },
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, secondAnalyzeResp.StatusCode);
        Assert.Equal(2, factory.FakeStockfish.AnalyzeCallCount);
    }

    [Fact]
    public async Task QaBug4_FirstPositionAfterStartupOrReset_NeverProducesSpuriousBlunderOrBrilliant()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        const string highEvalFen = "r1bq1rk1/ppp2ppp/2n1pn2/3p4/1b1P4/2NBPN2/PPP2PPP/R1BQK2R w KQ - 0 1";
        const string lowEvalFen = "rnbqkbnr/ppp2ppp/8/3pp3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 0 3";

        // 1. First position after startup has +840cp -> MUST be delta=0, Best (not Brilliant vs imaginary 0).
        factory.FakeStockfish.Handler = (_, _) => Task.FromResult<List<MoveInfo>?>(
            [new MoveInfo { Move = "d3h7", Score = 840, Depth = 12 }]);

        var firstResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = highEvalFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, firstResp.StatusCode);
        var first = await firstResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(first);
        Assert.Equal(0, first!.Delta);
        Assert.Equal("Best", first.Classification);

        // 2. Subsequent drop to +200cp -> compares against +840cp -> delta=-640, Blunder.
        factory.FakeStockfish.Handler = (_, _) => Task.FromResult<List<MoveInfo>?>(
            [new MoveInfo { Move = "e1g1", Score = 200, Depth = 12 }]);

        var secondResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = lowEvalFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, secondResp.StatusCode);
        var second = await secondResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(second);
        Assert.Equal(-640, second!.Delta);
        Assert.Equal("Blunder", second.Classification);

        // 3. After /api/analyze/reset, a losing first position (-650cp) MUST be delta=0, Best (not Blunder vs 0).
        var resetResp = await client.PostAsync("/api/analyze/reset", null);
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        factory.FakeStockfish.Handler = (_, _) => Task.FromResult<List<MoveInfo>?>(
            [new MoveInfo { Move = "g1f3", Score = -650, Depth = 12 }]);

        var afterResetResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = highEvalFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, afterResetResp.StatusCode);
        var afterReset = await afterResetResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(afterReset);
        Assert.Equal(0, afterReset!.Delta);
        Assert.Equal("Best", afterReset.Classification);
    }

    [Fact]
    public async Task StickyOpening_MatchesInBook_RetainsOutOfBook_AndClearsOnReset()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        // Simplified extension-style FEN for Italian Game (1.e4 e5 2.Nf3 Nc6 3.Bc4)
        const string italianExtensionFen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b - - 0 1";
        // Arbitrary rare non-book position
        const string outOfBookFen = "r1bqkbnr/1ppp1pp1/p1n4p/4p3/P1B1P3/5N2/1PPP1PPP/RNBQK2R w - - 0 1";

        var inBookResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = italianExtensionFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, inBookResp.StatusCode);
        var inBook = await inBookResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(inBook?.Opening);
        Assert.Equal("C50", inBook!.Opening!.Eco);
        Assert.Contains("Italian", inBook.Opening.Name, StringComparison.OrdinalIgnoreCase);
        Assert.True(inBook.Opening.IsBookPosition);

        var outResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = outOfBookFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, outResp.StatusCode);
        var outOfBook = await outResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(outOfBook?.Opening);
        Assert.Equal("C50", outOfBook!.Opening!.Eco);
        Assert.False(outOfBook.Opening.IsBookPosition);

        // Reset clears sticky opening so subsequent non-book position returns Opening == null.
        var resetResp = await client.PostAsync("/api/analyze/reset", null);
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        var postResetOutResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = outOfBookFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, postResetOutResp.StatusCode);
        var postResetOut = await postResetOutResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(postResetOut);
        Assert.Null(postResetOut!.Opening);
    }

    [Fact]
    public async Task CacheKey_IsolatesDifferentEngineSearchOptions()
    {
        var keyBalanced = AnalysisController.ComputeCacheKey(InitialFen, brilliantMode: false, EngineOptions.ForPreset("balanced"));
        var keyDeep = AnalysisController.ComputeCacheKey(InitialFen, brilliantMode: false, EngineOptions.ForPreset("deep"));
        var keyBrilliant = AnalysisController.ComputeCacheKey(InitialFen, brilliantMode: true, EngineOptions.ForPreset("balanced"));

        Assert.NotEqual(keyBalanced, keyDeep);
        Assert.NotEqual(keyBalanced, keyBrilliant);

        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        // 1. Analyze at balanced (d12)
        await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = InitialFen });
        Assert.Equal(1, factory.FakeStockfish.AnalyzeCallCount);

        // 2. Same FEN & same engine options -> cache HIT
        await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = InitialFen });
        Assert.Equal(1, factory.FakeStockfish.AnalyzeCallCount);

        // 3. Switch active engine options directly (even without manual cache clear) -> distinct cache key -> re-analyzes
        factory.FakeStockfish.ActiveOptions = EngineOptions.ForPreset("deep");
        await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = InitialFen });
        Assert.Equal(2, factory.FakeStockfish.AnalyzeCallCount);
    }

    [Fact]
    public async Task FullReviewFlow_AnalyzePopulatesCurrentReview_AndResetArchivesToLastReview()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        const string italianWhiteToMoveFen = "r1bqk1nr/pppp1ppp/2n5/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w - - 0 1";
        const string afterWhiteBlunderFen = "r1bqk1nr/pppp1Bpp/2n5/2b1p3/4P3/5N2/PPPP1PPP/RNBQK2R b - - 0 1";

        // Initially /api/review/last returns 204 NoContent
        var initialLast = await client.GetAsync("/api/review/last");
        Assert.Equal(HttpStatusCode.NoContent, initialLast.StatusCode);

        // Position 1 (White to move): +40cp for White
        factory.FakeStockfish.Handler = (_, _) => Task.FromResult<List<MoveInfo>?>(
            [new MoveInfo { Move = "c2c3", Score = 40, Depth = 12 }]);
        await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = italianWhiteToMoveFen, IsWhiteBottom = true });

        // Position 2 (Black to move after White played 4. Bxf7+?): Black is +320cp -> White drops to -320cp (Blunder)
        factory.FakeStockfish.Handler = (_, _) => Task.FromResult<List<MoveInfo>?>(
            [new MoveInfo { Move = "e8f7", Score = 320, Depth = 12 }]);
        await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest { Fen = afterWhiteBlunderFen, IsWhiteBottom = true });

        var currentResp = await client.GetAsync("/api/review/current");
        Assert.Equal(HttpStatusCode.OK, currentResp.StatusCode);
        var current = await currentResp.Content.ReadFromJsonAsync<GameReviewSummary>();
        Assert.NotNull(current);
        Assert.Equal(2, current!.TotalPositionsRecorded);
        Assert.Equal(1, current.UserMovesCount);
        Assert.Equal(1, current.Counts.Blunder);
        Assert.NotNull(current.Opening);
        Assert.Equal("C50", current.Opening!.Eco);
        Assert.False(current.IsCompleted);

        // POST /api/analyze/reset archives to /api/review/last and resets /api/review/current
        var resetResp = await client.PostAsync("/api/analyze/reset", null);
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        var lastResp = await client.GetAsync("/api/review/last");
        Assert.Equal(HttpStatusCode.OK, lastResp.StatusCode);
        var last = await lastResp.Content.ReadFromJsonAsync<GameReviewSummary>();
        Assert.NotNull(last);
        Assert.True(last!.IsCompleted);
        Assert.NotNull(last.EndedAtUtc);
        Assert.Equal(1, last.UserMovesCount);
        Assert.Equal(1, last.Counts.Blunder);

        var freshCurrent = await client.GetFromJsonAsync<GameReviewSummary>("/api/review/current");
        Assert.NotNull(freshCurrent);
        Assert.Equal(0, freshCurrent!.UserMovesCount);
        Assert.Equal(0, freshCurrent.TotalPositionsRecorded);
    }

    [Fact]
    public async Task StatusAndRootEndpoints_ExposeEngineCapabilitiesAndReviewRoutes()
    {
        using var factory = new TestBackendFactory();
        factory.FakeStockfish.ActiveOptions = new EngineOptions("deep", Threads: 4, HashMb: 512, Depth: 18, MoveTimeMs: 2000, MultiPv: 3);
        using var client = factory.CreateClient();

        var statusResp = await client.GetAsync("/api/analyze/status");
        Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
        using var statusDoc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync());
        var root = statusDoc.RootElement;
        Assert.Equal("deep", root.GetProperty("enginePreset").GetString());
        Assert.True(root.GetProperty("logicalCores").GetInt32() >= 1);

        var engine = root.GetProperty("engine");
        Assert.Equal("deep", engine.GetProperty("preset").GetString());
        Assert.Equal(4, engine.GetProperty("threads").GetInt32());
        Assert.True(engine.GetProperty("effectiveThreads").GetInt32() >= 1);
        Assert.Equal(512, engine.GetProperty("hashMb").GetInt32());
        Assert.Equal(18, engine.GetProperty("depth").GetInt32());
        Assert.Equal(2000, engine.GetProperty("moveTimeMs").GetInt32());
        Assert.Equal(3, engine.GetProperty("multiPv").GetInt32());

        var rootResp = await client.GetStringAsync("/");
        Assert.Contains("/api/review/current", rootResp);
        Assert.Contains("/api/review/last", rootResp);
        Assert.Contains("/api/review/reset", rootResp);
    }

    [Fact]
    public async Task Status_TracksOptionalExtensionVersionHeader()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        // Initially extension.version is null.
        using (var doc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/status")))
        {
            var ext = doc.RootElement.GetProperty("extension");
            Assert.Equal(JsonValueKind.Null, ext.GetProperty("version").ValueKind);
        }

        // Extension sends X-Kazak-Client + X-Kazak-Extension-Version.
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/analyze/status"))
        {
            req.Headers.Add("X-Kazak-Client", "extension");
            req.Headers.Add("X-Kazak-Extension-Version", "2.0.0");
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var ext = doc.RootElement.GetProperty("extension");
            Assert.True(ext.GetProperty("connected").GetBoolean());
            Assert.Equal("2.0.0", ext.GetProperty("version").GetString());
        }

        // Diagnostics also exposes extension.version.
        using (var diagDoc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/diagnostics")))
        {
            Assert.Equal("2.0.0", diagDoc.RootElement.GetProperty("extension").GetProperty("version").GetString());
        }
    }

    [Fact]
    public async Task Analyze_AcceptsOptionalGameMetaJsonGracefullyWithoutBreakingCallers()
    {
        using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        const string payloadWithGameMeta = """
        {
          "fen": "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
          "bbox": { "x": 10, "y": 20, "w": 400, "h": 400 },
          "isWhiteBottom": true,
          "gameMeta": {
            "platform": "chess.com",
            "whiteName": "Alice",
            "blackName": "Bob",
            "whiteElo": 1520,
            "blackElo": 1495,
            "timeControl": "60+0",
            "result": "*"
          }
        }
        """;

        var resp = await client.PostAsync(
            "/api/analyze",
            new StringContent(payloadWithGameMeta, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var body = await resp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(body);
        Assert.Equal(InitialFen, body!.Fen);
        Assert.Equal("e2e4", body.BestMoves[0].Move);
    }

    [Fact]
    public void AnalysisResult_CloneAndCloneWithContext_PreserveThreatMove()
    {
        var original = new AnalysisResult
        {
            Fen = InitialFen,
            ThreatMove = "d8h4",
            Bbox = new BoardBBox { X = 1, Y = 2, W = 300, H = 300 },
            IsWhiteBottom = true
        };

        var cloned = original.Clone();
        Assert.Equal("d8h4", cloned.ThreatMove);

        var withContext = original.CloneWithContext(new BoardBBox { X = 9, Y = 8, W = 500, H = 500 }, isWhiteBottom: false);
        Assert.Equal("d8h4", withContext.ThreatMove);
        Assert.False(withContext.IsWhiteBottom);
        Assert.Equal(9, withContext.Bbox.X);
    }
}
