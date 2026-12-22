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

public sealed class GameReviewSummary
{
    public string GameId { get; set; } = string.Empty;
    public DateTime StartedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public bool IsCompleted { get; set; }
    public OpeningInfo? Opening { get; set; }
    public int TotalPositionsRecorded { get; set; }
    public int UserMovesCount { get; set; }
    public double UserAccuracyPercent { get; set; }
    public double AverageCentipawnLoss { get; set; }
    public MoveClassificationCounts Counts { get; set; } = new();
    public List<ReviewKeyMoment> KeyMoments { get; set; } = [];
}
