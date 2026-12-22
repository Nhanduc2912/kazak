namespace BrainBackend.Models;

/// <summary>
/// ECO opening classification matched from the current or sticky game position.
/// </summary>
public sealed class OpeningInfo
{
    /// <summary>ECO code (e.g. "C50", "B20", "D06").</summary>
    public string Eco { get; set; } = string.Empty;

    /// <summary>Standard opening name (e.g. "Italian Game").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>True if the current position is still directly inside the opening book; false when sticky out-of-book.</summary>
    public bool IsBookPosition { get; set; } = true;

    /// <summary>Ply depth at which this opening was matched.</summary>
    public int MatchedPly { get; set; }

    public OpeningInfo Clone() => new()
    {
        Eco = Eco,
        Name = Name,
        IsBookPosition = IsBookPosition,
        MatchedPly = MatchedPly
    };

    public OpeningInfo CloneOutOfBook() => new()
    {
        Eco = Eco,
        Name = Name,
        IsBookPosition = false,
        MatchedPly = MatchedPly
    };
}
