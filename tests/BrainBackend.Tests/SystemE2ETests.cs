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

/// <summary>
/// Full-stack in-process System E2E automation harness exercising the complete v2.0.0 user lifecycle
/// against isolated temp SQLite DB + temp settings file + deterministic mocked IStockfishService.
/// Never touches port 5000 or user %LOCALAPPDATA%\kazak.
/// </summary>
public sealed class SystemE2ETests
{
    private const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string AfterE4Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string AfterE5Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2";
    private const string AfterNf3Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R b KQkq - 1 2";
    private const string AfterNc6Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 2 3";
    private const string AfterBc4Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3";
    private const string AfterBc5Fen = "r1bqk1nr/pppp1ppp/2n5/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w KQkq - 4 4";
    private const string AfterD4Fen = "rnbqkbnr/pppppppp/8/8/3P4/8/PPP1PPPP/RNBQKBNR b KQkq d3 0 1";
    private const string AfterD5Fen = "rnbqkbnr/ppp1pppp/8/3p4/3P4/8/PPP1PPPP/RNBQKBNR w KQkq d6 0 2";
    private const string GreekGiftFen = "r1bq1rk1/pppn1ppp/4pn2/3p4/3P4/2PBPN2/PP3PPP/RNBQK2R w KQ - 0 7";
    private const string SandboxFen = "rnbqkb1r/pp1p1ppp/4pn2/2p5/2PP4/2N5/PP2PPPP/R1BQKBNR w KQkq - 0 4";

    private sealed class DeterministicSystemStockfish : IStockfishService
    {
        private readonly object _gate = new();
        private EngineOptions _activeOptions = EngineOptions.Default;

        public bool IsAlive => true;
        public bool IsRestarting => false;
        public List<(string Fen, bool BrilliantMode, bool BulletMode)> LiveAnalyzeCalls { get; } = [];
        public List<string> ThreatCalls { get; } = [];
        public List<EngineOptions> AppliedOptionsHistory { get; } = [];
        public List<string> EmittedUciCommands { get; } = [];
        public Func<string, int, int, CancellationToken, Task<AnalysisResult>>? ExactHandler { get; set; }

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => AnalyzeAsync(fen, brilliantMode: false, bulletMode: false, ct);

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
            => AnalyzeAsync(fen, brilliantMode, bulletMode: false, ct);

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, bool bulletMode, CancellationToken ct = default)
        {
            lock (_gate)
            {
                LiveAnalyzeCalls.Add((fen, brilliantMode, bulletMode));
            }

            if (string.Equals(fen, GreekGiftFen, StringComparison.Ordinal))
            {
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
                        new MoveInfo { Move = "d3h7", Score = 215, Depth = 16 },
                        new MoveInfo { Move = "e1g1", Score = 90, Depth = 16 },
                        new MoveInfo { Move = "b1d2", Score = 70, Depth = 16 },
                        new MoveInfo { Move = "h2h3", Score = 50, Depth = 16 },
                        new MoveInfo { Move = "b2b3", Score = 40, Depth = 16 }
                    ]);
                }
            }

            var activeBlack = fen.Contains(" b ", StringComparison.Ordinal);
            var primaryMove = activeBlack ? "e7e5" : "e2e4";
            var secondaryMove = activeBlack ? "d7d5" : "d2d4";
            var depth = bulletMode ? EngineOptions.BulletDepth : _activeOptions.Depth;
            var multiPv = bulletMode ? 1 : _activeOptions.MultiPv;

            var lines = new List<MoveInfo>
            {
                new() { Move = primaryMove, Score = activeBlack ? -25 : 25, Depth = depth }
            };
            if (multiPv >= 2)
                lines.Add(new MoveInfo { Move = secondaryMove, Score = activeBlack ? -15 : 15, Depth = depth });
            if (multiPv >= 3)
                lines.Add(new MoveInfo { Move = activeBlack ? "g8f6" : "g1f3", Score = activeBlack ? -10 : 10, Depth = depth });

            return Task.FromResult<List<MoveInfo>?>(lines);
        }

        public Task<string?> AnalyzeThreatAsync(string fen, CancellationToken ct = default)
        {
            lock (_gate)
            {
                ThreatCalls.Add(fen);
            }

            return Task.FromResult<string?>("f6e4");
        }

        public Task<AnalysisResult> AnalyzePositionExactAsync(string fen, int depth, int multiPv = 3, CancellationToken ct = default)
        {
            if (ExactHandler != null)
                return ExactHandler(fen, depth, multiPv, ct);

            var activeBlack = fen.Contains(" b ", StringComparison.Ordinal);
            return Task.FromResult(new AnalysisResult
            {
                Fen = fen,
                Evaluation = 25,
                BestMoves =
                [
                    new MoveInfo { Move = activeBlack ? "e7e5" : "e2e4", Score = activeBlack ? -25 : 25, Depth = depth },
                    new MoveInfo { Move = activeBlack ? "c7c5" : "d2d4", Score = activeBlack ? -10 : 10, Depth = depth }
                ]
            });
        }

        public Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)
        {
            var clamped = options.Clamp();
            lock (_gate)
            {
                var prev = _activeOptions;
                if (prev.LimitStrength != clamped.LimitStrength)
                    EmittedUciCommands.Add($"setoption name UCI_LimitStrength value {(clamped.LimitStrength ? "true" : "false")}");
                if (clamped.LimitStrength && (prev.UciElo != clamped.UciElo || !prev.LimitStrength))
                    EmittedUciCommands.Add($"setoption name UCI_Elo value {clamped.UciElo}");
                if (prev.SkillLevel != clamped.SkillLevel)
                    EmittedUciCommands.Add($"setoption name Skill Level value {clamped.SkillLevel}");
                if (prev.MultiPv != clamped.MultiPv)
                    EmittedUciCommands.Add($"setoption name MultiPV value {clamped.MultiPv}");

                _activeOptions = clamped;
                AppliedOptionsHistory.Add(clamped);
            }

            return Task.CompletedTask;
        }

        public EngineOptions GetActiveOptions()
        {
            lock (_gate)
            {
                return _activeOptions;
            }
        }

        public object GetDiagnostics()
        {
            EngineOptions opts;
            lock (_gate)
            {
                opts = _activeOptions;
            }

            return new
            {
                alive = IsAlive,
                preset = opts.Preset,
                threads = opts.Threads,
                hashMb = opts.HashMb,
                depth = opts.Depth,
                moveTimeMs = opts.MoveTimeMs,
                multiPv = opts.MultiPv,
                skillProfile = opts.SkillProfile,
                limitStrength = opts.LimitStrength,
                uciElo = opts.UciElo,
                skillLevel = opts.SkillLevel
            };
        }
    }

    private sealed class IsolatedSystemE2EFactory : WebApplicationFactory<Program>
    {
        public string TempDir { get; }
        public string TempSettingsPath { get; }
        public string TempGamesDbPath { get; }
        public DeterministicSystemStockfish FakeStockfish { get; } = new();

        private GameArchiveRepository? _repo;

        public IsolatedSystemE2EFactory()
        {
            TempDir = Path.Combine(Path.GetTempPath(), $"kazak-system-e2e-{Guid.NewGuid():N}");
            Directory.CreateDirectory(TempDir);
            TempSettingsPath = Path.Combine(TempDir, "settings.json");
            TempGamesDbPath = Path.Combine(TempDir, "games.db");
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
                services.AddSingleton(new SettingsService(NullLogger<SettingsService>.Instance, TempSettingsPath));

                services.RemoveAll<IGameArchiveRepository>();
                _repo = new GameArchiveRepository(NullLogger<GameArchiveRepository>.Instance, TempGamesDbPath);
                services.AddSingleton<IGameArchiveRepository>(_repo);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            _repo?.Dispose();
            try
            {
                if (Directory.Exists(TempDir))
                    Directory.Delete(TempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup races on Windows file handles.
            }
        }
    }

    [Fact]
    public async Task FullV2Lifecycle_ExtensionLiveGamesRematchBulletSkillProfilesBatchReviewPgnSandboxAndDelete()
    {
        using var factory = new IsolatedSystemE2EFactory();
        using var client = factory.CreateClient();

        // =========================================================================
        // STEP 1 & 2: Extension sends Game 1 (Chess.com Italian Game) with headers
        //             X-Kazak-Client: extension & X-Kazak-Extension-Version: 2.0.0,
        //             then finishes with gameResult "1-0" -> auto-persisted to SQLite
        // =========================================================================
        var game1Fens = new[]
        {
            StartFen, AfterE4Fen, AfterE5Fen, AfterNf3Fen, AfterNc6Fen, AfterBc4Fen, AfterBc5Fen
        };

        for (var i = 0; i < game1Fens.Length; i++)
        {
            var isFinal = i == game1Fens.Length - 1;
            using var req = CreateExtensionAnalyzeRequest(new
            {
                fen = game1Fens[i],
                isWhiteBottom = true,
                gameMeta = new
                {
                    platform = "chess.com",
                    externalGameId = "e2e-chesscom-001",
                    whitePlayer = new
                    {
                        username = "MagnusE2E",
                        rating = 2850,
                        profileUrl = "https://www.chess.com/member/MagnusE2E",
                        platform = "chess.com"
                    },
                    blackPlayer = new
                    {
                        username = "HikaruE2E",
                        rating = 2820,
                        profileUrl = "https://www.chess.com/member/HikaruE2E",
                        platform = "chess.com"
                    },
                    userColor = "w",
                    gameResult = isFinal ? "1-0" : "*",
                    timeControl = "180+0",
                    isNewGame = i == 0
                }
            });

            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // Verify GET /api/analyze/status reports extension.connected=true and version="2.0.0".
        using (var statusDoc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/status")))
        {
            var ext = statusDoc.RootElement.GetProperty("extension");
            Assert.True(ext.GetProperty("connected").GetBoolean());
            Assert.Equal("2.0.0", ext.GetProperty("version").GetString());
        }

        // Verify Game 1 was automatically persisted to isolated temp SQLite DB with full player metadata & ECO.
        Assert.True(File.Exists(factory.TempGamesDbPath));
        var gamesAfterG1 = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(gamesAfterG1);
        Assert.Single(gamesAfterG1);

        var g1Summary = gamesAfterG1[0];
        var game1Id = g1Summary.GameId;
        Assert.Equal("chess.com", g1Summary.Platform);
        Assert.Equal("1-0", g1Summary.Result);
        Assert.Equal("MagnusE2E", g1Summary.WhitePlayer.Username);
        Assert.Equal(2850, g1Summary.WhitePlayer.Rating);
        Assert.Equal("https://www.chess.com/member/MagnusE2E", g1Summary.WhitePlayer.ProfileUrl);
        Assert.Equal("HikaruE2E", g1Summary.BlackPlayer.Username);
        Assert.Equal(2820, g1Summary.BlackPlayer.Rating);
        Assert.Equal("https://www.chess.com/member/HikaruE2E", g1Summary.BlackPlayer.ProfileUrl);
        Assert.Equal("C50", g1Summary.OpeningEco);
        Assert.False(string.IsNullOrWhiteSpace(g1Summary.OpeningName));
        Assert.Equal(6, g1Summary.TotalPlies);

        // =========================================================================
        // STEP 3: Extension sends Game 2 with isNewGame=true (Rematch)
        //         -> Game 1 stays intact in SQLite, Game 2 starts fresh without mixing FENs
        // =========================================================================
        var game2Fens = new[] { StartFen, AfterD4Fen, AfterD5Fen };
        for (var i = 0; i < game2Fens.Length; i++)
        {
            using var req = CreateExtensionAnalyzeRequest(new
            {
                fen = game2Fens[i],
                isWhiteBottom = false,
                gameMeta = new
                {
                    platform = "chess.com",
                    externalGameId = "e2e-chesscom-002",
                    whitePlayer = new { username = "HikaruE2E", rating = 2820 },
                    blackPlayer = new { username = "MagnusE2E", rating = 2850 },
                    userColor = "b",
                    gameResult = i == game2Fens.Length - 1 ? "0-1" : "*",
                    timeControl = "180+0",
                    isNewGame = i == 0
                }
            });

            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        var gamesAfterRematch = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(gamesAfterRematch);
        Assert.Equal(2, gamesAfterRematch.Count);

        var g1Intact = await client.GetFromJsonAsync<ArchivedGameDetail>($"/api/games/{game1Id}");
        Assert.NotNull(g1Intact);
        Assert.Equal(6, g1Intact.Moves.Count);
        Assert.Equal("e2e4", g1Intact.Moves[0].PlayedMoveUci);
        Assert.Equal("f8c5", g1Intact.Moves[5].PlayedMoveUci);

        var g2Summary = gamesAfterRematch.Single(g => g.ExternalGameId == "e2e-chesscom-002");
        var g2Detail = await client.GetFromJsonAsync<ArchivedGameDetail>($"/api/games/{g2Summary.GameId}");
        Assert.NotNull(g2Detail);
        Assert.Equal(2, g2Detail.Moves.Count);
        Assert.Equal("d2d4", g2Detail.Moves[0].PlayedMoveUci);
        Assert.Equal("d7d5", g2Detail.Moves[1].PlayedMoveUci);

        // =========================================================================
        // STEP 4: Toggle BulletMode ON/OFF across PUT /api/settings while
        //         BrilliantMode=true & ShowThreatArrow=true
        // =========================================================================
        var bulletOnResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            ShowArrows = true,
            BestMoveOnly = false,
            BrilliantMode = true,
            ShowThreatArrow = true,
            BulletMode = true,
            EnginePreset = "deep",
            EngineDepth = 18,
            EngineMoveTimeMs = 2000,
            EngineMultiPv = 3
        });
        Assert.Equal(HttpStatusCode.OK, bulletOnResp.StatusCode);
        Assert.True(File.Exists(factory.TempSettingsPath));

        var threatCallsBeforeBullet = factory.FakeStockfish.ThreatCalls.Count;
        var bulletAnalyzeResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = GreekGiftFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, bulletAnalyzeResp.StatusCode);
        var bulletResult = await bulletAnalyzeResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(bulletResult);
        Assert.Single(bulletResult.BestMoves);
        Assert.False(bulletResult.BrilliantMode);
        Assert.Null(bulletResult.BrilliantMove);
        Assert.Null(bulletResult.ThreatMove);
        Assert.Equal(threatCallsBeforeBullet, factory.FakeStockfish.ThreatCalls.Count);
        Assert.True(bulletResult.Settings.BrilliantMode);
        Assert.True(bulletResult.Settings.ShowThreatArrow);

        using (var bulletStatusDoc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/status")))
        {
            Assert.True(bulletStatusDoc.RootElement.GetProperty("bulletMode").GetBoolean());
            var eng = bulletStatusDoc.RootElement.GetProperty("engine");
            Assert.Equal("bullet", eng.GetProperty("preset").GetString());
            Assert.Equal(1, eng.GetProperty("multiPv").GetInt32());
            Assert.Equal(EngineOptions.BulletDepth, eng.GetProperty("depth").GetInt32());
        }

        // Turn BulletMode OFF -> 100% of stored preferences restored & Brilliant + Threat active again!
        var bulletOffResp = await client.PutAsJsonAsync("/api/settings", new KazakSettings
        {
            ShowArrows = true,
            BestMoveOnly = false,
            BrilliantMode = true,
            ShowThreatArrow = true,
            BulletMode = false,
            EnginePreset = "deep",
            EngineDepth = 18,
            EngineMoveTimeMs = 2000,
            EngineMultiPv = 3
        });
        Assert.Equal(HttpStatusCode.OK, bulletOffResp.StatusCode);
        var restoredSettings = await client.GetFromJsonAsync<KazakSettings>("/api/settings");
        Assert.NotNull(restoredSettings);
        Assert.False(restoredSettings.BulletMode);
        Assert.True(restoredSettings.BrilliantMode);
        Assert.True(restoredSettings.ShowThreatArrow);
        Assert.False(restoredSettings.BestMoveOnly);
        Assert.Equal("deep", restoredSettings.EnginePreset);
        Assert.Equal(18, restoredSettings.EngineDepth);
        Assert.Equal(3, restoredSettings.EngineMultiPv);

        var restoredAnalyzeResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = GreekGiftFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, restoredAnalyzeResp.StatusCode);
        var restoredResult = await restoredAnalyzeResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(restoredResult);
        Assert.True(restoredResult.BrilliantMode);
        Assert.NotNull(restoredResult.BrilliantMove);
        Assert.Equal("d3h7", restoredResult.BrilliantMove!.Move);
        Assert.Equal("f6e4", restoredResult.ThreatMove);
        Assert.Equal(5, restoredResult.BestMoves.Count);

        // =========================================================================
        // STEP 5: Switch Stockfish Intelligence profiles via PUT /api/settings
        //         (beginner -> club -> gm -> max -> custom) -> verify UCI options & diagnostics
        // =========================================================================
        var profileExpectations = new (string Profile, bool? LimitStrength, int? UciElo, int? SkillLevel, bool ExpLimit, int ExpElo, int ExpSkill)[]
        {
            ("beginner", null, null, null, true, 1350, 20),
            ("club", null, null, null, true, 1800, 20),
            ("gm", null, null, null, true, 2600, 20),
            ("max", null, null, null, false, 3190, 20),
            ("custom", true, 1975, 11, true, 1975, 11)
        };

        foreach (var step in profileExpectations)
        {
            var putProfile = await client.PutAsJsonAsync("/api/settings", new KazakSettings
            {
                ShowArrows = true,
                BrilliantMode = false,
                BulletMode = false,
                EnginePreset = "balanced",
                EngineSkillProfile = step.Profile,
                EngineLimitStrength = step.LimitStrength,
                EngineUciElo = step.UciElo,
                EngineSkillLevel = step.SkillLevel
            });
            Assert.Equal(HttpStatusCode.OK, putProfile.StatusCode);

            var active = factory.FakeStockfish.GetActiveOptions();
            Assert.Equal(step.Profile, active.SkillProfile);
            Assert.Equal(step.ExpLimit, active.LimitStrength);
            Assert.Equal(step.ExpElo, active.UciElo);
            Assert.Equal(step.ExpSkill, active.SkillLevel);

            using var diagDoc = JsonDocument.Parse(await client.GetStringAsync("/api/analyze/diagnostics"));
            var diagEngine = diagDoc.RootElement.GetProperty("engine");
            Assert.Equal(step.Profile, diagEngine.GetProperty("skillProfile").GetString());
            Assert.Equal(step.ExpLimit, diagEngine.GetProperty("limitStrength").GetBoolean());
            Assert.Equal(step.ExpElo, diagEngine.GetProperty("uciElo").GetInt32());
            Assert.Equal(step.ExpSkill, diagEngine.GetProperty("skillLevel").GetInt32());
        }

        Assert.Contains("setoption name UCI_LimitStrength value true", factory.FakeStockfish.EmittedUciCommands);
        Assert.Contains("setoption name UCI_Elo value 1350", factory.FakeStockfish.EmittedUciCommands);
        Assert.Contains("setoption name UCI_Elo value 1800", factory.FakeStockfish.EmittedUciCommands);
        Assert.Contains("setoption name UCI_Elo value 2600", factory.FakeStockfish.EmittedUciCommands);
        Assert.Contains("setoption name UCI_LimitStrength value false", factory.FakeStockfish.EmittedUciCommands);
        Assert.Contains("setoption name UCI_Elo value 1975", factory.FakeStockfish.EmittedUciCommands);
        Assert.Contains("setoption name Skill Level value 11", factory.FakeStockfish.EmittedUciCommands);

        // =========================================================================
        // STEP 6: Run POST /api/games/{id}/analyze?depth=12 -> wait for Batch Deep Review
        //         -> verify 10-tier classifications, Accuracy %, Estimated ELO & Summary Badges
        // =========================================================================
        factory.FakeStockfish.ExactHandler = (fen, depth, multiPv, ct) =>
        {
            if (string.Equals(fen, AfterBc5Fen, StringComparison.Ordinal))
            {
                // Simulate a sharp swing on the final move so non-book tiers & accuracy are exercised.
                return Task.FromResult(new AnalysisResult
                {
                    Fen = fen,
                    Evaluation = 280,
                    BestMoves =
                    [
                        new MoveInfo { Move = "c2c3", Score = 280, Depth = depth },
                        new MoveInfo { Move = "d2d3", Score = 120, Depth = depth }
                    ]
                });
            }

            var activeBlack = fen.Contains(" b ", StringComparison.Ordinal);
            return Task.FromResult(new AnalysisResult
            {
                Fen = fen,
                Evaluation = 25,
                BestMoves =
                [
                    new MoveInfo { Move = activeBlack ? "e7e5" : "e2e4", Score = activeBlack ? -25 : 25, Depth = depth },
                    new MoveInfo { Move = activeBlack ? "c7c5" : "d2d4", Score = activeBlack ? -10 : 10, Depth = depth }
                ]
            });
        };

        var startReviewResp = await client.PostAsync($"/api/games/{game1Id}/analyze?depth=12", null);
        Assert.Equal(HttpStatusCode.Accepted, startReviewResp.StatusCode);

        var batchService = factory.Services.GetRequiredService<BatchGameReviewService>();
        using (var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            var finalProgress = await batchService.WaitForCompletionAsync(game1Id, waitCts.Token);
            Assert.NotNull(finalProgress);
            Assert.Equal("completed", finalProgress.Status);
            Assert.Equal(100.0, finalProgress.PercentComplete);
        }

        var reviewedGame = await client.GetFromJsonAsync<ArchivedGameDetail>($"/api/games/{game1Id}");
        Assert.NotNull(reviewedGame);
        Assert.True(reviewedGame.Summary.IsDeepReviewed);
        Assert.Equal(12, reviewedGame.Summary.ReviewDepth);
        Assert.InRange(reviewedGame.Summary.WhiteAccuracyPercent, 1.0, 100.0);
        Assert.InRange(reviewedGame.Summary.BlackAccuracyPercent, 1.0, 100.0);
        Assert.NotNull(reviewedGame.Summary.EstimatedWhiteElo);
        Assert.NotNull(reviewedGame.Summary.EstimatedBlackElo);
        Assert.InRange(reviewedGame.Summary.EstimatedWhiteElo!.Value, 400, 3200);
        Assert.InRange(reviewedGame.Summary.EstimatedBlackElo!.Value, 400, 3200);
        Assert.Equal(6, reviewedGame.Summary.Counts.Total);
        Assert.True(reviewedGame.WhiteCounts.Total == 3 && reviewedGame.BlackCounts.Total == 3);
        Assert.True(reviewedGame.Summary.Counts.Book >= 1);
        Assert.All(reviewedGame.Moves, m =>
        {
            Assert.NotEqual("Unknown", m.Classification);
            Assert.Null(m.CoachExplanation);
        });
        Assert.Contains("{[%eval", reviewedGame.Pgn);

        // =========================================================================
        // STEP 7: GET /api/games/{id}/pgn -> POST /api/games/import-pgn round-trip
        //         -> POST /api/games/sandbox-analyze leaves live /api/analyze/latest UNTOUCHED
        //         -> DELETE /api/games/{id} removes cleanly
        // =========================================================================
        var exportResp = await client.GetAsync($"/api/games/{game1Id}/pgn");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var exportedPgn = await exportResp.Content.ReadAsStringAsync();
        Assert.Contains("[White \"MagnusE2E\"]", exportedPgn);
        Assert.Contains("[Black \"HikaruE2E\"]", exportedPgn);
        Assert.Contains("1. e4", exportedPgn);

        var reimportResp = await client.PostAsJsonAsync("/api/games/import-pgn", new PgnImportRequest
        {
            Pgn = exportedPgn,
            Platform = "pgn"
        });
        Assert.Equal(HttpStatusCode.Created, reimportResp.StatusCode);
        var reimported = await reimportResp.Content.ReadFromJsonAsync<ArchivedGameDetail>();
        Assert.NotNull(reimported);
        var reimportedId = reimported.Summary.GameId;
        Assert.NotEqual(game1Id, reimportedId);
        Assert.Equal(6, reimported.Moves.Count);
        Assert.Equal("MagnusE2E", reimported.Summary.WhitePlayer.Username);
        Assert.Equal("HikaruE2E", reimported.Summary.BlackPlayer.Username);

        // Snapshot live /api/analyze/latest BEFORE sandbox-analyze.
        var latestBeforeSandbox = await client.GetFromJsonAsync<AnalysisResult>("/api/analyze/latest");
        Assert.NotNull(latestBeforeSandbox);
        var liveFenBeforeSandbox = latestBeforeSandbox.Fen;
        var liveEvalBeforeSandbox = latestBeforeSandbox.Evaluation;

        var sandboxResp = await client.PostAsJsonAsync("/api/games/sandbox-analyze", new SandboxAnalyzeRequest
        {
            Fen = SandboxFen,
            Depth = 14,
            MultiPv = 3,
            IncludeThreat = true
        });
        Assert.Equal(HttpStatusCode.OK, sandboxResp.StatusCode);
        var sandboxResult = await sandboxResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(sandboxResult);
        Assert.Equal(SandboxFen, sandboxResult.Fen);
        Assert.NotEmpty(sandboxResult.BestMoves);
        Assert.Equal("f6e4", sandboxResult.ThreatMove);

        // Live /api/analyze/latest MUST be 100% untouched by sandbox-analyze!
        var latestAfterSandbox = await client.GetFromJsonAsync<AnalysisResult>("/api/analyze/latest");
        Assert.NotNull(latestAfterSandbox);
        Assert.Equal(liveFenBeforeSandbox, latestAfterSandbox.Fen);
        Assert.Equal(liveEvalBeforeSandbox, latestAfterSandbox.Evaluation);

        // Clean delete of Game 1 and re-imported game.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/games/{game1Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/games/{game1Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/games/{reimportedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/games/{reimportedId}")).StatusCode);
    }

    private static HttpRequestMessage CreateExtensionAnalyzeRequest(object payload)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/analyze")
        {
            Content = JsonContent.Create(payload)
        };
        req.Headers.Add(AnalysisStateService.ClientHeaderName, AnalysisStateService.ExtensionClientValue);
        req.Headers.Add(AnalysisStateService.ExtensionVersionHeaderName, "2.0.0");
        return req;
    }
}
