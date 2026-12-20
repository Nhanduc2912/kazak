namespace BrainBackend.Models;

public class BoardBBox
{
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }

    public BoardBBox Clone() => new()
    {
        X = X,
        Y = Y,
        W = W,
        H = H
    };
}

public class AnalysisRequest
{
    /// <summary>FEN string of the chess position to analyze.</summary>
    public string Fen { get; set; } = string.Empty;

    /// <summary>Bounding box of the chess board on screen (pixels).</summary>
    public BoardBBox? Bbox { get; set; } = new();

    /// <summary>True if White is at the bottom of the board, false if Black is at the bottom.</summary>
    public bool IsWhiteBottom { get; set; } = true;

    public AnalysisRequest Clone() => new()
    {
        Fen = Fen,
        Bbox = (Bbox ?? new BoardBBox()).Clone(),
        IsWhiteBottom = IsWhiteBottom
    };
}
