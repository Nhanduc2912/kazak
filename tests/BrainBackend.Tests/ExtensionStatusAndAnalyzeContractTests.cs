using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class ExtensionStatusAndAnalyzeContractTests
{
    private const string GreekGiftFen = "r1bq1rk1/pppn1ppp/4pn2/3p4/3P4/2PBPN2/PP3PPP/RNBQK2R w KQ - 0 7";

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class BrilliantAwareFakeStockfish : IStockfishService
    {
        public bool IsAlive => true;
        public bool IsRestarting => false;
        public List<(string Fen, bool BrilliantMode)> Calls { get; } = [];

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => AnalyzeAsync(fen, brilliantMode: false, ct);

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
        {
            Calls.Add((fen, brilliantMode));
            if (brilliantMode)
            {
                return Task.FromResult<List<MoveInfo>?>(
                [
                    new MoveInfo { Move = "d3h7", Score = 210, Depth = 16 },
                    new MoveInfo { Move = "e1g1", Score = 90, Depth = 16 },
                    new MoveInfo { Move = "b1d2", Score = 70, Depth = 16 },
                    new MoveInfo { Move = "h2h3", Score = 50, Depth = 16 },
                    new MoveInfo { Move = "b2b3", Score = 40, Depth = 16 }
                ]);
            }

            return Task.FromResult<List<MoveInfo>?>(
            [
                new MoveInfo { Move = "e1g1", Score = 90, Depth = 12 },
                new MoveInfo { Move = "b1d2", Score = 70, Depth = 12 },
                new MoveInfo { Move = "h2h3", Score = 50, Depth = 12 }
            ]);
        }

        public object GetDiagnostics() => new { alive = true };
    }

    private sealed class ContractBackendFactory : WebApplicationFactory<Program>
    {
        public BrilliantAwareFakeStockfish FakeStockfish { get; } = new();
        public MutableTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero));
        private readonly string _settingsPath = Path.Combine(
            Path.GetTempPath(), $"kazak-contract-{Guid.NewGuid():N}.json");
        private readonly string _dbPath = Path.Combine(
            Path.GetTempPath(), $"kazak-contract-games-{Guid.NewGuid():N}.db");
        private GameArchiveRepository? _repo;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<StockfishService>();
                services.RemoveAll<IStockfishService>();
                services.AddSingleton<IStockfishService>(FakeStockfish);
                services.RemoveAll<AnalysisStateService>();
                services.AddSingleton(new AnalysisStateService(Clock));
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
    public async Task Status_TracksExtensionHeaderWithin10SecondWindow()
    {
        using var factory = new ContractBackendFactory();
        using var client = factory.CreateClient();

        // 1. Before any extension call -> connected=false, lastSeenUtc=null.
        using (var doc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/status")))
        {
            var ext = doc.RootElement.GetProperty("extension");
            Assert.False(ext.GetProperty("connected").GetBoolean());
            Assert.Equal(JsonValueKind.Null, ext.GetProperty("lastSeenUtc").ValueKind);
        }

        // 2. Request with non-extension header (e.g. desktop) does NOT mark extension connected.
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/analyze/status"))
        {
            req.Headers.Add("X-Kazak-Client", "desktop");
            var resp = await client.SendAsync(req);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var ext = doc.RootElement.GetProperty("extension");
            Assert.False(ext.GetProperty("connected").GetBoolean());
            Assert.Equal(JsonValueKind.Null, ext.GetProperty("lastSeenUtc").ValueKind);
        }

        // 3. Extension calls /api/analyze with X-Kazak-Client: extension.
        using (var extReq = new HttpRequestMessage(HttpMethod.Post, "/api/analyze"))
        {
            extReq.Headers.Add("X-Kazak-Client", "extension");
            extReq.Content = JsonContent.Create(new AnalysisRequest { Fen = GreekGiftFen, IsWhiteBottom = true });
            var analyzeResp = await client.SendAsync(extReq);
            Assert.Equal(HttpStatusCode.OK, analyzeResp.StatusCode);
        }

        // 4. Immediately after (and at +9s) -> connected=true with lastSeenUtc populated.
        factory.Clock.Advance(TimeSpan.FromSeconds(9));
        using (var doc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/status")))
        {
            var ext = doc.RootElement.GetProperty("extension");
            Assert.True(ext.GetProperty("connected").GetBoolean());
            Assert.Equal(JsonValueKind.String, ext.GetProperty("lastSeenUtc").ValueKind);
            Assert.Contains("2026-12-21T15:00:00", ext.GetProperty("lastSeenUtc").GetString());
        }

        // 5. After > 10s (at +11s total) -> connected=false, lastSeenUtc still preserved.
        factory.Clock.Advance(TimeSpan.FromSeconds(2));
        using (var doc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/status")))
        {
            var ext = doc.RootElement.GetProperty("extension");
            Assert.False(ext.GetProperty("connected").GetBoolean());
            Assert.Equal(JsonValueKind.String, ext.GetProperty("lastSeenUtc").ValueKind);
        }
    }

    [Fact]
    public async Task AnalyzeAndLatest_EchoCurrentSettingsAndSeparateBrilliantCache()
    {
        using var factory = new ContractBackendFactory();
        using var client = factory.CreateClient();

        // 1. Normal mode analysis on GreekGiftFen.
        var normalResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = GreekGiftFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, normalResp.StatusCode);
        var normalResult = await normalResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(normalResult);
        Assert.False(normalResult!.BrilliantMode);
        Assert.Null(normalResult.BrilliantMove);
        Assert.Equal("O-O", normalResult.BestMoves[0].San);
        Assert.All(normalResult.BestMoves, m => Assert.False(m.IsBrilliant));
        Assert.False(normalResult.Settings.ShowArrows);
        Assert.False(normalResult.Settings.BrilliantMode);
        Assert.Single(factory.FakeStockfish.Calls);
        Assert.False(factory.FakeStockfish.Calls[0].BrilliantMode);

        // 2. Toggle settings (compactHint=true, showArrows=false) WITHOUT enabling brilliantMode.
        //    Cache hit on same FEN AND /api/analyze/latest must echo the UPDATED settings.
        var update1 = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            ShowArrows = false,
            BestMoveOnly = true,
            CompactHint = true,
            BrilliantMode = false,
            DebugLog = false,
            Language = "en",
            Theme = "light"
        });
        Assert.Equal(HttpStatusCode.OK, update1.StatusCode);

        var latestAfterSettings = await client.GetFromJsonAsync<AnalysisResult>("/api/analyze/latest");
        Assert.NotNull(latestAfterSettings);
        Assert.False(latestAfterSettings!.Settings.ShowArrows);
        Assert.True(latestAfterSettings.Settings.CompactHint);
        Assert.Equal("en", latestAfterSettings.Settings.Language);

        var cachedResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = GreekGiftFen,
            IsWhiteBottom = true
        });
        var cachedResult = await cachedResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(cachedResult);
        Assert.Single(factory.FakeStockfish.Calls); // still a cache hit!
        Assert.False(cachedResult!.Settings.ShowArrows);
        Assert.True(cachedResult.Settings.CompactHint);

        // 3. Enable brilliantMode -> same FEN must NOT return normal-mode cached result; runs deep brilliant search.
        var update2 = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            ShowArrows = true,
            BestMoveOnly = false,
            CompactHint = false,
            BrilliantMode = true,
            DebugLog = true,
            Language = "vi",
            Theme = "dark"
        });
        Assert.Equal(HttpStatusCode.OK, update2.StatusCode);

        var brilliantResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = GreekGiftFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, brilliantResp.StatusCode);
        var brilliantResult = await brilliantResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(brilliantResult);
        Assert.Equal(2, factory.FakeStockfish.Calls.Count);
        Assert.True(factory.FakeStockfish.Calls[1].BrilliantMode);
        Assert.True(brilliantResult!.BrilliantMode);
        Assert.NotNull(brilliantResult.BrilliantMove);
        Assert.Equal("d3h7", brilliantResult.BrilliantMove!.Move);
        Assert.Equal("Bxh7+", brilliantResult.BrilliantMove.San);
        Assert.True(brilliantResult.BrilliantMove.IsBrilliant);
        Assert.True(brilliantResult.BestMoves[0].IsBrilliant);
        Assert.True(brilliantResult.Settings.BrilliantMode);
        Assert.Equal(5, brilliantResult.BestMoves.Count);
    }

    [Fact]
    public async Task Analyze_WithNullPlayerUsernamesInGameMeta_ReturnsOkAndDoesNotFailValidation()
    {
        using var factory = new ContractBackendFactory();
        using var client = factory.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/analyze")
        {
            Content = new StringContent(
                $$"""
                {
                  "fen": "{{GreekGiftFen}}",
                  "bbox": { "x": 100, "y": 100, "w": 500, "h": 500 },
                  "isWhiteBottom": true,
                  "gameMeta": {
                    "platform": "chess.com",
                    "externalGameId": "191024760952",
                    "whitePlayer": { "username": null, "rating": null, "profileUrl": null },
                    "blackPlayer": { "username": null, "rating": null, "profileUrl": null },
                    "userColor": "w",
                    "moveCount": 0,
                    "lastMoveUci": null,
                    "gameResult": "*",
                    "timeControl": null,
                    "isNewGame": false
                  }
                }
                """,
                System.Text.Encoding.UTF8,
                "application/json")
        };
        req.Headers.Add(AnalysisStateService.ClientHeaderName, AnalysisStateService.ExtensionClientValue);
        req.Headers.Add(AnalysisStateService.ExtensionVersionHeaderName, "2.0.3");

        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }
}
