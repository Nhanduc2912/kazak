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

public class GamesControllerTests
{
    private const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string AfterE4Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string AfterE5Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2";
    private const string AfterNf3Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R b KQkq - 1 2";

    private sealed class FakeGamesStockfish : IStockfishService
    {
        public bool IsAlive { get; set; } = true;
        public bool IsRestarting { get; set; }
        public Func<string, int, int, CancellationToken, Task<AnalysisResult>>? ExactHandler { get; set; }
        public string? ThreatMoveResponse { get; set; } = "d7d5";

        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => Task.FromResult<List<MoveInfo>?>(
            [
                new MoveInfo { Move = "e2e4", Score = 25, Depth = 12 },
                new MoveInfo { Move = "d2d4", Score = 15, Depth = 12 }
            ]);

        public Task<string?> AnalyzeThreatAsync(string fen, CancellationToken ct = default)
            => Task.FromResult(ThreatMoveResponse);

        public Task<AnalysisResult> AnalyzePositionExactAsync(string fen, int depth, int multiPv = 3, CancellationToken ct = default)
        {
            if (ExactHandler != null)
                return ExactHandler(fen, depth, multiPv, ct);

            var activeBlack = fen.Contains(" b ", StringComparison.Ordinal);
            var move = activeBlack ? "e7e5" : "e2e4";
            return Task.FromResult(new AnalysisResult
            {
                Fen = fen,
                Evaluation = 30,
                BestMoves =
                [
                    new MoveInfo { Move = move, Score = activeBlack ? -30 : 30, Depth = depth }
                ]
            });
        }

        public object GetDiagnostics() => new { alive = IsAlive };
    }

    private sealed class IsolatedGamesFactory : WebApplicationFactory<Program>
    {
        private readonly string _tempDir;
        private readonly string _settingsPath;
        private readonly string _dbPath;
        private GameArchiveRepository? _repo;

        public FakeGamesStockfish FakeStockfish { get; } = new();

        public IsolatedGamesFactory()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"kazak-games-api-{Guid.NewGuid():N}");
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
    public async Task AllGamesEndpoints_ImportListDetailPgnAnalyzeCancelDelete_WorkEndToEnd()
    {
        using var factory = new IsolatedGamesFactory();
        using var client = factory.CreateClient();

        // 1. POST /api/games/import-pgn (invalid -> 400)
        var badImport = await client.PostAsJsonAsync("/api/games/import-pgn", new { pgn = "not valid pgn" });
        Assert.Equal(HttpStatusCode.BadRequest, badImport.StatusCode);

        // 1b. POST /api/games/import-pgn (valid -> 201 Created)
        const string samplePgn = """
            [Event "Rated Blitz"]
            [Site "https://lichess.org/QwEr1234"]
            [Date "2026.05.05"]
            [White "Nhanduc"]
            [Black "Opponent42"]
            [WhiteElo "1900"]
            [BlackElo "1880"]
            [Result "1-0"]

            1. e4 e5 2. Nf3 Nc6 3. Bc4 Bc5 1-0
            """;

        var importResp = await client.PostAsJsonAsync("/api/games/import-pgn", new
        {
            pgn = samplePgn,
            title = "Friendly Italian"
        });
        Assert.Equal(HttpStatusCode.Created, importResp.StatusCode);

        var imported = await importResp.Content.ReadFromJsonAsync<ArchivedGameDetail>();
        Assert.NotNull(imported);
        var gameId = imported.Summary.GameId;
        Assert.False(string.IsNullOrWhiteSpace(gameId));
        Assert.Equal("lichess", imported.Summary.Platform);
        Assert.Equal(6, imported.Moves.Count);

        // 2. GET /api/games?q=&platform=&opening=&limit=50
        var listResp = await client.GetAsync("/api/games?q=Nhanduc&platform=lichess&limit=10");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var list = await listResp.Content.ReadFromJsonAsync<List<ArchivedGameSummary>>();
        Assert.NotNull(list);
        Assert.Single(list);
        Assert.Equal(gameId, list[0].GameId);

        // 3. GET /api/games/{id}
        var detailResp = await client.GetAsync($"/api/games/{gameId}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detail = await detailResp.Content.ReadFromJsonAsync<ArchivedGameDetail>();
        Assert.NotNull(detail);
        Assert.Equal(6, detail.Moves.Count);

        var missingResp = await client.GetAsync("/api/games/missing-id");
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);

        // 4. GET /api/games/{id}/pgn
        var pgnResp = await client.GetAsync($"/api/games/{gameId}/pgn");
        Assert.Equal(HttpStatusCode.OK, pgnResp.StatusCode);
        Assert.Equal("text/plain", pgnResp.Content.Headers.ContentType?.MediaType);
        var exportedPgn = await pgnResp.Content.ReadAsStringAsync();
        Assert.Contains("[White \"Nhanduc\"]", exportedPgn);
        Assert.Contains("1. e4", exportedPgn);

        // 5. POST /api/games/{id}/analyze?depth=12 -> 202 Accepted
        var analyzeResp = await client.PostAsync($"/api/games/{gameId}/analyze?depth=12", null);
        Assert.Equal(HttpStatusCode.Accepted, analyzeResp.StatusCode);

        var batchService = factory.Services.GetRequiredService<BatchGameReviewService>();
        using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var finalProgress = await batchService.WaitForCompletionAsync(gameId, waitCts.Token);
        Assert.NotNull(finalProgress);
        Assert.Equal("completed", finalProgress.Status);

        var reviewedDetail = await client.GetFromJsonAsync<ArchivedGameDetail>($"/api/games/{gameId}");
        Assert.NotNull(reviewedDetail);
        Assert.True(reviewedDetail.Summary.IsDeepReviewed);
        Assert.Equal(12, reviewedDetail.Summary.ReviewDepth);
        Assert.NotNull(reviewedDetail.Summary.EstimatedWhiteElo);
        Assert.NotNull(reviewedDetail.Summary.EstimatedBlackElo);

        // 6. DELETE /api/games/{id}/analyze (cancel active review)
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.FakeStockfish.ExactHandler = async (fen, depth, multiPv, ct) =>
        {
            entered.TrySetResult();
            await gate.Task.WaitAsync(ct);
            return new AnalysisResult { Fen = fen, Evaluation = 0, BestMoves = [new MoveInfo { Move = "e2e4", Score = 0, Depth = depth }] };
        };

        var startAgain = await client.PostAsync($"/api/games/{gameId}/analyze?depth=14", null);
        Assert.Equal(HttpStatusCode.Accepted, startAgain.StatusCode);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var cancelResp = await client.DeleteAsync($"/api/games/{gameId}/analyze");
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        using var cancelJson = JsonDocument.Parse(await cancelResp.Content.ReadAsStringAsync());
        Assert.True(cancelJson.RootElement.GetProperty("cancelled").GetBoolean());

        using var cancelWaitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var cancelledProgress = await batchService.WaitForCompletionAsync(gameId, cancelWaitCts.Token);
        Assert.Equal("cancelled", cancelledProgress?.Status);

        // 7. DELETE /api/games/{id}
        var deleteResp = await client.DeleteAsync($"/api/games/{gameId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        var afterDelete = await client.GetAsync($"/api/games/{gameId}");
        Assert.Equal(HttpStatusCode.NotFound, afterDelete.StatusCode);
    }

    [Fact]
    public async Task SandboxAnalyze_AnalyzesPositionWithThreatAndOpeningWithoutMutatingLiveState()
    {
        using var factory = new IsolatedGamesFactory();
        using var client = factory.CreateClient();

        // Prime live AnalysisStateService with StartFen
        var liveResp = await client.PostAsJsonAsync("/api/analyze", new AnalysisRequest
        {
            Fen = StartFen,
            IsWhiteBottom = true
        });
        Assert.Equal(HttpStatusCode.OK, liveResp.StatusCode);

        var liveBefore = await client.GetFromJsonAsync<AnalysisResult>("/api/analyze/latest");
        Assert.NotNull(liveBefore);
        Assert.Equal(StartFen, liveBefore.Fen);

        // Run sandbox-analyze on a completely different position
        var sandboxResp = await client.PostAsJsonAsync("/api/games/sandbox-analyze", new SandboxAnalyzeRequest
        {
            Fen = AfterE4Fen,
            Depth = 15,
            MultiPv = 3,
            IncludeThreat = true
        });
        Assert.Equal(HttpStatusCode.OK, sandboxResp.StatusCode);

        var sandboxResult = await sandboxResp.Content.ReadFromJsonAsync<AnalysisResult>();
        Assert.NotNull(sandboxResult);
        Assert.Equal(AfterE4Fen, sandboxResult.Fen);
        Assert.NotEmpty(sandboxResult.BestMoves);
        Assert.Equal("d7d5", sandboxResult.ThreatMove);

        // Verify live AnalysisStateService was NOT mutated!
        var liveAfter = await client.GetFromJsonAsync<AnalysisResult>("/api/analyze/latest");
        Assert.NotNull(liveAfter);
        Assert.Equal(StartFen, liveAfter.Fen);

        // Invalid FEN returns 400
        var invalidSandbox = await client.PostAsJsonAsync("/api/games/sandbox-analyze", new SandboxAnalyzeRequest
        {
            Fen = "invalid-fen"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidSandbox.StatusCode);
    }

    [Fact]
    public async Task LiveAnalyze_AutoArchivesIntoSqliteOnIsNewGameDecisiveResultAndReset()
    {
        using var factory = new IsolatedGamesFactory();
        using var client = factory.CreateClient();

        // Game 1: play 3 positions, then signal isNewGame=true -> Game 1 must be auto-archived!
        var g1Meta = new
        {
            platform = "chess.com",
            externalGameId = "live-game-001",
            whitePlayer = new { username = "HeroWhite", rating = 1750 },
            blackPlayer = new { username = "VillainBlack", rating = 1740 },
            userColor = "w",
            gameResult = "*",
            timeControl = "300+0",
            isNewGame = false
        };

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = StartFen,
            isWhiteBottom = true,
            gameMeta = g1Meta
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterE4Fen,
            isWhiteBottom = true,
            gameMeta = g1Meta
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterE5Fen,
            isWhiteBottom = true,
            gameMeta = g1Meta
        })).StatusCode);

        // Start Game 2 with isNewGame=true -> archives Game 1 automatically!
        var g2StartResp = await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = StartFen,
            isWhiteBottom = false,
            gameMeta = new
            {
                platform = "lichess",
                externalGameId = "AbCd9999",
                whitePlayer = new { username = "LichessW", rating = 2000 },
                blackPlayer = new { username = "LichessB", rating = 2010 },
                userColor = "b",
                gameResult = "*",
                timeControl = "180+2",
                isNewGame = true
            }
        });
        Assert.Equal(HttpStatusCode.OK, g2StartResp.StatusCode);

        // Check Game 1 is now in SQLite archive
        var gamesAfterNewGame = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(gamesAfterNewGame);
        Assert.Single(gamesAfterNewGame);
        Assert.Equal("chess.com", gamesAfterNewGame[0].Platform);
        Assert.Equal("live-game-001", gamesAfterNewGame[0].ExternalGameId);
        Assert.Equal("HeroWhite", gamesAfterNewGame[0].WhitePlayer.Username);
        Assert.Equal(2, gamesAfterNewGame[0].TotalPlies);

        var g1Detail = await client.GetFromJsonAsync<ArchivedGameDetail>($"/api/games/{gamesAfterNewGame[0].GameId}");
        Assert.NotNull(g1Detail);
        Assert.Equal("e2e4", g1Detail.Moves[0].PlayedMoveUci);
        Assert.Equal("e4", g1Detail.Moves[0].PlayedMoveSan);
        Assert.Equal("e7e5", g1Detail.Moves[1].PlayedMoveUci);
        Assert.Equal("e5", g1Detail.Moves[1].PlayedMoveSan);

        // Game 2 reaches a decisive result ("0-1") -> auto-archives immediately!
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/analyze", new
        {
            fen = AfterE4Fen,
            isWhiteBottom = false,
            gameMeta = new
            {
                platform = "lichess",
                externalGameId = "AbCd9999",
                whitePlayer = new { username = "LichessW", rating = 2000 },
                blackPlayer = new { username = "LichessB", rating = 2010 },
                userColor = "b",
                gameResult = "0-1",
                timeControl = "180+2",
                isNewGame = false
            }
        })).StatusCode);

        var gamesAfterDecisive = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(gamesAfterDecisive);
        Assert.Equal(2, gamesAfterDecisive.Count);
        Assert.Contains(gamesAfterDecisive, g => g.ExternalGameId == "AbCd9999" && g.Result == "0-1");

        // Start Game 3 via reset -> play 2 moves -> call POST /api/analyze/reset -> archives Game 3!
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/analyze/reset", null)).StatusCode);

        var g3Meta = new
        {
            platform = "chess.com",
            externalGameId = "live-game-003",
            whitePlayer = new { username = "ResetWhite", rating = 1500 },
            blackPlayer = new { username = "ResetBlack", rating = 1520 },
            userColor = "w",
            gameResult = "*",
            isNewGame = false
        };

        await client.PostAsJsonAsync("/api/analyze", new { fen = StartFen, isWhiteBottom = true, gameMeta = g3Meta });
        await client.PostAsJsonAsync("/api/analyze", new { fen = AfterE4Fen, isWhiteBottom = true, gameMeta = g3Meta });
        await client.PostAsJsonAsync("/api/analyze", new { fen = AfterE5Fen, isWhiteBottom = true, gameMeta = g3Meta });
        await client.PostAsJsonAsync("/api/analyze", new { fen = AfterNf3Fen, isWhiteBottom = true, gameMeta = g3Meta });

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/analyze/reset", null)).StatusCode);

        var gamesAfterReset = await client.GetFromJsonAsync<List<ArchivedGameSummary>>("/api/games");
        Assert.NotNull(gamesAfterReset);
        Assert.Contains(gamesAfterReset, g => g.ExternalGameId == "live-game-003" && g.TotalPlies == 3);
    }
}
