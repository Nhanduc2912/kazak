using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BrainBackend.Models;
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
        if (string.IsNullOrWhiteSpace(s.WhitePlayer.ProfileUrl))
            s.WhitePlayer.ProfileUrl = PlayerProfile.BuildSafeProfileUrl(s.Platform, s.WhitePlayer.Username);
        if (string.IsNullOrWhiteSpace(s.BlackPlayer.ProfileUrl))
            s.BlackPlayer.ProfileUrl = PlayerProfile.BuildSafeProfileUrl(s.Platform, s.BlackPlayer.Username);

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
/// Thread-safe singleton tracking active live game metadata and moves received via
/// POST /api/analyze (with optional gameMeta), automatically persisting finished or superseded
/// games into <see cref="IGameArchiveRepository"/>.
/// </summary>
public sealed class LiveGameArchiveSession
{
    private readonly object _lock = new();
    private readonly IGameArchiveRepository _repository;
    private readonly PgnService _pgnService;
    private readonly ILogger<LiveGameArchiveSession> _logger;
    private readonly TimeProvider _timeProvider;

    private string _gameId = string.Empty;
    private DateTime _startedAtUtc;
    private string _platform = "unknown";
    private string? _externalGameId;
    private PlayerProfile _whitePlayer = new();
    private PlayerProfile _blackPlayer = new();
    private string _userColor = "w";
    private string _result = "*";
    private string? _timeControl;
    private OpeningInfo? _opening;

    private int _positionsRecorded;
    private string? _lastPositionKey;
    private string? _lastFen;
    private int _lastEvalWhiteCp;
    private List<MoveInfo> _lastBestMoves = [];
    private MoveInfo? _lastBrilliantMove;
    private double _lastOpponentWinDrop;
    private string? _lastPersistedSignature;
    private readonly List<ArchivedGameMove> _moves = [];

    public LiveGameArchiveSession(
        IGameArchiveRepository repository,
        PgnService pgnService,
        ILogger<LiveGameArchiveSession> logger,
        TimeProvider? timeProvider = null)
    {
        _repository = repository;
        _pgnService = pgnService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        ResetLocked(_timeProvider.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    /// Records an analyzed live position and associated optional metadata.
    /// Auto-persists the previous game when <c>gameMeta.isNewGame == true</c> (>= 2 recorded positions),
    /// and auto-persists the current game when <c>gameMeta.gameResult</c> becomes decisive (1-0, 0-1, 1/2-1/2).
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
        ArchivedGameDetail? currentDecisiveToSave = null;

        lock (_lock)
        {
            if (gameMeta?.IsNewGame == true)
            {
                if (_positionsRecorded >= 2)
                {
                    previousToSave = BuildSnapshotLocked(endedAtUtc: nowUtc);
                }

                ResetLocked(nowUtc);
            }

            MergeMetaLocked(gameMeta, result.IsWhiteBottom);
            RecordPositionLocked(result, gameMeta?.LastMoveUci);

            if (IsDecisiveResult(_result) && _positionsRecorded >= 2)
            {
                var sig = $"{_gameId}|{_moves.Count}|{_result}|{_whitePlayer.Username}|{_blackPlayer.Username}";
                if (!string.Equals(_lastPersistedSignature, sig, StringComparison.Ordinal))
                {
                    currentDecisiveToSave = BuildSnapshotLocked(endedAtUtc: nowUtc);
                    _lastPersistedSignature = sig;
                }
            }
        }

        string? savedId = null;

        if (previousToSave != null)
        {
            await PersistSafeAsync(previousToSave, "new-game transition", ct);
            savedId = previousToSave.Summary.GameId;
        }

        if (currentDecisiveToSave != null)
        {
            await PersistSafeAsync(currentDecisiveToSave, $"decisive result ({currentDecisiveToSave.Summary.Result})", ct);
            savedId = currentDecisiveToSave.Summary.GameId;
        }

        return savedId;
    }

    /// <summary>
    /// Persists the current live game (if >= 2 positions were recorded) and resets session state.
    /// Invoked by POST /api/analyze/reset.
    /// </summary>
    public async Task<string?> ArchiveAndResetAsync(CancellationToken ct = default)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        ArchivedGameDetail? snapshot = null;

        lock (_lock)
        {
            if (_positionsRecorded >= 2)
            {
                snapshot = BuildSnapshotLocked(endedAtUtc: nowUtc);
            }

            ResetLocked(nowUtc);
        }

        if (snapshot != null)
        {
            await PersistSafeAsync(snapshot, "reset", ct);
            return snapshot.Summary.GameId;
        }

        return null;
    }

    private async Task PersistSafeAsync(ArchivedGameDetail detail, string reason, CancellationToken ct)
    {
        try
        {
            detail.Pgn = _pgnService.ExportPgn(detail);
            await _repository.SaveOrUpdateGameAsync(detail, ct);
            _logger.LogInformation(
                "[LiveGameArchiveSession] Auto-archived live game {GameId} ({Reason}) | Platform={Platform} | Plies={Plies} | Result={Result}",
                detail.Summary.GameId, reason, detail.Summary.Platform, detail.Summary.TotalPlies, detail.Summary.Result);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "[LiveGameArchiveSession] Failed to auto-archive live game {GameId} ({Reason})",
                detail.Summary.GameId, reason);
        }
    }

    private void ResetLocked(DateTime nowUtc)
    {
        _gameId = $"live-{nowUtc:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        _startedAtUtc = nowUtc;
        _platform = "unknown";
        _externalGameId = null;
        _whitePlayer = new PlayerProfile();
        _blackPlayer = new PlayerProfile();
        _userColor = "w";
        _result = "*";
        _timeControl = null;
        _opening = null;
        _positionsRecorded = 0;
        _lastPositionKey = null;
        _lastFen = null;
        _lastEvalWhiteCp = 0;
        _lastBestMoves = [];
        _lastBrilliantMove = null;
        _lastOpponentWinDrop = 0.0;
        _lastPersistedSignature = null;
        _moves.Clear();
    }

    private void MergeMetaLocked(LiveGameMeta? meta, bool isWhiteBottom)
    {
        _userColor = isWhiteBottom ? "w" : "b";

        if (meta == null)
            return;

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

        var normalizedResult = GameArchiveRepository.NormalizeResult(meta.GameResult);
        if (IsDecisiveResult(normalizedResult))
            _result = normalizedResult;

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

        if (!string.IsNullOrWhiteSpace(target.Username))
        {
            target.ProfileUrl = PlayerProfile.BuildSafeProfileUrl(platform, target.Username);
        }
    }

    private void RecordPositionLocked(AnalysisResult result, string? hintLastMoveUci)
    {
        var positionKey = GameReviewService.NormalizePositionKey(result.Fen);
        if (positionKey == null)
            return;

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
            var isBook = result.Opening?.IsBookPosition == true;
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

    private ArchivedGameDetail BuildSnapshotLocked(DateTime endedAtUtc)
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
