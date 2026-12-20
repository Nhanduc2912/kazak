using BrainBackend.Services;

namespace BrainBackend.Tests;

public class UciParserTests
{
    [Theory]
    [InlineData("info depth 10 multipv 1 score cp 42 pv e2e4", 42)]
    [InlineData("info depth 10 multipv 1 score cp -185 pv d7d5", -185)]
    [InlineData("info depth 10 multipv 1 score cp 0 pv c2c4", 0)]
    [InlineData("info depth 12 multipv 1 score mate 3 pv d1h5", 30000)]
    [InlineData("info depth 12 multipv 1 score mate -2 pv e1g1", -30000)]
    [InlineData("info depth 12 multipv 1 nodes 500 pv e2e4", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void ParseScore_HandlesCentipawnMateAndMalformed(string? line, int expected)
    {
        Assert.Equal(expected, UciParser.ParseScore(line));
    }

    [Theory]
    [InlineData("info depth 14 multipv 1 score cp 900 pv e7e8q d8e8", "e7e8q")]
    [InlineData("info depth 14 multipv 1 score cp 350 pv a7a8n", "a7a8n")]
    [InlineData("info depth 14 multipv 1 score cp 20 pv e2e4", "e2e4")]
    [InlineData("info depth 12 currmove e2e4 currmovenumber 1", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseFirstMove_ExtractsPromotionAndStandardMoves(string? line, string? expected)
    {
        Assert.Equal(expected, UciParser.ParseFirstMove(line));
    }

    [Theory]
    [InlineData("bestmove e2e4 ponder e7e5")]
    [InlineData("readyok")]
    [InlineData("info string NNUE evaluation using nn-1111.nnue")]
    [InlineData("info depth 12 currmove e2e4 currmovenumber 1")]
    [InlineData("info depth 12 score cp 30 pv e2e4")]
    [InlineData("info depth 12 multipv 0 score cp 30 pv e2e4")]
    [InlineData("info depth 12 multipv -1 score cp 30 pv e2e4")]
    [InlineData("info depth 12 multipv 1 score cp 30")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseInfoLine_IgnoresNonMultiPvAndMalformedLines(string? line)
    {
        var parsed = UciParser.TryParseInfoLine(line, out _, out _);

        Assert.False(parsed);
    }

    [Fact]
    public void ParseBestMoves_OrdersByMultiPvAndKeepsDeepestPerPv()
    {
        var lines = new[]
        {
            "info string debug header",
            "info depth 10 seldepth 14 multipv 3 score cp -20 nodes 1000 pv c2c4 e7e5",
            "info depth 10 seldepth 15 multipv 1 score cp 35 nodes 1200 pv e2e4 e7e5",
            "info depth 10 seldepth 14 multipv 2 score cp 25 nodes 1100 pv d2d4 d7d5",
            "info depth 12 seldepth 18 multipv 2 score cp 28 nodes 5000 pv d2d4 g8f6",
            "info depth 12 seldepth 19 multipv 1 score mate 4 nodes 5500 pv e7e8q d8e8",
            // Shallower depth arrives later — must NOT overwrite depth 12
            "info depth 8 seldepth 10 multipv 1 score cp 10 nodes 300 pv a2a3",
            "info depth 12 currmove e2e4 currmovenumber 1",
            "bestmove e7e8q ponder d8e8"
        };

        var moves = UciParser.ParseBestMoves(lines);

        Assert.Equal(3, moves.Count);

        Assert.Equal("e7e8q", moves[0].Move);
        Assert.Equal(30000, moves[0].Score);
        Assert.Equal(12, moves[0].Depth);

        Assert.Equal("d2d4", moves[1].Move);
        Assert.Equal(28, moves[1].Score);
        Assert.Equal(12, moves[1].Depth);

        Assert.Equal("c2c4", moves[2].Move);
        Assert.Equal(-20, moves[2].Score);
        Assert.Equal(10, moves[2].Depth);
    }

    [Theory]
    [InlineData(12, 600, "go depth 12 movetime 600")]
    [InlineData(16, 1200, "go depth 16 movetime 1200")]
    [InlineData(14, 0, "go depth 14")]
    [InlineData(14, -1, "go depth 14")]
    [InlineData(0, 750, "go movetime 750")]
    [InlineData(-5, 750, "go movetime 750")]
    [InlineData(0, 0, "go depth 12")]
    [InlineData(-1, -100, "go depth 12")]
    public void BuildGoCommand_CoversAllCombinations(int depth, int moveTimeMs, string expected)
    {
        Assert.Equal(expected, UciParser.BuildGoCommand(depth, moveTimeMs));
        Assert.Equal(expected, StockfishService.BuildGoCommand(depth, moveTimeMs));
    }
}
