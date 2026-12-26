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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class EngineSettingsTests
{
    private sealed class RecordingStockfishService : IStockfishService
    {
        public bool IsAlive => true;
        public bool IsRestarting => false;
        public List<EngineOptions> AppliedOptions { get; } = [];
        private EngineOptions _active = EngineOptions.Default;

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => Task.FromResult<List<MoveInfo>?>([]);

        public Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _active = options.Clamp();
            AppliedOptions.Add(_active);
            return Task.CompletedTask;
        }

        public EngineOptions GetActiveOptions() => _active;

        public object GetDiagnostics() => new
        {
            alive = true,
            config = new
            {
                preset = _active.Preset,
                threads = _active.Threads,
                hashMb = _active.HashMb,
                depth = _active.Depth,
                moveTimeMs = _active.MoveTimeMs,
                multiPv = _active.MultiPv
            }
        };
    }

    private sealed class NoOpClientProxy : IClientProxy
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
        public NoOpClientProxy Proxy { get; } = new();
        public IHubClients Clients { get; }
        public IGroupManager Groups => throw new NotSupportedException();

        public RecordingHubContext()
        {
            Clients = new SingleProxyClients(Proxy);
        }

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

    private sealed class EngineSettingsFactory : WebApplicationFactory<Program>
    {
        public string SettingsPath { get; }
        public RecordingStockfishService FakeStockfish { get; } = new();
        public RecordingHubContext HubContext { get; } = new();

        public EngineSettingsFactory(string? settingsPath = null)
        {
            SettingsPath = settingsPath ?? Path.Combine(
                Path.GetTempPath(), $"kazak-engine-settings-{Guid.NewGuid():N}", "settings.json");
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
                services.AddSingleton(new SettingsService(NullLogger<SettingsService>.Instance, SettingsPath));
                services.RemoveAll<IHubContext<ChessHub>>();
                services.AddSingleton<IHubContext<ChessHub>>(HubContext);
            });
        }
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Stockfish:MultiPV"] = "3",
            ["Stockfish:Depth"] = "12",
            ["Stockfish:MoveTimeMs"] = "600",
            ["Stockfish:Threads"] = "4",
            ["Stockfish:HashMB"] = "256",
            ["Stockfish:TimeoutMs"] = "5000",
            ["Stockfish:BrilliantMultiPV"] = "5",
            ["Stockfish:BrilliantDepth"] = "16",
            ["Stockfish:BrilliantMoveTimeMs"] = "1800",
            ["Stockfish:BrilliantTimeoutMs"] = "10000"
        };
        if (overrides != null)
        {
            foreach (var kv in overrides)
                values[kv.Key] = kv.Value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    [Theory]
    [InlineData("fast", "fast", 10, 300)]
    [InlineData(" FAST ", "fast", 10, 300)]
    [InlineData("balanced", "balanced", 12, 600)]
    [InlineData("deep", "deep", 18, 2000)]
    [InlineData("custom", "custom", 12, 600)]
    [InlineData("unknown-preset", "balanced", 12, 600)]
    [InlineData(null, "balanced", 12, 600)]
    public void EngineOptions_ForPreset_ResolvesExpectedSearchParameters(
        string? inputPreset, string expectedPreset, int expectedDepth, int expectedMoveTimeMs)
    {
        var opts = EngineOptions.ForPreset(inputPreset);
        Assert.Equal(expectedPreset, opts.Preset);
        Assert.Equal(expectedDepth, opts.Depth);
        Assert.Equal(expectedMoveTimeMs, opts.MoveTimeMs);
        Assert.Equal(EngineOptions.DefaultMultiPv, opts.MultiPv);
    }

    [Fact]
    public void EngineOptions_ClampAndHardwareBounds_EnforceSafetyLimits()
    {
        var tooLow = new EngineOptions("invalid", 0, 1, -5, 1, 0).Clamp();
        Assert.Equal(EngineOptions.DefaultPreset, tooLow.Preset);
        Assert.Equal(EngineOptions.MinThreads, tooLow.Threads);
        Assert.Equal(EngineOptions.MinHashMb, tooLow.HashMb);
        Assert.Equal(EngineOptions.MinDepth, tooLow.Depth);
        Assert.Equal(EngineOptions.MinMoveTimeMs, tooLow.MoveTimeMs);
        Assert.Equal(EngineOptions.MinMultiPv, tooLow.MultiPv);

        var tooHigh = new EngineOptions("DEEP", 256, 99999, 99, 99999, 99).Clamp();
        Assert.Equal(EngineOptions.PresetDeep, tooHigh.Preset);
        Assert.Equal(EngineOptions.MaxThreads, tooHigh.Threads);
        Assert.Equal(EngineOptions.MaxHashMb, tooHigh.HashMb);
        Assert.Equal(EngineOptions.MaxDepth, tooHigh.Depth);
        Assert.Equal(EngineOptions.MaxMoveTimeMs, tooHigh.MoveTimeMs);
        Assert.Equal(EngineOptions.MaxMultiPv, tooHigh.MultiPv);

        Assert.Equal(6, EngineOptions.ClampThreadsForHardware(16, logicalCoresOverride: 6));
        Assert.Equal(1, EngineOptions.ClampThreadsForHardware(0, logicalCoresOverride: 6));
        Assert.Equal(4, EngineOptions.ClampThreadsForHardware(4, logicalCoresOverride: 8));

        var deepTimeout = EngineOptions.ForPreset("deep").ComputeEffectiveTimeoutMs(5000);
        Assert.Equal(5000, deepTimeout);
        var longMoveTimeout = new EngineOptions("custom", 4, 256, 20, 8000, 3).ComputeEffectiveTimeoutMs(5000);
        Assert.Equal(11000, longMoveTimeout);
    }

    [Fact]
    public void EngineOptions_FromSettings_AppliesPresetDefaultsAndExplicitOverrides()
    {
        var presetOnly = EngineOptions.FromSettings(new KazakSettings
        {
            EnginePreset = "deep",
            EngineThreads = 6,
            EngineHashMb = 512
        });
        Assert.Equal("deep", presetOnly.Preset);
        Assert.Equal(6, presetOnly.Threads);
        Assert.Equal(512, presetOnly.HashMb);
        Assert.Equal(18, presetOnly.Depth);
        Assert.Equal(2000, presetOnly.MoveTimeMs);
        Assert.Equal(3, presetOnly.MultiPv);

        var overridden = EngineOptions.FromSettings(new KazakSettings
        {
            EnginePreset = "custom",
            EngineDepth = 15,
            EngineMoveTimeMs = 1200,
            EngineMultiPv = 4
        });
        Assert.Equal("custom", overridden.Preset);
        Assert.Equal(15, overridden.Depth);
        Assert.Equal(1200, overridden.MoveTimeMs);
        Assert.Equal(4, overridden.MultiPv);
    }

    [Fact]
    public async Task StockfishService_ApplyOptionsAsync_EmitsOnlyChangedUciOptionsAndRespectsHardwareClamp()
    {
        var sentCommands = new List<string>();
        var readyTimeouts = new List<int>();

        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd => sentCommands.Add(cmd),
            waitReadyOverride: (timeoutMs, _) =>
            {
                readyTimeouts.Add(timeoutMs);
                return Task.FromResult(true);
            },
            logicalCoresOverride: 6);

        // 1. Change only Depth & MoveTimeMs -> NO UCI setoption commands (avoids clearing hash table).
        await service.ApplyOptionsAsync(new EngineOptions("fast", Threads: 4, HashMb: 256, Depth: 10, MoveTimeMs: 300, MultiPv: 3));
        Assert.Empty(sentCommands);
        Assert.Empty(readyTimeouts);
        var active1 = service.GetActiveOptions();
        Assert.Equal("fast", active1.Preset);
        Assert.Equal(10, active1.Depth);
        Assert.Equal(300, active1.MoveTimeMs);

        // 2. Request Threads=16 (exceeds 6 logical cores) + Hash=128 -> emits Threads=6 & Hash=128 + isready (2000ms timeout).
        await service.ApplyOptionsAsync(new EngineOptions("custom", Threads: 16, HashMb: 128, Depth: 14, MoveTimeMs: 900, MultiPv: 3));
        Assert.Equal(
            [
                "setoption name Threads value 6",
                "setoption name Hash value 128",
                "isready"
            ],
            sentCommands);
        Assert.Equal([2000], readyTimeouts);

        // 3. Change Hash to 1024MB (Threads & MultiPV unchanged) -> emits ONLY Hash=1024 + isready with 4000ms timeout.
        sentCommands.Clear();
        readyTimeouts.Clear();
        await service.ApplyOptionsAsync(new EngineOptions("deep", Threads: 16, HashMb: 1024, Depth: 18, MoveTimeMs: 2000, MultiPv: 3));
        Assert.Equal(
            [
                "setoption name Hash value 1024",
                "isready"
            ],
            sentCommands);
        Assert.Equal([4000], readyTimeouts);

        // 4. Verify dynamic search parameters & diagnostics reflect updated options.
        var normalParams = service.ResolveSearchParameters(brilliantMode: false);
        Assert.Equal(18, normalParams.Depth);
        Assert.Equal(2000, normalParams.MoveTimeMs);
        Assert.Equal(5000, normalParams.TimeoutMs);

        var brilliantParams = service.ResolveSearchParameters(brilliantMode: true);
        Assert.True(brilliantParams.MultiPv >= 5);
        Assert.True(brilliantParams.Depth >= 22);
        Assert.True(brilliantParams.MoveTimeMs >= 4000);

        using var diagJson = JsonDocument.Parse(JsonSerializer.Serialize(service.GetDiagnostics()));
        var cfg = diagJson.RootElement.GetProperty("config");
        Assert.Equal("deep", cfg.GetProperty("preset").GetString());
        Assert.Equal(16, cfg.GetProperty("threads").GetInt32());
        Assert.Equal(6, cfg.GetProperty("effectiveThreads").GetInt32());
        Assert.Equal(6, cfg.GetProperty("logicalCores").GetInt32());
        Assert.Equal(1024, cfg.GetProperty("hashMb").GetInt32());
        Assert.Equal(18, cfg.GetProperty("depth").GetInt32());
        Assert.Equal(2000, cfg.GetProperty("moveTimeMs").GetInt32());
    }

    [Fact]
    public async Task StockfishService_RestartHandshake_ReappliesLatestDynamicOptionsInsteadOfInitialConfig()
    {
        var sentCommands = new List<string>();
        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd => sentCommands.Add(cmd),
            waitReadyOverride: (_, _) => Task.FromResult(true),
            logicalCoresOverride: 8);

        // Apply runtime changes differing from appsettings defaults (4T / 256MB / MultiPV 3).
        await service.ApplyOptionsAsync(new EngineOptions("deep", Threads: 6, HashMb: 512, Depth: 18, MoveTimeMs: 2000, MultiPv: 4));
        sentCommands.Clear();

        // Simulate post-crash StartProcess UCI handshake re-sending startup options.
        var applied = service.SendStartupUciOptions();
        Assert.Equal(4, applied.MultiPv);
        Assert.Equal(6, applied.EffectiveThreads);
        Assert.Equal(512, applied.HashMb);
        Assert.Equal(18, applied.Depth);
        Assert.Equal(2000, applied.MoveTimeMs);

        Assert.Equal(
            [
                "setoption name MultiPV value 4",
                "setoption name Threads value 6",
                "setoption name Hash value 512",
                "setoption name UCI_LimitStrength value false",
                "setoption name Skill Level value 20",
                "isready"
            ],
            sentCommands);
    }

    [Fact]
    public async Task PutSettings_SkillProfileAndBulletChanges_ApplyEffectiveOptionsAndClearCache()
    {
        using var factory = new EngineSettingsFactory();
        using var client = factory.CreateClient();

        var cache = factory.Services.GetRequiredService<FenCacheService>();
        cache.Set("cached-entry", new AnalysisResult { Fen = "8/8/8/8/8/8/8/K6k w - - 0 1" });

        // Switch to "club" skill profile -> applies LimitStrength=true, Elo=1800 and clears cache.
        var skillResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            EngineSkillProfile = "club"
        });
        Assert.Equal(HttpStatusCode.OK, skillResp.StatusCode);
        Assert.Single(factory.FakeStockfish.AppliedOptions);
        Assert.Equal("club", factory.FakeStockfish.AppliedOptions[0].SkillProfile);
        Assert.True(factory.FakeStockfish.AppliedOptions[0].LimitStrength);
        Assert.Equal(1800, factory.FakeStockfish.AppliedOptions[0].UciElo);
        Assert.Equal(0, cache.Count);

        // Toggle BulletMode ON -> applies Bullet effective options while keeping club skill profile.
        cache.Set("cached-entry-2", new AnalysisResult { Fen = "8/8/8/8/8/8/8/K6k w - - 0 1" });
        var bulletResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            BulletMode = true,
            EngineSkillProfile = "club"
        });
        Assert.Equal(HttpStatusCode.OK, bulletResp.StatusCode);
        Assert.Equal(2, factory.FakeStockfish.AppliedOptions.Count);
        Assert.Equal(EngineOptions.PresetBullet, factory.FakeStockfish.AppliedOptions[1].Preset);
        Assert.Equal(9, factory.FakeStockfish.AppliedOptions[1].Depth);
        Assert.Equal(80, factory.FakeStockfish.AppliedOptions[1].MoveTimeMs);
        Assert.Equal(1, factory.FakeStockfish.AppliedOptions[1].MultiPv);
        Assert.Equal("club", factory.FakeStockfish.AppliedOptions[1].SkillProfile);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public async Task PutSettings_AppliesEngineOptionsClearsCacheOnSearchChangeAndPersistsAcrossRestart()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"kazak-engine-api-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "settings.json");

        try
        {
            using (var factory = new EngineSettingsFactory(path))
            using (var client = factory.CreateClient())
            {
                var cache = factory.Services.GetRequiredService<FenCacheService>();
                cache.Set("dummy-fen-key", new AnalysisResult { Fen = "8/8/8/8/8/8/8/K6k w - - 0 1" });
                Assert.Equal(1, cache.Count);

                // 1. UI-only toggle change should NOT call ApplyOptionsAsync or clear FenCache.
                var uiResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
                {
                    ShowArrows = false,
                    Language = "en",
                    Theme = "light"
                });
                Assert.Equal(HttpStatusCode.OK, uiResp.StatusCode);
                Assert.Empty(factory.FakeStockfish.AppliedOptions);
                Assert.Equal(1, cache.Count);

                // 2. Engine tuning update should apply clamped options, clear FenCache, and broadcast ReceiveSettings.
                var engineResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
                {
                    ShowArrows = true,
                    Language = "vi",
                    Theme = "dark",
                    EnginePreset = "DEEP",
                    EngineThreads = 2,
                    EngineHashMb = 512,
                    EngineDepth = 18,
                    EngineMoveTimeMs = 2000,
                    EngineMultiPv = 4
                });
                Assert.Equal(HttpStatusCode.OK, engineResp.StatusCode);
                var saved = await engineResp.Content.ReadFromJsonAsync<KazakSettings>();
                Assert.NotNull(saved);
                Assert.Equal("deep", saved!.EnginePreset);
                Assert.Equal(2, saved.EngineThreads);
                Assert.Equal(512, saved.EngineHashMb);
                Assert.Equal(18, saved.EngineDepth);
                Assert.Equal(2000, saved.EngineMoveTimeMs);
                Assert.Equal(4, saved.EngineMultiPv);

                Assert.Single(factory.FakeStockfish.AppliedOptions);
                var applied = factory.FakeStockfish.AppliedOptions[0];
                Assert.Equal("deep", applied.Preset);
                Assert.Equal(2, applied.Threads);
                Assert.Equal(512, applied.HashMb);
                Assert.Equal(18, applied.Depth);
                Assert.Equal(2000, applied.MoveTimeMs);
                Assert.Equal(4, applied.MultiPv);
                Assert.Equal(0, cache.Count);

                // 3. Re-seed cache and change ONLY HashMb (search params unchanged) -> ApplyOptionsAsync called, cache preserved.
                cache.Set("dummy-fen-key-2", new AnalysisResult { Fen = "8/8/8/8/8/8/8/K6k w - - 0 1" });
                var hashOnlyResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
                {
                    ShowArrows = true,
                    Language = "vi",
                    Theme = "dark",
                    EnginePreset = "deep",
                    EngineThreads = 2,
                    EngineHashMb = 1024,
                    EngineDepth = 18,
                    EngineMoveTimeMs = 2000,
                    EngineMultiPv = 4
                });
                Assert.Equal(HttpStatusCode.OK, hashOnlyResp.StatusCode);
                Assert.Equal(2, factory.FakeStockfish.AppliedOptions.Count);
                Assert.Equal(1024, factory.FakeStockfish.AppliedOptions[1].HashMb);
                Assert.Equal(1, cache.Count);
            }

            // 4. Reload in a fresh factory instance -> persisted EnginePreset & EngineHashMb intact.
            using (var factory2 = new EngineSettingsFactory(path))
            using (var client2 = factory2.CreateClient())
            {
                var reloaded = await client2.GetFromJsonAsync<KazakSettings>("/api/settings");
                Assert.NotNull(reloaded);
                Assert.Equal("deep", reloaded!.EnginePreset);
                Assert.Equal(2, reloaded.EngineThreads);
                Assert.Equal(1024, reloaded.EngineHashMb);
                Assert.Equal(18, reloaded.EngineDepth);
                Assert.Equal(2000, reloaded.EngineMoveTimeMs);
                Assert.Equal(4, reloaded.EngineMultiPv);
            }
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
