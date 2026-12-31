using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.ViewModels;

/// <summary>
/// ViewModel for Tab 3 (Saved Games / Lịch sử ván đấu) backing a virtualized ListBox
/// with debounced search, platform filter pills, PGN quick-import/export, live batch
/// deep-review progress, clickable player profiles, and 2-step inline delete confirmation.
/// </summary>
public sealed partial class SavedGamesViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan DefaultSearchDebounceDelay = TimeSpan.FromMilliseconds(250);
    public const int DefaultPageLimit = 200;

    public const string PlatformAll = "";
    public const string PlatformChessCom = "chess.com";
    public const string PlatformLichess = "lichess";
    public const string PlatformPgn = "pgn";

    private readonly IKazakApiClient _apiClient;
    private readonly IBrowserLauncherService _browserLauncher;
    private readonly Action<Action> _marshalToUi;
    private readonly Func<string, Task> _copyToClipboard;
    private readonly TimeSpan _searchDebounceDelay;
    private readonly int _pageLimit;

    private readonly object _debounceGate = new();
    private readonly object _loadGate = new();
    private readonly object _reviewGate = new();
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly HashSet<string> _deepReviewStarting = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BatchReviewProgressDto> _activeReviewProgress = new(StringComparer.Ordinal);

    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _loadCts;
    private long _loadSequence;
    private int _suppressSearchDebounce;
    private bool _disposed;

    public SavedGamesViewModel(
        IKazakApiClient apiClient,
        LocalizationService? localization = null,
        IBrowserLauncherService? browserLauncher = null,
        Action<Action>? marshalToUi = null,
        Func<string, Task>? copyToClipboard = null,
        TimeSpan? searchDebounceDelay = null,
        int pageLimit = DefaultPageLimit)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        L = localization ?? new LocalizationService();
        _browserLauncher = browserLauncher ?? new BrowserLauncherService();
        _marshalToUi = marshalToUi ?? (action => action());
        _copyToClipboard = copyToClipboard ?? CopyTextToAvaloniaClipboardAsync;
        _searchDebounceDelay = searchDebounceDelay ?? DefaultSearchDebounceDelay;
        _pageLimit = Math.Clamp(pageLimit, 1, 200);

        L.PropertyChanged += OnLocalizationPropertyChanged;
    }

    public LocalizationService L { get; }

    public ObservableCollection<SavedGameRowViewModel> Games { get; } = [];

    /// <summary>
    /// Raised when the user opens an archived or newly-imported game on the Virtual Board (Tab 2).
    /// </summary>
    public event Action<string>? OpenGameRequested;

    /// <summary>
    /// Raised after a PGN string has been successfully exported (gameId, pgn).
    /// </summary>
    public event Action<string, string>? PgnExported;

    // --- Player Performance Insights Strip (v3.0.0) ---

    [ObservableProperty]
    private PlayerInsightsDto? _insights;

    public bool HasInsights => Insights != null && Insights.TotalGames > 0;

    public string InsightsTotalLabel => IsEnglish ? "Total Games" : "Tổng số ván";
    public string InsightsTotalGamesText => (Insights?.TotalGames ?? 0).ToString(CultureInfo.InvariantCulture);
    public bool HasInProgressInsights => (Insights?.InProgressGames ?? 0) > 0;
    public string InsightsInProgressSubText => IsEnglish
        ? $"{Insights?.InProgressGames ?? 0} live"
        : $"{Insights?.InProgressGames ?? 0} đang đấu";

    public string InsightsWinRateLabel => IsEnglish ? "Win Rate" : "Tỉ lệ thắng";
    public string InsightsWinRateText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Math.Clamp(Insights?.WinRatePercent ?? 0.0, 0.0, 100.0):0.0}%");

    public string InsightsRecordText => IsEnglish
        ? $"{Insights?.Wins ?? 0}W · {Insights?.Draws ?? 0}D · {Insights?.Losses ?? 0}L"
        : $"{Insights?.Wins ?? 0}T · {Insights?.Draws ?? 0}H · {Insights?.Losses ?? 0}B";

    public string InsightsAccuracyLabel => IsEnglish ? "Avg Accuracy" : "Độ chính xác TB";
    public string InsightsAvgAccuracyText => (Insights?.AverageUserAccuracyPercent ?? 0.0) > 0.0
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(Insights!.AverageUserAccuracyPercent, 0.0, 100.0):0.0}%")
        : "—";

    public string InsightsBestOpeningLabel => IsEnglish ? "Best Opening" : "Khai cuộc hiệu quả nhất";
    public bool HasBestOpeningInsights =>
        Insights != null &&
        (!string.IsNullOrWhiteSpace(Insights.BestOpeningEco) || !string.IsNullOrWhiteSpace(Insights.BestOpeningName));

    public string InsightsBestOpeningText => HasBestOpeningInsights
        ? OpeningLocalizer.FormatOpening(Insights!.BestOpeningEco, Insights.BestOpeningName, L.Language)
        : "—";

    public string InsightsBestOpeningSubText => HasBestOpeningInsights && Insights!.BestOpeningGames > 0
        ? (IsEnglish
            ? string.Create(CultureInfo.InvariantCulture, $"{Insights.BestOpeningWinRatePercent:0.#}% · {Insights.BestOpeningGames} games")
            : string.Create(CultureInfo.InvariantCulture, $"{Insights.BestOpeningWinRatePercent:0.#}% · {Insights.BestOpeningGames} ván"))
        : string.Empty;

    partial void OnInsightsChanged(PlayerInsightsDto? value)
    {
        NotifyInsightsProperties();
    }

    private void NotifyInsightsProperties()
    {
        OnPropertyChanged(nameof(HasInsights));
        OnPropertyChanged(nameof(InsightsTotalLabel));
        OnPropertyChanged(nameof(InsightsTotalGamesText));
        OnPropertyChanged(nameof(HasInProgressInsights));
        OnPropertyChanged(nameof(InsightsInProgressSubText));
        OnPropertyChanged(nameof(InsightsWinRateLabel));
        OnPropertyChanged(nameof(InsightsWinRateText));
        OnPropertyChanged(nameof(InsightsRecordText));
        OnPropertyChanged(nameof(InsightsAccuracyLabel));
        OnPropertyChanged(nameof(InsightsAvgAccuracyText));
        OnPropertyChanged(nameof(InsightsBestOpeningLabel));
        OnPropertyChanged(nameof(HasBestOpeningInsights));
        OnPropertyChanged(nameof(InsightsBestOpeningText));
        OnPropertyChanged(nameof(InsightsBestOpeningSubText));
    }

    // --- Search & Filters ---

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _selectedPlatform = PlatformAll;

    [ObservableProperty]
    private string _openingFilter = string.Empty;

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);
    public bool IsPlatformAll => string.IsNullOrEmpty(SelectedPlatform);
    public bool IsPlatformChessCom => string.Equals(SelectedPlatform, PlatformChessCom, StringComparison.OrdinalIgnoreCase);
    public bool IsPlatformLichess => string.Equals(SelectedPlatform, PlatformLichess, StringComparison.OrdinalIgnoreCase);
    public bool IsPlatformPgn => string.Equals(SelectedPlatform, PlatformPgn, StringComparison.OrdinalIgnoreCase);
    public bool HasActiveFilters => HasSearchQuery || !IsPlatformAll || !string.IsNullOrWhiteSpace(OpeningFilter);

    // --- Quick Import PGN Drawer ---

    [ObservableProperty]
    private bool _isImportPgnOpen;

    [ObservableProperty]
    private string _importPgnText = string.Empty;

    [ObservableProperty]
    private bool _isImportingPgn;

    [ObservableProperty]
    private string _importPgnErrorMessage = string.Empty;

    public bool CanImportPgn => !IsImportingPgn && !string.IsNullOrWhiteSpace(ImportPgnText);
    public bool HasImportPgnError => !string.IsNullOrWhiteSpace(ImportPgnErrorMessage);

    // --- Explicit UI States ---

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _hasLoadedOnce;

    [ObservableProperty]
    private string? _pendingDeleteGameId;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isStatusError;

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    public bool HasGames => Games.Count > 0;
    public int TotalGamesCount => Games.Count;
    public bool ShowInitialLoading => IsLoading && !HasGames && !HasError;
    public bool ShowInlineRefreshing => IsLoading && HasGames;
    public bool IsEmpty => !IsLoading && !HasError && Games.Count == 0;
    public bool IsFilteredEmpty => IsEmpty && HasActiveFilters;
    public bool IsArchiveEmpty => IsEmpty && !HasActiveFilters;

    // --- Bilingual VI/EN Reactive Labels ---

    private bool IsEnglish => string.Equals(L.Language, "en", StringComparison.OrdinalIgnoreCase);

    public string TitleText => IsEnglish ? "Saved Games" : "Lịch sử ván đấu";
    public string SubtitleText => IsEnglish
        ? "Local archive from Chess.com, Lichess & PGN"
        : "Kho ván đấu cục bộ từ Chess.com, Lichess & PGN";

    public string GamesCountBadgeText => IsEnglish
        ? (Games.Count == 1 ? "1 game" : $"{Games.Count} games")
        : $"{Games.Count} ván";

    public string SearchPlaceholderText => IsEnglish
        ? "Search player, ECO code, or opening..."
        : "Tìm đối thủ, mã ECO hoặc khai cuộc...";

    public string ClearSearchTooltip => IsEnglish ? "Clear search" : "Xóa từ khóa";
    public string FilterAllText => IsEnglish ? "All" : "Tất cả";
    public string FilterChessComText => "Chess.com";
    public string FilterLichessText => "Lichess";
    public string FilterPgnText => "PGN";
    public string ClearFiltersText => IsEnglish ? "Clear filters" : "Xóa bộ lọc";
    public string RefreshButtonText => IsEnglish ? "Refresh" : "Làm mới";
    public string RefreshTooltip => IsEnglish ? "Reload saved games list" : "Tải lại danh sách ván đấu";
    public string ImportPgnButtonText => IsEnglish ? "Import PGN" : "Nhập PGN";
    public string ImportPgnTooltip => IsEnglish
        ? "Paste a PGN game to save and open on the Virtual Board"
        : "Dán chuỗi PGN để lưu và mở ngay trên Bàn cờ ảo";

    public string ImportPgnTitleText => IsEnglish ? "Quick Import PGN" : "Nhập nhanh PGN";
    public string ImportPgnHintText => IsEnglish
        ? "Paste full PGN headers or moves. Imported games open directly on the Review Board."
        : "Dán đầy đủ PGN hoặc danh sách nước đi. Ván mới nhập sẽ mở ngay trên Bàn cờ ảo.";
    public string ImportPgnPlaceholderText => IsEnglish
        ? "[Event \"Casual Game\"]\n1. e4 e5 2. Nf3 Nc6 3. Bb5 a6 ..."
        : "[Event \"Ván giao hữu\"]\n1. e4 e5 2. Nf3 Nc6 3. Bb5 a6 ...";
    public string ImportPgnSubmitText => IsImportingPgn
        ? (IsEnglish ? "Importing..." : "Đang nhập...")
        : (IsEnglish ? "Import & Open Board" : "Nhập & Mở bàn cờ");
    public string ImportPgnCancelText => IsEnglish ? "Cancel" : "Hủy";

    public string LoadingText => IsEnglish ? "Loading saved games..." : "Đang tải lịch sử ván đấu...";
    public string ErrorTitleText => IsEnglish ? "Could not load saved games" : "Không thể tải lịch sử ván đấu";
    public string RetryButtonText => IsEnglish ? "Retry" : "Thử lại";
    public string DismissStatusTooltip => IsEnglish ? "Dismiss notice" : "Đóng thông báo";

    public string EmptyStateTitle => HasActiveFilters
        ? (IsEnglish ? "No games match your filter" : "Không có ván đấu nào khớp bộ lọc")
        : (IsEnglish ? "No games saved yet" : "Chưa có ván đấu nào được lưu");

    public string EmptyStateDescription => HasActiveFilters
        ? (IsEnglish
            ? "Try a different player name, ECO code, or clear the active platform filter."
            : "Hãy thử tên đối thủ, mã ECO khác hoặc xóa bộ lọc nền tảng đang chọn.")
        : (IsEnglish
            ? "Completed games on Chess.com and Lichess are archived automatically, or you can import a PGN right now."
            : "Các ván đấu trên Chess.com và Lichess sẽ được tự động lưu tại máy, hoặc bạn có thể nhập PGN ngay bây giờ.");

    // --- Partial Property Change Hooks ---

    partial void OnSearchQueryChanged(string value)
    {
        NotifyFilterStateChanged();
        if (Volatile.Read(ref _suppressSearchDebounce) == 0)
        {
            ScheduleDebouncedSearch();
        }
    }

    partial void OnSelectedPlatformChanged(string value)
    {
        OnPropertyChanged(nameof(IsPlatformAll));
        OnPropertyChanged(nameof(IsPlatformChessCom));
        OnPropertyChanged(nameof(IsPlatformLichess));
        OnPropertyChanged(nameof(IsPlatformPgn));
        NotifyFilterStateChanged();
    }

    partial void OnOpeningFilterChanged(string value)
    {
        NotifyFilterStateChanged();
    }

    partial void OnImportPgnTextChanged(string value)
    {
        OnPropertyChanged(nameof(CanImportPgn));
        if (!string.IsNullOrEmpty(ImportPgnErrorMessage))
        {
            ImportPgnErrorMessage = string.Empty;
        }
    }

    partial void OnIsImportingPgnChanged(bool value)
    {
        OnPropertyChanged(nameof(CanImportPgn));
        OnPropertyChanged(nameof(ImportPgnSubmitText));
    }

    partial void OnImportPgnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasImportPgnError));
    }

    partial void OnIsLoadingChanged(bool value)
    {
        NotifyCollectionAndViewStates();
    }

    partial void OnHasErrorChanged(bool value)
    {
        NotifyCollectionAndViewStates();
    }

    partial void OnStatusMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasStatusMessage));
    }

    partial void OnPendingDeleteGameIdChanged(string? value)
    {
        foreach (var row in Games)
        {
            row.IsConfirmingDelete = !string.IsNullOrEmpty(value) &&
                                     string.Equals(row.GameId, value, StringComparison.Ordinal);
        }
    }

    // --- Public Lifecycle & Refresh ---

    public Task EnsureLoadedAsync()
    {
        if (HasLoadedOnce || IsLoading || _disposed)
            return Task.CompletedTask;

        return LoadGamesAsync();
    }

    public async Task LoadGamesAsync(CancellationToken externalCt = default)
    {
        if (_disposed)
            return;

        CancellationTokenSource requestCts;
        long sequence;
        lock (_loadGate)
        {
            CancelAndDispose(ref _loadCts);
            requestCts = externalCt.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token, externalCt)
                : CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _loadCts = requestCts;
            sequence = Interlocked.Increment(ref _loadSequence);
        }

        var search = string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim();
        var platform = string.IsNullOrWhiteSpace(SelectedPlatform) ? null : SelectedPlatform.Trim();
        var opening = string.IsNullOrWhiteSpace(OpeningFilter) ? null : OpeningFilter.Trim();

        MarshalToUi(() =>
        {
            if (sequence != Interlocked.Read(ref _loadSequence))
                return;
            IsLoading = true;
            HasError = false;
            ErrorMessage = string.Empty;
        });

        try
        {
            var insightsTask = SafeGetInsightsAsync(requestCts.Token);
            var results = await _apiClient.GetArchivedGamesAsync(
                limit: _pageLimit,
                offset: 0,
                platform: platform,
                search: search,
                opening: opening,
                cancellationToken: requestCts.Token).ConfigureAwait(false);
            var fetchedInsights = await insightsTask.ConfigureAwait(false);

            if (requestCts.IsCancellationRequested || sequence != Interlocked.Read(ref _loadSequence))
                return;

            var safeResults = results ?? [];
            var resolvedInsights = ResolveInsightsOrFallback(fetchedInsights, safeResults, hasActiveFilters: search != null || platform != null || opening != null);
            MarshalToUi(() =>
            {
                if (sequence != Interlocked.Read(ref _loadSequence))
                    return;

                ApplyLoadedGames(safeResults);
                if (resolvedInsights != null)
                {
                    Insights = resolvedInsights;
                }
                HasLoadedOnce = true;
                HasError = false;
                ErrorMessage = string.Empty;
                IsLoading = false;
            });
        }
        catch (OperationCanceledException)
        {
            // Stale search/load superseded by a newer request; clear loading only if we are still latest.
            MarshalToUi(() =>
            {
                if (sequence == Interlocked.Read(ref _loadSequence))
                {
                    IsLoading = false;
                }
            });
        }
        catch (Exception ex)
        {
            if (sequence != Interlocked.Read(ref _loadSequence))
                return;

            MarshalToUi(() =>
            {
                if (sequence != Interlocked.Read(ref _loadSequence))
                    return;

                HasLoadedOnce = true;
                HasError = true;
                ErrorMessage = string.IsNullOrWhiteSpace(ex.Message)
                    ? (IsEnglish ? "Unable to reach the local game archive service." : "Không thể kết nối dịch vụ lưu trữ ván đấu cục bộ.")
                    : ex.Message;
                IsLoading = false;
            });
        }
    }

    // --- Commands ---

    [RelayCommand]
    public Task RefreshAsync()
    {
        CancelPendingSearchDebounce();
        return LoadGamesAsync();
    }

    [RelayCommand]
    public Task RetryAsync()
    {
        CancelPendingSearchDebounce();
        return LoadGamesAsync();
    }

    [RelayCommand]
    public Task SelectPlatformAsync(string? platform)
    {
        var normalized = NormalizePlatform(platform);
        CancelPendingSearchDebounce();
        if (string.Equals(SelectedPlatform, normalized, StringComparison.Ordinal))
        {
            return HasLoadedOnce ? Task.CompletedTask : LoadGamesAsync();
        }

        SelectedPlatform = normalized;
        return LoadGamesAsync();
    }

    [RelayCommand]
    public Task ClearSearchAsync()
    {
        CancelPendingSearchDebounce();
        if (string.IsNullOrEmpty(SearchQuery))
            return Task.CompletedTask;

        SetSearchQueryWithoutDebounce(string.Empty);
        return LoadGamesAsync();
    }

    [RelayCommand]
    public Task ClearFiltersAsync()
    {
        CancelPendingSearchDebounce();
        var changed = HasActiveFilters;
        SetSearchQueryWithoutDebounce(string.Empty);
        SelectedPlatform = PlatformAll;
        OpeningFilter = string.Empty;

        return changed || !HasLoadedOnce ? LoadGamesAsync() : Task.CompletedTask;
    }

    [RelayCommand]
    public void ToggleImportPgn()
    {
        IsImportPgnOpen = !IsImportPgnOpen;
        if (!IsImportPgnOpen)
        {
            ImportPgnErrorMessage = string.Empty;
        }
    }

    [RelayCommand]
    public void CloseImportPgn()
    {
        IsImportPgnOpen = false;
        ImportPgnErrorMessage = string.Empty;
    }

    [RelayCommand]
    public async Task ImportPgnAsync()
    {
        if (IsImportingPgn || _disposed)
            return;

        var rawPgn = ImportPgnText?.Trim() ?? string.Empty;
        if (rawPgn.Length == 0)
        {
            ImportPgnErrorMessage = IsEnglish
                ? "Please paste a valid PGN before importing."
                : "Vui lòng dán nội dung PGN hợp lệ trước khi nhập.";
            return;
        }

        IsImportingPgn = true;
        ImportPgnErrorMessage = string.Empty;

        try
        {
            var imported = await _apiClient.ImportPgnAsync(
                new PgnImportRequestDto
                {
                    Pgn = rawPgn,
                    Platform = PlatformPgn
                },
                _lifetimeCts.Token).ConfigureAwait(false);

            if (imported == null || string.IsNullOrWhiteSpace(imported.Summary?.GameId))
            {
                MarshalToUi(() =>
                {
                    ImportPgnErrorMessage = IsEnglish
                        ? "Could not import PGN. Check the notation and verify the local backend is running."
                        : "Không thể nhập PGN. Hãy kiểm tra cú pháp PGN và đảm bảo backend cục bộ đang chạy.";
                });
                return;
            }

            var importedId = imported.Summary.GameId;
            MarshalToUi(() =>
            {
                ImportPgnText = string.Empty;
                ImportPgnErrorMessage = string.Empty;
                IsImportPgnOpen = false;
                SetStatus(
                    IsEnglish ? "PGN imported — opening on Virtual Board." : "Đã nhập PGN — đang mở trên Bàn cờ ảo.",
                    isError: false);

                UpsertSummaryAtTop(imported.Summary);
            });

            // Jump straight to Tab 2 Review Board with the imported game.
            MarshalToUi(() => OpenGameRequested?.Invoke(importedId));
        }
        catch (OperationCanceledException)
        {
            // ViewModel disposed during import.
        }
        catch (Exception ex)
        {
            MarshalToUi(() =>
            {
                ImportPgnErrorMessage = string.IsNullOrWhiteSpace(ex.Message)
                    ? (IsEnglish ? "Failed to import PGN." : "Nhập PGN thất bại.")
                    : ex.Message;
            });
        }
        finally
        {
            MarshalToUi(() => IsImportingPgn = false);
        }
    }

    [RelayCommand]
    public void OpenGame(string? gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        PendingDeleteGameId = null;
        OpenGameRequested?.Invoke(gameId.Trim());
    }

    [RelayCommand]
    public async Task StartDeepReviewAsync(string? gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId) || _disposed)
            return;

        var id = gameId.Trim();
        lock (_reviewGate)
        {
            if (_deepReviewStarting.Contains(id))
                return;

            if (_activeReviewProgress.TryGetValue(id, out var active) && IsInFlightStatus(active.Status))
                return;

            _deepReviewStarting.Add(id);
        }

        MarshalToUi(() =>
        {
            var row = FindRow(id);
            if (row != null)
            {
                row.SetDeepReviewStarting();
            }
        });

        try
        {
            var progress = await _apiClient.StartBatchReviewAsync(id, cancellationToken: _lifetimeCts.Token)
                .ConfigureAwait(false);

            if (progress != null)
            {
                ApplyBatchReviewProgress(progress);
            }
            else
            {
                ClearInFlightReview(id);
                MarshalToUi(() =>
                {
                    SetStatus(
                        IsEnglish
                            ? "Could not start deep analysis for this game."
                            : "Không thể bắt đầu phân tích sâu cho ván đấu này.",
                        isError: true);
                });
            }
        }
        catch (OperationCanceledException)
        {
            ClearInFlightReview(id);
        }
        catch (Exception ex)
        {
            ClearInFlightReview(id);
            MarshalToUi(() =>
            {
                SetStatus(
                    string.IsNullOrWhiteSpace(ex.Message)
                        ? (IsEnglish ? "Deep analysis failed to start." : "Không thể khởi chạy phân tích sâu.")
                        : ex.Message,
                    isError: true);
            });
        }
        finally
        {
            lock (_reviewGate)
            {
                _deepReviewStarting.Remove(id);
            }
        }
    }

    [RelayCommand]
    public async Task ExportPgnAsync(string? gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId) || _disposed)
            return;

        var id = gameId.Trim();
        var row = FindRow(id);
        if (row?.IsExportingPgn == true)
            return;

        MarshalToUi(() =>
        {
            if (row != null)
                row.IsExportingPgn = true;
        });

        try
        {
            var pgn = await _apiClient.ExportPgnAsync(id, _lifetimeCts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(pgn))
            {
                MarshalToUi(() =>
                {
                    SetStatus(
                        IsEnglish ? "No PGN available for this game." : "Không tìm thấy dữ liệu PGN cho ván đấu này.",
                        isError: true);
                });
                return;
            }

            await _copyToClipboard(pgn).ConfigureAwait(false);
            MarshalToUi(() =>
            {
                PgnExported?.Invoke(id, pgn);
                SetStatus(
                    IsEnglish ? "PGN copied to clipboard." : "Đã sao chép PGN vào khay nhớ tạm.",
                    isError: false);
            });
        }
        catch (OperationCanceledException)
        {
            // ViewModel disposed.
        }
        catch (Exception ex)
        {
            MarshalToUi(() =>
            {
                SetStatus(
                    string.IsNullOrWhiteSpace(ex.Message)
                        ? (IsEnglish ? "Failed to export PGN." : "Xuất PGN thất bại.")
                        : ex.Message,
                    isError: true);
            });
        }
        finally
        {
            MarshalToUi(() =>
            {
                var currentRow = FindRow(id);
                if (currentRow != null)
                    currentRow.IsExportingPgn = false;
            });
        }
    }

    [RelayCommand]
    public void RequestDelete(string? gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var id = gameId.Trim();
        if (FindRow(id) == null)
            return;

        PendingDeleteGameId = id;
    }

    [RelayCommand]
    public void CancelDelete()
    {
        PendingDeleteGameId = null;
    }

    [RelayCommand]
    public async Task ConfirmDeleteAsync(string? gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId) || _disposed)
            return;

        var id = gameId.Trim();
        if (!string.Equals(PendingDeleteGameId, id, StringComparison.Ordinal))
            return;

        var targetRow = FindRow(id);
        if (targetRow == null || targetRow.IsDeleting)
            return;

        MarshalToUi(() => targetRow.IsDeleting = true);

        try
        {
            var deleted = await _apiClient.DeleteArchivedGameAsync(id, _lifetimeCts.Token).ConfigureAwait(false);
            MarshalToUi(() =>
            {
                if (deleted)
                {
                    var currentRow = FindRow(id);
                    if (currentRow != null)
                    {
                        Games.Remove(currentRow);
                    }

                    lock (_reviewGate)
                    {
                        _activeReviewProgress.Remove(id);
                    }

                    if (string.Equals(PendingDeleteGameId, id, StringComparison.Ordinal))
                    {
                        PendingDeleteGameId = null;
                    }

                    NotifyCollectionAndViewStates();
                    SetStatus(
                        IsEnglish ? "Game deleted from local archive." : "Đã xóa ván đấu khỏi kho lưu trữ.",
                        isError: false);
                }
                else
                {
                    targetRow.IsDeleting = false;
                    PendingDeleteGameId = null;
                    SetStatus(
                        IsEnglish ? "Could not delete game. Please try again." : "Không thể xóa ván đấu. Vui lòng thử lại.",
                        isError: true);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // ViewModel disposed.
        }
        catch (Exception ex)
        {
            MarshalToUi(() =>
            {
                targetRow.IsDeleting = false;
                PendingDeleteGameId = null;
                SetStatus(
                    string.IsNullOrWhiteSpace(ex.Message)
                        ? (IsEnglish ? "Failed to delete game." : "Xóa ván đấu thất bại.")
                        : ex.Message,
                    isError: true);
            });
        }
    }

    [RelayCommand]
    public void DismissStatus()
    {
        StatusMessage = string.Empty;
        IsStatusError = false;
    }

    /// <summary>
    /// Opens a validated Chess.com / Lichess player profile URL via <see cref="IBrowserLauncherService"/>.
    /// </summary>
    public bool OpenPlayerProfile(string? profileUrl)
    {
        if (string.IsNullOrWhiteSpace(profileUrl))
            return false;

        var opened = _browserLauncher.TryOpenPlayerProfile(profileUrl);
        if (!opened)
        {
            MarshalToUi(() =>
            {
                SetStatus(
                    IsEnglish ? "Could not open player profile link." : "Không thể mở hồ sơ người chơi.",
                    isError: true);
            });
        }

        return opened;
    }

    /// <summary>
    /// Applies real-time archived game creation/update pushed via SignalR ("ReceiveArchivedGameUpdate")
    /// so live in-progress ("Đang đấu") and newly completed games appear/update without manual refresh.
    /// </summary>
    public void ApplyArchivedGameUpdate(ArchivedGameSummaryDto? summary)
    {
        if (summary == null || string.IsNullOrWhiteSpace(summary.GameId) || _disposed)
            return;

        MarshalToUi(() => UpsertSummaryAtTop(summary));
        _ = RefreshInsightsInBackgroundAsync();
    }

    private async Task<PlayerInsightsDto?> SafeGetInsightsAsync(CancellationToken ct)
    {
        try
        {
            return await _apiClient.GetPlayerInsightsAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private async Task RefreshInsightsInBackgroundAsync()
    {
        if (_disposed)
            return;

        var fetched = await SafeGetInsightsAsync(_lifetimeCts.Token).ConfigureAwait(false);
        if (_disposed)
            return;

        MarshalToUi(() =>
        {
            if (fetched != null && fetched.TotalGames > 0)
            {
                Insights = fetched;
            }
            else if (Games.Count > 0)
            {
                Insights = ComputeLocalFallbackInsights(Games.Select(g => g.SummarySnapshot).ToList());
            }
        });
    }

    private static PlayerInsightsDto? ResolveInsightsOrFallback(
        PlayerInsightsDto? fetched,
        IReadOnlyList<ArchivedGameSummaryDto> loadedGames,
        bool hasActiveFilters)
    {
        if (fetched != null && (fetched.TotalGames > 0 || loadedGames.Count == 0))
            return fetched;

        if (!hasActiveFilters && loadedGames.Count > 0)
            return ComputeLocalFallbackInsights(loadedGames);

        return fetched;
    }

    private static PlayerInsightsDto ComputeLocalFallbackInsights(IReadOnlyList<ArchivedGameSummaryDto> summaries)
    {
        int total = summaries.Count, completed = 0, inProgress = 0, wins = 0, draws = 0, losses = 0, accCount = 0;
        double accSum = 0;

        foreach (var g in summaries)
        {
            var res = g.Result?.Trim() ?? "*";
            var userIsBlack = string.Equals(g.UserColor?.Trim(), "b", StringComparison.OrdinalIgnoreCase);
            if (res == "*")
            {
                inProgress++;
            }
            else if (res is "1/2-1/2" or "½-½")
            {
                completed++;
                draws++;
            }
            else if ((res == "1-0" && !userIsBlack) || (res == "0-1" && userIsBlack))
            {
                completed++;
                wins++;
            }
            else if (res is "1-0" or "0-1")
            {
                completed++;
                losses++;
            }

            var userAcc = g.UserAccuracyPercent > 0
                ? g.UserAccuracyPercent
                : (userIsBlack ? g.BlackAccuracyPercent : g.WhiteAccuracyPercent);
            if (userAcc > 0)
            {
                accSum += userAcc;
                accCount++;
            }
        }

        return new PlayerInsightsDto
        {
            TotalGames = total,
            CompletedGames = completed,
            InProgressGames = inProgress,
            Wins = wins,
            Draws = draws,
            Losses = losses,
            WinRatePercent = completed > 0 ? Math.Round(wins * 100.0 / completed, 1) : 0.0,
            AverageUserAccuracyPercent = accCount > 0 ? Math.Round(accSum / accCount, 1) : 0.0
        };
    }

    /// <summary>
    /// Applies real-time batch deep review progress (typically pushed from SignalR "ReceiveBatchReviewProgress").
    /// Updates the matching row's live progress bar and refreshes the list when analysis completes.
    /// </summary>
    public void ApplyBatchReviewProgress(BatchReviewProgressDto? progress)
    {
        if (progress == null || string.IsNullOrWhiteSpace(progress.GameId) || _disposed)
            return;

        var id = progress.GameId.Trim();
        var status = progress.Status?.Trim().ToLowerInvariant() ?? string.Empty;
        var shouldRefreshAfterComplete = false;

        lock (_reviewGate)
        {
            if (IsInFlightStatus(status))
            {
                _activeReviewProgress[id] = progress;
            }
            else
            {
                _activeReviewProgress.Remove(id);
            }
        }

        if (status == "completed")
        {
            shouldRefreshAfterComplete = true;
        }

        MarshalToUi(() =>
        {
            var row = FindRow(id);
            row?.ApplyReviewProgress(progress);

            if (status == "completed")
            {
                SetStatus(
                    IsEnglish ? "Deep analysis complete — accuracy updated." : "Phân tích sâu hoàn tất — đã cập nhật độ chính xác.",
                    isError: false);
            }
            else if (status is "failed" or "error")
            {
                SetStatus(
                    string.IsNullOrWhiteSpace(progress.ErrorMessage)
                        ? (IsEnglish ? "Deep analysis failed." : "Phân tích sâu thất bại.")
                        : progress.ErrorMessage,
                    isError: true);
            }
            else if (status == "cancelled")
            {
                SetStatus(
                    IsEnglish ? "Deep analysis cancelled." : "Đã hủy phân tích sâu.",
                    isError: false);
            }
        });

        if (shouldRefreshAfterComplete)
        {
            _ = LoadGamesAsync();
        }
    }

    // --- Internal Helpers ---

    private void ScheduleDebouncedSearch()
    {
        CancellationTokenSource cts;
        lock (_debounceGate)
        {
            CancelAndDispose(ref _searchDebounceCts);
            if (_disposed)
                return;

            cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _searchDebounceCts = cts;
        }

        _ = RunDebouncedSearchAsync(cts);
    }

    private async Task RunDebouncedSearchAsync(CancellationTokenSource cts)
    {
        try
        {
            if (_searchDebounceDelay > TimeSpan.Zero)
            {
                await Task.Delay(_searchDebounceDelay, cts.Token).ConfigureAwait(false);
            }

            if (cts.IsCancellationRequested || _disposed)
                return;

            await LoadGamesAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Debounce cancelled by newer input or immediate filter/refresh.
        }
    }

    private void CancelPendingSearchDebounce()
    {
        lock (_debounceGate)
        {
            CancelAndDispose(ref _searchDebounceCts);
        }
    }

    private void SetSearchQueryWithoutDebounce(string value)
    {
        Interlocked.Increment(ref _suppressSearchDebounce);
        try
        {
            SearchQuery = value;
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSearchDebounce);
        }
    }

    private void ApplyLoadedGames(IReadOnlyList<ArchivedGameSummaryDto> summaries)
    {
        var pendingId = PendingDeleteGameId;
        var currentLang = L.Language;

        Games.Clear();
        var pendingStillPresent = false;

        foreach (var summary in summaries)
        {
            if (summary == null || string.IsNullOrWhiteSpace(summary.GameId))
                continue;

            var row = new SavedGameRowViewModel(summary, currentLang, this);

            if (!string.IsNullOrEmpty(pendingId) &&
                string.Equals(row.GameId, pendingId, StringComparison.Ordinal))
            {
                row.IsConfirmingDelete = true;
                pendingStillPresent = true;
            }

            BatchReviewProgressDto? activeProgress;
            lock (_reviewGate)
            {
                _activeReviewProgress.TryGetValue(row.GameId, out activeProgress);
            }

            if (activeProgress != null)
            {
                row.ApplyReviewProgress(activeProgress);
            }

            Games.Add(row);
        }

        if (!pendingStillPresent && PendingDeleteGameId != null)
        {
            PendingDeleteGameId = null;
        }

        NotifyCollectionAndViewStates();
    }

    private void UpsertSummaryAtTop(ArchivedGameSummaryDto summary)
    {
        if (summary == null || string.IsNullOrWhiteSpace(summary.GameId))
            return;

        var existing = FindRow(summary.GameId);
        if (existing != null)
        {
            Games.Remove(existing);
        }

        if (MatchesCurrentFilters(summary))
        {
            Games.Insert(0, new SavedGameRowViewModel(summary, L.Language, this));
        }

        HasLoadedOnce = true;
        HasError = false;
        NotifyCollectionAndViewStates();
    }

    private bool MatchesCurrentFilters(ArchivedGameSummaryDto summary)
    {
        if (!IsPlatformAll &&
            !string.Equals(summary.Platform, SelectedPlatform, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (HasSearchQuery)
        {
            var q = SearchQuery.Trim();
            var matchWhite = summary.WhitePlayer?.Username?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;
            var matchBlack = summary.BlackPlayer?.Username?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;
            var matchEco = summary.OpeningEco?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;
            var matchOpening = summary.OpeningName?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;
            if (!matchWhite && !matchBlack && !matchEco && !matchOpening)
                return false;
        }

        return true;
    }

    private SavedGameRowViewModel? FindRow(string gameId)
    {
        for (var i = 0; i < Games.Count; i++)
        {
            if (string.Equals(Games[i].GameId, gameId, StringComparison.Ordinal))
                return Games[i];
        }

        return null;
    }

    private void ClearInFlightReview(string gameId)
    {
        lock (_reviewGate)
        {
            _activeReviewProgress.Remove(gameId);
        }

        MarshalToUi(() =>
        {
            var row = FindRow(gameId);
            row?.ClearInFlightReview();
        });
    }

    private void SetStatus(string message, bool isError)
    {
        IsStatusError = isError;
        StatusMessage = message;
    }

    private void NotifyFilterStateChanged()
    {
        OnPropertyChanged(nameof(HasSearchQuery));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(IsFilteredEmpty));
        OnPropertyChanged(nameof(IsArchiveEmpty));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        NotifyInsightsProperties();
    }

    private void NotifyCollectionAndViewStates()
    {
        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(TotalGamesCount));
        OnPropertyChanged(nameof(GamesCountBadgeText));
        OnPropertyChanged(nameof(ShowInitialLoading));
        OnPropertyChanged(nameof(ShowInlineRefreshing));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFilteredEmpty));
        OnPropertyChanged(nameof(IsArchiveEmpty));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        NotifyInsightsProperties();
    }

    private void OnLocalizationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null &&
            e.PropertyName != nameof(LocalizationService.Language) &&
            e.PropertyName != "Item" &&
            e.PropertyName != "Item[]")
        {
            return;
        }

        MarshalToUi(RefreshLocalizedLabels);
    }

    private void RefreshLocalizedLabels()
    {
        var language = L.Language;
        foreach (var row in Games)
        {
            row.UpdateLocalization(language);
        }

        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(SubtitleText));
        OnPropertyChanged(nameof(GamesCountBadgeText));
        OnPropertyChanged(nameof(SearchPlaceholderText));
        OnPropertyChanged(nameof(ClearSearchTooltip));
        OnPropertyChanged(nameof(FilterAllText));
        OnPropertyChanged(nameof(ClearFiltersText));
        OnPropertyChanged(nameof(RefreshButtonText));
        OnPropertyChanged(nameof(RefreshTooltip));
        OnPropertyChanged(nameof(ImportPgnButtonText));
        OnPropertyChanged(nameof(ImportPgnTooltip));
        OnPropertyChanged(nameof(ImportPgnTitleText));
        OnPropertyChanged(nameof(ImportPgnHintText));
        OnPropertyChanged(nameof(ImportPgnPlaceholderText));
        OnPropertyChanged(nameof(ImportPgnSubmitText));
        OnPropertyChanged(nameof(ImportPgnCancelText));
        OnPropertyChanged(nameof(LoadingText));
        OnPropertyChanged(nameof(ErrorTitleText));
        OnPropertyChanged(nameof(RetryButtonText));
        OnPropertyChanged(nameof(DismissStatusTooltip));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        NotifyInsightsProperties();
    }

    private void MarshalToUi(Action action)
    {
        if (_disposed)
            return;

        _marshalToUi(action);
    }

    private static string NormalizePlatform(string? platform) =>
        platform?.Trim().ToLowerInvariant() switch
        {
            PlatformChessCom or "chesscom" => PlatformChessCom,
            PlatformLichess => PlatformLichess,
            PlatformPgn => PlatformPgn,
            _ => PlatformAll
        };

    private static bool IsInFlightStatus(string? status) =>
        status?.Trim().ToLowerInvariant() is "pending" or "running" or "queued";

    private static void CancelAndDispose(ref CancellationTokenSource? cts)
    {
        var previous = Interlocked.Exchange(ref cts, null);
        if (previous == null)
            return;

        try
        {
            previous.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }
        finally
        {
            previous.Dispose();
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

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        L.PropertyChanged -= OnLocalizationPropertyChanged;

        CancelPendingSearchDebounce();
        lock (_loadGate)
        {
            CancelAndDispose(ref _loadCts);
        }

        try
        {
            _lifetimeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }
        finally
        {
            _lifetimeCts.Dispose();
        }
    }
}

/// <summary>
/// Per-game row ViewModel rendered inside the virtualized Saved Games ListBox.
/// Exposes compiled-binding-safe properties and direct commands for every row action.
/// </summary>
public sealed partial class SavedGameRowViewModel : ObservableObject
{
    private readonly SavedGamesViewModel _owner;
    private readonly ArchivedGameSummaryDto _summary;
    private string _language;
    private BatchReviewProgressDto? _lastProgress;

    public SavedGameRowViewModel(
        ArchivedGameSummaryDto summary,
        string language,
        SavedGamesViewModel owner)
    {
        _summary = summary ?? throw new ArgumentNullException(nameof(summary));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _language = KazakSettings.NormalizeLanguage(language);

        GameId = summary.GameId;
        Platform = summary.Platform?.Trim().ToLowerInvariant() ?? "unknown";
        StartedAtUtc = summary.StartedAtUtc;
        EndedAtUtc = summary.EndedAtUtc;
        TimeControl = string.IsNullOrWhiteSpace(summary.TimeControl) ? null : summary.TimeControl.Trim();
        Result = string.IsNullOrWhiteSpace(summary.Result) ? "*" : summary.Result.Trim();

        WhiteRating = summary.WhitePlayer?.Rating;
        BlackRating = summary.BlackPlayer?.Rating;
        WhiteProfileUrl = ResolveProfileUrl(summary.WhitePlayer, Platform);
        BlackProfileUrl = ResolveProfileUrl(summary.BlackPlayer, Platform);

        OpeningEco = summary.OpeningEco;
        OpeningName = summary.OpeningName;
        TotalPlies = Math.Max(0, summary.TotalPlies);
        IsDeepReviewed = summary.IsDeepReviewed;
        ReviewDepth = summary.ReviewDepth;
        WhiteAccuracyPercent = summary.WhiteAccuracyPercent;
        BlackAccuracyPercent = summary.BlackAccuracyPercent;

        var counts = summary.Counts ?? new TenTierCountsDto();
        BrilliantCount = counts.Brilliant;
        GreatCount = counts.Great;
        MistakeCount = counts.Mistake;
        BlunderCount = counts.Blunder;

        OpenGameCommand = new RelayCommand(() => _owner.OpenGame(GameId));
        StartDeepReviewCommand = new AsyncRelayCommand(() => _owner.StartDeepReviewAsync(GameId));
        ExportPgnCommand = new AsyncRelayCommand(() => _owner.ExportPgnAsync(GameId));
        RequestDeleteCommand = new RelayCommand(() => _owner.RequestDelete(GameId));
        ConfirmDeleteCommand = new AsyncRelayCommand(() => _owner.ConfirmDeleteAsync(GameId));
        CancelDeleteCommand = new RelayCommand(() => _owner.CancelDelete());
        OpenWhiteProfileCommand = new RelayCommand(() => _owner.OpenPlayerProfile(WhiteProfileUrl), () => CanOpenWhiteProfile);
        OpenBlackProfileCommand = new RelayCommand(() => _owner.OpenPlayerProfile(BlackProfileUrl), () => CanOpenBlackProfile);
    }

    private bool IsEnglish => string.Equals(_language, "en", StringComparison.OrdinalIgnoreCase);

    internal ArchivedGameSummaryDto SummarySnapshot => _summary;

    // --- Identity & Metadata ---

    public string GameId { get; }
    public string Platform { get; }
    public DateTime StartedAtUtc { get; }
    public DateTime? EndedAtUtc { get; }
    public string? TimeControl { get; }
    public bool HasTimeControl => !string.IsNullOrEmpty(TimeControl);

    public bool IsChessCom => string.Equals(Platform, SavedGamesViewModel.PlatformChessCom, StringComparison.OrdinalIgnoreCase);
    public bool IsLichess => string.Equals(Platform, SavedGamesViewModel.PlatformLichess, StringComparison.OrdinalIgnoreCase);
    public bool IsPgn => string.Equals(Platform, SavedGamesViewModel.PlatformPgn, StringComparison.OrdinalIgnoreCase);

    public string PlatformBadgeText => Platform switch
    {
        SavedGamesViewModel.PlatformChessCom => "Chess.com",
        SavedGamesViewModel.PlatformLichess => "Lichess",
        SavedGamesViewModel.PlatformPgn => "PGN",
        _ => string.IsNullOrWhiteSpace(Platform) ? "Local" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Platform)
    };

    public string FormattedDateTime
    {
        get
        {
            var stamp = EndedAtUtc ?? StartedAtUtc;
            if (stamp == default)
                return string.Empty;

            var local = stamp.Kind == DateTimeKind.Utc ? stamp.ToLocalTime() : stamp;
            return IsEnglish
                ? local.ToString("MMM dd, yyyy · HH:mm", CultureInfo.InvariantCulture)
                : local.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture);
        }
    }

    // --- Players (both clickable when URL is valid Chess.com/Lichess) ---

    public string WhiteName =>
        !string.IsNullOrWhiteSpace(_summary.WhitePlayer?.Username)
            ? _summary.WhitePlayer.Username.Trim()
            : (IsEnglish ? "White" : "Trắng");

    public int? WhiteRating { get; }
    public bool HasWhiteRating => WhiteRating is > 0;
    public string WhiteRatingText => HasWhiteRating ? $"({WhiteRating!.Value.ToString(CultureInfo.InvariantCulture)})" : string.Empty;
    public string? WhiteProfileUrl { get; }
    public bool CanOpenWhiteProfile => !string.IsNullOrEmpty(WhiteProfileUrl);

    public string BlackName =>
        !string.IsNullOrWhiteSpace(_summary.BlackPlayer?.Username)
            ? _summary.BlackPlayer.Username.Trim()
            : (IsEnglish ? "Black" : "Đen");

    public int? BlackRating { get; }
    public bool HasBlackRating => BlackRating is > 0;
    public string BlackRatingText => HasBlackRating ? $"({BlackRating!.Value.ToString(CultureInfo.InvariantCulture)})" : string.Empty;
    public string? BlackProfileUrl { get; }
    public bool CanOpenBlackProfile => !string.IsNullOrEmpty(BlackProfileUrl);

    // --- Result Badge ---

    public string Result { get; }
    public bool IsInProgress => string.Equals(Result, "*", StringComparison.Ordinal);
    public bool IsWhiteWin => string.Equals(Result, "1-0", StringComparison.Ordinal);
    public bool IsBlackWin => string.Equals(Result, "0-1", StringComparison.Ordinal);
    public bool IsDraw => string.Equals(Result, "1/2-1/2", StringComparison.Ordinal) ||
                          string.Equals(Result, "½-½", StringComparison.Ordinal);
    public bool IsUnknownResult => !IsWhiteWin && !IsBlackWin && !IsDraw;

    public string ResultDisplayText => Result switch
    {
        "*" => IsEnglish ? "Playing" : "Đang đấu",
        "1-0" => "1–0",
        "0-1" => "0–1",
        "1/2-1/2" => "½–½",
        _ => Result
    };

    // --- Opening & Stats ---

    public string? OpeningEco { get; }
    public string? OpeningName { get; }
    public string OpeningDisplayText => OpeningLocalizer.FormatOpening(OpeningEco, OpeningName, _language);
    public bool HasOpening => !string.IsNullOrWhiteSpace(OpeningDisplayText);

    public int TotalPlies { get; }
    public int FullMovesCount => (TotalPlies + 1) / 2;
    public string MovesCountText => IsEnglish
        ? (FullMovesCount == 1 ? "1 move" : $"{FullMovesCount} moves")
        : $"{FullMovesCount} nước";

    public bool IsDeepReviewed { get; private set; }
    public int? ReviewDepth { get; }
    public bool HasReviewDepth => IsDeepReviewed && ReviewDepth is > 0;
    public string ReviewDepthBadgeText => HasReviewDepth ? $"d{ReviewDepth!.Value}" : string.Empty;

    public double WhiteAccuracyPercent { get; }
    public double BlackAccuracyPercent { get; }
    public bool HasAccuracy => IsDeepReviewed || WhiteAccuracyPercent > 0.0 || BlackAccuracyPercent > 0.0;
    public string WhiteAccuracyText => HasAccuracy
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(WhiteAccuracyPercent, 0, 100):0.0}%")
        : string.Empty;
    public string BlackAccuracyText => HasAccuracy
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(BlackAccuracyPercent, 0, 100):0.0}%")
        : string.Empty;

    public int BrilliantCount { get; }
    public bool HasBrilliantCount => BrilliantCount > 0;
    public string BrilliantBadgeText => HasBrilliantCount ? $"!! {BrilliantCount}" : string.Empty;

    public int GreatCount { get; }
    public bool HasGreatCount => GreatCount > 0;

    public int MistakeCount { get; }
    public bool HasMistakeCount => MistakeCount > 0;
    public string MistakeBadgeText => HasMistakeCount ? $"? {MistakeCount}" : string.Empty;

    public int BlunderCount { get; }
    public bool HasBlunderCount => BlunderCount > 0;
    public string BlunderBadgeText => HasBlunderCount ? $"?? {BlunderCount}" : string.Empty;

    public bool HasKeyBadges => HasBrilliantCount || HasBlunderCount || HasMistakeCount;

    // --- Live Deep Review Progress & Action States ---

    [ObservableProperty]
    private bool _isDeepReviewInFlight;

    [ObservableProperty]
    private double _reviewProgressPercent;

    [ObservableProperty]
    private string _reviewProgressText = string.Empty;

    [ObservableProperty]
    private string? _reviewCurrentMoveSan;

    [ObservableProperty]
    private bool _isExportingPgn;

    [ObservableProperty]
    private bool _isConfirmingDelete;

    [ObservableProperty]
    private bool _isDeleting;

    public bool CanStartDeepReview => !IsDeepReviewInFlight && !IsDeleting;
    public bool CanOpenGame => !IsDeleting;
    public bool CanExportPgn => !IsExportingPgn && !IsDeleting;
    public bool CanConfirmDelete => IsConfirmingDelete && !IsDeleting;

    // --- Bilingual Row Labels & Tooltips ---

    public string OpenBoardLabel => IsEnglish ? "Open Board" : "Mở bàn cờ";
    public string OpenBoardTooltip => IsEnglish
        ? "Open this game on the Virtual Board & Review workspace"
        : "Mở ván đấu trên Bàn cờ ảo & Xem lại";

    public string DeepAnalyzeLabel => IsDeepReviewInFlight
        ? (IsEnglish ? "Analyzing..." : "Đang phân tích...")
        : (IsDeepReviewed
            ? (IsEnglish ? "Re-analyze" : "Phân tích lại")
            : (IsEnglish ? "Deep Analyze" : "Phân tích sâu"));

    public string DeepAnalyzeTooltip => IsEnglish
        ? "Run uniform-depth Stockfish deep analysis for this game"
        : "Chạy phân tích sâu Stockfish đồng đều cho toàn bộ ván đấu";

    public string ExportPgnLabel => IsEnglish ? "Export PGN" : "Xuất PGN";
    public string ExportPgnTooltip => IsEnglish ? "Copy game PGN to clipboard" : "Sao chép PGN vào khay nhớ tạm";
    public string DeleteLabel => IsEnglish ? "Delete" : "Xóa";
    public string DeleteTooltip => IsEnglish ? "Delete this archived game" : "Xóa ván đấu khỏi kho lưu trữ";
    public string ConfirmDeletePrompt => IsEnglish ? "Delete this game permanently?" : "Xóa ván đấu này?";
    public string ConfirmDeleteLabel => IsDeleting
        ? (IsEnglish ? "Deleting..." : "Đang xóa...")
        : (IsEnglish ? "Confirm Delete" : "Xác nhận xóa");
    public string CancelDeleteLabel => IsEnglish ? "Cancel" : "Hủy";

    public string WhiteProfileTooltip => CanOpenWhiteProfile
        ? (IsEnglish ? $"Open {WhiteName}'s profile in browser" : $"Mở hồ sơ của {WhiteName} trên trình duyệt")
        : WhiteName;

    public string BlackProfileTooltip => CanOpenBlackProfile
        ? (IsEnglish ? $"Open {BlackName}'s profile in browser" : $"Mở hồ sơ của {BlackName} trên trình duyệt")
        : BlackName;

    public string BrilliantTooltip => IsEnglish ? "Brilliant moves" : "Nước đi thiên tài";
    public string BlunderTooltip => IsEnglish ? "Blunders" : "Nước đi tệ (Blunder)";
    public string MistakeTooltip => IsEnglish ? "Mistakes" : "Sai lầm";
    public string DeepReviewedTooltip => IsEnglish ? "Deep analyzed" : "Đã phân tích sâu";
    public string WhiteAccuracyTooltip => IsEnglish ? $"White accuracy: {WhiteAccuracyText}" : $"Độ chính xác Trắng: {WhiteAccuracyText}";
    public string BlackAccuracyTooltip => IsEnglish ? $"Black accuracy: {BlackAccuracyText}" : $"Độ chính xác Đen: {BlackAccuracyText}";

    // --- Row Commands ---

    public IRelayCommand OpenGameCommand { get; }
    public IAsyncRelayCommand StartDeepReviewCommand { get; }
    public IAsyncRelayCommand ExportPgnCommand { get; }
    public IRelayCommand RequestDeleteCommand { get; }
    public IAsyncRelayCommand ConfirmDeleteCommand { get; }
    public IRelayCommand CancelDeleteCommand { get; }
    public IRelayCommand OpenWhiteProfileCommand { get; }
    public IRelayCommand OpenBlackProfileCommand { get; }

    partial void OnIsDeepReviewInFlightChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStartDeepReview));
        OnPropertyChanged(nameof(DeepAnalyzeLabel));
    }

    partial void OnIsExportingPgnChanged(bool value)
    {
        OnPropertyChanged(nameof(CanExportPgn));
    }

    partial void OnIsConfirmingDeleteChanged(bool value)
    {
        OnPropertyChanged(nameof(CanConfirmDelete));
    }

    partial void OnIsDeletingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStartDeepReview));
        OnPropertyChanged(nameof(CanOpenGame));
        OnPropertyChanged(nameof(CanExportPgn));
        OnPropertyChanged(nameof(CanConfirmDelete));
        OnPropertyChanged(nameof(ConfirmDeleteLabel));
    }

    internal void SetDeepReviewStarting()
    {
        IsDeepReviewInFlight = true;
        ReviewProgressPercent = 0;
        ReviewCurrentMoveSan = null;
        ReviewProgressText = IsEnglish ? "Starting deep analysis..." : "Đang bắt đầu phân tích sâu...";
    }

    internal void ApplyReviewProgress(BatchReviewProgressDto progress)
    {
        _lastProgress = progress;
        var status = progress.Status?.Trim().ToLowerInvariant() ?? string.Empty;

        if (status is "pending" or "running" or "queued")
        {
            IsDeepReviewInFlight = true;
            ReviewProgressPercent = Math.Clamp(progress.PercentComplete, 0, 100);
            ReviewCurrentMoveSan = progress.CurrentMoveSan;
            ReviewProgressText = FormatProgressText(progress);
        }
        else if (status == "completed")
        {
            IsDeepReviewInFlight = false;
            IsDeepReviewed = true;
            ReviewProgressPercent = 100;
            ReviewCurrentMoveSan = null;
            ReviewProgressText = string.Empty;
            OnPropertyChanged(nameof(IsDeepReviewed));
            OnPropertyChanged(nameof(HasAccuracy));
            OnPropertyChanged(nameof(HasReviewDepth));
            OnPropertyChanged(nameof(DeepAnalyzeLabel));
        }
        else
        {
            ClearInFlightReview();
        }
    }

    internal void ClearInFlightReview()
    {
        _lastProgress = null;
        IsDeepReviewInFlight = false;
        ReviewProgressPercent = 0;
        ReviewCurrentMoveSan = null;
        ReviewProgressText = string.Empty;
    }

    internal void UpdateLocalization(string language)
    {
        _language = KazakSettings.NormalizeLanguage(language);

        if (_lastProgress != null && IsDeepReviewInFlight)
        {
            ReviewProgressText = FormatProgressText(_lastProgress);
        }

        OnPropertyChanged(nameof(FormattedDateTime));
        OnPropertyChanged(nameof(ResultDisplayText));
        OnPropertyChanged(nameof(WhiteName));
        OnPropertyChanged(nameof(BlackName));
        OnPropertyChanged(nameof(OpeningDisplayText));
        OnPropertyChanged(nameof(HasOpening));
        OnPropertyChanged(nameof(MovesCountText));
        OnPropertyChanged(nameof(OpenBoardLabel));
        OnPropertyChanged(nameof(OpenBoardTooltip));
        OnPropertyChanged(nameof(DeepAnalyzeLabel));
        OnPropertyChanged(nameof(DeepAnalyzeTooltip));
        OnPropertyChanged(nameof(ExportPgnLabel));
        OnPropertyChanged(nameof(ExportPgnTooltip));
        OnPropertyChanged(nameof(DeleteLabel));
        OnPropertyChanged(nameof(DeleteTooltip));
        OnPropertyChanged(nameof(ConfirmDeletePrompt));
        OnPropertyChanged(nameof(ConfirmDeleteLabel));
        OnPropertyChanged(nameof(CancelDeleteLabel));
        OnPropertyChanged(nameof(WhiteProfileTooltip));
        OnPropertyChanged(nameof(BlackProfileTooltip));
        OnPropertyChanged(nameof(BrilliantTooltip));
        OnPropertyChanged(nameof(BlunderTooltip));
        OnPropertyChanged(nameof(MistakeTooltip));
        OnPropertyChanged(nameof(DeepReviewedTooltip));
        OnPropertyChanged(nameof(WhiteAccuracyTooltip));
        OnPropertyChanged(nameof(BlackAccuracyTooltip));
    }

    private string FormatProgressText(BatchReviewProgressDto progress)
    {
        var pct = Math.Clamp(progress.PercentComplete, 0, 100);
        var moveSuffix = !string.IsNullOrWhiteSpace(progress.CurrentMoveSan)
            ? $" · {progress.CurrentMoveSan.Trim()}"
            : string.Empty;
        var plyInfo = progress.TotalPlies > 0
            ? $" ({progress.CompletedPlies}/{progress.TotalPlies})"
            : string.Empty;

        return IsEnglish
            ? string.Create(CultureInfo.InvariantCulture, $"Analyzing {pct:0}%{plyInfo}{moveSuffix}")
            : string.Create(CultureInfo.InvariantCulture, $"Đang phân tích {pct:0}%{plyInfo}{moveSuffix}");
    }

    private static string? ResolveProfileUrl(PlayerProfileDto? player, string fallbackPlatform)
    {
        if (player == null)
            return null;

        if (BrowserLauncherService.IsAllowedPlayerProfileUrl(player.ProfileUrl, out var explicitUrl))
            return explicitUrl;

        var username = player.Username?.Trim();
        if (string.IsNullOrWhiteSpace(username))
            return null;

        var platform = (player.Platform ?? fallbackPlatform)?.Trim().ToLowerInvariant();
        var candidate = platform switch
        {
            SavedGamesViewModel.PlatformChessCom => $"https://www.chess.com/member/{username}",
            SavedGamesViewModel.PlatformLichess => $"https://lichess.org/@/{username}",
            _ => null
        };

        return BrowserLauncherService.IsAllowedPlayerProfileUrl(candidate, out var inferredUrl)
            ? inferredUrl
            : null;
    }
}
