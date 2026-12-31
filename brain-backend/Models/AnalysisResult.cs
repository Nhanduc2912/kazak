namespace BrainBackend.Models;

public class MoveInfo
{
    public string Move { get; set; } = string.Empty;
    public int Score { get; set; }
    public int Depth { get; set; }
    public string? San { get; set; }
    public bool IsBrilliant { get; set; }

    public MoveInfo Clone() => new()
    {
        Move = Move,
        Score = Score,
        Depth = Depth,
        San = San,
        IsBrilliant = IsBrilliant
    };
}

public class WdlInfo
{
    public double WhiteWinPercent { get; set; }
    public double DrawPercent { get; set; }
    public double BlackWinPercent { get; set; }

    public WdlInfo Clone() => new()
    {
        WhiteWinPercent = WhiteWinPercent,
        DrawPercent = DrawPercent,
        BlackWinPercent = BlackWinPercent
    };
}

public class MaterialBalanceInfo
{
    public int WhitePoints { get; set; }
    public int BlackPoints { get; set; }
    public int NetWhiteAdvantage { get; set; }
    public List<string> CapturedByWhite { get; set; } = [];
    public List<string> CapturedByBlack { get; set; } = [];

    public MaterialBalanceInfo Clone() => new()
    {
        WhitePoints = WhitePoints,
        BlackPoints = BlackPoints,
        NetWhiteAdvantage = NetWhiteAdvantage,
        CapturedByWhite = CapturedByWhite != null ? [.. CapturedByWhite] : [],
        CapturedByBlack = CapturedByBlack != null ? [.. CapturedByBlack] : []
    };
}

public class AnalysisResult
{
    /// <summary>Top N best moves from Stockfish (MultiPV).</summary>
    public List<MoveInfo> BestMoves { get; set; } = [];

    /// <summary>Current evaluation in centipawns (from White's perspective).</summary>
    public int Evaluation { get; set; }

    /// <summary>Classification of the last move: Blunder/Mistake/Inaccuracy/Good/Best/Brilliant.</summary>
    public string Classification { get; set; } = "Unknown";

    /// <summary>Delta centipawns compared to the previous position.</summary>
    public int Delta { get; set; }

    /// <summary>Bounding box of the board, relayed back to UI clients.</summary>
    public BoardBBox Bbox { get; set; } = new();

    /// <summary>True if White is at the bottom of the board, false if Black is at the bottom.</summary>
    public bool IsWhiteBottom { get; set; } = true;

    /// <summary>FEN of the analyzed position.</summary>
    public string Fen { get; set; } = string.Empty;

    /// <summary>Flagged brilliant sacrifice move candidate when brilliant mode is active, or null.</summary>
    public MoveInfo? BrilliantMove { get; set; }

    /// <summary>True if this result was computed with brilliant search mode enabled.</summary>
    public bool BrilliantMode { get; set; }

    /// <summary>Opponent's best immediate threat move (UCI) from null-move lookup when ShowThreatArrow is active, or null.</summary>
    public string? ThreatMove { get; set; }

    /// <summary>Matched ECO opening information (current book position or sticky out-of-book), or null.</summary>
    public OpeningInfo? Opening { get; set; }

    /// <summary>Win / Draw / Loss probability percentages (1 decimal place, summing to 100.0).</summary>
    public WdlInfo Wdl { get; set; } = new();

    /// <summary>Material balance points and captured piece lists for both sides.</summary>
    public MaterialBalanceInfo Material { get; set; } = new();

    /// <summary>True when fast time-trouble turbo (&lt; 15s) search was activated for this position.</summary>
    public bool IsTimeTroubleTurbo { get; set; }

    /// <summary>Current live game lifecycle phase: "lobby" | "playing" | "ended".</summary>
    public string GamePhase { get; set; } = "playing";

    /// <summary>Current persisted settings echoed so clients can stay in sync without extra requests.</summary>
    public KazakSettings Settings { get; set; } = new();

    public AnalysisResult Clone() => new()
    {
        BestMoves = BestMoves?.Select(m => m.Clone()).ToList() ?? [],
        Evaluation = Evaluation,
        Classification = Classification,
        Delta = Delta,
        Bbox = (Bbox ?? new BoardBBox()).Clone(),
        IsWhiteBottom = IsWhiteBottom,
        Fen = Fen,
        BrilliantMove = BrilliantMove?.Clone(),
        BrilliantMode = BrilliantMode,
        ThreatMove = ThreatMove,
        Opening = Opening?.Clone(),
        Wdl = (Wdl ?? new WdlInfo()).Clone(),
        Material = (Material ?? new MaterialBalanceInfo()).Clone(),
        IsTimeTroubleTurbo = IsTimeTroubleTurbo,
        GamePhase = GamePhase,
        Settings = (Settings ?? new KazakSettings()).Clone()
    };

    public AnalysisResult CloneWithContext(BoardBBox? bbox, bool isWhiteBottom) => new()
    {
        BestMoves = BestMoves?.Select(m => m.Clone()).ToList() ?? [],
        Evaluation = Evaluation,
        Classification = Classification,
        Delta = Delta,
        Bbox = (bbox ?? new BoardBBox()).Clone(),
        IsWhiteBottom = isWhiteBottom,
        Fen = Fen,
        BrilliantMove = BrilliantMove?.Clone(),
        BrilliantMode = BrilliantMode,
        ThreatMove = ThreatMove,
        Opening = Opening?.Clone(),
        Wdl = (Wdl ?? new WdlInfo()).Clone(),
        Material = (Material ?? new MaterialBalanceInfo()).Clone(),
        IsTimeTroubleTurbo = IsTimeTroubleTurbo,
        GamePhase = GamePhase,
        Settings = (Settings ?? new KazakSettings()).Clone()
    };
}
