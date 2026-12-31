using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BrainBackend.Hubs;
using BrainBackend.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace BrainBackend.Services;

/// <summary>
/// Local SQLite implementation of <see cref="IGameArchiveRepository"/> storing games in
/// &lt;UserDataDir&gt;/games.db (honoring KAZAK_GAMES_DB_PATH, KAZAK_DATA_DIR, and OS data dirs).
/// Uses WAL mode, foreign keys, indexed search columns, and pool cleanup on dispose.
/// </summary>
public sealed class GameArchiveRepository : IGameArchiveRepository
{
    public const string GamesDbPathEnvVar = "KAZAK_GAMES_DB_PATH";
    public const int MinSearchLimit = 1;
    public const int MaxSearchLimit = 500;
    public const int DefaultSearchLimit = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly ILogger<GameArchiveRepository> _logger;
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private bool _disposed;

    public string DatabasePath => _dbPath;

    public GameArchiveRepository(ILogger<GameArchiveRepository> logger, string? explicitDbPath = null)
    {
        _logger = logger;
        _dbPath = !string.IsNullOrWhiteSpace(explicitDbPath)
            ? explicitDbPath.Trim()
            : ResolveDefaultDatabasePath();

        var dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        InitializeSchema();
    }

    public static string ResolveDefaultDatabasePath(
        string? dbPathEnvOverride = null,
        string? dataDirEnvOverride = null,
        bool? isWindowsOverride = null,
        string? localAppDataOverride = null,
        string? xdgDataHomeOverride = null,
        string? userHomeOverride = null)
    {
        var explicitEnv = dbPathEnvOverride ?? Environment.GetEnvironmentVariable(GamesDbPathEnvVar);
        if (!string.IsNullOrWhiteSpace(explicitEnv))
            return explicitEnv.Trim();

        var userDataDir = SettingsService.ResolveUserDataDir(
            dataDirEnvOverride,
            isWindowsOverride,
            localAppDataOverride,
            xdgDataHomeOverride,
            userHomeOverride);
        return Path.Combine(userDataDir, "games.db");
    }

    private SqliteConnection OpenConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();

        return conn;
    }

    private void InitializeSchema()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;

            CREATE TABLE IF NOT EXISTS Games (
                GameId TEXT PRIMARY KEY,
                Platform TEXT NOT NULL DEFAULT 'unknown',
                ExternalGameId TEXT NULL,
                StartedAtUtc TEXT NOT NULL,
                EndedAtUtc TEXT NULL,
                WhiteName TEXT NOT NULL DEFAULT '',
                WhiteRating INTEGER NULL,
                WhiteProfileUrl TEXT NULL,
                BlackName TEXT NOT NULL DEFAULT '',
                BlackRating INTEGER NULL,
                BlackProfileUrl TEXT NULL,
                UserColor TEXT NOT NULL DEFAULT 'w',
                Result TEXT NOT NULL DEFAULT '*',
                TimeControl TEXT NULL,
                EcoCode TEXT NULL,
                OpeningName TEXT NULL,
                TotalPlies INTEGER NOT NULL DEFAULT 0,
                WhiteAccuracyPercent REAL NOT NULL DEFAULT 0,
                BlackAccuracyPercent REAL NOT NULL DEFAULT 0,
                UserAccuracyPercent REAL NOT NULL DEFAULT 0,
                AverageCentipawnLoss REAL NOT NULL DEFAULT 0,
                EstimatedWhiteElo INTEGER NULL,
                EstimatedBlackElo INTEGER NULL,
                IsDeepReviewed INTEGER NOT NULL DEFAULT 0,
                ReviewDepth INTEGER NULL,
                Pgn TEXT NULL,
                CountsJson TEXT NOT NULL DEFAULT '{}',
                WhiteCountsJson TEXT NOT NULL DEFAULT '{}',
                BlackCountsJson TEXT NOT NULL DEFAULT '{}',
                KeyMomentsJson TEXT NOT NULL DEFAULT '[]'
            );

            CREATE TABLE IF NOT EXISTS GameMoves (
                GameId TEXT NOT NULL,
                Ply INTEGER NOT NULL,
                MoveNumber INTEGER NOT NULL,
                Color TEXT NOT NULL,
                FenBefore TEXT NOT NULL,
                FenAfter TEXT NOT NULL,
                PlayedMoveUci TEXT NOT NULL,
                PlayedMoveSan TEXT NULL,
                BestMoveUci TEXT NULL,
                BestMoveSan TEXT NULL,
                EvalBeforeCp INTEGER NOT NULL DEFAULT 0,
                EvalAfterCp INTEGER NOT NULL DEFAULT 0,
                DeltaCp INTEGER NOT NULL DEFAULT 0,
                MoveAccuracyPercent REAL NOT NULL DEFAULT 0,
                Classification TEXT NOT NULL DEFAULT 'Unknown',
                CoachExplanation TEXT NULL,
                TopLinesJson TEXT NOT NULL DEFAULT '[]',
                IsKeyMoment INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (GameId, Ply),
                FOREIGN KEY (GameId) REFERENCES Games(GameId) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_Games_StartedAtUtc ON Games(StartedAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_Games_WhiteName ON Games(WhiteName COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS IX_Games_BlackName ON Games(BlackName COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS IX_Games_EcoCode ON Games(EcoCode COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS IX_Games_Platform ON Games(Platform COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS IX_Games_External ON Games(Platform COLLATE NOCASE, ExternalGameId);
            """;
        cmd.ExecuteNonQuery();

        _logger.LogInformation("[GameArchiveRepository] SQLite archive initialized at {Path}", _dbPath);
    }

    public async Task<IReadOnlyList<ArchivedGameSummary>> SearchGamesAsync(
        string? query = null,
        string? platform = null,
        string? opening = null,
        int limit = DefaultSearchLimit,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var clampedLimit = Math.Clamp(limit, MinSearchLimit, MaxSearchLimit);

        await using var conn = OpenConnection();
        await using var cmd = conn.CreateCommand();

        var clauses = new List<string>();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var pattern = $"%{EscapeLike(query.Trim())}%";
            clauses.Add("""
                (WhiteName LIKE @Query ESCAPE '\' COLLATE NOCASE
                 OR BlackName LIKE @Query ESCAPE '\' COLLATE NOCASE
                 OR OpeningName LIKE @Query ESCAPE '\' COLLATE NOCASE
                 OR EcoCode LIKE @Query ESCAPE '\' COLLATE NOCASE
                 OR ExternalGameId LIKE @Query ESCAPE '\' COLLATE NOCASE
                 OR GameId LIKE @Query ESCAPE '\' COLLATE NOCASE)
                """);
            cmd.Parameters.AddWithValue("@Query", pattern);
        }

        if (!string.IsNullOrWhiteSpace(platform) &&
            !platform.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            clauses.Add("Platform = @Platform COLLATE NOCASE");
            cmd.Parameters.AddWithValue("@Platform", PlayerProfile.NormalizePlatform(platform));
        }

        if (!string.IsNullOrWhiteSpace(opening))
        {
            var openingPattern = $"%{EscapeLike(opening.Trim())}%";
            clauses.Add("""
                (EcoCode LIKE @Opening ESCAPE '\' COLLATE NOCASE
                 OR OpeningName LIKE @Opening ESCAPE '\' COLLATE NOCASE)
                """);
            cmd.Parameters.AddWithValue("@Opening", openingPattern);
        }

        var whereSql = clauses.Count > 0 ? "WHERE " + string.Join(" AND ", clauses) : string.Empty;
        cmd.CommandText = $"""
            SELECT GameId, Platform, ExternalGameId, StartedAtUtc, EndedAtUtc,
                   WhiteName, WhiteRating, WhiteProfileUrl,
                   BlackName, BlackRating, BlackProfileUrl,
                   UserColor, Result, TimeControl, EcoCode, OpeningName,
                   TotalPlies, WhiteAccuracyPercent, BlackAccuracyPercent,
                   UserAccuracyPercent, AverageCentipawnLoss,
                   EstimatedWhiteElo, EstimatedBlackElo,
                   IsDeepReviewed, ReviewDepth, CountsJson
            FROM Games
            {whereSql}
            ORDER BY StartedAtUtc DESC, GameId DESC
            LIMIT @Limit;
            """;
        cmd.Parameters.AddWithValue("@Limit", clampedLimit);

        var results = new List<ArchivedGameSummary>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadSummary(reader));
        }

        return results;
    }

    public async Task<ArchivedGameDetail?> GetGameDetailAsync(string gameId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(gameId))
            return null;

        await using var conn = OpenConnection();
        return await ReadGameDetailInternalAsync(conn, gameId.Trim(), ct);
    }

    public async Task<ArchivedGameDetail?> FindByExternalIdAsync(
        string platform,
        string externalGameId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(platform) || string.IsNullOrWhiteSpace(externalGameId))
            return null;

        await using var conn = OpenConnection();
        await using var findCmd = conn.CreateCommand();
        findCmd.CommandText = """
            SELECT GameId
            FROM Games
            WHERE Platform = @Platform COLLATE NOCASE
              AND ExternalGameId = @ExternalGameId
            ORDER BY StartedAtUtc DESC
            LIMIT 1;
            """;
        findCmd.Parameters.AddWithValue("@Platform", PlayerProfile.NormalizePlatform(platform));
        findCmd.Parameters.AddWithValue("@ExternalGameId", externalGameId.Trim());

        var foundId = await findCmd.ExecuteScalarAsync(ct) as string;
        if (string.IsNullOrWhiteSpace(foundId))
            return null;

        return await ReadGameDetailInternalAsync(conn, foundId, ct);
    }

    public async Task SaveOrUpdateGameAsync(ArchivedGameDetail game, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(game.Summary);

        var snapshot = game.Clone();
        var s = snapshot.Summary;

        if (string.IsNullOrWhiteSpace(s.GameId))
        {
            s.GameId = $"game-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        }
        else
        {
            s.GameId = s.GameId.Trim();
        }

        s.Platform = PlayerProfile.NormalizePlatform(s.Platform);
        s.UserColor = string.Equals(s.UserColor, "b", StringComparison.OrdinalIgnoreCase) ? "b" : "w";
        s.Result = NormalizeResult(s.Result);
        s.StartedAtUtc = EnsureUtc(s.StartedAtUtc == default ? DateTime.UtcNow : s.StartedAtUtc);
        if (s.EndedAtUtc.HasValue)
            s.EndedAtUtc = EnsureUtc(s.EndedAtUtc.Value);

        s.WhitePlayer ??= new PlayerProfile();
        s.BlackPlayer ??= new PlayerProfile();
        s.WhitePlayer.Platform ??= s.Platform;
        s.BlackPlayer.Platform ??= s.Platform;
        s.WhitePlayer.Username = s.WhitePlayer.Username?.Trim() ?? string.Empty;
        s.BlackPlayer.Username = s.BlackPlayer.Username?.Trim() ?? string.Empty;
        s.WhitePlayer.ProfileUrl = PlayerProfile.SanitizeProfileUrl(s.WhitePlayer.ProfileUrl)
            ?? PlayerProfile.BuildSafeProfileUrl(s.Platform, s.WhitePlayer.Username);
        s.BlackPlayer.ProfileUrl = PlayerProfile.SanitizeProfileUrl(s.BlackPlayer.ProfileUrl)
            ?? PlayerProfile.BuildSafeProfileUrl(s.Platform, s.BlackPlayer.Username);

        if (s.TotalPlies <= 0 && snapshot.Moves.Count > 0)
            s.TotalPlies = snapshot.Moves.Count;

        var countsJson = JsonSerializer.Serialize(s.Counts ?? new TenTierCounts(), JsonOptions);
        var whiteCountsJson = JsonSerializer.Serialize(snapshot.WhiteCounts ?? new TenTierCounts(), JsonOptions);
        var blackCountsJson = JsonSerializer.Serialize(snapshot.BlackCounts ?? new TenTierCounts(), JsonOptions);
        var keyMomentsJson = JsonSerializer.Serialize(snapshot.KeyMoments ?? [], JsonOptions);

        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = OpenConnection();
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

            await using (var upsert = conn.CreateCommand())
            {
                upsert.Transaction = tx;
                upsert.CommandText = """
                    INSERT INTO Games (
                        GameId, Platform, ExternalGameId, StartedAtUtc, EndedAtUtc,
                        WhiteName, WhiteRating, WhiteProfileUrl,
                        BlackName, BlackRating, BlackProfileUrl,
                        UserColor, Result, TimeControl, EcoCode, OpeningName,
                        TotalPlies, WhiteAccuracyPercent, BlackAccuracyPercent,
                        UserAccuracyPercent, AverageCentipawnLoss,
                        EstimatedWhiteElo, EstimatedBlackElo,
                        IsDeepReviewed, ReviewDepth, Pgn,
                        CountsJson, WhiteCountsJson, BlackCountsJson, KeyMomentsJson
                    ) VALUES (
                        @GameId, @Platform, @ExternalGameId, @StartedAtUtc, @EndedAtUtc,
                        @WhiteName, @WhiteRating, @WhiteProfileUrl,
                        @BlackName, @BlackRating, @BlackProfileUrl,
                        @UserColor, @Result, @TimeControl, @EcoCode, @OpeningName,
                        @TotalPlies, @WhiteAccuracyPercent, @BlackAccuracyPercent,
                        @UserAccuracyPercent, @AverageCentipawnLoss,
                        @EstimatedWhiteElo, @EstimatedBlackElo,
                        @IsDeepReviewed, @ReviewDepth, @Pgn,
                        @CountsJson, @WhiteCountsJson, @BlackCountsJson, @KeyMomentsJson
                    )
                    ON CONFLICT(GameId) DO UPDATE SET
                        Platform = excluded.Platform,
                        ExternalGameId = excluded.ExternalGameId,
                        StartedAtUtc = excluded.StartedAtUtc,
                        EndedAtUtc = excluded.EndedAtUtc,
                        WhiteName = excluded.WhiteName,
                        WhiteRating = excluded.WhiteRating,
                        WhiteProfileUrl = excluded.WhiteProfileUrl,
                        BlackName = excluded.BlackName,
                        BlackRating = excluded.BlackRating,
                        BlackProfileUrl = excluded.BlackProfileUrl,
                        UserColor = excluded.UserColor,
                        Result = excluded.Result,
                        TimeControl = excluded.TimeControl,
                        EcoCode = excluded.EcoCode,
                        OpeningName = excluded.OpeningName,
                        TotalPlies = excluded.TotalPlies,
                        WhiteAccuracyPercent = excluded.WhiteAccuracyPercent,
                        BlackAccuracyPercent = excluded.BlackAccuracyPercent,
                        UserAccuracyPercent = excluded.UserAccuracyPercent,
                        AverageCentipawnLoss = excluded.AverageCentipawnLoss,
                        EstimatedWhiteElo = excluded.EstimatedWhiteElo,
                        EstimatedBlackElo = excluded.EstimatedBlackElo,
                        IsDeepReviewed = excluded.IsDeepReviewed,
                        ReviewDepth = excluded.ReviewDepth,
                        Pgn = excluded.Pgn,
                        CountsJson = excluded.CountsJson,
                        WhiteCountsJson = excluded.WhiteCountsJson,
                        BlackCountsJson = excluded.BlackCountsJson,
                        KeyMomentsJson = excluded.KeyMomentsJson;
                    """;

                upsert.Parameters.AddWithValue("@GameId", s.GameId);
                upsert.Parameters.AddWithValue("@Platform", s.Platform);
                upsert.Parameters.AddWithValue("@ExternalGameId", DbNullable(s.ExternalGameId));
                upsert.Parameters.AddWithValue("@StartedAtUtc", s.StartedAtUtc.ToString("O", CultureInfo.InvariantCulture));
                upsert.Parameters.AddWithValue("@EndedAtUtc", s.EndedAtUtc.HasValue ? s.EndedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
                upsert.Parameters.AddWithValue("@WhiteName", s.WhitePlayer.Username);
                upsert.Parameters.AddWithValue("@WhiteRating", DbNullable(s.WhitePlayer.Rating));
                upsert.Parameters.AddWithValue("@WhiteProfileUrl", DbNullable(s.WhitePlayer.ProfileUrl));
                upsert.Parameters.AddWithValue("@BlackName", s.BlackPlayer.Username);
                upsert.Parameters.AddWithValue("@BlackRating", DbNullable(s.BlackPlayer.Rating));
                upsert.Parameters.AddWithValue("@BlackProfileUrl", DbNullable(s.BlackPlayer.ProfileUrl));
                upsert.Parameters.AddWithValue("@UserColor", s.UserColor);
                upsert.Parameters.AddWithValue("@Result", s.Result);
                upsert.Parameters.AddWithValue("@TimeControl", DbNullable(s.TimeControl));
                upsert.Parameters.AddWithValue("@EcoCode", DbNullable(s.OpeningEco));
                upsert.Parameters.AddWithValue("@OpeningName", DbNullable(s.OpeningName));
                upsert.Parameters.AddWithValue("@TotalPlies", s.TotalPlies);
                upsert.Parameters.AddWithValue("@WhiteAccuracyPercent", s.WhiteAccuracyPercent);
                upsert.Parameters.AddWithValue("@BlackAccuracyPercent", s.BlackAccuracyPercent);
                upsert.Parameters.AddWithValue("@UserAccuracyPercent", s.UserAccuracyPercent);
                upsert.Parameters.AddWithValue("@AverageCentipawnLoss", s.AverageCentipawnLoss);
                upsert.Parameters.AddWithValue("@EstimatedWhiteElo", DbNullable(s.EstimatedWhiteElo));
                upsert.Parameters.AddWithValue("@EstimatedBlackElo", DbNullable(s.EstimatedBlackElo));
                upsert.Parameters.AddWithValue("@IsDeepReviewed", s.IsDeepReviewed ? 1 : 0);
                upsert.Parameters.AddWithValue("@ReviewDepth", DbNullable(s.ReviewDepth));
                upsert.Parameters.AddWithValue("@Pgn", DbNullable(snapshot.Pgn));
                upsert.Parameters.AddWithValue("@CountsJson", countsJson);
                upsert.Parameters.AddWithValue("@WhiteCountsJson", whiteCountsJson);
                upsert.Parameters.AddWithValue("@BlackCountsJson", blackCountsJson);
                upsert.Parameters.AddWithValue("@KeyMomentsJson", keyMomentsJson);

                await upsert.ExecuteNonQueryAsync(ct);
            }

            await using (var delMoves = conn.CreateCommand())
            {
                delMoves.Transaction = tx;
                delMoves.CommandText = "DELETE FROM GameMoves WHERE GameId = @GameId;";
                delMoves.Parameters.AddWithValue("@GameId", s.GameId);
                await delMoves.ExecuteNonQueryAsync(ct);
            }

            if (snapshot.Moves.Count > 0)
            {
                await using var insMove = conn.CreateCommand();
                insMove.Transaction = tx;
                insMove.CommandText = """
                    INSERT INTO GameMoves (
                        GameId, Ply, MoveNumber, Color,
                        FenBefore, FenAfter, PlayedMoveUci, PlayedMoveSan,
                        BestMoveUci, BestMoveSan,
                        EvalBeforeCp, EvalAfterCp, DeltaCp,
                        MoveAccuracyPercent, Classification, CoachExplanation,
                        TopLinesJson, IsKeyMoment
                    ) VALUES (
                        @GameId, @Ply, @MoveNumber, @Color,
                        @FenBefore, @FenAfter, @PlayedMoveUci, @PlayedMoveSan,
                        @BestMoveUci, @BestMoveSan,
                        @EvalBeforeCp, @EvalAfterCp, @DeltaCp,
                        @MoveAccuracyPercent, @Classification, @CoachExplanation,
                        @TopLinesJson, @IsKeyMoment
                    );
                    """;

                var pGameId = insMove.Parameters.Add("@GameId", SqliteType.Text);
                var pPly = insMove.Parameters.Add("@Ply", SqliteType.Integer);
                var pMoveNumber = insMove.Parameters.Add("@MoveNumber", SqliteType.Integer);
                var pColor = insMove.Parameters.Add("@Color", SqliteType.Text);
                var pFenBefore = insMove.Parameters.Add("@FenBefore", SqliteType.Text);
                var pFenAfter = insMove.Parameters.Add("@FenAfter", SqliteType.Text);
                var pPlayedUci = insMove.Parameters.Add("@PlayedMoveUci", SqliteType.Text);
                var pPlayedSan = insMove.Parameters.Add("@PlayedMoveSan", SqliteType.Text);
                var pBestUci = insMove.Parameters.Add("@BestMoveUci", SqliteType.Text);
                var pBestSan = insMove.Parameters.Add("@BestMoveSan", SqliteType.Text);
                var pEvalBefore = insMove.Parameters.Add("@EvalBeforeCp", SqliteType.Integer);
                var pEvalAfter = insMove.Parameters.Add("@EvalAfterCp", SqliteType.Integer);
                var pDelta = insMove.Parameters.Add("@DeltaCp", SqliteType.Integer);
                var pMoveAcc = insMove.Parameters.Add("@MoveAccuracyPercent", SqliteType.Real);
                var pClass = insMove.Parameters.Add("@Classification", SqliteType.Text);
                var pCoach = insMove.Parameters.Add("@CoachExplanation", SqliteType.Text);
                var pTopLines = insMove.Parameters.Add("@TopLinesJson", SqliteType.Text);
                var pIsKey = insMove.Parameters.Add("@IsKeyMoment", SqliteType.Integer);

                for (int i = 0; i < snapshot.Moves.Count; i++)
                {
                    var m = snapshot.Moves[i];
                    var ply = m.Ply > 0 ? m.Ply : i + 1;
                    pGameId.Value = s.GameId;
                    pPly.Value = ply;
                    pMoveNumber.Value = m.MoveNumber > 0 ? m.MoveNumber : (ply + 1) / 2;
                    pColor.Value = string.Equals(m.Color, "b", StringComparison.OrdinalIgnoreCase) ? "b" : "w";
                    pFenBefore.Value = m.FenBefore ?? string.Empty;
                    pFenAfter.Value = m.FenAfter ?? string.Empty;
                    pPlayedUci.Value = m.PlayedMoveUci ?? string.Empty;
                    pPlayedSan.Value = DbNullable(m.PlayedMoveSan);
                    pBestUci.Value = DbNullable(m.BestMoveUci);
                    pBestSan.Value = DbNullable(m.BestMoveSan);
                    pEvalBefore.Value = m.EvalBeforeCp;
                    pEvalAfter.Value = m.EvalAfterCp;
                    pDelta.Value = m.DeltaCp;
                    pMoveAcc.Value = m.MoveAccuracyPercent;
                    pClass.Value = string.IsNullOrWhiteSpace(m.Classification) ? "Unknown" : m.Classification;
                    pCoach.Value = DbNullable(m.CoachExplanation);
                    pTopLines.Value = JsonSerializer.Serialize(m.TopLines ?? [], JsonOptions);
                    pIsKey.Value = m.IsKeyMoment ? 1 : 0;

                    await insMove.ExecuteNonQueryAsync(ct);
                }
            }

            await tx.CommitAsync(ct);
            game.Summary.GameId = s.GameId;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<bool> DeleteGameAsync(string gameId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(gameId))
            return false;

        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = OpenConnection();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Games WHERE GameId = @GameId;";
            cmd.Parameters.AddWithValue("@GameId", gameId.Trim());
            var rows = await cmd.ExecuteNonQueryAsync(ct);
            return rows > 0;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<PlayerInsightsDto> GetPlayerInsightsAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await using var conn = OpenConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT UserColor, Result, UserAccuracyPercent, IsDeepReviewed, EcoCode, OpeningName
            FROM Games;
            """;

        int totalGames = 0;
        int completedGames = 0;
        int inProgressGames = 0;
        int wins = 0;
        int draws = 0;
        int losses = 0;

        double accuracySum = 0.0;
        int accuracyCount = 0;

        var openingStats = new Dictionary<string, (string? Eco, string? Name, int Games, int Wins, int Draws)>(StringComparer.OrdinalIgnoreCase);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            totalGames++;
            var rawColor = reader.IsDBNull(0) ? "w" : reader.GetString(0);
            var userColor = string.Equals(rawColor, "b", StringComparison.OrdinalIgnoreCase) ? "b" : "w";
            var rawResult = reader.IsDBNull(1) ? "*" : reader.GetString(1);
            var result = NormalizeResult(rawResult);
            var userAcc = reader.IsDBNull(2) ? 0.0 : reader.GetDouble(2);
            var isDeepReviewed = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
            var eco = reader.IsDBNull(4) ? null : reader.GetString(4)?.Trim();
            var openingName = reader.IsDBNull(5) ? null : reader.GetString(5)?.Trim();
            if (string.IsNullOrWhiteSpace(eco)) eco = null;
            if (string.IsNullOrWhiteSpace(openingName)) openingName = null;

            bool isWin = false;
            bool isDraw = false;
            bool isCompleted = false;

            if ((result == "1-0" && userColor == "w") || (result == "0-1" && userColor == "b"))
            {
                wins++;
                completedGames++;
                isWin = true;
                isCompleted = true;
            }
            else if (result == "1/2-1/2")
            {
                draws++;
                completedGames++;
                isDraw = true;
                isCompleted = true;
            }
            else if ((result == "1-0" && userColor == "b") || (result == "0-1" && userColor == "w"))
            {
                losses++;
                completedGames++;
                isCompleted = true;
            }
            else
            {
                inProgressGames++;
            }

            if (double.IsFinite(userAcc) && (userAcc > 0.0 || isDeepReviewed))
            {
                accuracySum += Math.Clamp(userAcc, 0.0, 100.0);
                accuracyCount++;
            }

            if (isCompleted && (eco != null || openingName != null))
            {
                var key = $"{eco ?? string.Empty}|{openingName ?? string.Empty}";
                if (openingStats.TryGetValue(key, out var cur))
                {
                    openingStats[key] = (
                        cur.Eco ?? eco,
                        cur.Name ?? openingName,
                        cur.Games + 1,
                        cur.Wins + (isWin ? 1 : 0),
                        cur.Draws + (isDraw ? 1 : 0));
                }
                else
                {
                    openingStats[key] = (eco, openingName, 1, isWin ? 1 : 0, isDraw ? 1 : 0);
                }
            }
        }

        var winRatePct = completedGames > 0
            ? Math.Round((double)wins / completedGames * 100.0, 1, MidpointRounding.AwayFromZero)
            : 0.0;

        var avgAccPct = accuracyCount > 0
            ? Math.Round(accuracySum / accuracyCount, 1, MidpointRounding.AwayFromZero)
            : 0.0;

        string? bestEco = null;
        string? bestOpeningName = null;
        int bestOpeningGames = 0;
        double bestOpeningWinRate = 0.0;

        if (openingStats.Count > 0)
        {
            var best = openingStats.Values
                .Select(o => new
                {
                    o.Eco,
                    o.Name,
                    o.Games,
                    o.Wins,
                    o.Draws,
                    WinRate = Math.Round((double)o.Wins / o.Games * 100.0, 1, MidpointRounding.AwayFromZero)
                })
                .OrderByDescending(o => o.WinRate)
                .ThenByDescending(o => o.Wins)
                .ThenByDescending(o => o.Draws)
                .ThenByDescending(o => o.Games)
                .ThenBy(o => o.Eco ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .First();

            bestEco = best.Eco;
            bestOpeningName = best.Name;
            bestOpeningGames = best.Games;
            bestOpeningWinRate = best.WinRate;
        }

        return new PlayerInsightsDto
        {
            TotalGames = totalGames,
            CompletedGames = completedGames,
            InProgressGames = inProgressGames,
            Wins = wins,
            Draws = draws,
            Losses = losses,
            WinRatePercent = winRatePct,
            AverageUserAccuracyPercent = avgAccPct,
            BestOpeningEco = bestEco,
            BestOpeningName = bestOpeningName,
            BestOpeningGames = bestOpeningGames,
            BestOpeningWinRatePercent = bestOpeningWinRate
        };
    }

    private async Task<ArchivedGameDetail?> ReadGameDetailInternalAsync(
        SqliteConnection conn,
        string gameId,
        CancellationToken ct)
    {
        ArchivedGameDetail? detail = null;

        await using (var gameCmd = conn.CreateCommand())
        {
            gameCmd.CommandText = """
                SELECT GameId, Platform, ExternalGameId, StartedAtUtc, EndedAtUtc,
                       WhiteName, WhiteRating, WhiteProfileUrl,
                       BlackName, BlackRating, BlackProfileUrl,
                       UserColor, Result, TimeControl, EcoCode, OpeningName,
                       TotalPlies, WhiteAccuracyPercent, BlackAccuracyPercent,
                       UserAccuracyPercent, AverageCentipawnLoss,
                       EstimatedWhiteElo, EstimatedBlackElo,
                       IsDeepReviewed, ReviewDepth, CountsJson,
                       Pgn, WhiteCountsJson, BlackCountsJson, KeyMomentsJson
                FROM Games
                WHERE GameId = @GameId
                LIMIT 1;
                """;
            gameCmd.Parameters.AddWithValue("@GameId", gameId);

            await using var reader = await gameCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                return null;

            var summary = ReadSummary(reader);
            detail = new ArchivedGameDetail
            {
                Summary = summary,
                Pgn = reader.IsDBNull(26) ? null : reader.GetString(26),
                WhiteCounts = DeserializeOrDefault<TenTierCounts>(reader.IsDBNull(27) ? null : reader.GetString(27)) ?? new TenTierCounts(),
                BlackCounts = DeserializeOrDefault<TenTierCounts>(reader.IsDBNull(28) ? null : reader.GetString(28)) ?? new TenTierCounts(),
                KeyMoments = DeserializeOrDefault<List<ReviewKeyMoment>>(reader.IsDBNull(29) ? null : reader.GetString(29)) ?? []
            };
        }

        await using (var movesCmd = conn.CreateCommand())
        {
            movesCmd.CommandText = """
                SELECT Ply, MoveNumber, Color, FenBefore, FenAfter,
                       PlayedMoveUci, PlayedMoveSan, BestMoveUci, BestMoveSan,
                       EvalBeforeCp, EvalAfterCp, DeltaCp,
                       MoveAccuracyPercent, Classification, CoachExplanation,
                       TopLinesJson, IsKeyMoment
                FROM GameMoves
                WHERE GameId = @GameId
                ORDER BY Ply ASC;
                """;
            movesCmd.Parameters.AddWithValue("@GameId", gameId);

            await using var moveReader = await movesCmd.ExecuteReaderAsync(ct);
            while (await moveReader.ReadAsync(ct))
            {
                detail.Moves.Add(new ArchivedGameMove
                {
                    Ply = moveReader.GetInt32(0),
                    MoveNumber = moveReader.GetInt32(1),
                    Color = moveReader.GetString(2),
                    FenBefore = moveReader.GetString(3),
                    FenAfter = moveReader.GetString(4),
                    PlayedMoveUci = moveReader.GetString(5),
                    PlayedMoveSan = moveReader.IsDBNull(6) ? null : moveReader.GetString(6),
                    BestMoveUci = moveReader.IsDBNull(7) ? null : moveReader.GetString(7),
                    BestMoveSan = moveReader.IsDBNull(8) ? null : moveReader.GetString(8),
                    EvalBeforeCp = moveReader.GetInt32(9),
                    EvalAfterCp = moveReader.GetInt32(10),
                    DeltaCp = moveReader.GetInt32(11),
                    MoveAccuracyPercent = moveReader.GetDouble(12),
                    Classification = moveReader.GetString(13),
                    CoachExplanation = moveReader.IsDBNull(14) ? null : moveReader.GetString(14),
                    TopLines = DeserializeOrDefault<List<MoveInfo>>(moveReader.IsDBNull(15) ? null : moveReader.GetString(15)) ?? [],
                    IsKeyMoment = moveReader.GetInt32(16) != 0
                });
            }
        }

        return detail;
    }

    private static ArchivedGameSummary ReadSummary(SqliteDataReader r)
    {
        var platform = r.GetString(1);
        return new ArchivedGameSummary
        {
            GameId = r.GetString(0),
            Platform = platform,
            ExternalGameId = r.IsDBNull(2) ? null : r.GetString(2),
            StartedAtUtc = ParseUtc(r.GetString(3)),
            EndedAtUtc = r.IsDBNull(4) ? null : ParseUtc(r.GetString(4)),
            WhitePlayer = new PlayerProfile
            {
                Username = r.GetString(5),
                Rating = r.IsDBNull(6) ? null : r.GetInt32(6),
                ProfileUrl = r.IsDBNull(7) ? null : r.GetString(7),
                Platform = platform
            },
            BlackPlayer = new PlayerProfile
            {
                Username = r.GetString(8),
                Rating = r.IsDBNull(9) ? null : r.GetInt32(9),
                ProfileUrl = r.IsDBNull(10) ? null : r.GetString(10),
                Platform = platform
            },
            UserColor = r.GetString(11),
            Result = r.GetString(12),
            TimeControl = r.IsDBNull(13) ? null : r.GetString(13),
            OpeningEco = r.IsDBNull(14) ? null : r.GetString(14),
            OpeningName = r.IsDBNull(15) ? null : r.GetString(15),
            TotalPlies = r.GetInt32(16),
            WhiteAccuracyPercent = r.GetDouble(17),
            BlackAccuracyPercent = r.GetDouble(18),
            UserAccuracyPercent = r.GetDouble(19),
            AverageCentipawnLoss = r.GetDouble(20),
            EstimatedWhiteElo = r.IsDBNull(21) ? null : r.GetInt32(21),
            EstimatedBlackElo = r.IsDBNull(22) ? null : r.GetInt32(22),
            IsDeepReviewed = r.GetInt32(23) != 0,
            ReviewDepth = r.IsDBNull(24) ? null : r.GetInt32(24),
            Counts = DeserializeOrDefault<TenTierCounts>(r.IsDBNull(25) ? null : r.GetString(25)) ?? new TenTierCounts()
        };
    }

    private static T? DeserializeOrDefault<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static object DbNullable(object? value) => value ?? DBNull.Value;

    private static string EscapeLike(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);

    private static DateTime EnsureUtc(DateTime dt) => dt.Kind switch
    {
        DateTimeKind.Utc => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
    };

    private static DateTime ParseUtc(string raw)
    {
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            return EnsureUtc(dt);
        return DateTime.UtcNow;
    }

    internal static string NormalizeResult(string? result)
    {
        if (string.IsNullOrWhiteSpace(result))
            return "*";

        return result.Trim() switch
        {
            "1-0" => "1-0",
            "0-1" => "0-1",
            "1/2-1/2" or "½-½" => "1/2-1/2",
            _ => "*"
        };
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            SqliteConnection.ClearPool(conn);
        }
        catch
        {
            // Best-effort pool cleanup on teardown
        }

        _writeLock.Dispose();
    }
}

/// <summary>
/// Thread-safe unified single-source live match session tracking active game metadata, clocks,
/// SAN catch-up reconstruction, per-ply evaluations, real-time SQLite auto-archiving, and unified
/// 2-player <see cref="GameReviewSummary"/> snapshots.
/// </summary>
public sealed class LiveGameArchiveSession
{
    private sealed record ReplayedSanPly(
        int Ply,
        int MoveNumber,
        string Color,
        string FenBefore,
        string FenAfter,
        string Uci,
        string San);

    private readonly object _lock = new();
    private readonly IGameArchiveRepository _repository;
    private readonly PgnService _pgnService;
    private readonly ILogger<LiveGameArchiveSession> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly IHubContext<ChessHub>? _hubContext;
    private readonly IOpeningBookService? _openingBook;
    private readonly GameReviewService? _reviewService;

    private string _gameId = string.Empty;
    private DateTime _startedAtUtc;
    private DateTime? _endedAtUtc;
    private string _gamePhase = "lobby";
    private string _platform = "unknown";
    private string? _externalGameId;
    private PlayerProfile _whitePlayer = new();
    private PlayerProfile _blackPlayer = new();
    private string _userColor = "w";
    private string _result = "*";
    private string? _timeControl;
    private int? _whiteClockSeconds;
    private int? _blackClockSeconds;
    private bool _isTimeTroubleTurbo;
    private OpeningInfo? _opening;

    private int _positionsRecorded;
    private string? _lastPositionKey;
    private string? _lastFen;
    private string? _latestObservedFen;
    private int _lastEvalWhiteCp;
    private List<MoveInfo> _lastBestMoves = [];
    private MoveInfo? _lastBrilliantMove;
    private double _lastOpponentWinDrop;
    private string? _lastPersistedSignature;
    private string? _lastBroadcastReviewSignature;
    private bool _hasPersistedToDb;
    private readonly List<ArchivedGameMove> _moves = [];

    public LiveGameArchiveSession(
        IGameArchiveRepository repository,
        PgnService pgnService,
        ILogger<LiveGameArchiveSession> logger,
        TimeProvider? timeProvider = null,
        IHubContext<ChessHub>? hubContext = null,
        IOpeningBookService? openingBook = null,
        GameReviewService? reviewService = null)
    {
        _repository = repository;
        _pgnService = pgnService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _hubContext = hubContext;
        _openingBook = openingBook;
        _reviewService = reviewService;
        ResetLocked(_timeProvider.GetUtcNow().UtcDateTime);
    }

    public static bool IsLobbyBoard(LiveGameMeta? meta)
    {
        if (meta == null)
            return false;

        if (!string.Equals(meta.GamePhase, "lobby", StringComparison.OrdinalIgnoreCase))
            return false;

        var hasSanMoves = meta.MoveHistorySan != null && meta.MoveHistorySan.Any(s => !string.IsNullOrWhiteSpace(s));
        var moveCount = meta.MoveCount ?? 0;
        return !hasSanMoves && moveCount <= 0;
    }

    public static string ResolveEffectiveGamePhase(LiveGameMeta? meta)
    {
        if (IsLobbyBoard(meta))
            return "lobby";

        var normalizedRes = GameArchiveRepository.NormalizeResult(meta?.GameResult);
        if (IsDecisiveResult(normalizedRes) ||
            string.Equals(meta?.GamePhase, "ended", StringComparison.OrdinalIgnoreCase))
        {
            return "ended";
        }

        return "playing";
    }

    public GameReviewSummary GetCurrentReviewSummary()
    {
        lock (_lock)
        {
            return BuildReviewSummaryLocked();
        }
    }

    public void ResetSessionWithoutArchiving()
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        lock (_lock)
        {
            ResetLocked(nowUtc);
        }
    }

    /// <summary>
    /// Records an analyzed live position and associated metadata into the unified session,
    /// performing Lobby Guard filtering, SAN catch-up reconstruction, incremental real-time
    /// SQLite persistence + SignalR broadcasts, and unified <see cref="GameReviewSummary"/> sync.
    /// </summary>
    public async Task<string?> RecordLiveAnalysisAsync(
        AnalysisResult result,
        LiveGameMeta? gameMeta,
        CancellationToken ct = default)
    {
        if (result == null || string.IsNullOrWhiteSpace(result.Fen))
            return null;

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        ArchivedGameDetail? previousToSave = null;
        ArchivedGameDetail? currentToSave = null;
        GameReviewSummary currentReview;
        GameReviewSummary? completedPreviousReview = null;
        bool shouldBroadcastReview = false;

        lock (_lock)
        {
            // 1. Lobby Guard: decorative/bot-picker/home boards do NOT record moves or create bogus SQLite games.
            if (IsLobbyBoard(gameMeta))
            {
                if (ShouldPersistCurrentGameLocked())
                {
                    _endedAtUtc ??= nowUtc;
                    previousToSave = BuildSnapshotLocked(_endedAtUtc);
                    _hasPersistedToDb = true;
                    completedPreviousReview = BuildReviewSummaryLocked(forceCompleted: true, endedAtOverride: _endedAtUtc);
                    ResetLocked(nowUtc);
                }
                else if (_positionsRecorded > 0 || _moves.Count > 0)
                {
                    ResetLocked(nowUtc);
                }

                _gamePhase = "lobby";
                _userColor = result.IsWhiteBottom ? "w" : "b";
                _isTimeTroubleTurbo = false;
                _latestObservedFen = result.Fen;
                _lastEvalWhiteCp = result.Evaluation;

                currentReview = BuildReviewSummaryLocked();
                _reviewService?.SyncFromUnifiedSession(currentReview, completedPreviousReview);

                var lobbyReviewSig = BuildReviewBroadcastSignatureLocked();
                if (!string.Equals(_lastBroadcastReviewSignature, lobbyReviewSig, StringComparison.Ordinal))
                {
                    _lastBroadcastReviewSignature = lobbyReviewSig;
                    shouldBroadcastReview = true;
                }
            }
            else
            {
                // 2. Detect explicit new-game / externalGameId transition / new game after ended game.
                var incomingExtId = string.IsNullOrWhiteSpace(gameMeta?.ExternalGameId)
                    ? null
                    : gameMeta!.ExternalGameId!.Trim();
                var incomingResult = GameArchiveRepository.NormalizeResult(gameMeta?.GameResult);
                var incomingPhase = ResolveEffectiveGamePhase(gameMeta);

                bool externalIdChanged = !string.IsNullOrWhiteSpace(_externalGameId) &&
                    !string.IsNullOrWhiteSpace(incomingExtId) &&
                    !string.Equals(_externalGameId, incomingExtId, StringComparison.Ordinal);

                bool restartedAfterEnded = (_gamePhase == "ended" || IsDecisiveResult(_result)) &&
                    incomingPhase == "playing" &&
                    !IsDecisiveResult(incomingResult) &&
                    (gameMeta?.IsNewGame == true ||
                     externalIdChanged ||
                     string.Equals(GameReviewService.NormalizePositionKey(result.Fen), AnalysisStateService.StartingPositionKey, StringComparison.Ordinal) ||
                     (gameMeta?.MoveHistorySan is { Count: > 0 } sanCheck && sanCheck.Count < _moves.Count));

                if (gameMeta?.IsNewGame == true || externalIdChanged || restartedAfterEnded)
                {
                    FinalizePreviousBeforeResetLocked(nowUtc, ref previousToSave, ref completedPreviousReview);
                    ResetLocked(nowUtc);
                }

                MergeMetaLocked(gameMeta, result.IsWhiteBottom, result.IsTimeTroubleTurbo, nowUtc);

                // 3. SAN Move-List Catch-Up (replays 1..N legal SAN moves via ChessBoard + PgnService,
                //    detecting rematch prefix divergence if MoveHistorySan diverged from _moves).
                if (gameMeta?.MoveHistorySan is { Count: > 0 } rawSanList)
                {
                    SyncMoveHistorySanLocked(rawSanList, result, gameMeta, nowUtc, ref previousToSave, ref completedPreviousReview);
                }

                // 4. Standard 1-ply FEN transition tracking (also catches a board move 1 ply ahead of DOM SAN list,
                //    and deduplicates when SyncMoveHistorySanLocked already reached result.Fen).
                RecordPositionLocked(result, gameMeta?.LastMoveUci);

                // 5. Incremental Real-Time SQLite Auto-Save whenever _moves.Count >= 2 OR (IsDecisiveResult(_result) && _moves.Count >= 1).
                if (ShouldPersistCurrentGameLocked())
                {
                    var isEnded = _gamePhase == "ended" || IsDecisiveResult(_result);
                    if (isEnded)
                        _endedAtUtc ??= nowUtc;

                    var sig = BuildPersistSignatureLocked();
                    if (!string.Equals(_lastPersistedSignature, sig, StringComparison.Ordinal))
                    {
                        _hasPersistedToDb = true;
                        currentToSave = BuildSnapshotLocked(isEnded ? _endedAtUtc : null);
                        _lastPersistedSignature = sig;
                    }
                }

                currentReview = BuildReviewSummaryLocked();
                _reviewService?.SyncFromUnifiedSession(currentReview, completedPreviousReview);

                var reviewSig = BuildReviewBroadcastSignatureLocked();
                if (!string.Equals(_lastBroadcastReviewSignature, reviewSig, StringComparison.Ordinal))
                {
                    _lastBroadcastReviewSignature = reviewSig;
                    shouldBroadcastReview = true;
                }
            }
        }

        string? savedId = null;

        if (previousToSave != null)
        {
            await PersistAndBroadcastSafeAsync(previousToSave, "new-game transition", ct);
            savedId = previousToSave.Summary.GameId;
        }

        if (currentToSave != null)
        {
            var reason = currentToSave.Summary.Result != "*"
                ? $"decisive result ({currentToSave.Summary.Result})"
                : $"live incremental ({currentToSave.Summary.TotalPlies} plies)";
            await PersistAndBroadcastSafeAsync(currentToSave, reason, ct);
            savedId = currentToSave.Summary.GameId;
        }

        if (shouldBroadcastReview && _hubContext != null)
        {
            await ChessHub.BroadcastReviewSummaryAsync(_hubContext, currentReview, ct);
        }

        return savedId;
    }

    /// <summary>
    /// Persists the current live game (if eligible) and resets session state.
    /// Invoked by POST /api/analyze/reset.
    /// </summary>
    public async Task<string?> ArchiveAndResetAsync(CancellationToken ct = default)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        ArchivedGameDetail? snapshotToPersist = null;
        GameReviewSummary? completedReview = null;
        GameReviewSummary freshReview;

        lock (_lock)
        {
            if (ShouldPersistCurrentGameLocked() || _positionsRecorded >= 2)
            {
                _endedAtUtc ??= nowUtc;
                if (_moves.Count >= 1)
                {
                    _hasPersistedToDb = true;
                    snapshotToPersist = BuildSnapshotLocked(_endedAtUtc);
                }
            }

            if (_positionsRecorded > 0 || _moves.Count > 0)
            {
                _endedAtUtc ??= nowUtc;
                completedReview = BuildReviewSummaryLocked(forceCompleted: true, endedAtOverride: _endedAtUtc);
            }

            ResetLocked(nowUtc);
            freshReview = BuildReviewSummaryLocked();
            _reviewService?.SyncFromUnifiedSession(freshReview, completedReview);
        }

        if (snapshotToPersist != null)
        {
            await PersistAndBroadcastSafeAsync(snapshotToPersist, "reset", ct);
            return snapshotToPersist.Summary.GameId;
        }

        return null;
    }

    private bool ShouldPersistCurrentGameLocked()
        => _moves.Count >= 2 || (IsDecisiveResult(_result) && _moves.Count >= 1);

    private void FinalizePreviousBeforeResetLocked(
        DateTime nowUtc,
        ref ArchivedGameDetail? previousToSave,
        ref GameReviewSummary? completedPreviousReview)
    {
        if (ShouldPersistCurrentGameLocked())
        {
            _endedAtUtc ??= nowUtc;
            _hasPersistedToDb = true;
            var sig = BuildPersistSignatureLocked();
            if (!string.Equals(_lastPersistedSignature, sig, StringComparison.Ordinal) || _endedAtUtc == nowUtc)
            {
                previousToSave = BuildSnapshotLocked(_endedAtUtc);
            }
            completedPreviousReview = BuildReviewSummaryLocked(forceCompleted: true, endedAtOverride: _endedAtUtc);
        }
        else if (_positionsRecorded > 0 || _moves.Count > 0)
        {
            completedPreviousReview = BuildReviewSummaryLocked(forceCompleted: true, endedAtOverride: nowUtc);
        }
    }

    private async Task PersistAndBroadcastSafeAsync(ArchivedGameDetail detail, string reason, CancellationToken ct)
    {
        try
        {
            detail.Pgn = _pgnService.ExportPgn(detail);
            await _repository.SaveOrUpdateGameAsync(detail, ct);
            if (_hubContext != null)
            {
                await ChessHub.BroadcastArchivedGameUpdatedAsync(_hubContext, detail.Summary.Clone(), ct);
            }

            _logger.LogInformation(
                "[LiveGameArchiveSession] Auto-saved live game {GameId} ({Reason}) | Platform={Platform} | Plies={Plies} | Result={Result}",
                detail.Summary.GameId, reason, detail.Summary.Platform, detail.Summary.TotalPlies, detail.Summary.Result);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "[LiveGameArchiveSession] Failed to auto-save live game {GameId} ({Reason})",
                detail.Summary.GameId, reason);
        }
    }

    private void ResetLocked(DateTime nowUtc)
    {
        _gameId = $"live-{nowUtc:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        _startedAtUtc = nowUtc;
        _endedAtUtc = null;
        _gamePhase = "lobby";
        _platform = "unknown";
        _externalGameId = null;
        _whitePlayer = new PlayerProfile();
        _blackPlayer = new PlayerProfile();
        _userColor = "w";
        _result = "*";
        _timeControl = null;
        _whiteClockSeconds = null;
        _blackClockSeconds = null;
        _isTimeTroubleTurbo = false;
        _opening = null;
        _positionsRecorded = 0;
        _lastPositionKey = null;
        _lastFen = null;
        _latestObservedFen = null;
        _lastEvalWhiteCp = 0;
        _lastBestMoves = [];
        _lastBrilliantMove = null;
        _lastOpponentWinDrop = 0.0;
        _lastPersistedSignature = null;
        _lastBroadcastReviewSignature = null;
        _hasPersistedToDb = false;
        _moves.Clear();
    }

    private void MergeMetaLocked(LiveGameMeta? meta, bool isWhiteBottom, bool isTimeTroubleTurbo, DateTime nowUtc)
    {
        _userColor = isWhiteBottom ? "w" : "b";
        _isTimeTroubleTurbo = isTimeTroubleTurbo;

        if (meta == null)
        {
            if (_gamePhase == "lobby")
                _gamePhase = "playing";
            return;
        }

        if (!string.IsNullOrWhiteSpace(meta.Platform))
            _platform = PlayerProfile.NormalizePlatform(meta.Platform);

        if (!string.IsNullOrWhiteSpace(meta.ExternalGameId))
            _externalGameId = meta.ExternalGameId.Trim();

        if (string.Equals(meta.UserColor, "w", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(meta.UserColor, "b", StringComparison.OrdinalIgnoreCase))
        {
            _userColor = meta.UserColor!.ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(meta.TimeControl))
            _timeControl = meta.TimeControl.Trim();

        if (meta.WhiteClockSeconds is >= 0)
            _whiteClockSeconds = meta.WhiteClockSeconds;

        if (meta.BlackClockSeconds is >= 0)
            _blackClockSeconds = meta.BlackClockSeconds;

        if (meta.TimeTroubleTurbo)
            _isTimeTroubleTurbo = true;

        var normalizedResult = GameArchiveRepository.NormalizeResult(meta.GameResult);
        if (IsDecisiveResult(normalizedResult))
        {
            _result = normalizedResult;
            _gamePhase = "ended";
            _endedAtUtc ??= nowUtc;
        }
        else if (string.Equals(meta.GamePhase, "ended", StringComparison.OrdinalIgnoreCase))
        {
            _gamePhase = "ended";
            _endedAtUtc ??= nowUtc;
        }
        else
        {
            _gamePhase = "playing";
        }

        MergePlayerLocked(_whitePlayer, meta.WhitePlayer, _platform);
        MergePlayerLocked(_blackPlayer, meta.BlackPlayer, _platform);
    }

    private static void MergePlayerLocked(PlayerProfile target, PlayerProfile? incoming, string platform)
    {
        target.Platform = platform;
        if (incoming == null)
            return;

        if (!string.IsNullOrWhiteSpace(incoming.Username))
            target.Username = incoming.Username.Trim();

        if (incoming.Rating is >= 100 and <= 4000)
            target.Rating = incoming.Rating;

        if (!string.IsNullOrWhiteSpace(target.Username) || !string.IsNullOrWhiteSpace(incoming.ProfileUrl))
        {
            target.ProfileUrl = PlayerProfile.SanitizeProfileUrl(incoming.ProfileUrl)
                ?? PlayerProfile.BuildSafeProfileUrl(platform, target.Username);
        }
    }

    private void SyncMoveHistorySanLocked(
        IReadOnlyList<string> rawSanList,
        AnalysisResult currentResult,
        LiveGameMeta? gameMeta,
        DateTime nowUtc,
        ref ArchivedGameDetail? previousToSave,
        ref GameReviewSummary? completedPreviousReview)
    {
        var sanTokens = new List<string>(rawSanList.Count);
        foreach (var raw in rawSanList)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var token = raw.Trim();
            var dotIdx = token.LastIndexOf('.');
            if (dotIdx >= 0 && dotIdx + 1 < token.Length)
            {
                token = token[(dotIdx + 1)..].Trim();
            }

            if (token.Length > 0)
                sanTokens.Add(token);
        }

        if (sanTokens.Count == 0)
            return;

        if (!ChessBoard.TryParseFen(PgnService.StandardStartFen, out var board))
            return;

        var replayed = new List<ReplayedSanPly>(sanTokens.Count);
        var currentFen = PgnService.StandardStartFen;

        for (int i = 0; i < sanTokens.Count; i++)
        {
            if (!PgnService.TryMatchSanMove(board, sanTokens[i], out var chessMove, out var canonicalSan))
            {
                // If move 1 itself isn't legal from standard startpos (e.g. Chess960 / custom setup), fall back to FEN tracking.
                if (i == 0)
                    return;
                break;
            }

            var movedPiece = board.GetPieceType(chessMove.From);
            bool wasCapture = board.IsOccupied(chessMove.To) ||
                (movedPiece == PieceType.Pawn && (chessMove.From & 7) != (chessMove.To & 7));
            var moverColor = board.WhiteToMove ? "w" : "b";
            var ply = i + 1;
            var moveNumber = (ply + 1) / 2;

            var nextBoard = board.MakeMove(chessMove);
            var nextFen = PgnService.BuildNextFen(currentFen, nextBoard, chessMove, movedPiece, wasCapture);
            var uci = PgnService.MoveToUci(chessMove);

            replayed.Add(new ReplayedSanPly(
                Ply: ply,
                MoveNumber: moveNumber,
                Color: moverColor,
                FenBefore: currentFen,
                FenAfter: nextFen,
                Uci: uci,
                San: canonicalSan));

            board = nextBoard;
            currentFen = nextFen;
        }

        if (replayed.Count == 0)
            return;

        // Check whether existing _moves is a valid prefix of replayed.
        bool isPrefix = true;
        if (_moves.Count > 0)
        {
            var firstMoveStartKey = GameReviewService.NormalizePositionKey(_moves[0].FenBefore);
            var startedFromStartpos = string.Equals(firstMoveStartKey, AnalysisStateService.StartingPositionKey, StringComparison.Ordinal);

            if (!startedFromStartpos)
            {
                // Mid-game fragment before SAN history arrived: check if replayed contains that fragment's transition.
                bool sameTimeline = _moves.All(existing =>
                    replayed.Any(r =>
                        string.Equals(r.Uci, existing.PlayedMoveUci, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(
                            GameReviewService.NormalizePositionKey(r.FenAfter),
                            GameReviewService.NormalizePositionKey(existing.FenAfter),
                            StringComparison.Ordinal)));

                if (sameTimeline)
                {
                    // Reconstruct full 1..N history cleanly without archiving the fragment as a separate game.
                    _moves.Clear();
                    _lastFen = null;
                    _lastPositionKey = null;
                    _positionsRecorded = 0;
                    isPrefix = true;
                }
                else
                {
                    isPrefix = false;
                }
            }
            else if (replayed.Count < _moves.Count)
            {
                isPrefix = false;
            }
            else
            {
                for (int i = 0; i < _moves.Count; i++)
                {
                    if (!string.Equals(_moves[i].PlayedMoveUci, replayed[i].Uci, StringComparison.OrdinalIgnoreCase))
                    {
                        isPrefix = false;
                        break;
                    }
                }
            }
        }

        if (!isPrefix)
        {
            if (previousToSave == null)
            {
                FinalizePreviousBeforeResetLocked(nowUtc, ref previousToSave, ref completedPreviousReview);
            }
            ResetLocked(nowUtc);
            MergeMetaLocked(gameMeta, currentResult.IsWhiteBottom, currentResult.IsTimeTroubleTurbo, nowUtc);
        }

        if (replayed.Count <= _moves.Count)
            return;

        int startIdx = _moves.Count;
        int baselineWhiteCp = startIdx == 0
            ? (_lastFen != null ? _lastEvalWhiteCp : 20)
            : _moves[^1].EvalAfterCp;

        bool stillInBook = true;
        if (_openingBook != null)
        {
            for (int b = 0; b < startIdx; b++)
            {
                if (_openingBook.LookupByFen(_moves[b].FenAfter) == null)
                {
                    stillInBook = false;
                    break;
                }
            }
        }
        else
        {
            stillInBook = false;
        }

        var resultPosKey = GameReviewService.NormalizePositionKey(currentResult.Fen);

        for (int i = startIdx; i < replayed.Count; i++)
        {
            var p = replayed[i];
            var isFinalCapturedPly = i == replayed.Count - 1 &&
                string.Equals(GameReviewService.NormalizePositionKey(p.FenAfter), resultPosKey, StringComparison.Ordinal);

            bool isBook = false;
            if (stillInBook && _openingBook != null)
            {
                var bookMatch = _openingBook.LookupByFen(p.FenAfter);
                if (bookMatch != null)
                {
                    if (_opening == null || bookMatch.MatchedPly >= _opening.MatchedPly)
                        _opening = bookMatch.Clone();
                    isBook = true;
                }
                else
                {
                    stillInBook = false;
                }
            }
            else if (isFinalCapturedPly && currentResult.Opening != null)
            {
                if (_openingBook == null && currentResult.Opening.IsBookPosition)
                    isBook = true;
                if (_opening == null || currentResult.Opening.MatchedPly >= _opening.MatchedPly)
                    _opening = currentResult.Opening.Clone();
            }

            int evalBeforeWhite = baselineWhiteCp;
            int evalAfterWhite = isFinalCapturedPly ? currentResult.Evaluation : baselineWhiteCp;

            bool moverIsWhite = p.Color == "w";
            int moverBefore = moverIsWhite ? evalBeforeWhite : -evalBeforeWhite;
            int moverAfter = moverIsWhite ? evalAfterWhite : -evalAfterWhite;
            int deltaCp = ClampToInt32((long)moverAfter - moverBefore);

            var winBefore = EvaluationService.ComputeWinPercent(moverBefore);
            var winAfter = EvaluationService.ComputeWinPercent(moverAfter);
            var winDrop = Math.Max(0.0, winBefore - winAfter);

            bool usePriorSearchContext = i == startIdx && _lastBestMoves.Count > 0 &&
                string.Equals(GameReviewService.NormalizePositionKey(_lastFen), GameReviewService.NormalizePositionKey(p.FenBefore), StringComparison.Ordinal);

            var bestMove = usePriorSearchContext ? _lastBestMoves[0] : null;
            var playedMatchesBest = bestMove != null &&
                string.Equals(bestMove.Move, p.Uci, StringComparison.OrdinalIgnoreCase);
            var secondBestGap = usePriorSearchContext && _lastBestMoves.Count >= 2
                ? Math.Max(0, _lastBestMoves[0].Score - _lastBestMoves[1].Score)
                : 0;
            var isBrilliantCandidate = usePriorSearchContext &&
                _lastBrilliantMove != null &&
                string.Equals(_lastBrilliantMove.Move, p.Uci, StringComparison.OrdinalIgnoreCase);
            var missedForcedMate = moverBefore >= 20000 && moverAfter < 10000;

            var classification = EvaluationService.ClassifyTenTier(new TenTierClassificationInput(
                WinPercentBefore: winBefore,
                WinPercentAfter: winAfter,
                IsBookPosition: isBook,
                PlayedMatchesBest: playedMatchesBest,
                IsBrilliantCandidate: isBrilliantCandidate,
                SecondBestGapCp: secondBestGap,
                OpponentPrevWinDrop: _lastOpponentWinDrop,
                MissedForcedMate: missedForcedMate));

            var moveAcc = classification == EvaluationService.TierBook
                ? 100.0
                : EvaluationService.ComputeMoveAccuracy(winBefore, winAfter);

            _moves.Add(new ArchivedGameMove
            {
                Ply = p.Ply,
                MoveNumber = p.MoveNumber,
                Color = p.Color,
                FenBefore = p.FenBefore,
                FenAfter = p.FenAfter,
                PlayedMoveUci = p.Uci,
                PlayedMoveSan = p.San,
                BestMoveUci = bestMove?.Move,
                BestMoveSan = bestMove?.San,
                EvalBeforeCp = evalBeforeWhite,
                EvalAfterCp = evalAfterWhite,
                DeltaCp = deltaCp,
                MoveAccuracyPercent = Math.Round(moveAcc, 1, MidpointRounding.AwayFromZero),
                Classification = classification,
                CoachExplanation = null,
                TopLines = usePriorSearchContext ? _lastBestMoves.Take(3).Select(m => m.Clone()).ToList() : [],
                IsKeyMoment = false
            });

            baselineWhiteCp = evalAfterWhite;
            _lastOpponentWinDrop = winDrop;
        }

        var tailFen = replayed[^1].FenAfter;
        _lastFen = tailFen;
        _latestObservedFen = currentResult.Fen;
        _lastPositionKey = GameReviewService.NormalizePositionKey(tailFen);
        _positionsRecorded = Math.Max(_positionsRecorded, _moves.Count + 1);

        if (string.Equals(_lastPositionKey, resultPosKey, StringComparison.Ordinal))
        {
            _lastEvalWhiteCp = currentResult.Evaluation;
            _lastBestMoves = currentResult.BestMoves?.Select(m => m.Clone()).ToList() ?? [];
            _lastBrilliantMove = currentResult.BrilliantMove?.Clone();
        }
        else
        {
            _lastEvalWhiteCp = baselineWhiteCp;
            _lastBestMoves = [];
            _lastBrilliantMove = null;
        }
    }

    private void RecordPositionLocked(AnalysisResult result, string? hintLastMoveUci)
    {
        var positionKey = GameReviewService.NormalizePositionKey(result.Fen);
        if (positionKey == null)
            return;

        _latestObservedFen = result.Fen;

        if (result.Opening != null &&
            (!string.IsNullOrWhiteSpace(result.Opening.Eco) || !string.IsNullOrWhiteSpace(result.Opening.Name)))
        {
            if (_opening == null || result.Opening.MatchedPly >= _opening.MatchedPly)
                _opening = result.Opening.Clone();
        }

        if (string.Equals(_lastPositionKey, positionKey, StringComparison.Ordinal))
        {
            if (_lastBestMoves.Count == 0 && result.BestMoves.Count > 0)
                _lastBestMoves = result.BestMoves.Select(m => m.Clone()).ToList();
            if (_lastBrilliantMove == null && result.BrilliantMove != null)
                _lastBrilliantMove = result.BrilliantMove.Clone();
            return;
        }

        _positionsRecorded++;

        if (_lastFen != null)
        {
            var prevParts = _lastFen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var moverColor = prevParts.Length >= 2 && prevParts[1] == "b" ? "b" : "w";
            var moverIsWhite = moverColor == "w";

            var (playedUci, playedSan) = InferTransitionMove(_lastFen, result.Fen, hintLastMoveUci);

            var evalBeforeWhite = _lastEvalWhiteCp;
            var evalAfterWhite = result.Evaluation;
            var moverBefore = moverIsWhite ? evalBeforeWhite : -evalBeforeWhite;
            var moverAfter = moverIsWhite ? evalAfterWhite : -evalAfterWhite;
            var deltaCp = ClampToInt32((long)moverAfter - moverBefore);

            var winBefore = EvaluationService.ComputeWinPercent(moverBefore);
            var winAfter = EvaluationService.ComputeWinPercent(moverAfter);
            var winDrop = Math.Max(0.0, winBefore - winAfter);

            var bestMove = _lastBestMoves.FirstOrDefault();
            var playedMatchesBest = !string.IsNullOrWhiteSpace(playedUci) &&
                bestMove != null &&
                string.Equals(bestMove.Move, playedUci, StringComparison.OrdinalIgnoreCase);
            var secondBestGap = _lastBestMoves.Count >= 2
                ? Math.Max(0, _lastBestMoves[0].Score - _lastBestMoves[1].Score)
                : 0;
            var startedFromStartpos = _moves.Count == 0
                ? string.Equals(GameReviewService.NormalizePositionKey(_lastFen), AnalysisStateService.StartingPositionKey, StringComparison.Ordinal)
                : string.Equals(GameReviewService.NormalizePositionKey(_moves[0].FenBefore), AnalysisStateService.StartingPositionKey, StringComparison.Ordinal) &&
                  _moves.All(m => m.Classification == EvaluationService.TierBook);
            var isBook = startedFromStartpos && result.Opening?.IsBookPosition == true;
            var isBrilliantCandidate = !string.IsNullOrWhiteSpace(playedUci) &&
                _lastBrilliantMove != null &&
                string.Equals(_lastBrilliantMove.Move, playedUci, StringComparison.OrdinalIgnoreCase);
            var missedForcedMate = moverBefore >= 20000 && moverAfter < 10000;

            var classification = EvaluationService.ClassifyTenTier(new TenTierClassificationInput(
                WinPercentBefore: winBefore,
                WinPercentAfter: winAfter,
                IsBookPosition: isBook,
                PlayedMatchesBest: playedMatchesBest,
                IsBrilliantCandidate: isBrilliantCandidate,
                SecondBestGapCp: secondBestGap,
                OpponentPrevWinDrop: _lastOpponentWinDrop,
                MissedForcedMate: missedForcedMate));

            var moveAcc = classification == EvaluationService.TierBook
                ? 100.0
                : EvaluationService.ComputeMoveAccuracy(winBefore, winAfter);

            var ply = _moves.Count + 1;
            _moves.Add(new ArchivedGameMove
            {
                Ply = ply,
                MoveNumber = (ply + 1) / 2,
                Color = moverColor,
                FenBefore = _lastFen,
                FenAfter = result.Fen,
                PlayedMoveUci = playedUci ?? string.Empty,
                PlayedMoveSan = playedSan,
                BestMoveUci = bestMove?.Move,
                BestMoveSan = bestMove?.San,
                EvalBeforeCp = evalBeforeWhite,
                EvalAfterCp = evalAfterWhite,
                DeltaCp = deltaCp,
                MoveAccuracyPercent = Math.Round(moveAcc, 1, MidpointRounding.AwayFromZero),
                Classification = classification,
                CoachExplanation = null,
                TopLines = _lastBestMoves.Take(3).Select(m => m.Clone()).ToList(),
                IsKeyMoment = false
            });

            _lastOpponentWinDrop = winDrop;
        }

        _lastPositionKey = positionKey;
        _lastFen = result.Fen;
        _lastEvalWhiteCp = result.Evaluation;
        _lastBestMoves = result.BestMoves?.Select(m => m.Clone()).ToList() ?? [];
        _lastBrilliantMove = result.BrilliantMove?.Clone();
    }

    private string BuildPersistSignatureLocked()
        => $"{_gameId}|{_moves.Count}|{_result}|{_gamePhase}|{_whitePlayer.Username}|{_whitePlayer.Rating}|{_blackPlayer.Username}|{_blackPlayer.Rating}|{_opening?.Eco}|{_timeControl}";

    private string BuildReviewBroadcastSignatureLocked()
        => $"{_gameId}|{_positionsRecorded}|{_moves.Count}|{_result}|{_gamePhase}|{_whitePlayer.Username}|{_whitePlayer.Rating}|{_blackPlayer.Username}|{_blackPlayer.Rating}|{_whiteClockSeconds}|{_blackClockSeconds}|{_isTimeTroubleTurbo}|{_lastEvalWhiteCp}|{_hasPersistedToDb}";

    private GameReviewSummary BuildReviewSummaryLocked(bool forceCompleted = false, DateTime? endedAtOverride = null)
    {
        var moves = _moves.Select(m => m.Clone()).ToList();
        var whiteTen = EvaluationService.ComputeTenTierCounts(moves, "w");
        var blackTen = EvaluationService.ComputeTenTierCounts(moves, "b");

        var whiteAcc = EvaluationService.ComputeSideAccuracy(moves, "w");
        var blackAcc = EvaluationService.ComputeSideAccuracy(moves, "b");
        var userAcc = _userColor == "b" ? blackAcc : whiteAcc;
        var oppAcc = _userColor == "b" ? whiteAcc : blackAcc;
        var avgCpl = EvaluationService.ComputeAverageCentipawnLoss(moves, _userColor);

        int? estWhiteElo = moves.Any(m => m.Color == "w")
            ? EvaluationService.EstimatePerformanceElo(whiteAcc, _whitePlayer.Rating, _blackPlayer.Rating)
            : null;
        int? estBlackElo = moves.Any(m => m.Color == "b")
            ? EvaluationService.EstimatePerformanceElo(blackAcc, _blackPlayer.Rating, _whitePlayer.Rating)
            : null;

        var legacyUserCounts = new MoveClassificationCounts();
        int userMovesCount = 0;
        foreach (var m in moves)
        {
            if (!string.Equals(m.Color, _userColor, StringComparison.OrdinalIgnoreCase))
                continue;

            userMovesCount++;
            switch (m.Classification)
            {
                case EvaluationService.TierBrilliant:
                    legacyUserCounts.Brilliant++;
                    break;
                case EvaluationService.TierGreat:
                case EvaluationService.TierBest:
                case EvaluationService.TierBook:
                    legacyUserCounts.Best++;
                    break;
                case EvaluationService.TierExcellent:
                case EvaluationService.TierGood:
                    legacyUserCounts.Good++;
                    break;
                case EvaluationService.TierInaccuracy:
                    legacyUserCounts.Inaccuracy++;
                    break;
                case EvaluationService.TierMistake:
                case EvaluationService.TierMiss:
                    legacyUserCounts.Mistake++;
                    break;
                case EvaluationService.TierBlunder:
                    legacyUserCounts.Blunder++;
                    break;
                default:
                    legacyUserCounts.Good++;
                    break;
            }
        }

        var keyMoments = EvaluationService.ExtractKeyMoments(moves, GameReviewService.MaxKeyMoments);

        var isCompleted = forceCompleted || _gamePhase == "ended" || IsDecisiveResult(_result);
        var effectivePhase = isCompleted ? "ended" : _gamePhase;
        var endedAt = isCompleted ? (endedAtOverride ?? _endedAtUtc) : null;

        bool hasCounterAttack = false;
        string? counterAttackReason = null;
        if (!isCompleted && moves.Count > 0)
        {
            var lastMove = moves[^1];
            var isOpponentMove = !string.Equals(lastMove.Color, _userColor, StringComparison.OrdinalIgnoreCase);
            if (isOpponentMove &&
                lastMove.Classification is EvaluationService.TierInaccuracy
                    or EvaluationService.TierMistake
                    or EvaluationService.TierMiss
                    or EvaluationService.TierBlunder)
            {
                hasCounterAttack = true;
                var moveText = !string.IsNullOrWhiteSpace(lastMove.PlayedMoveSan)
                    ? lastMove.PlayedMoveSan
                    : lastMove.PlayedMoveUci;
                counterAttackReason = !string.IsNullOrWhiteSpace(moveText)
                    ? $"{moveText} ({lastMove.Classification})"
                    : lastMove.Classification;
            }
        }

        var liveMoves = new List<LiveMoveFeedItem>(moves.Count);
        foreach (var m in moves)
        {
            liveMoves.Add(new LiveMoveFeedItem
            {
                Ply = m.Ply,
                MoveNumber = m.MoveNumber,
                Color = m.Color,
                San = m.PlayedMoveSan ?? m.PlayedMoveUci,
                Uci = m.PlayedMoveUci,
                FenBefore = m.FenBefore,
                FenAfter = m.FenAfter,
                EvalWhiteCp = m.EvalAfterCp,
                DeltaCp = m.DeltaCp,
                MoveAccuracyPercent = m.MoveAccuracyPercent,
                Classification = m.Classification,
                BestMoveUci = m.BestMoveUci,
                BestMoveSan = m.BestMoveSan,
                Wdl = EvaluationService.ComputeWdl(m.EvalAfterCp, m.FenAfter),
                Material = EvaluationService.ComputeMaterialBalance(m.FenAfter)
            });
        }

        var activeFen = _latestObservedFen ?? _lastFen ?? PgnService.StandardStartFen;
        var currentWdl = EvaluationService.ComputeWdl(_lastEvalWhiteCp, activeFen);
        var currentMaterial = EvaluationService.ComputeMaterialBalance(activeFen);

        return new GameReviewSummary
        {
            GameId = _gameId,
            StartedAtUtc = _startedAtUtc,
            EndedAtUtc = endedAt,
            IsCompleted = isCompleted,
            Opening = _opening?.Clone(),
            TotalPositionsRecorded = _positionsRecorded,
            UserMovesCount = userMovesCount,
            UserAccuracyPercent = userAcc,
            AverageCentipawnLoss = avgCpl,
            Counts = legacyUserCounts,
            KeyMoments = keyMoments,
            GamePhase = effectivePhase,
            Platform = _platform,
            ExternalGameId = _externalGameId,
            ArchivedGameId = _hasPersistedToDb ? _gameId : null,
            Result = _result,
            TimeControl = _timeControl,
            UserColor = _userColor,
            WhitePlayer = _whitePlayer.Clone(),
            BlackPlayer = _blackPlayer.Clone(),
            WhiteClockSeconds = _whiteClockSeconds,
            BlackClockSeconds = _blackClockSeconds,
            IsTimeTroubleTurbo = _isTimeTroubleTurbo,
            WhiteAccuracyPercent = whiteAcc,
            BlackAccuracyPercent = blackAcc,
            OpponentAccuracyPercent = oppAcc,
            EstimatedWhiteElo = estWhiteElo,
            EstimatedBlackElo = estBlackElo,
            WhiteTenTierCounts = whiteTen,
            BlackTenTierCounts = blackTen,
            Wdl = currentWdl,
            Material = currentMaterial,
            HasCounterAttackOpportunity = hasCounterAttack,
            CounterAttackReason = counterAttackReason,
            LiveMoves = liveMoves
        };
    }

    private ArchivedGameDetail BuildSnapshotLocked(DateTime? endedAtUtc)
    {
        var moves = _moves.Select(m => m.Clone()).ToList();
        var whiteCounts = EvaluationService.ComputeTenTierCounts(moves, "w");
        var blackCounts = EvaluationService.ComputeTenTierCounts(moves, "b");
        var combinedCounts = TenTierCounts.Combine(whiteCounts, blackCounts);

        var whiteAcc = EvaluationService.ComputeSideAccuracy(moves, "w");
        var blackAcc = EvaluationService.ComputeSideAccuracy(moves, "b");
        var userAcc = _userColor == "b" ? blackAcc : whiteAcc;
        var avgCpl = EvaluationService.ComputeAverageCentipawnLoss(moves, _userColor);

        int? estWhiteElo = moves.Any(m => m.Color == "w")
            ? EvaluationService.EstimatePerformanceElo(whiteAcc, _whitePlayer.Rating, _blackPlayer.Rating)
            : null;
        int? estBlackElo = moves.Any(m => m.Color == "b")
            ? EvaluationService.EstimatePerformanceElo(blackAcc, _blackPlayer.Rating, _whitePlayer.Rating)
            : null;

        var keyMoments = EvaluationService.ExtractKeyMoments(moves);

        return new ArchivedGameDetail
        {
            Summary = new ArchivedGameSummary
            {
                GameId = _gameId,
                Platform = _platform,
                ExternalGameId = _externalGameId,
                StartedAtUtc = _startedAtUtc,
                EndedAtUtc = endedAtUtc,
                WhitePlayer = _whitePlayer.Clone(),
                BlackPlayer = _blackPlayer.Clone(),
                UserColor = _userColor,
                Result = _result,
                TimeControl = _timeControl,
                OpeningEco = _opening?.Eco,
                OpeningName = _opening?.Name,
                TotalPlies = moves.Count,
                WhiteAccuracyPercent = whiteAcc,
                BlackAccuracyPercent = blackAcc,
                UserAccuracyPercent = userAcc,
                AverageCentipawnLoss = avgCpl,
                EstimatedWhiteElo = estWhiteElo,
                EstimatedBlackElo = estBlackElo,
                IsDeepReviewed = false,
                ReviewDepth = null,
                Counts = combinedCounts
            },
            WhiteCounts = whiteCounts,
            BlackCounts = blackCounts,
            Moves = moves,
            KeyMoments = keyMoments
        };
    }

    internal static (string? Uci, string? San) InferTransitionMove(
        string fenBefore,
        string fenAfter,
        string? hintUci)
    {
        if (!ChessBoard.TryParseFen(fenBefore, out var beforeBoard))
            return (hintUci, null);

        var afterPlacement = ExtractPlacement(fenAfter);
        if (afterPlacement == null)
            return (hintUci, null);

        if (!string.IsNullOrWhiteSpace(hintUci) && ChessBoard.TryParseUciMove(hintUci, out var hinted))
        {
            var legal = beforeBoard.GenerateLegalMoves();
            if (legal.Contains(hinted))
            {
                var afterHint = beforeBoard.MakeMove(hinted);
                if (string.Equals(PgnService.BuildPiecePlacement(afterHint), afterPlacement, StringComparison.Ordinal))
                {
                    var normalizedUci = PgnService.MoveToUci(hinted);
                    return (normalizedUci, beforeBoard.ToSan(normalizedUci));
                }
            }
        }

        foreach (var move in beforeBoard.GenerateLegalMoves())
        {
            var after = beforeBoard.MakeMove(move);
            if (string.Equals(PgnService.BuildPiecePlacement(after), afterPlacement, StringComparison.Ordinal))
            {
                var uci = PgnService.MoveToUci(move);
                return (uci, beforeBoard.ToSan(uci));
            }
        }

        return (hintUci, null);
    }

    private static string? ExtractPlacement(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return null;
        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0] : null;
    }

    private static bool IsDecisiveResult(string? result)
        => result is "1-0" or "0-1" or "1/2-1/2";

    private static int ClampToInt32(long value)
    {
        if (value > int.MaxValue) return int.MaxValue;
        if (value < int.MinValue) return int.MinValue;
        return (int)value;
    }
}
