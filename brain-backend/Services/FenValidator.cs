using System.Globalization;

namespace BrainBackend.Services;

public static class FenValidator
{
    private const string ValidPieces = "PNBRQKpnbrqk";

    public static bool IsValidFen(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return false;

        // Reject control characters (CR/LF/tab) to prevent UCI command injection (e.g. "\nquit").
        if (fen.AsSpan().IndexOfAny('\r', '\n', '\t') >= 0)
            return false;

        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 6)
            return false;

        var ranks = parts[0].Split('/');
        if (ranks.Length != 8)
            return false;

        int whiteKings = 0;
        int blackKings = 0;
        int whitePieces = 0;
        int blackPieces = 0;
        int whitePawns = 0;
        int blackPawns = 0;

        for (int fenRank = 0; fenRank < ranks.Length; fenRank++)
        {
            var rank = ranks[fenRank];
            if (string.IsNullOrEmpty(rank))
                return false;

            int squareCount = 0;
            foreach (var c in rank)
            {
                if (c is >= '1' and <= '8')
                {
                    squareCount += c - '0';
                }
                else if (ValidPieces.Contains(c))
                {
                    // Pawns cannot exist on the 1st or 8th rank.
                    if (c is 'P' or 'p' && fenRank is 0 or 7)
                        return false;

                    squareCount++;
                    if (char.IsUpper(c))
                    {
                        whitePieces++;
                        if (c == 'K') whiteKings++;
                        else if (c == 'P') whitePawns++;
                    }
                    else
                    {
                        blackPieces++;
                        if (c == 'k') blackKings++;
                        else if (c == 'p') blackPawns++;
                    }
                }
                else
                {
                    return false;
                }
            }

            if (squareCount != 8)
                return false;
        }

        if (whiteKings != 1 || blackKings != 1)
            return false;

        // Guard against duplicate DOM ghost pieces that trigger Stockfish 17 undefined behavior.
        if (whitePieces > 16 || blackPieces > 16 || whitePawns > 8 || blackPawns > 8)
            return false;

        var whiteToMove = true;
        if (parts.Length >= 2)
        {
            if (parts[1] == "w") whiteToMove = true;
            else if (parts[1] == "b") whiteToMove = false;
            else return false;
        }

        if (!ChessBoard.TryParseFen(fen, out var board))
            return false;

        // Reject illegal castling rights whose king/rook are missing (hangs Stockfish 17).
        if (parts.Length >= 3 && !HasValidCastlingRights(parts[2], board))
            return false;

        if (parts.Length >= 4 && !HasValidEnPassantSquare(parts[3], whiteToMove, board))
            return false;

        if (parts.Length >= 5 && (!int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var halfmove) || halfmove < 0))
            return false;

        if (parts.Length >= 6 && (!int.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out var fullmove) || fullmove < 1))
            return false;

        // Non-moving side's king cannot already be in check (also rejects adjacent kings).
        // Transient DOM lag on checking moves causes Stockfish 17 to crash with 0xc0000005.
        if (board.IsInCheck(!board.WhiteToMove))
            return false;

        return true;
    }

    private static bool HasValidCastlingRights(string field, ChessBoard board)
    {
        if (field == "-")
            return true;

        if (string.IsNullOrEmpty(field) || field.Length > 4)
            return false;

        var seen = 0;
        foreach (var c in field)
        {
            var bit = c switch
            {
                'K' => 1,
                'Q' => 2,
                'k' => 4,
                'q' => 8,
                _ => 0
            };
            if (bit == 0 || (seen & bit) != 0)
                return false;
            seen |= bit;

            var valid = c switch
            {
                'K' => board.GetPieceType(4) == PieceType.King && board.IsWhitePiece(4) &&
                       board.GetPieceType(7) == PieceType.Rook && board.IsWhitePiece(7),
                'Q' => board.GetPieceType(4) == PieceType.King && board.IsWhitePiece(4) &&
                       board.GetPieceType(0) == PieceType.Rook && board.IsWhitePiece(0),
                'k' => board.GetPieceType(60) == PieceType.King && board.IsBlackPiece(60) &&
                       board.GetPieceType(63) == PieceType.Rook && board.IsBlackPiece(63),
                'q' => board.GetPieceType(60) == PieceType.King && board.IsBlackPiece(60) &&
                       board.GetPieceType(56) == PieceType.Rook && board.IsBlackPiece(56),
                _ => false
            };
            if (!valid)
                return false;
        }

        return true;
    }

    private static bool HasValidEnPassantSquare(string field, bool whiteToMove, ChessBoard board)
    {
        if (field == "-")
            return true;

        if (!ChessBoard.TryParseSquare(field, out var epSquare))
            return false;

        var expectedRank = whiteToMove ? '6' : '3';
        if (field[1] != expectedRank || board.IsOccupied(epSquare))
            return false;

        var originSquare = whiteToMove ? epSquare + 8 : epSquare - 8;
        var pawnSquare = whiteToMove ? epSquare - 8 : epSquare + 8;
        return !board.IsOccupied(originSquare) &&
               board.GetPieceType(pawnSquare) == PieceType.Pawn &&
               (whiteToMove ? board.IsBlackPiece(pawnSquare) : board.IsWhitePiece(pawnSquare));
    }
}
