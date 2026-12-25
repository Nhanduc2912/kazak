using Kazak.Desktop.Views.Controls;

namespace Kazak.Desktop.Tests;

public sealed class EvalGraphTests
{
    [Theory]
    [InlineData(0, 0.5)]
    [InlineData(500, 0.25)]
    [InlineData(-500, 0.75)]
    [InlineData(1000, 0.0)]
    [InlineData(-1000, 1.0)]
    [InlineData(2500, 0.0)]
    [InlineData(-2500, 1.0)]
    [InlineData(30000, 0.0)]
    [InlineData(-30000, 1.0)]
    public void ComputeNormalizedY_ClampsAndMapsAdvantageCorrectly(int evalCp, double expected)
    {
        var y = EvalGraphControl.ComputeNormalizedY(evalCp);
        Assert.Equal(expected, y, precision: 6);
    }

    [Fact]
    public void ComputeNormalizedY_IsStrictlyDecreasingInsideClampRange()
    {
        var yBlackWinning = EvalGraphControl.ComputeNormalizedY(-600);
        var yEqual = EvalGraphControl.ComputeNormalizedY(0);
        var yWhiteWinning = EvalGraphControl.ComputeNormalizedY(600);

        Assert.True(yWhiteWinning < yEqual);
        Assert.True(yEqual < yBlackWinning);
    }

    [Theory]
    [InlineData(0.0, 200.0, 11, 0)]
    [InlineData(-25.0, 200.0, 11, 0)]
    [InlineData(100.0, 200.0, 11, 5)]
    [InlineData(200.0, 200.0, 11, 10)]
    [InlineData(250.0, 200.0, 11, 10)]
    [InlineData(50.0, 200.0, 5, 1)]
    [InlineData(150.0, 200.0, 5, 3)]
    public void HitTestPly_MapsHorizontalPositionsAccurately(double x, double width, int count, int expectedPly)
    {
        var ply = EvalGraphControl.HitTestPly(x, width, count);
        Assert.Equal(expectedPly, ply);
    }

    [Theory]
    [InlineData(50.0, 200.0, 0)]
    [InlineData(50.0, 200.0, 1)]
    [InlineData(50.0, 0.0, 10)]
    [InlineData(50.0, -10.0, 10)]
    [InlineData(double.NaN, 200.0, 10)]
    [InlineData(double.PositiveInfinity, 200.0, 10)]
    public void HitTestPly_HandlesDegenerateInputsSafely(double x, double width, int count)
    {
        var ply = EvalGraphControl.HitTestPly(x, width, count);
        Assert.Equal(0, ply);
    }
}
