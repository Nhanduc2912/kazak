using System.Text;

namespace BrainBackend.Services;

public enum PieceType
{
    None = 0,
    Pawn = 1,
    Knight = 2,
    Bishop = 3,
    Rook = 4,
    Queen = 5,
    King = 6
}

public readonly record struct ChessMove(int From, int To, PieceType Promotion = PieceType.None);

/// <summary>
/// Lightweight self-contained chess board supporting FEN parsing, legal move generation,
/// SAN formatting, and Static Exchange Evaluation (SEE) for sacrifice detection.
/// Square index = rank * 8 + file (0 = a1, 7 = h1, 56 = a8, 63 = h8).
/// </summary>
public sealed class ChessBoard
{
    private const byte CastleWK = 1;
    private const byte CastleWQ = 2;
    private const byte CastleBK = 4;
    private const byte CastleBQ = 8;

    private static readonly int[] PieceValues = [0, 100, 320, 330, 500, 900, 20000];

    private static readonly (int dFile, int dRank)[] KnightOffsets =
    [
        (-2, -1), (-2, 1), (-1, -2), (-1, 2),
        (1, -2), (1, 2), (2, -1), (2, 1)
    ];

    private static readonly (int dFile, int dRank)[] KingOffsets =
    [
        (-1, -1), (-1, 0), (-1, 1),
        (0, -1),           (0, 1),
        (1, -1),  (1, 0),  (1, 1)
    ];

    private static readonly (int dFile, int dRank)[] BishopDirs =
    [
        (-1, -1), (-1, 1), (1, -1), (1, 1)
    ];

    private static readonly (int dFile, int dRank)[] RookDirs =
    [
        (-1, 0), (1, 0), (0, -1), (0, 1)
    ];

    // Positive = White (+1..+6), Negative = Black (-1..-6), 0 = Empty.
    private readonly sbyte[] _squares;

    public bool WhiteToMove { get; private set; }
    private byte _castling;
    private int _epSquare;

    private ChessBoard(sbyte[] squares, bool whiteToMove, byte castling, int epSquare)
    {
        _squares = squares;
        WhiteToMove = whiteToMove;
        _castling = castling;
        _epSquare = epSquare;
    }

    public static int GetPieceValue(PieceType type) => PieceValues[(int)type];

    public PieceType GetPieceType(int sq) => (PieceType)Math.Abs(_squares[sq]);

    public bool IsWhitePiece(int sq) => _squares[sq] > 0;

    public bool IsBlackPiece(int sq) => _squares[sq] < 0;

    public bool IsOccupied(int sq) => _squares[sq] != 0;

    public bool IsSidePiece(int sq, bool white) => white ? _squares[sq] > 0 : _squares[sq] < 0;

    public static bool TryParseFen(string? fen, out ChessBoard board)
    {
        board = null!;
        if (string.IsNullOrWhiteSpace(fen))
            return false;

        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 1)
            return false;

        var ranks = parts[0].Split('/');
        if (ranks.Length != 8)
            return false;

        var squares = new sbyte[64];
        int whiteKings = 0;
        int blackKings = 0;

        for (int fenRank = 0; fenRank < 8; fenRank++)
        {
            int rank = 7 - fenRank;
            int file = 0;
            foreach (char c in ranks[fenRank])
            {
                if (c is >= '1' and <= '8')
                {
                    file += c - '0';
                }
                else
                {
                    if (file >= 8)
                        return false;

                    sbyte piece = c switch
                    {
                        'P' => 1,
                        'N' => 2,
                        'B' => 3,
                        'R' => 4,
                        'Q' => 5,
                        'K' => 6,
                        'p' => -1,
                        'n' => -2,
                        'b' => -3,
                        'r' => -4,
                        'q' => -5,
                        'k' => -6,
                        _ => 0
                    };

                    if (piece == 0)
                        return false;

                    if (piece == 6) whiteKings++;
                    else if (piece == -6) blackKings++;

                    squares[rank * 8 + file] = piece;
                    file++;
                }
            }

            if (file != 8)
                return false;
        }

        if (whiteKings != 1 || blackKings != 1)
            return false;

        bool whiteToMove = true;
        if (parts.Length >= 2)
        {
            if (parts[1] == "w") whiteToMove = true;
            else if (parts[1] == "b") whiteToMove = false;
            else return false;
        }

        byte castling = 0;
        if (parts.Length >= 3 && parts[2] != "-")
        {
            foreach (char c in parts[2])
            {
                switch (c)
                {
                    case 'K': castling |= CastleWK; break;
                    case 'Q': castling |= CastleWQ; break;
                    case 'k': castling |= CastleBK; break;
                    case 'q': castling |= CastleBQ; break;
                }
            }
        }

        int epSquare = -1;
        if (parts.Length >= 4 && parts[3] != "-" && TryParseSquare(parts[3], out var ep))
        {
            epSquare = ep;
        }

        board = new ChessBoard(squares, whiteToMove, castling, epSquare);
        return true;
    }

    public static bool TryParseSquare(string text, out int square)
    {
        square = -1;
        if (text.Length != 2)
            return false;

        int file = text[0] - 'a';
        int rank = text[1] - '1';
        if (file is < 0 or > 7 || rank is < 0 or > 7)
            return false;

        square = rank * 8 + file;
        return true;
    }

    public static string SquareToString(int square)
    {
        char file = (char)('a' + (square & 7));
        char rank = (char)('1' + (square >> 3));
        return $"{file}{rank}";
    }

    public static bool TryParseUciMove(string? uci, out ChessMove move)
    {
        move = default;
        if (string.IsNullOrWhiteSpace(uci))
            return false;

        var trimmed = uci.Trim();
        if (trimmed.Length is < 4 or > 5)
            return false;

        if (!TryParseSquare(trimmed[..2], out int from) ||
            !TryParseSquare(trimmed[2..4], out int to))
        {
            return false;
        }

        var promo = PieceType.None;
        if (trimmed.Length == 5)
        {
            promo = char.ToLowerInvariant(trimmed[4]) switch
            {
                'q' => PieceType.Queen,
                'r' => PieceType.Rook,
                'b' => PieceType.Bishop,
                'n' => PieceType.Knight,
                _ => PieceType.None
            };
            if (promo == PieceType.None)
                return false;
        }

        move = new ChessMove(from, to, promo);
        return true;
    }

    public ChessBoard Clone()
    {
        var copy = new sbyte[64];
        Array.Copy(_squares, copy, 64);
        return new ChessBoard(copy, WhiteToMove, _castling, _epSquare);
    }

    public ChessBoard MakeMove(ChessMove move)
    {
        var next = Clone();
        sbyte moving = next._squares[move.From];
        var type = (PieceType)Math.Abs(moving);
        bool white = moving > 0;

        int fromFile = move.From & 7;
        int fromRank = move.From >> 3;
        int toFile = move.To & 7;
        int toRank = move.To >> 3;

        // En passant capture removes the pawn behind the target square.
        if (type == PieceType.Pawn && move.To == next._epSquare && fromFile != toFile && next._squares[move.To] == 0)
        {
            int capturedPawnSq = fromRank * 8 + toFile;
            next._squares[capturedPawnSq] = 0;
        }

        // Castling moves the corresponding rook.
        if (type == PieceType.King && Math.Abs(toFile - fromFile) == 2)
        {
            if (toFile == 6) // Kingside
            {
                int rookFrom = fromRank * 8 + 7;
                int rookTo = fromRank * 8 + 5;
                next._squares[rookTo] = next._squares[rookFrom];
                next._squares[rookFrom] = 0;
            }
            else if (toFile == 2) // Queenside
            {
                int rookFrom = fromRank * 8 + 0;
                int rookTo = fromRank * 8 + 3;
                next._squares[rookTo] = next._squares[rookFrom];
                next._squares[rookFrom] = 0;
            }
        }

        next._squares[move.From] = 0;
        if (type == PieceType.Pawn && move.Promotion != PieceType.None)
        {
            next._squares[move.To] = (sbyte)(white ? (int)move.Promotion : -(int)move.Promotion);
        }
        else
        {
            next._squares[move.To] = moving;
        }

        // Update en passant square.
        next._epSquare = (type == PieceType.Pawn && Math.Abs(toRank - fromRank) == 2)
            ? ((fromRank + toRank) / 2) * 8 + fromFile
            : -1;

        // Update castling rights.
        if (move.From == 4 || move.To == 4) next._castling &= unchecked((byte)~(CastleWK | CastleWQ));
        if (move.From == 60 || move.To == 60) next._castling &= unchecked((byte)~(CastleBK | CastleBQ));
        if (move.From == 0 || move.To == 0) next._castling &= unchecked((byte)~CastleWQ);
        if (move.From == 7 || move.To == 7) next._castling &= unchecked((byte)~CastleWK);
        if (move.From == 56 || move.To == 56) next._castling &= unchecked((byte)~CastleBQ);
        if (move.From == 63 || move.To == 63) next._castling &= unchecked((byte)~CastleBK);

        next.WhiteToMove = !WhiteToMove;
        return next;
    }

    public int FindKing(bool white)
    {
        sbyte target = white ? (sbyte)6 : (sbyte)-6;
        for (int sq = 0; sq < 64; sq++)
        {
            if (_squares[sq] == target)
                return sq;
        }
        return -1;
    }

    public bool IsInCheck(bool whiteKing)
    {
        int kingSq = FindKing(whiteKing);
        return kingSq >= 0 && IsSquareAttacked(kingSq, !whiteKing);
    }

    public bool IsSquareAttacked(int sq, bool byWhite)
    {
        int file = sq & 7;
        int rank = sq >> 3;
        int sign = byWhite ? 1 : -1;

        // Pawn attacks: a white pawn attacks upwards (+1 rank), so attackers come from rank - 1.
        int pawnSrcRank = byWhite ? rank - 1 : rank + 1;
        if (pawnSrcRank is >= 0 and <= 7)
        {
            sbyte attackerPawn = (sbyte)(sign * (int)PieceType.Pawn);
            if (file > 0 && _squares[pawnSrcRank * 8 + (file - 1)] == attackerPawn) return true;
            if (file < 7 && _squares[pawnSrcRank * 8 + (file + 1)] == attackerPawn) return true;
        }

        // Knight attacks.
        sbyte attackerKnight = (sbyte)(sign * (int)PieceType.Knight);
        foreach (var (df, dr) in KnightOffsets)
        {
            int nf = file + df;
            int nr = rank + dr;
            if (nf is >= 0 and <= 7 && nr is >= 0 and <= 7 && _squares[nr * 8 + nf] == attackerKnight)
                return true;
        }

        // King attacks.
        sbyte attackerKing = (sbyte)(sign * (int)PieceType.King);
        foreach (var (df, dr) in KingOffsets)
        {
            int nf = file + df;
            int nr = rank + dr;
            if (nf is >= 0 and <= 7 && nr is >= 0 and <= 7 && _squares[nr * 8 + nf] == attackerKing)
                return true;
        }

        // Bishop / Queen diagonal rays.
        sbyte attackerBishop = (sbyte)(sign * (int)PieceType.Bishop);
        sbyte attackerQueen = (sbyte)(sign * (int)PieceType.Queen);
        foreach (var (df, dr) in BishopDirs)
        {
            int nf = file + df;
            int nr = rank + dr;
            while (nf is >= 0 and <= 7 && nr is >= 0 and <= 7)
            {
                sbyte piece = _squares[nr * 8 + nf];
                if (piece != 0)
                {
                    if (piece == attackerBishop || piece == attackerQueen)
                        return true;
                    break;
                }
                nf += df;
                nr += dr;
            }
        }

        // Rook / Queen orthogonal rays.
        sbyte attackerRook = (sbyte)(sign * (int)PieceType.Rook);
        foreach (var (df, dr) in RookDirs)
        {
            int nf = file + df;
            int nr = rank + dr;
            while (nf is >= 0 and <= 7 && nr is >= 0 and <= 7)
            {
                sbyte piece = _squares[nr * 8 + nf];
                if (piece != 0)
                {
                    if (piece == attackerRook || piece == attackerQueen)
                        return true;
                    break;
                }
                nf += df;
                nr += dr;
            }
        }

        return false;
    }

    public List<ChessMove> GenerateLegalMoves()
    {
        var legal = new List<ChessMove>(40);
        bool white = WhiteToMove;

        for (int sq = 0; sq < 64; sq++)
        {
            if (!IsSidePiece(sq, white))
                continue;

            var type = GetPieceType(sq);
            int file = sq & 7;
            int rank = sq >> 3;

            switch (type)
            {
                case PieceType.Pawn:
                    GeneratePawnMoves(sq, file, rank, white, legal);
                    break;
                case PieceType.Knight:
                    GenerateStepMoves(sq, file, rank, white, KnightOffsets, legal);
                    break;
                case PieceType.Bishop:
                    GenerateSlideMoves(sq, file, rank, white, BishopDirs, legal);
                    break;
                case PieceType.Rook:
                    GenerateSlideMoves(sq, file, rank, white, RookDirs, legal);
                    break;
                case PieceType.Queen:
                    GenerateSlideMoves(sq, file, rank, white, BishopDirs, legal);
                    GenerateSlideMoves(sq, file, rank, white, RookDirs, legal);
                    break;
                case PieceType.King:
                    GenerateStepMoves(sq, file, rank, white, KingOffsets, legal);
                    GenerateCastlingMoves(white, legal);
                    break;
            }
        }

        return legal;
    }

    public bool HasAnyLegalMove()
    {
        // Fast check using legal move generation.
        return GenerateLegalMoves().Count > 0;
    }

    private void TryAddLegal(ChessMove move, bool moverWhite, List<ChessMove> legal)
    {
        var next = MakeMove(move);
        if (!next.IsInCheck(moverWhite))
            legal.Add(move);
    }

    private void GeneratePawnMoves(int sq, int file, int rank, bool white, List<ChessMove> legal)
    {
        int dir = white ? 1 : -1;
        int startRank = white ? 1 : 6;
        int promoRank = white ? 7 : 0;
        int nextRank = rank + dir;
        if (nextRank is < 0 or > 7)
            return;

        // Forward one.
        int oneSq = nextRank * 8 + file;
        if (_squares[oneSq] == 0)
        {
            AddPawnMoveWithPromos(sq, oneSq, nextRank == promoRank, white, legal);

            // Forward two from starting rank.
            if (rank == startRank)
            {
                int twoSq = (rank + 2 * dir) * 8 + file;
                if (_squares[twoSq] == 0)
                    TryAddLegal(new ChessMove(sq, twoSq), white, legal);
            }
        }

        // Diagonal captures (including en passant).
        for (int df = -1; df <= 1; df += 2)
        {
            int nf = file + df;
            if (nf is < 0 or > 7)
                continue;

            int capSq = nextRank * 8 + nf;
            if (IsSidePiece(capSq, !white) || capSq == _epSquare)
            {
                AddPawnMoveWithPromos(sq, capSq, nextRank == promoRank, white, legal);
            }
        }
    }

    private void AddPawnMoveWithPromos(int from, int to, bool isPromo, bool white, List<ChessMove> legal)
    {
        if (!isPromo)
        {
            TryAddLegal(new ChessMove(from, to), white, legal);
            return;
        }

        TryAddLegal(new ChessMove(from, to, PieceType.Queen), white, legal);
        TryAddLegal(new ChessMove(from, to, PieceType.Rook), white, legal);
        TryAddLegal(new ChessMove(from, to, PieceType.Bishop), white, legal);
        TryAddLegal(new ChessMove(from, to, PieceType.Knight), white, legal);
    }

    private void GenerateStepMoves(
        int sq,
        int file,
        int rank,
        bool white,
        (int dFile, int dRank)[] offsets,
        List<ChessMove> legal)
    {
        foreach (var (df, dr) in offsets)
        {
            int nf = file + df;
            int nr = rank + dr;
            if (nf is < 0 or > 7 || nr is < 0 or > 7)
                continue;

            int to = nr * 8 + nf;
            if (IsSidePiece(to, white))
                continue;

            TryAddLegal(new ChessMove(sq, to), white, legal);
        }
    }

    private void GenerateSlideMoves(
        int sq,
        int file,
        int rank,
        bool white,
        (int dFile, int dRank)[] dirs,
        List<ChessMove> legal)
    {
        foreach (var (df, dr) in dirs)
        {
            int nf = file + df;
            int nr = rank + dr;
            while (nf is >= 0 and <= 7 && nr is >= 0 and <= 7)
            {
                int to = nr * 8 + nf;
                if (IsSidePiece(to, white))
                    break;

                TryAddLegal(new ChessMove(sq, to), white, legal);

                if (_squares[to] != 0)
                    break;

                nf += df;
                nr += dr;
            }
        }
    }

    private void GenerateCastlingMoves(bool white, List<ChessMove> legal)
    {
        if (IsInCheck(white))
            return;

        if (white)
        {
            if ((_castling & CastleWK) != 0 &&
                _squares[4] == 6 && _squares[7] == 4 &&
                _squares[5] == 0 && _squares[6] == 0 &&
                !IsSquareAttacked(5, false) && !IsSquareAttacked(6, false))
            {
                legal.Add(new ChessMove(4, 6));
            }

            if ((_castling & CastleWQ) != 0 &&
                _squares[4] == 6 && _squares[0] == 4 &&
                _squares[1] == 0 && _squares[2] == 0 && _squares[3] == 0 &&
                !IsSquareAttacked(3, false) && !IsSquareAttacked(2, false))
            {
                legal.Add(new ChessMove(4, 2));
            }
        }
        else
        {
            if ((_castling & CastleBK) != 0 &&
                _squares[60] == -6 && _squares[63] == -4 &&
                _squares[61] == 0 && _squares[62] == 0 &&
                !IsSquareAttacked(61, true) && !IsSquareAttacked(62, true))
            {
                legal.Add(new ChessMove(60, 62));
            }

            if ((_castling & CastleBQ) != 0 &&
                _squares[60] == -6 && _squares[56] == -4 &&
                _squares[57] == 0 && _squares[58] == 0 && _squares[59] == 0 &&
                !IsSquareAttacked(59, true) && !IsSquareAttacked(58, true))
            {
                legal.Add(new ChessMove(60, 58));
            }
        }
    }

    /// <summary>
    /// Converts a UCI move (e.g., "g1f3", "e7e8q", "e1g1") into Standard Algebraic Notation (SAN).
    /// Returns null if the move is invalid or illegal in this position.
    /// </summary>
    public string? ToSan(string? uciMove)
    {
        if (!TryParseUciMove(uciMove, out var move))
            return null;

        var legalMoves = GenerateLegalMoves();
        if (!legalMoves.Contains(move))
            return null;

        var pieceType = GetPieceType(move.From);
        int fromFile = move.From & 7;
        int fromRank = move.From >> 3;
        int toFile = move.To & 7;

        var sb = new StringBuilder(8);

        if (pieceType == PieceType.King && Math.Abs(toFile - fromFile) == 2)
        {
            sb.Append(toFile == 6 ? "O-O" : "O-O-O");
        }
        else
        {
            bool isCapture = _squares[move.To] != 0 ||
                (pieceType == PieceType.Pawn && move.To == _epSquare && fromFile != toFile);

            if (pieceType == PieceType.Pawn)
            {
                if (isCapture)
                    sb.Append((char)('a' + fromFile));
            }
            else
            {
                sb.Append(PieceLetter(pieceType));

                // Disambiguation among other legal moves of the same piece type to the same target.
                bool anyConflict = false;
                bool sameFileConflict = false;
                bool sameRankConflict = false;

                foreach (var other in legalMoves)
                {
                    if (other.From == move.From || other.To != move.To)
                        continue;

                    if (GetPieceType(other.From) != pieceType)
                        continue;

                    anyConflict = true;
                    if ((other.From & 7) == fromFile) sameFileConflict = true;
                    if ((other.From >> 3) == fromRank) sameRankConflict = true;
                }

                if (anyConflict)
                {
                    if (!sameFileConflict)
                    {
                        sb.Append((char)('a' + fromFile));
                    }
                    else if (!sameRankConflict)
                    {
                        sb.Append((char)('1' + fromRank));
                    }
                    else
                    {
                        sb.Append((char)('a' + fromFile));
                        sb.Append((char)('1' + fromRank));
                    }
                }
            }

            if (isCapture)
                sb.Append('x');

            sb.Append(SquareToString(move.To));

            if (move.Promotion != PieceType.None)
            {
                sb.Append('=');
                sb.Append(PieceLetter(move.Promotion));
            }
        }

        var after = MakeMove(move);
        if (after.IsInCheck(after.WhiteToMove))
        {
            sb.Append(after.HasAnyLegalMove() ? '+' : '#');
        }

        return sb.ToString();
    }

    private static char PieceLetter(PieceType type) => type switch
    {
        PieceType.Knight => 'N',
        PieceType.Bishop => 'B',
        PieceType.Rook => 'R',
        PieceType.Queen => 'Q',
        PieceType.King => 'K',
        _ => '?'
    };

    /// <summary>
    /// Computes the Static Exchange Evaluation (SEE) in centipawns from the mover's perspective
    /// for playing <paramref name="move"/> on the current board.
    /// Negative values mean the move loses material on the destination square (e.g. a sacrifice).
    /// Respects full legality of the opponent's immediate recapture (so pinned/check-illegal
    /// recaptures do not produce false sacrifices).
    /// </summary>
    public int StaticExchangeEval(ChessMove move)
    {
        if (!IsSidePiece(move.From, WhiteToMove))
            return 0;

        var movingType = GetPieceType(move.From);
        bool isEnPassant = movingType == PieceType.Pawn && move.To == _epSquare &&
            ((move.From & 7) != (move.To & 7)) && _squares[move.To] == 0;

        int capturedValue = isEnPassant
            ? GetPieceValue(PieceType.Pawn)
            : GetPieceValue(GetPieceType(move.To));

        int promoGain = 0;
        var occupyingType = movingType;
        if (movingType == PieceType.Pawn && move.Promotion != PieceType.None)
        {
            promoGain = GetPieceValue(move.Promotion) - GetPieceValue(PieceType.Pawn);
            occupyingType = move.Promotion;
        }

        var after = MakeMove(move);

        // Verify opponent actually has at least one legal recapture on move.To.
        var opponentLegalRecaptures = after.GenerateLegalMoves()
            .Where(m => m.To == move.To)
            .ToList();

        if (opponentLegalRecaptures.Count == 0)
            return capturedValue + promoGain;

        // Evaluate the best legal immediate recapture for the opponent, then continue standard SEE.
        int bestOpponentReplyGain = int.MinValue;
        foreach (var reply in opponentLegalRecaptures)
        {
            int replyGain = EvaluateCaptureChain(after, reply, occupyingType);
            if (replyGain > bestOpponentReplyGain)
                bestOpponentReplyGain = replyGain;
        }

        int opponentNet = Math.Max(0, bestOpponentReplyGain);
        return capturedValue + promoGain - opponentNet;
    }

    /// <summary>
    /// Evaluates the static exchange gain (from <paramref name="board"/>'s side-to-move perspective)
    /// starting with a forced capture <paramref name="firstCapture"/> of <paramref name="targetPiece"/>.
    /// </summary>
    private static int EvaluateCaptureChain(ChessBoard board, ChessMove firstCapture, PieceType targetPiece)
    {
        var sim = new sbyte[64];
        Array.Copy(board._squares, sim, 64);

        var gains = new int[32];
        int depth = 0;

        bool sideWhite = board.WhiteToMove;
        var attackerType = board.GetPieceType(firstCapture.From);
        int promoGain = 0;
        var placedType = attackerType;
        if (attackerType == PieceType.Pawn && firstCapture.Promotion != PieceType.None)
        {
            promoGain = GetPieceValue(firstCapture.Promotion) - GetPieceValue(PieceType.Pawn);
            placedType = firstCapture.Promotion;
        }

        gains[0] = GetPieceValue(targetPiece) + promoGain;
        sim[firstCapture.From] = 0;
        sim[firstCapture.To] = (sbyte)(sideWhite ? (int)placedType : -(int)placedType);

        int valueOnSquare = GetPieceValue(placedType);
        sideWhite = !sideWhite;

        while (depth < 31)
        {
            if (!TryFindLeastValuableAttacker(sim, firstCapture.To, sideWhite, out int attSq, out var attType))
                break;

            depth++;
            gains[depth] = valueOnSquare - gains[depth - 1];

            // If a King was just captured in the exchange chain, the chain terminates immediately.
            if (valueOnSquare >= PieceValues[(int)PieceType.King])
                break;

            sim[attSq] = 0;
            // Pawn reaching back rank promotes to Queen during exchange.
            int toRank = firstCapture.To >> 3;
            var nextPlaced = (attType == PieceType.Pawn && (toRank == 0 || toRank == 7))
                ? PieceType.Queen
                : attType;
            sim[firstCapture.To] = (sbyte)(sideWhite ? (int)nextPlaced : -(int)nextPlaced);
            valueOnSquare = GetPieceValue(nextPlaced);
            sideWhite = !sideWhite;
        }

        while (--depth >= 0)
        {
            gains[depth] = -Math.Max(-gains[depth], gains[depth + 1]);
        }

        return gains[0];
    }

    /// <summary>
    /// Computes the maximum static exchange gain the side-to-move can achieve by capturing
    /// a piece standing on <paramref name="targetSquare"/> (using legal moves for the first capture).
    /// Returns 0 if no legal capture exists or no capture wins material.
    /// </summary>
    public int BestLegalCaptureSeeOnSquare(int targetSquare, List<ChessMove>? precomputedLegalMoves = null)
    {
        if (!IsSidePiece(targetSquare, !WhiteToMove))
            return 0;

        var targetType = GetPieceType(targetSquare);
        var moves = precomputedLegalMoves ?? GenerateLegalMoves();

        int best = 0;
        foreach (var move in moves)
        {
            if (move.To != targetSquare)
                continue;

            int gain = EvaluateCaptureChain(this, move, targetType);
            if (gain > best)
                best = gain;
        }

        return best;
    }

    /// <summary>
    /// Computes the static exchange gain for <paramref name="attackerWhite"/> capturing on <paramref name="targetSquare"/>
    /// (pseudo-legal, used as a baseline comparison before a move is played).
    /// </summary>
    public int EstimateCaptureSeeOnSquare(int targetSquare, bool attackerWhite)
    {
        if (!IsSidePiece(targetSquare, !attackerWhite))
            return 0;

        var tempBoard = Clone();
        tempBoard.WhiteToMove = attackerWhite;

        // If the side being attacked is currently in check, legal moves for attacker might not apply,
        // so fall back to direct least-valuable attacker chain.
        if (!TryFindLeastValuableAttacker(tempBoard._squares, targetSquare, attackerWhite, out int attSq, out _))
            return 0;

        var targetType = tempBoard.GetPieceType(targetSquare);
        int toRank = targetSquare >> 3;
        var attType = tempBoard.GetPieceType(attSq);
        var promo = (attType == PieceType.Pawn && (toRank == 0 || toRank == 7))
            ? PieceType.Queen
            : PieceType.None;

        return Math.Max(0, EvaluateCaptureChain(tempBoard, new ChessMove(attSq, targetSquare, promo), targetType));
    }

    private static bool TryFindLeastValuableAttacker(
        sbyte[] squares,
        int targetSq,
        bool byWhite,
        out int attackerSq,
        out PieceType attackerType)
    {
        int file = targetSq & 7;
        int rank = targetSq >> 3;
        int sign = byWhite ? 1 : -1;

        // 1. Pawns
        int pawnSrcRank = byWhite ? rank - 1 : rank + 1;
        if (pawnSrcRank is >= 0 and <= 7)
        {
            sbyte pawn = (sbyte)(sign * (int)PieceType.Pawn);
            if (file > 0 && squares[pawnSrcRank * 8 + (file - 1)] == pawn)
            {
                attackerSq = pawnSrcRank * 8 + (file - 1);
                attackerType = PieceType.Pawn;
                return true;
            }
            if (file < 7 && squares[pawnSrcRank * 8 + (file + 1)] == pawn)
            {
                attackerSq = pawnSrcRank * 8 + (file + 1);
                attackerType = PieceType.Pawn;
                return true;
            }
        }

        // 2. Knights
        sbyte knight = (sbyte)(sign * (int)PieceType.Knight);
        foreach (var (df, dr) in KnightOffsets)
        {
            int nf = file + df;
            int nr = rank + dr;
            if (nf is >= 0 and <= 7 && nr is >= 0 and <= 7 && squares[nr * 8 + nf] == knight)
            {
                attackerSq = nr * 8 + nf;
                attackerType = PieceType.Knight;
                return true;
            }
        }

        // 3. Bishops
        sbyte bishop = (sbyte)(sign * (int)PieceType.Bishop);
        if (TryFindSlidingAttacker(squares, file, rank, BishopDirs, bishop, out attackerSq))
        {
            attackerType = PieceType.Bishop;
            return true;
        }

        // 4. Rooks
        sbyte rook = (sbyte)(sign * (int)PieceType.Rook);
        if (TryFindSlidingAttacker(squares, file, rank, RookDirs, rook, out attackerSq))
        {
            attackerType = PieceType.Rook;
            return true;
        }

        // 5. Queens (diagonal + orthogonal)
        sbyte queen = (sbyte)(sign * (int)PieceType.Queen);
        if (TryFindSlidingAttacker(squares, file, rank, BishopDirs, queen, out attackerSq) ||
            TryFindSlidingAttacker(squares, file, rank, RookDirs, queen, out attackerSq))
        {
            attackerType = PieceType.Queen;
            return true;
        }

        // 6. King
        sbyte king = (sbyte)(sign * (int)PieceType.King);
        foreach (var (df, dr) in KingOffsets)
        {
            int nf = file + df;
            int nr = rank + dr;
            if (nf is >= 0 and <= 7 && nr is >= 0 and <= 7 && squares[nr * 8 + nf] == king)
            {
                attackerSq = nr * 8 + nf;
                attackerType = PieceType.King;
                return true;
            }
        }

        attackerSq = -1;
        attackerType = PieceType.None;
        return false;
    }

    private static bool TryFindSlidingAttacker(
        sbyte[] squares,
        int file,
        int rank,
        (int dFile, int dRank)[] dirs,
        sbyte wantedPiece,
        out int attackerSq)
    {
        foreach (var (df, dr) in dirs)
        {
            int nf = file + df;
            int nr = rank + dr;
            while (nf is >= 0 and <= 7 && nr is >= 0 and <= 7)
            {
                int sq = nr * 8 + nf;
                sbyte piece = squares[sq];
                if (piece != 0)
                {
                    if (piece == wantedPiece)
                    {
                        attackerSq = sq;
                        return true;
                    }
                    break;
                }
                nf += df;
                nr += dr;
            }
        }

        attackerSq = -1;
        return false;
    }
}
