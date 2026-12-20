using BrainBackend.Models;

namespace BrainBackend.Services;

public static class UciParser
{
    public static int ParseInt(string? line, string token)
    {
        if (string.IsNullOrWhiteSpace(line) || string.IsNullOrWhiteSpace(token))
            return 0;

        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length - 1; i++)
        {
            if (tokens[i].Equals(token, StringComparison.Ordinal) &&
                int.TryParse(tokens[i + 1], out var val))
            {
                return val;
            }
        }

        return 0;
    }

    public static int ParseScore(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return 0;

        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length - 2; i++)
        {
            if (!tokens[i].Equals("score", StringComparison.Ordinal))
                continue;

            if (tokens[i + 1].Equals("cp", StringComparison.Ordinal) &&
                int.TryParse(tokens[i + 2], out var cp))
            {
                return cp;
            }

            if (tokens[i + 1].Equals("mate", StringComparison.Ordinal) &&
                int.TryParse(tokens[i + 2], out var mate))
            {
                return mate > 0 ? 30000 : -30000;
            }
        }

        return 0;
    }

    public static string? ParseFirstMove(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;

        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length - 1; i++)
        {
            if (tokens[i].Equals("pv", StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(tokens[i + 1]))
            {
                return tokens[i + 1];
            }
        }

        return null;
    }

    public static bool TryParseInfoLine(string? line, out int multiPvIndex, out MoveInfo moveInfo)
    {
        multiPvIndex = 0;
        moveInfo = new MoveInfo();

        if (string.IsNullOrWhiteSpace(line))
            return false;

        var trimmed = line.TrimStart();
        if (!trimmed.StartsWith("info ", StringComparison.Ordinal))
            return false;

        multiPvIndex = ParseInt(trimmed, "multipv");
        if (multiPvIndex <= 0)
            return false;

        var move = ParseFirstMove(trimmed);
        if (string.IsNullOrWhiteSpace(move))
            return false;

        var depth = ParseInt(trimmed, "depth");
        var score = ParseScore(trimmed);

        moveInfo = new MoveInfo
        {
            Move = move,
            Score = score,
            Depth = depth
        };

        return true;
    }

    public static List<MoveInfo> ParseBestMoves(IEnumerable<string> uciLines)
    {
        var results = new Dictionary<int, MoveInfo>();

        foreach (var line in uciLines)
        {
            if (!TryParseInfoLine(line, out var pvIndex, out var moveInfo))
                continue;

            if (!results.TryGetValue(pvIndex, out var existing) || moveInfo.Depth >= existing.Depth)
            {
                results[pvIndex] = moveInfo;
            }
        }

        return results
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .ToList();
    }

    public static string BuildGoCommand(int depth, int moveTimeMs)
    {
        if (depth > 0 && moveTimeMs > 0)
            return $"go depth {depth} movetime {moveTimeMs}";
        if (depth > 0)
            return $"go depth {depth}";
        if (moveTimeMs > 0)
            return $"go movetime {moveTimeMs}";
        return "go depth 12";
    }
}
