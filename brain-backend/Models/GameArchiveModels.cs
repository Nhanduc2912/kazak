using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BrainBackend.Models;

/// <summary>
/// Player metadata scraped passively from Chess.com / Lichess or parsed from PGN headers.
/// Property names align 1:1 with Kazak.Desktop.Models.PlayerProfileDto.
/// </summary>
public sealed partial class PlayerProfile
{
    private static readonly Regex SafeUsernameRegex = CreateSafeUsernameRegex();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,50}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateSafeUsernameRegex();

    public string? Username { get; set; } = string.Empty;
    public int? Rating { get; set; }
    public string? ProfileUrl { get; set; }
    public string? Platform { get; set; }

    public PlayerProfile Clone() => new()
    {
        Username = Username ?? string.Empty,
        Rating = Rating,
        ProfileUrl = ProfileUrl,
        Platform = Platform
    };

    /// <summary>
    /// Validates username and constructs a strict HTTPS profile URL only for Chess.com or Lichess.
    /// Returns null for any unsupported platform or invalid username characters.
    /// </summary>
    public static string? BuildSafeProfileUrl(string? platform, string? username)
    {
        if (string.IsNullOrWhiteSpace(platform) || string.IsNullOrWhiteSpace(username))
            return null;

        var cleanUser = username.Trim();
        if (!SafeUsernameRegex.IsMatch(cleanUser))
            return null;

        var normalizedPlatform = NormalizePlatform(platform);
        return normalizedPlatform switch
        {
            "chess.com" => $"https://www.chess.com/member/{cleanUser}",
            "lichess" => $"https://lichess.org/@/{cleanUser}",
            _ => null
        };
    }

    public static string NormalizePlatform(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform))
            return "unknown";

        var lower = platform.Trim().ToLowerInvariant();
        if (lower.Contains("chess.com", StringComparison.Ordinal))
            return "chess.com";
        if (lower.Contains("lichess", StringComparison.Ordinal))
            return "lichess";
        if (lower is "pgn" or "manual" or "local" or "unknown")
            return lower;

        return lower.Length <= 32 ? lower : lower[..32];
    }

    public static bool IsSafeUsername(string? username)
        => !string.IsNullOrWhiteSpace(username) && SafeUsernameRegex.IsMatch(username.Trim());

    public static string? SanitizeProfileUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return null;

        var trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.Host.ToLowerInvariant() is "www.chess.com" or "chess.com" or "lichess.org"
            ? trimmed
            : null;
    }
}

/// <summary>
/// 10-tier chess move classification tally used by deep post-game review and Game Summary Badges.
/// Property names align 1:1 with Kazak.Desktop.Models.TenTierCountsDto.
/// </summary>
public sealed class TenTierCounts
{
    public int Brilliant { get; set; }
    public int Great { get; set; }
    public int Best { get; set; }
    public int Excellent { get; set; }
    public int Good { get; set; }
    public int Book { get; set; }
    public int Inaccuracy { get; set; }
    public int Mistake { get; set; }
    public int Miss { get; set; }
    public int Blunder { get; set; }

    [JsonIgnore]
    public int Total =>
        Brilliant + Great + Best + Excellent + Good + Book + Inaccuracy + Mistake + Miss + Blunder;

    public void Increment(string? classification)
    {
        switch (classification)
        {
            case "Brilliant": Brilliant++; break;
            case "Great": Great++; break;
            case "Best": Best++; break;
            case "Excellent": Excellent++; break;
            case "Good": Good++; break;
            case "Book": Book++; break;
            case "Inaccuracy": Inaccuracy++; break;
            case "Mistake": Mistake++; break;
            case "Miss": Miss++; break;
            case "Blunder": Blunder++; break;
        }
    }

    public TenTierCounts Clone() => new()
    {
        Brilliant = Brilliant,
        Great = Great,
        Best = Best,
        Excellent = Excellent,
        Good = Good,
        Book = Book,
        Inaccuracy = Inaccuracy,
        Mistake = Mistake,
        Miss = Miss,
        Blunder = Blunder
    };

    public static TenTierCounts Combine(TenTierCounts? a, TenTierCounts? b) => new()
    {
        Brilliant = (a?.Brilliant ?? 0) + (b?.Brilliant ?? 0),
        Great = (a?.Great ?? 0) + (b?.Great ?? 0),
        Best = (a?.Best ?? 0) + (b?.Best ?? 0),
        Excellent = (a?.Excellent ?? 0) + (b?.Excellent ?? 0),
        Good = (a?.Good ?? 0) + (b?.Good ?? 0),
        Book = (a?.Book ?? 0) + (b?.Book ?? 0),
        Inaccuracy = (a?.Inaccuracy ?? 0) + (b?.Inaccuracy ?? 0),
        Mistake = (a?.Mistake ?? 0) + (b?.Mistake ?? 0),
        Miss = (a?.Miss ?? 0) + (b?.Miss ?? 0),
        Blunder = (a?.Blunder ?? 0) + (b?.Blunder ?? 0)
    };
}

/// <summary>
/// Single reviewed half-move (ply) inside an archived game detail response.
/// Property names align 1:1 with Kazak.Desktop.Models.ArchivedGameMoveDto.
/// </summary>
public sealed class ArchivedGameMove
{
    public int Ply { get; set; }
    public int MoveNumber { get; set; }
    public string Color { get; set; } = "w";
    public string FenBefore { get; set; } = string.Empty;
    public string FenAfter { get; set; } = string.Empty;
    public string PlayedMoveUci { get; set; } = string.Empty;
    public string? PlayedMoveSan { get; set; }
    public string? BestMoveUci { get; set; }
    public string? BestMoveSan { get; set; }
    public int EvalBeforeCp { get; set; }
    public int EvalAfterCp { get; set; }
    public int DeltaCp { get; set; }
    public double MoveAccuracyPercent { get; set; }
    public string Classification { get; set; } = "Unknown";
    public string? CoachExplanation { get; set; }
    public List<MoveInfo> TopLines { get; set; } = [];
    public bool IsKeyMoment { get; set; }

    public ArchivedGameMove Clone() => new()
    {
        Ply = Ply,
        MoveNumber = MoveNumber,
        Color = Color,
        FenBefore = FenBefore,
        FenAfter = FenAfter,
        PlayedMoveUci = PlayedMoveUci,
        PlayedMoveSan = PlayedMoveSan,
        BestMoveUci = BestMoveUci,
        BestMoveSan = BestMoveSan,
        EvalBeforeCp = EvalBeforeCp,
        EvalAfterCp = EvalAfterCp,
        DeltaCp = DeltaCp,
        MoveAccuracyPercent = MoveAccuracyPercent,
        Classification = Classification,
        CoachExplanation = CoachExplanation,
        TopLines = TopLines?.Select(m => m.Clone()).ToList() ?? [],
        IsKeyMoment = IsKeyMoment
    };
}

/// <summary>
/// Summary row for a persisted game in the local archive list.
/// Property names align 1:1 with Kazak.Desktop.Models.ArchivedGameSummaryDto.
/// </summary>
public sealed class ArchivedGameSummary
{
    public string GameId { get; set; } = string.Empty;
    public string Platform { get; set; } = "unknown";
    public string? ExternalGameId { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public PlayerProfile WhitePlayer { get; set; } = new();
    public PlayerProfile BlackPlayer { get; set; } = new();
    public string UserColor { get; set; } = "w";
    public string Result { get; set; } = "*";
    public string? TimeControl { get; set; }
    public string? OpeningEco { get; set; }
    public string? OpeningName { get; set; }
    public int TotalPlies { get; set; }
    public double WhiteAccuracyPercent { get; set; }
    public double BlackAccuracyPercent { get; set; }
    public double UserAccuracyPercent { get; set; }
    public double AverageCentipawnLoss { get; set; }
    public int? EstimatedWhiteElo { get; set; }
    public int? EstimatedBlackElo { get; set; }
    public bool IsDeepReviewed { get; set; }
    public int? ReviewDepth { get; set; }
    public TenTierCounts Counts { get; set; } = new();

    public ArchivedGameSummary Clone() => new()
    {
        GameId = GameId,
        Platform = Platform,
        ExternalGameId = ExternalGameId,
        StartedAtUtc = StartedAtUtc,
        EndedAtUtc = EndedAtUtc,
        WhitePlayer = (WhitePlayer ?? new PlayerProfile()).Clone(),
        BlackPlayer = (BlackPlayer ?? new PlayerProfile()).Clone(),
        UserColor = UserColor,
        Result = Result,
        TimeControl = TimeControl,
        OpeningEco = OpeningEco,
        OpeningName = OpeningName,
        TotalPlies = TotalPlies,
        WhiteAccuracyPercent = WhiteAccuracyPercent,
        BlackAccuracyPercent = BlackAccuracyPercent,
        UserAccuracyPercent = UserAccuracyPercent,
        AverageCentipawnLoss = AverageCentipawnLoss,
        EstimatedWhiteElo = EstimatedWhiteElo,
        EstimatedBlackElo = EstimatedBlackElo,
        IsDeepReviewed = IsDeepReviewed,
        ReviewDepth = ReviewDepth,
        Counts = (Counts ?? new TenTierCounts()).Clone()
    };
}

/// <summary>
/// Full archived game record including move-by-move evaluations, PGN, and per-side 10-tier counts.
/// Property names align 1:1 with Kazak.Desktop.Models.ArchivedGameDetailDto.
/// </summary>
public sealed class ArchivedGameDetail
{
    public ArchivedGameSummary Summary { get; set; } = new();
    public string? Pgn { get; set; }
    public TenTierCounts WhiteCounts { get; set; } = new();
    public TenTierCounts BlackCounts { get; set; } = new();
    public List<ArchivedGameMove> Moves { get; set; } = [];
    public List<ReviewKeyMoment> KeyMoments { get; set; } = [];

    public ArchivedGameDetail Clone() => new()
    {
        Summary = (Summary ?? new ArchivedGameSummary()).Clone(),
        Pgn = Pgn,
        WhiteCounts = (WhiteCounts ?? new TenTierCounts()).Clone(),
        BlackCounts = (BlackCounts ?? new TenTierCounts()).Clone(),
        Moves = Moves?.Select(m => m.Clone()).ToList() ?? [],
        KeyMoments = KeyMoments?.Select(m => m.Clone()).ToList() ?? []
    };
}

/// <summary>
/// Real-time progress payload broadcast via SignalR ("ReceiveBatchReviewProgress")
/// during deep batch game review.
/// Primary property names align 1:1 with Kazak.Desktop.Models.BatchReviewProgressDto;
/// read-only aliases (CurrentPly, Percent, Error) are also serialized for convenience.
/// </summary>
public sealed class BatchReviewProgress
{
    public string GameId { get; set; } = string.Empty;
    public int CompletedPlies { get; set; }
    public int TotalPlies { get; set; }
    public int TargetDepth { get; set; }
    public double PercentComplete { get; set; }
    public string Status { get; set; } = "pending";
    public string? CurrentMoveSan { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public int CurrentPly => CompletedPlies;
    public double Percent => PercentComplete;
    public string? Error => ErrorMessage;

    public BatchReviewProgress Clone() => new()
    {
        GameId = GameId,
        CompletedPlies = CompletedPlies,
        TotalPlies = TotalPlies,
        TargetDepth = TargetDepth,
        PercentComplete = PercentComplete,
        Status = Status,
        CurrentMoveSan = CurrentMoveSan,
        ErrorMessage = ErrorMessage,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// <summary>
/// Request payload for POST /api/games/import-pgn.
/// Property names align with Kazak.Desktop.Models.PgnImportRequestDto plus optional Title.
/// </summary>
public sealed class PgnImportRequest
{
    public string Pgn { get; set; } = string.Empty;
    public string? Title { get; set; }
    public string? UserColor { get; set; }
    public string? Platform { get; set; }
    public bool RunDeepReview { get; set; }
    public int? TargetDepth { get; set; }
}

/// <summary>
/// Request payload for POST /api/games/sandbox-analyze (What-if / Retry Mistake analysis
/// without mutating live AnalysisStateService).
/// </summary>
public sealed class SandboxAnalyzeRequest
{
    public string Fen { get; set; } = string.Empty;
    public int? Depth { get; set; }
    public int? MultiPv { get; set; }
    public bool IncludeThreat { get; set; }
}

/// <summary>
/// Aggregated player performance metrics computed from archived games in SQLite.
/// Property names align 1:1 with Kazak.Desktop.Models.PlayerInsightsDto.
/// </summary>
public sealed class PlayerInsightsDto
{
    public int TotalGames { get; set; }
    public int CompletedGames { get; set; }
    public int InProgressGames { get; set; }
    public int Wins { get; set; }
    public int Draws { get; set; }
    public int Losses { get; set; }
    public double WinRatePercent { get; set; }
    public double AverageUserAccuracyPercent { get; set; }
    public string? BestOpeningEco { get; set; }
    public string? BestOpeningName { get; set; }
    public int BestOpeningGames { get; set; }
    public double BestOpeningWinRatePercent { get; set; }

    public PlayerInsightsDto Clone() => new()
    {
        TotalGames = TotalGames,
        CompletedGames = CompletedGames,
        InProgressGames = InProgressGames,
        Wins = Wins,
        Draws = Draws,
        Losses = Losses,
        WinRatePercent = WinRatePercent,
        AverageUserAccuracyPercent = AverageUserAccuracyPercent,
        BestOpeningEco = BestOpeningEco,
        BestOpeningName = BestOpeningName,
        BestOpeningGames = BestOpeningGames,
        BestOpeningWinRatePercent = BestOpeningWinRatePercent
    };
}

/// <summary>
/// Passive live game metadata attached by the Chrome extension on POST /api/analyze.
/// </summary>
public sealed class LiveGameMeta
{
    public string? Platform { get; set; }
    public string? ExternalGameId { get; set; }
    public PlayerProfile? WhitePlayer { get; set; }
    public PlayerProfile? BlackPlayer { get; set; }
    public string? UserColor { get; set; }
    public int? MoveCount { get; set; }
    public string? LastMoveUci { get; set; }
    public string? GameResult { get; set; }
    public string? TimeControl { get; set; }
    public bool IsNewGame { get; set; }
    public string? GamePhase { get; set; }
    public List<string>? MoveHistorySan { get; set; }
    public int? WhiteClockSeconds { get; set; }
    public int? BlackClockSeconds { get; set; }
    public bool TimeTroubleTurbo { get; set; }

    public LiveGameMeta Clone() => new()
    {
        Platform = Platform,
        ExternalGameId = ExternalGameId,
        WhitePlayer = WhitePlayer?.Clone(),
        BlackPlayer = BlackPlayer?.Clone(),
        UserColor = UserColor,
        MoveCount = MoveCount,
        LastMoveUci = LastMoveUci,
        GameResult = GameResult,
        TimeControl = TimeControl,
        IsNewGame = IsNewGame,
        GamePhase = GamePhase,
        MoveHistorySan = MoveHistorySan != null ? [.. MoveHistorySan] : null,
        WhiteClockSeconds = WhiteClockSeconds,
        BlackClockSeconds = BlackClockSeconds,
        TimeTroubleTurbo = TimeTroubleTurbo
    };
}

/// <summary>
/// Extended analysis request carrying optional passive LiveGameMeta from the Chrome extension,
/// inheriting AnalysisRequest for full backwards compatibility.
/// </summary>
public sealed class AnalysisRequestWithMeta : AnalysisRequest
{
    public LiveGameMeta? GameMeta { get; set; }
}
