using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Deterministic input parameters for Chess.com-style 10-tier move classification.
/// </summary>
public readonly record struct TenTierClassificationInput(
    double WinPercentBefore,
    double WinPercentAfter,
    bool IsBookPosition = false,
    bool PlayedMatchesBest = false,
    bool IsBrilliantCandidate = false,
    int SecondBestGapCp = 0,
    double OpponentPrevWinDrop = 0.0,
    bool MissedForcedMate = false);

/// <summary>
/// Classifies chess moves based on centipawn delta and win-percentage transitions,
/// plus computes per-side Accuracy %, Estimated Performance ELO, and 10-tier Game Summary Badges.
/// </summary>
public class EvaluationService
{
    public const string TierBrilliant = "Brilliant";
    public const string TierGreat = "Great";
    public const string TierBest = "Best";
    public const string TierExcellent = "Excellent";
    public const string TierGood = "Good";
    public const string TierBook = "Book";
    public const string TierInaccuracy = "Inaccuracy";
    public const string TierMistake = "Mistake";
    public const string TierMiss = "Miss";
    public const string TierBlunder = "Blunder";

    public const int MinEstimatedElo = 400;
    public const int MaxEstimatedElo = 3200;
    public const int DefaultBaselineElo = 1200;
    public const int MaxCplPerMove = 1000;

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

    /// <summary>
    /// Pure deterministic 10-tier Chess.com-style move classifier.
    /// Tiers: Brilliant, Great, Best, Excellent, Good, Book, Inaccuracy, Mistake, Miss, Blunder.
    /// </summary>
    public static string ClassifyTenTier(TenTierClassificationInput input)
    {
        if (input.IsBookPosition)
            return TierBook;

        var winBefore = double.IsFinite(input.WinPercentBefore)
            ? Math.Clamp(input.WinPercentBefore, 0.0, 100.0)
            : 50.0;
        var winAfter = double.IsFinite(input.WinPercentAfter)
            ? Math.Clamp(input.WinPercentAfter, 0.0, 100.0)
            : 50.0;
        var winDrop = Math.Max(0.0, winBefore - winAfter);
        var oppDrop = double.IsFinite(input.OpponentPrevWinDrop)
            ? Math.Max(0.0, input.OpponentPrevWinDrop)
            : 0.0;

        if (input.IsBrilliantCandidate && winDrop <= 3.0)
            return TierBrilliant;

        if (input.PlayedMatchesBest && input.SecondBestGapCp >= 150 && winDrop <= 2.0)
            return TierGreat;

        if (input.PlayedMatchesBest || winDrop <= 1.0)
            return TierBest;

        if (winDrop <= 3.0)
            return TierExcellent;

        if (winDrop <= 7.0)
            return TierGood;

        if (winDrop <= 12.0)
            return TierInaccuracy;

        if (oppDrop >= 15.0 && winDrop >= 18.0 && winBefore >= 65.0)
            return TierMiss;

        if (input.MissedForcedMate || winDrop > 20.0)
            return TierBlunder;

        return TierMistake;
    }

    /// <summary>
    /// Computes average move accuracy (0.0–100.0, rounded to 1 decimal place) for a specific side ("w" or "b").
    /// </summary>
    public static double ComputeSideAccuracy(IEnumerable<ArchivedGameMove> moves, string color)
    {
        if (moves == null || string.IsNullOrWhiteSpace(color))
            return 0.0;

        var targetColor = color.Trim().ToLowerInvariant();
        double sum = 0.0;
        int count = 0;

        foreach (var move in moves)
        {
            if (!string.Equals(move.Color, targetColor, StringComparison.OrdinalIgnoreCase))
                continue;

            var acc = double.IsFinite(move.MoveAccuracyPercent)
                ? Math.Clamp(move.MoveAccuracyPercent, 0.0, 100.0)
                : 0.0;
            sum += acc;
            count++;
        }

        if (count == 0)
            return 0.0;

        return Math.Round(sum / count, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Computes average centipawn loss (capped at 1000 cp per move, rounded to 1 decimal place),
    /// optionally scoped to one side ("w" or "b").
    /// </summary>
    public static double ComputeAverageCentipawnLoss(IEnumerable<ArchivedGameMove> moves, string? color = null)
    {
        if (moves == null)
            return 0.0;

        var filterColor = string.IsNullOrWhiteSpace(color) ? null : color.Trim().ToLowerInvariant();
        double sum = 0.0;
        int count = 0;

        foreach (var move in moves)
        {
            if (filterColor != null && !string.Equals(move.Color, filterColor, StringComparison.OrdinalIgnoreCase))
                continue;

            var loss = Math.Max(0L, -(long)move.DeltaCp);
            sum += Math.Min(MaxCplPerMove, loss);
            count++;
        }

        if (count == 0)
            return 0.0;

        return Math.Round(sum / count, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Tallies 10-tier counts (serving as both the 2-column tally and Game Summary Badges),
    /// optionally scoped to one side ("w" or "b").
    /// </summary>
    public static TenTierCounts ComputeTenTierCounts(IEnumerable<ArchivedGameMove> moves, string? color = null)
    {
        var counts = new TenTierCounts();
        if (moves == null)
            return counts;

        var filterColor = string.IsNullOrWhiteSpace(color) ? null : color.Trim().ToLowerInvariant();
        foreach (var move in moves)
        {
            if (filterColor != null && !string.Equals(move.Color, filterColor, StringComparison.OrdinalIgnoreCase))
                continue;

            counts.Increment(move.Classification);
        }

        return counts;
    }

    /// <summary>
    /// Deterministically estimates single-game performance ELO in [400, 3200]
    /// from the side's Accuracy % and available player/opponent baseline ELO.
    /// Monotonically non-decreasing in accuracyPercent and opponent/baseline rating.
    /// </summary>
    public static int EstimatePerformanceElo(
        double accuracyPercent,
        int? playerRating = null,
        int? opponentRating = null)
    {
        var acc = double.IsFinite(accuracyPercent)
            ? Math.Clamp(accuracyPercent, 0.0, 100.0)
            : 0.0;

        // Pure accuracy curve spanning 400 (0%) -> ~1700 (68%) -> ~2400 (85%) -> 3100 (100%).
        var accuracyElo = 400.0 + 2700.0 * Math.Pow(acc / 100.0, 1.85);

        bool hasPlayer = playerRating is >= 100 and <= 3500;
        bool hasOpponent = opponentRating is >= 100 and <= 3500;

        double raw;
        if (hasPlayer || hasOpponent)
        {
            double baseline = (hasPlayer, hasOpponent) switch
            {
                (true, true) => (playerRating!.Value + opponentRating!.Value) / 2.0,
                (false, true) => opponentRating!.Value,
                (true, false) => playerRating!.Value,
                _ => DefaultBaselineElo
            };

            // Blend 65% game accuracy performance + 35% match rating context.
            raw = 0.65 * accuracyElo + 0.35 * baseline;
        }
        else
        {
            // Unrated game: blend lightly toward default club baseline.
            raw = 0.85 * accuracyElo + 0.15 * DefaultBaselineElo;
        }

        var rounded = (int)Math.Round(raw, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, MinEstimatedElo, MaxEstimatedElo);
    }

    /// <summary>
    /// Selects top turning points (Blunder, Miss, Brilliant, Great, Mistake) from a reviewed game
    /// and marks <see cref="ArchivedGameMove.IsKeyMoment"/> accordingly.
    /// </summary>
    public static List<ReviewKeyMoment> ExtractKeyMoments(IList<ArchivedGameMove> moves, int maxMoments = 8)
    {
        if (moves == null || moves.Count == 0 || maxMoments <= 0)
            return [];

        foreach (var m in moves)
            m.IsKeyMoment = false;

        var selected = moves
            .Where(m => GetTenTierKeyMomentPriority(m.Classification) > 0)
            .OrderByDescending(m => GetTenTierKeyMomentPriority(m.Classification))
            .ThenByDescending(m => Math.Abs((long)m.DeltaCp))
            .ThenBy(m => m.Ply)
            .Take(maxMoments)
            .OrderBy(m => m.Ply)
            .ToList();

        var moments = new List<ReviewKeyMoment>(selected.Count);
        foreach (var m in selected)
        {
            m.IsKeyMoment = true;
            moments.Add(new ReviewKeyMoment
            {
                MoveIndex = m.Ply,
                Fen = m.FenAfter,
                EvalAfterCp = m.EvalAfterCp,
                DeltaCp = m.DeltaCp,
                Classification = m.Classification,
                SuggestedMove = m.BestMoveUci,
                SuggestedSan = m.BestMoveSan
            });
        }

        return moments;
    }

    private static int GetTenTierKeyMomentPriority(string? classification) => classification switch
    {
        TierBlunder => 5,
        TierMiss => 4,
        TierBrilliant => 3,
        TierGreat => 2,
        TierMistake => 1,
        _ => 0
    };

    /// <summary>
    /// Computes Win / Draw / Loss probabilities (1 decimal place, summing to 100.0)
    /// from White-perspective centipawn evaluation and board material/ply phase.
    /// Forced mate (&gt;= 20000 -&gt; 100/0/0, &lt;= -20000 -&gt; 0/0/100).
    /// </summary>
    public static WdlInfo ComputeWdl(int evalWhiteCp, string? fen = null)
    {
        if (evalWhiteCp >= 20000)
        {
            return new WdlInfo
            {
                WhiteWinPercent = 100.0,
                DrawPercent = 0.0,
                BlackWinPercent = 0.0
            };
        }

        if (evalWhiteCp <= -20000)
        {
            return new WdlInfo
            {
                WhiteWinPercent = 0.0,
                DrawPercent = 0.0,
                BlackWinPercent = 100.0
            };
        }

        int totalMaterialPoints = 78;
        int fullMove = 1;
        if (!string.IsNullOrWhiteSpace(fen))
        {
            var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && TryCountPieces(parts[0], out var counts))
            {
                totalMaterialPoints =
                    9 * (counts.WhiteQ + counts.BlackQ) +
                    5 * (counts.WhiteR + counts.BlackR) +
                    3 * (counts.WhiteB + counts.BlackB) +
                    3 * (counts.WhiteN + counts.BlackN) +
                    (counts.WhiteP + counts.BlackP);

                if (totalMaterialPoints == 0)
                {
                    return new WdlInfo
                    {
                        WhiteWinPercent = 0.0,
                        DrawPercent = 100.0,
                        BlackWinPercent = 0.0
                    };
                }
            }

            if (parts.Length >= 6 && int.TryParse(parts[5], out var parsedFullMove) && parsedFullMove > 0)
            {
                fullMove = parsedFullMove;
            }
        }

        var materialRatio = Math.Clamp(totalMaterialPoints / 78.0, 0.0, 1.0);
        var plyRatio = Math.Clamp((fullMove - 1) / 50.0, 0.0, 1.0);
        var drawPeak = Math.Clamp(0.50 - 0.16 * materialRatio + 0.02 * plyRatio * (1.0 - materialRatio), 0.30, 0.50);

        var clampedCp = Math.Clamp(evalWhiteCp, -2500, 2500);
        var expectedWhite = 1.0 / (1.0 + Math.Exp(-0.00368208 * clampedCp));
        var expectedBlack = 1.0 - expectedWhite;
        var balanceFactor = Math.Clamp(4.0 * expectedWhite * expectedBlack, 0.0, 1.0);

        var drawProb = drawPeak * Math.Pow(balanceFactor, 1.2);
        var whiteProb = Math.Clamp(expectedWhite - 0.5 * drawProb, 0.0, 1.0);
        var blackProb = Math.Clamp(expectedBlack - 0.5 * drawProb, 0.0, 1.0);

        var whitePct = Math.Round(whiteProb * 100.0, 1, MidpointRounding.AwayFromZero);
        var blackPct = Math.Round(blackProb * 100.0, 1, MidpointRounding.AwayFromZero);
        if (evalWhiteCp == 0)
        {
            blackPct = whitePct;
        }

        if (whitePct + blackPct > 100.0)
        {
            if (whitePct >= blackPct)
                whitePct = Math.Max(0.0, Math.Round(100.0 - blackPct, 1, MidpointRounding.AwayFromZero));
            else
                blackPct = Math.Max(0.0, Math.Round(100.0 - whitePct, 1, MidpointRounding.AwayFromZero));
        }

        var drawPct = Math.Max(0.0, Math.Round(100.0 - whitePct - blackPct, 1, MidpointRounding.AwayFromZero));

        return new WdlInfo
        {
            WhiteWinPercent = whitePct,
            DrawPercent = drawPct,
            BlackWinPercent = blackPct
        };
    }

    /// <summary>
    /// Computes material balance points and captured pieces from a FEN string against standard starting counts,
    /// ordering Q-&gt;R-&gt;B-&gt;N-&gt;P (lowercase for pieces captured by White, uppercase for pieces captured by Black)
    /// and clamping promotions so captured counts are never negative.
    /// </summary>
    public static MaterialBalanceInfo ComputeMaterialBalance(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return new MaterialBalanceInfo();

        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !TryCountPieces(parts[0], out var c))
            return new MaterialBalanceInfo();

        int whitePoints = 9 * c.WhiteQ + 5 * c.WhiteR + 3 * c.WhiteB + 3 * c.WhiteN + c.WhiteP;
        int blackPoints = 9 * c.BlackQ + 5 * c.BlackR + 3 * c.BlackB + 3 * c.BlackN + c.BlackP;

        int extraWhitePromos =
            Math.Max(0, c.WhiteQ - 1) +
            Math.Max(0, c.WhiteR - 2) +
            Math.Max(0, c.WhiteB - 2) +
            Math.Max(0, c.WhiteN - 2);

        int extraBlackPromos =
            Math.Max(0, c.BlackQ - 1) +
            Math.Max(0, c.BlackR - 2) +
            Math.Max(0, c.BlackB - 2) +
            Math.Max(0, c.BlackN - 2);

        var capturedByWhite = new List<string>(15);
        AppendRepeated(capturedByWhite, "q", Math.Max(0, 1 - c.BlackQ));
        AppendRepeated(capturedByWhite, "r", Math.Max(0, 2 - c.BlackR));
        AppendRepeated(capturedByWhite, "b", Math.Max(0, 2 - c.BlackB));
        AppendRepeated(capturedByWhite, "n", Math.Max(0, 2 - c.BlackN));
        AppendRepeated(capturedByWhite, "p", Math.Max(0, 8 - c.BlackP - extraBlackPromos));

        var capturedByBlack = new List<string>(15);
        AppendRepeated(capturedByBlack, "Q", Math.Max(0, 1 - c.WhiteQ));
        AppendRepeated(capturedByBlack, "R", Math.Max(0, 2 - c.WhiteR));
        AppendRepeated(capturedByBlack, "B", Math.Max(0, 2 - c.WhiteB));
        AppendRepeated(capturedByBlack, "N", Math.Max(0, 2 - c.WhiteN));
        AppendRepeated(capturedByBlack, "P", Math.Max(0, 8 - c.WhiteP - extraWhitePromos));

        return new MaterialBalanceInfo
        {
            WhitePoints = whitePoints,
            BlackPoints = blackPoints,
            NetWhiteAdvantage = whitePoints - blackPoints,
            CapturedByWhite = capturedByWhite,
            CapturedByBlack = capturedByBlack
        };
    }

    private static void AppendRepeated(List<string> list, string piece, int count)
    {
        for (int i = 0; i < count; i++)
            list.Add(piece);
    }

    private readonly record struct BoardPieceCounts(
        int WhiteQ, int WhiteR, int WhiteB, int WhiteN, int WhiteP, int WhiteK,
        int BlackQ, int BlackR, int BlackB, int BlackN, int BlackP, int BlackK);

    private static bool TryCountPieces(string placement, out BoardPieceCounts counts)
    {
        counts = default;
        if (string.IsNullOrWhiteSpace(placement))
            return false;

        int wQ = 0, wR = 0, wB = 0, wN = 0, wP = 0, wK = 0;
        int bQ = 0, bR = 0, bB = 0, bN = 0, bP = 0, bK = 0;

        foreach (char ch in placement)
        {
            switch (ch)
            {
                case 'Q': wQ++; break;
                case 'R': wR++; break;
                case 'B': wB++; break;
                case 'N': wN++; break;
                case 'P': wP++; break;
                case 'K': wK++; break;
                case 'q': bQ++; break;
                case 'r': bR++; break;
                case 'b': bB++; break;
                case 'n': bN++; break;
                case 'p': bP++; break;
                case 'k': bK++; break;
                case '/' or >= '1' and <= '8':
                    break;
                default:
                    return false;
            }
        }

        if (wK == 0 && bK == 0)
            return false;

        counts = new BoardPieceCounts(wQ, wR, wB, wN, wP, wK, bQ, bR, bB, bN, bP, bK);
        return true;
    }
}
