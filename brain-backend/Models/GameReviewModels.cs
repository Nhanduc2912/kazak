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
/// Per-ply live move entry included in unified <see cref="GameReviewSummary"/> for Live Virtual Board scrubbing.
/// </summary>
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
    public WdlInfo Wdl { get; set; } = new();
    public MaterialBalanceInfo Material { get; set; } = new();

    public LiveMoveFeedItem Clone() => new()
    {
        Ply = Ply,
        MoveNumber = MoveNumber,
        Color = Color,
        San = San,
        Uci = Uci,
        FenBefore = FenBefore,
        FenAfter = FenAfter,
        EvalWhiteCp = EvalWhiteCp,
        DeltaCp = DeltaCp,
        MoveAccuracyPercent = MoveAccuracyPercent,
        Classification = Classification,
        BestMoveUci = BestMoveUci,
        BestMoveSan = BestMoveSan,
        Wdl = (Wdl ?? new WdlInfo()).Clone(),
        Material = (Material ?? new MaterialBalanceInfo()).Clone()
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

    public string GamePhase { get; set; } = "lobby";
    public string Platform { get; set; } = "unknown";
    public string? ExternalGameId { get; set; }
    public string? ArchivedGameId { get; set; }
    public string Result { get; set; } = "*";
    public string? TimeControl { get; set; }
    public string UserColor { get; set; } = "w";
    public PlayerProfile WhitePlayer { get; set; } = new();
    public PlayerProfile BlackPlayer { get; set; } = new();
    public int? WhiteClockSeconds { get; set; }
    public int? BlackClockSeconds { get; set; }
    public bool IsTimeTroubleTurbo { get; set; }
    public double WhiteAccuracyPercent { get; set; }
    public double BlackAccuracyPercent { get; set; }
    public double OpponentAccuracyPercent { get; set; }
    public int? EstimatedWhiteElo { get; set; }
    public int? EstimatedBlackElo { get; set; }
    public TenTierCounts WhiteTenTierCounts { get; set; } = new();
    public TenTierCounts BlackTenTierCounts { get; set; } = new();
    public WdlInfo Wdl { get; set; } = new();
    public MaterialBalanceInfo Material { get; set; } = new();
    public bool HasCounterAttackOpportunity { get; set; }
    public string? CounterAttackReason { get; set; }
    public string? CounterAttackText => CounterAttackReason;
    public List<LiveMoveFeedItem> LiveMoves { get; set; } = [];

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
        KeyMoments = KeyMoments?.Select(m => m.Clone()).ToList() ?? [],
        GamePhase = GamePhase,
        Platform = Platform,
        ExternalGameId = ExternalGameId,
        ArchivedGameId = ArchivedGameId,
        Result = Result,
        TimeControl = TimeControl,
        UserColor = UserColor,
        WhitePlayer = (WhitePlayer ?? new PlayerProfile()).Clone(),
        BlackPlayer = (BlackPlayer ?? new PlayerProfile()).Clone(),
        WhiteClockSeconds = WhiteClockSeconds,
        BlackClockSeconds = BlackClockSeconds,
        IsTimeTroubleTurbo = IsTimeTroubleTurbo,
        WhiteAccuracyPercent = WhiteAccuracyPercent,
        BlackAccuracyPercent = BlackAccuracyPercent,
        OpponentAccuracyPercent = OpponentAccuracyPercent,
        EstimatedWhiteElo = EstimatedWhiteElo,
        EstimatedBlackElo = EstimatedBlackElo,
        WhiteTenTierCounts = (WhiteTenTierCounts ?? new TenTierCounts()).Clone(),
        BlackTenTierCounts = (BlackTenTierCounts ?? new TenTierCounts()).Clone(),
        Wdl = (Wdl ?? new WdlInfo()).Clone(),
        Material = (Material ?? new MaterialBalanceInfo()).Clone(),
        HasCounterAttackOpportunity = HasCounterAttackOpportunity,
        CounterAttackReason = CounterAttackReason,
        LiveMoves = LiveMoves?.Select(m => m.Clone()).ToList() ?? []
    };
}
