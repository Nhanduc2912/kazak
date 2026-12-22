namespace BrainBackend.Services;

/// <summary>
/// Classifies chess moves based on centipawn delta compared to the previous position.
/// </summary>
public class EvaluationService
{
    /// <summary>
    /// Computes move classification from centipawn delta.
    /// delta = current_score - previous_score (from the user's perspective).
    /// </summary>
    public static string Classify(int delta)
    {
        return delta switch
        {
            < -300 => "Blunder",
            < -150 => "Mistake",
            < -50  => "Inaccuracy",
            < 0    => "Good",
            0      => "Best",
            _      => "Brilliant"
        };
    }

    /// <summary>
    /// Computes delta and classification between two consecutive evaluations.
    /// </summary>
    public (int delta, string classification) Evaluate(int previousScore, int currentScore)
    {
        var delta = currentScore - previousScore;
        return (delta, Classify(delta));
    }

    /// <summary>
    /// Converts a centipawn evaluation (from the active player's perspective) into a bounded
    /// winning probability percentage in (0, 100), clamping extreme/mate scores to [-1000, 1000].
    /// </summary>
    public static double ComputeWinPercent(int cp)
    {
        var clampedCp = Math.Clamp(cp, -1000, 1000);
        return 50.0 + 50.0 * (2.0 / (1.0 + Math.Exp(-0.00368208 * clampedCp)) - 1.0);
    }

    /// <summary>
    /// Computes deterministic per-move accuracy in [0, 100] from the player's win percentage
    /// before and after their move.
    /// </summary>
    public static double ComputeMoveAccuracy(double winPctBefore, double winPctAfter)
    {
        if (!double.IsFinite(winPctBefore) || !double.IsFinite(winPctAfter))
            return 0.0;

        var winDrop = Math.Max(0.0, winPctBefore - winPctAfter);
        var raw = 103.1668 * Math.Exp(-0.04354 * winDrop) - 3.1669;
        return Math.Clamp(raw, 0.0, 100.0);
    }

    /// <summary>
    /// Classifies a move for passive post-game review, distinguishing genuine Brilliant sacrifices
    /// from positive-delta search horizon noise.
    /// </summary>
    public static string ClassifyReviewMove(
        int deltaCp,
        bool previousHadBrilliant,
        bool playedTopOrNearBest)
    {
        if (previousHadBrilliant && playedTopOrNearBest && deltaCp >= -15)
            return "Brilliant";

        return deltaCp switch
        {
            >= -10  => "Best",
            >= -50  => "Good",
            >= -150 => "Inaccuracy",
            >= -300 => "Mistake",
            _       => "Blunder"
        };
    }
}
