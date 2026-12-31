using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.Views.Controls;

namespace Kazak.Desktop.ViewModels;

public enum RetryVerdictKind
{
    None = 0,
    Evaluating = 1,
    Passed = 2,
    Failed = 3
}

/// <summary>
/// Reactive bilingual (VI/EN) text resolver scoped to the Game Review workspace.
/// Subscribes to <see cref="LocalizationService"/> without modifying LocalizationService.cs.
/// Strictly contains zero emojis and zero narrative coach explanations.
/// </summary>
public sealed class ReviewLocalizedText : ObservableObject, IDisposable
{
    private static readonly IReadOnlyDictionary<string, string> Vi = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["WorkspaceEmptyTitle"] = "Chưa chọn ván đấu",
        ["WorkspaceEmptySubtitle"] = "Nhập PGN hoặc chọn ván từ Lịch sử để xem lại trực quan",
        ["BtnBackToHistory"] = "Quay lại Lịch sử",
        ["TopBarSandboxBadge"] = "Nhánh giả định",
        ["TopBarRetryBadge"] = "Thử lại nước sai",
        ["BtnFirstMove"] = "Đầu ván",
        ["BtnPrevMove"] = "Lùi 1 nước",
        ["BtnNextMove"] = "Tiến 1 nước",
        ["BtnLastMove"] = "Cuối ván",
        ["BtnFlipBoard"] = "Xoay bàn (F)",
        ["BtnToggleBestArrow"] = "Mũi tên tốt nhất",
        ["BtnToggleTopPv"] = "Top 3 nhánh",
        ["BtnToggleThreat"] = "Mũi tên đe dọa",
        ["BtnReturnMainLine"] = "Quay về nhánh chính",
        ["SectionPlayersHeader"] = "So sánh kỳ thủ",
        ["LabelAccuracy"] = "Chính xác",
        ["LabelPerfElo"] = "Elo ước tính",
        ["LabelWhite"] = "Trắng",
        ["LabelBlack"] = "Đen",
        ["OpenProfileTooltip"] = "Mở hồ sơ kỳ thủ trên trình duyệt",
        ["SectionEvalGraph"] = "Biểu đồ lợi thế",
        ["LabelPly"] = "Nước",
        ["SectionRetryMistake"] = "Thử lại nước sai",
        ["BtnStartRetry"] = "Thử lại nước sai",
        ["BtnExitRetry"] = "Thoát thử lại",
        ["BtnRetryAgain"] = "Thử lại",
        ["BtnRevealBest"] = "Xem nước mạnh nhất",
        ["BtnNextMistake"] = "Nước sai tiếp",
        ["RetryNoMistakes"] = "Không có nước sai",
        ["RetryPromptLabel"] = "Tìm nước đi tốt hơn trên bàn cờ",
        ["RetryEvaluating"] = "Đang đánh giá...",
        ["RetryPassedLabel"] = "Đạt — Nước đi mạnh hơn",
        ["RetryFailedLabel"] = "Chưa đạt — Vẫn là sai lầm",
        ["RetrySuspendedHint"] = "Mũi tên gợi ý tạm ẩn trong chế độ Thử lại nước sai",
        ["SectionSummaryBadges"] = "Huy hiệu tổng đạt được trong trận đấu",
        ["SectionTally"] = "Phân loại 10 cấp nước đi",
        ["TierBrilliant"] = "Thiên tài",
        ["TierGreat"] = "Xuất sắc",
        ["TierBest"] = "Tốt nhất",
        ["TierExcellent"] = "Rất tốt",
        ["TierGood"] = "Tốt",
        ["TierBook"] = "Sách khai cuộc",
        ["TierInaccuracy"] = "Thiếu chính xác",
        ["TierMistake"] = "Sai lầm",
        ["TierMiss"] = "Bỏ lỡ",
        ["TierBlunder"] = "Nước đi tệ",
        ["BadgeBrilliantTitle"] = "Nước thiên tài",
        ["BadgeHighAccTitle"] = "Độ chính xác cao",
        ["BadgeSolidAccTitle"] = "Thi đấu ổn định",
        ["BadgeZeroBlunderTitle"] = "Không nước đi tệ",
        ["BadgeBookMasterTitle"] = "Thuộc khai cuộc",
        ["BadgeTacticalTitle"] = "Chiến thuật sắc bén",
        ["SectionMoveList"] = "Danh sách nước đi",
        ["MoveListEmpty"] = "Chưa có nước đi",
        ["BtnDeepAnalyze"] = "Phân tích sâu toàn ván",
        ["BtnCancelAnalyze"] = "Hủy",
        ["BtnImportPgn"] = "Nhập PGN",
        ["BtnExportPgn"] = "Xuất PGN",
        ["PgnImportPlaceholder"] = "Dán chuỗi PGN vào đây...",
        ["BtnConfirmImport"] = "Nạp ván đấu",
        ["BtnCloseImport"] = "Đóng",
        ["StatusAnalyzing"] = "Đang phân tích sâu",
        ["StatusAnalyzeDone"] = "Đã hoàn tất phân tích sâu",
        ["StatusAnalyzeCancelled"] = "Đã hủy phân tích sâu",
        ["StatusAnalyzeFailed"] = "Phân tích sâu thất bại",
        ["StatusPgnImported"] = "Đã nhập PGN thành công",
        ["StatusPgnImportFailed"] = "Không thể đọc PGN",
        ["StatusPgnExported"] = "Đã sao chép PGN",
        ["StatusPgnExportFailed"] = "Không có dữ liệu PGN để xuất",
        ["StatusProfileUnavailable"] = "Không có liên kết hồ sơ hợp lệ",
        ["SandboxAnalyzing"] = "Đang tính nhánh giả định...",
        ["SandboxHeader"] = "Nhánh giả định",
        ["TopPvLabel"] = "Top 3 biến"
    };

    private static readonly IReadOnlyDictionary<string, string> En = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["WorkspaceEmptyTitle"] = "No game loaded",
        ["WorkspaceEmptySubtitle"] = "Import a PGN or select a game from Saved Games to review",
        ["BtnBackToHistory"] = "Back to Saved Games",
        ["TopBarSandboxBadge"] = "What-If Sandbox",
        ["TopBarRetryBadge"] = "Retry Mistake",
        ["BtnFirstMove"] = "First",
        ["BtnPrevMove"] = "Previous",
        ["BtnNextMove"] = "Next",
        ["BtnLastMove"] = "Last",
        ["BtnFlipBoard"] = "Flip (F)",
        ["BtnToggleBestArrow"] = "Best Arrow",
        ["BtnToggleTopPv"] = "Top-3 PV",
        ["BtnToggleThreat"] = "Threat Arrow",
        ["BtnReturnMainLine"] = "Back to main line",
        ["SectionPlayersHeader"] = "Player Comparison",
        ["LabelAccuracy"] = "Accuracy",
        ["LabelPerfElo"] = "Est. Rating",
        ["LabelWhite"] = "White",
        ["LabelBlack"] = "Black",
        ["OpenProfileTooltip"] = "Open player profile in browser",
        ["SectionEvalGraph"] = "Advantage Graph",
        ["LabelPly"] = "Ply",
        ["SectionRetryMistake"] = "Retry Mistakes",
        ["BtnStartRetry"] = "Retry Mistakes",
        ["BtnExitRetry"] = "Exit Retry",
        ["BtnRetryAgain"] = "Try Again",
        ["BtnRevealBest"] = "Show Best",
        ["BtnNextMistake"] = "Next Mistake",
        ["RetryNoMistakes"] = "No mistakes found",
        ["RetryPromptLabel"] = "Play a stronger move on the board",
        ["RetryEvaluating"] = "Evaluating...",
        ["RetryPassedLabel"] = "Pass — Stronger move found",
        ["RetryFailedLabel"] = "Still a mistake",
        ["RetrySuspendedHint"] = "Hint arrows are paused during Retry Mistake mode",
        ["SectionSummaryBadges"] = "Game Summary Badges",
        ["SectionTally"] = "10-Tier Classification Tally",
        ["TierBrilliant"] = "Brilliant",
        ["TierGreat"] = "Great",
        ["TierBest"] = "Best",
        ["TierExcellent"] = "Excellent",
        ["TierGood"] = "Good",
        ["TierBook"] = "Book",
        ["TierInaccuracy"] = "Inaccuracy",
        ["TierMistake"] = "Mistake",
        ["TierMiss"] = "Miss",
        ["TierBlunder"] = "Blunder",
        ["BadgeBrilliantTitle"] = "Brilliant Move",
        ["BadgeHighAccTitle"] = "Precision Master",
        ["BadgeSolidAccTitle"] = "Solid Play",
        ["BadgeZeroBlunderTitle"] = "Zero Blunders",
        ["BadgeBookMasterTitle"] = "Opening Book",
        ["BadgeTacticalTitle"] = "Tactical Edge",
        ["SectionMoveList"] = "Move List",
        ["MoveListEmpty"] = "No moves yet",
        ["BtnDeepAnalyze"] = "Deep Analyze",
        ["BtnCancelAnalyze"] = "Cancel",
        ["BtnImportPgn"] = "Import PGN",
        ["BtnExportPgn"] = "Export PGN",
        ["PgnImportPlaceholder"] = "Paste PGN text here...",
        ["BtnConfirmImport"] = "Load PGN",
        ["BtnCloseImport"] = "Close",
        ["StatusAnalyzing"] = "Deep analyzing",
        ["StatusAnalyzeDone"] = "Deep analysis complete",
        ["StatusAnalyzeCancelled"] = "Deep analysis cancelled",
        ["StatusAnalyzeFailed"] = "Deep analysis failed",
        ["StatusPgnImported"] = "PGN imported",
        ["StatusPgnImportFailed"] = "Failed to import PGN",
        ["StatusPgnExported"] = "PGN copied to clipboard",
        ["StatusPgnExportFailed"] = "No PGN data available",
        ["StatusProfileUnavailable"] = "Player profile link unavailable",
        ["SandboxAnalyzing"] = "Evaluating variation...",
        ["SandboxHeader"] = "What-If Line",
        ["TopPvLabel"] = "Top-3 Lines"
    };

    private readonly LocalizationService _localization;

    public ReviewLocalizedText(LocalizationService localization)
    {
        _localization = localization;
        _localization.PropertyChanged += OnLocalizationPropertyChanged;
    }

    public string Language => _localization.Language;

    public string this[string key]
    {
        get
        {
            var table = string.Equals(_localization.Language, "en", StringComparison.OrdinalIgnoreCase) ? En : Vi;
            return table.TryGetValue(key, out var val) ? val : key;
        }
    }

    private void OnLocalizationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(LocalizationService.Language) ||
            e.PropertyName is "Item" or "Item[]")
        {
            OnPropertyChanged(nameof(Language));
            OnPropertyChanged("Item");
            OnPropertyChanged("Item[]");
        }
    }

    public void Dispose()
    {
        _localization.PropertyChanged -= OnLocalizationPropertyChanged;
    }
}

public sealed class ClassificationTallyRowViewModel : ObservableObject
{
    public string TierKey { get; }
    public string Symbol { get; }
    public IBrush BadgeBrush { get; }
    public IBrush BadgeForegroundBrush { get; }
    public int WhiteCount { get; }
    public int BlackCount { get; }

    private string _label;
    public string Label
    {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    public ClassificationTallyRowViewModel(
        string tierKey,
        string label,
        string symbol,
        IBrush badgeBrush,
        IBrush badgeForegroundBrush,
        int whiteCount,
        int blackCount)
    {
        TierKey = tierKey;
        _label = label;
        Symbol = symbol;
        BadgeBrush = badgeBrush;
        BadgeForegroundBrush = badgeForegroundBrush;
        WhiteCount = whiteCount;
        BlackCount = blackCount;
    }
}

public sealed class GameSummaryBadgeViewModel : ObservableObject
{
    public string TitleKey { get; }
    public string ValueText { get; }
    public string Symbol { get; }
    public IBrush AccentBrush { get; }

    private string _title;
    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public GameSummaryBadgeViewModel(string titleKey, string title, string valueText, string symbol, IBrush accentBrush)
    {
        TitleKey = titleKey;
        _title = title;
        ValueText = valueText;
        Symbol = symbol;
        AccentBrush = accentBrush;
    }
}

public sealed class SandboxPvItemViewModel
{
    public int Rank { get; init; }
    public string ScoreText { get; init; } = string.Empty;
    public string MoveText { get; init; } = string.Empty;
    public bool IsBrilliant { get; init; }
}

public sealed class MovePairRowViewModel : ObservableObject
{
    public int MoveNumber { get; }
    public string MoveNumberLabel => $"{MoveNumber}.";

    public int WhitePly { get; }
    public string WhiteSan { get; }
    public string WhiteTierLabel { get; }
    public bool HasWhiteTierLabel => !string.IsNullOrEmpty(WhiteTierLabel);
    public string WhiteBadgeSymbol { get; }
    public IBrush WhiteBadgeBrush { get; }
    public IBrush WhiteBadgeFgBrush { get; }
    public bool HasWhiteBadge => !string.IsNullOrEmpty(WhiteBadgeSymbol);
    public bool HasWhiteMove => WhitePly > 0;

    public int BlackPly { get; }
    public string BlackSan { get; }
    public string BlackTierLabel { get; }
    public bool HasBlackTierLabel => !string.IsNullOrEmpty(BlackTierLabel);
    public string BlackBadgeSymbol { get; }
    public IBrush BlackBadgeBrush { get; }
    public IBrush BlackBadgeFgBrush { get; }
    public bool HasBlackBadge => !string.IsNullOrEmpty(BlackBadgeSymbol);
    public bool HasBlackMove => BlackPly > 0;

    private bool _isWhiteSelected;
    public bool IsWhiteSelected
    {
        get => _isWhiteSelected;
        set => SetProperty(ref _isWhiteSelected, value);
    }

    private bool _isBlackSelected;
    public bool IsBlackSelected
    {
        get => _isBlackSelected;
        set => SetProperty(ref _isBlackSelected, value);
    }

    public IRelayCommand SelectWhiteCommand { get; }
    public IRelayCommand SelectBlackCommand { get; }

    public MovePairRowViewModel(
        int moveNumber,
        int whitePly,
        string whiteSan,
        string whiteBadgeSymbol,
        IBrush whiteBadgeBrush,
        IBrush whiteBadgeFgBrush,
        int blackPly,
        string blackSan,
        string blackBadgeSymbol,
        IBrush blackBadgeBrush,
        IBrush blackBadgeFgBrush,
        Action<int> onJumpToPly,
        string whiteTierLabel = "",
        string blackTierLabel = "")
    {
        MoveNumber = moveNumber;
        WhitePly = whitePly;
        WhiteSan = whiteSan;
        WhiteTierLabel = whiteTierLabel;
        WhiteBadgeSymbol = whiteBadgeSymbol;
        WhiteBadgeBrush = whiteBadgeBrush;
        WhiteBadgeFgBrush = whiteBadgeFgBrush;
        BlackPly = blackPly;
        BlackSan = blackSan;
        BlackTierLabel = blackTierLabel;
        BlackBadgeSymbol = blackBadgeSymbol;
        BlackBadgeBrush = blackBadgeBrush;
        BlackBadgeFgBrush = blackBadgeFgBrush;

        SelectWhiteCommand = new RelayCommand(() =>
        {
            if (WhitePly > 0)
                onJumpToPly(WhitePly);
        });

        SelectBlackCommand = new RelayCommand(() =>
        {
            if (BlackPly > 0)
                onJumpToPly(BlackPly);
        });
    }
}

/// <summary>
/// ViewModel powering Tab 2 ("Bàn cờ & Xem lại") — Chess.com-style interactive 2D
/// virtual board, advantage graph, 10-tier classification tally, clickable player profiles,
/// Retry Mistake training mode, What-If Sandbox variation analysis, deep batch review, and PGN import/export.
/// </summary>
public sealed partial class GameReviewWorkspaceViewModel : ObservableObject, IDisposable
{
    private static readonly IBrush BrushBrilliant = new SolidColorBrush(Color.Parse("#A855F7"));
    private static readonly IBrush BrushGreat = new SolidColorBrush(Color.Parse("#5C8BB0"));
    private static readonly IBrush BrushBest = new SolidColorBrush(Color.Parse("#96BC4B"));
    private static readonly IBrush BrushExcellent = new SolidColorBrush(Color.Parse("#96BC4B"));
    private static readonly IBrush BrushGood = new SolidColorBrush(Color.Parse("#96AF8B"));
    private static readonly IBrush BrushBook = new SolidColorBrush(Color.Parse("#A88865"));
    private static readonly IBrush BrushInaccuracy = new SolidColorBrush(Color.Parse("#F7C631"));
    private static readonly IBrush BrushMistake = new SolidColorBrush(Color.Parse("#E58F2A"));
    private static readonly IBrush BrushMiss = new SolidColorBrush(Color.Parse("#FF7769"));
    private static readonly IBrush BrushBlunder = new SolidColorBrush(Color.Parse("#CA3431"));
    private static readonly IBrush BrushNeutral = new SolidColorBrush(Color.Parse("#64748B"));
    private static readonly IBrush BrushWhiteText = new SolidColorBrush(Colors.White);
    private static readonly IBrush BrushDarkText = new SolidColorBrush(Color.Parse("#181B24"));

    private readonly IKazakApiClient _apiClient;
    private readonly IBrowserLauncherService _browserLauncher;
    private readonly LocalizationService _localization;
    private readonly IKazakHubClient? _hubClient;
    private readonly Func<KazakSettings>? _settingsProvider;
    private readonly Func<string, Task>? _clipboardCopyAsync;
    private readonly Action<Action> _uiDispatcher;

    private KazakSettings _baseSettings;
    private ArchivedGameDetailDto? _currentDetail;
    private List<ArchivedGameMoveDto> _mainMoves = [];
    private List<int> _mistakePlies = [];
    private int _sandboxAnchorPly;
    private readonly List<string> _sandboxSans = [];
    private CancellationTokenSource? _sandboxCts;
    private bool _retryRevealBestOverride;
    private bool _suppressSelectedPlySync;
    private bool _disposed;

    public ReviewLocalizedText T { get; }

    public ObservableCollection<EvalGraphPoint> EvalGraphPoints { get; } = [];
    public ObservableCollection<MovePairRowViewModel> MoveRows { get; } = [];
    public ObservableCollection<ClassificationTallyRowViewModel> ClassificationTallyRows { get; } = [];
    public ObservableCollection<GameSummaryBadgeViewModel> SummaryBadges { get; } = [];
    public ObservableCollection<SandboxPvItemViewModel> SandboxPvLines { get; } = [];

    [ObservableProperty] private bool _hasLoadedGame;
    [ObservableProperty] private string _currentGameId = string.Empty;
    [ObservableProperty] private string _gameResultText = "*";
    [ObservableProperty] private string _openingDisplayText = string.Empty;
    [ObservableProperty] private bool _hasOpeningDisplay;

    // Player headers & comparison
    [ObservableProperty] private string _whitePlayerName = "White";
    [ObservableProperty] private string _whiteRatingText = "—";
    [ObservableProperty] private string? _whiteProfileUrl;
    [ObservableProperty] private string _whiteAccuracyText = "0.0%";
    [ObservableProperty] private string _whiteEstEloText = "—";

    [ObservableProperty] private string _blackPlayerName = "Black";
    [ObservableProperty] private string _blackRatingText = "—";
    [ObservableProperty] private string? _blackProfileUrl;
    [ObservableProperty] private string _blackAccuracyText = "0.0%";
    [ObservableProperty] private string _blackEstEloText = "—";

    // Board visual state
    [ObservableProperty] private string _boardFen = DesktopChessBoard.StartFen;
    [ObservableProperty] private bool _isFlipped;
    [ObservableProperty] private int _selectedPly;
    [ObservableProperty] private int _maxPly;
    [ObservableProperty] private int _evaluationWhiteCp;
    [ObservableProperty] private string _evaluationText = "0.00";
    [ObservableProperty] private string? _lastMoveUci;
    [ObservableProperty] private string? _bestMoveUci;
    [ObservableProperty] private bool _bestMoveIsBrilliant;
    [ObservableProperty] private string? _playedMoveClassification;
    [ObservableProperty] private string? _threatMoveUci;
    [ObservableProperty] private IReadOnlyList<MoveInfo> _topPvMoves = [];
    [ObservableProperty] private string _arrowTheme = KazakSettings.DefaultArrowTheme;
    [ObservableProperty] private double _arrowOpacity = KazakSettings.DefaultArrowOpacity;

    // Non-destructive arrow preferences (user intent preserved across Retry Mistake toggles)
    [ObservableProperty] private bool _userShowBestArrow = true;
    [ObservableProperty] private bool _userShowTopPvArrows = true;
    [ObservableProperty] private bool _userShowThreatArrow;

    // Effective policy-resolved board overlay visibility & control interactivity
    [ObservableProperty] private BoardInteractionMode _interactionMode = BoardInteractionMode.ReviewNormal;
    [ObservableProperty] private bool _effectiveShowBestArrow = true;
    [ObservableProperty] private bool _effectiveShowTopPvArrows = true;
    [ObservableProperty] private bool _effectiveShowThreatArrow;
    [ObservableProperty] private bool _isBestArrowControlEnabled = true;
    [ObservableProperty] private bool _isTopPvControlEnabled = true;
    [ObservableProperty] private bool _isThreatArrowControlEnabled = true;
    [ObservableProperty] private bool _isRetrySuspensionNoticeVisible;

    // What-If Sandbox state
    [ObservableProperty] private bool _isInSandboxMode;
    [ObservableProperty] private bool _isSandboxAnalyzing;
    [ObservableProperty] private string _sandboxLineText = string.Empty;

    // Retry Mistake state (strictly visual verdict + numeric eval, zero prose)
    [ObservableProperty] private bool _isInRetryMistakeMode;
    [ObservableProperty] private int _retryMistakeIndex;
    [ObservableProperty] private int _retryTotalMistakes;
    [ObservableProperty] private int _retrySolvedCount;
    [ObservableProperty] private RetryVerdictKind _retryVerdict = RetryVerdictKind.None;
    [ObservableProperty] private string _retryPlayedSan = string.Empty;
    [ObservableProperty] private string _retryEvalDeltaText = string.Empty;

    // Batch deep review progress & cancellation
    [ObservableProperty] private bool _isBatchReviewRunning;
    [ObservableProperty] private bool _isBatchReviewBusy;
    [ObservableProperty] private double _batchReviewPercent;
    [ObservableProperty] private int _batchReviewCompletedPlies;
    [ObservableProperty] private int _batchReviewTotalPlies;
    [ObservableProperty] private string _batchReviewStatusText = string.Empty;

    // Inline PGN import/export
    [ObservableProperty] private bool _isPgnImportOpen;
    [ObservableProperty] private string _pgnImportText = string.Empty;
    [ObservableProperty] private bool _isImportingPgn;
    [ObservableProperty] private bool _isExportingPgn;
    [ObservableProperty] private string? _lastExportedPgn;
    [ObservableProperty] private string _statusNotice = string.Empty;
    [ObservableProperty] private bool _hasStatusNotice;

    public event EventHandler<ArchivedGameDetailDto>? GameImported;
    public event Action? BackToHistoryRequested;

    [RelayCommand]
    public void BackToHistory()
    {
        BackToHistoryRequested?.Invoke();
    }

    public GameReviewWorkspaceViewModel(
        IKazakApiClient apiClient,
        IBrowserLauncherService browserLauncher,
        LocalizationService localization,
        IKazakHubClient? hubClient = null,
        Func<KazakSettings>? settingsProvider = null,
        Func<string, Task>? clipboardCopyAsync = null,
        Action<Action>? uiDispatcher = null)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _browserLauncher = browserLauncher ?? throw new ArgumentNullException(nameof(browserLauncher));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _hubClient = hubClient;
        _settingsProvider = settingsProvider;
        _clipboardCopyAsync = clipboardCopyAsync;
        _uiDispatcher = uiDispatcher ?? (action => action());

        _baseSettings = KazakSettings.Normalize(_settingsProvider?.Invoke());
        T = new ReviewLocalizedText(_localization);
        _localization.PropertyChanged += OnLocalizationChanged;

        if (_hubClient != null)
            _hubClient.BatchReviewProgressReceived += OnHubBatchReviewProgress;

        RebuildEmptyTally();
        RecomputeEffectivePolicy();
    }

    public string TopPlayerName => IsFlipped ? WhitePlayerName : BlackPlayerName;
    public string TopPlayerRatingText => IsFlipped ? WhiteRatingText : BlackRatingText;
    public string? TopPlayerProfileUrl => IsFlipped ? WhiteProfileUrl : BlackProfileUrl;
    public bool TopPlayerIsWhite => IsFlipped;

    public string BottomPlayerName => IsFlipped ? BlackPlayerName : WhitePlayerName;
    public string BottomPlayerRatingText => IsFlipped ? BlackRatingText : WhiteRatingText;
    public string? BottomPlayerProfileUrl => IsFlipped ? BlackProfileUrl : WhiteProfileUrl;
    public bool BottomPlayerIsWhite => !IsFlipped;

    public bool HasWhiteProfileUrl => !string.IsNullOrWhiteSpace(WhiteProfileUrl);
    public bool HasBlackProfileUrl => !string.IsNullOrWhiteSpace(BlackProfileUrl);
    public bool HasTopProfileUrl => !string.IsNullOrWhiteSpace(TopPlayerProfileUrl);
    public bool HasBottomProfileUrl => !string.IsNullOrWhiteSpace(BottomPlayerProfileUrl);

    public bool HasMistakesToRetry => RetryTotalMistakes > 0;
    public string RetryCounterText => RetryTotalMistakes > 0
        ? $"{RetryMistakeIndex + 1} / {RetryTotalMistakes}"
        : "0 / 0";
    public bool IsRetryPassed => RetryVerdict == RetryVerdictKind.Passed;
    public bool IsRetryFailed => RetryVerdict == RetryVerdictKind.Failed;
    public bool IsRetryEvaluating => RetryVerdict == RetryVerdictKind.Evaluating;
    public bool IsRetryPrompting => IsInRetryMistakeMode && RetryVerdict == RetryVerdictKind.None;

    public bool HasSummaryBadges => SummaryBadges.Count > 0;
    public bool HasMoveRows => MoveRows.Count > 0;
    public bool HasSandboxPvLines => SandboxPvLines.Count > 0;
    public bool CanStartBatchReview => HasLoadedGame && !IsBatchReviewRunning && !IsBatchReviewBusy;
    public string PlyCounterText => $"{SelectedPly} / {MaxPly}";

    public void UpdateSettings(KazakSettings? settings)
    {
        _baseSettings = KazakSettings.Normalize(settings);
        RecomputeEffectivePolicy();
    }

    public async Task LoadGameByIdAsync(string gameId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var detail = await _apiClient.GetArchivedGameDetailAsync(gameId, ct);
        if (detail != null)
            LoadGame(detail);
    }

    public void LoadGame(ArchivedGameDetailDto detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        CancelPendingSandboxAnalysis();
        _currentDetail = detail;
        _mainMoves = detail.Moves?.OrderBy(m => m.Ply).ToList() ?? [];
        _sandboxSans.Clear();
        _retryRevealBestOverride = false;

        HasLoadedGame = true;
        CurrentGameId = detail.Summary.GameId ?? string.Empty;
        GameResultText = string.IsNullOrWhiteSpace(detail.Summary.Result) ? "*" : detail.Summary.Result;

        WhitePlayerName = string.IsNullOrWhiteSpace(detail.Summary.WhitePlayer?.Username)
            ? T["LabelWhite"]
            : detail.Summary.WhitePlayer.Username.Trim();
        WhiteRatingText = detail.Summary.WhitePlayer?.Rating is > 0
            ? detail.Summary.WhitePlayer.Rating.Value.ToString(CultureInfo.InvariantCulture)
            : "—";
        WhiteProfileUrl = detail.Summary.WhitePlayer?.ProfileUrl;
        WhiteAccuracyText = FormatAccuracy(detail.Summary.WhiteAccuracyPercent);
        WhiteEstEloText = detail.Summary.EstimatedWhiteElo is > 0
            ? detail.Summary.EstimatedWhiteElo.Value.ToString(CultureInfo.InvariantCulture)
            : "—";

        BlackPlayerName = string.IsNullOrWhiteSpace(detail.Summary.BlackPlayer?.Username)
            ? T["LabelBlack"]
            : detail.Summary.BlackPlayer.Username.Trim();
        BlackRatingText = detail.Summary.BlackPlayer?.Rating is > 0
            ? detail.Summary.BlackPlayer.Rating.Value.ToString(CultureInfo.InvariantCulture)
            : "—";
        BlackProfileUrl = detail.Summary.BlackPlayer?.ProfileUrl;
        BlackAccuracyText = FormatAccuracy(detail.Summary.BlackAccuracyPercent);
        BlackEstEloText = detail.Summary.EstimatedBlackElo is > 0
            ? detail.Summary.EstimatedBlackElo.Value.ToString(CultureInfo.InvariantCulture)
            : "—";

        IsFlipped = string.Equals(detail.Summary.UserColor?.Trim(), "b", StringComparison.OrdinalIgnoreCase);
        RefreshOpeningText();

        // Populate Eval Graph points (Ply 0 = starting position + every played ply)
        EvalGraphPoints.Clear();
        EvalGraphPoints.Add(new EvalGraphPoint(0, 0, "Unknown", true, "Start"));
        foreach (var move in _mainMoves)
        {
            var whiteCp = ToWhiteEval(move.EvalAfterCp, move.FenAfter);
            EvalGraphPoints.Add(new EvalGraphPoint(
                Ply: move.Ply,
                EvalWhiteCp: whiteCp,
                Classification: move.Classification ?? "Unknown",
                IsWhiteMove: string.Equals(move.Color, "w", StringComparison.OrdinalIgnoreCase),
                Label: move.PlayedMoveSan ?? move.PlayedMoveUci));
        }

        // Populate 2-column virtualized Move List
        MoveRows.Clear();
        for (var i = 0; i < _mainMoves.Count; i += 2)
        {
            var whiteMove = _mainMoves[i];
            var blackMove = (i + 1 < _mainMoves.Count) ? _mainMoves[i + 1] : null;
            var moveNum = whiteMove.MoveNumber > 0 ? whiteMove.MoveNumber : (i / 2) + 1;

            var (wSym, wBg, wFg) = GetBadgeStyle(whiteMove.Classification);
            var (bSym, bBg, bFg) = blackMove != null
                ? GetBadgeStyle(blackMove.Classification)
                : (string.Empty, BrushNeutral, BrushWhiteText);

            MoveRows.Add(new MovePairRowViewModel(
                moveNumber: moveNum,
                whitePly: whiteMove.Ply,
                whiteSan: whiteMove.PlayedMoveSan ?? EvalFormatter.FormatUciMove(whiteMove.PlayedMoveUci),
                whiteBadgeSymbol: wSym,
                whiteBadgeBrush: wBg,
                whiteBadgeFgBrush: wFg,
                blackPly: blackMove?.Ply ?? 0,
                blackSan: blackMove != null ? (blackMove.PlayedMoveSan ?? EvalFormatter.FormatUciMove(blackMove.PlayedMoveUci)) : string.Empty,
                blackBadgeSymbol: bSym,
                blackBadgeBrush: bBg,
                blackBadgeFgBrush: bFg,
                onJumpToPly: ply => JumpToPly(ply)));
        }

        // Collect mistake plies (Blunder / Mistake / Miss)
        _mistakePlies = _mainMoves
            .Where(m => IsRetryableMistake(m.Classification))
            .Select(m => m.Ply)
            .ToList();
        RetryTotalMistakes = _mistakePlies.Count;
        RetryMistakeIndex = 0;
        RetrySolvedCount = 0;
        RetryVerdict = RetryVerdictKind.None;
        RetryPlayedSan = string.Empty;
        RetryEvalDeltaText = string.Empty;

        RebuildTally(detail.WhiteCounts, detail.BlackCounts);
        RebuildSummaryBadges(detail);

        MaxPly = _mainMoves.Count;
        SetInteractionMode(BoardInteractionMode.ReviewNormal);
        ApplyMainLinePly(0);

        NotifyPlayerBarChanged();
        OnPropertyChanged(nameof(HasMoveRows));
        OnPropertyChanged(nameof(HasSummaryBadges));
        OnPropertyChanged(nameof(HasMistakesToRetry));
        OnPropertyChanged(nameof(RetryCounterText));
        OnPropertyChanged(nameof(CanStartBatchReview));
        OnPropertyChanged(nameof(PlyCounterText));
    }

    partial void OnSelectedPlyChanged(int value)
    {
        if (_suppressSelectedPlySync)
            return;

        JumpToPly(value);
    }

    partial void OnIsFlippedChanged(bool value)
    {
        NotifyPlayerBarChanged();
    }

    partial void OnRetryVerdictChanged(RetryVerdictKind value)
    {
        OnPropertyChanged(nameof(IsRetryPassed));
        OnPropertyChanged(nameof(IsRetryFailed));
        OnPropertyChanged(nameof(IsRetryEvaluating));
        OnPropertyChanged(nameof(IsRetryPrompting));
    }

    partial void OnIsInRetryMistakeModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRetryPrompting));
    }

    partial void OnRetryMistakeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(RetryCounterText));
    }

    partial void OnRetryTotalMistakesChanged(int value)
    {
        OnPropertyChanged(nameof(HasMistakesToRetry));
        OnPropertyChanged(nameof(RetryCounterText));
    }

    partial void OnIsBatchReviewRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStartBatchReview));
    }

    partial void OnIsBatchReviewBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStartBatchReview));
    }

    partial void OnHasLoadedGameChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStartBatchReview));
    }

    [RelayCommand]
    public void FirstMove() => JumpToPly(0);

    [RelayCommand]
    public void PreviousMove() => JumpToPly(Math.Max(0, SelectedPly - 1));

    [RelayCommand]
    public void NextMove() => JumpToPly(Math.Min(MaxPly, SelectedPly + 1));

    [RelayCommand]
    public void LastMove() => JumpToPly(MaxPly);

    [RelayCommand]
    public void JumpToPly(int ply)
    {
        var clamped = Math.Clamp(ply, 0, MaxPly);

        if (InteractionMode == BoardInteractionMode.ReviewWhatIfSandbox)
        {
            CancelPendingSandboxAnalysis();
            _sandboxSans.Clear();
            SandboxLineText = string.Empty;
            SandboxPvLines.Clear();
            OnPropertyChanged(nameof(HasSandboxPvLines));
            SetInteractionMode(BoardInteractionMode.ReviewNormal);
        }
        else if (InteractionMode == BoardInteractionMode.ReviewRetryMistake)
        {
            SetInteractionMode(BoardInteractionMode.ReviewNormal);
        }

        ApplyMainLinePly(clamped);
    }

    [RelayCommand]
    public void FlipBoard()
    {
        IsFlipped = !IsFlipped;
    }

    [RelayCommand]
    public void ToggleBestArrow()
    {
        if (!IsBestArrowControlEnabled)
            return;

        UserShowBestArrow = !UserShowBestArrow;
        RecomputeEffectivePolicy();
    }

    [RelayCommand]
    public void ToggleTopPv()
    {
        if (!IsTopPvControlEnabled)
            return;

        UserShowTopPvArrows = !UserShowTopPvArrows;
        RecomputeEffectivePolicy();
    }

    [RelayCommand]
    public void ToggleThreatArrow()
    {
        if (!IsThreatArrowControlEnabled)
            return;

        UserShowThreatArrow = !UserShowThreatArrow;
        RecomputeEffectivePolicy();
    }

    [RelayCommand]
    public void ReturnToMainLine()
    {
        CancelPendingSandboxAnalysis();
        _sandboxSans.Clear();
        SandboxLineText = string.Empty;
        SandboxPvLines.Clear();
        OnPropertyChanged(nameof(HasSandboxPvLines));

        var restorePly = Math.Clamp(_sandboxAnchorPly, 0, MaxPly);
        SetInteractionMode(BoardInteractionMode.ReviewNormal);
        ApplyMainLinePly(restorePly);
    }

    [RelayCommand]
    public void ToggleRetryMistake()
    {
        if (InteractionMode == BoardInteractionMode.ReviewRetryMistake)
        {
            CancelPendingSandboxAnalysis();
            _retryRevealBestOverride = false;
            RetryVerdict = RetryVerdictKind.None;
            SetInteractionMode(BoardInteractionMode.ReviewNormal);
            ApplyMainLinePly(Math.Clamp(SelectedPly, 0, MaxPly));
            return;
        }

        if (_mistakePlies.Count == 0)
        {
            SetStatusNotice(T["RetryNoMistakes"]);
            return;
        }

        // Mutually exclusive with What-If Sandbox
        CancelPendingSandboxAnalysis();
        _sandboxSans.Clear();
        SandboxLineText = string.Empty;
        SandboxPvLines.Clear();
        OnPropertyChanged(nameof(HasSandboxPvLines));

        RetryMistakeIndex = 0;
        SetInteractionMode(BoardInteractionMode.ReviewRetryMistake);
        LoadCurrentRetryMistakePosition();
    }

    [RelayCommand]
    public void NextMistake()
    {
        if (_mistakePlies.Count == 0)
            return;

        if (InteractionMode != BoardInteractionMode.ReviewRetryMistake)
            SetInteractionMode(BoardInteractionMode.ReviewRetryMistake);

        RetryMistakeIndex = (RetryMistakeIndex + 1) % _mistakePlies.Count;
        LoadCurrentRetryMistakePosition();
    }

    [RelayCommand]
    public void PreviousMistake()
    {
        if (_mistakePlies.Count == 0)
            return;

        if (InteractionMode != BoardInteractionMode.ReviewRetryMistake)
            SetInteractionMode(BoardInteractionMode.ReviewRetryMistake);

        RetryMistakeIndex = (RetryMistakeIndex - 1 + _mistakePlies.Count) % _mistakePlies.Count;
        LoadCurrentRetryMistakePosition();
    }

    [RelayCommand]
    public void ResetRetryAttempt()
    {
        if (InteractionMode != BoardInteractionMode.ReviewRetryMistake)
            return;

        LoadCurrentRetryMistakePosition();
    }

    [RelayCommand]
    public void RevealRetryBestMove()
    {
        if (InteractionMode != BoardInteractionMode.ReviewRetryMistake)
            return;

        _retryRevealBestOverride = true;
        RecomputeEffectivePolicy();
    }

    [RelayCommand]
    public async Task BoardMovePlayedAsync(BoardMovePlayedArgs? args)
    {
        if (args == null)
            return;

        if (InteractionMode == BoardInteractionMode.ReviewRetryMistake)
        {
            await HandleRetryMistakeMoveAsync(args);
            return;
        }

        await HandleWhatIfSandboxMoveAsync(args);
    }

    [RelayCommand]
    public void OpenPlayerProfile(string? profileUrl)
    {
        if (string.IsNullOrWhiteSpace(profileUrl) || !_browserLauncher.TryOpenPlayerProfile(profileUrl))
            SetStatusNotice(T["StatusProfileUnavailable"]);
    }

    [RelayCommand]
    public async Task StartBatchReviewAsync()
    {
        if (!HasLoadedGame || string.IsNullOrWhiteSpace(CurrentGameId) || IsBatchReviewRunning || IsBatchReviewBusy)
            return;

        IsBatchReviewBusy = true;
        IsBatchReviewRunning = true;
        BatchReviewPercent = 0;
        BatchReviewCompletedPlies = 0;
        BatchReviewTotalPlies = MaxPly;
        BatchReviewStatusText = T["StatusAnalyzing"];

        try
        {
            var depth = _baseSettings.EngineDepth ?? KazakSettings.DeepDepth;
            var initial = await _apiClient.StartBatchReviewAsync(CurrentGameId, depth);
            if (initial != null)
            {
                ApplyBatchReviewProgress(initial);
            }
            else
            {
                IsBatchReviewRunning = false;
                BatchReviewStatusText = T["StatusAnalyzeFailed"];
                SetStatusNotice(T["StatusAnalyzeFailed"]);
            }
        }
        catch
        {
            IsBatchReviewRunning = false;
            BatchReviewStatusText = T["StatusAnalyzeFailed"];
            SetStatusNotice(T["StatusAnalyzeFailed"]);
        }
        finally
        {
            IsBatchReviewBusy = false;
        }
    }

    [RelayCommand]
    public async Task CancelBatchReviewAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentGameId) || (!IsBatchReviewRunning && !IsBatchReviewBusy))
            return;

        IsBatchReviewBusy = true;
        try
        {
            await _apiClient.CancelBatchReviewAsync(CurrentGameId);
            IsBatchReviewRunning = false;
            BatchReviewStatusText = T["StatusAnalyzeCancelled"];
            SetStatusNotice(T["StatusAnalyzeCancelled"]);
        }
        catch
        {
            IsBatchReviewRunning = false;
        }
        finally
        {
            IsBatchReviewBusy = false;
        }
    }

    public void ApplyBatchReviewProgress(BatchReviewProgressDto progress)
    {
        if (progress == null)
            return;

        if (!string.IsNullOrWhiteSpace(CurrentGameId) &&
            !string.IsNullOrWhiteSpace(progress.GameId) &&
            !string.Equals(progress.GameId, CurrentGameId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        BatchReviewCompletedPlies = Math.Max(0, progress.CompletedPlies);
        BatchReviewTotalPlies = Math.Max(0, progress.TotalPlies);
        BatchReviewPercent = Math.Clamp(progress.PercentComplete, 0, 100);

        var status = progress.Status?.Trim().ToLowerInvariant() ?? "pending";
        if (status is "completed" or "done")
        {
            IsBatchReviewRunning = false;
            BatchReviewPercent = 100;
            BatchReviewStatusText = T["StatusAnalyzeDone"];
            SetStatusNotice(T["StatusAnalyzeDone"]);
            _ = ReloadCurrentGameSafelyAsync(progress.GameId);
        }
        else if (status is "cancelled" or "canceled")
        {
            IsBatchReviewRunning = false;
            BatchReviewStatusText = T["StatusAnalyzeCancelled"];
            SetStatusNotice(T["StatusAnalyzeCancelled"]);
        }
        else if (status is "failed" or "error")
        {
            IsBatchReviewRunning = false;
            BatchReviewStatusText = progress.ErrorMessage ?? T["StatusAnalyzeFailed"];
            SetStatusNotice(T["StatusAnalyzeFailed"]);
        }
        else
        {
            IsBatchReviewRunning = true;
            var suffix = BatchReviewTotalPlies > 0
                ? $" ({BatchReviewCompletedPlies}/{BatchReviewTotalPlies})"
                : string.Empty;
            BatchReviewStatusText = $"{T["StatusAnalyzing"]}{suffix}";
        }
    }

    [RelayCommand]
    public void TogglePgnImportPanel()
    {
        IsPgnImportOpen = !IsPgnImportOpen;
    }

    [RelayCommand]
    public async Task ImportPgnAsync()
    {
        if (IsImportingPgn || string.IsNullOrWhiteSpace(PgnImportText))
            return;

        IsImportingPgn = true;
        try
        {
            var imported = await _apiClient.ImportPgnAsync(new PgnImportRequestDto
            {
                Pgn = PgnImportText.Trim(),
                RunDeepReview = false
            });

            if (imported != null)
            {
                LoadGame(imported);
                PgnImportText = string.Empty;
                IsPgnImportOpen = false;
                SetStatusNotice(T["StatusPgnImported"]);
                GameImported?.Invoke(this, imported);
            }
            else
            {
                SetStatusNotice(T["StatusPgnImportFailed"]);
            }
        }
        catch
        {
            SetStatusNotice(T["StatusPgnImportFailed"]);
        }
        finally
        {
            IsImportingPgn = false;
        }
    }

    [RelayCommand]
    public async Task ExportPgnAsync()
    {
        if (IsExportingPgn)
            return;

        IsExportingPgn = true;
        try
        {
            string? pgn = null;
            if (!string.IsNullOrWhiteSpace(CurrentGameId))
                pgn = await _apiClient.ExportPgnAsync(CurrentGameId);

            if (string.IsNullOrWhiteSpace(pgn))
                pgn = _currentDetail?.Pgn;

            if (string.IsNullOrWhiteSpace(pgn))
            {
                SetStatusNotice(T["StatusPgnExportFailed"]);
                return;
            }

            LastExportedPgn = pgn;
            if (_clipboardCopyAsync != null)
                await _clipboardCopyAsync(pgn);

            SetStatusNotice(T["StatusPgnExported"]);
        }
        catch
        {
            SetStatusNotice(T["StatusPgnExportFailed"]);
        }
        finally
        {
            IsExportingPgn = false;
        }
    }

    private async Task HandleWhatIfSandboxMoveAsync(BoardMovePlayedArgs args)
    {
        if (InteractionMode != BoardInteractionMode.ReviewWhatIfSandbox)
        {
            _sandboxAnchorPly = SelectedPly;
            _sandboxSans.Clear();
            SetInteractionMode(BoardInteractionMode.ReviewWhatIfSandbox);
        }

        _sandboxSans.Add(args.San);
        SandboxLineText = string.Join(" ", _sandboxSans);
        BoardFen = args.FenAfter;
        LastMoveUci = args.Uci;
        PlayedMoveClassification = null;
        BestMoveUci = null;
        BestMoveIsBrilliant = false;
        ThreatMoveUci = null;

        CancelPendingSandboxAnalysis();
        var cts = new CancellationTokenSource();
        _sandboxCts = cts;
        IsSandboxAnalyzing = true;

        try
        {
            var result = await _apiClient.AnalyzeSandboxPositionAsync(
                args.FenAfter,
                depth: 16,
                multiPv: 3,
                includeThreat: EffectiveShowThreatArrow,
                cancellationToken: cts.Token);

            if (cts.IsCancellationRequested || InteractionMode != BoardInteractionMode.ReviewWhatIfSandbox)
                return;

            if (result != null)
            {
                // Backend AnalysisResult.Evaluation is already White-perspective, whereas BestMoves[i].Score is active-side.
                var whiteCp = ToWhiteEval(result.Evaluation, args.FenAfter);
                EvaluationWhiteCp = whiteCp;
                EvaluationText = EvalFormatter.FormatScore(whiteCp);
                TopPvMoves = result.BestMoves ?? [];
                BestMoveUci = TopPvMoves.FirstOrDefault()?.Move;
                BestMoveIsBrilliant = result.BrilliantMove != null || TopPvMoves.FirstOrDefault()?.IsBrilliant == true;
                ThreatMoveUci = result.ThreatMove;
                UpdateSandboxPvList(TopPvMoves, args.FenAfter);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer sandbox move or returning to main line.
        }
        catch
        {
            // Keep board interactive even when backend is offline.
        }
        finally
        {
            if (ReferenceEquals(_sandboxCts, cts))
                IsSandboxAnalyzing = false;
        }
    }

    private async Task HandleRetryMistakeMoveAsync(BoardMovePlayedArgs args)
    {
        var mistakeMove = GetCurrentRetryMistakeMove();
        if (mistakeMove == null)
            return;

        BoardFen = args.FenAfter;
        LastMoveUci = args.Uci;
        RetryPlayedSan = args.San;
        RetryVerdict = RetryVerdictKind.Evaluating;
        RetryEvalDeltaText = string.Empty;

        CancelPendingSandboxAnalysis();
        var cts = new CancellationTokenSource();
        _sandboxCts = cts;

        try
        {
            var exactBest = !string.IsNullOrWhiteSpace(mistakeMove.BestMoveUci) &&
                            string.Equals(args.Uci, mistakeMove.BestMoveUci.Trim(), StringComparison.OrdinalIgnoreCase);

            var evalResult = await _apiClient.AnalyzeSandboxPositionAsync(
                args.FenAfter,
                depth: 14,
                multiPv: 3,
                includeThreat: false,
                cancellationToken: cts.Token);

            if (cts.IsCancellationRequested || InteractionMode != BoardInteractionMode.ReviewRetryMistake)
                return;

            var moverIsWhite = string.Equals(mistakeMove.Color, "w", StringComparison.OrdinalIgnoreCase);
            var preWhiteCp = ToWhiteEval(mistakeMove.EvalBeforeCp, mistakeMove.FenBefore);
            var mistakeAfterWhiteCp = ToWhiteEval(mistakeMove.EvalAfterCp, mistakeMove.FenAfter);

            int retryAfterWhiteCp;
            if (evalResult != null)
            {
                // Backend AnalysisResult.Evaluation is already White-perspective.
                retryAfterWhiteCp = ToWhiteEval(evalResult.Evaluation, args.FenAfter);
                EvaluationWhiteCp = retryAfterWhiteCp;
                EvaluationText = EvalFormatter.FormatScore(retryAfterWhiteCp);
            }
            else
            {
                retryAfterWhiteCp = exactBest ? preWhiteCp : mistakeAfterWhiteCp;
            }

            var preMoverCp = moverIsWhite ? preWhiteCp : -preWhiteCp;
            var retryMoverCp = moverIsWhite ? retryAfterWhiteCp : -retryAfterWhiteCp;
            var mistakeMoverCp = moverIsWhite ? mistakeAfterWhiteCp : -mistakeAfterWhiteCp;

            var cpLossFromBest = Math.Max(0, preMoverCp - retryMoverCp);
            var improvementOverMistake = retryMoverCp - mistakeMoverCp;

            var passed = exactBest || cpLossFromBest <= 60 || (improvementOverMistake >= 100 && cpLossFromBest <= 120);

            RetryEvalDeltaText = EvalFormatter.FormatScore(retryAfterWhiteCp);
            PlayedMoveClassification = passed ? (exactBest ? "Best" : "Good") : "Mistake";
            RetryVerdict = passed ? RetryVerdictKind.Passed : RetryVerdictKind.Failed;
            if (passed)
                RetrySolvedCount++;
        }
        catch (OperationCanceledException)
        {
            // Cancelled when navigating away.
        }
        catch
        {
            RetryVerdict = RetryVerdictKind.Failed;
        }
    }

    private void LoadCurrentRetryMistakePosition()
    {
        CancelPendingSandboxAnalysis();
        _retryRevealBestOverride = false;
        RetryVerdict = RetryVerdictKind.None;
        RetryPlayedSan = string.Empty;
        RetryEvalDeltaText = string.Empty;

        var mistake = GetCurrentRetryMistakeMove();
        if (mistake == null)
            return;

        _suppressSelectedPlySync = true;
        SelectedPly = Math.Max(0, mistake.Ply - 1);
        _suppressSelectedPlySync = false;
        OnPropertyChanged(nameof(PlyCounterText));

        BoardFen = !string.IsNullOrWhiteSpace(mistake.FenBefore) ? mistake.FenBefore : DesktopChessBoard.StartFen;
        LastMoveUci = mistake.Ply > 1 ? _mainMoves[mistake.Ply - 2].PlayedMoveUci : null;
        BestMoveUci = mistake.BestMoveUci;
        BestMoveIsBrilliant = false;
        PlayedMoveClassification = null;
        ThreatMoveUci = null;
        TopPvMoves = [];

        var preWhiteCp = ToWhiteEval(mistake.EvalBeforeCp, mistake.FenBefore);
        EvaluationWhiteCp = preWhiteCp;
        EvaluationText = EvalFormatter.FormatScore(preWhiteCp);

        UpdateMoveListSelection(SelectedPly);
        RecomputeEffectivePolicy();
    }

    private ArchivedGameMoveDto? GetCurrentRetryMistakeMove()
    {
        if (_mistakePlies.Count == 0 || RetryMistakeIndex < 0 || RetryMistakeIndex >= _mistakePlies.Count)
            return null;

        var ply = _mistakePlies[RetryMistakeIndex];
        return _mainMoves.FirstOrDefault(m => m.Ply == ply);
    }

    private void ApplyMainLinePly(int ply)
    {
        _suppressSelectedPlySync = true;
        SelectedPly = ply;
        _suppressSelectedPlySync = false;
        OnPropertyChanged(nameof(PlyCounterText));

        if (ply <= 0 || _mainMoves.Count == 0)
        {
            BoardFen = _mainMoves.Count > 0 && !string.IsNullOrWhiteSpace(_mainMoves[0].FenBefore)
                ? _mainMoves[0].FenBefore
                : DesktopChessBoard.StartFen;
            LastMoveUci = null;
            BestMoveUci = _mainMoves.Count > 0 ? _mainMoves[0].BestMoveUci : null;
            BestMoveIsBrilliant = false;
            PlayedMoveClassification = null;
            ThreatMoveUci = null;
            TopPvMoves = _mainMoves.Count > 0 ? (_mainMoves[0].TopLines ?? []) : [];
            EvaluationWhiteCp = 0;
            EvaluationText = "0.00";
            UpdateSandboxPvList(TopPvMoves, BoardFen);
            UpdateMoveListSelection(0);
            return;
        }

        var move = _mainMoves[Math.Clamp(ply - 1, 0, _mainMoves.Count - 1)];
        BoardFen = !string.IsNullOrWhiteSpace(move.FenAfter) ? move.FenAfter : DesktopChessBoard.StartFen;
        LastMoveUci = move.PlayedMoveUci;
        BestMoveUci = move.BestMoveUci;
        BestMoveIsBrilliant = string.Equals(move.Classification, "Brilliant", StringComparison.OrdinalIgnoreCase);
        PlayedMoveClassification = move.Classification;
        TopPvMoves = move.TopLines ?? [];
        ThreatMoveUci = null;

        var whiteCp = ToWhiteEval(move.EvalAfterCp, move.FenAfter);
        EvaluationWhiteCp = whiteCp;
        EvaluationText = EvalFormatter.FormatScore(whiteCp);

        var pvFen = !string.IsNullOrWhiteSpace(move.FenBefore) ? move.FenBefore : BoardFen;
        UpdateSandboxPvList(TopPvMoves, pvFen);
        UpdateMoveListSelection(move.Ply);
    }

    private void SetInteractionMode(BoardInteractionMode mode)
    {
        InteractionMode = mode;
        IsInSandboxMode = mode == BoardInteractionMode.ReviewWhatIfSandbox;
        IsInRetryMistakeMode = mode == BoardInteractionMode.ReviewRetryMistake;
        RecomputeEffectivePolicy();
    }

    private void RecomputeEffectivePolicy()
    {
        var currentSettings = KazakSettings.Normalize(_settingsProvider?.Invoke() ?? _baseSettings);

        // Project user's review arrow preferences non-destructively into a cloned snapshot
        // so EffectiveAnalysisPolicy resolves exact board interactivity & visibility.
        var snapshot = currentSettings.Clone();
        snapshot.ShowArrows = UserShowBestArrow || UserShowTopPvArrows || UserShowThreatArrow;
        snapshot.BestMoveOnly = !UserShowTopPvArrows;
        snapshot.ShowThreatArrow = UserShowThreatArrow;

        var policy = EffectiveAnalysisPolicy.Resolve(snapshot, InteractionMode);

        ArrowTheme = policy.EffectiveArrowTheme;
        ArrowOpacity = policy.EffectiveArrowOpacity;

        EffectiveShowBestArrow = (policy.EffectiveBoardShowBestArrow && UserShowBestArrow) ||
                                 (InteractionMode == BoardInteractionMode.ReviewRetryMistake && _retryRevealBestOverride);
        EffectiveShowTopPvArrows = policy.EffectiveBoardShowTopPv && UserShowTopPvArrows;
        EffectiveShowThreatArrow = policy.EffectiveBoardShowThreatArrow && UserShowThreatArrow;

        IsBestArrowControlEnabled = !policy.BoardBestArrowControl.IsSuspendedByRetryMistake;
        IsTopPvControlEnabled = !policy.BoardTopPvControl.IsSuspendedByRetryMistake && !policy.IsSuspendedByBullet;
        IsThreatArrowControlEnabled = !policy.BoardThreatArrowControl.IsSuspendedByRetryMistake && !policy.IsSuspendedByBullet;
        IsRetrySuspensionNoticeVisible = policy.IsSuspendedByRetryMistake;
    }

    private void UpdateMoveListSelection(int activePly)
    {
        foreach (var row in MoveRows)
        {
            row.IsWhiteSelected = activePly > 0 && row.WhitePly == activePly;
            row.IsBlackSelected = activePly > 0 && row.BlackPly == activePly;
        }
    }

    private void UpdateSandboxPvList(IReadOnlyList<MoveInfo> lines, string fen)
    {
        SandboxPvLines.Clear();
        var count = Math.Min(3, lines.Count);
        for (var i = 0; i < count; i++)
        {
            var line = lines[i];
            var whiteCp = EvalFormatter.ToWhitePerspective(line.Score, fen);
            SandboxPvLines.Add(new SandboxPvItemViewModel
            {
                Rank = i + 1,
                ScoreText = EvalFormatter.FormatScore(whiteCp),
                MoveText = !string.IsNullOrWhiteSpace(line.San) ? line.San! : EvalFormatter.FormatUciMove(line.Move),
                IsBrilliant = line.IsBrilliant
            });
        }
        OnPropertyChanged(nameof(HasSandboxPvLines));
    }

    private void RebuildEmptyTally() => RebuildTally(new TenTierCountsDto(), new TenTierCountsDto());

    private void RebuildTally(TenTierCountsDto? white, TenTierCountsDto? black)
    {
        var w = white ?? new TenTierCountsDto();
        var b = black ?? new TenTierCountsDto();

        ClassificationTallyRows.Clear();
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierBrilliant", T["TierBrilliant"], "!!", BrushBrilliant, BrushWhiteText, w.Brilliant, b.Brilliant));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierGreat", T["TierGreat"], "!", BrushGreat, BrushWhiteText, w.Great, b.Great));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierBest", T["TierBest"], "*", BrushBest, BrushWhiteText, w.Best, b.Best));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierExcellent", T["TierExcellent"], "+", BrushExcellent, BrushWhiteText, w.Excellent, b.Excellent));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierGood", T["TierGood"], "v", BrushGood, BrushWhiteText, w.Good, b.Good));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierBook", T["TierBook"], "B", BrushBook, BrushWhiteText, w.Book, b.Book));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierInaccuracy", T["TierInaccuracy"], "?!", BrushInaccuracy, BrushDarkText, w.Inaccuracy, b.Inaccuracy));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierMistake", T["TierMistake"], "?", BrushMistake, BrushWhiteText, w.Mistake, b.Mistake));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierMiss", T["TierMiss"], "x", BrushMiss, BrushWhiteText, w.Miss, b.Miss));
        ClassificationTallyRows.Add(new ClassificationTallyRowViewModel("TierBlunder", T["TierBlunder"], "??", BrushBlunder, BrushWhiteText, w.Blunder, b.Blunder));
    }

    private void RebuildSummaryBadges(ArchivedGameDetailDto detail)
    {
        SummaryBadges.Clear();
        var totalBrilliant = (detail.WhiteCounts?.Brilliant ?? 0) + (detail.BlackCounts?.Brilliant ?? 0);
        var totalGreat = (detail.WhiteCounts?.Great ?? 0) + (detail.BlackCounts?.Great ?? 0);
        var totalBook = (detail.WhiteCounts?.Book ?? 0) + (detail.BlackCounts?.Book ?? 0);
        var totalBlunder = (detail.WhiteCounts?.Blunder ?? 0) + (detail.BlackCounts?.Blunder ?? 0);
        var maxAcc = Math.Max(detail.Summary.WhiteAccuracyPercent, detail.Summary.BlackAccuracyPercent);

        if (totalBrilliant > 0)
            SummaryBadges.Add(new GameSummaryBadgeViewModel("BadgeBrilliantTitle", T["BadgeBrilliantTitle"], $"x{totalBrilliant}", "!!", BrushBrilliant));

        if (maxAcc >= 90.0)
            SummaryBadges.Add(new GameSummaryBadgeViewModel("BadgeHighAccTitle", T["BadgeHighAccTitle"], FormatAccuracy(maxAcc), "*", BrushBest));
        else if (maxAcc >= 80.0)
            SummaryBadges.Add(new GameSummaryBadgeViewModel("BadgeSolidAccTitle", T["BadgeSolidAccTitle"], FormatAccuracy(maxAcc), "+", BrushGood));

        if (totalBlunder == 0 && _mainMoves.Count >= 6)
            SummaryBadges.Add(new GameSummaryBadgeViewModel("BadgeZeroBlunderTitle", T["BadgeZeroBlunderTitle"], "0", "v", BrushBest));

        if (totalGreat >= 2)
            SummaryBadges.Add(new GameSummaryBadgeViewModel("BadgeTacticalTitle", T["BadgeTacticalTitle"], $"x{totalGreat}", "!", BrushGreat));

        if (totalBook >= 4)
            SummaryBadges.Add(new GameSummaryBadgeViewModel("BadgeBookMasterTitle", T["BadgeBookMasterTitle"], $"x{totalBook}", "B", BrushBook));
    }

    private void RefreshOpeningText()
    {
        if (_currentDetail == null)
        {
            OpeningDisplayText = string.Empty;
            HasOpeningDisplay = false;
            return;
        }

        OpeningDisplayText = OpeningLocalizer.FormatOpening(
            _currentDetail.Summary.OpeningEco,
            _currentDetail.Summary.OpeningName,
            _localization.Language);
        HasOpeningDisplay = !string.IsNullOrWhiteSpace(OpeningDisplayText);
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshOpeningText();
        foreach (var row in ClassificationTallyRows)
            row.Label = T[row.TierKey];
        foreach (var badge in SummaryBadges)
            badge.Title = T[badge.TitleKey];
    }

    private void OnHubBatchReviewProgress(BatchReviewProgressDto progress)
    {
        _uiDispatcher(() => ApplyBatchReviewProgress(progress));
    }

    private async Task ReloadCurrentGameSafelyAsync(string? gameId)
    {
        var targetId = !string.IsNullOrWhiteSpace(gameId) ? gameId : CurrentGameId;
        if (string.IsNullOrWhiteSpace(targetId))
            return;

        try
        {
            var refreshed = await _apiClient.GetArchivedGameDetailAsync(targetId);
            if (refreshed != null)
                _uiDispatcher(() => LoadGame(refreshed));
        }
        catch
        {
            // Keep existing game state if refresh fails transiently.
        }
    }

    private void NotifyPlayerBarChanged()
    {
        OnPropertyChanged(nameof(TopPlayerName));
        OnPropertyChanged(nameof(TopPlayerRatingText));
        OnPropertyChanged(nameof(TopPlayerProfileUrl));
        OnPropertyChanged(nameof(TopPlayerIsWhite));
        OnPropertyChanged(nameof(BottomPlayerName));
        OnPropertyChanged(nameof(BottomPlayerRatingText));
        OnPropertyChanged(nameof(BottomPlayerProfileUrl));
        OnPropertyChanged(nameof(BottomPlayerIsWhite));
        OnPropertyChanged(nameof(HasWhiteProfileUrl));
        OnPropertyChanged(nameof(HasBlackProfileUrl));
        OnPropertyChanged(nameof(HasTopProfileUrl));
        OnPropertyChanged(nameof(HasBottomProfileUrl));
    }

    private void SetStatusNotice(string message)
    {
        StatusNotice = message;
        HasStatusNotice = !string.IsNullOrWhiteSpace(message);
    }

    private void CancelPendingSandboxAnalysis()
    {
        try
        {
            _sandboxCts?.Cancel();
            _sandboxCts?.Dispose();
        }
        catch
        {
            // Ignore disposal races.
        }
        finally
        {
            _sandboxCts = null;
            IsSandboxAnalyzing = false;
        }
    }

    private static bool IsRetryableMistake(string? classification) =>
        classification?.Trim().ToLowerInvariant() is "blunder" or "mistake" or "miss";

    private static int ToWhiteEval(int cp, string? fen)
    {
        // Archive moves store EvalAfterCp already from White perspective in Stockfish review,
        // or if caller passes active-side score we clamp cleanly.
        return Math.Clamp(cp, -32000, 32000);
    }

    private static string FormatAccuracy(double accuracy) =>
        $"{Math.Clamp(accuracy, 0.0, 100.0).ToString("0.0", CultureInfo.InvariantCulture)}%";

    internal static (string Symbol, IBrush Bg, IBrush Fg) GetBadgeStyle(string? classification) =>
        classification?.Trim().ToLowerInvariant() switch
        {
            "brilliant" => ("!!", BrushBrilliant, BrushWhiteText),
            "great" => ("!", BrushGreat, BrushWhiteText),
            "best" => ("*", BrushBest, BrushWhiteText),
            "excellent" => ("+", BrushExcellent, BrushWhiteText),
            "good" => ("v", BrushGood, BrushWhiteText),
            "book" => ("B", BrushBook, BrushWhiteText),
            "inaccuracy" => ("?!", BrushInaccuracy, BrushDarkText),
            "mistake" => ("?", BrushMistake, BrushWhiteText),
            "miss" => ("x", BrushMiss, BrushWhiteText),
            "blunder" => ("??", BrushBlunder, BrushWhiteText),
            _ => (string.Empty, BrushNeutral, BrushWhiteText)
        };

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        CancelPendingSandboxAnalysis();
        _localization.PropertyChanged -= OnLocalizationChanged;
        if (_hubClient != null)
            _hubClient.BatchReviewProgressReceived -= OnHubBatchReviewProgress;
        T.Dispose();
    }
}
