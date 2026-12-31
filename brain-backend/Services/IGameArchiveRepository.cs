using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Thread-safe local SQLite repository for archived chess games and per-ply deep review data.
/// </summary>
public interface IGameArchiveRepository : IDisposable
{
    /// <summary>Resolved filesystem path to the SQLite database file.</summary>
    string DatabasePath { get; }

    /// <summary>
    /// Searches archived games ordered newest-first, supporting optional text query,
    /// platform filter, and opening (ECO or name) filter.
    /// </summary>
    Task<IReadOnlyList<ArchivedGameSummary>> SearchGamesAsync(
        string? query = null,
        string? platform = null,
        string? opening = null,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>
    /// Loads the full archived game record including all plies, per-side 10-tier counts,
    /// key moments, and PGN. Returns null if not found.
    /// </summary>
    Task<ArchivedGameDetail?> GetGameDetailAsync(string gameId, CancellationToken ct = default);

    /// <summary>
    /// Finds an archived game by platform and external game ID (if any).
    /// </summary>
    Task<ArchivedGameDetail?> FindByExternalIdAsync(string platform, string externalGameId, CancellationToken ct = default);

    /// <summary>
    /// Inserts or updates a game and atomically replaces its move rows inside a transaction.
    /// </summary>
    Task SaveOrUpdateGameAsync(ArchivedGameDetail game, CancellationToken ct = default);

    /// <summary>
    /// Permanently deletes an archived game and all its moves. Returns true if a row was deleted.
    /// </summary>
    Task<bool> DeleteGameAsync(string gameId, CancellationToken ct = default);

    /// <summary>
    /// Aggregates player performance insights across all archived games in SQLite.
    /// </summary>
    Task<PlayerInsightsDto> GetPlayerInsightsAsync(CancellationToken ct = default);
}
