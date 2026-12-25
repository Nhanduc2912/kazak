using System.Collections.Concurrent;
using BrainBackend.Hubs;
using BrainBackend.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace BrainBackend.Services;

/// <summary>
/// Result of attempting to start a background batch deep review job.
/// </summary>
public sealed record BatchReviewStartResult(
    bool Found,
    bool Started,
    bool AlreadyRunning,
    BatchReviewProgress? Progress);

/// <summary>
/// Background deep post-game review engine that evaluates every ply of an archived game
/// at uniform depth via <see cref="IStockfishService.AnalyzePositionExactAsync"/>,
/// applies the 10-tier Chess.com classifier, computes White/Black Accuracy % and Estimated ELO,
/// persists the enriched game back to SQLite, and broadcasts SignalR "ReceiveBatchReviewProgress".
/// </summary>
public sealed class BatchGameReviewService : IDisposable
{
    public const int MinReviewDepth = 10;
    public const int MaxReviewDepth = 20;
    public const int DefaultReviewDepth = 14;
    public const int ReviewMultiPv = 3;

    private sealed class ActiveReviewJob
    {
        public required CancellationTokenSource Cts { get; init; }
        public required BatchReviewProgress Progress { get; set; }
        public Task RunningTask { get; set; } = Task.CompletedTask;
        public object Sync { get; } = new();
    }

    private readonly IGameArchiveRepository _repository;
    private readonly IStockfishService _stockfish;
    private readonly PgnService _pgnService;
    private readonly IHubContext<ChessHub> _hubContext;
    private readonly ILogger<BatchGameReviewService> _logger;
    private readonly IOpeningBookService? _openingBook;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, ActiveReviewJob> _jobs = new(StringComparer.Ordinal);
    private bool _disposed;

    public BatchGameReviewService(
        IGameArchiveRepository repository,
        IStockfishService stockfish,
        PgnService pgnService,
        IHubContext<ChessHub> hubContext,
        ILogger<BatchGameReviewService> logger,
        IOpeningBookService? openingBook = null,
        TimeProvider? timeProvider = null)
    {
        _repository = repository;
        _stockfish = stockfish;
        _pgnService = pgnService;
        _hubContext = hubContext;
        _logger = logger;
        _openingBook = openingBook;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Starts a background deep review for <paramref name="gameId"/> at <paramref name="depth"/> (clamped 10..20).
    /// Guards against duplicate concurrent reviews on the same game.
    /// </summary>
    public async Task<BatchReviewStartResult> StartReviewAsync(
        string gameId,
        int depth = DefaultReviewDepth,
        CancellationToken lookupCt = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(gameId))
            return new BatchReviewStartResult(false, false, false, null);

        var normalizedId = gameId.Trim();
        var clampedDepth = Math.Clamp(depth, MinReviewDepth, MaxReviewDepth);

        // Guard against duplicate concurrent analysis on the same game.
        if (_jobs.TryGetValue(normalizedId, out var existing))
        {
            BatchReviewProgress existingSnapshot;
            lock (existing.Sync)
            {
                existingSnapshot = existing.Progress.Clone();
            }

            if (existingSnapshot.Status is "pending" or "running")
            {
                return new BatchReviewStartResult(true, false, true, existingSnapshot);
            }
        }

        var game = await _repository.GetGameDetailAsync(normalizedId, lookupCt);
        if (game == null)
            return new BatchReviewStartResult(false, false, false, null);

        var cts = new CancellationTokenSource();
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var initialProgress = new BatchReviewProgress
        {
            GameId = normalizedId,
            CompletedPlies = 0,
            TotalPlies = game.Moves.Count,
            TargetDepth = clampedDepth,
            PercentComplete = 0.0,
            Status = "running",
            CurrentMoveSan = null,
            ErrorMessage = null,
            UpdatedAtUtc = nowUtc
        };

        var job = new ActiveReviewJob
        {
            Cts = cts,
            Progress = initialProgress
        };

        // Atomically install the new job (replacing any finished job for the same gameId).
        while (true)
        {
            if (_jobs.TryGetValue(normalizedId, out var current))
            {
                BatchReviewProgress snap;
                lock (current.Sync)
                {
                    snap = current.Progress.Clone();
                }

                if (snap.Status is "pending" or "running")
                {
                    cts.Dispose();
                    return new BatchReviewStartResult(true, false, true, snap);
                }

                if (_jobs.TryUpdate(normalizedId, job, current))
                {
                    break;
                }
            }
            else if (_jobs.TryAdd(normalizedId, job))
            {
                break;
            }
        }

        job.RunningTask = Task.Run(() => ExecuteReviewJobAsync(game, clampedDepth, job));
        return new BatchReviewStartResult(true, true, false, initialProgress.Clone());
    }

    /// <summary>
    /// Cancels an active batch deep review for <paramref name="gameId"/>.
    /// Returns true if an active job was signalled to cancel.
    /// </summary>
    public bool CancelReview(string gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return false;

        if (!_jobs.TryGetValue(gameId.Trim(), out var job))
            return false;

        bool isRunning;
        lock (job.Sync)
        {
            isRunning = job.Progress.Status is "pending" or "running";
        }

        if (!isRunning)
            return false;

        try
        {
            job.Cts.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>Returns the latest progress snapshot for <paramref name="gameId"/>, if tracked.</summary>
    public BatchReviewProgress? GetProgress(string gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return null;

        if (!_jobs.TryGetValue(gameId.Trim(), out var job))
            return null;

        lock (job.Sync)
        {
            return job.Progress.Clone();
        }
    }

    /// <summary>
    /// Awaits completion of an active or recently finished review job (primarily for deterministic testing).
    /// </summary>
    public async Task<BatchReviewProgress?> WaitForCompletionAsync(string gameId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return null;

        if (!_jobs.TryGetValue(gameId.Trim(), out var job))
            return null;

        await job.RunningTask.WaitAsync(ct);
        lock (job.Sync)
        {
            return job.Progress.Clone();
        }
    }

    private async Task ExecuteReviewJobAsync(
        ArchivedGameDetail game,
        int depth,
        ActiveReviewJob job)
    {
        var ct = job.Cts.Token;
        var gameId = game.Summary.GameId;
        var totalPlies = game.Moves.Count;

        try
        {
            await UpdateAndBroadcastAsync(job, 0, totalPlies, depth, "running", null, null);

            if (totalPlies == 0)
            {
                game.Summary.IsDeepReviewed = true;
                game.Summary.ReviewDepth = depth;
                await _repository.SaveOrUpdateGameAsync(game, ct);
                await UpdateAndBroadcastAsync(job, 0, 0, depth, "completed", null, null);
                return;
            }

            if (!_stockfish.IsAlive)
            {
                await UpdateAndBroadcastAsync(job, 0, totalPlies, depth, "failed", null, "Stockfish engine is unavailable.");
                return;
            }

            AnalysisResult? cachedAfter = null;
            string? cachedAfterFen = null;
            double prevOpponentWinDrop = 0.0;
            OpeningInfo? deepestOpening = null;
            bool stillInBook = string.Equals(
                GameReviewService.NormalizePositionKey(game.Moves[0].FenBefore),
                AnalysisStateService.StartingPositionKey,
                StringComparison.Ordinal);

            for (int i = 0; i < totalPlies; i++)
            {
                ct.ThrowIfCancellationRequested();

                var move = game.Moves[i];
                var fenBefore = move.FenBefore;
                var fenAfter = move.FenAfter;

                // Evaluate FenBefore (reuse previous ply's FenAfter result when contiguous).
                AnalysisResult beforeEval;
                if (cachedAfter != null && string.Equals(cachedAfterFen, fenBefore, StringComparison.Ordinal))
                {
                    beforeEval = cachedAfter;
                }
                else
                {
                    beforeEval = await AnalyzePositionWithFallbackAsync(fenBefore, depth, ct);
                }

                ct.ThrowIfCancellationRequested();

                // Evaluate FenAfter.
                var afterEval = await AnalyzePositionWithFallbackAsync(fenAfter, depth, ct);
                cachedAfter = afterEval;
                cachedAfterFen = fenAfter;

                var isWhiteMove = !string.Equals(move.Color, "b", StringComparison.OrdinalIgnoreCase);
                var evalBeforeWhite = beforeEval.Evaluation;
                var evalAfterWhite = afterEval.Evaluation;

                var moverBeforeCp = isWhiteMove ? evalBeforeWhite : -evalBeforeWhite;
                var moverAfterCp = isWhiteMove ? evalAfterWhite : -evalAfterWhite;
                var deltaCp = ClampToInt32((long)moverAfterCp - moverBeforeCp);

                var winBefore = EvaluationService.ComputeWinPercent(moverBeforeCp);
                var winAfter = EvaluationService.ComputeWinPercent(moverAfterCp);
                var winDrop = Math.Max(0.0, winBefore - winAfter);

                // Opening book check along contiguous book prefix.
                bool isBook = false;
                if (stillInBook && _openingBook != null)
                {
                    var bookMatch = _openingBook.LookupByFen(fenAfter);
                    if (bookMatch != null)
                    {
                        deepestOpening = bookMatch.Clone();
                        isBook = true;
                    }
                    else
                    {
                        stillInBook = false;
                    }
                }

                var topLines = beforeEval.BestMoves.Take(ReviewMultiPv).Select(m => m.Clone()).ToList();
                var brilliantOnPosition = BrilliantMoveDetector.AnnotateMoves(fenBefore, topLines, brilliantMode: true);
                var bestLine = topLines.FirstOrDefault();

                var playedMatchesBest = bestLine != null &&
                    !string.IsNullOrWhiteSpace(move.PlayedMoveUci) &&
                    string.Equals(bestLine.Move, move.PlayedMoveUci, StringComparison.OrdinalIgnoreCase);

                var secondBestGapCp = topLines.Count >= 2
                    ? Math.Max(0, topLines[0].Score - topLines[1].Score)
                    : 0;

                bool isBrilliantCandidate = false;
                if (!string.IsNullOrWhiteSpace(move.PlayedMoveUci))
                {
                    if (brilliantOnPosition != null &&
                        string.Equals(brilliantOnPosition.Move, move.PlayedMoveUci, StringComparison.OrdinalIgnoreCase))
                    {
                        isBrilliantCandidate = true;
                    }
                    else if (moverAfterCp >= BrilliantMoveDetector.MinNonLosingCp &&
                             ChessBoard.TryParseFen(fenBefore, out var boardBefore) &&
                             BrilliantMoveDetector.IsMaterialSacrifice(boardBefore, move.PlayedMoveUci))
                    {
                        isBrilliantCandidate = true;
                    }
                }

                var missedForcedMate = moverBeforeCp >= 20000 && moverAfterCp < 10000;

                var classification = EvaluationService.ClassifyTenTier(new TenTierClassificationInput(
                    WinPercentBefore: winBefore,
                    WinPercentAfter: winAfter,
                    IsBookPosition: isBook,
                    PlayedMatchesBest: playedMatchesBest,
                    IsBrilliantCandidate: isBrilliantCandidate,
                    SecondBestGapCp: secondBestGapCp,
                    OpponentPrevWinDrop: prevOpponentWinDrop,
                    MissedForcedMate: missedForcedMate));

                var moveAcc = classification == EvaluationService.TierBook
                    ? 100.0
                    : EvaluationService.ComputeMoveAccuracy(winBefore, winAfter);

                move.EvalBeforeCp = evalBeforeWhite;
                move.EvalAfterCp = evalAfterWhite;
                move.DeltaCp = deltaCp;
                move.MoveAccuracyPercent = Math.Round(moveAcc, 1, MidpointRounding.AwayFromZero);
                move.Classification = classification;
                move.BestMoveUci = bestLine?.Move;
                move.BestMoveSan = bestLine?.San;
                move.TopLines = topLines;
                move.CoachExplanation = null; // Strictly deterministic — no text coach explanations.

                if (string.IsNullOrWhiteSpace(move.PlayedMoveSan) &&
                    !string.IsNullOrWhiteSpace(move.PlayedMoveUci) &&
                    ChessBoard.TryParseFen(fenBefore, out var sanBoard))
                {
                    move.PlayedMoveSan = sanBoard.ToSan(move.PlayedMoveUci);
                }

                prevOpponentWinDrop = winDrop;

                await UpdateAndBroadcastAsync(
                    job,
                    completedPlies: i + 1,
                    totalPlies: totalPlies,
                    depth: depth,
                    status: "running",
                    currentMoveSan: move.PlayedMoveSan,
                    errorMessage: null);
            }

            ct.ThrowIfCancellationRequested();

            // Aggregate per-side 10-tier badges, accuracy, ACPL, Estimated ELO, key moments, and PGN.
            var whiteCounts = EvaluationService.ComputeTenTierCounts(game.Moves, "w");
            var blackCounts = EvaluationService.ComputeTenTierCounts(game.Moves, "b");
            var combinedCounts = TenTierCounts.Combine(whiteCounts, blackCounts);

            var whiteAcc = EvaluationService.ComputeSideAccuracy(game.Moves, "w");
            var blackAcc = EvaluationService.ComputeSideAccuracy(game.Moves, "b");
            var userColor = string.Equals(game.Summary.UserColor, "b", StringComparison.OrdinalIgnoreCase) ? "b" : "w";
            var userAcc = userColor == "b" ? blackAcc : whiteAcc;
            var avgCpl = EvaluationService.ComputeAverageCentipawnLoss(game.Moves, userColor);

            var whiteHasMoves = game.Moves.Any(m => !string.Equals(m.Color, "b", StringComparison.OrdinalIgnoreCase));
            var blackHasMoves = game.Moves.Any(m => string.Equals(m.Color, "b", StringComparison.OrdinalIgnoreCase));

            game.WhiteCounts = whiteCounts;
            game.BlackCounts = blackCounts;
            game.Summary.Counts = combinedCounts;
            game.Summary.TotalPlies = game.Moves.Count;
            game.Summary.WhiteAccuracyPercent = whiteAcc;
            game.Summary.BlackAccuracyPercent = blackAcc;
            game.Summary.UserAccuracyPercent = userAcc;
            game.Summary.AverageCentipawnLoss = avgCpl;
            game.Summary.EstimatedWhiteElo = whiteHasMoves
                ? EvaluationService.EstimatePerformanceElo(whiteAcc, game.Summary.WhitePlayer?.Rating, game.Summary.BlackPlayer?.Rating)
                : null;
            game.Summary.EstimatedBlackElo = blackHasMoves
                ? EvaluationService.EstimatePerformanceElo(blackAcc, game.Summary.BlackPlayer?.Rating, game.Summary.WhitePlayer?.Rating)
                : null;
            game.Summary.IsDeepReviewed = true;
            game.Summary.ReviewDepth = depth;

            if (deepestOpening != null)
            {
                game.Summary.OpeningEco = deepestOpening.Eco;
                game.Summary.OpeningName = deepestOpening.Name;
            }

            game.KeyMoments = EvaluationService.ExtractKeyMoments(game.Moves);
            game.Pgn = _pgnService.ExportPgn(game);

            await _repository.SaveOrUpdateGameAsync(game, ct);

            await UpdateAndBroadcastAsync(job, totalPlies, totalPlies, depth, "completed", null, null);

            _logger.LogInformation(
                "[BatchGameReviewService] Completed deep review | GameId={GameId} | Plies={Plies} | Depth={Depth} | WhiteAcc={WAcc}% (Est {WElo}) | BlackAcc={BAcc}% (Est {BElo})",
                gameId, totalPlies, depth, whiteAcc, game.Summary.EstimatedWhiteElo, blackAcc, game.Summary.EstimatedBlackElo);
        }
        catch (OperationCanceledException)
        {
            int completed;
            lock (job.Sync)
            {
                completed = job.Progress.CompletedPlies;
            }

            await UpdateAndBroadcastAsync(job, completed, totalPlies, depth, "cancelled", null, null);
            _logger.LogInformation("[BatchGameReviewService] Cancelled deep review | GameId={GameId} at ply {Ply}/{Total}",
                gameId, completed, totalPlies);
        }
        catch (Exception ex)
        {
            int completed;
            lock (job.Sync)
            {
                completed = job.Progress.CompletedPlies;
            }

            _logger.LogError(ex, "[BatchGameReviewService] Deep review FAILED | GameId={GameId}", gameId);
            await UpdateAndBroadcastAsync(job, completed, totalPlies, depth, "failed", null, ex.Message);
        }
    }

    private async Task<AnalysisResult> AnalyzePositionWithFallbackAsync(
        string fen,
        int depth,
        CancellationToken ct)
    {
        if (ChessBoard.TryParseFen(fen, out var board) && !board.HasAnyLegalMove())
        {
            int terminalWhiteCp = 0;
            if (board.IsInCheck(board.WhiteToMove))
            {
                // Side to move is checkmated.
                terminalWhiteCp = board.WhiteToMove ? -30000 : 30000;
            }

            return new AnalysisResult
            {
                Fen = fen,
                Evaluation = terminalWhiteCp,
                BestMoves = []
            };
        }

        var result = await _stockfish.AnalyzePositionExactAsync(fen, depth, ReviewMultiPv, ct);
        return result ?? new AnalysisResult { Fen = fen };
    }

    private async Task UpdateAndBroadcastAsync(
        ActiveReviewJob job,
        int completedPlies,
        int totalPlies,
        int depth,
        string status,
        string? currentMoveSan,
        string? errorMessage)
    {
        var pct = totalPlies > 0
            ? Math.Round(Math.Clamp((double)completedPlies / totalPlies * 100.0, 0.0, 100.0), 1, MidpointRounding.AwayFromZero)
            : (status == "completed" ? 100.0 : 0.0);

        BatchReviewProgress snapshot;
        lock (job.Sync)
        {
            job.Progress = new BatchReviewProgress
            {
                GameId = job.Progress.GameId,
                CompletedPlies = completedPlies,
                TotalPlies = totalPlies,
                TargetDepth = depth,
                PercentComplete = pct,
                Status = status,
                CurrentMoveSan = currentMoveSan,
                ErrorMessage = errorMessage,
                UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
            };
            snapshot = job.Progress.Clone();
        }

        try
        {
            await ChessHub.BroadcastBatchReviewProgress(_hubContext, snapshot, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[BatchGameReviewService] Failed to broadcast progress for {GameId}", snapshot.GameId);
        }
    }

    private static int ClampToInt32(long value)
    {
        if (value > int.MaxValue) return int.MaxValue;
        if (value < int.MinValue) return int.MinValue;
        return (int)value;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var (_, job) in _jobs)
        {
            try { job.Cts.Cancel(); } catch { }
            try { job.Cts.Dispose(); } catch { }
        }
        _jobs.Clear();
    }
}
