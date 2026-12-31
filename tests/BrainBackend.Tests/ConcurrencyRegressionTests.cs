using System.Net;
using System.Net.Http.Json;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class ConcurrencyRegressionTests
{
    private const string InitialFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string SecondFen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1";
    private const string ThirdFen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 0 2";
    private const string FourthFen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R b KQkq - 1 2";

    private sealed class DelayedFakeStockfishService : IStockfishService
    {
        public bool IsAlive { get; set; } = true;
        public bool IsRestarting { get; set; }
        public Func<string, CancellationToken, Task<List<MoveInfo>?>>? Handler { get; set; }

        public async Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
        {
            if (Handler != null)
                return await Handler(fen, ct);

            await Task.Delay(25, ct);
            return
            [
                new MoveInfo { Move = "e2e4", Score = 30, Depth = 12 }
            ];
        }

        public object GetDiagnostics() => new { alive = IsAlive, restarting = IsRestarting };
    }

    private sealed class RegressionBackendFactory : WebApplicationFactory<Program>
    {
        public DelayedFakeStockfishService FakeStockfish { get; } = new();
        private readonly string _settingsPath = Path.Combine(
            Path.GetTempPath(), $"kazak-reg-settings-{Guid.NewGuid():N}.json");
        private readonly string _dbPath = Path.Combine(
            Path.GetTempPath(), $"kazak-reg-games-{Guid.NewGuid():N}.db");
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

    [Fact]
    public async Task BeginNewAnalysis_AndControllerBurst_NeverThrowsObjectDisposedExceptionOrReturns500()
    {
        var state = new AnalysisStateService();
        using var startGate = new ManualResetEventSlim(false);
        var stateExceptions = new System.Collections.Concurrent.ConcurrentBag<Exception>();

        var stateWorkers = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            startGate.Wait();
            for (int i = 0; i < 200; i++)
            {
                try
                {
                    var (_, token) = state.BeginNewAnalysis(CancellationToken.None);
                    bool cancelled = token.IsCancellationRequested;
                }
                catch (Exception ex)
                {
                    stateExceptions.Add(ex);
                }
            }
        })).ToArray();

        startGate.Set();
        await Task.WhenAll(stateWorkers);
        Assert.Empty(stateExceptions);

        using var factory = new RegressionBackendFactory();
        using var client = factory.CreateClient();
        var fens = new[] { InitialFen, SecondFen, ThirdFen, FourthFen };

        var burstTasks = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            var resp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
            {
                Fen = fens[i % fens.Length],
                Bbox = new BoardBBox { X = i, Y = i, W = 400, H = 400 },
                IsWhiteBottom = (i % 2 == 0)
            });
            return (int)resp.StatusCode;
        })).ToArray();

        var statuses = await Task.WhenAll(burstTasks);
        Assert.DoesNotContain(500, statuses);
        Assert.DoesNotContain(429, statuses);
    }

    [Fact]
    public async Task Analyze_CacheHitDuringInFlightUncachedRequest_SupersedesInFlightAndPreservesLatestState()
    {
        using var factory = new RegressionBackendFactory();
        var inFlightStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowUncachedFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        factory.FakeStockfish.Handler = async (fen, ct) =>
        {
            if (fen == InitialFen)
            {
                return [new MoveInfo { Move = "e2e4", Score = 35, Depth = 12 }];
            }

            inFlightStarted.TrySetResult();
            using var reg = ct.Register(() => allowUncachedFinish.TrySetCanceled(ct));
            await allowUncachedFinish.Task.WaitAsync(ct);
            return [new MoveInfo { Move = "e7e5", Score = -20, Depth = 12 }];
        };

        using var client = factory.CreateClient();

        // Warm cache with InitialFen
        var warmResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = new BoardBBox { X = 0, Y = 0, W = 400, H = 400 },
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, warmResp.StatusCode);

        // Start slower uncached request for SecondFen
        var staleUncachedTask = client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = SecondFen,
            Bbox = new BoardBBox { X = 0, Y = 0, W = 400, H = 400 },
            IsWhiteBottom = true
        });

        await inFlightStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Newer request arrives for cached InitialFen while SecondFen is still in-flight
        var newerCachedResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = InitialFen,
            Bbox = new BoardBBox { X = 10, Y = 10, W = 400, H = 400 },
            IsWhiteBottom = false
        });
        Assert.Equal(HttpStatusCode.OK, newerCachedResp.StatusCode);

        // Even if the engine completes SecondFen before noticing cancellation, it must NOT overwrite latest
        allowUncachedFinish.TrySetResult();
        var staleUncachedResp = await staleUncachedTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal((HttpStatusCode)499, staleUncachedResp.StatusCode);

        var latestResp = await client.GetAsync("/api/analyze/latest");
        Assert.Equal(HttpStatusCode.OK, latestResp.StatusCode);
        var latest = await latestResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(latest);
        Assert.Equal(InitialFen, latest!.Fen);
    }
}
