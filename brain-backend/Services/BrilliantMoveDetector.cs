using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Annotates moves with SAN notation and detects "brilliant" material-sacrifice candidates
/// when brilliant mode is enabled.
/// </summary>
public static class BrilliantMoveDetector
{
    /// <summary>Maximum centipawn gap from the best engine line to qualify as brilliant.</summary>
    public const int MaxCpFromBest = 30;

    /// <summary>Minimum evaluation (side-to-move perspective) to be considered non-losing.</summary>
    public const int MinNonLosingCp = -50;

    /// <summary>Minimum static material sacrifice (centipawns) — catches exchange sacs (~170+) and piece sacs (~220+).</summary>
    public const int MinSacrificeCp = 150;

    /// <summary>
    /// Populates <see cref="MoveInfo.San"/> for each move when the FEN and move are valid.
    /// When <paramref name="brilliantMode"/> is true, flags the best qualifying material sacrifice
    /// (<see cref="MoveInfo.IsBrilliant"/> = true) and returns it; otherwise clears all brilliant flags.
    /// </summary>
    public static MoveInfo? AnnotateMoves(string fen, List<MoveInfo> moves, bool brilliantMode)
    {
        if (moves == null || moves.Count == 0)
            return null;

        foreach (var m in moves)
            m.IsBrilliant = false;

        if (!ChessBoard.TryParseFen(fen, out var board))
            return null;

        foreach (var m in moves)
        {
            m.San = board.ToSan(m.Move);
        }

        if (!brilliantMode)
            return null;

        var bestScore = moves.Max(m => m.Score);

        foreach (var candidate in moves)
        {
            if (bestScore - candidate.Score > MaxCpFromBest)
                continue;

            if (candidate.Score < MinNonLosingCp)
                continue;

            if (IsMaterialSacrifice(board, candidate.Move))
            {
                candidate.IsBrilliant = true;
                return candidate.Clone();
            }
        }

        return null;
    }

    /// <summary>
    /// Returns true if playing <paramref name="uciMove"/> on <paramref name="board"/> sacrifices
    /// material (>= <see cref="MinSacrificeCp"/> cp) either directly on the destination square
    /// via Static Exchange Evaluation (SEE) or by newly leaving a friendly non-pawn piece en prise.
    /// </summary>
    public static bool IsMaterialSacrifice(ChessBoard board, string? uciMove)
    {
        if (!ChessBoard.TryParseUciMove(uciMove, out var move))
            return false;

        if (!board.IsSidePiece(move.From, board.WhiteToMove))
            return false;

        var legalMoves = board.GenerateLegalMoves();
        if (!legalMoves.Contains(move))
            return false;

        // 1. Direct sacrifice: moved piece gives up material by SEE on the destination square.
        int directSee = board.StaticExchangeEval(move);
        if (directSee <= -MinSacrificeCp)
            return true;

        // 2. Indirect / clearance / counter-attack sacrifice: moving leaves another friendly
        //    non-pawn piece newly en prise for >= MinSacrificeCp net of what we just captured.
        bool moverWhite = board.WhiteToMove;
        int immediateCaptured = board.IsSidePiece(move.To, !moverWhite)
            ? ChessBoard.GetPieceValue(board.GetPieceType(move.To))
            : 0;

        var after = board.MakeMove(move);
        var opponentLegalMoves = after.GenerateLegalMoves();

        for (int sq = 0; sq < 64; sq++)
        {
            if (sq == move.To)
                continue;

            if (!after.IsSidePiece(sq, moverWhite))
                continue;

            var pieceType = after.GetPieceType(sq);
            if (pieceType is PieceType.Pawn or PieceType.King)
                continue;

            int afterEnemyGain = after.BestLegalCaptureSeeOnSquare(sq, opponentLegalMoves);
            if (afterEnemyGain - immediateCaptured < MinSacrificeCp)
                continue;

            int beforeEnemyGain = board.EstimateCaptureSeeOnSquare(sq, !moverWhite);
            if (afterEnemyGain - beforeEnemyGain >= MinSacrificeCp)
                return true;
        }

        return false;
    }
}
