using BrainBackend.Models;
using BrainBackend.Services;

namespace BrainBackend.Tests;

public class ChessBoardAndBrilliantTests
{
    [Theory]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", "e2e4", "e4")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", "g1f3", "Nf3")]
    [InlineData("r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w KQkq - 4 4", "e1g1", "O-O")]
    [InlineData("r3k2r/pppqpppp/2npbn2/8/8/2NPBN2/PPPQPPPP/R3K2R w KQkq - 6 8", "e1c1", "O-O-O")]
    [InlineData("rnbqkbnr/ppp1pppp/8/3p4/4P3/8/PPPP1PPP/RNBQKBNR w KQkq d6 0 2", "e4d5", "exd5")]
    [InlineData("rnbqkbnr/ppp1p1pp/8/3pPp2/8/8/PPPP1PPP/RNBQKBNR w KQkq f6 0 3", "e5f6", "exf6")]
    [InlineData("7k/4P3/8/8/8/8/8/4K3 w - - 0 1", "e7e8q", "e8=Q+")]
    [InlineData("r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5Q2/PPPP1PPP/RNB1K1NR w KQkq - 4 4", "f3f7", "Qxf7#")]
    [InlineData("4k3/8/8/8/8/8/1N3N2/4K3 w - - 0 1", "b2d3", "Nbd3")]
    [InlineData("k7/8/8/4R3/8/8/8/4R1K1 w - - 0 1", "e1e3", "R1e3")]
    public void ToSan_ProducesStandardAlgebraicNotation(string fen, string uci, string expectedSan)
    {
        Assert.True(ChessBoard.TryParseFen(fen, out var board));
        Assert.Equal(expectedSan, board.ToSan(uci));
    }

    [Fact]
    public void ToSan_IllegalOrMalformedMove_ReturnsNull()
    {
        Assert.True(ChessBoard.TryParseFen("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", out var board));
        Assert.Null(board.ToSan("e2e5"));
        Assert.Null(board.ToSan("bad"));
        Assert.Null(board.ToSan(null));
    }

    [Fact]
    public void BrilliantDetector_GreekGiftBxh7Check_IsFlaggedAsBrilliant()
    {
        // Classic Greek Gift: White Bd3 takes h7 pawn defended by Black Kg8.
        const string greekGiftFen = "r1bq1rk1/pppn1ppp/4pn2/3p4/3P4/2PBPN2/PP3PPP/RNBQK2R w KQ - 0 7";
        Assert.True(ChessBoard.TryParseFen(greekGiftFen, out var board));
        Assert.True(ChessBoard.TryParseUciMove("d3h7", out var move));
        Assert.Equal(-230, board.StaticExchangeEval(move));

        var moves = new List<MoveInfo>
        {
            new() { Move = "d3h7", Score = 210, Depth = 16 },
            new() { Move = "e1g1", Score = 80, Depth = 16 },
            new() { Move = "b1d2", Score = 65, Depth = 16 }
        };

        var brilliant = BrilliantMoveDetector.AnnotateMoves(greekGiftFen, moves, brilliantMode: true);

        Assert.NotNull(brilliant);
        Assert.Equal("d3h7", brilliant!.Move);
        Assert.Equal("Bxh7+", brilliant.San);
        Assert.True(brilliant.IsBrilliant);
        Assert.True(moves[0].IsBrilliant);
        Assert.False(moves[1].IsBrilliant);
        Assert.Equal("O-O", moves[1].San);
    }

    [Fact]
    public void BrilliantDetector_SmotheredMateQueenSacrificeQg8_IsFlaggedAsBrilliant()
    {
        // Philidor's Legacy: White plays Qg8+!! (b3g8); Black Kxg8 is illegal (Nh6 covers g8),
        // Rxg8 is legal, yielding Queen-for-Rook SEE (-400).
        const string smotheredFen = "5r1k/6pp/7N/8/8/1Q6/8/6K1 w - - 0 1";
        Assert.True(ChessBoard.TryParseFen(smotheredFen, out var board));
        Assert.True(ChessBoard.TryParseUciMove("b3g8", out var move));
        Assert.True(board.StaticExchangeEval(move) <= -BrilliantMoveDetector.MinSacrificeCp);

        var moves = new List<MoveInfo>
        {
            new() { Move = "b3g8", Score = 30000, Depth = 16 },
            new() { Move = "b3f7", Score = 500, Depth = 16 }
        };

        var brilliant = BrilliantMoveDetector.AnnotateMoves(smotheredFen, moves, brilliantMode: true);

        Assert.NotNull(brilliant);
        Assert.Equal("b3g8", brilliant!.Move);
        Assert.Equal("Qg8+", brilliant.San);
        Assert.True(brilliant.IsBrilliant);
    }

    [Fact]
    public void BrilliantDetector_ExchangeSacrificeWithin30CpOfBest_IsFlaggedOnPv2()
    {
        // Sicilian-style exchange sacrifice: Black plays Rxc3 (c8c3) capturing Nc3 defended by b2 pawn -> SEE = -180.
        // Even if it's PV #2 within 25 cp of PV #1, brilliant mode flags it.
        const string exchangeSacFen = "2r1k2r/pp1npppp/5n2/8/4P3/2N5/PPP2PPP/R1BQKB1R b KQk - 0 1";
        Assert.True(ChessBoard.TryParseFen(exchangeSacFen, out var board));
        Assert.True(ChessBoard.TryParseUciMove("c8c3", out var move));
        Assert.Equal(-180, board.StaticExchangeEval(move));

        var moves = new List<MoveInfo>
        {
            new() { Move = "e7e6", Score = 40, Depth = 16 },
            new() { Move = "c8c3", Score = 15, Depth = 16 },
            new() { Move = "g7g6", Score = 10, Depth = 16 }
        };

        var brilliant = BrilliantMoveDetector.AnnotateMoves(exchangeSacFen, moves, brilliantMode: true);

        Assert.NotNull(brilliant);
        Assert.Equal("c8c3", brilliant!.Move);
        Assert.Equal("Rxc3", brilliant.San);
        Assert.False(moves[0].IsBrilliant);
        Assert.True(moves[1].IsBrilliant);
    }

    [Fact]
    public void BrilliantDetector_IndirectSacrificeLeavingPieceNewlyEnPrise_IsFlagged()
    {
        // White's Bc4 is defended ONLY by Qe2 while Black has a Rook on c8 attacking c4.
        // Moving Qe2 -> h5 leaves Bc4 newly hanging (before: defended by Q so SEE <= 0; after: free Bishop +330).
        const string indirectFen = "2r3k1/5ppp/8/8/2B5/8/4QPPP/6K1 w - - 0 1";
        Assert.True(ChessBoard.TryParseFen(indirectFen, out var board));
        Assert.True(BrilliantMoveDetector.IsMaterialSacrifice(board, "e2h5"));

        var moves = new List<MoveInfo>
        {
            new() { Move = "e2h5", Score = 120, Depth = 16 }
        };

        var brilliant = BrilliantMoveDetector.AnnotateMoves(indirectFen, moves, brilliantMode: true);
        Assert.NotNull(brilliant);
        Assert.Equal("e2h5", brilliant!.Move);
        Assert.Equal("Qh5", brilliant.San);
    }

    [Fact]
    public void BrilliantDetector_RejectsNonSacrificesOutsideMarginLosingOrModeOff()
    {
        // 1. Normal opening moves -> no brilliant move.
        const string startFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
        var startMoves = new List<MoveInfo>
        {
            new() { Move = "e2e4", Score = 30, Depth = 16 },
            new() { Move = "d2d4", Score = 25, Depth = 16 }
        };
        Assert.Null(BrilliantMoveDetector.AnnotateMoves(startFen, startMoves, brilliantMode: true));
        Assert.Equal("e4", startMoves[0].San);
        Assert.All(startMoves, m => Assert.False(m.IsBrilliant));

        // 2. Scholar's mate Qxf7# has no legal recapture -> NOT a sacrifice.
        const string scholarsFen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5Q2/PPPP1PPP/RNB1K1NR w KQkq - 4 4";
        var mateMoves = new List<MoveInfo> { new() { Move = "f3f7", Score = 30000, Depth = 16 } };
        Assert.Null(BrilliantMoveDetector.AnnotateMoves(scholarsFen, mateMoves, brilliantMode: true));
        Assert.Equal("Qxf7#", mateMoves[0].San);

        // 3. Greek gift > 30 cp worse than PV #1 -> NOT brilliant.
        const string greekGiftFen = "r1bq1rk1/pppn1ppp/4pn2/3p4/3P4/2PBPN2/PP3PPP/RNBQK2R w KQ - 0 7";
        var tooFarMoves = new List<MoveInfo>
        {
            new() { Move = "e1g1", Score = 150, Depth = 16 },
            new() { Move = "d3h7", Score = 110, Depth = 16 } // 40 cp behind best
        };
        Assert.Null(BrilliantMoveDetector.AnnotateMoves(greekGiftFen, tooFarMoves, brilliantMode: true));

        // 4. Greek gift in a losing eval (-120 cp) -> NOT brilliant.
        var losingMoves = new List<MoveInfo>
        {
            new() { Move = "d3h7", Score = -120, Depth = 16 }
        };
        Assert.Null(BrilliantMoveDetector.AnnotateMoves(greekGiftFen, losingMoves, brilliantMode: true));

        // 5. Brilliant mode OFF -> NOT flagged even when move IS a brilliant sacrifice, SAN still computed.
        var modeOffMoves = new List<MoveInfo>
        {
            new() { Move = "d3h7", Score = 210, Depth = 16 }
        };
        Assert.Null(BrilliantMoveDetector.AnnotateMoves(greekGiftFen, modeOffMoves, brilliantMode: false));
        Assert.Equal("Bxh7+", modeOffMoves[0].San);
        Assert.False(modeOffMoves[0].IsBrilliant);
    }

    [Fact]
    public void StockfishComputeSearchParameters_BrilliantModeIncreasesMultiPvDepthAndMoveTime()
    {
        var normal = StockfishService.ComputeSearchParameters(
            baseMultiPv: 3, baseDepth: 12, baseMoveTimeMs: 600, baseTimeoutMs: 5000, brilliantMode: false);
        var brilliant = StockfishService.ComputeSearchParameters(
            baseMultiPv: 3, baseDepth: 12, baseMoveTimeMs: 600, baseTimeoutMs: 5000, brilliantMode: true);

        Assert.Equal(3, normal.MultiPv);
        Assert.Equal(12, normal.Depth);
        Assert.Equal(600, normal.MoveTimeMs);

        Assert.True(brilliant.MultiPv >= 5);
        Assert.True(brilliant.Depth > normal.Depth);
        Assert.True(brilliant.MoveTimeMs > normal.MoveTimeMs);
        Assert.True(brilliant.TimeoutMs >= normal.TimeoutMs);
    }
}
