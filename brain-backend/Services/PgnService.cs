using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Deterministic PGN importer and exporter supporting Chess.com and Lichess PGNs,
/// stripping comments/clocks/variations/NAGs on import, replaying SAN moves through
/// <see cref="ChessBoard"/> to build per-ply FENs, looking up ECO openings, and exporting
/// annotated PGN with {[%eval ...]} comments and standard NAGs ($1..$6).
/// </summary>
public sealed partial class PgnService
{
    public const string StandardStartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private static readonly Regex HeaderRegex = CreateHeaderRegex();
    private static readonly Regex ChessComGameIdRegex = CreateChessComGameIdRegex();
    private static readonly Regex LichessGameIdRegex = CreateLichessGameIdRegex();

    [GeneratedRegex(@"^\s*\[([A-Za-z0-9_]+)\s+""((?:\\.|[^""\\])*)""\]\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateHeaderRegex();

    [GeneratedRegex(@"chess\.com/(?:game/(?:live|daily)|live/game)/(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateChessComGameIdRegex();

    [GeneratedRegex(@"lichess\.org/([A-Za-z0-9]{8})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateLichessGameIdRegex();

    private readonly IOpeningBookService? _openingBook;

    public PgnService(IOpeningBookService? openingBook = null)
    {
        _openingBook = openingBook;
    }

    /// <summary>
    /// Parses a PGN string into a full <see cref="ArchivedGameDetail"/> ready for SQLite persistence
    /// and optional batch deep review. Throws <see cref="FormatException"/> on empty or invalid PGN.
    /// </summary>
    public ArchivedGameDetail ImportPgn(PgnImportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ImportPgn(request.Pgn, request.Title, request.UserColor, request.Platform);
    }

    public ArchivedGameDetail ImportPgn(
        string? pgn,
        string? title = null,
        string? userColor = null,
        string? platformOverride = null)
    {
        if (string.IsNullOrWhiteSpace(pgn))
            throw new FormatException("PGN text is empty.");

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var movetextBuilder = new StringBuilder();

        using (var reader = new StringReader(pgn))
        {
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0)
                    continue;

                var headerMatch = HeaderRegex.Match(trimmed);
                if (headerMatch.Success)
                {
                    var key = headerMatch.Groups[1].Value;
                    var rawVal = headerMatch.Groups[2].Value
                        .Replace("\\\"", "\"", StringComparison.Ordinal)
                        .Replace("\\\\", "\\", StringComparison.Ordinal);
                    headers[key] = rawVal;
                    continue;
                }

                // Reject malformed tag line that starts with '[' without closing cleanly
                if (trimmed.StartsWith('[') && !trimmed.EndsWith(']'))
                    throw new FormatException($"Malformed PGN header line: '{trimmed}'.");

                movetextBuilder.Append(' ');
                movetextBuilder.Append(trimmed);
            }
        }

        var rawMovetext = movetextBuilder.ToString().Trim();
        if (string.IsNullOrWhiteSpace(rawMovetext))
            throw new FormatException("PGN contains no movetext.");

        var (sanTokens, movetextResult) = TokenizeMovetext(rawMovetext);
        if (sanTokens.Count == 0)
            throw new FormatException("PGN contains no valid chess moves.");

        var startFen = StandardStartFen;
        if (headers.TryGetValue("FEN", out var customFen) && !string.IsNullOrWhiteSpace(customFen))
        {
            if (!FenValidator.IsValidFen(customFen))
                throw new FormatException($"Invalid FEN header in PGN: '{customFen}'.");
            startFen = NormalizeFullFen(customFen);
        }

        if (!ChessBoard.TryParseFen(startFen, out var board))
            throw new FormatException($"Could not initialize board from FEN '{startFen}'.");

        var moves = new List<ArchivedGameMove>(sanTokens.Count);
        var currentFen = startFen;
        OpeningInfo? deepestOpening = null;
        bool stillInBook = string.Equals(
            GameReviewService.NormalizePositionKey(startFen),
            AnalysisStateService.StartingPositionKey,
            StringComparison.Ordinal);

        for (int i = 0; i < sanTokens.Count; i++)
        {
            var rawSan = sanTokens[i];
            if (!TryMatchSanMove(board, rawSan, out var chessMove, out var canonicalSan))
            {
                throw new FormatException($"Illegal or unrecognized SAN move '{rawSan}' at ply {i + 1}.");
            }

            var movedPiece = board.GetPieceType(chessMove.From);
            bool wasCapture = board.IsOccupied(chessMove.To) ||
                (movedPiece == PieceType.Pawn && (chessMove.From & 7) != (chessMove.To & 7));
            var moverColor = board.WhiteToMove ? "w" : "b";
            var moveNumber = ParseFullmoveNumber(currentFen);

            var nextBoard = board.MakeMove(chessMove);
            var nextFen = BuildNextFen(currentFen, nextBoard, chessMove, movedPiece, wasCapture);
            var uci = MoveToUci(chessMove);

            var isBook = false;
            if (stillInBook && _openingBook != null)
            {
                var bookMatch = _openingBook.LookupByFen(nextFen);
                if (bookMatch != null)
                {
                    deepestOpening = bookMatch.Clone();
                    isBook = true;
                }
                else
                {
                    stillInBook = false;
                }
            }

            moves.Add(new ArchivedGameMove
            {
                Ply = i + 1,
                MoveNumber = moveNumber,
                Color = moverColor,
                FenBefore = currentFen,
                FenAfter = nextFen,
                PlayedMoveUci = uci,
                PlayedMoveSan = canonicalSan,
                Classification = isBook ? EvaluationService.TierBook : "Unknown",
                MoveAccuracyPercent = isBook ? 100.0 : 0.0,
                CoachExplanation = null
            });

            board = nextBoard;
            currentFen = nextFen;
        }

        var site = headers.GetValueOrDefault("Site") ?? string.Empty;
        var link = headers.GetValueOrDefault("Link") ?? string.Empty;
        var (platform, externalGameId) = DetectPlatformAndExternalId(site, link, platformOverride);

        var whiteName = CleanHeaderPlayer(headers.GetValueOrDefault("White"));
        var blackName = CleanHeaderPlayer(headers.GetValueOrDefault("Black"));
        var whiteElo = ParseOptionalElo(headers.GetValueOrDefault("WhiteElo"));
        var blackElo = ParseOptionalElo(headers.GetValueOrDefault("BlackElo"));

        var headerResult = GameArchiveRepository.NormalizeResult(headers.GetValueOrDefault("Result"));
        var finalResult = headerResult != "*" ? headerResult : GameArchiveRepository.NormalizeResult(movetextResult);

        var eco = !string.IsNullOrWhiteSpace(deepestOpening?.Eco)
            ? deepestOpening.Eco
            : NullIfEmptyOrQuestion(headers.GetValueOrDefault("ECO"));
        var openingName = !string.IsNullOrWhiteSpace(deepestOpening?.Name)
            ? deepestOpening.Name
            : NullIfEmptyOrQuestion(headers.GetValueOrDefault("Opening"))
              ?? NullIfEmptyOrQuestion(title)
              ?? NullIfEmptyOrQuestion(headers.GetValueOrDefault("Event"));

        var startedAtUtc = ParsePgnDateTimeUtc(
            headers.GetValueOrDefault("UTCDate") ?? headers.GetValueOrDefault("Date"),
            headers.GetValueOrDefault("UTCTime") ?? headers.GetValueOrDefault("StartTime"));

        var timeControl = NullIfEmptyOrQuestion(headers.GetValueOrDefault("TimeControl"));
        var resolvedUserColor = string.Equals(userColor, "b", StringComparison.OrdinalIgnoreCase) ? "b" : "w";

        var whiteProfile = new PlayerProfile
        {
            Username = whiteName,
            Rating = whiteElo,
            Platform = platform,
            ProfileUrl = PlayerProfile.BuildSafeProfileUrl(platform, whiteName)
        };
        var blackProfile = new PlayerProfile
        {
            Username = blackName,
            Rating = blackElo,
            Platform = platform,
            ProfileUrl = PlayerProfile.BuildSafeProfileUrl(platform, blackName)
        };

        var whiteCounts = EvaluationService.ComputeTenTierCounts(moves, "w");
        var blackCounts = EvaluationService.ComputeTenTierCounts(moves, "b");

        var detail = new ArchivedGameDetail
        {
            Summary = new ArchivedGameSummary
            {
                GameId = $"pgn-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
                Platform = platform,
                ExternalGameId = externalGameId,
                StartedAtUtc = startedAtUtc,
                EndedAtUtc = finalResult != "*" ? startedAtUtc : null,
                WhitePlayer = whiteProfile,
                BlackPlayer = blackProfile,
                UserColor = resolvedUserColor,
                Result = finalResult,
                TimeControl = timeControl,
                OpeningEco = eco,
                OpeningName = openingName,
                TotalPlies = moves.Count,
                IsDeepReviewed = false,
                ReviewDepth = null,
                Counts = TenTierCounts.Combine(whiteCounts, blackCounts)
            },
            WhiteCounts = whiteCounts,
            BlackCounts = blackCounts,
            Moves = moves,
            KeyMoments = []
        };

        detail.Pgn = ExportPgn(detail);
        return detail;
    }

    /// <summary>
    /// Exports an <see cref="ArchivedGameDetail"/> as a standards-compliant annotated PGN string
    /// containing standard Seven Tag Roster + ECO/Opening headers, SAN movetext,
    /// {[%eval +0.45]} / {[%eval #3]} comments, and standard NAGs ($1..$6).
    /// </summary>
    public string ExportPgn(ArchivedGameDetail game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var s = game.Summary ?? new ArchivedGameSummary();

        var sb = new StringBuilder(512);

        var eventName = s.Platform switch
        {
            "chess.com" => "Chess.com Game",
            "lichess" => "Lichess Game",
            _ => "Kazak Analyzed Game"
        };
        var siteName = s.Platform switch
        {
            "chess.com" when !string.IsNullOrWhiteSpace(s.ExternalGameId) => $"https://www.chess.com/game/live/{s.ExternalGameId}",
            "chess.com" => "https://www.chess.com",
            "lichess" when !string.IsNullOrWhiteSpace(s.ExternalGameId) => $"https://lichess.org/{s.ExternalGameId}",
            "lichess" => "https://lichess.org",
            _ => "Kazak"
        };

        var dateUtc = s.StartedAtUtc == default ? DateTime.UtcNow : s.StartedAtUtc;
        var whiteName = string.IsNullOrWhiteSpace(s.WhitePlayer?.Username) ? "White" : s.WhitePlayer.Username;
        var blackName = string.IsNullOrWhiteSpace(s.BlackPlayer?.Username) ? "Black" : s.BlackPlayer.Username;
        var result = GameArchiveRepository.NormalizeResult(s.Result);

        AppendHeader(sb, "Event", eventName);
        AppendHeader(sb, "Site", siteName);
        AppendHeader(sb, "Date", dateUtc.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture));
        AppendHeader(sb, "White", whiteName);
        AppendHeader(sb, "Black", blackName);
        AppendHeader(sb, "WhiteElo", s.WhitePlayer?.Rating?.ToString(CultureInfo.InvariantCulture) ?? "?");
        AppendHeader(sb, "BlackElo", s.BlackPlayer?.Rating?.ToString(CultureInfo.InvariantCulture) ?? "?");
        AppendHeader(sb, "Result", result);

        if (!string.IsNullOrWhiteSpace(s.TimeControl))
            AppendHeader(sb, "TimeControl", s.TimeControl);
        if (!string.IsNullOrWhiteSpace(s.OpeningEco))
            AppendHeader(sb, "ECO", s.OpeningEco);
        if (!string.IsNullOrWhiteSpace(s.OpeningName))
            AppendHeader(sb, "Opening", s.OpeningName);

        if (game.Moves.Count > 0 && !string.IsNullOrWhiteSpace(game.Moves[0].FenBefore))
        {
            var firstPosKey = GameReviewService.NormalizePositionKey(game.Moves[0].FenBefore);
            if (!string.Equals(firstPosKey, AnalysisStateService.StartingPositionKey, StringComparison.Ordinal))
            {
                AppendHeader(sb, "SetUp", "1");
                AppendHeader(sb, "FEN", game.Moves[0].FenBefore);
            }
        }

        sb.AppendLine();

        var moveParts = new List<string>(game.Moves.Count * 2 + 1);
        for (int i = 0; i < game.Moves.Count; i++)
        {
            var move = game.Moves[i];
            var isWhite = !string.Equals(move.Color, "b", StringComparison.OrdinalIgnoreCase);
            var moveNum = move.MoveNumber > 0 ? move.MoveNumber : (i / 2) + 1;

            if (isWhite)
            {
                moveParts.Add($"{moveNum}.");
            }
            else if (i == 0)
            {
                moveParts.Add($"{moveNum}...");
            }

            var san = ResolveMoveSan(move);
            moveParts.Add(san);

            var nag = ClassificationToNag(move.Classification);
            if (nag != null)
            {
                moveParts.Add(nag);
            }

            if (s.IsDeepReviewed || move.EvalAfterCp != 0 || move.EvalBeforeCp != 0)
            {
                moveParts.Add($"{{[%eval {FormatEvalComment(move.EvalAfterCp)}]}}");
            }
        }

        moveParts.Add(result);
        sb.Append(string.Join(' ', moveParts));
        return sb.ToString();
    }

    internal static string FormatEvalComment(int evalWhiteCp)
    {
        var abs = Math.Abs(evalWhiteCp);
        if (abs >= 20000)
        {
            var sign = evalWhiteCp > 0 ? string.Empty : "-";
            var mateMoves = Math.Max(1, 30000 - abs);
            return $"#{sign}{mateMoves}";
        }

        if (abs >= 9000)
        {
            var sign = evalWhiteCp > 0 ? string.Empty : "-";
            var mateMoves = Math.Max(1, 10000 - abs);
            return $"#{sign}{mateMoves}";
        }

        var pawns = evalWhiteCp / 100.0;
        return pawns.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);
    }

    internal static string? ClassificationToNag(string? classification) => classification switch
    {
        EvaluationService.TierGreat => "$1",
        EvaluationService.TierMistake => "$2",
        EvaluationService.TierBrilliant => "$3",
        EvaluationService.TierBlunder => "$4",
        EvaluationService.TierMiss => "$4",
        EvaluationService.TierExcellent => "$5",
        EvaluationService.TierInaccuracy => "$6",
        _ => null
    };

    private static string ResolveMoveSan(ArchivedGameMove move)
    {
        if (!string.IsNullOrWhiteSpace(move.PlayedMoveSan))
            return move.PlayedMoveSan;

        if (!string.IsNullOrWhiteSpace(move.FenBefore) &&
            !string.IsNullOrWhiteSpace(move.PlayedMoveUci) &&
            ChessBoard.TryParseFen(move.FenBefore, out var board))
        {
            var computed = board.ToSan(move.PlayedMoveUci);
            if (!string.IsNullOrWhiteSpace(computed))
                return computed;
        }

        return string.IsNullOrWhiteSpace(move.PlayedMoveUci) ? "--" : move.PlayedMoveUci;
    }

    private static void AppendHeader(StringBuilder sb, string key, string value)
    {
        var escaped = (value ?? string.Empty)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
        sb.Append('[').Append(key).Append(" \"").Append(escaped).AppendLine("\"]");
    }

    /// <summary>
    /// Strips {comments}, ;line comments, nested (variations), $NAGs, and move numbers,
    /// returning ordered SAN tokens and any trailing result token.
    /// </summary>
    internal static (List<string> Moves, string? ResultToken) TokenizeMovetext(string movetext)
    {
        var cleaned = new StringBuilder(movetext.Length);
        int braceDepth = 0;
        int parenDepth = 0;
        bool inLineComment = false;

        for (int i = 0; i < movetext.Length; i++)
        {
            char c = movetext[i];

            if (inLineComment)
            {
                if (c is '\n' or '\r')
                {
                    inLineComment = false;
                    cleaned.Append(' ');
                }
                continue;
            }

            if (braceDepth > 0)
            {
                if (c == '}')
                {
                    braceDepth--;
                    if (braceDepth == 0)
                        cleaned.Append(' ');
                }
                continue;
            }

            if (c == '{')
            {
                braceDepth++;
                cleaned.Append(' ');
                continue;
            }

            if (c == ';')
            {
                inLineComment = true;
                cleaned.Append(' ');
                continue;
            }

            if (c == '(')
            {
                parenDepth++;
                cleaned.Append(' ');
                continue;
            }

            if (c == ')')
            {
                if (parenDepth > 0)
                    parenDepth--;
                cleaned.Append(' ');
                continue;
            }

            if (parenDepth > 0)
                continue;

            cleaned.Append(c);
        }

        var rawTokens = cleaned.ToString()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        var moves = new List<string>(rawTokens.Length);
        string? resultToken = null;

        foreach (var raw in rawTokens)
        {
            var token = raw.Trim();
            if (token.Length == 0)
                continue;

            // Strip NAG ($1..$255)
            if (token[0] == '$')
                continue;

            // Result tokens
            if (token is "1-0" or "0-1" or "1/2-1/2" or "½-½" or "*")
            {
                resultToken = token;
                continue;
            }

            // Pure move number or ellipsis ("1.", "12...", "...")
            if (IsMoveNumberOrEllipsis(token))
                continue;

            // Handle attached move numbers like "1.e4" or "1...c5"
            var dotIdx = token.LastIndexOf('.');
            if (dotIdx >= 0)
            {
                var prefix = token[..(dotIdx + 1)];
                if (IsMoveNumberOrEllipsis(prefix))
                {
                    token = token[(dotIdx + 1)..];
                    if (token.Length == 0)
                        continue;
                }
            }

            moves.Add(token);
        }

        return (moves, resultToken);
    }

    private static bool IsMoveNumberOrEllipsis(string token)
    {
        bool hasDot = false;
        foreach (char c in token)
        {
            if (c == '.')
                hasDot = true;
            else if (c is < '0' or > '9')
                return false;
        }
        return hasDot;
    }

    internal static bool TryMatchSanMove(
        ChessBoard board,
        string rawSan,
        out ChessMove matchedMove,
        out string canonicalSan)
    {
        matchedMove = default;
        canonicalSan = string.Empty;

        var normalized = NormalizeSanForCompare(rawSan);
        if (string.IsNullOrEmpty(normalized))
            return false;

        var legalMoves = board.GenerateLegalMoves();
        foreach (var move in legalMoves)
        {
            var uci = MoveToUci(move);
            var candidateSan = board.ToSan(uci);
            if (string.IsNullOrEmpty(candidateSan))
                continue;

            if (string.Equals(NormalizeSanForCompare(candidateSan), normalized, StringComparison.Ordinal))
            {
                matchedMove = move;
                canonicalSan = candidateSan;
                return true;
            }
        }

        // Fallback: allow over-disambiguated or relaxed capture/promotion notation (e.g., Ng1f3, e8Q, ed5).
        foreach (var move in legalMoves)
        {
            var uci = MoveToUci(move);
            var candidateSan = board.ToSan(uci);
            if (string.IsNullOrEmpty(candidateSan))
                continue;

            var relaxedTarget = normalized.Replace("x", string.Empty, StringComparison.Ordinal)
                                          .Replace("=", string.Empty, StringComparison.Ordinal);
            var relaxedCandidate = NormalizeSanForCompare(candidateSan)
                .Replace("x", string.Empty, StringComparison.Ordinal)
                .Replace("=", string.Empty, StringComparison.Ordinal);

            if (string.Equals(relaxedCandidate, relaxedTarget, StringComparison.Ordinal))
            {
                matchedMove = move;
                canonicalSan = candidateSan;
                return true;
            }

            // Full-square disambiguation fallback (e.g. "Ng1f3" or "Ng1xf3")
            var piece = board.GetPieceType(move.From);
            if (piece is not PieceType.Pawn and not PieceType.None)
            {
                var full = $"{PieceLetter(piece)}{ChessBoard.SquareToString(move.From)}{ChessBoard.SquareToString(move.To)}";
                if (string.Equals(full, relaxedTarget, StringComparison.Ordinal))
                {
                    matchedMove = move;
                    canonicalSan = candidateSan;
                    return true;
                }
            }
        }

        return false;
    }

    private static string NormalizeSanForCompare(string san)
    {
        var s = san.Trim();
        // Strip trailing annotations/checks (+, #, !, ?)
        while (s.Length > 0 && s[^1] is '+' or '#' or '!' or '?')
        {
            s = s[..^1];
        }

        if (s.Equals("0-0-0", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("O-O-O", StringComparison.OrdinalIgnoreCase))
            return "O-O-O";

        if (s.Equals("0-0", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("O-O", StringComparison.OrdinalIgnoreCase))
            return "O-O";

        // Normalize promotion without '=' (e.g. "e8Q" -> "e8=Q")
        if (s.Length >= 3 && s[^1] is 'Q' or 'R' or 'B' or 'N' && s[^2] != '=' && s[^2] is '1' or '8')
        {
            s = $"{s[..^1]}={s[^1]}";
        }

        return s;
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

    internal static string MoveToUci(ChessMove move)
    {
        var baseUci = $"{ChessBoard.SquareToString(move.From)}{ChessBoard.SquareToString(move.To)}";
        if (move.Promotion == PieceType.None)
            return baseUci;

        char promo = move.Promotion switch
        {
            PieceType.Queen => 'q',
            PieceType.Rook => 'r',
            PieceType.Bishop => 'b',
            PieceType.Knight => 'n',
            _ => 'q'
        };
        return $"{baseUci}{promo}";
    }

    internal static string BuildPiecePlacement(ChessBoard board)
    {
        var sb = new StringBuilder(72);
        for (int rank = 7; rank >= 0; rank--)
        {
            int empty = 0;
            for (int file = 0; file < 8; file++)
            {
                int sq = rank * 8 + file;
                var type = board.GetPieceType(sq);
                if (type == PieceType.None)
                {
                    empty++;
                    continue;
                }

                if (empty > 0)
                {
                    sb.Append(empty);
                    empty = 0;
                }

                char c = type switch
                {
                    PieceType.Pawn => 'P',
                    PieceType.Knight => 'N',
                    PieceType.Bishop => 'B',
                    PieceType.Rook => 'R',
                    PieceType.Queen => 'Q',
                    PieceType.King => 'K',
                    _ => ' '
                };
                sb.Append(board.IsWhitePiece(sq) ? c : char.ToLowerInvariant(c));
            }

            if (empty > 0)
                sb.Append(empty);

            if (rank > 0)
                sb.Append('/');
        }

        return sb.ToString();
    }

    internal static string BuildNextFen(
        string fenBefore,
        ChessBoard boardAfter,
        ChessMove move,
        PieceType movedPiece,
        bool wasCapture)
    {
        var parts = fenBefore.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var prevActiveWhite = parts.Length < 2 || parts[1] == "w";
        var prevCastling = parts.Length >= 3 ? parts[2] : "-";
        int prevHalfmove = parts.Length >= 5 && int.TryParse(parts[4], out var hm) ? hm : 0;
        int prevFullmove = parts.Length >= 6 && int.TryParse(parts[5], out var fm) ? fm : 1;

        var placement = BuildPiecePlacement(boardAfter);
        var active = boardAfter.WhiteToMove ? "w" : "b";

        bool wk = prevCastling.Contains('K', StringComparison.Ordinal);
        bool wq = prevCastling.Contains('Q', StringComparison.Ordinal);
        bool bk = prevCastling.Contains('k', StringComparison.Ordinal);
        bool bq = prevCastling.Contains('q', StringComparison.Ordinal);

        if (move.From == 4 || move.To == 4) { wk = false; wq = false; }
        if (move.From == 0 || move.To == 0) { wq = false; }
        if (move.From == 7 || move.To == 7) { wk = false; }
        if (move.From == 60 || move.To == 60) { bk = false; bq = false; }
        if (move.From == 56 || move.To == 56) { bq = false; }
        if (move.From == 63 || move.To == 63) { bk = false; }

        var castling = new StringBuilder(4);
        if (wk) castling.Append('K');
        if (wq) castling.Append('Q');
        if (bk) castling.Append('k');
        if (bq) castling.Append('q');
        var castlingStr = castling.Length > 0 ? castling.ToString() : "-";

        int fromRank = move.From >> 3;
        int toRank = move.To >> 3;
        int fromFile = move.From & 7;
        string ep = (movedPiece == PieceType.Pawn && Math.Abs(toRank - fromRank) == 2)
            ? ChessBoard.SquareToString(((fromRank + toRank) / 2) * 8 + fromFile)
            : "-";

        int halfmove = (movedPiece == PieceType.Pawn || wasCapture) ? 0 : prevHalfmove + 1;
        int fullmove = prevActiveWhite ? prevFullmove : prevFullmove + 1;

        return $"{placement} {active} {castlingStr} {ep} {halfmove} {fullmove}";
    }

    private static string NormalizeFullFen(string fen)
    {
        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var placement = parts[0];
        var active = parts.Length >= 2 ? parts[1] : "w";
        var castling = parts.Length >= 3 ? parts[2] : "-";
        var ep = parts.Length >= 4 ? parts[3] : "-";
        var half = parts.Length >= 5 ? parts[4] : "0";
        var full = parts.Length >= 6 ? parts[5] : "1";
        return $"{placement} {active} {castling} {ep} {half} {full}";
    }

    private static int ParseFullmoveNumber(string fen)
    {
        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 6 && int.TryParse(parts[5], out var fm) && fm > 0 ? fm : 1;
    }

    private static (string Platform, string? ExternalGameId) DetectPlatformAndExternalId(
        string site,
        string link,
        string? platformOverride)
    {
        var combined = $"{site} {link}";
        if (combined.Contains("chess.com", StringComparison.OrdinalIgnoreCase))
        {
            var m = ChessComGameIdRegex.Match(combined);
            return ("chess.com", m.Success ? m.Groups[1].Value : null);
        }

        if (combined.Contains("lichess.org", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("lichess", StringComparison.OrdinalIgnoreCase))
        {
            var m = LichessGameIdRegex.Match(combined);
            return ("lichess", m.Success ? m.Groups[1].Value : null);
        }

        if (!string.IsNullOrWhiteSpace(platformOverride))
            return (PlayerProfile.NormalizePlatform(platformOverride), null);

        return ("pgn", null);
    }

    private static string CleanHeaderPlayer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        var trimmed = raw.Trim();
        return trimmed == "?" ? string.Empty : trimmed;
    }

    private static int? ParseOptionalElo(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        return int.TryParse(raw.Trim(), out var elo) && elo is >= 100 and <= 4000 ? elo : null;
    }

    private static string? NullIfEmptyOrQuestion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var trimmed = raw.Trim();
        return trimmed is "?" or "-" ? null : trimmed;
    }

    private static DateTime ParsePgnDateTimeUtc(string? dateRaw, string? timeRaw)
    {
        if (!string.IsNullOrWhiteSpace(dateRaw) &&
            DateTime.TryParseExact(
                dateRaw.Trim(),
                ["yyyy.MM.dd", "yyyy-MM-dd"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var date))
        {
            if (!string.IsNullOrWhiteSpace(timeRaw) &&
                TimeSpan.TryParseExact(timeRaw.Trim(), @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var tod))
            {
                return DateTime.SpecifyKind(date.Date + tod, DateTimeKind.Utc);
            }
            return DateTime.SpecifyKind(date, DateTimeKind.Utc);
        }

        return DateTime.UtcNow;
    }
}
