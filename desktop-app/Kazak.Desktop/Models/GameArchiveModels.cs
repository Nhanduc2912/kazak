using System.Text.Json.Serialization;

namespace Kazak.Desktop.Models;

/// <summary>
/// Player metadata scraped passively from Chess.com / Lichess or parsed from PGN headers.
/// </summary>
public sealed class PlayerProfileDto
{
    public string Username { get; set; } = string.Empty;
    public int? Rating { get; set; }
    public string? ProfileUrl { get; set; }
    public string? Platform { get; set; }
}

/// <summary>
/// 10-tier chess move classification tally used by deep post-game review.
/// </summary>
public sealed class TenTierCountsDto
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
}

/// <summary>
/// Single reviewed half-move (ply) inside an archived game detail response.
/// </summary>
public sealed class ArchivedGameMoveDto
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
}

/// <summary>
/// Summary row for a persisted game in the local archive list.
/// </summary>
public sealed class ArchivedGameSummaryDto
{
    public string GameId { get; set; } = string.Empty;
    public string Platform { get; set; } = "unknown";
    public string? ExternalGameId { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public PlayerProfileDto WhitePlayer { get; set; } = new();
    public PlayerProfileDto BlackPlayer { get; set; } = new();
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
    public TenTierCountsDto Counts { get; set; } = new();
}

/// <summary>
/// Full archived game record including move-by-move evaluations, PGN, and per-side 10-tier counts.
/// </summary>
public sealed class ArchivedGameDetailDto
{
    public ArchivedGameSummaryDto Summary { get; set; } = new();
    public string? Pgn { get; set; }
    public TenTierCountsDto WhiteCounts { get; set; } = new();
    public TenTierCountsDto BlackCounts { get; set; } = new();
    public List<ArchivedGameMoveDto> Moves { get; set; } = [];
    public List<ReviewKeyMoment> KeyMoments { get; set; } = [];
}

/// <summary>
/// Real-time progress payload broadcast via SignalR ("ReceiveBatchReviewProgress")
/// during deep batch game review.
/// </summary>
public sealed class BatchReviewProgressDto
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
}

/// <summary>
/// Request payload for importing a raw PGN string into the local game archive.
/// </summary>
public sealed class PgnImportRequestDto
{
    public string Pgn { get; set; } = string.Empty;
    public string? UserColor { get; set; }
    public string? Platform { get; set; }
    public bool RunDeepReview { get; set; }
    public int? TargetDepth { get; set; }
}

/// <summary>
/// Aggregated player performance KPIs returned by GET /api/games/insights.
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
}
