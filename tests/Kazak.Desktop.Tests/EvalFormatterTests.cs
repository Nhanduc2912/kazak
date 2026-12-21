using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public sealed class EvalFormatterTests
{
    [Theory]
    [InlineData(145, "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1", -145)]
    [InlineData(145, "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", 145)]
    [InlineData(-80, "", -80)]
    public void ToWhitePerspective_RespectsActiveSideInFen(int score, string fen, int expected)
    {
        Assert.Equal(expected, EvalFormatter.ToWhitePerspective(score, fen));
    }

    [Theory]
    [InlineData(0, "0.00")]
    [InlineData(145, "+1.45")]
    [InlineData(-35, "-0.35")]
    [InlineData(30000, "+M")]
    [InlineData(-30000, "-M")]
    public void FormatScore_FormatsCentipawnsAndMate(int cp, string expected)
    {
        Assert.Equal(expected, EvalFormatter.FormatScore(cp));
    }

    [Fact]
    public void ComputeWhitePercent_IsSymmetricAndClamped()
    {
        Assert.Equal(50.0, EvalFormatter.ComputeWhitePercent(0), precision: 2);
        Assert.True(EvalFormatter.ComputeWhitePercent(300) > 70.0);
        Assert.True(EvalFormatter.ComputeWhitePercent(-300) < 30.0);
        Assert.Equal(96.0, EvalFormatter.ComputeWhitePercent(30000));
        Assert.Equal(4.0, EvalFormatter.ComputeWhitePercent(-30000));
    }

    [Theory]
    [InlineData("e2e4", "e2 → e4")]
    [InlineData("e7e8q", "e7 → e8=Q")]
    [InlineData("g1f3", "g1 → f3")]
    [InlineData("", "—")]
    [InlineData(null, "—")]
    public void FormatUciMove_FormatsMovesCorrectly(string? uci, string expected)
    {
        Assert.Equal(expected, EvalFormatter.FormatUciMove(uci));
    }

    [Fact]
    public void FormatHintText_CombinesUciAndSan()
    {
        Assert.Equal("g5 → f7  (Nxf7)", EvalFormatter.FormatHintText("g5f7", "Nxf7"));
        Assert.Equal("e2 → e4", EvalFormatter.FormatHintText("e2e4", null));
    }
}
