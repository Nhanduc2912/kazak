using System.Globalization;

namespace Kazak.Desktop.Services;

public static class EvalFormatter
{
    public const int MateThreshold = 29000;

    /// <summary>
    /// Converts a centipawn evaluation from the active side's perspective to White's perspective
    /// using the active color token in the FEN (defaults to White if FEN is absent/invalid).
    /// </summary>
    public static int ToWhitePerspective(int activeSideScore, string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return activeSideScore;

        var parts = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[1].Equals("b", StringComparison.OrdinalIgnoreCase))
            return -activeSideScore;

        return activeSideScore;
    }

    /// <summary>
    /// Formats a centipawn score into standard display text (+1.45, -0.30, +M, -M).
    /// </summary>
    public static string FormatScore(int centipawns)
    {
        if (centipawns >= MateThreshold)
            return "+M";
        if (centipawns <= -MateThreshold)
            return "-M";

        var pawns = centipawns / 100.0;
        if (Math.Abs(pawns) < 0.005)
            return "0.00";

        return pawns > 0
            ? "+" + pawns.ToString("0.00", CultureInfo.InvariantCulture)
            : pawns.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Maps a White-perspective centipawn evaluation to a White bar percentage in [4, 96].
    /// </summary>
    public static double ComputeWhitePercent(int whiteCentipawns)
    {
        if (whiteCentipawns >= MateThreshold)
            return 96.0;
        if (whiteCentipawns <= -MateThreshold)
            return 4.0;

        var clamped = Math.Clamp(whiteCentipawns, -1200, 1200);
        var winProb = 100.0 / (1.0 + Math.Exp(-0.0038 * clamped));
        return Math.Clamp(winProb, 5.0, 95.0);
    }

    /// <summary>
    /// Formats a UCI move string (e.g., "e2e4", "e7e8q") into a readable arrow string ("e2 → e4", "e7 → e8=Q").
    /// </summary>
    public static string FormatUciMove(string? uci)
    {
        if (string.IsNullOrWhiteSpace(uci))
            return "—";

        var trimmed = uci.Trim();
        if (trimmed.Length < 4)
            return trimmed;

        var from = trimmed[..2];
        var to = trimmed[2..4];
        if (trimmed.Length >= 5)
        {
            var promo = char.ToUpperInvariant(trimmed[4]);
            return $"{from} → {to}={promo}";
        }

        return $"{from} → {to}";
    }

    /// <summary>
    /// Formats a move for compact hint display, combining UCI arrow with optional SAN.
    /// </summary>
    public static string FormatHintText(string? uci, string? san)
    {
        var formattedUci = FormatUciMove(uci);
        if (string.IsNullOrWhiteSpace(san))
            return formattedUci;

        return $"{formattedUci}  ({san.Trim()})";
    }
}
