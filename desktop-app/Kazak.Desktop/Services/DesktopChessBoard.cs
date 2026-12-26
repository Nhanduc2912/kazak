using System.Text;

namespace Kazak.Desktop.Services;

public enum DesktopPieceType
{
    None = 0,
    Pawn = 1,
    Knight = 2,
    Bishop = 3,
    Rook = 4,
    Queen = 5,
    King = 6
}

public sealed record DesktopLegalMove(
    string FromSquare,
    string ToSquare,
    string Uci,
    char Promotion,
    bool IsCapture,
    bool IsCastling,
    bool IsEnPassant,
    bool IsPromotion);

public sealed record DesktopMoveResult(
    string FromSquare,
    string ToSquare,
    string Uci,
    string San,
    string FenAfter,
    bool IsCapture,
    bool IsCastling,
    bool IsEnPassant,
    bool IsPromotion,
    bool IsCheck,
    bool IsCheckmate,
    bool IsStalemate,
    DesktopChessBoard BoardAfter);

/// <summary>
/// Pure C# legal chess engine for the desktop interactive 2D virtual board.
/// Handles FEN parsing/serialization, legal move generation, pins, castling,
/// en-passant, pawn promotion, check, checkmate, stalemate, and SAN formatting
/// locally with zero backend round-trips.
/// Square index = rank * 8 + file (0 = a1, 7 = h1, 56 = a8, 63 = h8).
/// </summary>
public sealed class DesktopChessBoard
{
    public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private const byte CastleWK = 1;
    private const byte CastleWQ = 2;
    private const byte CastleBK = 4;
    private const byte CastleBQ = 8;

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

    private readonly record struct InternalMove(int From, int To, DesktopPieceType Promotion = DesktopPieceType.None);

    // Positive = White (+1..+6), Negative = Black (-1..-6), 0 = Empty.
    private readonly sbyte[] _squares;
    private readonly byte _castling;
    private readonly int _epSquare;
    private readonly int _halfMoveClock;
    private readonly int _fullMoveNumber;

    public bool WhiteToMove { get; }
    public int HalfMoveClock => _halfMoveClock;
    public int FullMoveNumber => _fullMoveNumber;

    private DesktopChessBoard(
        sbyte[] squares,
        bool whiteToMove,
        byte castling,
        int epSquare,
        int halfMoveClock,
        int fullMoveNumber)
    {
        _squares = squares;
        WhiteToMove = whiteToMove;
        _castling = castling;
        _epSquare = epSquare;
        _halfMoveClock = halfMoveClock;
        _fullMoveNumber = fullMoveNumber;
    }

    public static DesktopChessBoard CreateStartingPosition()
    {
        TryParseFen(StartFen, out var board);
        return board;
    }

    public static bool TryParseFen(string? fen, out DesktopChessBoard board)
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
        var whiteKings = 0;
        var blackKings = 0;

        for (var fenRank = 0; fenRank < 8; fenRank++)
        {
            var rank = 7 - fenRank;
            var file = 0;
            foreach (var c in ranks[fenRank])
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

        var whiteToMove = true;
        if (parts.Length >= 2)
        {
            if (parts[1] == "w") whiteToMove = true;
            else if (parts[1] == "b") whiteToMove = false;
            else return false;
        }

        byte castling = 0;
        if (parts.Length >= 3 && parts[2] != "-")
        {
            foreach (var c in parts[2])
            {
                switch (c)
                {
                    case 'K': castling |= CastleWK; break;
                    case 'Q': castling |= CastleWQ; break;
                    case 'k': castling |= CastleBK; break;
                    case 'q': castling |= CastleBQ; break;
                    default: return false;
                }
            }
        }

        var epSquare = -1;
        if (parts.Length >= 4 && parts[3] != "-")
        {
            if (!TryParseSquareIndex(parts[3], out var ep))
                return false;
            epSquare = ep;
        }

        var halfMoveClock = 0;
        if (parts.Length >= 5 && int.TryParse(parts[4], out var parsedHalf) && parsedHalf >= 0)
            halfMoveClock = parsedHalf;

        var fullMoveNumber = 1;
        if (parts.Length >= 6 && int.TryParse(parts[5], out var parsedFull) && parsedFull >= 1)
            fullMoveNumber = parsedFull;

        board = new DesktopChessBoard(squares, whiteToMove, castling, epSquare, halfMoveClock, fullMoveNumber);
        return true;
    }

    public static bool TryParseSquareIndex(string? text, out int square)
    {
        square = -1;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length != 2)
            return false;

        var file = char.ToLowerInvariant(trimmed[0]) - 'a';
        var rank = trimmed[1] - '1';
        if (file is < 0 or > 7 || rank is < 0 or > 7)
            return false;

        square = rank * 8 + file;
        return true;
    }

    public static bool TryParseSquareCoords(string? text, out int file, out int rank)
    {
        file = -1;
        rank = -1;
        if (!TryParseSquareIndex(text, out var sq))
            return false;

        file = sq & 7;
        rank = sq >> 3;
        return true;
    }

    public static string SquareToString(int square)
    {
        var file = (char)('a' + (square & 7));
        var rank = (char)('1' + (square >> 3));
        return $"{file}{rank}";
    }

    public static bool TryParseUci(string? uci, out string fromSquare, out string toSquare, out char promotion)
    {
        fromSquare = string.Empty;
        toSquare = string.Empty;
        promotion = '\0';

        if (string.IsNullOrWhiteSpace(uci))
            return false;

        var trimmed = uci.Trim().ToLowerInvariant();
        if (trimmed.Length is < 4 or > 5)
            return false;

        if (!TryParseSquareIndex(trimmed[..2], out _) || !TryParseSquareIndex(trimmed[2..4], out _))
            return false;

        if (trimmed.Length == 5)
        {
            var promo = trimmed[4];
            if (promo is not ('q' or 'r' or 'b' or 'n'))
                return false;
            promotion = promo;
        }

        fromSquare = trimmed[..2];
        toSquare = trimmed[2..4];
        return true;
    }

    public char GetPieceChar(int file, int rank)
    {
        if (file is < 0 or > 7 || rank is < 0 or > 7)
            return '\0';

        return PieceToFenChar(_squares[rank * 8 + file]);
    }

    public char GetPieceAt(string square)
    {
        return TryParseSquareIndex(square, out var sq)
            ? PieceToFenChar(_squares[sq])
            : '\0';
    }

    public bool IsSideToMovePiece(int file, int rank)
    {
        if (file is < 0 or > 7 || rank is < 0 or > 7)
            return false;

        return IsSidePiece(rank * 8 + file, WhiteToMove);
    }

    public bool IsInCheck(bool whiteKing)
    {
        var kingSq = FindKing(whiteKing);
        return kingSq >= 0 && IsSquareAttacked(kingSq, !whiteKing);
    }

    public bool IsSideToMoveInCheck => IsInCheck(WhiteToMove);

    public string? CheckedKingSquare
    {
        get
        {
            if (!IsSideToMoveInCheck)
                return null;

            var kingSq = FindKing(WhiteToMove);
            return kingSq >= 0 ? SquareToString(kingSq) : null;
        }
    }

    public bool IsCheckmate => IsSideToMoveInCheck && GenerateInternalLegalMoves().Count == 0;

    public bool IsStalemate => !IsSideToMoveInCheck && GenerateInternalLegalMoves().Count == 0;

    public IReadOnlyList<DesktopLegalMove> GetLegalMovesFrom(string square)
    {
        if (!TryParseSquareIndex(square, out var fromSq) || !IsSidePiece(fromSq, WhiteToMove))
            return [];

        var allLegal = GenerateInternalLegalMoves();
        var results = new List<DesktopLegalMove>(16);

        foreach (var move in allLegal)
        {
            if (move.From != fromSq)
                continue;

            results.Add(ToLegalMoveDto(move));
        }

        return results;
    }

    public IReadOnlyList<DesktopLegalMove> GenerateAllLegalMoves()
    {
        var allLegal = GenerateInternalLegalMoves();
        var results = new List<DesktopLegalMove>(allLegal.Count);
        foreach (var move in allLegal)
            results.Add(ToLegalMoveDto(move));
        return results;
    }

    public DesktopMoveResult? TryMakeMove(string from, string to, char promotion = 'q')
    {
        if (!TryParseSquareIndex(from, out var fromSq) || !TryParseSquareIndex(to, out var toSq))
            return null;

        var allLegal = GenerateInternalLegalMoves();
        var pieceType = GetPieceType(fromSq);
        var toRank = toSq >> 3;
        var needsPromo = pieceType == DesktopPieceType.Pawn && (toRank == 7 || toRank == 0);

        var requestedPromo = needsPromo
            ? ParsePromotionChar(promotion)
            : DesktopPieceType.None;

        if (needsPromo && requestedPromo == DesktopPieceType.None)
            requestedPromo = DesktopPieceType.Queen;

        var candidate = new InternalMove(fromSq, toSq, requestedPromo);
        if (!allLegal.Contains(candidate))
            return null;

        var isCastling = pieceType == DesktopPieceType.King && Math.Abs((toSq & 7) - (fromSq & 7)) == 2;
        var isEnPassant = pieceType == DesktopPieceType.Pawn &&
                          toSq == _epSquare &&
                          (fromSq & 7) != (toSq & 7) &&
                          _squares[toSq] == 0;
        var isCapture = _squares[toSq] != 0 || isEnPassant;

        var after = ApplyMove(candidate);
        var san = FormatSan(candidate, allLegal, after, isCapture, isCastling);
        var uci = FormatUci(candidate);
        var isCheck = after.IsSideToMoveInCheck;
        var hasReplies = after.GenerateInternalLegalMoves().Count > 0;
        var isCheckmate = isCheck && !hasReplies;
        var isStalemate = !isCheck && !hasReplies;

        return new DesktopMoveResult(
            FromSquare: SquareToString(fromSq),
            ToSquare: SquareToString(toSq),
            Uci: uci,
            San: san,
            FenAfter: after.ToFen(),
            IsCapture: isCapture,
            IsCastling: isCastling,
            IsEnPassant: isEnPassant,
            IsPromotion: needsPromo,
            IsCheck: isCheck,
            IsCheckmate: isCheckmate,
            IsStalemate: isStalemate,
            BoardAfter: after);
    }

    public DesktopMoveResult? TryMakeUciMove(string? uci)
    {
        if (!TryParseUci(uci, out var from, out var to, out var promo))
            return null;

        return TryMakeMove(from, to, promo == '\0' ? 'q' : promo);
    }

    public string ToFen()
    {
        var sb = new StringBuilder(72);

        for (var rank = 7; rank >= 0; rank--)
        {
            var empty = 0;
            for (var file = 0; file < 8; file++)
            {
                var piece = _squares[rank * 8 + file];
                if (piece == 0)
                {
                    empty++;
                }
                else
                {
                    if (empty > 0)
                    {
                        sb.Append(empty);
                        empty = 0;
                    }
                    sb.Append(PieceToFenChar(piece));
                }
            }

            if (empty > 0)
                sb.Append(empty);

            if (rank > 0)
                sb.Append('/');
        }

        sb.Append(' ');
        sb.Append(WhiteToMove ? 'w' : 'b');
        sb.Append(' ');

        if (_castling == 0)
        {
            sb.Append('-');
        }
        else
        {
            if ((_castling & CastleWK) != 0) sb.Append('K');
            if ((_castling & CastleWQ) != 0) sb.Append('Q');
            if ((_castling & CastleBK) != 0) sb.Append('k');
            if ((_castling & CastleBQ) != 0) sb.Append('q');
        }

        sb.Append(' ');
        sb.Append(_epSquare >= 0 ? SquareToString(_epSquare) : "-");
        sb.Append(' ');
        sb.Append(_halfMoveClock);
        sb.Append(' ');
        sb.Append(_fullMoveNumber);

        return sb.ToString();
    }

    private DesktopLegalMove ToLegalMoveDto(InternalMove move)
    {
        var type = GetPieceType(move.From);
        var isCastling = type == DesktopPieceType.King && Math.Abs((move.To & 7) - (move.From & 7)) == 2;
        var isEnPassant = type == DesktopPieceType.Pawn &&
                          move.To == _epSquare &&
                          (move.From & 7) != (move.To & 7) &&
                          _squares[move.To] == 0;
        var isCapture = _squares[move.To] != 0 || isEnPassant;

        return new DesktopLegalMove(
            FromSquare: SquareToString(move.From),
            ToSquare: SquareToString(move.To),
            Uci: FormatUci(move),
            Promotion: PromoToChar(move.Promotion),
            IsCapture: isCapture,
            IsCastling: isCastling,
            IsEnPassant: isEnPassant,
            IsPromotion: move.Promotion != DesktopPieceType.None);
    }

    private DesktopPieceType GetPieceType(int sq) => (DesktopPieceType)Math.Abs(_squares[sq]);

    private bool IsSidePiece(int sq, bool white) => white ? _squares[sq] > 0 : _squares[sq] < 0;

    private int FindKing(bool white)
    {
        var target = white ? (sbyte)6 : (sbyte)-6;
        for (var sq = 0; sq < 64; sq++)
        {
            if (_squares[sq] == target)
                return sq;
        }
        return -1;
    }

    private bool IsSquareAttacked(int sq, bool byWhite)
    {
        var file = sq & 7;
        var rank = sq >> 3;
        var sign = byWhite ? 1 : -1;

        var pawnSrcRank = byWhite ? rank - 1 : rank + 1;
        if (pawnSrcRank is >= 0 and <= 7)
        {
            var attackerPawn = (sbyte)(sign * (int)DesktopPieceType.Pawn);
            if (file > 0 && _squares[pawnSrcRank * 8 + (file - 1)] == attackerPawn) return true;
            if (file < 7 && _squares[pawnSrcRank * 8 + (file + 1)] == attackerPawn) return true;
        }

        var attackerKnight = (sbyte)(sign * (int)DesktopPieceType.Knight);
        foreach (var (df, dr) in KnightOffsets)
        {
            var nf = file + df;
            var nr = rank + dr;
            if (nf is >= 0 and <= 7 && nr is >= 0 and <= 7 && _squares[nr * 8 + nf] == attackerKnight)
                return true;
        }

        var attackerKing = (sbyte)(sign * (int)DesktopPieceType.King);
        foreach (var (df, dr) in KingOffsets)
        {
            var nf = file + df;
            var nr = rank + dr;
            if (nf is >= 0 and <= 7 && nr is >= 0 and <= 7 && _squares[nr * 8 + nf] == attackerKing)
                return true;
        }

        var attackerBishop = (sbyte)(sign * (int)DesktopPieceType.Bishop);
        var attackerQueen = (sbyte)(sign * (int)DesktopPieceType.Queen);
        foreach (var (df, dr) in BishopDirs)
        {
            var nf = file + df;
            var nr = rank + dr;
            while (nf is >= 0 and <= 7 && nr is >= 0 and <= 7)
            {
                var piece = _squares[nr * 8 + nf];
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

        var attackerRook = (sbyte)(sign * (int)DesktopPieceType.Rook);
        foreach (var (df, dr) in RookDirs)
        {
            var nf = file + df;
            var nr = rank + dr;
            while (nf is >= 0 and <= 7 && nr is >= 0 and <= 7)
            {
                var piece = _squares[nr * 8 + nf];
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

    private DesktopChessBoard ApplyMove(InternalMove move)
    {
        var nextSquares = new sbyte[64];
        Array.Copy(_squares, nextSquares, 64);

        var moving = nextSquares[move.From];
        var type = (DesktopPieceType)Math.Abs(moving);
        var white = moving > 0;

        var fromFile = move.From & 7;
        var fromRank = move.From >> 3;
        var toFile = move.To & 7;
        var toRank = move.To >> 3;

        var isCapture = nextSquares[move.To] != 0;

        if (type == DesktopPieceType.Pawn && move.To == _epSquare && fromFile != toFile && nextSquares[move.To] == 0)
        {
            var capturedPawnSq = fromRank * 8 + toFile;
            nextSquares[capturedPawnSq] = 0;
            isCapture = true;
        }

        if (type == DesktopPieceType.King && Math.Abs(toFile - fromFile) == 2)
        {
            if (toFile == 6)
            {
                nextSquares[fromRank * 8 + 5] = nextSquares[fromRank * 8 + 7];
                nextSquares[fromRank * 8 + 7] = 0;
            }
            else if (toFile == 2)
            {
                nextSquares[fromRank * 8 + 3] = nextSquares[fromRank * 8 + 0];
                nextSquares[fromRank * 8 + 0] = 0;
            }
        }

        nextSquares[move.From] = 0;
        if (type == DesktopPieceType.Pawn && move.Promotion != DesktopPieceType.None)
            nextSquares[move.To] = (sbyte)(white ? (int)move.Promotion : -(int)move.Promotion);
        else
            nextSquares[move.To] = moving;

        var nextEp = type == DesktopPieceType.Pawn && Math.Abs(toRank - fromRank) == 2
            ? ((fromRank + toRank) / 2) * 8 + fromFile
            : -1;

        var nextCastling = _castling;
        if (move.From == 4 || move.To == 4) nextCastling &= unchecked((byte)~(CastleWK | CastleWQ));
        if (move.From == 60 || move.To == 60) nextCastling &= unchecked((byte)~(CastleBK | CastleBQ));
        if (move.From == 0 || move.To == 0) nextCastling &= unchecked((byte)~CastleWQ);
        if (move.From == 7 || move.To == 7) nextCastling &= unchecked((byte)~CastleWK);
        if (move.From == 56 || move.To == 56) nextCastling &= unchecked((byte)~CastleBQ);
        if (move.From == 63 || move.To == 63) nextCastling &= unchecked((byte)~CastleBK);

        var nextHalfMove = (type == DesktopPieceType.Pawn || isCapture) ? 0 : _halfMoveClock + 1;
        var nextFullMove = WhiteToMove ? _fullMoveNumber : _fullMoveNumber + 1;

        return new DesktopChessBoard(
            nextSquares,
            !WhiteToMove,
            nextCastling,
            nextEp,
            nextHalfMove,
            nextFullMove);
    }

    private List<InternalMove> GenerateInternalLegalMoves()
    {
        var legal = new List<InternalMove>(40);
        var white = WhiteToMove;

        for (var sq = 0; sq < 64; sq++)
        {
            if (!IsSidePiece(sq, white))
                continue;

            var type = GetPieceType(sq);
            var file = sq & 7;
            var rank = sq >> 3;

            switch (type)
            {
                case DesktopPieceType.Pawn:
                    GeneratePawnMoves(sq, file, rank, white, legal);
                    break;
                case DesktopPieceType.Knight:
                    GenerateStepMoves(sq, file, rank, white, KnightOffsets, legal);
                    break;
                case DesktopPieceType.Bishop:
                    GenerateSlideMoves(sq, file, rank, white, BishopDirs, legal);
                    break;
                case DesktopPieceType.Rook:
                    GenerateSlideMoves(sq, file, rank, white, RookDirs, legal);
                    break;
                case DesktopPieceType.Queen:
                    GenerateSlideMoves(sq, file, rank, white, BishopDirs, legal);
                    GenerateSlideMoves(sq, file, rank, white, RookDirs, legal);
                    break;
                case DesktopPieceType.King:
                    GenerateStepMoves(sq, file, rank, white, KingOffsets, legal);
                    GenerateCastlingMoves(white, legal);
                    break;
            }
        }

        return legal;
    }

    private void TryAddLegal(InternalMove move, bool moverWhite, List<InternalMove> legal)
    {
        var next = ApplyMove(move);
        if (!next.IsInCheck(moverWhite))
            legal.Add(move);
    }

    private void GeneratePawnMoves(int sq, int file, int rank, bool white, List<InternalMove> legal)
    {
        var dir = white ? 1 : -1;
        var startRank = white ? 1 : 6;
        var promoRank = white ? 7 : 0;
        var nextRank = rank + dir;
        if (nextRank is < 0 or > 7)
            return;

        var oneSq = nextRank * 8 + file;
        if (_squares[oneSq] == 0)
        {
            AddPawnMoveWithPromos(sq, oneSq, nextRank == promoRank, white, legal);

            if (rank == startRank)
            {
                var twoSq = (rank + 2 * dir) * 8 + file;
                if (_squares[twoSq] == 0)
                    TryAddLegal(new InternalMove(sq, twoSq), white, legal);
            }
        }

        for (var df = -1; df <= 1; df += 2)
        {
            var nf = file + df;
            if (nf is < 0 or > 7)
                continue;

            var capSq = nextRank * 8 + nf;
            if (IsSidePiece(capSq, !white) || capSq == _epSquare)
                AddPawnMoveWithPromos(sq, capSq, nextRank == promoRank, white, legal);
        }
    }

    private void AddPawnMoveWithPromos(int from, int to, bool isPromo, bool white, List<InternalMove> legal)
    {
        if (!isPromo)
        {
            TryAddLegal(new InternalMove(from, to), white, legal);
            return;
        }

        TryAddLegal(new InternalMove(from, to, DesktopPieceType.Queen), white, legal);
        TryAddLegal(new InternalMove(from, to, DesktopPieceType.Rook), white, legal);
        TryAddLegal(new InternalMove(from, to, DesktopPieceType.Bishop), white, legal);
        TryAddLegal(new InternalMove(from, to, DesktopPieceType.Knight), white, legal);
    }

    private void GenerateStepMoves(
        int sq,
        int file,
        int rank,
        bool white,
        (int dFile, int dRank)[] offsets,
        List<InternalMove> legal)
    {
        foreach (var (df, dr) in offsets)
        {
            var nf = file + df;
            var nr = rank + dr;
            if (nf is < 0 or > 7 || nr is < 0 or > 7)
                continue;

            var to = nr * 8 + nf;
            if (IsSidePiece(to, white))
                continue;

            TryAddLegal(new InternalMove(sq, to), white, legal);
        }
    }

    private void GenerateSlideMoves(
        int sq,
        int file,
        int rank,
        bool white,
        (int dFile, int dRank)[] dirs,
        List<InternalMove> legal)
    {
        foreach (var (df, dr) in dirs)
        {
            var nf = file + df;
            var nr = rank + dr;
            while (nf is >= 0 and <= 7 && nr is >= 0 and <= 7)
            {
                var to = nr * 8 + nf;
                if (IsSidePiece(to, white))
                    break;

                TryAddLegal(new InternalMove(sq, to), white, legal);

                if (_squares[to] != 0)
                    break;

                nf += df;
                nr += dr;
            }
        }
    }

    private void GenerateCastlingMoves(bool white, List<InternalMove> legal)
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
                legal.Add(new InternalMove(4, 6));
            }

            if ((_castling & CastleWQ) != 0 &&
                _squares[4] == 6 && _squares[0] == 4 &&
                _squares[1] == 0 && _squares[2] == 0 && _squares[3] == 0 &&
                !IsSquareAttacked(3, false) && !IsSquareAttacked(2, false))
            {
                legal.Add(new InternalMove(4, 2));
            }
        }
        else
        {
            if ((_castling & CastleBK) != 0 &&
                _squares[60] == -6 && _squares[63] == -4 &&
                _squares[61] == 0 && _squares[62] == 0 &&
                !IsSquareAttacked(61, true) && !IsSquareAttacked(62, true))
            {
                legal.Add(new InternalMove(60, 62));
            }

            if ((_castling & CastleBQ) != 0 &&
                _squares[60] == -6 && _squares[56] == -4 &&
                _squares[57] == 0 && _squares[58] == 0 && _squares[59] == 0 &&
                !IsSquareAttacked(59, true) && !IsSquareAttacked(58, true))
            {
                legal.Add(new InternalMove(60, 58));
            }
        }
    }

    private string FormatSan(
        InternalMove move,
        List<InternalMove> legalMoves,
        DesktopChessBoard after,
        bool isCapture,
        bool isCastling)
    {
        var pieceType = GetPieceType(move.From);
        var fromFile = move.From & 7;
        var fromRank = move.From >> 3;
        var toFile = move.To & 7;

        var sb = new StringBuilder(8);
        if (isCastling)
        {
            sb.Append(toFile == 6 ? "O-O" : "O-O-O");
        }
        else
        {
            if (pieceType == DesktopPieceType.Pawn)
            {
                if (isCapture)
                    sb.Append((char)('a' + fromFile));
            }
            else
            {
                sb.Append(PieceLetter(pieceType));

                var anyConflict = false;
                var sameFileConflict = false;
                var sameRankConflict = false;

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

            if (move.Promotion != DesktopPieceType.None)
            {
                sb.Append('=');
                sb.Append(PieceLetter(move.Promotion));
            }
        }

        if (after.IsSideToMoveInCheck)
        {
            sb.Append(after.GenerateInternalLegalMoves().Count > 0 ? '+' : '#');
        }

        return sb.ToString();
    }

    private static string FormatUci(InternalMove move)
    {
        var baseUci = SquareToString(move.From) + SquareToString(move.To);
        var promo = PromoToChar(move.Promotion);
        return promo == '\0' ? baseUci : baseUci + promo;
    }

    private static DesktopPieceType ParsePromotionChar(char promo) =>
        char.ToLowerInvariant(promo) switch
        {
            'q' => DesktopPieceType.Queen,
            'r' => DesktopPieceType.Rook,
            'b' => DesktopPieceType.Bishop,
            'n' => DesktopPieceType.Knight,
            _ => DesktopPieceType.None
        };

    private static char PromoToChar(DesktopPieceType type) => type switch
    {
        DesktopPieceType.Queen => 'q',
        DesktopPieceType.Rook => 'r',
        DesktopPieceType.Bishop => 'b',
        DesktopPieceType.Knight => 'n',
        _ => '\0'
    };

    private static char PieceLetter(DesktopPieceType type) => type switch
    {
        DesktopPieceType.Knight => 'N',
        DesktopPieceType.Bishop => 'B',
        DesktopPieceType.Rook => 'R',
        DesktopPieceType.Queen => 'Q',
        DesktopPieceType.King => 'K',
        _ => '?'
    };

    private static char PieceToFenChar(sbyte piece) => piece switch
    {
        1 => 'P',
        2 => 'N',
        3 => 'B',
        4 => 'R',
        5 => 'Q',
        6 => 'K',
        -1 => 'p',
        -2 => 'n',
        -3 => 'b',
        -4 => 'r',
        -5 => 'q',
        -6 => 'k',
        _ => '\0'
    };
}
