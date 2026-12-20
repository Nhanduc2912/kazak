namespace BrainBackend.Services;

public static class FenValidator
{
    private const string ValidPieces = "PNBRQKpnbrqk";

    public static bool IsValidFen(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return false;

        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 1)
            return false;

        var ranks = parts[0].Split('/');
        if (ranks.Length != 8)
            return false;

        int whiteKings = 0;
        int blackKings = 0;

        foreach (var rank in ranks)
        {
            if (string.IsNullOrEmpty(rank))
                return false;

            int squareCount = 0;
            foreach (var c in rank)
            {
                if (c is >= '1' and <= '8')
                {
                    squareCount += c - '0';
                }
                else if (ValidPieces.Contains(c))
                {
                    squareCount++;
                    if (c == 'K') whiteKings++;
                    else if (c == 'k') blackKings++;
                }
                else
                {
                    return false;
                }
            }

            if (squareCount != 8)
                return false;
        }

        if (whiteKings != 1 || blackKings != 1)
            return false;

        if (parts.Length >= 2 && parts[1] is not ("w" or "b"))
            return false;

        return true;
    }
}
