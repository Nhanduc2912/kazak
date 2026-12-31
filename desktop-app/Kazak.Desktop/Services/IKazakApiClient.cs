using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

public interface IKazakApiClient : IDisposable
{
    Uri BaseAddress { get; }
    void UpdateBaseUrl(string url) { }
    Task<BackendStatusResponse?> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<AnalysisResult?> GetLatestAnalysisAsync(CancellationToken cancellationToken = default);
    Task<KazakSettings?> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task<KazakSettings?> PutSettingsAsync(KazakSettings settings, CancellationToken cancellationToken = default);
    Task<bool> IsReachableAsync(CancellationToken cancellationToken = default);

    Task<GameReviewSummary?> GetCurrentReviewAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<GameReviewSummary?>(null);

    Task<GameReviewSummary?> GetLastReviewAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<GameReviewSummary?>(null);

    Task<GameReviewSummary?> ResetReviewAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<GameReviewSummary?>(null);

    Task<IReadOnlyList<ArchivedGameSummaryDto>> GetArchivedGamesAsync(
        int limit = 50,
        int offset = 0,
        string? platform = null,
        string? search = null,
        string? opening = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([]);

    Task<ArchivedGameDetailDto?> GetArchivedGameDetailAsync(
        string gameId,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ArchivedGameDetailDto?>(null);

    Task<BatchReviewProgressDto?> StartBatchReviewAsync(
        string gameId,
        int? targetDepth = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult<BatchReviewProgressDto?>(null);

    Task<bool> CancelBatchReviewAsync(
        string gameId,
        CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<ArchivedGameDetailDto?> ImportPgnAsync(
        PgnImportRequestDto request,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ArchivedGameDetailDto?>(null);

    Task<string?> ExportPgnAsync(
        string gameId,
        CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    Task<AnalysisResult?> AnalyzeSandboxPositionAsync(
        string fen,
        int depth = 16,
        int multiPv = 3,
        bool includeThreat = false,
        CancellationToken cancellationToken = default)
        => Task.FromResult<AnalysisResult?>(null);

    Task<bool> DeleteArchivedGameAsync(
        string gameId,
        CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<PlayerInsightsDto?> GetPlayerInsightsAsync(
        CancellationToken cancellationToken = default)
        => Task.FromResult<PlayerInsightsDto?>(null);
}
