using BrainBackend.Services;

namespace BrainBackend.Tests;

public class OpeningBookTests
{
    private static readonly OpeningBookService SharedBook = new();

    [Fact]
    public void EmbeddedOpeningBook_LoadsOver500PositionsQuicklyWithZeroInvalidLines()
    {
        var fresh = new OpeningBookService();
        Assert.True(fresh.EntryCount >= 500, $"Expected >= 500 indexed ECO positions, got {fresh.EntryCount}");
        Assert.Equal(0, fresh.InvalidLineCount);
        Assert.True(fresh.LoadElapsedMs < 5000, $"Expected fast startup (< 5000ms), took {fresh.LoadElapsedMs}ms");
    }

    [Fact]
    public void EmbeddedTsv_EverySingleLineReplaysWith100PercentLegalMoves()
    {
        var lines = OpeningBookService.ReadEmbeddedResourceLines().ToList();
        Assert.NotEmpty(lines);
        Assert.True(ChessBoard.TryParseFen(OpeningBookService.StartingFen, out var startBoard));

        int checkedLines = 0;
        var illegalLines = new List<string>();

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
                continue;

            var cols = trimmed.Split('\t');
            Assert.True(cols.Length >= 3, $"Malformed TSV row: {trimmed}");
            if (cols[0].Equals("eco", StringComparison.OrdinalIgnoreCase))
                continue;

            var board = startBoard;
            var moves = cols[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.NotEmpty(moves);

            foreach (var uci in moves)
            {
                if (!ChessBoard.TryParseUciMove(uci, out var move) ||
                    !board.GenerateLegalMoves().Contains(move))
                {
                    illegalLines.Add($"{cols[0]} | {cols[1]} | illegal move '{uci}' in '{cols[2]}'");
                    break;
                }

                board = board.MakeMove(move);
            }

            checkedLines++;
        }

        Assert.True(checkedLines >= 500, $"Expected >= 500 TSV rows, got {checkedLines}");
        Assert.Empty(illegalLines);
    }

    [Theory]
    // 1. Ruy Lopez (C60)
    [InlineData("e2e4 e7e5 g1f3 b8c6 f1b5", "C60", "Ruy Lopez", 5)]
    // 2. Sicilian Defense (B20)
    [InlineData("e2e4 c7c5", "B20", "Sicilian Defense", 2)]
    // 3. Sicilian Najdorf (B90)
    [InlineData("e2e4 c7c5 g1f3 d7d6 d2d4 c5d4 f3d4 g8f6 b1c3 a7a6", "B90", "Najdorf", 10)]
    // 4. Sicilian Dragon (B70)
    [InlineData("e2e4 c7c5 g1f3 d7d6 d2d4 c5d4 f3d4 g8f6 b1c3 g7g6", "B70", "Dragon", 10)]
    // 5. Italian Game (C50)
    [InlineData("e2e4 e7e5 g1f3 b8c6 f1c4", "C50", "Italian Game", 5)]
    // 6. French Defense (C00)
    [InlineData("e2e4 e7e6", "C00", "French Defense", 2)]
    // 7. Caro-Kann Defense (B10)
    [InlineData("e2e4 c7c6", "B10", "Caro-Kann Defense", 2)]
    // 8. Scandinavian Defense (B01)
    [InlineData("e2e4 d7d5", "B01", "Scandinavian Defense", 2)]
    // 9. Alekhine's Defense (B02)
    [InlineData("e2e4 g8f6", "B02", "Alekhine", 2)]
    // 10. Pirc Defense (B07)
    [InlineData("e2e4 d7d6", "B07", "Pirc Defense", 2)]
    // 11. Queen's Gambit (D06)
    [InlineData("d2d4 d7d5 c2c4", "D06", "Queen's Gambit", 3)]
    // 12. Slav Defense (D10)
    [InlineData("d2d4 d7d5 c2c4 c7c6", "D10", "Slav Defense", 4)]
    // 13. Queen's Gambit Declined (D30)
    [InlineData("d2d4 d7d5 c2c4 e7e6", "D30", "Queen's Gambit Declined", 4)]
    // 14. London System (D02)
    [InlineData("d2d4 d7d5 g1f3 g8f6 c1f4", "D02", "London System", 5)]
    // 15. King's Indian Defense (E60)
    [InlineData("d2d4 g8f6 c2c4 g7g6", "E60", "King's Indian Defense", 4)]
    // 16. Nimzo-Indian Defense (E20)
    [InlineData("d2d4 g8f6 c2c4 e7e6 b1c3 f8b4", "E20", "Nimzo-Indian Defense", 6)]
    // 17. Grunfeld Defense (D80)
    [InlineData("d2d4 g8f6 c2c4 g7g6 b1c3 d7d5", "D80", "Grunfeld Defense", 6)]
    // 18. English Opening (A10)
    [InlineData("c2c4", "A10", "English Opening", 1)]
    // 19. Catalan Opening (E00)
    [InlineData("d2d4 g8f6 c2c4 e7e6 g2g3", "E00", "Catalan Opening", 5)]
    // 20. Dutch Defense (A80)
    [InlineData("d2d4 f7f5", "A80", "Dutch Defense", 2)]
    public void LookupByFen_MatchesClassicOpenings_ForBothFullAndSimplifiedExtensionFens(
        string uciMoves,
        string expectedEco,
        string expectedNamePart,
        int expectedPly)
    {
        var posKey = ReplayToPositionKey(uciMoves);
        var fullFen = $"{posKey} KQkq - 0 1";
        var extensionFen = $"{posKey} - - 0 1";

        var fromFull = SharedBook.LookupByFen(fullFen);
        var fromExt = SharedBook.LookupByFen(extensionFen);

        Assert.NotNull(fromFull);
        Assert.NotNull(fromExt);

        Assert.Equal(expectedEco, fromFull!.Eco);
        Assert.Contains(expectedNamePart, fromFull.Name, StringComparison.OrdinalIgnoreCase);
        Assert.True(fromFull.IsBookPosition);
        Assert.Equal(expectedPly, fromFull.MatchedPly);

        Assert.Equal(fromFull.Eco, fromExt!.Eco);
        Assert.Equal(fromFull.Name, fromExt.Name);
        Assert.Equal(fromFull.MatchedPly, fromExt.MatchedPly);
    }

    [Fact]
    public void LookupByFen_ReturnsIndependentClonesSoMutationsDoNotCorruptIndex()
    {
        var fen = "r1bqkbnr/pppp1ppp/2n5/1B2p3/4P3/5N2/PPPP1PPP/RNBQK2R b - - 0 1"; // Ruy Lopez
        var first = SharedBook.LookupByFen(fen);
        Assert.NotNull(first);

        first!.Eco = "ZZZ";
        first.Name = "Mutated";
        first.IsBookPosition = false;

        var second = SharedBook.LookupByFen(fen);
        Assert.NotNull(second);
        Assert.Equal("C60", second!.Eco);
        Assert.Equal("Ruy Lopez", second.Name);
        Assert.True(second.IsBookPosition);
    }

    [Theory]
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1", "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b")]
    [InlineData("  rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR   b   - - 0 1  ", "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b")]
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b", "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b")]
    public void NormalizePositionKey_ValidFens_ReturnsTwoFieldKey(string fen, string expected)
    {
        Assert.Equal(expected, SharedBook.NormalizePositionKey(fen));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR")] // missing active color
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR x - - 0 1")] // invalid side
    [InlineData("8/8/8/8 w - - 0 1")] // too few ranks
    [InlineData("8/8/8/8/8/8/8/4K3 w - - 0 1")] // missing black king
    [InlineData("not-a-fen")]
    public void NormalizePositionKey_AndLookup_InvalidFens_ReturnNull(string? badFen)
    {
        Assert.Null(SharedBook.NormalizePositionKey(badFen));
        Assert.Null(SharedBook.LookupByFen(badFen));
    }

    [Fact]
    public void LookupByFen_NonBookEndgamePosition_ReturnsNull()
    {
        Assert.Null(SharedBook.LookupByFen("4k3/8/8/8/8/8/4P3/4K3 w - - 0 40"));
        Assert.Null(SharedBook.LookupByFen("5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1"));
    }

    [Fact]
    public void CustomTsvLines_SkipsCommentsInvalidRowsAndKeepsCanonicalFirstTransposition()
    {
        var customLines = new[]
        {
            "# Comment line",
            "eco\tname\tuci",
            "B20\tSicilian Defense\te2e4 c7c5",
            "B20\tSicilian Duplicate\te2e4 c7c5",
            "BAD_ROW_MISSING_TABS",
            "X99\tIllegal Move\te4e5",
            "C50\tItalian Game\te2e4 e7e5 g1f3 b8c6 f1c4"
        };

        var book = new OpeningBookService(customLines);
        Assert.Equal(2, book.EntryCount);
        Assert.Equal(2, book.InvalidLineCount);

        var sicilian = book.LookupByFen("rnbqkbnr/pp1ppppp/8/2p5/4P3/8/PPPP1PPP/RNBQKBNR w - - 0 1");
        Assert.NotNull(sicilian);
        Assert.Equal("Sicilian Defense", sicilian!.Name);
    }

    private static string ReplayToPositionKey(string uciMoves)
    {
        Assert.True(ChessBoard.TryParseFen(OpeningBookService.StartingFen, out var board));
        foreach (var uci in uciMoves.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.True(ChessBoard.TryParseUciMove(uci, out var move), $"Bad UCI '{uci}'");
            Assert.Contains(move, board.GenerateLegalMoves());
            board = board.MakeMove(move);
        }

        return OpeningBookService.FormatPositionKey(board);
    }
}
