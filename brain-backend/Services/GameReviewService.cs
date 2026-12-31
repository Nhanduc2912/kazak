using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Thread-safe singleton tracking passive in-session chess analysis history to build
/// post-game / live review summaries (Accuracy %, ACPL, 6 move classifications, opening,
/// and top 5 key moments) without performing any automated input.
/// </summary>
public sealed class GameReviewService
{
    public const int MaxPerMoveCentipawnLoss = 1000;
    public const int MaxKeyMoments = 5;

    private readonly object _lock = new();
    private readonly TimeProvider _timeProvider;

    private string _gameId = string.Empty;
    private DateTime _startedAtUtc;
    private OpeningInfo? _opening;
    private int _totalPositionsRecorded;
    private int _userMovesCount;
    private PositionSnapshot? _lastPosition;
    private readonly List<GameReviewMoveRecord> _moveRecords = [];

    private GameReviewSummary? _unifiedCurrentSummary;
    private GameReviewSummary? _lastCompletedSummary;

    private sealed class PositionSnapshot
    {
        public required string PositionKey { get; init; }
        public required string Fen { get; init; }
        public required int UserEvalCp { get; init; }
        public required int WhiteEvalCp { get; init; }
        public required bool IsWhiteBottom { get; init; }
        public bool HasBrilliant { get; set; }
        public MoveInfo? BrilliantMove { get; set; }
        public MoveInfo? BestMove { get; set; }
    }

    public GameReviewService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        StartFreshGameLocked(_timeProvider.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    /// Synchronizes unified single-source review snapshots produced by <see cref="LiveGameArchiveSession"/>
    /// into this service so GET /api/review/current, GET /api/review/last, and SignalR broadcasts
    /// reflect full 2-player live game data.
    /// </summary>
    public void SyncFromUnifiedSession(GameReviewSummary currentSummary, GameReviewSummary? completedSummary = null)
    {
        ArgumentNullException.ThrowIfNull(currentSummary);

        lock (_lock)
        {
            _unifiedCurrentSummary = currentSummary.Clone();
            if (completedSummary != null)
            {
                _lastCompletedSummary = completedSummary.Clone();
            }
            else if (currentSummary.IsCompleted)
            {
                _lastCompletedSummary = currentSummary.Clone();
            }
        }
    }

    /// <summary>
    /// Normalizes a FEN string to its 2-field position key ("&lt;placement&gt; &lt;w|b&gt;"),
    /// ignoring castling rights, en passant square, and move clocks.
    /// Returns null if the FEN is null, empty, or malformed.
    /// </summary>
    public static string? NormalizePositionKey(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return null;

        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;

        var activeColor = parts.Length >= 2 ? parts[1].ToLowerInvariant() : "w";
        if (activeColor is not ("w" or "b"))
            return null;

        return $"{parts[0]} {activeColor}";
    }

    /// <summary>
    /// Passively records a completed position analysis into the current game session.
    /// Consecutive identical 2-field FEN positions are deduplicated so polling or settings
    /// toggles never double-count moves.
    /// When <paramref name="isUserMove"/> is null (default), automatically checks whether the
    /// side to move in the previous FEN matches the user's side (<see cref="AnalysisResult.IsWhiteBottom"/>)
    /// so opponent moves are never falsely counted as user moves.
    /// Returns true if a new position was recorded; false if ignored or deduplicated.
    /// </summary>
    public bool RecordPosition(AnalysisResult? result, bool? isUserMove = null)
    {
        if (result == null)
            return false;

        var positionKey = NormalizePositionKey(result.Fen);
        if (positionKey == null)
            return false;

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var userEvalCp = ToUserPerspectiveCp(result);
        var bestMove = result.BestMoves?.FirstOrDefault()?.Clone();
        var brilliantMove = result.BrilliantMove?.Clone();

        lock (_lock)
        {
            _unifiedCurrentSummary = null;

            if (_lastPosition != null &&
                string.Equals(_lastPosition.PositionKey, positionKey, StringComparison.Ordinal))
            {
                // Consecutive duplicate position: never double-count moves, but keep opening/brilliant
                // metadata up to date if newly discovered on the same board state.
                UpdateOpeningLocked(result.Opening);
                if (!_lastPosition.HasBrilliant && brilliantMove != null)
                {
                    _lastPosition.HasBrilliant = true;
                    _lastPosition.BrilliantMove = brilliantMove;
                }
                if (_lastPosition.BestMove == null && bestMove != null)
                {
                    _lastPosition.BestMove = bestMove;
                }
                return false;
            }

            _totalPositionsRecorded++;
            UpdateOpeningLocked(result.Opening);

            if (_lastPosition != null)
            {
                var prevParts = _lastPosition.Fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var moverColor = prevParts.Length >= 2 && string.Equals(prevParts[1], "b", StringComparison.OrdinalIgnoreCase)
                    ? "b"
                    : "w";
                var userColor = result.IsWhiteBottom ? "w" : "b";
                var effectiveIsUserMove = isUserMove ?? string.Equals(moverColor, userColor, StringComparison.OrdinalIgnoreCase);

                if (effectiveIsUserMove)
                {
                    var evalBeforeCp = _lastPosition.UserEvalCp;
                    var evalAfterCp = userEvalCp;
                    var deltaCp = ClampToInt32((long)evalAfterCp - evalBeforeCp);

                    var winBefore = EvaluationService.ComputeWinPercent(evalBeforeCp);
                    var winAfter = EvaluationService.ComputeWinPercent(evalAfterCp);
                    var moveAccuracy = EvaluationService.ComputeMoveAccuracy(winBefore, winAfter);

                    var previousHadBrilliant = _lastPosition.HasBrilliant;
                    var playedTopOrNearBest = deltaCp >= -15;
                    var classification = EvaluationService.ClassifyReviewMove(
                        deltaCp,
                        previousHadBrilliant,
                        playedTopOrNearBest);

                    var suggested = classification == "Brilliant" && _lastPosition.BrilliantMove != null
                        ? _lastPosition.BrilliantMove
                        : _lastPosition.BestMove;

                    _userMovesCount++;
                    _moveRecords.Add(new GameReviewMoveRecord
                    {
                        MoveIndex = _userMovesCount,
                        Fen = result.Fen,
                        PositionKey = positionKey,
                        IsUserMove = true,
                        EvalBeforeCp = evalBeforeCp,
                        EvalAfterCp = evalAfterCp,
                        DeltaCp = deltaCp,
                        MoveAccuracyPercent = moveAccuracy,
                        Classification = classification,
                        SuggestedMove = suggested?.Move,
                        SuggestedSan = suggested?.San,
                        RecordedAtUtc = nowUtc
                    });
                }
            }

            _lastPosition = new PositionSnapshot
            {
                PositionKey = positionKey,
                Fen = result.Fen,
                UserEvalCp = userEvalCp,
                WhiteEvalCp = result.Evaluation,
                IsWhiteBottom = result.IsWhiteBottom,
                HasBrilliant = brilliantMove != null,
                BrilliantMove = brilliantMove,
                BestMove = bestMove
            };

            return true;
        }
    }

    /// <summary>
    /// Returns a thread-safe snapshot of the current in-progress game review summary.
    /// </summary>
    public GameReviewSummary GetCurrentSummary()
    {
        lock (_lock)
        {
            if (_unifiedCurrentSummary != null)
                return _unifiedCurrentSummary.Clone();

            return BuildCurrentSummaryLocked(isCompleted: false, endedAtUtc: null);
        }
    }

    /// <summary>
    /// Returns a thread-safe snapshot of the most recently completed (archived) game review,
    /// or null if no game has been archived yet.
    /// </summary>
    public GameReviewSummary? GetLastCompletedSummary()
    {
        lock (_lock)
        {
            return _lastCompletedSummary?.Clone();
        }
    }

    /// <summary>
    /// Archives the current game into <see cref="GetLastCompletedSummary"/> (when at least one
    /// position was recorded, marking it completed with <c>EndedAtUtc</c>) and starts a fresh game.
    /// Returns the archived summary, or null if the current game had no recorded positions.
    /// </summary>
    public GameReviewSummary? ArchiveAndStartNewGame()
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        lock (_lock)
        {
            if (_unifiedCurrentSummary != null)
            {
                GameReviewSummary? unifiedArchived = null;
                if (_unifiedCurrentSummary.TotalPositionsRecorded > 0 || _unifiedCurrentSummary.LiveMoves.Count > 0)
                {
                    unifiedArchived = _unifiedCurrentSummary.Clone();
                    unifiedArchived.IsCompleted = true;
                    unifiedArchived.GamePhase = "ended";
                    unifiedArchived.EndedAtUtc ??= nowUtc;
                    _lastCompletedSummary = unifiedArchived;
                }

                _unifiedCurrentSummary = null;
                StartFreshGameLocked(nowUtc);
                return unifiedArchived?.Clone();
            }

            GameReviewSummary? archived = null;
            if (_totalPositionsRecorded > 0)
            {
                archived = BuildCurrentSummaryLocked(isCompleted: true, endedAtUtc: nowUtc);
                _lastCompletedSummary = archived;
            }

            StartFreshGameLocked(nowUtc);
            return archived?.Clone();
        }
    }

    /// <summary>
    /// Clears the current in-progress review session without affecting the last completed game,
    /// and returns the fresh empty summary.
    /// </summary>
    public GameReviewSummary ResetCurrent()
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        lock (_lock)
        {
            _unifiedCurrentSummary = null;
            StartFreshGameLocked(nowUtc);
            return BuildCurrentSummaryLocked(isCompleted: false, endedAtUtc: null);
        }
    }

    private void StartFreshGameLocked(DateTime nowUtc)
    {
        _gameId = $"{nowUtc:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";
        _startedAtUtc = nowUtc;
        _opening = null;
        _totalPositionsRecorded = 0;
        _userMovesCount = 0;
        _lastPosition = null;
        _moveRecords.Clear();
    }

    private void UpdateOpeningLocked(OpeningInfo? incoming)
    {
        if (incoming == null ||
            (string.IsNullOrWhiteSpace(incoming.Eco) && string.IsNullOrWhiteSpace(incoming.Name)))
        {
            return;
        }

        if (_opening == null || incoming.MatchedPly >= _opening.MatchedPly)
        {
            _opening = incoming.Clone();
        }
    }

    private GameReviewSummary BuildCurrentSummaryLocked(bool isCompleted, DateTime? endedAtUtc)
    {
        var counts = new MoveClassificationCounts();
        double accuracySum = 0.0;
        double cplSum = 0.0;

        foreach (var move in _moveRecords)
        {
            if (!move.IsUserMove)
                continue;

            accuracySum += move.MoveAccuracyPercent;

            var loss = Math.Max(0L, -(long)move.DeltaCp);
            cplSum += Math.Min(MaxPerMoveCentipawnLoss, loss);

            switch (move.Classification)
            {
                case "Brilliant":
                    counts.Brilliant++;
                    break;
                case "Best":
                    counts.Best++;
                    break;
                case "Good":
                    counts.Good++;
                    break;
                case "Inaccuracy":
                    counts.Inaccuracy++;
                    break;
                case "Mistake":
                    counts.Mistake++;
                    break;
                case "Blunder":
                    counts.Blunder++;
                    break;
            }
        }

        var userMovesCount = _userMovesCount;
        var userAccuracy = userMovesCount > 0
            ? Math.Round(accuracySum / userMovesCount, 1, MidpointRounding.AwayFromZero)
            : 0.0;
        var avgCpl = userMovesCount > 0
            ? Math.Round(cplSum / userMovesCount, 1, MidpointRounding.AwayFromZero)
            : 0.0;

        var keyMoments = _moveRecords
            .Where(m => m.IsUserMove && GetKeyMomentPriority(m.Classification) > 0)
            .OrderByDescending(m => GetKeyMomentPriority(m.Classification))
            .ThenByDescending(m => Math.Abs((long)m.DeltaCp))
            .ThenBy(m => m.MoveIndex)
            .Take(MaxKeyMoments)
            .Select(m => new ReviewKeyMoment
            {
                MoveIndex = m.MoveIndex,
                Fen = m.Fen,
                EvalAfterCp = m.EvalAfterCp,
                DeltaCp = m.DeltaCp,
                Classification = m.Classification,
                SuggestedMove = m.SuggestedMove,
                SuggestedSan = m.SuggestedSan
            })
            .ToList();

        var userColor = _lastPosition?.IsWhiteBottom == false ? "b" : "w";
        var latestFen = _lastPosition?.Fen ?? PgnService.StandardStartFen;
        var latestWhiteCp = _lastPosition?.WhiteEvalCp ?? 0;

        return new GameReviewSummary
        {
            GameId = _gameId,
            StartedAtUtc = _startedAtUtc,
            EndedAtUtc = endedAtUtc,
            IsCompleted = isCompleted,
            GamePhase = isCompleted ? "ended" : (_totalPositionsRecorded > 0 ? "playing" : "lobby"),
            UserColor = userColor,
            Opening = _opening?.Clone(),
            TotalPositionsRecorded = _totalPositionsRecorded,
            UserMovesCount = userMovesCount,
            UserAccuracyPercent = userAccuracy,
            WhiteAccuracyPercent = userColor == "w" ? userAccuracy : 0.0,
            BlackAccuracyPercent = userColor == "b" ? userAccuracy : 0.0,
            AverageCentipawnLoss = avgCpl,
            Counts = counts,
            KeyMoments = keyMoments,
            Wdl = EvaluationService.ComputeWdl(latestWhiteCp, latestFen),
            Material = EvaluationService.ComputeMaterialBalance(latestFen)
        };
    }

    private static int GetKeyMomentPriority(string classification) => classification switch
    {
        "Blunder" => 3,
        "Brilliant" => 2,
        "Mistake" => 1,
        _ => 0
    };

    private static int ToUserPerspectiveCp(AnalysisResult result)
    {
        if (result.IsWhiteBottom)
            return result.Evaluation;

        return result.Evaluation == int.MinValue ? int.MaxValue : -result.Evaluation;
    }

    private static int ClampToInt32(long value)
    {
        if (value > int.MaxValue) return int.MaxValue;
        if (value < int.MinValue) return int.MinValue;
        return (int)value;
    }
}
