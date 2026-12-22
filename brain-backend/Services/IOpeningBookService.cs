using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Embedded ECO opening book lookup service matched by position-only FEN key ("&lt;placement&gt; &lt;w|b&gt;").
/// </summary>
public interface IOpeningBookService
{
    /// <summary>Number of unique indexed positions loaded in memory.</summary>
    int EntryCount { get; }

    /// <summary>
    /// Looks up the opening matching <paramref name="fen"/> using piece placement and active color.
    /// Returns null if the position is not in the opening book.
    /// </summary>
    OpeningInfo? LookupByFen(string? fen);

    /// <summary>
    /// Normalizes a FEN string to its position-only lookup key ("&lt;placement&gt; &lt;w|b&gt;"),
    /// ignoring castling rights, en passant square, and move clocks.
    /// Returns null if the FEN is null, empty, or malformed.
    /// </summary>
    string? NormalizePositionKey(string? fen);
}
