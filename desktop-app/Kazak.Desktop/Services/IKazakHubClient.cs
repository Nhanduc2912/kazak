using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

/// <summary>
/// Real-time SignalR push client connected to BrainBackend's /chessHub endpoint.
/// Fails gracefully when backend is offline so the UI can fall back to REST polling seamlessly.
/// </summary>
public interface IKazakHubClient : IAsyncDisposable, IDisposable
{
    bool IsConnected { get; }
    string? CurrentHubUrl { get; }

    event Action<AnalysisResult>? AnalysisReceived;
    event Action<KazakSettings>? SettingsReceived;
    event Action<GameReviewSummary>? ReviewSummaryReceived;
    event Action<BatchReviewProgressDto>? BatchReviewProgressReceived;
    event Action<ArchivedGameSummaryDto>? ArchivedGameUpdated;
    event Action<bool>? ConnectionStateChanged;

    Task StartAsync(string backendBaseUrl, CancellationToken ct = default);
    Task StopAsync();
    Task ReconnectAsync(string newBackendBaseUrl, CancellationToken ct = default);
}
