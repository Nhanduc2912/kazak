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
}
