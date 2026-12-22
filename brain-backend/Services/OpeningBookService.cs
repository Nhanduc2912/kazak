using System.Collections.Frozen;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using BrainBackend.Models;
using Microsoft.Extensions.Logging;

namespace BrainBackend.Services;

/// <summary>
/// Embedded ECO opening book service indexed by 2-field position-only FEN keys ("&lt;placement&gt; &lt;w|b&gt;").
/// Compatible with both full 6-field FENs and simplified extension FENs ("... - - 0 1").
/// </summary>
public sealed class OpeningBookService : IOpeningBookService
{
    public const string StartingFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string EmbeddedResourceSuffix = "eco-openings.tsv";

    private readonly FrozenDictionary<string, OpeningInfo> _index;

    public int EntryCount => _index.Count;

    internal int InvalidLineCount { get; }
    internal long LoadElapsedMs { get; }

    public OpeningBookService(ILogger<OpeningBookService>? logger = null)
        : this(ReadEmbeddedResourceLines(), logger)
    {
    }

    internal OpeningBookService(IEnumerable<string> lines, ILogger<OpeningBookService>? logger = null)
    {
        var sw = Stopwatch.StartNew();
        var (dict, invalidCount) = BuildIndex(lines);
        _index = dict.ToFrozenDictionary(StringComparer.Ordinal);
        InvalidLineCount = invalidCount;
        sw.Stop();
        LoadElapsedMs = sw.ElapsedMilliseconds;

        logger?.LogInformation(
            "[OpeningBookService] Loaded {Count} ECO opening positions in {ElapsedMs}ms (invalidLines={Invalid})",
            _index.Count, LoadElapsedMs, InvalidLineCount);
    }

    public OpeningInfo? LookupByFen(string? fen)
    {
        var key = NormalizePositionKey(fen);
        if (key == null)
            return null;

        return _index.TryGetValue(key, out var info) ? info.Clone() : null;
    }

    public string? NormalizePositionKey(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return null;

        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return null;

        if (!FenValidator.IsValidFen(fen))
            return null;

        return $"{parts[0]} {parts[1]}";
    }

    internal static string FormatPositionKey(ChessBoard board)
    {
        var sb = new StringBuilder(72);
        for (int rank = 7; rank >= 0; rank--)
        {
            if (rank < 7)
                sb.Append('/');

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
                    sb.Append((char)('0' + empty));
                    empty = 0;
                }

                char symbol = type switch
                {
                    PieceType.Pawn => 'P',
                    PieceType.Knight => 'N',
                    PieceType.Bishop => 'B',
                    PieceType.Rook => 'R',
                    PieceType.Queen => 'Q',
                    PieceType.King => 'K',
                    _ => '?'
                };

                sb.Append(board.IsWhitePiece(sq) ? symbol : char.ToLowerInvariant(symbol));
            }

            if (empty > 0)
                sb.Append((char)('0' + empty));
        }

        sb.Append(' ');
        sb.Append(board.WhiteToMove ? 'w' : 'b');
        return sb.ToString();
    }

    internal static IEnumerable<string> ReadEmbeddedResourceLines()
    {
        var assembly = typeof(OpeningBookService).Assembly;
        var resourceName = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(EmbeddedResourceSuffix, StringComparison.OrdinalIgnoreCase));

        if (resourceName == null)
            yield break;

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
            yield break;

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private static (Dictionary<string, OpeningInfo> Index, int InvalidLines) BuildIndex(IEnumerable<string> lines)
    {
        var index = new Dictionary<string, OpeningInfo>(1024, StringComparer.Ordinal);
        int invalidCount = 0;

        if (!ChessBoard.TryParseFen(StartingFen, out var startBoard))
            return (index, 1);

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith('#'))
                continue;

            var cols = trimmed.Split('\t');
            if (cols.Length < 3)
            {
                invalidCount++;
                continue;
            }

            var eco = cols[0].Trim();
            var name = cols[1].Trim();
            var uciSeq = cols[2].Trim();

            // Skip optional TSV header row
            if (eco.Equals("eco", StringComparison.OrdinalIgnoreCase) &&
                name.Equals("name", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrEmpty(eco) || string.IsNullOrEmpty(name) || string.IsNullOrEmpty(uciSeq))
            {
                invalidCount++;
                continue;
            }

            var moves = uciSeq.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (moves.Length == 0)
            {
                invalidCount++;
                continue;
            }

            var board = startBoard;
            bool lineValid = true;
            foreach (var uci in moves)
            {
                if (!ChessBoard.TryParseUciMove(uci, out var move) ||
                    !board.IsSidePiece(move.From, board.WhiteToMove) ||
                    board.IsSidePiece(move.To, board.WhiteToMove))
                {
                    lineValid = false;
                    break;
                }

                board = board.MakeMove(move);
            }

            if (!lineValid)
            {
                invalidCount++;
                continue;
            }

            var key = FormatPositionKey(board);
            // Keep first canonical entry if a transposition reaches the same position.
            if (!index.ContainsKey(key))
            {
                index[key] = new OpeningInfo
                {
                    Eco = eco,
                    Name = name,
                    IsBookPosition = true,
                    MatchedPly = moves.Length
                };
            }
        }

        return (index, invalidCount);
    }
}
