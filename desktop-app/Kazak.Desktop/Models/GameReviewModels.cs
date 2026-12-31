namespace Kazak.Desktop.Models;

public sealed class MoveClassificationCounts
{
    public int Brilliant { get; set; }
    public int Best { get; set; }
    public int Good { get; set; }
    public int Inaccuracy { get; set; }
    public int Mistake { get; set; }
    public int Blunder { get; set; }
}

public sealed class ReviewKeyMoment
{
    public int MoveIndex { get; set; }
    public string Fen { get; set; } = string.Empty;
    public int EvalAfterCp { get; set; }
    public int DeltaCp { get; set; }
    public string Classification { get; set; } = "Unknown";
    public string? SuggestedMove { get; set; }
    public string? SuggestedSan { get; set; }
}

public sealed class LiveMoveFeedItem
{
    public int Ply { get; set; }
    public int MoveNumber { get; set; }
    public string Color { get; set; } = "w";
    public string San { get; set; } = string.Empty;
    public string Uci { get; set; } = string.Empty;
    public string FenBefore { get; set; } = string.Empty;
    public string FenAfter { get; set; } = string.Empty;
    public int EvalWhiteCp { get; set; }
    public int DeltaCp { get; set; }
    public double MoveAccuracyPercent { get; set; }
    public string Classification { get; set; } = "Unknown";
    public string? BestMoveUci { get; set; }
    public string? BestMoveSan { get; set; }
    public WdlInfo? Wdl { get; set; }
    public MaterialBalanceInfo? Material { get; set; }
}

public sealed class GameReviewSummary
{
    public string GameId { get; set; } = string.Empty;
    public DateTime StartedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public bool IsCompleted { get; set; }
    public string GamePhase { get; set; } = "lobby";
    public string Platform { get; set; } = "unknown";
    public string? ExternalGameId { get; set; }
    public string? ArchivedGameId { get; set; }
    public string Result { get; set; } = "*";
    public string? TimeControl { get; set; }
    public string UserColor { get; set; } = "w";
    public PlayerProfileDto WhitePlayer { get; set; } = new();
    public PlayerProfileDto BlackPlayer { get; set; } = new();
    public int? WhiteClockSeconds { get; set; }
    public int? BlackClockSeconds { get; set; }
    public bool IsTimeTroubleTurbo { get; set; }
    public OpeningInfo? Opening { get; set; }
    public int TotalPositionsRecorded { get; set; }
    public int UserMovesCount { get; set; }
    public double WhiteAccuracyPercent { get; set; }
    public double BlackAccuracyPercent { get; set; }
    public double UserAccuracyPercent { get; set; }
    public double OpponentAccuracyPercent { get; set; }
    public double AverageCentipawnLoss { get; set; }
    public int? EstimatedWhiteElo { get; set; }
    public int? EstimatedBlackElo { get; set; }
    public TenTierCountsDto WhiteTenTierCounts { get; set; } = new();
    public TenTierCountsDto BlackTenTierCounts { get; set; } = new();
    public MoveClassificationCounts Counts { get; set; } = new();
    public WdlInfo? Wdl { get; set; }
    public MaterialBalanceInfo? Material { get; set; }
    public bool HasCounterAttackOpportunity { get; set; }
    public string? CounterAttackReason { get; set; }
    public string? CounterAttackText { get; set; }
    public List<LiveMoveFeedItem> LiveMoves { get; set; } = [];
    public List<ReviewKeyMoment> KeyMoments { get; set; } = [];
}
