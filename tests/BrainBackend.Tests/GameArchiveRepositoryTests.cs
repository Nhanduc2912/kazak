using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class GameArchiveRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly GameArchiveRepository _repo;

    public GameArchiveRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"kazak-archive-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "games.db");
        _repo = new GameArchiveRepository(NullLogger<GameArchiveRepository>.Instance, _dbPath);
    }

    public void Dispose()
    {
        _repo.Dispose();
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private static ArchivedGameDetail CreateSampleGame(
        string gameId,
        string platform = "chess.com",
        string white = "MagnusCarlsen",
        string black = "Hikaru",
        string eco = "C50",
        string opening = "Italian Game",
        DateTime? startedAtUtc = null,
        string? externalGameId = null)
    {
        var started = startedAtUtc ?? new DateTime(2026, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        var whiteCounts = new TenTierCounts { Book = 1, Best = 1, Brilliant = 1 };
        var blackCounts = new TenTierCounts { Book = 1, Blunder = 1 };

        return new ArchivedGameDetail
        {
            Summary = new ArchivedGameSummary
            {
                GameId = gameId,
                Platform = platform,
                ExternalGameId = externalGameId,
                StartedAtUtc = started,
                EndedAtUtc = started.AddMinutes(10),
                WhitePlayer = new PlayerProfile { Username = white, Rating = 2850, Platform = platform },
                BlackPlayer = new PlayerProfile { Username = black, Rating = 2800, Platform = platform },
                UserColor = "w",
                Result = "1-0",
                TimeControl = "180+0",
                OpeningEco = eco,
                OpeningName = opening,
                TotalPlies = 2,
                WhiteAccuracyPercent = 94.5,
                BlackAccuracyPercent = 78.2,
                UserAccuracyPercent = 94.5,
                AverageCentipawnLoss = 14.3,
                EstimatedWhiteElo = 2780,
                EstimatedBlackElo = 2250,
                IsDeepReviewed = true,
                ReviewDepth = 14,
                Counts = TenTierCounts.Combine(whiteCounts, blackCounts)
            },
            Pgn = "[Event \"Chess.com Game\"]\n\n1. e4 e5 1-0",
            WhiteCounts = whiteCounts,
            BlackCounts = blackCounts,
            Moves =
            [
                new ArchivedGameMove
                {
                    Ply = 1,
                    MoveNumber = 1,
                    Color = "w",
                    FenBefore = PgnService.StandardStartFen,
                    FenAfter = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1",
                    PlayedMoveUci = "e2e4",
                    PlayedMoveSan = "e4",
                    BestMoveUci = "e2e4",
                    BestMoveSan = "e4",
                    EvalBeforeCp = 25,
                    EvalAfterCp = 30,
                    DeltaCp = 5,
                    MoveAccuracyPercent = 100.0,
                    Classification = EvaluationService.TierBook,
                    TopLines = [new MoveInfo { Move = "e2e4", San = "e4", Score = 25, Depth = 14 }],
                    IsKeyMoment = false
                },
                new ArchivedGameMove
                {
                    Ply = 2,
                    MoveNumber = 1,
                    Color = "b",
                    FenBefore = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1",
                    FenAfter = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2",
                    PlayedMoveUci = "e7e5",
                    PlayedMoveSan = "e5",
                    BestMoveUci = "c7c5",
                    BestMoveSan = "c5",
                    EvalBeforeCp = 30,
                    EvalAfterCp = 35,
                    DeltaCp = -5,
                    MoveAccuracyPercent = 99.2,
                    Classification = EvaluationService.TierBest,
                    TopLines =
                    [
                        new MoveInfo { Move = "c7c5", San = "c5", Score = -20, Depth = 14 },
                        new MoveInfo { Move = "e7e5", San = "e5", Score = -35, Depth = 14 }
                    ],
                    IsKeyMoment = true
                }
            ],
            KeyMoments =
            [
                new ReviewKeyMoment
                {
                    MoveIndex = 2,
                    Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2",
                    EvalAfterCp = 35,
                    DeltaCp = -5,
                    Classification = EvaluationService.TierBest,
                    SuggestedMove = "c7c5",
                    SuggestedSan = "c5"
                }
            ]
        };
    }

    [Fact]
    public void ResolveDefaultDatabasePath_HonorsEnvPriorityAndOsDefaults()
    {
        var explicitDb = GameArchiveRepository.ResolveDefaultDatabasePath(
            dbPathEnvOverride: @"C:\custom\my_games.db",
            dataDirEnvOverride: @"C:\data");
        Assert.Equal(@"C:\custom\my_games.db", explicitDb);

        var dataDirDb = GameArchiveRepository.ResolveDefaultDatabasePath(
            dbPathEnvOverride: string.Empty,
            dataDirEnvOverride: @"C:\kazak-data");
        Assert.Equal(Path.Combine(@"C:\kazak-data", "games.db"), dataDirDb);

        var winDb = GameArchiveRepository.ResolveDefaultDatabasePath(
            dbPathEnvOverride: string.Empty,
            dataDirEnvOverride: string.Empty,
            isWindowsOverride: true,
            localAppDataOverride: @"C:\Users\Test\AppData\Local");
        Assert.Equal(Path.Combine(@"C:\Users\Test\AppData\Local", "kazak", "games.db"), winDb);

        var linuxDb = GameArchiveRepository.ResolveDefaultDatabasePath(
            dbPathEnvOverride: string.Empty,
            dataDirEnvOverride: string.Empty,
            isWindowsOverride: false,
            xdgDataHomeOverride: "/home/test/.local/share");
        Assert.Equal(Path.Combine("/home/test/.local/share", "kazak", "games.db"), linuxDb);
    }

    [Fact]
    public async Task SaveGetUpdateDelete_RoundTripsFullGameDetailAndMoves()
    {
        var game = CreateSampleGame("g-crud-1", externalGameId: "998877");
        await _repo.SaveOrUpdateGameAsync(game);

        var loaded = await _repo.GetGameDetailAsync("g-crud-1");
        Assert.NotNull(loaded);
        Assert.Equal("g-crud-1", loaded.Summary.GameId);
        Assert.Equal("chess.com", loaded.Summary.Platform);
        Assert.Equal("998877", loaded.Summary.ExternalGameId);
        Assert.Equal("MagnusCarlsen", loaded.Summary.WhitePlayer.Username);
        Assert.Equal("https://www.chess.com/member/MagnusCarlsen", loaded.Summary.WhitePlayer.ProfileUrl);
        Assert.Equal(2850, loaded.Summary.WhitePlayer.Rating);
        Assert.Equal("Hikaru", loaded.Summary.BlackPlayer.Username);
        Assert.Equal(94.5, loaded.Summary.WhiteAccuracyPercent);
        Assert.Equal(78.2, loaded.Summary.BlackAccuracyPercent);
        Assert.Equal(2780, loaded.Summary.EstimatedWhiteElo);
        Assert.Equal(2250, loaded.Summary.EstimatedBlackElo);
        Assert.True(loaded.Summary.IsDeepReviewed);
        Assert.Equal(14, loaded.Summary.ReviewDepth);
        Assert.Equal(1, loaded.WhiteCounts.Brilliant);
        Assert.Equal(1, loaded.BlackCounts.Blunder);
        Assert.Equal(2, loaded.Moves.Count);
        Assert.Equal("e2e4", loaded.Moves[0].PlayedMoveUci);
        Assert.Equal(2, loaded.Moves[1].TopLines.Count);
        Assert.Single(loaded.KeyMoments);

        // Find by external ID
        var byExt = await _repo.FindByExternalIdAsync("chess.com", "998877");
        Assert.NotNull(byExt);
        Assert.Equal("g-crud-1", byExt.Summary.GameId);

        // Update existing game (replaces moves cleanly)
        loaded.Summary.Result = "1/2-1/2";
        loaded.Moves.RemoveAt(1);
        loaded.Summary.TotalPlies = 1;
        await _repo.SaveOrUpdateGameAsync(loaded);

        var updated = await _repo.GetGameDetailAsync("g-crud-1");
        Assert.NotNull(updated);
        Assert.Equal("1/2-1/2", updated.Summary.Result);
        Assert.Single(updated.Moves);

        // Delete game
        Assert.True(await _repo.DeleteGameAsync("g-crud-1"));
        Assert.False(await _repo.DeleteGameAsync("g-crud-1"));
        Assert.Null(await _repo.GetGameDetailAsync("g-crud-1"));
    }

    [Fact]
    public async Task SearchGamesAsync_FiltersByQueryPlatformOpeningAndOrdersNewestFirst()
    {
        var baseTime = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        await _repo.SaveOrUpdateGameAsync(CreateSampleGame("g-1", "chess.com", "Alice", "Bob", "B20", "Sicilian Defense", baseTime));
        await _repo.SaveOrUpdateGameAsync(CreateSampleGame("g-2", "lichess", "Charlie", "Alice", "C50", "Italian Game", baseTime.AddHours(1)));
        await _repo.SaveOrUpdateGameAsync(CreateSampleGame("g-3", "lichess", "Dave_100%", "Eve", "D06", "Queen's Gambit", baseTime.AddHours(2)));

        // Ordering: newest first
        var all = await _repo.SearchGamesAsync(limit: 10);
        Assert.Equal(["g-3", "g-2", "g-1"], all.Select(g => g.GameId).ToArray());

        // Query by player name (case-insensitive)
        var aliceGames = await _repo.SearchGamesAsync(query: "alice");
        Assert.Equal(["g-2", "g-1"], aliceGames.Select(g => g.GameId).ToArray());

        // Platform filter
        var lichessGames = await _repo.SearchGamesAsync(platform: "lichess");
        Assert.Equal(["g-3", "g-2"], lichessGames.Select(g => g.GameId).ToArray());

        // Opening filter by ECO and by name
        var sicilian = await _repo.SearchGamesAsync(opening: "B20");
        Assert.Single(sicilian);
        Assert.Equal("g-1", sicilian[0].GameId);

        var gambit = await _repo.SearchGamesAsync(opening: "Gambit");
        Assert.Single(gambit);
        Assert.Equal("g-3", gambit[0].GameId);

        // Literal LIKE wildcard escaping (% and _)
        var wildcardUser = await _repo.SearchGamesAsync(query: "100%");
        Assert.Single(wildcardUser);
        Assert.Equal("g-3", wildcardUser[0].GameId);

        // Limit enforcement
        var top1 = await _repo.SearchGamesAsync(limit: 1);
        Assert.Single(top1);
        Assert.Equal("g-3", top1[0].GameId);
    }

    [Fact]
    public async Task ConcurrentWrites_SucceedWithoutLockFailuresOrCorruption()
    {
        var tasks = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            var g = CreateSampleGame(
                $"g-concurrent-{i:D2}",
                platform: i % 2 == 0 ? "chess.com" : "lichess",
                white: $"PlayerW{i}",
                black: $"PlayerB{i}",
                startedAtUtc: new DateTime(2026, 6, 1, 0, i, 0, DateTimeKind.Utc));
            await _repo.SaveOrUpdateGameAsync(g);
        }));

        await Task.WhenAll(tasks);

        var saved = await _repo.SearchGamesAsync(limit: 50);
        Assert.Equal(20, saved.Count);
    }

    [Fact]
    public async Task Dispose_ReleasesSqliteFileLocksCleanly()
    {
        var isolatedDir = Path.Combine(Path.GetTempPath(), $"kazak-lock-check-{Guid.NewGuid():N}");
        var isolatedDb = Path.Combine(isolatedDir, "games.db");

        using (var repo = new GameArchiveRepository(NullLogger<GameArchiveRepository>.Instance, isolatedDb))
        {
            await repo.SaveOrUpdateGameAsync(CreateSampleGame("g-lock-1"));
            var loaded = await repo.GetGameDetailAsync("g-lock-1");
            Assert.NotNull(loaded);
        }

        // File must be deletable immediately after Dispose() (no leaked SQLite handles).
        Directory.Delete(isolatedDir, recursive: true);
        Assert.False(Directory.Exists(isolatedDir));
    }
}
