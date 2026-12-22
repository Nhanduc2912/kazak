using System.Text.Json.Serialization;

namespace BrainBackend.Models;

/// <summary>
/// Move classification tally for a passive in-session game review.
/// </summary>
public sealed class MoveClassificationCounts
{
    public int Brilliant { get; set; }
    public int Best { get; set; }
    public int Good { get; set; }
    public int Inaccuracy { get; set; }
    public int Mistake { get; set; }
    public int Blunder { get; set; }

    [JsonIgnore]
    public int Total => Brilliant + Best + Good + Inaccuracy + Mistake + Blunder;

    public MoveClassificationCounts Clone() => new()
    {
        Brilliant = Brilliant,
        Best = Best,
        Good = Good,
        Inaccuracy = Inaccuracy,
        Mistake = Mistake,
        Blunder = Blunder
    };
}

/// <summary>
/// Highlighted turning point (Blunder, Mistake, or Brilliant move) in a reviewed game.
/// </summary>
public sealed class ReviewKeyMoment
{
    public int MoveIndex { get; set; }
    public string Fen { get; set; } = string.Empty;
    public int EvalAfterCp { get; set; }
    public int DeltaCp { get; set; }
    public string Classification { get; set; } = "Unknown";
    public string? SuggestedMove { get; set; }
    public string? SuggestedSan { get; set; }

    public ReviewKeyMoment Clone() => new()
    {
        MoveIndex = MoveIndex,
        Fen = Fen,
        EvalAfterCp = EvalAfterCp,
        DeltaCp = DeltaCp,
        Classification = Classification,
        SuggestedMove = SuggestedMove,
        SuggestedSan = SuggestedSan
    };
}

/// <summary>
/// Internal per-position record tracked passively during an active game session.
/// </summary>
public sealed class GameReviewMoveRecord
{
    public int MoveIndex { get; set; }
    public string Fen { get; set; } = string.Empty;
    public string PositionKey { get; set; } = string.Empty;
    public bool IsUserMove { get; set; }
    public int EvalBeforeCp { get; set; }
    public int EvalAfterCp { get; set; }
    public int DeltaCp { get; set; }
    public double MoveAccuracyPercent { get; set; }
    public string Classification { get; set; } = "Unknown";
    public string? SuggestedMove { get; set; }
    public string? SuggestedSan { get; set; }
    public DateTime RecordedAtUtc { get; set; }

    public GameReviewMoveRecord Clone() => new()
    {
        MoveIndex = MoveIndex,
        Fen = Fen,
        PositionKey = PositionKey,
        IsUserMove = IsUserMove,
        EvalBeforeCp = EvalBeforeCp,
        EvalAfterCp = EvalAfterCp,
        DeltaCp = DeltaCp,
        MoveAccuracyPercent = MoveAccuracyPercent,
        Classification = Classification,
        SuggestedMove = SuggestedMove,
        SuggestedSan = SuggestedSan,
        RecordedAtUtc = RecordedAtUtc
    };
}

/// <summary>
/// Passive post-game / in-session review summary returned by GET /api/review/{current,last}
/// and broadcast via SignalR "ReceiveReviewSummary".
/// </summary>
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

    public GameReviewSummary Clone() => new()
    {
        GameId = GameId,
        StartedAtUtc = StartedAtUtc,
        EndedAtUtc = EndedAtUtc,
        IsCompleted = IsCompleted,
        Opening = Opening?.Clone(),
        TotalPositionsRecorded = TotalPositionsRecorded,
        UserMovesCount = UserMovesCount,
        UserAccuracyPercent = UserAccuracyPercent,
        AverageCentipawnLoss = AverageCentipawnLoss,
        Counts = (Counts ?? new MoveClassificationCounts()).Clone(),
        KeyMoments = KeyMoments?.Select(m => m.Clone()).ToList() ?? []
    };
}
