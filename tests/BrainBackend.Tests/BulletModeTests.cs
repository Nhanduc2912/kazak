using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using BrainBackend.Controllers;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public sealed class BulletModeTests
{
    private const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string Move1Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string Move2Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2";
    private const string GreekGiftFen = "r1bq1rk1/pppn1ppp/4pn2/3p4/3P4/2PBPN2/PP3PPP/RNBQK2R w KQ - 0 7";

    private static IConfiguration BuildConfig() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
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
        }).Build();

    private sealed class PolicyRecordingStockfish : IStockfishService
    {
        public bool IsAlive => true;
        public bool IsRestarting => false;
        public EngineOptions ActiveOptions { get; set; } = EngineOptions.Default;
        public List<(string Fen, bool BrilliantMode, bool BulletMode)> AnalyzeCalls { get; } = [];
        public List<string> ThreatCalls { get; } = [];
        public List<EngineOptions> AppliedOptions { get; } = [];

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => AnalyzeAsync(fen, brilliantMode: false, bulletMode: false, ct);

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
            => AnalyzeAsync(fen, brilliantMode, bulletMode: false, ct);

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, bool bulletMode, CancellationToken ct = default)
        {
            AnalyzeCalls.Add((fen, brilliantMode, bulletMode));
            if (bulletMode)
            {
                return Task.FromResult<List<MoveInfo>?>(
                [
                    new MoveInfo { Move = "e1g1", Score = 90, Depth = EngineOptions.BulletDepth }
                ]);
            }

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
                new MoveInfo { Move = "e1g1", Score = 90, Depth = ActiveOptions.Depth },
                new MoveInfo { Move = "b1d2", Score = 70, Depth = ActiveOptions.Depth },
                new MoveInfo { Move = "h2h3", Score = 50, Depth = ActiveOptions.Depth }
            ]);
        }

        public Task<string?> AnalyzeThreatAsync(string fen, CancellationToken ct = default)
        {
            ThreatCalls.Add(fen);
            return Task.FromResult<string?>("f6e4");
        }

        public Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)
        {
            ActiveOptions = options.Clamp();
            AppliedOptions.Add(ActiveOptions);
            return Task.CompletedTask;
        }

        public EngineOptions GetActiveOptions() => ActiveOptions;
        public object GetDiagnostics() => new { alive = true };
    }

    private sealed class BulletBackendFactory : WebApplicationFactory<Program>
    {
        public PolicyRecordingStockfish FakeStockfish { get; } = new();
        private readonly string _settingsPath = Path.Combine(
            Path.GetTempPath(), $"kazak-bullet-{Guid.NewGuid():N}.json");
        private readonly string _dbPath = Path.Combine(
            Path.GetTempPath(), $"kazak-bullet-games-{Guid.NewGuid():N}.db");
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
    public void BulletMode_EffectiveOptionsAndTightTimeout_EnforceFastPathWithoutMutatingSettings()
    {
        var userSettings = new KazakSettings
        {
            ShowArrows = true,
            BulletMode = true,
            BrilliantMode = true,
            ShowThreatArrow = true,
            BestMoveOnly = false,
            EnginePreset = "deep",
            EngineDepth = 18,
            EngineMoveTimeMs = 2000,
            EngineMultiPv = 4,
            EngineHashMb = 512,
            EngineThreads = 6
        };

        var policy = EffectiveAnalysisPolicy.Resolve(userSettings);

        Assert.True(policy.EffectiveBulletMode);
        Assert.False(policy.EffectiveBrilliantMode);
        Assert.False(policy.EffectiveShowThreatArrow);
        Assert.True(policy.EffectiveBestMoveOnly);
        Assert.Equal(EngineOptions.PresetBullet, policy.EffectiveEngineOptions.EffectivePreset);
        Assert.Equal(9, policy.EffectiveEngineOptions.EffectiveDepth);
        Assert.Equal(80, policy.EffectiveEngineOptions.EffectiveMoveTimeMs);
        Assert.Equal(1, policy.EffectiveEngineOptions.EffectiveMultiPv);
        Assert.Equal(512, policy.EffectiveEngineOptions.EffectiveHashMb);
        Assert.Equal(6, policy.EffectiveEngineOptions.EffectiveThreads);

        // Stored user settings are never mutated.
        Assert.True(userSettings.BrilliantMode);
        Assert.True(userSettings.ShowThreatArrow);
        Assert.False(userSettings.BestMoveOnly);
        Assert.Equal("deep", userSettings.EnginePreset);
        Assert.Equal(18, userSettings.EngineDepth);

        // Tight bullet timeout formula: Math.Max(1500, MoveTimeMs + 800)
        Assert.Equal(1500, StockfishService.ComputeBulletTimeoutMs(80));
        Assert.Equal(1500, StockfishService.ComputeBulletTimeoutMs(500));
        Assert.Equal(1800, StockfishService.ComputeBulletTimeoutMs(1000));

        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false);

        var bulletParams = service.ResolveSearchParameters(brilliantMode: true, bulletMode: true);
        Assert.Equal(1, bulletParams.MultiPv);
        Assert.Equal(9, bulletParams.Depth);
        Assert.Equal(80, bulletParams.MoveTimeMs);
        Assert.Equal(1500, bulletParams.TimeoutMs);
    }

    [Fact]
    public async Task StockfishService_ConsecutiveBulletMoves_UsesMultiPv1AndNeverFlushesHash()
    {
        var channel = Channel.CreateUnbounded<string>();
        var sentCommands = new List<string>();

        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd =>
            {
                sentCommands.Add(cmd);
                if (cmd == "isready")
                {
                    channel.Writer.TryWrite("readyok");
                }
                else if (cmd.StartsWith("go ", StringComparison.Ordinal))
                {
                    channel.Writer.TryWrite("info depth 9 multipv 1 score cp 32 pv e2e4");
                    channel.Writer.TryWrite("bestmove e2e4");
                }
            },
            stdoutChannelOverride: channel,
            simulateAlive: true);

        var r1 = await service.AnalyzeAsync(StartFen, brilliantMode: true, bulletMode: true);
        var r2 = await service.AnalyzeAsync(Move1Fen, brilliantMode: true, bulletMode: true);
        var r3 = await service.AnalyzeAsync(Move2Fen, brilliantMode: true, bulletMode: true);

        Assert.NotNull(r1);
        Assert.NotNull(r2);
        Assert.NotNull(r3);

        // MultiPV=1 is set ONCE before the first bullet move, never repeated across consecutive moves.
        Assert.Single(sentCommands, c => c == "setoption name MultiPV value 1");
        Assert.Equal(3, sentCommands.Count(c => c == "go depth 9 movetime 80"));

        // Never flushes Hash table or resets engine state between consecutive Bullet moves.
        Assert.DoesNotContain(sentCommands, c => c.Contains("Hash", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(sentCommands, c => c.Equals("ucinewgame", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StockfishService_BulletPreemption_CancelsInFlightMoveWithStopAndRunsNewerFen()
    {
        var channel = Channel.CreateUnbounded<string>();
        var sentCommands = new List<string>();
        var firstGoStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var goCount = 0;

        using var service = new StockfishService(
            BuildConfig(),
            NullLogger<StockfishService>.Instance,
            autoStartProcess: false,
            commandSinkOverride: cmd =>
            {
                lock (sentCommands)
                {
                    sentCommands.Add(cmd);
                }

                if (cmd == "isready")
                {
                    channel.Writer.TryWrite("readyok");
                }
                else if (cmd.StartsWith("go ", StringComparison.Ordinal))
                {
                    var call = Interlocked.Increment(ref goCount);
                    if (call == 1)
                    {
                        // Hold move 1 open until preempted by stop.
                        firstGoStarted.TrySetResult();
                    }
                    else
                    {
                        channel.Writer.TryWrite("info depth 9 multipv 1 score cp -18 pv e7e5");
                        channel.Writer.TryWrite("bestmove e7e5");
                    }
                }
                else if (cmd == "stop")
                {
                    // Respond promptly to stop so lock releases immediately.
                    channel.Writer.TryWrite("bestmove e2e4");
                }
            },
            stdoutChannelOverride: channel,
            simulateAlive: true);

        var task1 = service.AnalyzeAsync(StartFen, brilliantMode: false, bulletMode: true);
        await firstGoStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var task2 = service.AnalyzeAsync(Move1Fen, brilliantMode: false, bulletMode: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task1.WaitAsync(TimeSpan.FromSeconds(5)));
        var result2 = await task2.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(result2);
        Assert.Single(result2!);
        Assert.Equal("e7e5", result2[0].Move);

        lock (sentCommands)
        {
            Assert.Contains("stop", sentCommands);
            Assert.DoesNotContain(sentCommands, c => c.Contains("Hash", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task ApiAnalyze_BulletModeSuspendsBrilliantAndThreat_AndRestoresWhenDisabled()
    {
        using var factory = new BulletBackendFactory();
        using var client = factory.CreateClient();

        // Enable BulletMode alongside BrilliantMode + ShowThreatArrow + Deep preset.
        var putBullet = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            ShowArrows = true,
            BulletMode = true,
            BrilliantMode = true,
            ShowThreatArrow = true,
            EnginePreset = "deep",
            EngineDepth = 18,
            EngineMoveTimeMs = 2000,
            EngineMultiPv = 4
        });
        Assert.Equal(HttpStatusCode.OK, putBullet.StatusCode);

        // Applied options to engine must be Bullet effective options (d9, 80ms, pv1).
        Assert.Single(factory.FakeStockfish.AppliedOptions);
        var appliedBullet = factory.FakeStockfish.AppliedOptions[0];
        Assert.Equal(EngineOptions.PresetBullet, appliedBullet.Preset);
        Assert.Equal(9, appliedBullet.Depth);
        Assert.Equal(80, appliedBullet.MoveTimeMs);
        Assert.Equal(1, appliedBullet.MultiPv);

        // Analyze in BulletMode -> BrilliantMode=false, ThreatMove=null, Threat engine NOT called!
        var bulletResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = GreekGiftFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, bulletResp.StatusCode);
        var bulletResult = await bulletResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(bulletResult);
        Assert.False(bulletResult!.BrilliantMode);
        Assert.Null(bulletResult.BrilliantMove);
        Assert.Null(bulletResult.ThreatMove);
        Assert.Empty(factory.FakeStockfish.ThreatCalls);
        Assert.Single(factory.FakeStockfish.AnalyzeCalls);
        Assert.True(factory.FakeStockfish.AnalyzeCalls[0].BulletMode);
        Assert.False(factory.FakeStockfish.AnalyzeCalls[0].BrilliantMode);

        // Stored user settings echoed untouched.
        Assert.True(bulletResult.Settings.BulletMode);
        Assert.True(bulletResult.Settings.BrilliantMode);
        Assert.True(bulletResult.Settings.ShowThreatArrow);
        Assert.Equal("deep", bulletResult.Settings.EnginePreset);

        // Disable BulletMode -> Brilliant + Threat + Deep preset immediately restored & distinct cache key!
        var putNormal = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            ShowArrows = true,
            BulletMode = false,
            BrilliantMode = true,
            ShowThreatArrow = true,
            EnginePreset = "deep",
            EngineDepth = 18,
            EngineMoveTimeMs = 2000,
            EngineMultiPv = 4
        });
        Assert.Equal(HttpStatusCode.OK, putNormal.StatusCode);
        Assert.Equal(2, factory.FakeStockfish.AppliedOptions.Count);
        Assert.Equal("deep", factory.FakeStockfish.AppliedOptions[1].Preset);
        Assert.Equal(18, factory.FakeStockfish.AppliedOptions[1].Depth);
        Assert.Equal(4, factory.FakeStockfish.AppliedOptions[1].MultiPv);

        var normalResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = GreekGiftFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, normalResp.StatusCode);
        var normalResult = await normalResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(normalResult);
        Assert.True(normalResult!.BrilliantMode);
        Assert.NotNull(normalResult.BrilliantMove);
        Assert.Equal("f6e4", normalResult.ThreatMove);
        Assert.Single(factory.FakeStockfish.ThreatCalls);
        Assert.Equal(2, factory.FakeStockfish.AnalyzeCalls.Count);
        Assert.False(factory.FakeStockfish.AnalyzeCalls[1].BulletMode);
        Assert.True(factory.FakeStockfish.AnalyzeCalls[1].BrilliantMode);
    }

    [Fact]
    public void ComputeCacheKey_IsolatesAllPolicyDimensions()
    {
        var baseSettings = new KazakSettings
        {
            ShowArrows = true,
            BulletMode = false,
            BrilliantMode = false,
            ShowThreatArrow = false,
            EnginePreset = "balanced",
            EngineDepth = 12,
            EngineMoveTimeMs = 600,
            EngineMultiPv = 3,
            EngineSkillProfile = "custom",
            EngineLimitStrength = false,
            EngineUciElo = 2000,
            EngineSkillLevel = 20
        };

        var kBase = AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(baseSettings));

        var sBullet = baseSettings.Clone(); sBullet.BulletMode = true;
        var sThreat = baseSettings.Clone(); sThreat.ShowThreatArrow = true;
        var sBrilliant = baseSettings.Clone(); sBrilliant.BrilliantMode = true;
        var sDepth = baseSettings.Clone(); sDepth.EngineDepth = 15;
        var sMoveTime = baseSettings.Clone(); sMoveTime.EngineMoveTimeMs = 900;
        var sMultiPv = baseSettings.Clone(); sMultiPv.EngineMultiPv = 5;
        var sLimit = baseSettings.Clone(); sLimit.EngineLimitStrength = true;
        var sElo = baseSettings.Clone(); sElo.EngineLimitStrength = true; sElo.EngineUciElo = 1600;
        var sSkill = baseSettings.Clone(); sSkill.EngineSkillLevel = 10;

        var keys = new[]
        {
            kBase,
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sBullet)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sThreat)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sBrilliant)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sDepth)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sMoveTime)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sMultiPv)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sLimit)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sElo)),
            AnalysisController.ComputeCacheKey(StartFen, EffectiveAnalysisPolicy.Resolve(sSkill))
        };

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
    }
}
