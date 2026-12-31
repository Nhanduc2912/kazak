using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.Views.Controls;

namespace Kazak.Desktop.ViewModels;

public sealed partial class MainWindowViewModel
{
    private WorkspaceTab _returnTabAfterReview = WorkspaceTab.SavedGames;
    private string _lastObservedGamePhase = "lobby";
    private string? _lastAutoOpenedSessionId;
    private string? _lastLiveSessionId;
    private bool _liveAutoUserIsBlack;
    private bool _liveManualFlipToggle;
    private bool _latestAnalysisTurbo;
    private AnalysisResult? _latestLiveAnalysis;
    private List<LiveMoveFeedItem> _liveMoves = [];
    private bool _suppressLivePlyCallback;

    public ObservableCollection<MovePairRowViewModel> LiveMoveRows { get; } = [];
    public ObservableCollection<EvalGraphPoint> LiveEvalGraphPoints { get; } = [];

    public bool HasLiveMoveRows => LiveMoveRows.Count > 0;

    // --- Antigravity-Style Monolithic Custom Window Chrome ---

    [ObservableProperty]
    private bool _isWindowMaximized;

    public string MaximizeRestoreTooltip =>
        IsWindowMaximized ? L["TitlebarRestoreTooltip"] : L["TitlebarMaximizeTooltip"];

    partial void OnIsWindowMaximizedChanged(bool value) =>
        OnPropertyChanged(nameof(MaximizeRestoreTooltip));

    // --- Contextual 2-Tab Primary Navigation ---

    [ObservableProperty]
    private bool _isReviewTabVisible;

    [RelayCommand]
    private void CloseReviewWorkspace()
    {
        IsReviewTabVisible = false;
        if (ActiveTab == WorkspaceTab.ReviewBoard)
        {
            ActiveTab = _returnTabAfterReview == WorkspaceTab.ReviewBoard
                ? WorkspaceTab.SavedGames
                : _returnTabAfterReview;
        }
    }

    private void OnReviewBackToHistoryRequested()
    {
        if (_disposed)
            return;

        _marshalToUi(() =>
        {
            if (_disposed)
                return;

            IsReviewTabVisible = false;
            ActiveTab = WorkspaceTab.SavedGames;
        });
    }

    private void OnReviewWorkspaceGameImported(object? sender, ArchivedGameDetailDto imported)
    {
        if (_disposed || imported == null)
            return;

        _marshalToUi(() =>
        {
            if (_disposed)
                return;

            if (imported.Summary != null && !string.IsNullOrWhiteSpace(imported.Summary.GameId))
            {
                SavedGames.ApplyArchivedGameUpdate(imported.Summary);
            }

            IsReviewTabVisible = true;
            ActiveTab = WorkspaceTab.ReviewBoard;
        });
    }

    private void OnHubArchivedGameUpdated(ArchivedGameSummaryDto summary)
    {
        if (_disposed || summary == null)
            return;

        _marshalToUi(() =>
        {
            if (!_disposed)
            {
                SavedGames.ApplyArchivedGameUpdate(summary);
            }
        });
    }

    public bool CanOpenActiveReviewOnBoard =>
        HasActiveReviewMoves &&
        (!string.IsNullOrWhiteSpace(ActiveReview?.ArchivedGameId) ||
         !string.IsNullOrWhiteSpace(ActiveReview?.GameId));

    [RelayCommand]
    private async Task OpenActiveReviewOnBoardAsync()
    {
        var active = ActiveReview;
        if (active == null || _disposed)
            return;

        var targetId = !string.IsNullOrWhiteSpace(active.ArchivedGameId)
            ? active.ArchivedGameId!
            : active.GameId;
        if (string.IsNullOrWhiteSpace(targetId))
            return;

        _returnTabAfterReview = WorkspaceTab.Live;
        await OpenGameInReviewAsync(targetId).ConfigureAwait(false);
    }

    private ArchivedGameDetailDto? TryBuildFallbackDetailFromActiveReview(string requestedId)
    {
        var candidate = CurrentReview;
        if (candidate == null ||
            (!string.Equals(candidate.ArchivedGameId, requestedId, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(candidate.GameId, requestedId, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = LastReview;
        }

        if (candidate == null ||
            (!string.Equals(candidate.ArchivedGameId, requestedId, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(candidate.GameId, requestedId, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var moves = candidate.LiveMoves
            .OrderBy(m => m.Ply)
            .Select(m => new ArchivedGameMoveDto
            {
                Ply = m.Ply,
                MoveNumber = m.MoveNumber,
                Color = m.Color,
                FenBefore = m.FenBefore,
                FenAfter = m.FenAfter,
                PlayedMoveUci = m.Uci,
                PlayedMoveSan = m.San,
                BestMoveUci = m.BestMoveUci,
                BestMoveSan = m.BestMoveSan,
                EvalAfterCp = m.EvalWhiteCp,
                DeltaCp = m.DeltaCp,
                MoveAccuracyPercent = m.MoveAccuracyPercent,
                Classification = m.Classification
            })
            .ToList();

        return new ArchivedGameDetailDto
        {
            Summary = new ArchivedGameSummaryDto
            {
                GameId = requestedId,
                Platform = candidate.Platform,
                ExternalGameId = candidate.ExternalGameId,
                StartedAtUtc = candidate.StartedAtUtc,
                EndedAtUtc = candidate.EndedAtUtc,
                WhitePlayer = candidate.WhitePlayer ?? new PlayerProfileDto(),
                BlackPlayer = candidate.BlackPlayer ?? new PlayerProfileDto(),
                UserColor = candidate.UserColor,
                Result = candidate.Result,
                TimeControl = candidate.TimeControl,
                OpeningEco = candidate.Opening?.Eco,
                OpeningName = candidate.Opening?.Name,
                TotalPlies = moves.Count,
                WhiteAccuracyPercent = candidate.WhiteAccuracyPercent,
                BlackAccuracyPercent = candidate.BlackAccuracyPercent,
                UserAccuracyPercent = candidate.UserAccuracyPercent,
                AverageCentipawnLoss = candidate.AverageCentipawnLoss,
                EstimatedWhiteElo = candidate.EstimatedWhiteElo,
                EstimatedBlackElo = candidate.EstimatedBlackElo
            },
            WhiteCounts = candidate.WhiteTenTierCounts ?? new TenTierCountsDto(),
            BlackCounts = candidate.BlackTenTierCounts ?? new TenTierCountsDto(),
            Moves = moves,
            KeyMoments = candidate.KeyMoments ?? []
        };
    }

    // --- Expandable Side-by-Side Live Virtual Board Companion & Mini Floating Board ---

    [ObservableProperty]
    private bool _isLiveBoardOpen;

    [RelayCommand]
    private void ToggleLiveBoard() => IsLiveBoardOpen = !IsLiveBoardOpen;

    [ObservableProperty]
    private bool _isMiniBoardExpanded;

    [RelayCommand]
    private void ToggleMiniBoard() => IsMiniBoardExpanded = !IsMiniBoardExpanded;

    [ObservableProperty]
    private string _liveGamePhase = "lobby";

    [ObservableProperty]
    private string _liveMatchResult = "*";

    [ObservableProperty]
    private string _liveWhiteName = string.Empty;

    [ObservableProperty]
    private int? _liveWhiteRating;

    [ObservableProperty]
    private string _liveBlackName = string.Empty;

    [ObservableProperty]
    private int? _liveBlackRating;

    [ObservableProperty]
    private int? _liveWhiteClockSeconds;

    [ObservableProperty]
    private int? _liveBlackClockSeconds;

    [ObservableProperty]
    private bool _isTimeTroubleTurbo;

    public bool IsLiveMatchLobby => string.Equals(LiveGamePhase, "lobby", StringComparison.OrdinalIgnoreCase);
    public bool IsLiveMatchPlaying => string.Equals(LiveGamePhase, "playing", StringComparison.OrdinalIgnoreCase);
    public bool IsLiveMatchEnded => string.Equals(LiveGamePhase, "ended", StringComparison.OrdinalIgnoreCase);

    public string LivePhaseBadgeText
    {
        get
        {
            if (IsLiveMatchEnded)
            {
                var normRes = FormatResultDisplay(LiveMatchResult);
                return normRes != "*"
                    ? $"{L["LivePhaseEnded"]} · {normRes}"
                    : L["LivePhaseEnded"];
            }

            return IsLiveMatchPlaying ? L["LivePhasePlaying"] : L["LivePhaseLobby"];
        }
    }

    public string LiveWhiteDisplayName =>
        !string.IsNullOrWhiteSpace(LiveWhiteName) ? LiveWhiteName : L["WdlWhiteShort"];

    public string LiveBlackDisplayName =>
        !string.IsNullOrWhiteSpace(LiveBlackName) ? LiveBlackName : L["WdlBlackShort"];

    public string LiveWhitePlayerText =>
        LiveWhiteRating is > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{LiveWhiteDisplayName} ({LiveWhiteRating.Value})")
            : LiveWhiteDisplayName;

    public string LiveBlackPlayerText =>
        LiveBlackRating is > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{LiveBlackDisplayName} ({LiveBlackRating.Value})")
            : LiveBlackDisplayName;

    public bool HasLiveWhiteClock => LiveWhiteClockSeconds is >= 0;
    public bool HasLiveBlackClock => LiveBlackClockSeconds is >= 0;
    public bool HasAnyLiveClock => HasLiveWhiteClock || HasLiveBlackClock;
    public string LiveWhiteClockText => FormatClockSeconds(LiveWhiteClockSeconds);
    public string LiveBlackClockText => FormatClockSeconds(LiveBlackClockSeconds);
    public bool IsWhiteClockLow => LiveWhiteClockSeconds is > 0 and < 15;
    public bool IsBlackClockLow => LiveBlackClockSeconds is > 0 and < 15;

    // Board orientation & top/bottom bars around VirtualChessBoardControl
    [ObservableProperty]
    private bool _isLiveBoardFlipped;

    [RelayCommand]
    private void FlipLiveBoard()
    {
        _liveManualFlipToggle = !_liveManualFlipToggle;
        IsLiveBoardFlipped = _liveAutoUserIsBlack ^ _liveManualFlipToggle;
        NotifyLivePlayerBarProperties();
    }

    public bool LiveTopIsWhite => IsLiveBoardFlipped;
    public string LiveTopPlayerText => IsLiveBoardFlipped ? LiveWhitePlayerText : LiveBlackPlayerText;
    public string LiveTopClockText => IsLiveBoardFlipped ? LiveWhiteClockText : LiveBlackClockText;
    public bool HasLiveTopClock => IsLiveBoardFlipped ? HasLiveWhiteClock : HasLiveBlackClock;

    public bool LiveBottomIsWhite => !IsLiveBoardFlipped;
    public string LiveBottomPlayerText => IsLiveBoardFlipped ? LiveBlackPlayerText : LiveWhitePlayerText;
    public string LiveBottomClockText => IsLiveBoardFlipped ? LiveBlackClockText : LiveWhiteClockText;
    public bool HasLiveBottomClock => IsLiveBoardFlipped ? HasLiveBlackClock : HasLiveWhiteClock;

    // Live Virtual Board surface & scrubber state
    [ObservableProperty]
    private string _liveBoardFen = DesktopChessBoard.StartFen;

    [ObservableProperty]
    private int _liveBoardSelectedPly;

    [ObservableProperty]
    private int _liveBoardMaxPly;

    [ObservableProperty]
    private bool _isLiveBoardFollowingHead = true;

    [ObservableProperty]
    private int _liveBoardEvalWhiteCp;

    [ObservableProperty]
    private string _liveBoardEvalText = "0.00";

    [ObservableProperty]
    private string? _liveBoardLastMoveUci;

    [ObservableProperty]
    private string? _liveBoardBestMoveUci;

    [ObservableProperty]
    private bool _liveBoardBestIsBrilliant;

    [ObservableProperty]
    private string? _liveBoardPlayedClassification;

    [ObservableProperty]
    private string? _liveBoardThreatMoveUci;

    [ObservableProperty]
    private IReadOnlyList<MoveInfo> _liveBoardTopPvMoves = [];

    // Desktop Virtual Board ALWAYS displays best-move, PV, brilliant, and threat arrows even when web ShowArrows is false!
    public bool LiveBoardShowBestArrow => true;
    public bool LiveBoardShowTopPvArrows => IsLiveBoardFollowingHead && !BestMoveOnly && !EffectivePolicy.EffectiveBulletMode;
    public bool LiveBoardShowThreatArrow => IsLiveBoardFollowingHead && !string.IsNullOrWhiteSpace(LiveBoardThreatMoveUci);

    public string LiveScrubberStatusText => IsLiveBoardFollowingHead
        ? (LiveBoardMaxPly > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{L["LiveScrubberLiveBadge"]} · {LiveBoardMaxPly}")
            : L["LiveScrubberLiveBadge"])
        : string.Create(CultureInfo.InvariantCulture, $"{L["LiveScrubberPlyPrefix"]} {LiveBoardSelectedPly}/{LiveBoardMaxPly}");

    partial void OnLiveBoardSelectedPlyChanged(int value)
    {
        if (_suppressLivePlyCallback)
            return;

        JumpLiveBoardToPly(value);
    }

    [RelayCommand]
    public void LiveBoardFirstMove() => JumpLiveBoardToPly(0);

    [RelayCommand]
    public void LiveBoardPrevMove() => JumpLiveBoardToPly(Math.Max(0, LiveBoardSelectedPly - 1));

    [RelayCommand]
    public void LiveBoardNextMove() => JumpLiveBoardToPly(Math.Min(LiveBoardMaxPly, LiveBoardSelectedPly + 1));

    [RelayCommand]
    public void LiveBoardLastMove() => LiveBoardJumpToLive();

    [RelayCommand]
    public void LiveBoardJumpToLive()
    {
        IsLiveBoardFollowingHead = true;
        ApplyLiveBoardPlyState(LiveBoardMaxPly);
    }

    [RelayCommand]
    public void JumpLiveBoardToPly(int ply)
    {
        var clamped = Math.Clamp(ply, 0, LiveBoardMaxPly);
        IsLiveBoardFollowingHead = clamped >= LiveBoardMaxPly;
        ApplyLiveBoardPlyState(clamped);
    }

    // WDL %, Material Imbalance & Counter-Attack Alert
    [ObservableProperty]
    private double _liveWdlWhitePercent = 33.3;

    [ObservableProperty]
    private double _liveWdlDrawPercent = 33.4;

    [ObservableProperty]
    private double _liveWdlBlackPercent = 33.3;

    public string LiveWdlSummaryText => string.Create(
        CultureInfo.InvariantCulture,
        $"{L["WdlWhiteShort"]} {LiveWdlWhitePercent:0.0}% · {L["WdlDrawShort"]} {LiveWdlDrawPercent:0.0}% · {L["WdlBlackShort"]} {LiveWdlBlackPercent:0.0}%");

    public string LiveWdlCompactText => string.Create(
        CultureInfo.InvariantCulture,
        $"{L["WdlWhiteShort"]} {LiveWdlWhitePercent:0}% · {L["WdlDrawShort"]} {LiveWdlDrawPercent:0}% · {L["WdlBlackShort"]} {LiveWdlBlackPercent:0}%");

    [ObservableProperty]
    private int _liveNetWhiteMaterial;

    [ObservableProperty]
    private string _liveCapturedByWhiteText = string.Empty;

    [ObservableProperty]
    private string _liveCapturedByBlackText = string.Empty;

    public bool HasLiveCapturedByWhite => !string.IsNullOrEmpty(LiveCapturedByWhiteText);
    public bool HasLiveCapturedByBlack => !string.IsNullOrEmpty(LiveCapturedByBlackText);

    public string LiveMaterialAdvantageText
    {
        get
        {
            if (LiveNetWhiteMaterial > 0)
                return string.Create(CultureInfo.InvariantCulture, $"+{LiveNetWhiteMaterial} {L["WdlWhiteShort"]}");
            if (LiveNetWhiteMaterial < 0)
                return string.Create(CultureInfo.InvariantCulture, $"+{Math.Abs(LiveNetWhiteMaterial)} {L["WdlBlackShort"]}");
            return L["MaterialEqualLabel"];
        }
    }

    [ObservableProperty]
    private bool _hasCounterAttackOpportunity;

    [ObservableProperty]
    private string _counterAttackReasonText = string.Empty;

    public bool HasCounterAttackReason => !string.IsNullOrWhiteSpace(CounterAttackReasonText);
    public string CounterAttackBannerTitle => L["CounterAttackAlertTitle"];

    // --- Unified 2-Player Tổng Kết (GameReviewPanel) Computed Properties ---

    public string ActiveReviewWhiteDisplayText
    {
        get
        {
            var p = ActiveReview?.WhitePlayer;
            var name = !string.IsNullOrWhiteSpace(p?.Username) ? p!.Username.Trim() : L["WdlWhiteShort"];
            return p?.Rating is > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{name} ({p.Rating.Value})")
                : name;
        }
    }

    public string ActiveReviewBlackDisplayText
    {
        get
        {
            var p = ActiveReview?.BlackPlayer;
            var name = !string.IsNullOrWhiteSpace(p?.Username) ? p!.Username.Trim() : L["WdlBlackShort"];
            return p?.Rating is > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{name} ({p.Rating.Value})")
                : name;
        }
    }

    public string ActiveReviewResultBadgeText
    {
        get
        {
            var rev = ActiveReview;
            if (rev == null)
                return "—";
            var res = FormatResultDisplay(rev.Result);
            if (res != "*")
                return res;
            return rev.IsCompleted || string.Equals(rev.GamePhase, "ended", StringComparison.OrdinalIgnoreCase)
                ? L["LivePhaseEnded"]
                : L["LivePhasePlaying"];
        }
    }

    private bool ActiveReviewUserIsBlack =>
        string.Equals(ActiveReview?.UserColor?.Trim(), "b", StringComparison.OrdinalIgnoreCase);

    public string ActiveReviewUserAccuracyText
    {
        get
        {
            var rev = ActiveReview;
            if (rev == null)
                return "0.0%";

            var sideAcc = ActiveReviewUserIsBlack ? rev.BlackAccuracyPercent : rev.WhiteAccuracyPercent;
            var val = sideAcc > 0.0 ? sideAcc : rev.UserAccuracyPercent;
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(val, 0.0, 100.0):0.0}%");
        }
    }

    public string ActiveReviewOpponentAccuracyText
    {
        get
        {
            var rev = ActiveReview;
            if (rev == null)
                return "0.0%";

            var sideAcc = ActiveReviewUserIsBlack ? rev.WhiteAccuracyPercent : rev.BlackAccuracyPercent;
            var val = sideAcc > 0.0 ? sideAcc : rev.OpponentAccuracyPercent;
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(val, 0.0, 100.0):0.0}%");
        }
    }

    public string ActiveReviewUserEstEloText
    {
        get
        {
            var rev = ActiveReview;
            var elo = ActiveReviewUserIsBlack ? rev?.EstimatedBlackElo : rev?.EstimatedWhiteElo;
            return elo is > 0 ? string.Create(CultureInfo.InvariantCulture, $"~{elo.Value}") : "—";
        }
    }

    public string ActiveReviewOpponentEstEloText
    {
        get
        {
            var rev = ActiveReview;
            var elo = ActiveReviewUserIsBlack ? rev?.EstimatedWhiteElo : rev?.EstimatedBlackElo;
            return elo is > 0 ? string.Create(CultureInfo.InvariantCulture, $"~{elo.Value}") : "—";
        }
    }

    public bool ActiveReviewHasWdl =>
        ActiveReview?.Wdl != null &&
        (ActiveReview.Wdl.WhiteWinPercent + ActiveReview.Wdl.DrawPercent + ActiveReview.Wdl.BlackWinPercent) > 0.01;

    public double ActiveReviewWdlWhitePercent => ActiveReview?.Wdl?.WhiteWinPercent ?? 33.3;
    public double ActiveReviewWdlDrawPercent => ActiveReview?.Wdl?.DrawPercent ?? 33.4;
    public double ActiveReviewWdlBlackPercent => ActiveReview?.Wdl?.BlackWinPercent ?? 33.3;

    public string ActiveReviewWdlSummaryText => string.Create(
        CultureInfo.InvariantCulture,
        $"{L["WdlWhiteShort"]} {ActiveReviewWdlWhitePercent:0.0}% · {L["WdlDrawShort"]} {ActiveReviewWdlDrawPercent:0.0}% · {L["WdlBlackShort"]} {ActiveReviewWdlBlackPercent:0.0}%");

    // --- Live Companion Sync Pipeline ---

    private void UpdateLiveCompanionFromAnalysis(AnalysisResult result)
    {
        _latestLiveAnalysis = result;
        _latestAnalysisTurbo = result.IsTimeTroubleTurbo;
        IsTimeTroubleTurbo = _latestAnalysisTurbo || (CurrentReview?.IsTimeTroubleTurbo == true);

        if (!string.IsNullOrWhiteSpace(result.GamePhase))
        {
            var phase = NormalizePhase(result.GamePhase, isCompleted: false);
            if (string.Equals(phase, "playing", StringComparison.OrdinalIgnoreCase))
            {
                _lastObservedGamePhase = "playing";
            }

            if (CurrentReview == null || string.IsNullOrWhiteSpace(CurrentReview.GamePhase))
            {
                LiveGamePhase = phase;
                NotifyLiveMatchHeaderProperties();
            }
        }

        var nextUserIsBlack = !result.IsWhiteBottom;
        if (_liveAutoUserIsBlack != nextUserIsBlack)
        {
            _liveAutoUserIsBlack = nextUserIsBlack;
            IsLiveBoardFlipped = _liveAutoUserIsBlack ^ _liveManualFlipToggle;
            NotifyLivePlayerBarProperties();
        }

        if (IsLiveBoardFollowingHead)
        {
            ApplyLiveBoardPlyState(LiveBoardMaxPly);
        }
        else
        {
            NotifyLiveBoardOverlayPolicy();
        }
    }

    private void HandleLiveGameTransitionAndCompanionSync(GameReviewSummary? current)
    {
        if (current == null)
            return;

        var incomingPhase = NormalizePhase(current.GamePhase, current.IsCompleted);
        var hasRecordedMoves = current.UserMovesCount > 0 || current.LiveMoves.Count > 0 || current.TotalPositionsRecorded > 0;

        // Auto-open Tổng kết when a live game transitions from "playing" to "ended"
        if (string.Equals(_lastObservedGamePhase, "playing", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(incomingPhase, "ended", StringComparison.OrdinalIgnoreCase) &&
            hasRecordedMoves)
        {
            var sessionKey = !string.IsNullOrWhiteSpace(current.ArchivedGameId)
                ? current.ArchivedGameId
                : current.GameId;
            if (string.IsNullOrWhiteSpace(sessionKey) ||
                !string.Equals(_lastAutoOpenedSessionId, sessionKey, StringComparison.Ordinal))
            {
                _lastAutoOpenedSessionId = sessionKey;
                ReviewScope = "current";
                IsReviewPanelOpen = true;
            }
        }

        _lastObservedGamePhase = incomingPhase;

        // Orientation reset on new game session
        var currentSessionKey = !string.IsNullOrWhiteSpace(current.GameId) ? current.GameId : current.ArchivedGameId;
        var nextUserIsBlack = string.Equals(current.UserColor?.Trim(), "b", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(currentSessionKey) &&
            !string.Equals(_lastLiveSessionId, currentSessionKey, StringComparison.Ordinal))
        {
            _lastLiveSessionId = currentSessionKey;
            _liveManualFlipToggle = false;
            IsLiveBoardFollowingHead = true;
        }

        _liveAutoUserIsBlack = nextUserIsBlack;
        IsLiveBoardFlipped = _liveAutoUserIsBlack ^ _liveManualFlipToggle;

        LiveGamePhase = incomingPhase;
        LiveMatchResult = string.IsNullOrWhiteSpace(current.Result) ? "*" : current.Result.Trim();
        LiveWhiteName = current.WhitePlayer?.Username?.Trim() ?? string.Empty;
        LiveWhiteRating = current.WhitePlayer?.Rating;
        LiveBlackName = current.BlackPlayer?.Username?.Trim() ?? string.Empty;
        LiveBlackRating = current.BlackPlayer?.Rating;
        LiveWhiteClockSeconds = current.WhiteClockSeconds;
        LiveBlackClockSeconds = current.BlackClockSeconds;
        IsTimeTroubleTurbo = _latestAnalysisTurbo || current.IsTimeTroubleTurbo;

        HasCounterAttackOpportunity = current.HasCounterAttackOpportunity;
        CounterAttackReasonText = (current.CounterAttackReason ?? current.CounterAttackText)?.Trim() ?? string.Empty;
        OnPropertyChanged(nameof(HasCounterAttackReason));
        OnPropertyChanged(nameof(CounterAttackBannerTitle));

        RebuildLiveMovesAndSparkline(current.LiveMoves);

        NotifyLiveMatchHeaderProperties();
        NotifyLivePlayerBarProperties();
    }

    private void RebuildLiveMovesAndSparkline(List<LiveMoveFeedItem>? incomingMoves)
    {
        _liveMoves = incomingMoves?.OrderBy(m => m.Ply).ToList() ?? [];
        LiveBoardMaxPly = _liveMoves.Count;

        LiveEvalGraphPoints.Clear();
        LiveEvalGraphPoints.Add(new EvalGraphPoint(0, 0, "Unknown", true, "Start"));
        foreach (var m in _liveMoves)
        {
            LiveEvalGraphPoints.Add(new EvalGraphPoint(
                Ply: m.Ply,
                EvalWhiteCp: Math.Clamp(m.EvalWhiteCp, -32000, 32000),
                Classification: string.IsNullOrWhiteSpace(m.Classification) ? "Unknown" : m.Classification,
                IsWhiteMove: string.Equals(m.Color, "w", StringComparison.OrdinalIgnoreCase),
                Label: !string.IsNullOrWhiteSpace(m.San) ? m.San : m.Uci));
        }

        LiveMoveRows.Clear();
        for (var i = 0; i < _liveMoves.Count; i += 2)
        {
            var whiteMove = _liveMoves[i];
            var blackMove = (i + 1 < _liveMoves.Count) ? _liveMoves[i + 1] : null;
            var moveNum = whiteMove.MoveNumber > 0 ? whiteMove.MoveNumber : (i / 2) + 1;

            var (wSym, wBg, wFg) = GameReviewWorkspaceViewModel.GetBadgeStyle(whiteMove.Classification);
            var (bSym, bBg, bFg) = blackMove != null
                ? GameReviewWorkspaceViewModel.GetBadgeStyle(blackMove.Classification)
                : (string.Empty, Avalonia.Media.Brushes.Transparent, Avalonia.Media.Brushes.White);

            var wSan = !string.IsNullOrWhiteSpace(whiteMove.San)
                ? whiteMove.San
                : EvalFormatter.FormatUciMove(whiteMove.Uci);
            var bSan = blackMove != null
                ? (!string.IsNullOrWhiteSpace(blackMove.San) ? blackMove.San : EvalFormatter.FormatUciMove(blackMove.Uci))
                : string.Empty;

            var wTier = IsKnownClassification(whiteMove.Classification)
                ? L.FormatClassification(whiteMove.Classification)
                : string.Empty;
            var bTier = blackMove != null && IsKnownClassification(blackMove.Classification)
                ? L.FormatClassification(blackMove.Classification)
                : string.Empty;

            LiveMoveRows.Add(new MovePairRowViewModel(
                moveNumber: moveNum,
                whitePly: whiteMove.Ply,
                whiteSan: wSan,
                whiteBadgeSymbol: wSym,
                whiteBadgeBrush: wBg,
                whiteBadgeFgBrush: wFg,
                blackPly: blackMove?.Ply ?? 0,
                blackSan: bSan,
                blackBadgeSymbol: bSym,
                blackBadgeBrush: bBg,
                blackBadgeFgBrush: bFg,
                onJumpToPly: JumpLiveBoardToPly,
                whiteTierLabel: wTier,
                blackTierLabel: bTier));
        }

        OnPropertyChanged(nameof(HasLiveMoveRows));

        var targetPly = IsLiveBoardFollowingHead
            ? LiveBoardMaxPly
            : Math.Clamp(LiveBoardSelectedPly, 0, LiveBoardMaxPly);
        ApplyLiveBoardPlyState(targetPly);
    }

    private void ApplyLiveBoardPlyState(int ply)
    {
        var clamped = Math.Clamp(ply, 0, LiveBoardMaxPly);
        _suppressLivePlyCallback = true;
        LiveBoardSelectedPly = clamped;
        _suppressLivePlyCallback = false;

        foreach (var row in LiveMoveRows)
        {
            row.IsWhiteSelected = clamped > 0 && row.WhitePly == clamped;
            row.IsBlackSelected = clamped > 0 && row.BlackPly == clamped;
        }

        var atHead = IsLiveBoardFollowingHead && clamped >= LiveBoardMaxPly;
        var moveAtPly = (clamped > 0 && clamped <= _liveMoves.Count) ? _liveMoves[clamped - 1] : null;

        if (clamped == 0 && _liveMoves.Count > 0)
        {
            LiveBoardFen = !string.IsNullOrWhiteSpace(_liveMoves[0].FenBefore)
                ? _liveMoves[0].FenBefore
                : DesktopChessBoard.StartFen;
            LiveBoardLastMoveUci = null;
            LiveBoardPlayedClassification = null;
            LiveBoardBestMoveUci = _liveMoves[0].BestMoveUci;
            LiveBoardBestIsBrilliant = false;
            LiveBoardThreatMoveUci = null;
            LiveBoardTopPvMoves = [];
            LiveBoardEvalWhiteCp = 0;
            LiveBoardEvalText = "0.00";
            ApplyWdlAndMaterialSnapshot(null, null, 0);
        }
        else if (!atHead && moveAtPly != null)
        {
            LiveBoardFen = !string.IsNullOrWhiteSpace(moveAtPly.FenAfter)
                ? moveAtPly.FenAfter
                : DesktopChessBoard.StartFen;
            LiveBoardLastMoveUci = moveAtPly.Uci;
            LiveBoardPlayedClassification = moveAtPly.Classification;
            LiveBoardBestMoveUci = moveAtPly.BestMoveUci;
            LiveBoardBestIsBrilliant = string.Equals(moveAtPly.Classification, "Brilliant", StringComparison.OrdinalIgnoreCase);
            LiveBoardThreatMoveUci = null;
            LiveBoardTopPvMoves = [];
            LiveBoardEvalWhiteCp = moveAtPly.EvalWhiteCp;
            LiveBoardEvalText = EvalFormatter.FormatScore(moveAtPly.EvalWhiteCp);
            ApplyWdlAndMaterialSnapshot(moveAtPly.Wdl, moveAtPly.Material, moveAtPly.EvalWhiteCp);
        }
        else
        {
            // Following live head: combine latest AnalysisResult (when matching head position) with latest recorded ply metadata.
            var hasMoveFen = !string.IsNullOrWhiteSpace(moveAtPly?.FenAfter);
            var headFen = hasMoveFen
                ? moveAtPly!.FenAfter
                : (!string.IsNullOrWhiteSpace(_latestLiveAnalysis?.Fen) ? _latestLiveAnalysis!.Fen : DesktopChessBoard.StartFen);

            var headAnalysis = _latestLiveAnalysis != null &&
                               (!hasMoveFen || FenPositionPrefixEquals(_latestLiveAnalysis.Fen, headFen))
                ? _latestLiveAnalysis
                : null;

            LiveBoardFen = headFen;
            LiveBoardLastMoveUci = moveAtPly?.Uci;
            LiveBoardPlayedClassification = moveAtPly?.Classification;

            var topMoves = headAnalysis?.BestMoves ?? [];
            var primary = headAnalysis?.BrilliantMove ?? topMoves.FirstOrDefault();
            LiveBoardBestMoveUci = primary?.Move ?? (headAnalysis != null ? moveAtPly?.BestMoveUci : null);
            LiveBoardBestIsBrilliant = headAnalysis?.BrilliantMove != null ||
                                       primary?.IsBrilliant == true;
            LiveBoardThreatMoveUci = headAnalysis?.ThreatMove;
            LiveBoardTopPvMoves = topMoves;

            var evalCp = headAnalysis != null
                ? headAnalysis.Evaluation
                : (moveAtPly?.EvalWhiteCp ?? 0);
            LiveBoardEvalWhiteCp = evalCp;
            LiveBoardEvalText = EvalFormatter.FormatScore(evalCp);

            var headWdl = HasValidWdl(headAnalysis?.Wdl)
                ? headAnalysis!.Wdl
                : (HasValidWdl(CurrentReview?.Wdl) ? CurrentReview!.Wdl : moveAtPly?.Wdl);
            var headMat = HasValidMaterial(headAnalysis?.Material)
                ? headAnalysis!.Material
                : (HasValidMaterial(CurrentReview?.Material) ? CurrentReview!.Material : moveAtPly?.Material);

            ApplyWdlAndMaterialSnapshot(headWdl, headMat, evalCp);
        }

        OnPropertyChanged(nameof(LiveScrubberStatusText));
        NotifyLiveBoardOverlayPolicy();
    }

    private void ApplyWdlAndMaterialSnapshot(WdlInfo? wdl, MaterialBalanceInfo? material, int fallbackEvalWhiteCp)
    {
        if (HasValidWdl(wdl))
        {
            LiveWdlWhitePercent = Math.Round(wdl!.WhiteWinPercent, 1);
            LiveWdlDrawPercent = Math.Round(wdl.DrawPercent, 1);
            LiveWdlBlackPercent = Math.Round(wdl.BlackWinPercent, 1);
        }
        else
        {
            var (w, d, b) = EstimateFallbackWdl(fallbackEvalWhiteCp);
            LiveWdlWhitePercent = w;
            LiveWdlDrawPercent = d;
            LiveWdlBlackPercent = b;
        }

        if (material != null)
        {
            LiveNetWhiteMaterial = material.NetWhiteAdvantage;
            LiveCapturedByWhiteText = FormatCapturedPieces(material.CapturedByWhite);
            LiveCapturedByBlackText = FormatCapturedPieces(material.CapturedByBlack);
        }
        else
        {
            LiveNetWhiteMaterial = 0;
            LiveCapturedByWhiteText = string.Empty;
            LiveCapturedByBlackText = string.Empty;
        }

        OnPropertyChanged(nameof(LiveWdlSummaryText));
        OnPropertyChanged(nameof(LiveWdlCompactText));
        OnPropertyChanged(nameof(HasLiveCapturedByWhite));
        OnPropertyChanged(nameof(HasLiveCapturedByBlack));
        OnPropertyChanged(nameof(LiveMaterialAdvantageText));
    }

    private void NotifyLiveBoardOverlayPolicy()
    {
        OnPropertyChanged(nameof(LiveBoardShowBestArrow));
        OnPropertyChanged(nameof(LiveBoardShowTopPvArrows));
        OnPropertyChanged(nameof(LiveBoardShowThreatArrow));
    }

    private void NotifyLiveMatchHeaderProperties()
    {
        OnPropertyChanged(nameof(IsLiveMatchLobby));
        OnPropertyChanged(nameof(IsLiveMatchPlaying));
        OnPropertyChanged(nameof(IsLiveMatchEnded));
        OnPropertyChanged(nameof(LivePhaseBadgeText));
        OnPropertyChanged(nameof(LiveWhiteDisplayName));
        OnPropertyChanged(nameof(LiveBlackDisplayName));
        OnPropertyChanged(nameof(LiveWhitePlayerText));
        OnPropertyChanged(nameof(LiveBlackPlayerText));
        OnPropertyChanged(nameof(HasLiveWhiteClock));
        OnPropertyChanged(nameof(HasLiveBlackClock));
        OnPropertyChanged(nameof(HasAnyLiveClock));
        OnPropertyChanged(nameof(LiveWhiteClockText));
        OnPropertyChanged(nameof(LiveBlackClockText));
        OnPropertyChanged(nameof(IsWhiteClockLow));
        OnPropertyChanged(nameof(IsBlackClockLow));
    }

    private void NotifyLivePlayerBarProperties()
    {
        OnPropertyChanged(nameof(LiveTopIsWhite));
        OnPropertyChanged(nameof(LiveTopPlayerText));
        OnPropertyChanged(nameof(LiveTopClockText));
        OnPropertyChanged(nameof(HasLiveTopClock));
        OnPropertyChanged(nameof(LiveBottomIsWhite));
        OnPropertyChanged(nameof(LiveBottomPlayerText));
        OnPropertyChanged(nameof(LiveBottomClockText));
        OnPropertyChanged(nameof(HasLiveBottomClock));
    }

    private void NotifyUnifiedReviewProperties()
    {
        OnPropertyChanged(nameof(CanOpenActiveReviewOnBoard));
        OnPropertyChanged(nameof(ActiveReviewWhiteDisplayText));
        OnPropertyChanged(nameof(ActiveReviewBlackDisplayText));
        OnPropertyChanged(nameof(ActiveReviewResultBadgeText));
        OnPropertyChanged(nameof(ActiveReviewUserAccuracyText));
        OnPropertyChanged(nameof(ActiveReviewOpponentAccuracyText));
        OnPropertyChanged(nameof(ActiveReviewUserEstEloText));
        OnPropertyChanged(nameof(ActiveReviewOpponentEstEloText));
        OnPropertyChanged(nameof(ActiveReviewHasWdl));
        OnPropertyChanged(nameof(ActiveReviewWdlWhitePercent));
        OnPropertyChanged(nameof(ActiveReviewWdlDrawPercent));
        OnPropertyChanged(nameof(ActiveReviewWdlBlackPercent));
        OnPropertyChanged(nameof(ActiveReviewWdlSummaryText));
    }

    private void NotifyLiveCompanionLocalizedProperties()
    {
        OnPropertyChanged(nameof(MaximizeRestoreTooltip));
        OnPropertyChanged(nameof(LiveScrubberStatusText));
        OnPropertyChanged(nameof(LiveWdlSummaryText));
        OnPropertyChanged(nameof(LiveWdlCompactText));
        OnPropertyChanged(nameof(LiveMaterialAdvantageText));
        OnPropertyChanged(nameof(CounterAttackBannerTitle));
        NotifyLiveMatchHeaderProperties();
        NotifyLivePlayerBarProperties();
        NotifyUnifiedReviewProperties();
        if (_liveMoves.Count > 0)
        {
            RebuildLiveMovesAndSparkline(_liveMoves);
        }
    }

    private static bool HasValidWdl(WdlInfo? wdl) =>
        wdl != null && (wdl.WhiteWinPercent + wdl.DrawPercent + wdl.BlackWinPercent) > 0.01;

    private static bool HasValidMaterial(MaterialBalanceInfo? mat) =>
        mat != null && (mat.WhitePoints > 0 || mat.BlackPoints > 0 || mat.NetWhiteAdvantage != 0 ||
                        mat.CapturedByWhite.Count > 0 || mat.CapturedByBlack.Count > 0);

    private static (double White, double Draw, double Black) EstimateFallbackWdl(int evalWhiteCp)
    {
        if (evalWhiteCp >= 20000)
            return (100.0, 0.0, 0.0);
        if (evalWhiteCp <= -20000)
            return (0.0, 0.0, 100.0);

        var expected = 1.0 / (1.0 + Math.Exp(-evalWhiteCp / 240.0));
        var draw = Math.Max(0.0, 0.34 * Math.Exp(-Math.Abs(evalWhiteCp) / 260.0));
        var white = Math.Clamp(expected - draw * 0.5, 0.0, 1.0);
        var black = Math.Clamp(1.0 - white - draw, 0.0, 1.0);

        var wPct = Math.Round(white * 100.0, 1);
        var bPct = Math.Round(black * 100.0, 1);
        var dPct = Math.Round(Math.Max(0.0, 100.0 - wPct - bPct), 1);
        return (wPct, dPct, bPct);
    }

    private static string FormatCapturedPieces(List<string>? pieces)
    {
        if (pieces == null || pieces.Count == 0)
            return string.Empty;

        return string.Join(" ", pieces
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim().ToUpperInvariant()));
    }

    private static string FormatClockSeconds(int? totalSeconds)
    {
        if (totalSeconds is null or < 0)
            return "--:--";

        var clamped = totalSeconds.Value;
        var hours = clamped / 3600;
        var mins = (clamped % 3600) / 60;
        var secs = clamped % 60;

        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{mins:D2}:{secs:D2}")
            : string.Create(CultureInfo.InvariantCulture, $"{mins:D2}:{secs:D2}");
    }

    private static string NormalizePhase(string? rawPhase, bool isCompleted)
    {
        if (isCompleted)
            return "ended";

        return rawPhase?.Trim().ToLowerInvariant() switch
        {
            "playing" => "playing",
            "ended" => "ended",
            _ => "lobby"
        };
    }

    private static string FormatResultDisplay(string? rawResult) =>
        rawResult?.Trim() switch
        {
            "1-0" => "1–0",
            "0-1" => "0–1",
            "1/2-1/2" or "½-½" => "½–½",
            null or "" => "*",
            var other => other
        };

    private static bool IsKnownClassification(string? classification) =>
        !string.IsNullOrWhiteSpace(classification) &&
        !string.Equals(classification.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase);

    private static bool FenPositionPrefixEquals(string? fenA, string? fenB)
    {
        if (string.IsNullOrWhiteSpace(fenA) || string.IsNullOrWhiteSpace(fenB))
            return true;

        return string.Equals(ExtractFenBoardAndTurn(fenA), ExtractFenBoardAndTurn(fenB), StringComparison.Ordinal);
    }

    private static string ExtractFenBoardAndTurn(string fen)
    {
        var trimmed = fen.Trim();
        var firstSpace = trimmed.IndexOf(' ');
        if (firstSpace < 0)
            return trimmed;

        var rest = trimmed[(firstSpace + 1)..].TrimStart();
        var secondSpace = rest.IndexOf(' ');
        var turn = secondSpace < 0 ? rest : rest[..secondSpace];
        return $"{trimmed[..firstSpace]} {turn}";
    }
}
