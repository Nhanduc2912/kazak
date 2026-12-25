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

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public const int MaxLogLines = 500;
    public const int DefaultThreads = 4;
    public const int DefaultHashMb = 256;
    public const int DefaultDepth = 12;
    public const int DefaultMoveTimeMs = 600;
    public const int DefaultMultiPv = 3;
    public const string ChromeExtensionsUrl = "chrome://extensions/";

    private readonly IKazakApiClient _apiClient;
    private readonly IBackendProcessManager _processManager;
    private readonly IStockfishProvisioner _stockfishProvisioner;
    private readonly bool _ownsProvisioner;
    private readonly IAppUpdaterService _appUpdater;
    private readonly bool _ownsUpdater;
    private readonly AppStartupOptions _options;
    private readonly Action<Action> _marshalToUi;
    private readonly Action<string>? _onThemeChanged;
    private readonly Action<string> _openFolder;
    private readonly Func<string, Task> _copyToClipboard;
    private readonly Action _requestAppShutdown;
    private readonly bool _autoCheckUpdatesOnStartup;
    private readonly SemaphoreSlim _settingsSaveLock = new(1, 1);
    private readonly SemaphoreSlim _provisionLock = new(1, 1);
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _engineDebounceDelay;
    private readonly object _debounceGate = new();

    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private CancellationTokenSource? _engineDebounceCts;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private CancellationTokenSource? _silentUpdateCts;
    private CancellationTokenSource? _updateCts;
    private int _isManualUpdateInFlight;
    private UpdateCheckResult? _cachedUpdateCheck;
    private bool _isApplyingRemoteSettings;
    private bool _isApplyingPreset;
    private bool _hasLoadedRemoteSettings;
    private bool _hasPendingLocalSettings;
    private long _settingsRevision;
    private int _inFlightSettingsSaves;
    private int _pendingDebouncedSaves;
    private bool _disposed;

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
        bool autoCheckUpdatesOnStartup = false)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _processManager = processManager ?? throw new ArgumentNullException(nameof(processManager));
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
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(750);
        _engineDebounceDelay = engineDebounceDelay ?? TimeSpan.FromMilliseconds(300);

        BackendUrl = _options.BackendUrl;
        _processState = _processManager.State;
        _maxRecommendedThreads = Math.Clamp(Environment.ProcessorCount, 1, 64);

        _processManager.StateChanged += HandleProcessStateChanged;
        _processManager.OutputReceived += OnProcessOutputReceived;
        L.PropertyChanged += (_, _) => RefreshLocalizedComputedProperties();

        RefreshLocalizedComputedProperties();
    }

    public LocalizationService L { get; }
    public string BackendUrl { get; }
    public ObservableCollection<PvLineViewModel> TopPvLines { get; } = [];
    public ObservableCollection<string> LogLines { get; } = [];
    public ObservableCollection<ReviewKeyMoment> ActiveReviewKeyMoments { get; } = [];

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
        $"MultiPV {(BrilliantMode ? Math.Max(5, EngineMultiPv) : EngineMultiPv)}";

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

    // --- Stockfish Engine Settings (v1.2.0) ---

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

    public bool IsPresetFast => string.Equals(EnginePreset, "fast", StringComparison.OrdinalIgnoreCase);
    public bool IsPresetBalanced => string.Equals(EnginePreset, "balanced", StringComparison.OrdinalIgnoreCase);
    public bool IsPresetDeep => string.Equals(EnginePreset, "deep", StringComparison.OrdinalIgnoreCase);
    public bool IsPresetCustom => string.Equals(EnginePreset, "custom", StringComparison.OrdinalIgnoreCase);

    public string EngineSummaryText
    {
        get
        {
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
    public bool HasLastReview => LastReview != null && LastReview.UserMovesCount > 0;
    public bool HasReviewMovesBadge => CurrentReview != null && CurrentReview.UserMovesCount > 0;
    public string ReviewBadgeCountText =>
        CurrentReview != null ? CurrentReview.UserMovesCount.ToString(CultureInfo.InvariantCulture) : "0";
    public GameReviewSummary? ActiveReview => IsReviewLastScope ? LastReview : CurrentReview;
    public bool HasActiveReviewMoves => ActiveReview != null && ActiveReview.UserMovesCount > 0;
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
        StartPolling();

        if (_autoCheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesSilentlyAsync();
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
        EnginePreset = KazakSettings.NormalizeEnginePreset(EnginePreset) ?? "balanced",
        EngineThreads = Math.Clamp(EngineThreads, 1, 64),
        EngineHashMb = Math.Clamp(EngineHashMb, 16, 2048),
        EngineDepth = Math.Clamp(EngineDepth, 1, 30),
        EngineMoveTimeMs = Math.Clamp(EngineMoveTimeMs, 50, 15000),
        EngineMultiPv = Math.Clamp(EngineMultiPv, 1, 10)
    };

    public void ApplySettingsFromRemote(KazakSettings remote)
    {
        if (remote == null)
            return;

        _isApplyingRemoteSettings = true;
        try
        {
            ShowArrows = remote.ShowArrows;
            BestMoveOnly = remote.BestMoveOnly;
            CompactHint = remote.CompactHint;
            BrilliantMode = remote.BrilliantMode;
            DebugLog = remote.DebugLog;

            var preset = KazakSettings.NormalizeEnginePreset(remote.EnginePreset) ?? "balanced";
            var (presetDepth, presetMoveTime, presetMultiPv) = GetPresetDefaults(preset);
            EnginePreset = preset;
            EngineThreads = remote.EngineThreads.HasValue
                ? Math.Clamp(remote.EngineThreads.Value, 1, 64)
                : EngineThreads;
            EngineHashMb = remote.EngineHashMb.HasValue
                ? Math.Clamp(remote.EngineHashMb.Value, 16, 2048)
                : EngineHashMb;
            EngineDepth = remote.EngineDepth.HasValue
                ? Math.Clamp(remote.EngineDepth.Value, 1, 30)
                : presetDepth;
            EngineMoveTimeMs = remote.EngineMoveTimeMs.HasValue
                ? Math.Clamp(remote.EngineMoveTimeMs.Value, 50, 15000)
                : presetMoveTime;
            EngineMultiPv = remote.EngineMultiPv.HasValue
                ? Math.Clamp(remote.EngineMultiPv.Value, 1, 10)
                : presetMultiPv;

            NotifyEngineProperties();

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

        OnPropertyChanged(nameof(CurrentDepthBadgeText));
        OnPropertyChanged(nameof(EvalAdvantageLabel));
    }

    private void ApplyOpening(OpeningInfo? opening)
    {
        if (opening == null || (string.IsNullOrWhiteSpace(opening.Eco) && string.IsNullOrWhiteSpace(opening.Name)))
        {
            HasOpening = false;
            HasOpeningEco = false;
            OpeningEcoCode = string.Empty;
            OpeningName = string.Empty;
            OpeningDisplayText = string.Empty;
            IsInOpeningBook = false;
            OnPropertyChanged(nameof(OpeningBookStatusLabel));
            return;
        }

        var eco = opening.Eco?.Trim().ToUpperInvariant() ?? string.Empty;
        var name = opening.Name?.Trim() ?? string.Empty;

        OpeningEcoCode = eco;
        HasOpeningEco = !string.IsNullOrEmpty(eco);
        OpeningName = name;
        OpeningDisplayText = !string.IsNullOrEmpty(eco) && !string.IsNullOrEmpty(name)
            ? $"{eco} · {name}"
            : (!string.IsNullOrEmpty(name) ? name : eco);
        IsInOpeningBook = opening.IsBookPosition;
        HasOpening = true;
        OnPropertyChanged(nameof(OpeningBookStatusLabel));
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
    private async Task StartBackendAsync()
    {
        if (!CanStartBackend)
            return;

        var ready = await EnsureStockfishReadyForStartAsync().ConfigureAwait(false);
        if (!ready)
            return;

        await _processManager.StartOrAttachAsync().ConfigureAwait(false);
        await PollOnceAsync().ConfigureAwait(false);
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
        var normalized = KazakSettings.NormalizeEnginePreset(preset) ?? "balanced";
        CancelPendingDebounce();

        _isApplyingPreset = true;
        try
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
        finally
        {
            _isApplyingPreset = false;
        }

        NotifyEngineProperties();
        OnLocalSettingChanged();
    }

    [RelayCommand]
    private void ResetEngineSettings()
    {
        CancelPendingDebounce();

        _isApplyingPreset = true;
        try
        {
            EnginePreset = "balanced";
            EngineThreads = Math.Clamp(Math.Min(DefaultThreads, MaxRecommendedThreads), 1, 64);
            EngineHashMb = DefaultHashMb;
            EngineDepth = DefaultDepth;
            EngineMoveTimeMs = DefaultMoveTimeMs;
            EngineMultiPv = DefaultMultiPv;
        }
        finally
        {
            _isApplyingPreset = false;
        }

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
    }

    partial void OnIsBackendOnlineChanged(bool value) => NotifyHeaderReadinessProperties();
    partial void OnIsStockfishAliveChanged(bool value) => NotifyHeaderReadinessProperties();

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

    partial void OnBrilliantModeChanged(bool value)
    {
        OnPropertyChanged(nameof(ActiveMultiPvText));
        OnLocalSettingChanged();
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

    partial void OnEnginePresetChanged(string value)
    {
        NotifyEngineProperties();
    }

    partial void OnEngineThreadsChanged(int value)
    {
        var clamped = Math.Clamp(value, 1, 64);
        if (clamped != value)
        {
            EngineThreads = clamped;
            return;
        }

        NotifyEngineProperties();
        if (!_isApplyingRemoteSettings && !_isApplyingPreset)
        {
            ScheduleDebouncedSettingsSave();
        }
    }

    partial void OnEngineHashMbChanged(int value)
    {
        var clamped = Math.Clamp(value, 16, 2048);
        if (clamped != value)
        {
            EngineHashMb = clamped;
            return;
        }

        NotifyEngineProperties();
        if (!_isApplyingRemoteSettings && !_isApplyingPreset)
        {
            ScheduleDebouncedSettingsSave();
        }
    }

    partial void OnEngineDepthChanged(int value)
    {
        var clamped = Math.Clamp(value, 1, 30);
        if (clamped != value)
        {
            EngineDepth = clamped;
            return;
        }

        if (!_isApplyingRemoteSettings && !_isApplyingPreset)
        {
            SwitchPresetToCustomSilently();
            ScheduleDebouncedSettingsSave();
        }

        NotifyEngineProperties();
    }

    partial void OnEngineMoveTimeMsChanged(int value)
    {
        var clamped = Math.Clamp(value, 50, 15000);
        if (clamped != value)
        {
            EngineMoveTimeMs = clamped;
            return;
        }

        if (!_isApplyingRemoteSettings && !_isApplyingPreset)
        {
            SwitchPresetToCustomSilently();
            ScheduleDebouncedSettingsSave();
        }

        NotifyEngineProperties();
    }

    partial void OnEngineMultiPvChanged(int value)
    {
        var clamped = Math.Clamp(value, 1, 10);
        if (clamped != value)
        {
            EngineMultiPv = clamped;
            return;
        }

        if (!_isApplyingRemoteSettings && !_isApplyingPreset)
        {
            ScheduleDebouncedSettingsSave();
        }

        NotifyEngineProperties();
    }

    private void SwitchPresetToCustomSilently()
    {
        if (string.Equals(EnginePreset, "custom", StringComparison.Ordinal))
            return;

        _isApplyingPreset = true;
        try
        {
            EnginePreset = "custom";
        }
        finally
        {
            _isApplyingPreset = false;
        }
    }

    private static (int Depth, int MoveTimeMs, int MultiPv) GetPresetDefaults(string preset) =>
        preset switch
        {
            "fast" => (10, 300, DefaultMultiPv),
            "deep" => (18, 2000, DefaultMultiPv),
            _ => (DefaultDepth, DefaultMoveTimeMs, DefaultMultiPv)
        };

    private void OnLocalSettingChanged()
    {
        if (_isApplyingRemoteSettings)
            return;

        var revision = Interlocked.Increment(ref _settingsRevision);
        _ = PersistSettingsAsync(revision);
    }

    private void ScheduleDebouncedSettingsSave()
    {
        if (_isApplyingRemoteSettings || _disposed)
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
        NotifyUpdaterProperties();
        ClassificationText = L.FormatClassification(ClassificationKey);
        OnPropertyChanged(nameof(OpeningBookStatusLabel));
        OnPropertyChanged(nameof(EvalAdvantageLabel));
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

        CancelPendingDebounce();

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
        }

        _settingsSaveLock.Dispose();
        _provisionLock.Dispose();
        _updateLock.Dispose();
        _lifetimeCts.Dispose();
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
