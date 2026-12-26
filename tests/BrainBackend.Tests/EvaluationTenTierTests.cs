using BrainBackend.Models;
using BrainBackend.Services;

namespace BrainBackend.Tests;

public class EvaluationTenTierTests
{
    [Fact]
    public void ClassifyTenTier_AllTenTiers_HitExactDeterministicRules()
    {
        // 1. Book
        Assert.Equal(EvaluationService.TierBook, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(52.0, 50.0, IsBookPosition: true)));

        // 2. Brilliant (valid material sacrifice keeping/improving advantage, winDrop <= 3.0)
        Assert.Equal(EvaluationService.TierBrilliant, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(75.0, 73.0, PlayedMatchesBest: true, IsBrilliantCandidate: true)));
        // Brilliant candidate that drops > 3.0% win chance is NOT Brilliant
        Assert.NotEqual(EvaluationService.TierBrilliant, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(75.0, 70.0, IsBrilliantCandidate: true)));

        // 3. Great (sole best move with >= 150cp gap to 2nd best and winDrop <= 2.0)
        Assert.Equal(EvaluationService.TierGreat, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(70.0, 69.0, PlayedMatchesBest: true, SecondBestGapCp: 150)));
        // Gap < 150cp falls back to Best
        Assert.Equal(EvaluationService.TierBest, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(70.0, 69.0, PlayedMatchesBest: true, SecondBestGapCp: 149)));

        // 4. Best (playedMatchesBest || winDrop <= 1.0)
        Assert.Equal(EvaluationService.TierBest, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 54.0, PlayedMatchesBest: false)));
        Assert.Equal(EvaluationService.TierBest, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 52.0, PlayedMatchesBest: true)));

        // 5. Excellent (1.0 < winDrop <= 3.0)
        Assert.Equal(EvaluationService.TierExcellent, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 53.5)));
        Assert.Equal(EvaluationService.TierExcellent, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 52.0)));

        // 6. Good (3.0 < winDrop <= 7.0)
        Assert.Equal(EvaluationService.TierGood, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 51.9)));
        Assert.Equal(EvaluationService.TierGood, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 48.0)));

        // 7. Inaccuracy (7.0 < winDrop <= 12.0)
        Assert.Equal(EvaluationService.TierInaccuracy, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 47.9)));
        Assert.Equal(EvaluationService.TierInaccuracy, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 43.0)));

        // 8. Mistake (12.0 < winDrop <= 20.0)
        Assert.Equal(EvaluationService.TierMistake, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 42.9)));
        Assert.Equal(EvaluationService.TierMistake, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(55.0, 35.0)));

        // 9. Miss (opponent just dropped >= 15% AND player dropped >= 18% while best gave >= 65%)
        Assert.Equal(EvaluationService.TierMiss, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(72.0, 50.0, OpponentPrevWinDrop: 18.0)));
        Assert.Equal(EvaluationService.TierMiss, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(65.0, 47.0, OpponentPrevWinDrop: 15.0)));
        // If best move gave < 65% win chance, it is Blunder/Mistake instead of Miss
        Assert.Equal(EvaluationService.TierBlunder, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(60.0, 35.0, OpponentPrevWinDrop: 20.0)));

        // 10. Blunder (winDrop > 20.0 OR missed forced mate)
        Assert.Equal(EvaluationService.TierBlunder, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(60.0, 39.9)));
        Assert.Equal(EvaluationService.TierBlunder, EvaluationService.ClassifyTenTier(
            new TenTierClassificationInput(95.0, 82.0, MissedForcedMate: true)));
    }

    [Fact]
    public void ComputeSideAccuracyAndBadges_ComputesSeparateWhiteAndBlackMetrics()
    {
        var moves = new List<ArchivedGameMove>
        {
            new() { Ply = 1, Color = "w", MoveAccuracyPercent = 100.0, Classification = EvaluationService.TierBook, DeltaCp = 0 },
            new() { Ply = 2, Color = "b", MoveAccuracyPercent = 100.0, Classification = EvaluationService.TierBook, DeltaCp = 0 },
            new() { Ply = 3, Color = "w", MoveAccuracyPercent = 98.4, Classification = EvaluationService.TierBrilliant, DeltaCp = 10 },
            new() { Ply = 4, Color = "b", MoveAccuracyPercent = 25.0, Classification = EvaluationService.TierBlunder, DeltaCp = -450 },
            new() { Ply = 5, Color = "w", MoveAccuracyPercent = 95.6, Classification = EvaluationService.TierGreat, DeltaCp = -5 },
            new() { Ply = 6, Color = "b", MoveAccuracyPercent = 40.0, Classification = EvaluationService.TierMiss, DeltaCp = -220 },
        };

        var whiteAcc = EvaluationService.ComputeSideAccuracy(moves, "w");
        var blackAcc = EvaluationService.ComputeSideAccuracy(moves, "b");

        Assert.Equal(98.0, whiteAcc);
        Assert.Equal(55.0, blackAcc);

        var whiteBadges = EvaluationService.ComputeTenTierCounts(moves, "w");
        var blackBadges = EvaluationService.ComputeTenTierCounts(moves, "b");
        var combined = TenTierCounts.Combine(whiteBadges, blackBadges);

        Assert.Equal(1, whiteBadges.Book);
        Assert.Equal(1, whiteBadges.Brilliant);
        Assert.Equal(1, whiteBadges.Great);
        Assert.Equal(0, whiteBadges.Blunder);
        Assert.Equal(3, whiteBadges.Total);

        Assert.Equal(1, blackBadges.Book);
        Assert.Equal(1, blackBadges.Blunder);
        Assert.Equal(1, blackBadges.Miss);
        Assert.Equal(3, blackBadges.Total);

        Assert.Equal(6, combined.Total);
        Assert.Equal(2, combined.Book);
        Assert.Equal(1, combined.Brilliant);
        Assert.Equal(1, combined.Blunder);
        Assert.Equal(1, combined.Miss);

        var moments = EvaluationService.ExtractKeyMoments(moves, maxMoments: 5);
        Assert.Equal(4, moments.Count); // Brilliant, Blunder, Great, Miss
        Assert.True(moves[2].IsKeyMoment);
        Assert.True(moves[3].IsKeyMoment);
        Assert.True(moves[4].IsKeyMoment);
        Assert.True(moves[5].IsKeyMoment);
        Assert.False(moves[0].IsKeyMoment);
    }

    [Fact]
    public void EstimatePerformanceElo_IsBoundedMonotonicAndRespondsToContext()
    {
        // Bounds check across extreme values
        Assert.InRange(EvaluationService.EstimatePerformanceElo(0.0, 100, 100), 400, 3200);
        Assert.InRange(EvaluationService.EstimatePerformanceElo(100.0, 3500, 3500), 400, 3200);
        Assert.InRange(EvaluationService.EstimatePerformanceElo(double.NaN, null, null), 400, 3200);
        Assert.InRange(EvaluationService.EstimatePerformanceElo(-50.0, null, null), 400, 3200);
        Assert.InRange(EvaluationService.EstimatePerformanceElo(150.0, null, null), 400, 3200);

        // Monotonic in accuracy for same opponent/player baseline
        int prev = 0;
        foreach (var acc in new[] { 10.0, 35.0, 55.0, 70.0, 82.0, 91.0, 97.0, 100.0 })
        {
            var elo = EvaluationService.EstimatePerformanceElo(acc, 1500, 1500);
            Assert.InRange(elo, 400, 3200);
            Assert.True(elo >= prev, $"Expected ELO at {acc}% ({elo}) >= previous ({prev})");
            prev = elo;
        }

        // Higher opponent rating increases estimated performance ELO at the same accuracy
        var vsClub = EvaluationService.EstimatePerformanceElo(85.0, null, 1200);
        var vsMaster = EvaluationService.EstimatePerformanceElo(85.0, null, 2400);
        Assert.True(vsMaster > vsClub);
    }
}
