using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.ViewModels;

public enum WorkspaceTab
{
    Live = 0,
    ReviewBoard = 1,
    SavedGames = 2
}

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public const int MaxLogLines = 500;
    public const int DefaultThreads = 4;
    public const int DefaultHashMb = 256;
    public const int DefaultDepth = 12;
    public const int DefaultMoveTimeMs = 600;
    public const int DefaultMultiPv = 3;
    public const string ChromeExtensionsUrl = "chrome://extensions/";

    public static readonly TimeSpan DefaultFallbackPollInterval = TimeSpan.FromMilliseconds(750);
    public static readonly TimeSpan DefaultConnectedPollInterval = TimeSpan.FromMilliseconds(3000);

    private readonly IKazakApiClient _apiClient;
    private readonly IBackendProcessManager _processManager;
    private readonly IKazakHubClient? _hubClient;
    private readonly IBrowserLauncherService _browserLauncher;
    private readonly IStockfishProvisioner _stockfishProvisioner;
    private readonly bool _ownsProvisioner;
    private readonly IAppUpdaterService _appUpdater;
    private readonly bool _ownsUpdater;
    private readonly AppStartupOptions _options;
    private readonly Action<Action> _marshalToUi;
    private readonly Action<string>? _onThemeChanged;
    private readonly Action<string> _openFolder;
    private Func<string, Task> _copyToClipboard;
    private readonly Action _requestAppShutdown;
    private readonly bool _autoCheckUpdatesOnStartup;
    private readonly SemaphoreSlim _settingsSaveLock = new(1, 1);
    private readonly SemaphoreSlim _provisionLock = new(1, 1);
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private readonly TimeSpan _fallbackPollInterval;
    private readonly TimeSpan _connectedPollInterval;
    private readonly TimeSpan _engineDebounceDelay;
    private readonly object _debounceGate = new();
    private readonly object _pollWakeGate = new();
    private readonly object _reviewLoadGate = new();

    private CancellationTokenSource? _pollCts;
    private CancellationTokenSource? _pollWakeCts;
    private Task? _pollTask;
    private CancellationTokenSource? _engineDebounceCts;
    private CancellationTokenSource? _reviewLoadCts;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private CancellationTokenSource? _silentUpdateCts;
    private CancellationTokenSource? _updateCts;
    private int _isManualUpdateInFlight;
    private int _browserLaunchInFlight;
    private int _backendLifecycleInFlight;
    private int _backendPortApplyInFlight;
    private int _hubConnectInFlight;
    private int _suppressAutoLoadReviewOnTabSwitch;
    private int _savedGamesTabLoadInFlight;
    private int _reviewAutoLoadInFlight;
    private UpdateCheckResult? _cachedUpdateCheck;
    private int _remoteSettingsSuppressDepth;
    private int _presetApplyDepth;
    private bool _hasLoadedRemoteSettings;
    private bool _hasPendingLocalSettings;
    private long _settingsRevision;
    private int _inFlightSettingsSaves;
    private int _pendingDebouncedSaves;
    private string _rawOpeningEco = string.Empty;
    private string _rawOpeningName = string.Empty;
    private (bool ShowArrows, bool BestMoveOnly, bool BulletMode, bool ShowThreatArrow, string ArrowTheme, double ArrowOpacity, int? EngineDepth)? _lastPropagatedReviewSettings;
    private bool _disposed;

    private bool IsSuppressingLocalSettingsSync => Volatile.Read(ref _remoteSettingsSuppressDepth) > 0;
    private bool IsApplyingPresetOrProfile => Volatile.Read(ref _presetApplyDepth) > 0;

    private sealed class ScopeGuard(Action onDispose) : IDisposable
    {
        private Action? _onDispose = onDispose;
        public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }

    private IDisposable BeginRemoteSettingsSuppression()
    {
        Interlocked.Increment(ref _remoteSettingsSuppressDepth);
        return new ScopeGuard(() => Interlocked.Decrement(ref _remoteSettingsSuppressDepth));
    }

    private IDisposable BeginPresetApplyScope()
    {
        Interlocked.Increment(ref _presetApplyDepth);
        return new ScopeGuard(() => Interlocked.Decrement(ref _presetApplyDepth));
    }

    public MainWindowViewModel(
        AppStartupOptions options,
        IKazakApiClient apiClient,
        IBackendProcessManager processManager,
        LocalizationService? localization = null,
        Action<Action>? marshalToUi = null,
        Action<string>? onThemeChanged = null,
        TimeSpan? pollInterval = null,
        TimeSpan? engineDebounceDelay = null,
        IStockfishProvisioner? stockfishProvisioner = null,
        Action<string>? openFolder = null,
        Func<string, Task>? copyToClipboard = null,
        IAppUpdaterService? appUpdater = null,
        Action? requestAppShutdown = null,
        bool autoCheckUpdatesOnStartup = false,
        IKazakHubClient? hubClient = null,
        IBrowserLauncherService? browserLauncher = null,
        TimeSpan? connectedPollInterval = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _processManager = processManager ?? throw new ArgumentNullException(nameof(processManager));
        _hubClient = hubClient;
        _browserLauncher = browserLauncher ?? new BrowserLauncherService();
        if (stockfishProvisioner != null)
        {
            _stockfishProvisioner = stockfishProvisioner;
            _ownsProvisioner = false;
        }
        else
        {
            _stockfishProvisioner = new StockfishProvisionerService();
            _ownsProvisioner = true;
        }
        if (appUpdater != null)
        {
            _appUpdater = appUpdater;
            _ownsUpdater = false;
        }
        else
        {
            _appUpdater = new AppUpdaterService();
            _ownsUpdater = true;
        }
        L = localization ?? new LocalizationService();
        _marshalToUi = marshalToUi ?? (action => action());
        _onThemeChanged = onThemeChanged;
        _openFolder = openFolder ?? OpenFolderInOsFileManager;
        _copyToClipboard = copyToClipboard ?? CopyTextToAvaloniaClipboardAsync;
        _requestAppShutdown = requestAppShutdown ?? RequestDesktopAppShutdown;
        _autoCheckUpdatesOnStartup = autoCheckUpdatesOnStartup;
        _fallbackPollInterval = pollInterval ?? DefaultFallbackPollInterval;
        _connectedPollInterval = connectedPollInterval ?? DefaultConnectedPollInterval;
        _engineDebounceDelay = engineDebounceDelay ?? TimeSpan.FromMilliseconds(300);

        _backendUrl = _options.BackendUrl;
        _backendPort = ExtractPortFromUrl(_options.BackendUrl);
        _backendPortText = _backendPort.ToString(CultureInfo.InvariantCulture);
        _processState = _processManager.State;
        _maxRecommendedThreads = Math.Clamp(Environment.ProcessorCount, 1, 64);
        _isSignalRConnected = _hubClient?.IsConnected ?? false;
        _effectivePolicy = EffectiveAnalysisPolicy.Resolve(BuildSettingsSnapshot(), BoardInteractionMode.Live);

        ReviewWorkspace = new GameReviewWorkspaceViewModel(
            _apiClient,
            _browserLauncher,
            L,
            hubClient: null,
            settingsProvider: BuildSettingsSnapshot,
            clipboardCopyAsync: text => _copyToClipboard(text),
            uiDispatcher: _marshalToUi);

        SavedGames = new SavedGamesViewModel(
            _apiClient,
            L,
            _browserLauncher,
            marshalToUi: _marshalToUi,
            copyToClipboard: text => _copyToClipboard(text));

        SavedGames.OpenGameRequested += OnSavedGameOpenRequested;
        ReviewWorkspace.BackToHistoryRequested += OnReviewBackToHistoryRequested;
        ReviewWorkspace.GameImported += OnReviewWorkspaceGameImported;

        _processManager.StateChanged += HandleProcessStateChanged;
        _processManager.OutputReceived += OnProcessOutputReceived;
        if (_hubClient != null)
        {
            _hubClient.AnalysisReceived += OnHubAnalysisReceived;
            _hubClient.SettingsReceived += OnHubSettingsReceived;
            _hubClient.ReviewSummaryReceived += OnHubReviewSummaryReceived;
            _hubClient.BatchReviewProgressReceived += OnHubBatchReviewProgressReceived;
            _hubClient.ArchivedGameUpdated += OnHubArchivedGameUpdated;
            _hubClient.ConnectionStateChanged += OnHubConnectionStateChanged;
        }
        L.PropertyChanged += (_, _) => RefreshLocalizedComputedProperties();

        RefreshLocalizedComputedProperties();
    }

    public LocalizationService L { get; }
    public GameReviewWorkspaceViewModel ReviewWorkspace { get; }
    public SavedGamesViewModel SavedGames { get; }

    /// <summary>
    /// Allows the host window to wire Avalonia's TopLevel clipboard writer for PGN export and URL copy across all tabs.
    /// </summary>
    public void SetClipboardWriter(Func<string, Task>? clipboardWriter)
    {
        if (clipboardWriter != null)
        {
            _copyToClipboard = clipboardWriter;
        }
    }
    public long SettingsRevision => Interlocked.Read(ref _settingsRevision);
    public TimeSpan ActivePollInterval => IsSignalRConnected ? _connectedPollInterval : _fallbackPollInterval;
    public string LiveSyncModeTooltip => IsSignalRConnected ? L["LiveRealtimeTooltip"] : L["LivePollingTooltip"];
    public ObservableCollection<PvLineViewModel> TopPvLines { get; } = [];
    public ObservableCollection<string> LogLines { get; } = [];
    public ObservableCollection<ReviewKeyMoment> ActiveReviewKeyMoments { get; } = [];

    public event Action<bool>? MiniWindowOpenChanged;

    // --- 3-Tab Unified Workspace Shell (v2.0.0) ---

    [ObservableProperty]
    private WorkspaceTab _activeTab = WorkspaceTab.Live;

    public WorkspaceTab SelectedTab
    {
        get => ActiveTab;
        set => ActiveTab = value;
    }

    [ObservableProperty]
    private object? _reviewBoardContent;

    [ObservableProperty]
    private object? _savedGamesContent;

    public bool IsLiveTab => ActiveTab == WorkspaceTab.Live;
    public bool IsReviewBoardTab => ActiveTab == WorkspaceTab.ReviewBoard;
    public bool IsSavedGamesTab => ActiveTab == WorkspaceTab.SavedGames;
    public bool HasReviewBoardContent => ReviewBoardContent != null;
    public bool HasSavedGamesContent => SavedGamesContent != null;

    // --- Connection & backend lifecycle state ---

    [ObservableProperty]
    private string _backendUrl = RepoLocator.DefaultBackendUrl;

    [ObservableProperty]
    private bool _isSignalRConnected;

    [ObservableProperty]
    private string? _connectedExtensionVersion;

    [ObservableProperty]
    private bool _isExtensionOutdated;

    [ObservableProperty]
    private bool _isLaunchingBrowser;

    [ObservableProperty]
    private string? _browserLaunchStatusMessage;

    [ObservableProperty]
    private bool _hasBrowserLaunchStatusMessage;

    [ObservableProperty]
    private bool _isBrowserLaunchError;

    public string LaunchBrowserButtonText =>
        IsLaunchingBrowser ? L["BtnLaunchKazakBrowserLaunching"] : L["BtnLaunchKazakBrowser"];

    public bool CanLaunchKazakBrowser => !IsLaunchingBrowser;

    // ------------------------------------------------------------------
    // Browser & Extension Setup Assistant (default browser, profile picker,
    // manual setup folder + browser-specific URL, live step diagnostics)
    // ------------------------------------------------------------------
    public sealed record BrowserOptionItem(DetectedBrowser Browser, string DisplayLabel);
    public sealed record BrowserProfileOptionItem(DetectedBrowserProfile Profile, string DisplayLabel);

    [ObservableProperty]
    private bool _isBrowserAssistantOpen;

    public ObservableCollection<BrowserOptionItem> DetectedBrowsers { get; } = [];
    public ObservableCollection<BrowserProfileOptionItem> DetectedProfiles { get; } = [];

    [ObservableProperty]
    private BrowserOptionItem? _selectedBrowserOption;

    [ObservableProperty]
    private BrowserProfileOptionItem? _selectedProfileOption;

    [ObservableProperty]
    private string _defaultBrowserBannerText = string.Empty;

    [ObservableProperty]
    private bool _hasDetectedBrowsers;

    [ObservableProperty]
    private bool _hasDefaultBrowserCandidate;

    [ObservableProperty]
    private string _selectedExtensionsUrl = "chrome://extensions/";

    [ObservableProperty]
    private string _diagnosticSummaryText = string.Empty;

    [ObservableProperty]
    private bool _hasDiagnosticWarning;

    [ObservableProperty]
    private bool _stepFolderOk;

    [ObservableProperty]
    private string _stepFolderText = string.Empty;

    [ObservableProperty]
    private bool _stepDevModeOk;

    [ObservableProperty]
    private bool _stepDevModeWarning;

    [ObservableProperty]
    private string _stepDevModeText = string.Empty;

    [ObservableProperty]
    private bool _stepInstalledOk;

    [ObservableProperty]
    private bool _stepInstalledWarning;

    [ObservableProperty]
    private string _stepInstalledText = string.Empty;

    [ObservableProperty]
    private bool _stepVersionOk;

    [ObservableProperty]
    private bool _stepVersionWarning;

    [ObservableProperty]
    private string _stepVersionText = string.Empty;

    [ObservableProperty]
    private bool _stepConnectedOk;

    [ObservableProperty]
    private string _stepConnectedText = string.Empty;

    private bool _isSyncingBrowserOptions;

    partial void OnSelectedBrowserOptionChanged(BrowserOptionItem? value)
    {
        if (_isSyncingBrowserOptions)
            return;

        SelectedExtensionsUrl = value?.Browser.ExtensionsUrl ?? "chrome://extensions/";
        LoadProfilesForBrowser(value?.Browser);
        RefreshBrowserDiagnostics();
    }

    partial void OnSelectedProfileOptionChanged(BrowserProfileOptionItem? value)
    {
        if (_isSyncingBrowserOptions)
            return;

        RefreshBrowserDiagnostics();
    }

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

    [ObservableProperty]
    private bool _isAdvancedExpanded;

    public string AdvancedExpandChevron => IsAdvancedExpanded ? "▾" : "▸";

    /// <summary>
    /// True when local service, Stockfish engine, and Chrome Extension are all healthy with no active provisioning error.
    /// </summary>
    public bool IsAllSystemsReady =>
        IsBackendOnline &&
        IsStockfishAlive &&
        IsExtensionConnected &&
        !IsProvisioningStockfish &&
        !HasProvisioningError;

    /// <summary>
    /// True when any connection or readiness subsystem needs user attention.
    /// </summary>
    public bool HasConnectionIssue => !IsAllSystemsReady;

    /// <summary>
    /// Collapses the full connection status card into the single-line header indicator when all systems are green,
    /// and automatically expands it when there is an issue (while avoiding duplicate banners when provisioning is visible).
    /// </summary>
    public bool ShowConnectionStatusPanel => HasConnectionIssue && !ShowProvisioningBanner;

    public bool IsHeaderStatusReady => IsAllSystemsReady;

    public bool IsHeaderStatusWarning =>
        !IsAllSystemsReady &&
        !HasProvisioningError &&
        (IsProvisioningStockfish ||
         ProcessState == BackendProcessState.Starting ||
         (IsBackendOnline && IsStockfishAlive && !IsExtensionConnected));

    public bool IsHeaderStatusError => !IsHeaderStatusReady && !IsHeaderStatusWarning;

    public string HeaderStatusText
    {
        get
        {
            if (IsAllSystemsReady)
                return L["HeaderStatusReady"];
            if (IsProvisioningStockfish || ProcessState == BackendProcessState.Starting)
                return L["HeaderStatusStarting"];
            if (HasProvisioningError)
                return L["HeaderStatusError"];
            if (IsBackendOnline && IsStockfishAlive && !IsExtensionConnected)
                return L["HeaderStatusWaitingExtension"];
            return L["HeaderStatusOffline"];
        }
    }

    public string ConnectionIssueSummaryText
    {
        get
        {
            if (ProcessState == BackendProcessState.Starting)
                return L["ConnectionIssueStartingDesc"];
            if (!IsBackendOnline)
                return L["ConnectionIssueOfflineDesc"];
            if (!IsStockfishAlive)
                return L["ConnectionIssueEngineDesc"];
            return L["ConnectionIssueExtensionDesc"];
        }
    }

    public string CurrentDepthBadgeText =>
        HasAnalysis && TopPvLines.Count > 0 ? TopPvLines[0].DepthText : "—";

    public string ActiveMultiPvText =>
        $"MultiPV {(EffectivePolicy.EffectiveBrilliantMode ? Math.Max(5, EffectivePolicy.EffectiveEngineOptions.EffectiveMultiPv) : EffectivePolicy.EffectiveEngineOptions.EffectiveMultiPv)}";

    // --- First-run Stockfish provisioning & Extension onboarding ---

    [ObservableProperty]
    private bool _isProvisioningStockfish;

    [ObservableProperty]
    private string _provisioningStatusText = string.Empty;

    [ObservableProperty]
    private double _provisioningProgress;

    [ObservableProperty]
    private bool _isProvisioningIndeterminate = true;

    [ObservableProperty]
    private bool _hasProvisioningError;

    [ObservableProperty]
    private string _provisioningErrorText = string.Empty;

    [ObservableProperty]
    private bool _extensionUrlCopied;

    [ObservableProperty]
    private string? _extensionActionNotice;

    [ObservableProperty]
    private bool _hasExtensionActionNotice;

    public bool ShowProvisioningBanner => IsProvisioningStockfish || HasProvisioningError;
    public bool ShowExtensionOnboarding => !IsExtensionConnected;

    // --- Settings (synced with PUT /api/settings) ---

    [ObservableProperty]
    private bool _showArrows;

    [ObservableProperty]
    private bool _bestMoveOnly;

    [ObservableProperty]
    private bool _compactHint;

    [ObservableProperty]
    private bool _brilliantMode;

    [ObservableProperty]
    private bool _debugLog;

    [ObservableProperty]
    private bool _bulletMode;

    [ObservableProperty]
    private bool _showThreatArrow;

    [ObservableProperty]
    private string _arrowTheme = KazakSettings.DefaultArrowTheme;

    [ObservableProperty]
    private double _arrowOpacity = KazakSettings.DefaultArrowOpacity;

    [ObservableProperty]
    private int _backendPort = KazakSettings.DefaultBackendPort;

    [ObservableProperty]
    private string _backendPortText = KazakSettings.DefaultBackendPort.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    private bool _isApplyingBackendPort;

    [ObservableProperty]
    private string? _backendPortNotice;

    [ObservableProperty]
    private bool _hasBackendPortNotice;

    [ObservableProperty]
    private bool _isBackendPortError;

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

    public bool IsArrowThemeClassic => string.Equals(ArrowTheme, KazakSettings.ArrowThemeClassic, StringComparison.OrdinalIgnoreCase);
    public bool IsArrowThemeHighContrast => string.Equals(ArrowTheme, KazakSettings.ArrowThemeHighContrast, StringComparison.OrdinalIgnoreCase);
    public bool IsArrowThemeColorblind => string.Equals(ArrowTheme, KazakSettings.ArrowThemeColorblind, StringComparison.OrdinalIgnoreCase);

    public int ArrowOpacityPercent
    {
        get => (int)Math.Round(KazakSettings.NormalizeArrowOpacity(ArrowOpacity) * 100.0);
        set
        {
            var clampedPct = Math.Clamp(value, 40, 100);
            var nextOpacity = Math.Round(clampedPct / 100.0, 2);
            if (Math.Abs(ArrowOpacity - nextOpacity) >= 0.005)
            {
                ArrowOpacity = nextOpacity;
            }
        }
    }

    public string ArrowOpacityDisplayText => $"{ArrowOpacityPercent}%";
    public bool CanApplyBackendPort => !IsApplyingBackendPort;

    // --- Non-Destructive Effective Analysis Policy (v2.0.0 Parent-Child Guard) ---

    private EffectiveAnalysisPolicy _effectivePolicy;

    public EffectiveAnalysisPolicy EffectivePolicy => _effectivePolicy;

    public bool IsBrilliantInteractive => EffectivePolicy.BrilliantModeControl.IsInteractive;
    public bool IsBrilliantSuspended => EffectivePolicy.BrilliantModeControl.IsSuspended;
    public string BrilliantSuspensionHint => FormatSuspensionHint(EffectivePolicy.BrilliantModeControl);
    public bool HasBrilliantSuspensionHint => !string.IsNullOrEmpty(BrilliantSuspensionHint);

    public bool IsBestMoveOnlyInteractive => EffectivePolicy.BestMoveOnlyControl.IsInteractive;
    public bool IsBestMoveOnlySuspended => EffectivePolicy.BestMoveOnlyControl.IsSuspended;
    public string BestMoveOnlySuspensionHint => FormatSuspensionHint(EffectivePolicy.BestMoveOnlyControl);
    public bool HasBestMoveOnlySuspensionHint => !string.IsNullOrEmpty(BestMoveOnlySuspensionHint);

    public bool IsThreatArrowInteractive => EffectivePolicy.ShowThreatArrowControl.IsInteractive;
    public bool IsThreatArrowSuspended => EffectivePolicy.ShowThreatArrowControl.IsSuspended;
    public string ThreatArrowSuspensionHint => FormatSuspensionHint(EffectivePolicy.ShowThreatArrowControl);
    public bool HasThreatArrowSuspensionHint => !string.IsNullOrEmpty(ThreatArrowSuspensionHint);

    public bool IsArrowThemeInteractive => EffectivePolicy.ArrowThemeControl.IsInteractive;
    public bool IsArrowOpacityInteractive => EffectivePolicy.ArrowOpacityControl.IsInteractive;
    public bool IsArrowsChildSuspended => EffectivePolicy.ArrowThemeControl.IsSuspended;
    public string ArrowsChildSuspensionHint => FormatSuspensionHint(EffectivePolicy.ArrowThemeControl);
    public bool HasArrowsChildSuspensionHint => !string.IsNullOrEmpty(ArrowsChildSuspensionHint);

    public bool IsEnginePresetInteractive => EffectivePolicy.EnginePresetControl.IsInteractive;
    public bool IsEngineDepthInteractive => EffectivePolicy.EngineDepthControl.IsInteractive;
    public bool IsEngineMoveTimeInteractive => EffectivePolicy.EngineMoveTimeControl.IsInteractive;
    public bool IsEngineMultiPvInteractive => EffectivePolicy.EngineMultiPvControl.IsInteractive;
    public bool IsEngineBulletSuspended => EffectivePolicy.EnginePresetControl.IsSuspended;
    public string EngineBulletSuspensionHint => FormatSuspensionHint(EffectivePolicy.EnginePresetControl);
    public bool HasEngineBulletSuspensionHint => !string.IsNullOrEmpty(EngineBulletSuspensionHint);

    public bool IsEngineLimitStrengthInteractive => EffectivePolicy.EngineLimitStrengthControl.IsInteractive;
    public bool IsEngineUciEloInteractive => EffectivePolicy.EngineUciEloControl.IsInteractive;
    public bool IsEngineSkillLevelInteractive => EffectivePolicy.EngineSkillLevelControl.IsInteractive;
    public bool IsSkillProfileControlsSuspended => EffectivePolicy.EngineUciEloControl.IsSuspended;
    public string SkillProfileSuspensionHint => FormatSuspensionHint(EffectivePolicy.EngineUciEloControl);
    public bool HasSkillProfileSuspensionHint => !string.IsNullOrEmpty(SkillProfileSuspensionHint);

    // --- Stockfish Engine & Intelligence Settings (v1.2.0 + v2.0.0) ---

    [ObservableProperty]
    private string _enginePreset = "balanced";

    [ObservableProperty]
    private int _engineThreads = DefaultThreads;

    [ObservableProperty]
    private int _engineHashMb = DefaultHashMb;

    [ObservableProperty]
    private int _engineDepth = DefaultDepth;

    [ObservableProperty]
    private int _engineMoveTimeMs = DefaultMoveTimeMs;

    [ObservableProperty]
    private int _engineMultiPv = DefaultMultiPv;

    [ObservableProperty]
    private int _maxRecommendedThreads = 16;

    [ObservableProperty]
    private string _engineSkillProfile = KazakSettings.DefaultSkillProfile;

    [ObservableProperty]
    private bool _engineLimitStrength;

    [ObservableProperty]
    private int _engineUciElo = KazakSettings.DefaultUciElo;

    [ObservableProperty]
    private int _engineSkillLevel = KazakSettings.DefaultSkillLevel;

    public bool IsPresetFast => string.Equals(EnginePreset, "fast", StringComparison.OrdinalIgnoreCase);
    public bool IsPresetBalanced => string.Equals(EnginePreset, "balanced", StringComparison.OrdinalIgnoreCase);
    public bool IsPresetDeep => string.Equals(EnginePreset, "deep", StringComparison.OrdinalIgnoreCase);
    public bool IsPresetCustom => string.Equals(EnginePreset, "custom", StringComparison.OrdinalIgnoreCase);

    public bool IsSkillBeginner => string.Equals(EngineSkillProfile, KazakSettings.SkillProfileBeginner, StringComparison.OrdinalIgnoreCase);
    public bool IsSkillClub => string.Equals(EngineSkillProfile, KazakSettings.SkillProfileClub, StringComparison.OrdinalIgnoreCase);
    public bool IsSkillMaster => string.Equals(EngineSkillProfile, KazakSettings.SkillProfileMaster, StringComparison.OrdinalIgnoreCase);
    public bool IsSkillGm => string.Equals(EngineSkillProfile, KazakSettings.SkillProfileGm, StringComparison.OrdinalIgnoreCase);
    public bool IsSkillMax => string.Equals(EngineSkillProfile, KazakSettings.SkillProfileMax, StringComparison.OrdinalIgnoreCase);
    public bool IsSkillCustom => string.Equals(EngineSkillProfile, KazakSettings.SkillProfileCustom, StringComparison.OrdinalIgnoreCase);

    public string EngineSummaryText
    {
        get
        {
            if (EffectivePolicy.EffectiveBulletMode)
            {
                return $"{L["ToggleBulletMode"]} • {EffectivePolicy.EffectiveEngineOptions.EffectiveThreads} {L["EngineThreadsUnit"]} • {EffectivePolicy.EffectiveEngineOptions.EffectiveHashMb} MB • d{EffectivePolicy.EffectiveEngineOptions.EffectiveDepth}";
            }

            var presetLabel = EnginePreset switch
            {
                "fast" => L["EnginePresetFast"],
                "deep" => L["EnginePresetDeep"],
                "custom" => L["EnginePresetCustom"],
                _ => L["EnginePresetBalanced"]
            };
            return $"{presetLabel} • {EngineThreads} {L["EngineThreadsUnit"]} • {EngineHashMb} MB • d{EngineDepth}";
        }
    }

    public string EngineThreadsHintText =>
        $"{L["EngineThreadsRecommendedPrefix"]} {MaxRecommendedThreads} {L["EngineThreadsUnit"]}";

    // --- In-App Auto-Updater (v1.5.0: corner "Reset to update") ---

    [ObservableProperty]
    private bool _isCheckingForUpdate;

    [ObservableProperty]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    private bool _isInstallingUpdate;

    [ObservableProperty]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private bool _isUpToDate;

    [ObservableProperty]
    private bool _hasUpdateError;

    [ObservableProperty]
    private bool _hasOpenedReleasePage;

    [ObservableProperty]
    private string _availableUpdateVersion = string.Empty;

    [ObservableProperty]
    private double _updateDownloadProgress;

    [ObservableProperty]
    private bool _isUpdateProgressIndeterminate = true;

    [ObservableProperty]
    private string _updateErrorDetail = string.Empty;

    public string CurrentAppVersionText => $"v{_appUpdater.CurrentVersion}";

    public bool CanTriggerResetToUpdate => !IsCheckingForUpdate && !IsDownloadingUpdate && !IsInstallingUpdate;

    public bool ShowUpdateActionButton => IsUpdateAvailable || IsDownloadingUpdate || IsInstallingUpdate || HasUpdateError;

    public bool ShowUpdateProgressBar => IsDownloadingUpdate;

    public string UpdateButtonText
    {
        get
        {
            if (IsCheckingForUpdate)
                return L["BtnResetToUpdateChecking"];
            if (IsDownloadingUpdate)
            {
                return !IsUpdateProgressIndeterminate && UpdateDownloadProgress > 0
                    ? $"{L["BtnResetToUpdateDownloading"]} {Math.Round(UpdateDownloadProgress):0}%"
                    : L["BtnResetToUpdateDownloading"];
            }
            if (IsInstallingUpdate)
                return L["BtnResetToUpdateInstalling"];
            if (IsUpdateAvailable && !string.IsNullOrWhiteSpace(AvailableUpdateVersion))
                return $"{L["BtnResetToUpdate"]} · v{AvailableUpdateVersion}";
            return L["BtnResetToUpdate"];
        }
    }

    public string UpdateStatusText
    {
        get
        {
            if (IsCheckingForUpdate)
                return L["UpdateStatusChecking"];
            if (IsDownloadingUpdate)
                return L["UpdateStatusDownloading"];
            if (IsInstallingUpdate)
                return L["UpdateStatusLaunching"];
            if (HasUpdateError)
                return string.IsNullOrWhiteSpace(UpdateErrorDetail)
                    ? L["UpdateStatusError"]
                    : $"{L["UpdateStatusError"]}: {UpdateErrorDetail}";
            if (HasOpenedReleasePage)
                return L["UpdateStatusOpenedRelease"];
            if (IsUpdateAvailable && !string.IsNullOrWhiteSpace(AvailableUpdateVersion))
                return L["UpdateStatusAvailable"];
            if (IsUpToDate)
                return L["UpdateStatusUpToDate"];
            return string.Empty;
        }
    }

    public bool ShowUpdateStatusText => !string.IsNullOrWhiteSpace(UpdateStatusText);

    // --- Analysis / Eval / Compact Hint ---

    [ObservableProperty]
    private bool _hasAnalysis;

    [ObservableProperty]
    private string _evalScoreText = "0.00";

    [ObservableProperty]
    private double _whiteAdvantagePercent = 50.0;

    public string EvalAdvantageLabel
    {
        get
        {
            if (!HasAnalysis)
                return string.Empty;
            if (WhiteAdvantagePercent >= 54.0)
                return L["HeroEvalWhiteEdge"];
            if (WhiteAdvantagePercent <= 46.0)
                return L["HeroEvalBlackEdge"];
            return L["HeroEvalBalanced"];
        }
    }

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

    [ObservableProperty]
    private bool _hasThreatMove;

    [ObservableProperty]
    private string _threatMoveText = string.Empty;

    public bool ShowThreatMoveBadge => HasThreatMove && EffectivePolicy.EffectiveShowThreatArrow;

    // --- Opening Book / ECO Display (v1.2.0) ---

    [ObservableProperty]
    private bool _hasOpening;

    [ObservableProperty]
    private bool _hasOpeningEco;

    [ObservableProperty]
    private string _openingEcoCode = string.Empty;

    [ObservableProperty]
    private string _openingName = string.Empty;

    [ObservableProperty]
    private string _openingDisplayText = string.Empty;

    [ObservableProperty]
    private bool _isInOpeningBook;

    public string OpeningBookStatusLabel =>
        !HasOpening ? string.Empty : (IsInOpeningBook ? L["OpeningInBook"] : L["OpeningOutOfBook"]);

    // --- Post-Game Review Summary (v1.2.0) ---

    [ObservableProperty]
    private bool _isReviewPanelOpen;

    [ObservableProperty]
    private string _reviewScope = "current";

    [ObservableProperty]
    private GameReviewSummary? _currentReview;

    [ObservableProperty]
    private GameReviewSummary? _lastReview;

    [ObservableProperty]
    private string? _lastCopiedFen;

    public bool IsReviewCurrentScope => !IsReviewLastScope;
    public bool IsReviewLastScope => string.Equals(ReviewScope, "last", StringComparison.OrdinalIgnoreCase) && HasLastReview;
    public bool HasLastReview => LastReview != null && (LastReview.UserMovesCount > 0 || LastReview.LiveMoves.Count > 0);
    public bool HasReviewMovesBadge => CurrentReview != null && (CurrentReview.UserMovesCount > 0 || CurrentReview.LiveMoves.Count > 0);
    public string ReviewBadgeCountText =>
        CurrentReview != null
            ? Math.Max(CurrentReview.UserMovesCount, (CurrentReview.LiveMoves.Count + 1) / 2).ToString(CultureInfo.InvariantCulture)
            : "0";
    public GameReviewSummary? ActiveReview => IsReviewLastScope ? LastReview : CurrentReview;
    public bool HasActiveReviewMoves => ActiveReview != null && (ActiveReview.UserMovesCount > 0 || ActiveReview.LiveMoves.Count > 0);
    public string ActiveReviewAccuracyText =>
        ActiveReview != null ? $"{ActiveReview.UserAccuracyPercent.ToString("0.0", CultureInfo.InvariantCulture)}%" : "0.0%";
    public string ActiveReviewAcplText =>
        ActiveReview != null ? ActiveReview.AverageCentipawnLoss.ToString("0.0", CultureInfo.InvariantCulture) : "0.0";
    public string ActiveReviewMovesCountText =>
        ActiveReview != null ? ActiveReview.UserMovesCount.ToString(CultureInfo.InvariantCulture) : "0";
    public bool HasActiveReviewOpening =>
        ActiveReview?.Opening != null &&
        (!string.IsNullOrWhiteSpace(ActiveReview.Opening.Eco) || !string.IsNullOrWhiteSpace(ActiveReview.Opening.Name));
    public string ActiveReviewOpeningEco => ActiveReview?.Opening?.Eco?.Trim().ToUpperInvariant() ?? string.Empty;
    public string ActiveReviewOpeningName => ActiveReview?.Opening?.Name?.Trim() ?? string.Empty;
    public MoveClassificationCounts ActiveReviewCounts => ActiveReview?.Counts ?? new MoveClassificationCounts();
    public bool HasActiveReviewKeyMoments => ActiveReviewKeyMoments.Count > 0;

    // --- Debug log ---

    [ObservableProperty]
    private string _logText = string.Empty;

    [ObservableProperty]
    private bool _hasLogLines;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_options.AutoStartBackend)
        {
            var alreadyReachable = await _apiClient.IsReachableAsync(cancellationToken).ConfigureAwait(false);
            if (alreadyReachable)
            {
                await _processManager.StartOrAttachAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var ready = await EnsureStockfishReadyForStartAsync(cancellationToken).ConfigureAwait(false);
                if (ready)
                {
                    await _processManager.StartOrAttachAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }

        await PollOnceAsync(cancellationToken).ConfigureAwait(false);
        if (_hubClient != null)
        {
            _ = TryEnsureHubConnectedAsync(cancellationToken);
        }
        StartPolling();

        if (_autoCheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesSilentlyAsync();
        }
    }

    private async Task TryEnsureHubConnectedAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _hubClient == null || _hubClient.IsConnected)
            return;

        if (Interlocked.CompareExchange(ref _hubConnectInFlight, 1, 0) != 0)
            return;

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeCts.Token);
            await _hubClient.StartAsync(BackendUrl, linked.Token).ConfigureAwait(false);
        }
        catch
        {
            // Fallback to REST polling seamlessly.
        }
        finally
        {
            Interlocked.Exchange(ref _hubConnectInFlight, 0);
        }
    }

    private void OnHubAnalysisReceived(AnalysisResult result)
    {
        if (_disposed || result == null)
            return;

        var revAtArrival = Interlocked.Read(ref _settingsRevision);
        _marshalToUi(() =>
        {
            if (_disposed)
                return;

            ApplyAnalysis(result);

            if (result.Settings != null && CanApplyRemoteSettings(revAtArrival))
            {
                _hasLoadedRemoteSettings = true;
                ApplySettingsFromRemote(result.Settings);
            }
        });
    }

    private void OnHubSettingsReceived(KazakSettings remote)
    {
        if (_disposed || remote == null)
            return;

        var revAtArrival = Interlocked.Read(ref _settingsRevision);
        _marshalToUi(() =>
        {
            if (_disposed || !CanApplyRemoteSettings(revAtArrival))
                return;

            _hasLoadedRemoteSettings = true;
            ClearSyncMessage();
            ApplySettingsFromRemote(remote);
        });
    }

    private void OnHubReviewSummaryReceived(GameReviewSummary summary)
    {
        if (_disposed || summary == null)
            return;

        _marshalToUi(() =>
        {
            if (_disposed)
                return;

            ApplyReviewSummaries(summary, LastReview);
        });
    }

    private void OnHubBatchReviewProgressReceived(BatchReviewProgressDto progress)
    {
        if (_disposed || progress == null)
            return;

        _marshalToUi(() =>
        {
            if (_disposed)
                return;

            ReviewWorkspace.ApplyBatchReviewProgress(progress);
            SavedGames.ApplyBatchReviewProgress(progress);
        });
    }

    private void OnSavedGameOpenRequested(string gameId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(gameId))
            return;

        _ = OpenGameInReviewAsync(gameId);
    }

    /// <summary>
    /// Switches to Tab 2 (Review Board) and loads the requested archived game without dropping live state.
    /// </summary>
    public async Task OpenGameInReviewAsync(string gameId, CancellationToken cancellationToken = default)
    {
        if (_disposed || string.IsNullOrWhiteSpace(gameId))
            return;

        var trimmedId = gameId.Trim();
        Interlocked.Increment(ref _suppressAutoLoadReviewOnTabSwitch);
        try
        {
            _marshalToUi(() =>
            {
                if (!_disposed)
                {
                    if (ActiveTab != WorkspaceTab.ReviewBoard)
                    {
                        _returnTabAfterReview = ActiveTab;
                    }

                    IsReviewTabVisible = true;
                    ActiveTab = WorkspaceTab.ReviewBoard;
                }
            });
        }
        finally
        {
            Interlocked.Decrement(ref _suppressAutoLoadReviewOnTabSwitch);
        }

        CancellationTokenSource requestCts;
        lock (_reviewLoadGate)
        {
            CancelAndDisposeReviewLoadCtsLocked();
            requestCts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token, cancellationToken)
                : CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _reviewLoadCts = requestCts;
        }

        try
        {
            var detail = await _apiClient.GetArchivedGameDetailAsync(trimmedId, requestCts.Token).ConfigureAwait(false);
            detail ??= TryBuildFallbackDetailFromActiveReview(trimmedId);
            if (detail == null || requestCts.IsCancellationRequested || _disposed)
                return;

            _marshalToUi(() =>
            {
                if (!_disposed && !requestCts.IsCancellationRequested)
                {
                    ReviewWorkspace.LoadGame(detail);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer open request or shutdown.
        }
        catch
        {
            // Keep review workspace responsive even if backend is transiently unreachable.
        }
        finally
        {
            lock (_reviewLoadGate)
            {
                if (ReferenceEquals(_reviewLoadCts, requestCts))
                {
                    _reviewLoadCts = null;
                }
            }

            requestCts.Dispose();
        }
    }

    private async Task TriggerSavedGamesRefreshOnTabActivatedAsync()
    {
        if (_disposed || SavedGames.IsLoading)
            return;

        if (Interlocked.CompareExchange(ref _savedGamesTabLoadInFlight, 1, 0) != 0)
            return;

        try
        {
            await SavedGames.LoadGamesAsync(_lifetimeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown or superseded load.
        }
        catch
        {
            // SavedGamesViewModel surfaces any load error cleanly in its own state.
        }
        finally
        {
            Interlocked.Exchange(ref _savedGamesTabLoadInFlight, 0);
        }
    }

    private async Task AutoLoadMostRecentGameIfEmptyAsync()
    {
        if (_disposed || ReviewWorkspace.HasLoadedGame)
            return;

        if (Interlocked.CompareExchange(ref _reviewAutoLoadInFlight, 1, 0) != 0)
            return;

        CancellationTokenSource requestCts;
        lock (_reviewLoadGate)
        {
            if (_reviewLoadCts != null && !_reviewLoadCts.IsCancellationRequested)
            {
                Interlocked.Exchange(ref _reviewAutoLoadInFlight, 0);
                return;
            }

            requestCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _reviewLoadCts = requestCts;
        }

        try
        {
            var recent = await _apiClient.GetArchivedGamesAsync(limit: 1, cancellationToken: requestCts.Token).ConfigureAwait(false);
            if (_disposed || requestCts.IsCancellationRequested || ReviewWorkspace.HasLoadedGame)
                return;

            var latestId = recent?.FirstOrDefault()?.GameId;
            if (string.IsNullOrWhiteSpace(latestId))
                return;

            var detail = await _apiClient.GetArchivedGameDetailAsync(latestId, requestCts.Token).ConfigureAwait(false);
            if (detail == null || _disposed || requestCts.IsCancellationRequested || ReviewWorkspace.HasLoadedGame)
                return;

            _marshalToUi(() =>
            {
                if (!_disposed && !requestCts.IsCancellationRequested && !ReviewWorkspace.HasLoadedGame)
                {
                    ReviewWorkspace.LoadGame(detail);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by explicit game selection or shutdown.
        }
        catch
        {
            // Keep clean empty/import-PGN state when archive is empty or backend is offline.
        }
        finally
        {
            lock (_reviewLoadGate)
            {
                if (ReferenceEquals(_reviewLoadCts, requestCts))
                {
                    _reviewLoadCts = null;
                }
            }

            requestCts.Dispose();
            Interlocked.Exchange(ref _reviewAutoLoadInFlight, 0);
        }
    }

    private void CancelAndDisposeReviewLoadCtsLocked()
    {
        if (_reviewLoadCts == null)
            return;

        try
        {
            _reviewLoadCts.Cancel();
        }
        catch
        {
            // Ignore disposal races.
        }
        finally
        {
            _reviewLoadCts.Dispose();
            _reviewLoadCts = null;
        }
    }

    private void OnHubConnectionStateChanged(bool connected)
    {
        if (_disposed)
            return;

        _marshalToUi(() =>
        {
            if (_disposed)
                return;

            IsSignalRConnected = connected;
            OnPropertyChanged(nameof(ActivePollInterval));
            OnPropertyChanged(nameof(LiveSyncModeTooltip));
            WakePollLoop();
        });
    }

    private bool CanApplyRemoteSettings(long expectedRevision) =>
        Volatile.Read(ref _inFlightSettingsSaves) == 0 &&
        Volatile.Read(ref _pendingDebouncedSaves) == 0 &&
        !_hasPendingLocalSettings &&
        Interlocked.Read(ref _settingsRevision) == expectedRevision;

    private void WakePollLoop()
    {
        lock (_pollWakeGate)
        {
            try
            {
                _pollWakeCts?.Cancel();
            }
            catch
            {
                // Ignore if already disposed.
            }
        }
    }

    public async Task CheckForUpdatesSilentlyAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
            return;

        CancellationTokenSource? linkedCts = null;
        var lockAcquired = false;
        try
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeCts.Token);
            if (!await _updateLock.WaitAsync(0, linkedCts.Token).ConfigureAwait(false))
                return;
            lockAcquired = true;
            _silentUpdateCts = linkedCts;

            var result = await _appUpdater.CheckForUpdateAsync(linkedCts.Token).ConfigureAwait(false);
            if (!result.Success || _disposed || linkedCts.IsCancellationRequested)
                return;

            _marshalToUi(() =>
            {
                if (_disposed)
                    return;
                _cachedUpdateCheck = result;
                IsUpdateAvailable = result.IsUpdateAvailable;
                AvailableUpdateVersion = result.IsUpdateAvailable && !string.IsNullOrWhiteSpace(result.LatestVersion)
                    ? result.LatestVersion
                    : string.Empty;
                IsUpToDate = !result.IsUpdateAvailable;
                HasUpdateError = false;
                UpdateErrorDetail = string.Empty;
                NotifyUpdaterProperties();
            });
        }
        catch (OperationCanceledException)
        {
            // Ignore on shutdown or when user explicitly triggers Reset to update.
        }
        catch (ObjectDisposedException)
        {
            // Ignore on shutdown.
        }
        catch
        {
            // Silent startup check must never disturb chess workflow.
        }
        finally
        {
            if (linkedCts != null && ReferenceEquals(_silentUpdateCts, linkedCts))
            {
                _silentUpdateCts = null;
            }
            if (lockAcquired)
            {
                SafeReleaseUpdateLock();
            }
            linkedCts?.Dispose();
        }
    }

    [RelayCommand]
    private async Task ResetToUpdateAsync()
    {
        if (_disposed)
            return;

        // Deduplicate rapid double-clicks on "Reset to update" while never dropping clicks during a silent startup check.
        if (Interlocked.CompareExchange(ref _isManualUpdateInFlight, 1, 0) != 0)
            return;

        CancellationTokenSource? cts = null;
        var lockAcquired = false;
        try
        {
            // If a background silent startup check is holding the lock, cancel it so the explicit click takes over immediately.
            try
            {
                _silentUpdateCts?.Cancel();
            }
            catch
            {
                // Ignore if already disposed/completed.
            }

            cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _updateCts = cts;
            var token = cts.Token;

            await _updateLock.WaitAsync(token).ConfigureAwait(false);
            lockAcquired = true;
            UpdateCheckResult? check = _cachedUpdateCheck is { Success: true, IsUpdateAvailable: true }
                ? _cachedUpdateCheck
                : null;

            if (check == null)
            {
                _marshalToUi(() =>
                {
                    IsCheckingForUpdate = true;
                    HasUpdateError = false;
                    HasOpenedReleasePage = false;
                    IsUpToDate = false;
                    UpdateErrorDetail = string.Empty;
                    NotifyUpdaterProperties();
                });

                check = await _appUpdater.CheckForUpdateAsync(token).ConfigureAwait(false);

                _marshalToUi(() =>
                {
                    IsCheckingForUpdate = false;
                    NotifyUpdaterProperties();
                });
            }

            if (!check.Success)
            {
                _marshalToUi(() =>
                {
                    HasUpdateError = true;
                    IsUpdateAvailable = false;
                    IsUpToDate = false;
                    UpdateErrorDetail = check.ErrorMessage ?? string.Empty;
                    NotifyUpdaterProperties();
                });
                AppendLogLine($"[Updater] Check failed: {check.ErrorMessage}");
                return;
            }

            _cachedUpdateCheck = check;

            if (!check.IsUpdateAvailable)
            {
                _marshalToUi(() =>
                {
                    IsUpdateAvailable = false;
                    IsUpToDate = true;
                    HasUpdateError = false;
                    HasOpenedReleasePage = false;
                    AvailableUpdateVersion = string.Empty;
                    UpdateErrorDetail = string.Empty;
                    NotifyUpdaterProperties();
                });
                AppendLogLine($"[Updater] Already up to date (v{check.CurrentVersion}).");
                return;
            }

            _marshalToUi(() =>
            {
                IsUpdateAvailable = true;
                IsUpToDate = false;
                HasUpdateError = false;
                HasOpenedReleasePage = false;
                AvailableUpdateVersion = check.LatestVersion ?? string.Empty;
                NotifyUpdaterProperties();
            });

            if (!_appUpdater.IsWindowsPlatform || string.IsNullOrWhiteSpace(check.DownloadUrl))
            {
                var opened = _appUpdater.OpenReleasesPage(check.ReleaseNotesUrl);
                _marshalToUi(() =>
                {
                    if (opened)
                    {
                        HasOpenedReleasePage = true;
                        HasUpdateError = false;
                    }
                    else
                    {
                        HasUpdateError = true;
                        UpdateErrorDetail = L["UpdateStatusNoInstaller"];
                    }
                    NotifyUpdaterProperties();
                });
                return;
            }

            _marshalToUi(() =>
            {
                IsDownloadingUpdate = true;
                UpdateDownloadProgress = 0;
                IsUpdateProgressIndeterminate = true;
                NotifyUpdaterProperties();
            });

            var progress = new Progress<double>(pct =>
            {
                _marshalToUi(() =>
                {
                    IsUpdateProgressIndeterminate = false;
                    UpdateDownloadProgress = Math.Clamp(pct, 0, 100);
                    NotifyUpdaterProperties();
                });
            });

            var download = await _appUpdater.DownloadInstallerAsync(check, progress, token).ConfigureAwait(false);
            if (!download.Success || string.IsNullOrWhiteSpace(download.InstallerPath))
            {
                _cachedUpdateCheck = null;
                _marshalToUi(() =>
                {
                    IsDownloadingUpdate = false;
                    HasUpdateError = true;
                    UpdateErrorDetail = download.ErrorMessage ?? string.Empty;
                    NotifyUpdaterProperties();
                });
                AppendLogLine($"[Updater] Download failed: {download.ErrorMessage}");
                return;
            }

            _marshalToUi(() =>
            {
                IsDownloadingUpdate = false;
                IsInstallingUpdate = true;
                UpdateDownloadProgress = 100;
                IsUpdateProgressIndeterminate = false;
                NotifyUpdaterProperties();
            });

            AppendLogLine($"[Updater] Downloaded installer to {download.InstallerPath}. Stopping local backend and launching in-place update...");

            if (_processManager.CanStop)
            {
                try
                {
                    await _processManager.StopOwnedAsync(token).ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort shutdown; Inno Setup also uses /CLOSEAPPLICATIONS.
                }
            }

            var launched = _appUpdater.LaunchInstallerInPlace(download.InstallerPath);
            if (!launched)
            {
                _marshalToUi(() =>
                {
                    IsInstallingUpdate = false;
                    HasUpdateError = true;
                    UpdateErrorDetail = "Could not launch the downloaded installer.";
                    NotifyUpdaterProperties();
                });
                AppendLogLine("[Updater] Failed to launch downloaded installer.");
                return;
            }

            _marshalToUi(() => _requestAppShutdown());
        }
        catch (OperationCanceledException)
        {
            if (!_disposed)
            {
                _marshalToUi(() =>
                {
                    IsCheckingForUpdate = false;
                    IsDownloadingUpdate = false;
                    IsInstallingUpdate = false;
                    NotifyUpdaterProperties();
                });
            }
        }
        catch (ObjectDisposedException)
        {
            // Ignore on shutdown.
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                _marshalToUi(() =>
                {
                    IsCheckingForUpdate = false;
                    IsDownloadingUpdate = false;
                    IsInstallingUpdate = false;
                    HasUpdateError = true;
                    UpdateErrorDetail = ex.Message;
                    NotifyUpdaterProperties();
                });
                AppendLogLine($"[Updater] Unexpected error: {ex.Message}");
            }
        }
        finally
        {
            if (cts != null && ReferenceEquals(_updateCts, cts))
            {
                _updateCts = null;
            }
            if (lockAcquired)
            {
                SafeReleaseUpdateLock();
            }
            cts?.Dispose();
            Interlocked.Exchange(ref _isManualUpdateInFlight, 0);
        }
    }

    private void SafeReleaseUpdateLock()
    {
        try
        {
            _updateLock.Release();
        }
        catch (ObjectDisposedException)
        {
            // Ignore if ViewModel was disposed while an update request was in flight.
        }
    }

    public async Task<bool> EnsureStockfishReadyForStartAsync(CancellationToken cancellationToken = default)
    {
        if (_stockfishProvisioner.FindExistingBinary(_options.RepoRoot) != null)
        {
            return true;
        }

        return await RunStockfishProvisioningAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RunStockfishProvisioningAsync(CancellationToken cancellationToken = default)
    {
        await _provisionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _marshalToUi(() =>
            {
                IsProvisioningStockfish = true;
                HasProvisioningError = false;
                ProvisioningErrorText = string.Empty;
                ProvisioningProgress = 0;
                IsProvisioningIndeterminate = true;
                ProvisioningStatusText = L["ProvisionChecking"];
            });

            var progress = new Progress<StockfishProvisionProgress>(p =>
            {
                _marshalToUi(() =>
                {
                    ProvisioningStatusText = FormatProvisioningStage(p);
                    if (p.Percentage.HasValue)
                    {
                        IsProvisioningIndeterminate = false;
                        ProvisioningProgress = Math.Clamp(p.Percentage.Value, 0, 100);
                    }
                    else
                    {
                        IsProvisioningIndeterminate = true;
                    }
                });
            });

            var result = await _stockfishProvisioner
                .EnsureProvisionedAsync(_options.RepoRoot, progress, cancellationToken)
                .ConfigureAwait(false);

            _marshalToUi(() =>
            {
                IsProvisioningStockfish = false;
                if (result.Success)
                {
                    HasProvisioningError = false;
                    ProvisioningErrorText = string.Empty;
                    ProvisioningProgress = 100;
                    IsProvisioningIndeterminate = false;
                    if (result.WasDownloaded && !string.IsNullOrWhiteSpace(result.EnginePath))
                    {
                        AppendLogLine($"[Desktop] Stockfish 17 provisioned at: {result.EnginePath}");
                    }
                }
                else
                {
                    HasProvisioningError = true;
                    ProvisioningStatusText = L["ProvisionFailed"];
                    ProvisioningErrorText = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? L["ProvisionFailed"]
                        : result.ErrorMessage;
                    AppendLogLine($"[Desktop] Stockfish provisioning failed: {ProvisioningErrorText}");
                }
            });

            return result.Success;
        }
        catch (OperationCanceledException)
        {
            _marshalToUi(() => IsProvisioningStockfish = false);
            return false;
        }
        catch (Exception ex)
        {
            _marshalToUi(() =>
            {
                IsProvisioningStockfish = false;
                HasProvisioningError = true;
                ProvisioningStatusText = L["ProvisionFailed"];
                ProvisioningErrorText = ex.Message;
            });
            return false;
        }
        finally
        {
            _provisionLock.Release();
        }
    }

    private string FormatProvisioningStage(StockfishProvisionProgress progress)
    {
        var baseText = progress.Stage switch
        {
            "checking" => L["ProvisionChecking"],
            "downloading" => L["ProvisionDownloading"],
            "extracting" => L["ProvisionExtracting"],
            "verifying" => L["ProvisionVerifying"],
            "fallback" => L["ProvisionFallback"],
            "failed" => L["ProvisionFailed"],
            _ => L["ProvisionDownloading"]
        };

        if (progress.Stage == "downloading" && progress.Percentage is > 0)
        {
            return $"{baseText} ({Math.Round(progress.Percentage.Value):0}%)";
        }

        return baseText;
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
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                CancellationTokenSource wakeCts;
                lock (_pollWakeGate)
                {
                    _pollWakeCts?.Dispose();
                    _pollWakeCts = new CancellationTokenSource();
                    wakeCts = _pollWakeCts;
                }

                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, wakeCts.Token);
                var delay = ActivePollInterval;
                var wokeEarly = false;
                try
                {
                    await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // SignalR connection state changed -> restart delay with updated interval (3000ms <-> 750ms).
                    wokeEarly = true;
                }

                if (cancellationToken.IsCancellationRequested)
                    break;

                if (!wokeEarly)
                {
                    await PollOnceAsync(cancellationToken).ConfigureAwait(false);
                }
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

        if (isOnline && _hubClient != null && !_hubClient.IsConnected)
        {
            _ = TryEnsureHubConnectedAsync(cancellationToken);
        }

        KazakSettings? fetchedSettings = null;
        var pushedPending = false;
        AnalysisResult? latest = null;
        GameReviewSummary? fetchedCurrentReview = null;
        GameReviewSummary? fetchedLastReview = null;
        var polledReview = false;

        if (isOnline)
        {
            var idleLocalSettings =
                Volatile.Read(ref _inFlightSettingsSaves) == 0 &&
                Volatile.Read(ref _pendingDebouncedSaves) == 0;

            if (_hasPendingLocalSettings && idleLocalSettings)
            {
                var snapshot = BuildSettingsSnapshot();
                var saved = await _apiClient.PutSettingsAsync(snapshot, cancellationToken).ConfigureAwait(false);
                if (saved != null)
                {
                    pushedPending = true;
                    fetchedSettings = saved;
                }
            }

            latest = await _apiClient.GetLatestAnalysisAsync(cancellationToken).ConfigureAwait(false);

            // QA Bug #3 fix: keep external /api/settings changes synced even while /api/analyze/latest returns 204 No Content.
            if (!pushedPending && !_hasPendingLocalSettings && idleLocalSettings && (!_hasLoadedRemoteSettings || latest?.Settings == null))
            {
                fetchedSettings = await _apiClient.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
            }

            if (IsReviewPanelOpen || latest != null)
            {
                polledReview = true;
                fetchedCurrentReview = await _apiClient.GetCurrentReviewAsync(cancellationToken).ConfigureAwait(false);
                fetchedLastReview = await _apiClient.GetLastReviewAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        _marshalToUi(() =>
        {
            IsBackendOnline = isOnline;
            IsStockfishAlive = status?.StockfishAlive ?? false;
            IsExtensionConnected = status?.Extension?.Connected ?? false;

            var extVersion = status?.EffectiveExtensionVersion;
            ConnectedExtensionVersion = extVersion;
            IsExtensionOutdated = IsExtensionConnected &&
                _browserLauncher.IsExtensionOutdated(extVersion, _appUpdater.CurrentVersion);
            if (IsBrowserAssistantOpen)
                RefreshBrowserDiagnostics();

            var reportedCores = status?.Engine?.LogicalCores ?? status?.LogicalCores ?? 0;
            if (reportedCores > 0)
            {
                var clampedCores = Math.Clamp(reportedCores, 1, 64);
                if (MaxRecommendedThreads != clampedCores)
                {
                    MaxRecommendedThreads = clampedCores;
                    OnPropertyChanged(nameof(EngineThreadsHintText));
                }
            }

            var canApplyRemoteSettings =
                Volatile.Read(ref _inFlightSettingsSaves) == 0 &&
                Volatile.Read(ref _pendingDebouncedSaves) == 0 &&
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

            if (polledReview)
            {
                ApplyReviewSummaries(fetchedCurrentReview, fetchedLastReview);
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
        BulletMode = BulletMode,
        ShowThreatArrow = ShowThreatArrow,
        ArrowTheme = KazakSettings.NormalizeArrowTheme(ArrowTheme),
        ArrowOpacity = KazakSettings.NormalizeArrowOpacity(ArrowOpacity),
        BackendPort = KazakSettings.NormalizeBackendPort(BackendPort),
        EnginePreset = KazakSettings.NormalizeEnginePreset(EnginePreset) ?? KazakSettings.DefaultPreset,
        EngineThreads = Math.Clamp(EngineThreads, KazakSettings.MinThreads, KazakSettings.MaxThreads),
        EngineHashMb = Math.Clamp(EngineHashMb, KazakSettings.MinHashMb, KazakSettings.MaxHashMb),
        EngineDepth = Math.Clamp(EngineDepth, KazakSettings.MinDepth, KazakSettings.MaxDepth),
        EngineMoveTimeMs = Math.Clamp(EngineMoveTimeMs, KazakSettings.MinMoveTimeMs, KazakSettings.MaxMoveTimeMs),
        EngineMultiPv = Math.Clamp(EngineMultiPv, KazakSettings.MinMultiPv, KazakSettings.MaxMultiPv),
        EngineSkillProfile = KazakSettings.NormalizeSkillProfileOrDefault(EngineSkillProfile),
        EngineLimitStrength = EngineLimitStrength,
        EngineUciElo = Math.Clamp(EngineUciElo, KazakSettings.MinUciElo, KazakSettings.MaxUciElo),
        EngineSkillLevel = Math.Clamp(EngineSkillLevel, KazakSettings.MinSkillLevel, KazakSettings.MaxSkillLevel)
    };

    public void ApplySettingsFromRemote(KazakSettings remote)
    {
        if (remote == null)
            return;

        using var _ = BeginRemoteSettingsSuppression();

        ShowArrows = remote.ShowArrows;
        BestMoveOnly = remote.BestMoveOnly;
        CompactHint = remote.CompactHint;
        BrilliantMode = remote.BrilliantMode;
        DebugLog = remote.DebugLog;
        BulletMode = remote.BulletMode;
        ShowThreatArrow = remote.ShowThreatArrow;
        ArrowTheme = KazakSettings.NormalizeArrowTheme(remote.ArrowTheme);
        ArrowOpacity = KazakSettings.NormalizeArrowOpacity(remote.ArrowOpacity);

        var normPort = KazakSettings.NormalizeBackendPort(remote.BackendPort);
        BackendPort = normPort;
        BackendPortText = normPort.ToString(CultureInfo.InvariantCulture);

        var preset = KazakSettings.NormalizeEnginePreset(remote.EnginePreset) ?? KazakSettings.DefaultPreset;
        var (presetDepth, presetMoveTime, presetMultiPv) = GetPresetDefaults(preset);
        EnginePreset = preset;
        EngineThreads = remote.EngineThreads.HasValue
            ? Math.Clamp(remote.EngineThreads.Value, KazakSettings.MinThreads, KazakSettings.MaxThreads)
            : EngineThreads;
        EngineHashMb = remote.EngineHashMb.HasValue
            ? Math.Clamp(remote.EngineHashMb.Value, KazakSettings.MinHashMb, KazakSettings.MaxHashMb)
            : EngineHashMb;
        EngineDepth = remote.EngineDepth.HasValue
            ? Math.Clamp(remote.EngineDepth.Value, KazakSettings.MinDepth, KazakSettings.MaxDepth)
            : presetDepth;
        EngineMoveTimeMs = remote.EngineMoveTimeMs.HasValue
            ? Math.Clamp(remote.EngineMoveTimeMs.Value, KazakSettings.MinMoveTimeMs, KazakSettings.MaxMoveTimeMs)
            : presetMoveTime;
        EngineMultiPv = remote.EngineMultiPv.HasValue
            ? Math.Clamp(remote.EngineMultiPv.Value, KazakSettings.MinMultiPv, KazakSettings.MaxMultiPv)
            : presetMultiPv;

        if (!string.IsNullOrWhiteSpace(remote.EngineSkillProfile))
        {
            EngineSkillProfile = KazakSettings.NormalizeSkillProfileOrDefault(remote.EngineSkillProfile);
        }
        if (remote.EngineLimitStrength.HasValue)
        {
            EngineLimitStrength = remote.EngineLimitStrength.Value;
        }
        if (remote.EngineUciElo.HasValue)
        {
            EngineUciElo = Math.Clamp(remote.EngineUciElo.Value, KazakSettings.MinUciElo, KazakSettings.MaxUciElo);
        }
        if (remote.EngineSkillLevel.HasValue)
        {
            EngineSkillLevel = Math.Clamp(remote.EngineSkillLevel.Value, KazakSettings.MinSkillLevel, KazakSettings.MaxSkillLevel);
        }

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

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        NotifyArrowAppearanceProperties();
    }

    public void ApplyAnalysis(AnalysisResult result)
    {
        if (result == null)
            return;

        HasAnalysis = true;
        IsResultBrilliantMode = result.BrilliantMode;

        // AnalysisController.Analyze & StockfishService.AnalyzePositionExactAsync already normalize
        // AnalysisResult.Evaluation to White's perspective; BestMoves[i].Score stays active-side perspective.
        var whiteEval = result.Evaluation;
        EvalScoreText = EvalFormatter.FormatScore(whiteEval);
        WhiteAdvantagePercent = EvalFormatter.ComputeWhitePercent(whiteEval);

        ClassificationKey = string.IsNullOrWhiteSpace(result.Classification) ? "Unknown" : result.Classification;
        ClassificationText = L.FormatClassification(ClassificationKey);

        ApplyOpening(result.Opening);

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

        if (!string.IsNullOrWhiteSpace(result.ThreatMove))
        {
            ThreatMoveText = EvalFormatter.FormatUciMove(result.ThreatMove);
            HasThreatMove = !string.IsNullOrWhiteSpace(ThreatMoveText);
        }
        else
        {
            ThreatMoveText = string.Empty;
            HasThreatMove = false;
        }

        OnPropertyChanged(nameof(ShowThreatMoveBadge));
        OnPropertyChanged(nameof(CurrentDepthBadgeText));
        OnPropertyChanged(nameof(EvalAdvantageLabel));
        UpdateLiveCompanionFromAnalysis(result);
    }

    private void ApplyOpening(OpeningInfo? opening)
    {
        if (opening == null || (string.IsNullOrWhiteSpace(opening.Eco) && string.IsNullOrWhiteSpace(opening.Name)))
        {
            _rawOpeningEco = string.Empty;
            _rawOpeningName = string.Empty;
            HasOpening = false;
            HasOpeningEco = false;
            OpeningEcoCode = string.Empty;
            OpeningName = string.Empty;
            OpeningDisplayText = string.Empty;
            IsInOpeningBook = false;
            OnPropertyChanged(nameof(OpeningBookStatusLabel));
            return;
        }

        _rawOpeningEco = opening.Eco?.Trim().ToUpperInvariant() ?? string.Empty;
        _rawOpeningName = opening.Name?.Trim() ?? string.Empty;

        OpeningEcoCode = _rawOpeningEco;
        HasOpeningEco = !string.IsNullOrEmpty(_rawOpeningEco);
        IsInOpeningBook = opening.IsBookPosition;
        HasOpening = true;
        RefreshOpeningLocalization();
        OnPropertyChanged(nameof(OpeningBookStatusLabel));
    }

    private void RefreshOpeningLocalization()
    {
        if (!HasOpening)
            return;

        OpeningDisplayText = OpeningLocalizer.FormatOpening(_rawOpeningEco, _rawOpeningName, Language);
        if (string.IsNullOrEmpty(_rawOpeningName))
        {
            OpeningName = string.Empty;
            return;
        }

        if (IsVietnamese)
        {
            var viName = OpeningLocalizer.GetVietnameseName(_rawOpeningName);
            OpeningName = !string.IsNullOrWhiteSpace(viName) &&
                          !string.Equals(viName, _rawOpeningName, StringComparison.OrdinalIgnoreCase)
                ? $"{viName} ({_rawOpeningName})"
                : _rawOpeningName;
        }
        else
        {
            OpeningName = _rawOpeningName;
        }
    }

    private void ApplyReviewSummaries(GameReviewSummary? current, GameReviewSummary? last)
    {
        if (current != null)
        {
            CurrentReview = current;
        }

        LastReview = last;

        if (string.Equals(ReviewScope, "last", StringComparison.OrdinalIgnoreCase) && !HasLastReview)
        {
            ReviewScope = "current";
        }

        HandleLiveGameTransitionAndCompanionSync(current);
        RefreshReviewComputedProperties();
    }

    public async Task RefreshReviewAsync(CancellationToken cancellationToken = default)
    {
        var current = await _apiClient.GetCurrentReviewAsync(cancellationToken).ConfigureAwait(false);
        var last = await _apiClient.GetLastReviewAsync(cancellationToken).ConfigureAwait(false);
        _marshalToUi(() => ApplyReviewSummaries(current, last));
    }

    // --- Commands ---

    [RelayCommand]
    private void SelectWorkspaceTab(object? tabParam)
    {
        if (TryParseWorkspaceTab(tabParam, out var nextTab) && ActiveTab != nextTab)
        {
            if (nextTab == WorkspaceTab.ReviewBoard && !IsReviewTabVisible)
                return;

            ActiveTab = nextTab;
        }
    }

    private static bool TryParseWorkspaceTab(object? raw, out WorkspaceTab tab)
    {
        switch (raw)
        {
            case WorkspaceTab wt:
                tab = wt;
                return true;
            case int i when Enum.IsDefined(typeof(WorkspaceTab), i):
                tab = (WorkspaceTab)i;
                return true;
            case string s when !string.IsNullOrWhiteSpace(s):
                var trimmed = s.Trim();
                if (Enum.TryParse<WorkspaceTab>(trimmed, ignoreCase: true, out var parsed))
                {
                    tab = parsed;
                    return true;
                }
                if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) &&
                    Enum.IsDefined(typeof(WorkspaceTab), num))
                {
                    tab = (WorkspaceTab)num;
                    return true;
                }
                break;
        }

        tab = WorkspaceTab.Live;
        return false;
    }

    [RelayCommand]
    private void ToggleBulletMode()
    {
        BulletMode = !BulletMode;
    }

    [RelayCommand]
    private void SelectSkillProfile(string? profile)
    {
        var normalized = KazakSettings.NormalizeSkillProfileOrDefault(profile);
        if (string.Equals(EngineSkillProfile, normalized, StringComparison.Ordinal))
            return;

        // Non-destructive: selecting a named tier never overwrites saved custom Elo/SkillLevel preferences.
        EngineSkillProfile = normalized;
    }

    [RelayCommand]
    private void SelectArrowTheme(string? theme)
    {
        var normalized = KazakSettings.NormalizeArrowTheme(theme);
        if (string.Equals(ArrowTheme, normalized, StringComparison.Ordinal))
            return;

        ArrowTheme = normalized;
    }

    [RelayCommand]
    private void ToggleBrowserAssistant()
    {
        IsBrowserAssistantOpen = !IsBrowserAssistantOpen;
        if (IsBrowserAssistantOpen)
        {
            RefreshBrowserOptionsAndDiagnostics();
        }
    }

    [RelayCommand]
    private void CloseBrowserAssistant()
    {
        IsBrowserAssistantOpen = false;
    }

    [RelayCommand]
    private void UseDefaultBrowser()
    {
        var def = DetectedBrowsers.FirstOrDefault(b => b.Browser.IsDefault) ?? DetectedBrowsers.FirstOrDefault();
        if (def != null)
        {
            SelectedBrowserOption = def;
        }
    }

    [RelayCommand]
    private void RefreshBrowserDiagnostics()
    {
        var browser = SelectedBrowserOption?.Browser;
        var profile = SelectedProfileOption?.Profile;
        var appVersion = _appUpdater.CurrentVersion;
        var diag = _browserLauncher.InspectExtensionStatus(
            browser,
            profile,
            _options.RepoRoot,
            IsExtensionConnected,
            ConnectedExtensionVersion,
            appVersion);

        SelectedExtensionsUrl = diag.ExtensionsUrl;

        // Step 1: Folder & manifest.json
        StepFolderOk = diag.FolderReady;
        StepFolderText = diag.FolderReady
            ? string.Format(L["ExtStepFolderOkFmt"], diag.LocalExtensionVersion ?? appVersion)
            : L["ExtStepFolderMissing"];

        var isIsolated = profile == null || profile.IsIsolatedKazakProfile;

        // Step 2: Developer mode
        if (isIsolated)
        {
            StepDevModeOk = true;
            StepDevModeWarning = false;
            StepDevModeText = L["ExtStepDevModeIsolated"];
        }
        else if (diag.DeveloperModeEnabled == true)
        {
            StepDevModeOk = true;
            StepDevModeWarning = false;
            StepDevModeText = L["ExtStepDevModeOn"];
        }
        else if (diag.DeveloperModeEnabled == false)
        {
            StepDevModeOk = false;
            StepDevModeWarning = true;
            StepDevModeText = string.Format(L["ExtStepDevModeOffFmt"], diag.ExtensionsUrl);
        }
        else
        {
            StepDevModeOk = false;
            StepDevModeWarning = false;
            StepDevModeText = string.Format(L["ExtStepDevModeUnknownFmt"], diag.ExtensionsUrl);
        }

        // Step 3: Installed in profile
        if (isIsolated)
        {
            StepInstalledOk = true;
            StepInstalledWarning = false;
            StepInstalledText = L["ExtStepInstalledIsolated"];
        }
        else if (diag.ExtensionInstalledInProfile == true)
        {
            StepInstalledOk = true;
            StepInstalledWarning = false;
            StepInstalledText = L["ExtStepInstalledOk"];
        }
        else if (diag.ExtensionInstalledInProfile == false)
        {
            StepInstalledOk = false;
            StepInstalledWarning = true;
            StepInstalledText = string.Format(L["ExtStepInstalledMissingFmt"], diag.ExtensionsUrl);
        }
        else
        {
            StepInstalledOk = false;
            StepInstalledWarning = false;
            StepInstalledText = L["ExtStepInstalledUnknown"];
        }

        // Step 4: Version currency
        var reportedVersion = !string.IsNullOrWhiteSpace(diag.LiveExtensionVersion)
            ? diag.LiveExtensionVersion
            : diag.InstalledExtensionVersion;

        if (diag.IsOutdated && !string.IsNullOrWhiteSpace(reportedVersion))
        {
            StepVersionOk = false;
            StepVersionWarning = true;
            StepVersionText = string.Format(L["ExtStepVersionOutdatedFmt"], reportedVersion, appVersion);
        }
        else if (!string.IsNullOrWhiteSpace(reportedVersion))
        {
            StepVersionOk = true;
            StepVersionWarning = false;
            StepVersionText = string.Format(L["ExtStepVersionOkFmt"], reportedVersion);
        }
        else
        {
            StepVersionOk = false;
            StepVersionWarning = false;
            StepVersionText = L["ExtStepVersionUnknown"];
        }

        // Step 5: Live connection
        StepConnectedOk = diag.IsConnectedLive;
        StepConnectedText = diag.IsConnectedLive
            ? L["ExtStepConnectedOk"]
            : L["ExtStepConnectedWaiting"];

        // Overall summary
        HasDiagnosticWarning = diag.SummaryIssueKey is "folder_missing" or "dev_mode_off" or "not_installed" or "outdated";
        DiagnosticSummaryText = diag.SummaryIssueKey switch
        {
            "connected" => L["ExtDiagSummaryConnected"],
            "folder_missing" => L["ExtDiagSummaryFolderMissing"],
            "dev_mode_off" => L["ExtDiagSummaryDevModeOff"],
            "not_installed" => L["ExtDiagSummaryNotInstalled"],
            "outdated" => L["ExtDiagSummaryOutdated"],
            _ => L["ExtDiagSummaryWaiting"]
        };
    }

    private void RefreshBrowserOptionsAndDiagnostics()
    {
        var prevBrowserPath = SelectedBrowserOption?.Browser.ExecutablePath;
        var prevProfileId = SelectedProfileOption?.Profile.Id;

        _isSyncingBrowserOptions = true;
        try
        {
            var browsers = _browserLauncher.DetectAllBrowsers();
            DetectedBrowsers.Clear();
            foreach (var b in browsers)
            {
                var label = b.IsDefault
                    ? $"{b.Name} ({L["BrowserAssistantDefaultTag"]})"
                    : b.Name;
                DetectedBrowsers.Add(new BrowserOptionItem(b, label));
            }

            HasDetectedBrowsers = DetectedBrowsers.Count > 0;
            var defaultItem = DetectedBrowsers.FirstOrDefault(x => x.Browser.IsDefault)
                ?? DetectedBrowsers.FirstOrDefault();
            HasDefaultBrowserCandidate = DetectedBrowsers.Any(x => x.Browser.IsDefault);

            if (defaultItem != null)
            {
                DefaultBrowserBannerText = $"{L["BrowserAssistantDefaultPrefix"]} {defaultItem.Browser.Name}";
            }
            else
            {
                DefaultBrowserBannerText = L["BrowserAssistantNoBrowser"];
            }

            var keepBrowser = prevBrowserPath != null
                ? DetectedBrowsers.FirstOrDefault(x => string.Equals(x.Browser.ExecutablePath, prevBrowserPath, StringComparison.OrdinalIgnoreCase))
                : null;
            SelectedBrowserOption = keepBrowser ?? defaultItem;
            SelectedExtensionsUrl = SelectedBrowserOption?.Browser.ExtensionsUrl ?? "chrome://extensions/";

            LoadProfilesForBrowser(SelectedBrowserOption?.Browser, prevProfileId);
        }
        finally
        {
            _isSyncingBrowserOptions = false;
        }

        RefreshBrowserDiagnostics();
    }

    private void LoadProfilesForBrowser(DetectedBrowser? browser, string? preferredProfileId = null)
    {
        var prevSync = _isSyncingBrowserOptions;
        _isSyncingBrowserOptions = true;
        try
        {
            DetectedProfiles.Clear();
            var profiles = _browserLauncher.DetectProfiles(browser);
            foreach (var p in profiles)
            {
                var label = p.IsIsolatedKazakProfile
                    ? L["BrowserAssistantIsolatedProfile"]
                    : p.DisplayName;
                DetectedProfiles.Add(new BrowserProfileOptionItem(p, label));
            }

            var match = preferredProfileId != null
                ? DetectedProfiles.FirstOrDefault(x => string.Equals(x.Profile.Id, preferredProfileId, StringComparison.OrdinalIgnoreCase))
                : null;
            SelectedProfileOption = match ?? DetectedProfiles.FirstOrDefault();
        }
        finally
        {
            _isSyncingBrowserOptions = prevSync;
        }
    }

    [RelayCommand]
    private async Task LaunchSelectedBrowserAsync()
    {
        if (_disposed)
            return;

        if (Interlocked.CompareExchange(ref _browserLaunchInFlight, 1, 0) != 0)
            return;

        var chosenBrowser = SelectedBrowserOption?.Browser;
        var chosenProfile = SelectedProfileOption?.Profile;

        if (chosenBrowser == null)
        {
            await LaunchKazakBrowserAsync().ConfigureAwait(false);
            return;
        }

        _marshalToUi(() =>
        {
            IsLaunchingBrowser = true;
            HasBrowserLaunchStatusMessage = false;
            BrowserLaunchStatusMessage = null;
            IsBrowserLaunchError = false;
            OnPropertyChanged(nameof(LaunchBrowserButtonText));
            OnPropertyChanged(nameof(CanLaunchKazakBrowser));
        });

        try
        {
            var result = await Task.Run(() => _browserLauncher.LaunchBrowser(chosenBrowser, chosenProfile, _options.RepoRoot)).ConfigureAwait(false);
            _marshalToUi(() =>
            {
                if (result.Success)
                {
                    IsBrowserLaunchError = false;
                    var msg = result.UsedIsolatedProfile
                        ? L["BrowserLaunchSuccessNotice"]
                        : L["BrowserLaunchUserProfileSuccessNotice"];
                    BrowserLaunchStatusMessage = string.IsNullOrWhiteSpace(result.BrowserName)
                        ? msg
                        : $"{result.BrowserName} — {msg}";
                    HasBrowserLaunchStatusMessage = true;
                }
                else
                {
                    IsBrowserLaunchError = true;
                    BrowserLaunchStatusMessage = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? L["BrowserLaunchFailedNotice"]
                        : result.ErrorMessage;
                    HasBrowserLaunchStatusMessage = true;
                }
                RefreshBrowserDiagnostics();
            });
        }
        catch (Exception ex)
        {
            _marshalToUi(() =>
            {
                IsBrowserLaunchError = true;
                BrowserLaunchStatusMessage = ex.Message;
                HasBrowserLaunchStatusMessage = true;
            });
        }
        finally
        {
            Interlocked.Exchange(ref _browserLaunchInFlight, 0);
            _marshalToUi(() =>
            {
                IsLaunchingBrowser = false;
                OnPropertyChanged(nameof(LaunchBrowserButtonText));
                OnPropertyChanged(nameof(CanLaunchKazakBrowser));
            });
        }
    }

    [RelayCommand]
    private async Task ManualSetupExtensionAsync()
    {
        var extDir = _browserLauncher.ResolveExtensionDirectory(_options.RepoRoot)
            ?? ResolveExtensionFolderPath(_options.RepoRoot);
        var urlToCopy = SelectedExtensionsUrl;

        if (!string.IsNullOrWhiteSpace(extDir))
        {
            try
            {
                _openFolder(extDir);
            }
            catch (Exception ex)
            {
                _marshalToUi(() =>
                {
                    IsBrowserLaunchError = true;
                    BrowserLaunchStatusMessage = ex.Message;
                    HasBrowserLaunchStatusMessage = true;
                });
                return;
            }
        }
        else
        {
            _marshalToUi(() =>
            {
                IsBrowserLaunchError = true;
                BrowserLaunchStatusMessage = L["ExtensionFolderMissingNotice"];
                HasBrowserLaunchStatusMessage = true;
            });
            return;
        }

        try
        {
            await _copyToClipboard(urlToCopy).ConfigureAwait(false);
            _marshalToUi(() =>
            {
                IsBrowserLaunchError = false;
                BrowserLaunchStatusMessage = string.Format(L["BrowserAssistantCopiedUrlFmt"], urlToCopy);
                HasBrowserLaunchStatusMessage = true;
                RefreshBrowserDiagnostics();
            });
        }
        catch (Exception ex)
        {
            _marshalToUi(() =>
            {
                IsBrowserLaunchError = true;
                BrowserLaunchStatusMessage = ex.Message;
                HasBrowserLaunchStatusMessage = true;
            });
        }
    }

    [RelayCommand]
    private async Task LaunchKazakBrowserAsync()
    {
        if (_disposed)
            return;

        if (Interlocked.CompareExchange(ref _browserLaunchInFlight, 1, 0) != 0)
            return;

        _marshalToUi(() =>
        {
            IsLaunchingBrowser = true;
            HasBrowserLaunchStatusMessage = false;
            BrowserLaunchStatusMessage = null;
            IsBrowserLaunchError = false;
            OnPropertyChanged(nameof(LaunchBrowserButtonText));
            OnPropertyChanged(nameof(CanLaunchKazakBrowser));
        });

        try
        {
            var result = await Task.Run(() => _browserLauncher.LaunchIsolatedBrowser(_options.RepoRoot)).ConfigureAwait(false);
            _marshalToUi(() =>
            {
                if (result.Success)
                {
                    IsBrowserLaunchError = false;
                    BrowserLaunchStatusMessage = string.IsNullOrWhiteSpace(result.BrowserName)
                        ? L["BrowserLaunchSuccessNotice"]
                        : $"{result.BrowserName} — {L["BrowserLaunchSuccessNotice"]}";
                    HasBrowserLaunchStatusMessage = true;
                }
                else
                {
                    IsBrowserLaunchError = true;
                    BrowserLaunchStatusMessage = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? L["BrowserLaunchFailedNotice"]
                        : result.ErrorMessage;
                    HasBrowserLaunchStatusMessage = true;
                }
            });
        }
        catch (Exception ex)
        {
            _marshalToUi(() =>
            {
                IsBrowserLaunchError = true;
                BrowserLaunchStatusMessage = ex.Message;
                HasBrowserLaunchStatusMessage = true;
            });
        }
        finally
        {
            Interlocked.Exchange(ref _browserLaunchInFlight, 0);
            _marshalToUi(() =>
            {
                IsLaunchingBrowser = false;
                OnPropertyChanged(nameof(LaunchBrowserButtonText));
                OnPropertyChanged(nameof(CanLaunchKazakBrowser));
            });
        }
    }

    [RelayCommand]
    private async Task ApplyBackendPortAsync()
    {
        if (_disposed)
            return;

        if (Interlocked.CompareExchange(ref _backendPortApplyInFlight, 1, 0) != 0)
            return;

        _marshalToUi(() =>
        {
            IsApplyingBackendPort = true;
            OnPropertyChanged(nameof(CanApplyBackendPort));
        });

        try
        {
            if (!int.TryParse(BackendPortText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort) ||
                parsedPort < KazakSettings.MinBackendPort ||
                parsedPort > KazakSettings.MaxBackendPort)
            {
                _marshalToUi(() =>
                {
                    IsBackendPortError = true;
                    BackendPortNotice = L["BackendPortInvalidNotice"];
                    HasBackendPortNotice = true;
                });
                return;
            }

            var newUrl = ReplacePortInUrl(BackendUrl, parsedPort);

            // Persist the new port on the current endpoint first if reachable.
            using (BeginRemoteSettingsSuppression())
            {
                _marshalToUi(() =>
                {
                    BackendPort = parsedPort;
                    BackendPortText = parsedPort.ToString(CultureInfo.InvariantCulture);
                    RefreshEffectivePolicy();
                });
            }

            var revision = Interlocked.Increment(ref _settingsRevision);
            await PersistSettingsAsync(revision, _lifetimeCts.Token).ConfigureAwait(false);

            _apiClient.UpdateBaseUrl(newUrl);
            _marshalToUi(() =>
            {
                BackendUrl = newUrl;
                IsBackendPortError = false;
                BackendPortNotice = L["BackendPortAppliedNotice"];
                HasBackendPortNotice = true;
            });

            if (_hubClient != null)
            {
                await _hubClient.ReconnectAsync(newUrl, _lifetimeCts.Token).ConfigureAwait(false);
            }

            await PollOnceAsync(_lifetimeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Ignore on shutdown.
        }
        finally
        {
            Interlocked.Exchange(ref _backendPortApplyInFlight, 0);
            _marshalToUi(() =>
            {
                IsApplyingBackendPort = false;
                OnPropertyChanged(nameof(CanApplyBackendPort));
            });
        }
    }

    [RelayCommand]
    private async Task StartBackendAsync()
    {
        if (!CanStartBackend)
            return;

        if (Interlocked.CompareExchange(ref _backendLifecycleInFlight, 1, 0) != 0)
            return;

        try
        {
            var ready = await EnsureStockfishReadyForStartAsync().ConfigureAwait(false);
            if (!ready)
                return;

            await _processManager.StartOrAttachAsync().ConfigureAwait(false);
            await PollOnceAsync().ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _backendLifecycleInFlight, 0);
        }
    }

    [RelayCommand]
    private async Task RetryProvisionStockfishAsync()
    {
        if (IsProvisioningStockfish)
            return;

        var ok = await RunStockfishProvisioningAsync().ConfigureAwait(false);
        if (ok && CanStartBackend)
        {
            await _processManager.StartOrAttachAsync().ConfigureAwait(false);
            await PollOnceAsync().ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void OpenExtensionFolder()
    {
        var extDir = ResolveExtensionFolderPath(_options.RepoRoot);
        if (string.IsNullOrWhiteSpace(extDir))
        {
            SetExtensionActionNotice(L["ExtensionFolderMissingNotice"]);
            return;
        }

        try
        {
            _openFolder(extDir);
            ClearExtensionActionNotice();
        }
        catch (Exception ex)
        {
            SetExtensionActionNotice(ex.Message);
        }
    }

    [RelayCommand]
    private async Task CopyExtensionsUrlAsync()
    {
        try
        {
            await _copyToClipboard(ChromeExtensionsUrl).ConfigureAwait(false);
            _marshalToUi(() =>
            {
                ExtensionUrlCopied = true;
                SetExtensionActionNotice(L["ExtensionUrlCopiedNotice"]);
            });
        }
        catch (Exception ex)
        {
            _marshalToUi(() => SetExtensionActionNotice(ex.Message));
        }
    }

    internal static string? ResolveExtensionFolderPath(string appRoot)
    {
        if (string.IsNullOrWhiteSpace(appRoot))
            return null;

        var extDir = Path.Combine(appRoot, "chrome-extension");
        if (Directory.Exists(extDir))
            return extDir;

        return Directory.Exists(appRoot) ? appRoot : null;
    }

    private static void OpenFolderInOsFileManager(string folderPath)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"")
            {
                UseShellExecute = true
            });
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            Process.Start(new ProcessStartInfo("open", folderPath)
            {
                UseShellExecute = false
            });
        }
        else
        {
            Process.Start(new ProcessStartInfo("xdg-open", folderPath)
            {
                UseShellExecute = false
            });
        }
    }

    private static async Task CopyTextToAvaloniaClipboardAsync(string text)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
            desktop.MainWindow?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text).ConfigureAwait(false);
        }
    }

    private static void RequestDesktopAppShutdown()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private void SetExtensionActionNotice(string message)
    {
        ExtensionActionNotice = message;
        HasExtensionActionNotice = !string.IsNullOrWhiteSpace(message);
    }

    private void ClearExtensionActionNotice()
    {
        ExtensionActionNotice = null;
        HasExtensionActionNotice = false;
    }

    [RelayCommand]
    private async Task StopBackendAsync()
    {
        if (!CanStopBackend)
            return;

        if (Interlocked.CompareExchange(ref _backendLifecycleInFlight, 1, 0) != 0)
            return;

        try
        {
            await _processManager.StopOwnedAsync().ConfigureAwait(false);
            await PollOnceAsync().ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _backendLifecycleInFlight, 0);
        }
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
    private void ToggleReviewPanel()
    {
        IsReviewPanelOpen = !IsReviewPanelOpen;
        if (IsReviewPanelOpen && IsBackendOnline)
        {
            _ = RefreshReviewAsync();
        }
    }

    [RelayCommand]
    private void ToggleAdvanced()
    {
        IsAdvancedExpanded = !IsAdvancedExpanded;
    }

    [RelayCommand]
    private void SelectReviewScope(string? scope)
    {
        var normalized = string.Equals(scope, "last", StringComparison.OrdinalIgnoreCase) && HasLastReview
            ? "last"
            : "current";
        ReviewScope = normalized;
        RefreshReviewComputedProperties();
    }

    [RelayCommand]
    private async Task ResetReviewAsync()
    {
        var reset = await _apiClient.ResetReviewAsync().ConfigureAwait(false);
        _marshalToUi(() =>
        {
            CurrentReview = reset ?? new GameReviewSummary();
            ReviewScope = "current";
            RefreshReviewComputedProperties();
        });
    }

    [RelayCommand]
    private void CopyFen(string? fen)
    {
        if (!string.IsNullOrWhiteSpace(fen))
        {
            LastCopiedFen = fen.Trim();
        }
    }

    [RelayCommand]
    private void SelectEnginePreset(string? preset)
    {
        var normalized = KazakSettings.NormalizeEnginePreset(preset) ?? KazakSettings.DefaultPreset;
        CancelPendingDebounce();

        using (BeginPresetApplyScope())
        {
            EnginePreset = normalized;
            if (!string.Equals(normalized, "custom", StringComparison.Ordinal))
            {
                var (depth, moveTimeMs, multiPv) = GetPresetDefaults(normalized);
                EngineDepth = depth;
                EngineMoveTimeMs = moveTimeMs;
                EngineMultiPv = multiPv;
            }
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        OnLocalSettingChanged();
    }

    [RelayCommand]
    private void ResetEngineSettings()
    {
        CancelPendingDebounce();

        using (BeginPresetApplyScope())
        {
            EnginePreset = KazakSettings.DefaultPreset;
            EngineThreads = Math.Clamp(Math.Min(DefaultThreads, MaxRecommendedThreads), KazakSettings.MinThreads, KazakSettings.MaxThreads);
            EngineHashMb = DefaultHashMb;
            EngineDepth = DefaultDepth;
            EngineMoveTimeMs = DefaultMoveTimeMs;
            EngineMultiPv = DefaultMultiPv;
            EngineSkillProfile = KazakSettings.DefaultSkillProfile;
            EngineLimitStrength = false;
            EngineUciElo = KazakSettings.DefaultUciElo;
            EngineSkillLevel = KazakSettings.DefaultSkillLevel;
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        OnLocalSettingChanged();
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

    partial void OnActiveTabChanged(WorkspaceTab value)
    {
        if (value == WorkspaceTab.ReviewBoard && !IsReviewTabVisible)
        {
            IsReviewTabVisible = true;
        }

        OnPropertyChanged(nameof(SelectedTab));
        OnPropertyChanged(nameof(IsLiveTab));
        OnPropertyChanged(nameof(IsReviewBoardTab));
        OnPropertyChanged(nameof(IsSavedGamesTab));

        if (_disposed)
            return;

        if (value == WorkspaceTab.SavedGames)
        {
            _ = TriggerSavedGamesRefreshOnTabActivatedAsync();
        }
        else if (value == WorkspaceTab.ReviewBoard &&
                 IsReviewTabVisible &&
                 Volatile.Read(ref _suppressAutoLoadReviewOnTabSwitch) == 0 &&
                 !ReviewWorkspace.HasLoadedGame)
        {
            _ = AutoLoadMostRecentGameIfEmptyAsync();
        }
    }

    partial void OnReviewBoardContentChanged(object? value) =>
        OnPropertyChanged(nameof(HasReviewBoardContent));

    partial void OnSavedGamesContentChanged(object? value) =>
        OnPropertyChanged(nameof(HasSavedGamesContent));

    partial void OnIsAdvancedExpandedChanged(bool value) =>
        OnPropertyChanged(nameof(AdvancedExpandChevron));

    partial void OnIsProvisioningStockfishChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowProvisioningBanner));
        NotifyHeaderReadinessProperties();
    }

    partial void OnHasProvisioningErrorChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowProvisioningBanner));
        NotifyHeaderReadinessProperties();
    }

    partial void OnIsExtensionConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowExtensionOnboarding));
        NotifyHeaderReadinessProperties();
        if (value)
        {
            ClearExtensionActionNotice();
        }
        else
        {
            IsExtensionOutdated = false;
        }
    }

    partial void OnIsBackendOnlineChanged(bool value) => NotifyHeaderReadinessProperties();
    partial void OnIsStockfishAliveChanged(bool value) => NotifyHeaderReadinessProperties();

    partial void OnShowArrowsChanged(bool value)
    {
        RefreshEffectivePolicy();
        OnLocalSettingChanged();
    }

    partial void OnBestMoveOnlyChanged(bool value)
    {
        RefreshEffectivePolicy();
        OnLocalSettingChanged();
    }

    partial void OnCompactHintChanged(bool value)
    {
        if (!IsSuppressingLocalSettingsSync)
        {
            SetMiniWindowOpen(value);
        }

        OnLocalSettingChanged();
    }

    partial void OnBrilliantModeChanged(bool value)
    {
        RefreshEffectivePolicy();
        OnPropertyChanged(nameof(ActiveMultiPvText));
        OnLocalSettingChanged();
    }

    partial void OnBulletModeChanged(bool value)
    {
        // Non-destructive parent guard: never clears or modifies BrilliantMode, ShowThreatArrow, BestMoveOnly, or EnginePreset.
        RefreshEffectivePolicy();
        NotifyEngineProperties();
        OnLocalSettingChanged();
    }

    partial void OnShowThreatArrowChanged(bool value)
    {
        RefreshEffectivePolicy();
        OnPropertyChanged(nameof(ShowThreatMoveBadge));
        OnLocalSettingChanged();
    }

    partial void OnArrowThemeChanged(string value)
    {
        var normalized = KazakSettings.NormalizeArrowTheme(value);
        if (!string.Equals(normalized, value, StringComparison.Ordinal))
        {
            ArrowTheme = normalized;
            return;
        }

        RefreshEffectivePolicy();
        NotifyArrowAppearanceProperties();
        OnLocalSettingChanged();
    }

    partial void OnArrowOpacityChanged(double value)
    {
        var normalized = Math.Round(KazakSettings.NormalizeArrowOpacity(value), 2);
        if (Math.Abs(normalized - value) >= 0.0001)
        {
            ArrowOpacity = normalized;
            return;
        }

        RefreshEffectivePolicy();
        NotifyArrowAppearanceProperties();
        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            ScheduleDebouncedSettingsSave();
        }
    }

    partial void OnBackendPortChanged(int value)
    {
        var clamped = KazakSettings.NormalizeBackendPort(value);
        if (clamped != value)
        {
            BackendPort = clamped;
            return;
        }

        RefreshEffectivePolicy();
    }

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
        RefreshOpeningLocalization();
        NotifyThemeAndLanguageProperties();
        NotifyPolicyInteractivityProperties();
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

    partial void OnEnginePresetChanged(string value)
    {
        RefreshEffectivePolicy();
        NotifyEngineProperties();
    }

    partial void OnEngineThreadsChanged(int value)
    {
        var clamped = Math.Clamp(value, KazakSettings.MinThreads, KazakSettings.MaxThreads);
        if (clamped != value)
        {
            EngineThreads = clamped;
            return;
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            ScheduleDebouncedSettingsSave();
        }
    }

    partial void OnEngineHashMbChanged(int value)
    {
        var clamped = Math.Clamp(value, KazakSettings.MinHashMb, KazakSettings.MaxHashMb);
        if (clamped != value)
        {
            EngineHashMb = clamped;
            return;
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            ScheduleDebouncedSettingsSave();
        }
    }

    partial void OnEngineDepthChanged(int value)
    {
        var clamped = Math.Clamp(value, KazakSettings.MinDepth, KazakSettings.MaxDepth);
        if (clamped != value)
        {
            EngineDepth = clamped;
            return;
        }

        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            SwitchPresetToCustomSilently();
            ScheduleDebouncedSettingsSave();
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
    }

    partial void OnEngineMoveTimeMsChanged(int value)
    {
        var clamped = Math.Clamp(value, KazakSettings.MinMoveTimeMs, KazakSettings.MaxMoveTimeMs);
        if (clamped != value)
        {
            EngineMoveTimeMs = clamped;
            return;
        }

        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            SwitchPresetToCustomSilently();
            ScheduleDebouncedSettingsSave();
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
    }

    partial void OnEngineMultiPvChanged(int value)
    {
        var clamped = Math.Clamp(value, KazakSettings.MinMultiPv, KazakSettings.MaxMultiPv);
        if (clamped != value)
        {
            EngineMultiPv = clamped;
            return;
        }

        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            ScheduleDebouncedSettingsSave();
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
    }

    partial void OnEngineSkillProfileChanged(string value)
    {
        var normalized = KazakSettings.NormalizeSkillProfileOrDefault(value);
        if (!string.Equals(normalized, value, StringComparison.Ordinal))
        {
            EngineSkillProfile = normalized;
            return;
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            OnLocalSettingChanged();
        }
    }

    partial void OnEngineLimitStrengthChanged(bool value)
    {
        RefreshEffectivePolicy();
        NotifyEngineProperties();
        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            OnLocalSettingChanged();
        }
    }

    partial void OnEngineUciEloChanged(int value)
    {
        var clamped = Math.Clamp(value, KazakSettings.MinUciElo, KazakSettings.MaxUciElo);
        if (clamped != value)
        {
            EngineUciElo = clamped;
            return;
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            ScheduleDebouncedSettingsSave();
        }
    }

    partial void OnEngineSkillLevelChanged(int value)
    {
        var clamped = Math.Clamp(value, KazakSettings.MinSkillLevel, KazakSettings.MaxSkillLevel);
        if (clamped != value)
        {
            EngineSkillLevel = clamped;
            return;
        }

        RefreshEffectivePolicy();
        NotifyEngineProperties();
        if (!IsSuppressingLocalSettingsSync && !IsApplyingPresetOrProfile)
        {
            ScheduleDebouncedSettingsSave();
        }
    }

    private void SwitchPresetToCustomSilently()
    {
        if (string.Equals(EnginePreset, "custom", StringComparison.Ordinal))
            return;

        using (BeginPresetApplyScope())
        {
            EnginePreset = "custom";
        }
    }

    private static (int Depth, int MoveTimeMs, int MultiPv) GetPresetDefaults(string preset) =>
        preset switch
        {
            "bullet" => (KazakSettings.BulletDepth, KazakSettings.BulletMoveTimeMs, KazakSettings.BulletMultiPv),
            "fast" => (KazakSettings.FastDepth, KazakSettings.FastMoveTimeMs, DefaultMultiPv),
            "deep" => (KazakSettings.DeepDepth, KazakSettings.DeepMoveTimeMs, DefaultMultiPv),
            _ => (DefaultDepth, DefaultMoveTimeMs, DefaultMultiPv)
        };

    private static int ExtractPortFromUrl(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url) &&
            Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
            uri.Port >= KazakSettings.MinBackendPort &&
            uri.Port <= KazakSettings.MaxBackendPort)
        {
            return uri.Port;
        }

        return KazakSettings.DefaultBackendPort;
    }

    private static string ReplacePortInUrl(string? currentUrl, int newPort)
    {
        var clampedPort = KazakSettings.NormalizeBackendPort(newPort);
        if (!string.IsNullOrWhiteSpace(currentUrl) &&
            Uri.TryCreate(currentUrl.Trim(), UriKind.Absolute, out var uri))
        {
            var builder = new UriBuilder(uri) { Port = clampedPort };
            return RepoLocator.NormalizeBackendUrl(builder.Uri.GetLeftPart(UriPartial.Authority));
        }

        return $"http://localhost:{clampedPort.ToString(CultureInfo.InvariantCulture)}";
    }

    private void RefreshEffectivePolicy()
    {
        var snapshot = BuildSettingsSnapshot();
        _effectivePolicy = EffectiveAnalysisPolicy.Resolve(snapshot, BoardInteractionMode.Live);
        NotifyPolicyInteractivityProperties();

        var reviewSettingsKey = (
            snapshot.ShowArrows,
            snapshot.BestMoveOnly,
            snapshot.BulletMode,
            snapshot.ShowThreatArrow,
            snapshot.ArrowTheme,
            snapshot.ArrowOpacity,
            snapshot.EngineDepth);

        if (_lastPropagatedReviewSettings != reviewSettingsKey)
        {
            _lastPropagatedReviewSettings = reviewSettingsKey;
            ReviewWorkspace?.UpdateSettings(snapshot);
        }
    }

    private string FormatSuspensionHint(ControlInteractivityState state)
    {
        if (!state.IsSuspended)
            return string.Empty;

        if (state.IsSuspendedByBullet && state.IsSuspendedByArrowsOff)
            return L["PolicySuspendedBulletAndArrowsOff"];

        return state.SuspensionReasonKey switch
        {
            PolicySuspensionReasons.BulletMode => L["PolicySuspendedBulletMode"],
            PolicySuspensionReasons.ArrowsOff => L["PolicySuspendedArrowsOff"],
            PolicySuspensionReasons.RetryMistake => L["PolicySuspendedRetryMistake"],
            PolicySuspensionReasons.SkillProfileLocked => L["PolicySuspendedSkillProfile"],
            _ => string.Empty
        };
    }

    private void OnLocalSettingChanged()
    {
        if (IsSuppressingLocalSettingsSync)
            return;

        var revision = Interlocked.Increment(ref _settingsRevision);
        _ = PersistSettingsAsync(revision);
    }

    private void ScheduleDebouncedSettingsSave()
    {
        if (IsSuppressingLocalSettingsSync || _disposed)
            return;

        var revision = Interlocked.Increment(ref _settingsRevision);
        CancellationToken token;
        lock (_debounceGate)
        {
            _engineDebounceCts?.Cancel();
            _engineDebounceCts?.Dispose();
            _engineDebounceCts = new CancellationTokenSource();
            token = _engineDebounceCts.Token;
        }

        Interlocked.Increment(ref _pendingDebouncedSaves);
        _ = RunDebouncedSaveAsync(revision, token);
    }

    private async Task RunDebouncedSaveAsync(long revision, CancellationToken token)
    {
        try
        {
            await Task.Delay(_engineDebounceDelay, token).ConfigureAwait(false);
            if (!token.IsCancellationRequested && Interlocked.Read(ref _settingsRevision) == revision)
            {
                await PersistSettingsAsync(revision).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer slider/input change or disposal.
        }
        finally
        {
            Interlocked.Decrement(ref _pendingDebouncedSaves);
        }
    }

    private void CancelPendingDebounce()
    {
        lock (_debounceGate)
        {
            _engineDebounceCts?.Cancel();
            _engineDebounceCts?.Dispose();
            _engineDebounceCts = null;
        }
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
        NotifyEngineProperties();
        NotifyArrowAppearanceProperties();
        NotifyPolicyInteractivityProperties();
        NotifyUpdaterProperties();
        RefreshOpeningLocalization();
        ClassificationText = L.FormatClassification(ClassificationKey);
        OnPropertyChanged(nameof(OpeningBookStatusLabel));
        OnPropertyChanged(nameof(EvalAdvantageLabel));
        OnPropertyChanged(nameof(LaunchBrowserButtonText));
        OnPropertyChanged(nameof(LiveSyncModeTooltip));
        NotifyLiveCompanionLocalizedProperties();
        if (IsBrowserAssistantOpen)
        {
            RefreshBrowserOptionsAndDiagnostics();
        }
    }

    private void NotifyPolicyInteractivityProperties()
    {
        OnPropertyChanged(nameof(EffectivePolicy));
        OnPropertyChanged(nameof(IsBrilliantInteractive));
        OnPropertyChanged(nameof(IsBrilliantSuspended));
        OnPropertyChanged(nameof(BrilliantSuspensionHint));
        OnPropertyChanged(nameof(HasBrilliantSuspensionHint));
        OnPropertyChanged(nameof(IsBestMoveOnlyInteractive));
        OnPropertyChanged(nameof(IsBestMoveOnlySuspended));
        OnPropertyChanged(nameof(BestMoveOnlySuspensionHint));
        OnPropertyChanged(nameof(HasBestMoveOnlySuspensionHint));
        OnPropertyChanged(nameof(IsThreatArrowInteractive));
        OnPropertyChanged(nameof(IsThreatArrowSuspended));
        OnPropertyChanged(nameof(ThreatArrowSuspensionHint));
        OnPropertyChanged(nameof(HasThreatArrowSuspensionHint));
        OnPropertyChanged(nameof(IsArrowThemeInteractive));
        OnPropertyChanged(nameof(IsArrowOpacityInteractive));
        OnPropertyChanged(nameof(IsArrowsChildSuspended));
        OnPropertyChanged(nameof(ArrowsChildSuspensionHint));
        OnPropertyChanged(nameof(HasArrowsChildSuspensionHint));
        OnPropertyChanged(nameof(IsEnginePresetInteractive));
        OnPropertyChanged(nameof(IsEngineDepthInteractive));
        OnPropertyChanged(nameof(IsEngineMoveTimeInteractive));
        OnPropertyChanged(nameof(IsEngineMultiPvInteractive));
        OnPropertyChanged(nameof(IsEngineBulletSuspended));
        OnPropertyChanged(nameof(EngineBulletSuspensionHint));
        OnPropertyChanged(nameof(HasEngineBulletSuspensionHint));
        OnPropertyChanged(nameof(IsEngineLimitStrengthInteractive));
        OnPropertyChanged(nameof(IsEngineUciEloInteractive));
        OnPropertyChanged(nameof(IsEngineSkillLevelInteractive));
        OnPropertyChanged(nameof(IsSkillProfileControlsSuspended));
        OnPropertyChanged(nameof(SkillProfileSuspensionHint));
        OnPropertyChanged(nameof(HasSkillProfileSuspensionHint));
        OnPropertyChanged(nameof(ShowThreatMoveBadge));
        OnPropertyChanged(nameof(ActiveMultiPvText));
        NotifyLiveBoardOverlayPolicy();
    }

    private void NotifyArrowAppearanceProperties()
    {
        OnPropertyChanged(nameof(IsArrowThemeClassic));
        OnPropertyChanged(nameof(IsArrowThemeHighContrast));
        OnPropertyChanged(nameof(IsArrowThemeColorblind));
        OnPropertyChanged(nameof(ArrowOpacityPercent));
        OnPropertyChanged(nameof(ArrowOpacityDisplayText));
    }

    private void NotifyUpdaterProperties()
    {
        OnPropertyChanged(nameof(CurrentAppVersionText));
        OnPropertyChanged(nameof(CanTriggerResetToUpdate));
        OnPropertyChanged(nameof(ShowUpdateActionButton));
        OnPropertyChanged(nameof(ShowUpdateProgressBar));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(UpdateStatusText));
        OnPropertyChanged(nameof(ShowUpdateStatusText));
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
        NotifyHeaderReadinessProperties();
    }

    private void NotifyHeaderReadinessProperties()
    {
        OnPropertyChanged(nameof(IsAllSystemsReady));
        OnPropertyChanged(nameof(HasConnectionIssue));
        OnPropertyChanged(nameof(ShowConnectionStatusPanel));
        OnPropertyChanged(nameof(IsHeaderStatusReady));
        OnPropertyChanged(nameof(IsHeaderStatusWarning));
        OnPropertyChanged(nameof(IsHeaderStatusError));
        OnPropertyChanged(nameof(HeaderStatusText));
        OnPropertyChanged(nameof(ConnectionIssueSummaryText));
    }

    private void NotifyThemeAndLanguageProperties()
    {
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(IsVietnamese));
        OnPropertyChanged(nameof(LanguageSwitchLabel));
        OnPropertyChanged(nameof(ThemeSwitchLabel));
    }

    private void NotifyEngineProperties()
    {
        OnPropertyChanged(nameof(IsPresetFast));
        OnPropertyChanged(nameof(IsPresetBalanced));
        OnPropertyChanged(nameof(IsPresetDeep));
        OnPropertyChanged(nameof(IsPresetCustom));
        OnPropertyChanged(nameof(IsSkillBeginner));
        OnPropertyChanged(nameof(IsSkillClub));
        OnPropertyChanged(nameof(IsSkillMaster));
        OnPropertyChanged(nameof(IsSkillGm));
        OnPropertyChanged(nameof(IsSkillMax));
        OnPropertyChanged(nameof(IsSkillCustom));
        OnPropertyChanged(nameof(EngineSummaryText));
        OnPropertyChanged(nameof(EngineThreadsHintText));
        OnPropertyChanged(nameof(ActiveMultiPvText));
    }

    private void RefreshReviewComputedProperties()
    {
        ActiveReviewKeyMoments.Clear();
        var active = ActiveReview;
        if (active?.KeyMoments != null)
        {
            foreach (var moment in active.KeyMoments.Take(5))
            {
                ActiveReviewKeyMoments.Add(moment);
            }
        }

        OnPropertyChanged(nameof(IsReviewCurrentScope));
        OnPropertyChanged(nameof(IsReviewLastScope));
        OnPropertyChanged(nameof(HasLastReview));
        OnPropertyChanged(nameof(HasReviewMovesBadge));
        OnPropertyChanged(nameof(ReviewBadgeCountText));
        OnPropertyChanged(nameof(ActiveReview));
        OnPropertyChanged(nameof(HasActiveReviewMoves));
        OnPropertyChanged(nameof(ActiveReviewAccuracyText));
        OnPropertyChanged(nameof(ActiveReviewAcplText));
        OnPropertyChanged(nameof(ActiveReviewMovesCountText));
        OnPropertyChanged(nameof(HasActiveReviewOpening));
        OnPropertyChanged(nameof(ActiveReviewOpeningEco));
        OnPropertyChanged(nameof(ActiveReviewOpeningName));
        OnPropertyChanged(nameof(ActiveReviewCounts));
        OnPropertyChanged(nameof(HasActiveReviewKeyMoments));
        NotifyUnifiedReviewProperties();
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
        SavedGames.OpenGameRequested -= OnSavedGameOpenRequested;
        ReviewWorkspace.BackToHistoryRequested -= OnReviewBackToHistoryRequested;
        ReviewWorkspace.GameImported -= OnReviewWorkspaceGameImported;
        _processManager.StateChanged -= HandleProcessStateChanged;
        _processManager.OutputReceived -= OnProcessOutputReceived;
        if (_hubClient != null)
        {
            _hubClient.AnalysisReceived -= OnHubAnalysisReceived;
            _hubClient.SettingsReceived -= OnHubSettingsReceived;
            _hubClient.ReviewSummaryReceived -= OnHubReviewSummaryReceived;
            _hubClient.BatchReviewProgressReceived -= OnHubBatchReviewProgressReceived;
            _hubClient.ArchivedGameUpdated -= OnHubArchivedGameUpdated;
            _hubClient.ConnectionStateChanged -= OnHubConnectionStateChanged;
        }

        lock (_reviewLoadGate)
        {
            CancelAndDisposeReviewLoadCtsLocked();
        }

        CancelPendingDebounce();
        WakePollLoop();

        try
        {
            _lifetimeCts.Cancel();
            _silentUpdateCts?.Cancel();
            _updateCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation errors on exit.
        }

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
            lock (_pollWakeGate)
            {
                _pollWakeCts?.Dispose();
                _pollWakeCts = null;
            }
        }

        _settingsSaveLock.Dispose();
        _provisionLock.Dispose();
        _updateLock.Dispose();
        _lifetimeCts.Dispose();
        ReviewWorkspace.Dispose();
        SavedGames.Dispose();
        if (_ownsProvisioner && _stockfishProvisioner is IDisposable disposableProvisioner)
        {
            disposableProvisioner.Dispose();
        }
        if (_ownsUpdater && _appUpdater is IDisposable disposableUpdater)
        {
            disposableUpdater.Dispose();
        }
    }
}
