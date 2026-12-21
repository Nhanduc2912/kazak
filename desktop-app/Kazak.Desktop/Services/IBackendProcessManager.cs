namespace Kazak.Desktop.Services;

public enum BackendProcessState
{
    Stopped,
    Starting,
    RunningOwned,
    AttachedExternal,
    Stopping
}

public interface IBackendProcessManager : IDisposable
{
    BackendProcessState State { get; }
    int? OwnedPid { get; }
    bool CanStart { get; }
    bool CanStop { get; }

    event Action<BackendProcessState>? StateChanged;
    event Action<string>? OutputReceived;

    Task<BackendProcessState> StartOrAttachAsync(CancellationToken cancellationToken = default);
    Task StopOwnedAsync(CancellationToken cancellationToken = default);
    void MarkExternalReachability(bool isReachable);
}
