using BrainBackend.Services;

namespace BrainBackend.Tests;

public class EvaluationServiceTests
{
    private readonly EvaluationService _sut = new();

    [Theory]
    [InlineData(-1000, "Blunder")]
    [InlineData(-301, "Blunder")]
    [InlineData(-300, "Mistake")]
    [InlineData(-200, "Mistake")]
    [InlineData(-151, "Mistake")]
    [InlineData(-150, "Inaccuracy")]
    [InlineData(-100, "Inaccuracy")]
    [InlineData(-51, "Inaccuracy")]
    [InlineData(-50, "Good")]
    [InlineData(-25, "Good")]
    [InlineData(-1, "Good")]
    [InlineData(0, "Best")]
    [InlineData(1, "Brilliant")]
    [InlineData(250, "Brilliant")]
    public void Classify_AllBandsAndExactBoundaries_ReturnsExpectedLabel(int delta, string expected)
    {
        var actual = EvaluationService.Classify(delta);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(200, -101, -301, "Blunder")]
    [InlineData(200, -100, -300, "Mistake")]
    [InlineData(100, -51, -151, "Mistake")]
    [InlineData(100, -50, -150, "Inaccuracy")]
    [InlineData(50, -1, -51, "Inaccuracy")]
    [InlineData(50, 0, -50, "Good")]
    [InlineData(10, 9, -1, "Good")]
    [InlineData(42, 42, 0, "Best")]
    [InlineData(42, 43, 1, "Brilliant")]
    public void Evaluate_ComputesDeltaAndClassification(
        int previousScore,
        int currentScore,
        int expectedDelta,
        string expectedClassification)
    {
        var (delta, classification) = _sut.Evaluate(previousScore, currentScore);

        Assert.Equal(expectedDelta, delta);
        Assert.Equal(expectedClassification, classification);
    }

    [Fact]
    public void ComputeWinPercent_ZeroIsFifty_AndSymmetricAcrossSign()
    {
        Assert.Equal(50.0, EvaluationService.ComputeWinPercent(0), precision: 6);

        foreach (var cp in new[] { 25, 100, 250, 500, 1000 })
        {
            var pos = EvaluationService.ComputeWinPercent(cp);
            var neg = EvaluationService.ComputeWinPercent(-cp);
            Assert.True(pos > 50.0 && pos < 100.0);
            Assert.True(neg > 0.0 && neg < 50.0);
            Assert.Equal(100.0, pos + neg, precision: 6);
        }
    }

    [Fact]
    public void ComputeWinPercent_IsMonotonicAndClampsMateScoresSafely()
    {
        int[] samples = [-1000, -600, -300, -100, 0, 100, 300, 600, 1000];
        double prev = double.NegativeInfinity;
        foreach (var cp in samples)
        {
            var winPct = EvaluationService.ComputeWinPercent(cp);
            Assert.True(double.IsFinite(winPct));
            Assert.True(winPct > prev, $"Expected win% at {cp} ({winPct}) > previous ({prev})");
            prev = winPct;
        }

        var atPlus1000 = EvaluationService.ComputeWinPercent(1000);
        var atMinus1000 = EvaluationService.ComputeWinPercent(-1000);

        Assert.Equal(atPlus1000, EvaluationService.ComputeWinPercent(30000), precision: 9);
        Assert.Equal(atPlus1000, EvaluationService.ComputeWinPercent(int.MaxValue), precision: 9);
        Assert.Equal(atMinus1000, EvaluationService.ComputeWinPercent(-30000), precision: 9);
        Assert.Equal(atMinus1000, EvaluationService.ComputeWinPercent(int.MinValue), precision: 9);
    }

    [Fact]
    public void ComputeMoveAccuracy_ZeroLossNearHundred_AndDropsMonotonicallyToZero()
    {
        var zeroLoss = EvaluationService.ComputeMoveAccuracy(50.0, 50.0);
        Assert.InRange(zeroLoss, 99.9, 100.0);

        var gain = EvaluationService.ComputeMoveAccuracy(50.0, 75.0);
        Assert.InRange(gain, 99.9, 100.0);

        double prev = 100.0;
        foreach (var drop in new[] { 0.0, 2.0, 5.0, 10.0, 20.0, 40.0, 70.0, 100.0 })
        {
            var acc = EvaluationService.ComputeMoveAccuracy(100.0, 100.0 - drop);
            Assert.True(double.IsFinite(acc));
            Assert.InRange(acc, 0.0, 100.0);
            Assert.True(acc <= prev, $"Expected accuracy at drop {drop} ({acc}) <= previous ({prev})");
            prev = acc;
        }

        Assert.Equal(0.0, EvaluationService.ComputeMoveAccuracy(100.0, 0.0), precision: 6);

        // Mate swing (+30000 -> -30000) never produces NaN/Infinity
        var mateBefore = EvaluationService.ComputeWinPercent(30000);
        var mateAfter = EvaluationService.ComputeWinPercent(-30000);
        var mateAcc = EvaluationService.ComputeMoveAccuracy(mateBefore, mateAfter);
        Assert.True(double.IsFinite(mateAcc));
        Assert.InRange(mateAcc, 0.0, 100.0);

        // Non-finite inputs safely return 0
        Assert.Equal(0.0, EvaluationService.ComputeMoveAccuracy(double.NaN, 50.0));
        Assert.Equal(0.0, EvaluationService.ComputeMoveAccuracy(50.0, double.PositiveInfinity));
    }

    [Theory]
    // Genuine brilliant vs horizon noise
    [InlineData(25, true, true, "Brilliant")]
    [InlineData(0, true, true, "Brilliant")]
    [InlineData(-15, true, true, "Brilliant")]
    [InlineData(-16, true, true, "Good")]
    [InlineData(0, true, false, "Best")]
    [InlineData(120, false, true, "Best")]
    [InlineData(1, false, true, "Best")]
    // Standard review bands & exact boundaries
    [InlineData(0, false, true, "Best")]
    [InlineData(-10, false, true, "Best")]
    [InlineData(-11, false, true, "Good")]
    [InlineData(-50, false, true, "Good")]
    [InlineData(-51, false, true, "Inaccuracy")]
    [InlineData(-150, false, true, "Inaccuracy")]
    [InlineData(-151, false, true, "Mistake")]
    [InlineData(-300, false, true, "Mistake")]
    [InlineData(-301, false, true, "Blunder")]
    [InlineData(-1000, false, true, "Blunder")]
    public void ClassifyReviewMove_DistinguishesGenuineBrilliantAndAllBands(
        int deltaCp,
        bool previousHadBrilliant,
        bool playedTopOrNearBest,
        string expected)
    {
        var actual = EvaluationService.ClassifyReviewMove(deltaCp, previousHadBrilliant, playedTopOrNearBest);

        Assert.Equal(expected, actual);
    }
}
