using Kazak.Desktop.Models;
using Microsoft.AspNetCore.SignalR.Client;

namespace Kazak.Desktop.Services;

/// <summary>
/// Testable abstraction around <see cref="HubConnection"/> so unit tests can deterministically
/// verify SignalR event wiring, reconnect URL switching, and state transitions without network I/O.
/// </summary>
internal interface IHubConnectionAdapter : IAsyncDisposable
{
    event Func<Exception?, Task>? Closed;
    event Func<Exception?, Task>? Reconnecting;
    event Func<string?, Task>? Reconnected;

    IDisposable On<T>(string methodName, Action<T> handler);
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}

internal sealed class SignalRHubConnectionAdapter : IHubConnectionAdapter
{
    private readonly HubConnection _connection;

    public SignalRHubConnectionAdapter(HubConnection connection)
    {
        _connection = connection;
    }

    public event Func<Exception?, Task>? Closed
    {
        add => _connection.Closed += value;
        remove => _connection.Closed -= value;
    }

    public event Func<Exception?, Task>? Reconnecting
    {
        add => _connection.Reconnecting += value;
        remove => _connection.Reconnecting -= value;
    }

    public event Func<string?, Task>? Reconnected
    {
        add => _connection.Reconnected += value;
        remove => _connection.Reconnected -= value;
    }

    public IDisposable On<T>(string methodName, Action<T> handler) =>
        _connection.On(methodName, handler);

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        _connection.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken = default) =>
        _connection.StopAsync(cancellationToken);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}

/// <summary>
/// SignalR push client for BrainBackend's <c>/chessHub</c> endpoint.
/// Supports automatic reconnect, dynamic backend URL/port switching, and graceful offline startup.
/// </summary>
public sealed class KazakHubClient : IKazakHubClient
{
    public const string HubPath = "/chessHub";
    public const string MethodReceiveAnalysis = "ReceiveAnalysis";
    public const string MethodReceiveSettings = "ReceiveSettings";
    public const string MethodReceiveReviewSummary = "ReceiveReviewSummary";
    public const string MethodReceiveBatchReviewProgress = "ReceiveBatchReviewProgress";
    public const string MethodReceiveArchivedGameUpdate = "ReceiveArchivedGameUpdate";

    private static readonly TimeSpan[] ReconnectDelays =
    [
        TimeSpan.Zero,
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10)
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string, IHubConnectionAdapter> _connectionFactory;

    private IHubConnectionAdapter? _connection;
    private readonly List<IDisposable> _subscriptions = [];
    private volatile bool _isConnected;
    private volatile bool _disposed;
    private string? _currentHubUrl;

    public KazakHubClient()
        : this(CreateDefaultConnection)
    {
    }

    internal KazakHubClient(Func<string, IHubConnectionAdapter> connectionFactory)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public bool IsConnected => _isConnected;
    public string? CurrentHubUrl => Volatile.Read(ref _currentHubUrl);

    public event Action<AnalysisResult>? AnalysisReceived;
    public event Action<KazakSettings>? SettingsReceived;
    public event Action<GameReviewSummary>? ReviewSummaryReceived;
    public event Action<BatchReviewProgressDto>? BatchReviewProgressReceived;
    public event Action<ArchivedGameSummaryDto>? ArchivedGameUpdated;
    public event Action<bool>? ConnectionStateChanged;

    public static string BuildHubUrl(string backendBaseUrl)
    {
        var normalized = RepoLocator.NormalizeBackendUrl(backendBaseUrl);
        return normalized + HubPath;
    }

    public async Task StartAsync(string backendBaseUrl, CancellationToken ct = default)
    {
        if (_disposed)
            return;

        var targetHubUrl = BuildHubUrl(backendBaseUrl);

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            if (_connection != null &&
                _isConnected &&
                string.Equals(_currentHubUrl, targetHubUrl, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await StartCoreUnderLockAsync(targetHubUrl, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        if (_disposed)
            return;

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await TearDownConnectionUnderLockAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ReconnectAsync(string newBackendBaseUrl, CancellationToken ct = default)
    {
        if (_disposed)
            return;

        var targetHubUrl = BuildHubUrl(newBackendBaseUrl);

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            await TearDownConnectionUnderLockAsync().ConfigureAwait(false);
            await StartCoreUnderLockAsync(targetHubUrl, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StartCoreUnderLockAsync(string targetHubUrl, CancellationToken ct)
    {
        await TearDownConnectionUnderLockAsync().ConfigureAwait(false);

        Volatile.Write(ref _currentHubUrl, targetHubUrl);

        if (ct.IsCancellationRequested)
        {
            SetConnectedState(false);
            return;
        }

        IHubConnectionAdapter? connection = null;
        try
        {
            connection = _connectionFactory(targetHubUrl);
            WireConnectionHandlers(connection);
            _connection = connection;

            await connection.StartAsync(ct).ConfigureAwait(false);

            if (_disposed)
            {
                await TearDownConnectionUnderLockAsync().ConfigureAwait(false);
                return;
            }

            SetConnectedState(true);
        }
        catch
        {
            // Never crash when backend is offline or unreachable at startup.
            // Clean up the failed connection so MainWindowViewModel falls back to REST polling seamlessly.
            await TearDownConnectionUnderLockAsync().ConfigureAwait(false);
            SetConnectedState(false);
        }
    }

    private void WireConnectionHandlers(IHubConnectionAdapter connection)
    {
        _subscriptions.Add(connection.On<AnalysisResult>(MethodReceiveAnalysis, payload =>
        {
            if (!_disposed && payload != null)
            {
                SafeInvoke(() => AnalysisReceived?.Invoke(payload));
            }
        }));

        _subscriptions.Add(connection.On<KazakSettings>(MethodReceiveSettings, payload =>
        {
            if (!_disposed && payload != null)
            {
                SafeInvoke(() => SettingsReceived?.Invoke(payload));
            }
        }));

        _subscriptions.Add(connection.On<GameReviewSummary>(MethodReceiveReviewSummary, payload =>
        {
            if (!_disposed && payload != null)
            {
                SafeInvoke(() => ReviewSummaryReceived?.Invoke(payload));
            }
        }));

        _subscriptions.Add(connection.On<BatchReviewProgressDto>(MethodReceiveBatchReviewProgress, payload =>
        {
            if (!_disposed && payload != null)
            {
                SafeInvoke(() => BatchReviewProgressReceived?.Invoke(payload));
            }
        }));

        _subscriptions.Add(connection.On<ArchivedGameSummaryDto>(MethodReceiveArchivedGameUpdate, payload =>
        {
            if (!_disposed && payload != null)
            {
                SafeInvoke(() => ArchivedGameUpdated?.Invoke(payload));
            }
        }));

        connection.Reconnecting += _ =>
        {
            if (!_disposed && ReferenceEquals(_connection, connection))
            {
                SetConnectedState(false);
            }
            return Task.CompletedTask;
        };

        connection.Reconnected += _ =>
        {
            if (!_disposed && ReferenceEquals(_connection, connection))
            {
                SetConnectedState(true);
            }
            return Task.CompletedTask;
        };

        connection.Closed += _ =>
        {
            if (!_disposed && ReferenceEquals(_connection, connection))
            {
                SetConnectedState(false);
            }
            return Task.CompletedTask;
        };
    }

    private async Task TearDownConnectionUnderLockAsync()
    {
        foreach (var sub in _subscriptions)
        {
            try
            {
                sub.Dispose();
            }
            catch
            {
                // Best-effort subscription cleanup.
            }
        }
        _subscriptions.Clear();

        var existing = _connection;
        _connection = null;

        if (existing != null)
        {
            try
            {
                await existing.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Ignore disconnect errors when backend is already down.
            }

            try
            {
                await existing.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore disposal errors.
            }
        }

        SetConnectedState(false);
    }

    private void SetConnectedState(bool connected)
    {
        var previous = _isConnected;
        _isConnected = connected;
        if (previous != connected)
        {
            SafeInvoke(() => ConnectionStateChanged?.Invoke(connected));
        }
    }

    private static void SafeInvoke(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // Subscribers must not crash the SignalR receive pipeline.
        }
    }

    private static IHubConnectionAdapter CreateDefaultConnection(string hubUrl)
    {
        var hubConnection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.Headers[KazakApiClient.ClientHeaderName] = KazakApiClient.DesktopClientHeaderValue;
            })
            .WithAutomaticReconnect(ReconnectDelays)
            .Build();

        return new SignalRHubConnectionAdapter(hubConnection);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            _disposed = true;
            await TearDownConnectionUnderLockAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        try
        {
            DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch
        {
            // Best-effort synchronous disposal.
        }
    }
}
