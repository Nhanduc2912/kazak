using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public const int MaxLogLines = 500;

    private readonly IKazakApiClient _apiClient;
    private readonly IBackendProcessManager _processManager;
    private readonly AppStartupOptions _options;
    private readonly Action<Action> _marshalToUi;
    private readonly Action<string>? _onThemeChanged;
    private readonly SemaphoreSlim _settingsSaveLock = new(1, 1);
    private readonly TimeSpan _pollInterval;

    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private bool _isApplyingRemoteSettings;
    private bool _hasLoadedRemoteSettings;
    private bool _hasPendingLocalSettings;
    private long _settingsRevision;
    private int _inFlightSettingsSaves;
    private int? _preservedDepth;
    private int? _preservedMoveTimeMs;
    private int? _preservedMultiPv;
    private bool _disposed;

    public MainWindowViewModel(
        AppStartupOptions options,
        IKazakApiClient apiClient,
        IBackendProcessManager processManager,
        LocalizationService? localization = null,
        Action<Action>? marshalToUi = null,
        Action<string>? onThemeChanged = null,
        TimeSpan? pollInterval = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _processManager = processManager ?? throw new ArgumentNullException(nameof(processManager));
        L = localization ?? new LocalizationService();
        _marshalToUi = marshalToUi ?? (action => action());
        _onThemeChanged = onThemeChanged;
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(750);

        BackendUrl = _options.BackendUrl;
        _processState = _processManager.State;

        _processManager.StateChanged += HandleProcessStateChanged;
        _processManager.OutputReceived += OnProcessOutputReceived;
        L.PropertyChanged += (_, _) => RefreshLocalizedComputedProperties();

        RefreshLocalizedComputedProperties();
    }

    public LocalizationService L { get; }
    public string BackendUrl { get; }
    public ObservableCollection<PvLineViewModel> TopPvLines { get; } = [];
    public ObservableCollection<string> LogLines { get; } = [];

    public event Action<bool>? MiniWindowOpenChanged;

    // --- Connection & backend lifecycle state ---

    [ObservableProperty]
    private BackendProcessState _processState;

    [ObservableProperty]
    private bool _isBackendOnline;

    [ObservableProperty]
    private bool _isStockfishAlive;

    [ObservableProperty]
    private bool _isExtensionConnected;

    [ObservableProperty]
    private string _backendStatusLabel = string.Empty;

    [ObservableProperty]
    private string _stockfishStatusLabel = string.Empty;

    [ObservableProperty]
    private string _extensionStatusLabel = string.Empty;

    [ObservableProperty]
    private bool _isAttachedExternal;

    [ObservableProperty]
    private bool _canStartBackend = true;

    [ObservableProperty]
    private bool _canStopBackend;

    // --- Settings (synced with PUT /api/settings) ---

    [ObservableProperty]
    private bool _showArrows = true;

    [ObservableProperty]
    private bool _bestMoveOnly;

    [ObservableProperty]
    private bool _compactHint;

    [ObservableProperty]
    private bool _brilliantMode;

    [ObservableProperty]
    private bool _debugLog;

    [ObservableProperty]
    private string _language = "vi";

    [ObservableProperty]
    private string _theme = "dark";

    [ObservableProperty]
    private string? _settingsSyncMessage;

    [ObservableProperty]
    private bool _hasSettingsSyncMessage;

    [ObservableProperty]
    private bool _isMiniWindowOpen;

    public bool IsDarkTheme => string.Equals(Theme, "dark", StringComparison.OrdinalIgnoreCase);
    public bool IsLightTheme => !IsDarkTheme;
    public bool IsVietnamese => string.Equals(Language, "vi", StringComparison.OrdinalIgnoreCase);
    public string LanguageSwitchLabel => IsVietnamese ? "VI" : "EN";
    public string ThemeSwitchLabel => IsDarkTheme ? L["ThemeDark"] : L["ThemeLight"];

    // --- Analysis / Eval / Compact Hint ---

    [ObservableProperty]
    private bool _hasAnalysis;

    [ObservableProperty]
    private string _evalScoreText = "0.00";

    [ObservableProperty]
    private double _whiteAdvantagePercent = 50.0;

    [ObservableProperty]
    private string _classificationText = string.Empty;

    [ObservableProperty]
    private string _classificationKey = "Unknown";

    [ObservableProperty]
    private string _bestMoveHintText = "—";

    [ObservableProperty]
    private string _bestMoveSanText = string.Empty;

    [ObservableProperty]
    private bool _hasBestMoveSan;

    [ObservableProperty]
    private string _bestMoveDepthText = string.Empty;

    [ObservableProperty]
    private bool _hasBrilliantMove;

    [ObservableProperty]
    private string _brilliantMoveText = string.Empty;

    [ObservableProperty]
    private string _brilliantMoveScoreText = string.Empty;

    [ObservableProperty]
    private bool _isResultBrilliantMode;

    // --- Debug log ---

    [ObservableProperty]
    private string _logText = string.Empty;

    [ObservableProperty]
    private bool _hasLogLines;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_options.AutoStartBackend)
        {
            await _processManager.StartOrAttachAsync(cancellationToken).ConfigureAwait(false);
        }

        await PollOnceAsync(cancellationToken).ConfigureAwait(false);
        StartPolling();
    }

    public void StartPolling()
    {
        if (_pollCts != null)
            return;

        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;
        _pollTask = Task.Run(() => PollLoopAsync(token), token);
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_pollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await PollOnceAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    public async Task PollOnceAsync(CancellationToken cancellationToken = default)
    {
        var revBeforePoll = Interlocked.Read(ref _settingsRevision);
        var status = await _apiClient.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var isOnline = status != null;

        _processManager.MarkExternalReachability(isOnline);

        KazakSettings? fetchedSettings = null;
        var pushedPending = false;
        AnalysisResult? latest = null;

        if (isOnline)
        {
            if (_hasPendingLocalSettings && Volatile.Read(ref _inFlightSettingsSaves) == 0)
            {
                var snapshot = BuildSettingsSnapshot();
                var saved = await _apiClient.PutSettingsAsync(snapshot, cancellationToken).ConfigureAwait(false);
                if (saved != null)
                {
                    pushedPending = true;
                    fetchedSettings = saved;
                }
            }
            else if (!_hasLoadedRemoteSettings)
            {
                fetchedSettings = await _apiClient.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
            }

            latest = await _apiClient.GetLatestAnalysisAsync(cancellationToken).ConfigureAwait(false);
        }

        _marshalToUi(() =>
        {
            IsBackendOnline = isOnline;
            IsStockfishAlive = status?.StockfishAlive ?? false;
            IsExtensionConnected = status?.Extension?.Connected ?? false;

            var canApplyRemoteSettings =
                Volatile.Read(ref _inFlightSettingsSaves) == 0 &&
                Interlocked.Read(ref _settingsRevision) == revBeforePoll;

            if (isOnline && canApplyRemoteSettings)
            {
                if (pushedPending)
                {
                    _hasPendingLocalSettings = false;
                    _hasLoadedRemoteSettings = true;
                    ClearSyncMessage();
                    if (fetchedSettings != null)
                        ApplySettingsFromRemote(fetchedSettings);
                }
                else if (fetchedSettings != null)
                {
                    _hasLoadedRemoteSettings = true;
                    ClearSyncMessage();
                    ApplySettingsFromRemote(fetchedSettings);
                }
                else if (latest?.Settings != null && !_hasPendingLocalSettings)
                {
                    _hasLoadedRemoteSettings = true;
                    ApplySettingsFromRemote(latest.Settings);
                }
            }

            if (latest != null)
            {
                ApplyAnalysis(latest);
            }

            RefreshConnectionStatusProperties();
        });
    }

    public KazakSettings BuildSettingsSnapshot() => new()
    {
        ShowArrows = ShowArrows,
        BestMoveOnly = BestMoveOnly,
        CompactHint = CompactHint,
        BrilliantMode = BrilliantMode,
        DebugLog = DebugLog,
        Language = KazakSettings.NormalizeLanguage(Language),
        Theme = KazakSettings.NormalizeTheme(Theme),
        Depth = _preservedDepth,
        MoveTimeMs = _preservedMoveTimeMs,
        MultiPv = _preservedMultiPv
    };

    public void ApplySettingsFromRemote(KazakSettings remote)
    {
        if (remote == null)
            return;

        _isApplyingRemoteSettings = true;
        try
        {
            _preservedDepth = remote.Depth;
            _preservedMoveTimeMs = remote.MoveTimeMs;
            _preservedMultiPv = remote.MultiPv;

            ShowArrows = remote.ShowArrows;
            BestMoveOnly = remote.BestMoveOnly;
            CompactHint = remote.CompactHint;
            BrilliantMode = remote.BrilliantMode;
            DebugLog = remote.DebugLog;

            var normLang = KazakSettings.NormalizeLanguage(remote.Language);
            var langChanged = !string.Equals(Language, normLang, StringComparison.Ordinal);
            Language = normLang;
            L.Language = normLang;

            var normTheme = KazakSettings.NormalizeTheme(remote.Theme);
            var themeChanged = !string.Equals(Theme, normTheme, StringComparison.Ordinal);
            Theme = normTheme;
            if (themeChanged)
            {
                _onThemeChanged?.Invoke(normTheme);
            }

            if (langChanged || themeChanged)
            {
                NotifyThemeAndLanguageProperties();
            }
        }
        finally
        {
            _isApplyingRemoteSettings = false;
        }
    }

    public void ApplyAnalysis(AnalysisResult result)
    {
        if (result == null)
            return;

        HasAnalysis = true;
        IsResultBrilliantMode = result.BrilliantMode;

        var whiteEval = EvalFormatter.ToWhitePerspective(result.Evaluation, result.Fen);
        EvalScoreText = EvalFormatter.FormatScore(whiteEval);
        WhiteAdvantagePercent = EvalFormatter.ComputeWhitePercent(whiteEval);

        ClassificationKey = string.IsNullOrWhiteSpace(result.Classification) ? "Unknown" : result.Classification;
        ClassificationText = L.FormatClassification(ClassificationKey);

        TopPvLines.Clear();
        var topMoves = result.BestMoves?.Take(3).ToList() ?? [];
        for (var i = 0; i < topMoves.Count; i++)
        {
            var move = topMoves[i];
            var moveWhiteScore = EvalFormatter.ToWhitePerspective(move.Score, result.Fen);
            TopPvLines.Add(new PvLineViewModel
            {
                Rank = i + 1,
                MoveText = EvalFormatter.FormatUciMove(move.Move),
                SanText = move.San?.Trim() ?? string.Empty,
                ScoreText = EvalFormatter.FormatScore(moveWhiteScore),
                DepthText = $"d{move.Depth}",
                IsBrilliant = move.IsBrilliant,
                IsPositiveScore = moveWhiteScore >= 0
            });
        }

        var primaryMove = result.BrilliantMove ?? topMoves.FirstOrDefault();
        if (primaryMove != null)
        {
            BestMoveHintText = EvalFormatter.FormatUciMove(primaryMove.Move);
            BestMoveSanText = primaryMove.San?.Trim() ?? string.Empty;
            HasBestMoveSan = !string.IsNullOrWhiteSpace(BestMoveSanText);
            BestMoveDepthText = $"{L["DepthPrefix"]} {primaryMove.Depth}";
        }
        else
        {
            BestMoveHintText = "—";
            BestMoveSanText = string.Empty;
            HasBestMoveSan = false;
            BestMoveDepthText = string.Empty;
        }

        if (result.BrilliantMove != null && !string.IsNullOrWhiteSpace(result.BrilliantMove.Move))
        {
            HasBrilliantMove = true;
            BrilliantMoveText = EvalFormatter.FormatHintText(result.BrilliantMove.Move, result.BrilliantMove.San);
            var bScore = EvalFormatter.ToWhitePerspective(result.BrilliantMove.Score, result.Fen);
            BrilliantMoveScoreText = EvalFormatter.FormatScore(bScore);
        }
        else
        {
            HasBrilliantMove = false;
            BrilliantMoveText = string.Empty;
            BrilliantMoveScoreText = string.Empty;
        }
    }

    // --- Commands ---

    [RelayCommand]
    private async Task StartBackendAsync()
    {
        if (!CanStartBackend)
            return;

        await _processManager.StartOrAttachAsync().ConfigureAwait(false);
        await PollOnceAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task StopBackendAsync()
    {
        if (!CanStopBackend)
            return;

        await _processManager.StopOwnedAsync().ConfigureAwait(false);
        await PollOnceAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        Theme = IsDarkTheme ? "light" : "dark";
    }

    [RelayCommand]
    private void ToggleLanguage()
    {
        Language = IsVietnamese ? "en" : "vi";
    }

    [RelayCommand]
    private void ToggleMiniWindow()
    {
        SetMiniWindowOpen(!IsMiniWindowOpen);
    }

    public void SetMiniWindowOpen(bool open)
    {
        if (IsMiniWindowOpen == open)
            return;

        IsMiniWindowOpen = open;
        MiniWindowOpenChanged?.Invoke(open);
    }

    [RelayCommand]
    private void ClearLog()
    {
        LogLines.Clear();
        LogText = string.Empty;
        HasLogLines = false;
    }

    public void AppendLogLine(string line)
    {
        _marshalToUi(() =>
        {
            if (LogLines.Count >= MaxLogLines)
            {
                LogLines.RemoveAt(0);
            }

            LogLines.Add(line);
            HasLogLines = LogLines.Count > 0;
            LogText = string.Join(Environment.NewLine, LogLines);
        });
    }

    // --- Settings change hooks ---

    partial void OnShowArrowsChanged(bool value) => OnLocalSettingChanged();
    partial void OnBestMoveOnlyChanged(bool value) => OnLocalSettingChanged();

    partial void OnCompactHintChanged(bool value)
    {
        if (!_isApplyingRemoteSettings)
        {
            SetMiniWindowOpen(value);
        }

        OnLocalSettingChanged();
    }

    partial void OnBrilliantModeChanged(bool value) => OnLocalSettingChanged();
    partial void OnDebugLogChanged(bool value) => OnLocalSettingChanged();

    partial void OnLanguageChanged(string value)
    {
        var normalized = KazakSettings.NormalizeLanguage(value);
        if (normalized != value)
        {
            Language = normalized;
            return;
        }

        L.Language = normalized;
        NotifyThemeAndLanguageProperties();
        OnLocalSettingChanged();
    }

    partial void OnThemeChanged(string value)
    {
        var normalized = KazakSettings.NormalizeTheme(value);
        if (normalized != value)
        {
            Theme = normalized;
            return;
        }

        _onThemeChanged?.Invoke(normalized);
        NotifyThemeAndLanguageProperties();
        OnLocalSettingChanged();
    }

    private void OnLocalSettingChanged()
    {
        if (_isApplyingRemoteSettings)
            return;

        var revision = Interlocked.Increment(ref _settingsRevision);
        _ = PersistSettingsAsync(revision);
    }

    public async Task<bool> PersistSettingsAsync(long? expectedRevision = null, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _inFlightSettingsSaves);
        try
        {
            await _settingsSaveLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var snapshot = BuildSettingsSnapshot();
                var saved = await _apiClient.PutSettingsAsync(snapshot, cancellationToken).ConfigureAwait(false);

                var succeeded = saved != null;
                _marshalToUi(() =>
                {
                    if (succeeded)
                    {
                        _hasPendingLocalSettings = false;
                        _hasLoadedRemoteSettings = true;
                        ClearSyncMessage();

                        // Only reconcile server response if no newer local edit happened while in flight.
                        if (!expectedRevision.HasValue || Interlocked.Read(ref _settingsRevision) == expectedRevision.Value)
                        {
                            ApplySettingsFromRemote(saved!);
                        }
                    }
                    else
                    {
                        _hasPendingLocalSettings = true;
                        SetSyncMessage(IsBackendOnline ? L["SettingsSyncError"] : L["SettingsSyncOffline"]);
                    }
                });

                return succeeded;
            }
            finally
            {
                _settingsSaveLock.Release();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightSettingsSaves);
        }
    }

    // --- Event handlers & localized helpers ---

    private void HandleProcessStateChanged(BackendProcessState state)
    {
        _marshalToUi(() =>
        {
            ProcessState = state;
            RefreshConnectionStatusProperties();
        });
    }

    private void OnProcessOutputReceived(string line)
    {
        AppendLogLine(line);
    }

    private void RefreshLocalizedComputedProperties()
    {
        RefreshConnectionStatusProperties();
        NotifyThemeAndLanguageProperties();
        ClassificationText = L.FormatClassification(ClassificationKey);
    }

    private void RefreshConnectionStatusProperties()
    {
        ProcessState = _processManager.State;
        CanStartBackend = _processManager.CanStart && !IsBackendOnline;
        CanStopBackend = _processManager.CanStop;
        IsAttachedExternal = ProcessState == BackendProcessState.AttachedExternal;

        BackendStatusLabel = ProcessState switch
        {
            BackendProcessState.Starting => L["StateStarting"],
            BackendProcessState.Stopping => L["StateStopping"],
            BackendProcessState.AttachedExternal => L["StateAttached"],
            BackendProcessState.RunningOwned when IsBackendOnline => L["StateOnline"],
            BackendProcessState.RunningOwned => L["StateStarting"],
            _ => IsBackendOnline ? L["StateOnline"] : L["StateOffline"]
        };

        StockfishStatusLabel = IsStockfishAlive ? L["StateReady"] : L["StateOffline"];
        ExtensionStatusLabel = IsExtensionConnected ? L["StateConnected"] : L["StateDisconnected"];
    }

    private void NotifyThemeAndLanguageProperties()
    {
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(IsVietnamese));
        OnPropertyChanged(nameof(LanguageSwitchLabel));
        OnPropertyChanged(nameof(ThemeSwitchLabel));
    }

    private void SetSyncMessage(string message)
    {
        SettingsSyncMessage = message;
        HasSettingsSyncMessage = !string.IsNullOrWhiteSpace(message);
    }

    private void ClearSyncMessage()
    {
        SettingsSyncMessage = null;
        HasSettingsSyncMessage = false;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _processManager.StateChanged -= HandleProcessStateChanged;
        _processManager.OutputReceived -= OnProcessOutputReceived;

        try
        {
            _pollCts?.Cancel();
            _pollTask?.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // Ignore cancellation/wait exceptions on exit.
        }
        finally
        {
            _pollCts?.Dispose();
            _pollCts = null;
        }

        _settingsSaveLock.Dispose();
    }
}
