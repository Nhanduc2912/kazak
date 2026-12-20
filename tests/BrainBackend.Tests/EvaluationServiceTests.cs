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
}
