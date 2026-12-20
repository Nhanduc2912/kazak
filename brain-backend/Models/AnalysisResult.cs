namespace BrainBackend.Models;

public class MoveInfo
{
    public string Move { get; set; } = string.Empty;
    public int Score { get; set; }
    public int Depth { get; set; }

    public MoveInfo Clone() => new()
    {
        Move = Move,
        Score = Score,
        Depth = Depth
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

    public AnalysisResult Clone() => new()
    {
        BestMoves = BestMoves?.Select(m => m.Clone()).ToList() ?? [],
        Evaluation = Evaluation,
        Classification = Classification,
        Delta = Delta,
        Bbox = (Bbox ?? new BoardBBox()).Clone(),
        IsWhiteBottom = IsWhiteBottom,
        Fen = Fen
    };

    public AnalysisResult CloneWithContext(BoardBBox? bbox, bool isWhiteBottom) => new()
    {
        BestMoves = BestMoves?.Select(m => m.Clone()).ToList() ?? [],
        Evaluation = Evaluation,
        Classification = Classification,
        Delta = Delta,
        Bbox = (bbox ?? new BoardBBox()).Clone(),
        IsWhiteBottom = isWhiteBottom,
        Fen = Fen
    };
}
