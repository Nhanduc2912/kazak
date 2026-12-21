using System.Net;
using System.Net.Http.Json;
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

        public Func<string, CancellationToken, Task<List<MoveInfo>?>>? Handler { get; set; }

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
        {
            AnalyzeCallCount++;
            if (Handler != null)
                return Handler(fen, ct);

            return Task.FromResult<List<MoveInfo>?>(
            [
                new MoveInfo { Move = "e2e4", Score = 35, Depth = 12 }
            ]);
        }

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
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { if (File.Exists(_settingsPath)) File.Delete(_settingsPath); } catch { }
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
}
