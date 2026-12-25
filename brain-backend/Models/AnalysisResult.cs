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

public class AnalysisResult
{
    /// <summary>Top N best moves from Stockfish (MultiPV).</summary>
    public List<MoveInfo> BestMoves { get; set; } = [];

    /// <summary>Current evaluation in centipawns (from the active player's perspective).</summary>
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
        Settings = (Settings ?? new KazakSettings()).Clone()
    };
}
