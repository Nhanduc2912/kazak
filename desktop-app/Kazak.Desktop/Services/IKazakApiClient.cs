using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

public interface IKazakApiClient : IDisposable
{
    Uri BaseAddress { get; }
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
}
