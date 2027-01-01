using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.SignalR;

namespace BrainBackend.Controllers;

/// <summary>
/// Custom JSON model binder that deserializes POST /api/analyze payloads into
/// <see cref="AnalysisRequestWithMeta"/> (inheriting <see cref="AnalysisRequest"/>)
/// so optional <c>gameMeta</c> is preserved while keeping the controller signature
/// strictly compatible with existing callers passing <see cref="AnalysisRequest"/>.
/// </summary>
public sealed class AnalysisRequestWithMetaModelBinder : IModelBinder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var req = bindingContext.HttpContext.Request;
        if (req.ContentLength == 0)
        {
            bindingContext.Result = ModelBindingResult.Success(null);
            return;
        }

        try
        {
            var payload = await JsonSerializer.DeserializeAsync<AnalysisRequestWithMeta>(
                req.Body,
                JsonOptions,
                bindingContext.HttpContext.RequestAborted);
            bindingContext.Result = ModelBindingResult.Success(payload);
        }
        catch (JsonException)
        {
            bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, "Invalid JSON request body.");
            bindingContext.Result = ModelBindingResult.Failed();
        }
    }
}

[ApiController]
[Route("api/analyze")]
public class AnalysisController : ControllerBase
{
    private readonly IStockfishService _stockfish;
    private readonly FenCacheService _cache;
    private readonly EvaluationService _evaluator;
    private readonly AnalysisStateService _state;
    private readonly SettingsService _settings;
    private readonly IHubContext<ChessHub> _hubContext;
    private readonly ILogger<AnalysisController> _logger;
    private readonly IOpeningBookService? _openingBook;
    private readonly GameReviewService? _reviewService;
    private readonly LiveGameArchiveSession? _liveArchiveSession;

    public AnalysisController(
        IStockfishService stockfish,
        FenCacheService cache,
        EvaluationService evaluator,
        AnalysisStateService state,
        SettingsService settings,
        IHubContext<ChessHub> hubContext,
        ILogger<AnalysisController> logger,
        IOpeningBookService? openingBook = null,
        GameReviewService? reviewService = null,
        LiveGameArchiveSession? liveArchiveSession = null)
    {
        _stockfish = stockfish;
        _cache = cache;
        _evaluator = evaluator;
        _state = state;
        _settings = settings;
        _hubContext = hubContext;
        _logger = logger;
        _openingBook = openingBook;
        _reviewService = reviewService;
        _liveArchiveSession = liveArchiveSession;
    }

    /// <summary>
    /// POST /api/analyze
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Analyze(
        [ModelBinder(BinderType = typeof(AnalysisRequestWithMetaModelBinder))] AnalysisRequest? request)
    {
        RecordExtensionIfPresent();
        var sw = Stopwatch.StartNew();
        var reqNum = _state.IncrementTotalRequests();
        var gameMeta = (request as AnalysisRequestWithMeta)?.GameMeta;

        if (request == null || !FenValidator.IsValidFen(request.Fen))
        {
            _logger.LogWarning(
                "[AnalysisController] Invalid FEN received | Request #{Req} | FEN: {Fen}",
                reqNum, request?.Fen);
            return BadRequest(new { error = "Invalid FEN string." });
        }

        _logger.LogDebug(
            "[AnalysisController] Request #{Req} | FEN: {Fen}",
            reqNum, request.Fen);

        if (_stockfish.IsRestarting)
        {
            _logger.LogDebug(
                "[AnalysisController] Engine RESTARTING — 503 (transient) | FEN: {Fen}",
                request.Fen);
            return StatusCode(503, new { error = "Engine is restarting, retry shortly.", restarting = true });
        }

        if (!_stockfish.IsAlive)
        {
            _stockfish.TryEnsureAlive();
            if (_stockfish.IsRestarting)
            {
                _logger.LogDebug(
                    "[AnalysisController] Engine RESTARTING — 503 (transient) | FEN: {Fen}",
                    request.Fen);
                return StatusCode(503, new { error = "Engine is restarting, retry shortly.", restarting = true });
            }

            _state.IncrementAnalysisFailed();
            _logger.LogError(
                "[AnalysisController] Engine DEAD (not restarting) | FEN: {Fen}",
                request.Fen);
            return StatusCode(503, new { error = "Stockfish engine is unavailable.", restarting = false });
        }

        var currentSettings = _settings.Get();
        var activeEngine = _stockfish.GetActiveOptions();
        var policy = EffectiveAnalysisPolicy.Resolve(currentSettings, BoardInteractionMode.Live, activeEngine);

        var isTimeTrouble = gameMeta != null && (
            gameMeta.TimeTroubleTurbo ||
            (string.Equals(gameMeta.GamePhase, "playing", StringComparison.OrdinalIgnoreCase) &&
             ((request.IsWhiteBottom ? gameMeta.WhiteClockSeconds : gameMeta.BlackClockSeconds) is > 0 and < 15)));

        var effectiveGamePhase = LiveGameArchiveSession.ResolveEffectiveGamePhase(gameMeta);
        var effectiveBulletMode = policy.EffectiveBulletMode || isTimeTrouble;
        var effectiveBrilliantMode = policy.EffectiveBrilliantMode && !isTimeTrouble;
        var effectiveShowThreatArrow = policy.EffectiveShowThreatArrow && !isTimeTrouble;
        var cacheKey = ComputeCacheKey(request.Fen, policy, isTimeTrouble);

        if (_cache.TryGet(cacheKey, out var cached) && cached != null)
        {
            var cacheHits = _state.IncrementCacheHits();
            _logger.LogInformation(
                "[AnalysisController] Cache HIT | Hash={Hash} | Bullet={Bullet} | Turbo={Turbo} | Brilliant={Brilliant} | Threat={Threat} | Class={Class} | Score={Score} | Elapsed={Elapsed}ms | HitRate={Rate:P0}",
                cacheKey[..8], effectiveBulletMode, isTimeTrouble, effectiveBrilliantMode, effectiveShowThreatArrow,
                cached.Classification, cached.Evaluation,
                sw.ElapsedMilliseconds,
                reqNum > 0 ? (double)cacheHits / reqNum : 0);

            var response = cached.CloneWithContext(request.Bbox, request.IsWhiteBottom);
            response.Settings = currentSettings.Clone();
            response.IsTimeTroubleTurbo = isTimeTrouble;
            response.GamePhase = effectiveGamePhase;
            response.Wdl = EvaluationService.ComputeWdl(response.Evaluation, request.Fen);
            response.Material = EvaluationService.ComputeMaterialBalance(request.Fen);
            if (_openingBook != null)
            {
                response.Opening = _state.ResolveStickyOpening(request.Fen, _openingBook);
            }
            _state.SupersedeWithCachedResult(response);
            await ChessHub.BroadcastAnalysis(_hubContext, response);

            if (_liveArchiveSession != null)
            {
                await _liveArchiveSession.RecordLiveAnalysisAsync(response, gameMeta, CancellationToken.None);
            }
            else if (_reviewService != null && _reviewService.RecordPosition(response))
            {
                await ChessHub.BroadcastReviewSummaryAsync(_hubContext, _reviewService.GetCurrentSummary());
            }

            return Ok(response);
        }

        var requestAborted = HttpContext?.RequestAborted ?? CancellationToken.None;
        var (generationId, linkedToken) = _state.BeginNewAnalysis(requestAborted);

        try
        {
            if (ChessBoard.TryParseFen(request.Fen, out var parsedBoard) &&
                parsedBoard.GenerateLegalMoves().Count == 0)
            {
                var isCheckmate = parsedBoard.IsInCheck(parsedBoard.WhiteToMove);
                var terminalScore = isCheckmate ? (parsedBoard.WhiteToMove ? -30000 : 30000) : 0;
                var terminalOutcome = isCheckmate ? (parsedBoard.WhiteToMove ? "0-1" : "1-0") : "1/2-1/2";
                var terminalIsUserTurn = (request.IsWhiteBottom && parsedBoard.WhiteToMove) ||
                                         (!request.IsWhiteBottom && !parsedBoard.WhiteToMove);
                var terminalUserScore = terminalIsUserTurn ? terminalScore : -terminalScore;

                if (gameMeta != null && GameArchiveRepository.NormalizeResult(gameMeta.GameResult) == "*")
                {
                    gameMeta.GameResult = terminalOutcome;
                    gameMeta.GamePhase = "ended";
                }

                var terminalResult = new AnalysisResult
                {
                    BestMoves = [],
                    Evaluation = terminalScore,
                    Bbox = (request.Bbox ?? new BoardBBox()).Clone(),
                    IsWhiteBottom = request.IsWhiteBottom,
                    Fen = request.Fen,
                    BrilliantMode = false,
                    BrilliantMove = null,
                    ThreatMove = null,
                    Wdl = EvaluationService.ComputeWdl(terminalScore, request.Fen),
                    Material = EvaluationService.ComputeMaterialBalance(request.Fen),
                    IsTimeTroubleTurbo = false,
                    GamePhase = "ended",
                    Settings = _settings.Get()
                };

                if (!_state.CompleteAnalysis(generationId, terminalResult, terminalUserScore, _evaluator, _openingBook))
                {
                    _state.IncrementCancelled();
                    return StatusCode(499, new { status = "cancelled", message = "Analysis superseded by a newer position." });
                }

                _cache.Set(cacheKey, terminalResult);
                await ChessHub.BroadcastAnalysis(_hubContext, terminalResult);

                if (_liveArchiveSession != null)
                {
                    await _liveArchiveSession.RecordLiveAnalysisAsync(terminalResult, gameMeta, CancellationToken.None);
                }
                else if (_reviewService != null && _reviewService.RecordPosition(terminalResult))
                {
                    await ChessHub.BroadcastReviewSummaryAsync(_hubContext, _reviewService.GetCurrentSummary());
                }

                _state.IncrementAnalysisOk();
                _logger.LogInformation(
                    "[AnalysisController] Terminal position ({Kind}) | Outcome={Outcome} | Score={Score} | Elapsed={Elapsed}ms",
                    isCheckmate ? "Checkmate" : "Stalemate", terminalOutcome, terminalScore, sw.ElapsedMilliseconds);

                return Ok(terminalResult);
            }

            var moves = await _stockfish.AnalyzeAsync(request.Fen, effectiveBrilliantMode, effectiveBulletMode, linkedToken);

            if (moves == null || moves.Count == 0)
            {
                if (linkedToken.IsCancellationRequested)
                {
                    _state.IncrementCancelled();
                    return StatusCode(499, new { status = "cancelled", message = "Analysis superseded by a newer position." });
                }

                var failed = _state.IncrementAnalysisFailed();
                _logger.LogError(
                    "[AnalysisController] Analysis FAILED — no results returned | FEN: {Fen} | Elapsed={Elapsed}ms | Alive={Alive} | Failed={Failed}",
                    request.Fen, sw.ElapsedMilliseconds, _stockfish.IsAlive, failed);
                return StatusCode(500, new { error = "Stockfish analysis failed or timed out." });
            }

            var clonedMoves = moves.Select(m => m.Clone()).ToList();
            var brilliantMove = BrilliantMoveDetector.AnnotateMoves(request.Fen, clonedMoves, effectiveBrilliantMode);

            string? threatMove = null;
            if (effectiveShowThreatArrow && !StockfishService.IsKingInCheck(request.Fen))
            {
                try
                {
                    threatMove = await _stockfish.AnalyzeThreatAsync(request.Fen, linkedToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "[AnalysisController] Threat lookup failed (non-fatal) | FEN: {Fen}",
                        request.Fen);
                }
            }

            var currentScore = clonedMoves[0].Score;
            var parts = request.Fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var activeColor = parts.Length > 1 ? parts[1] : "w";
            var activeScore = activeColor == "b" ? -currentScore : currentScore;

            var isUserTurn = (request.IsWhiteBottom && activeColor == "w") || (!request.IsWhiteBottom && activeColor == "b");
            var userScore = isUserTurn ? activeScore : -activeScore;

            var latestSettings = _settings.Get();
            var result = new AnalysisResult
            {
                BestMoves = clonedMoves,
                Evaluation = activeScore,
                Bbox = (request.Bbox ?? new BoardBBox()).Clone(),
                IsWhiteBottom = request.IsWhiteBottom,
                Fen = request.Fen,
                BrilliantMode = effectiveBrilliantMode,
                BrilliantMove = brilliantMove,
                ThreatMove = threatMove,
                Wdl = EvaluationService.ComputeWdl(activeScore, request.Fen),
                Material = EvaluationService.ComputeMaterialBalance(request.Fen),
                IsTimeTroubleTurbo = isTimeTrouble,
                GamePhase = effectiveGamePhase,
                Settings = latestSettings
            };

            if (!_state.CompleteAnalysis(generationId, result, userScore, _evaluator, _openingBook))
            {
                _state.IncrementCancelled();
                _logger.LogDebug(
                    "[AnalysisController] Analysis superseded before completion | FEN: {Fen}",
                    request.Fen);
                return StatusCode(499, new { status = "cancelled", message = "Analysis superseded by a newer position." });
            }

            _cache.Set(cacheKey, result);
            await ChessHub.BroadcastAnalysis(_hubContext, result);

            if (_liveArchiveSession != null)
            {
                await _liveArchiveSession.RecordLiveAnalysisAsync(result, gameMeta, CancellationToken.None);
            }
            else if (_reviewService != null && _reviewService.RecordPosition(result))
            {
                await ChessHub.BroadcastReviewSummaryAsync(_hubContext, _reviewService.GetCurrentSummary());
            }

            var okCount = _state.IncrementAnalysisOk();
            _logger.LogInformation(
                "[AnalysisController] Analysis OK | Score={Score} | Class={Class} | BestMove={Move} | Brilliant={Brilliant} | PVs={Count} | Elapsed={Elapsed}ms | TotalOK={Total}",
                currentScore, result.Classification, clonedMoves[0].Move,
                brilliantMove?.Move ?? "-", clonedMoves.Count,
                sw.ElapsedMilliseconds, okCount);

            return Ok(result);
        }
        catch (OperationCanceledException)
        {
            _state.IncrementCancelled();
            _logger.LogDebug(
                "[AnalysisController] Analysis cancelled (499) | FEN: {Fen} | Elapsed={Elapsed}ms",
                request.Fen, sw.ElapsedMilliseconds);
            return StatusCode(499, new { status = "cancelled", message = "Analysis superseded by a newer position." });
        }
        catch (Exception ex)
        {
            _state.IncrementAnalysisFailed();
            _logger.LogError(ex,
                "[AnalysisController] Unhandled exception during analysis | FEN: {Fen} | Elapsed={Elapsed}ms | Alive={Alive}",
                request.Fen, sw.ElapsedMilliseconds, _stockfish.IsAlive);
            return StatusCode(500, new { error = "Internal server error during analysis." });
        }
        finally
        {
            _state.EndAnalysis(generationId);
        }
    }

    /// <summary>GET /api/analyze/status — Health check endpoint</summary>
    [HttpGet("status")]
    public IActionResult Status()
    {
        RecordExtensionIfPresent();
        var uptime = DateTime.UtcNow - _state.ServiceStart;
        var total = _state.TotalRequests;
        var cacheHits = _state.CacheHits;
        var (extConnected, extLastSeenUtc) = _state.GetExtensionStatus();
        var extVersion = _state.GetExtensionVersion();
        var currentSettings = _settings.Get();
        var activeEngine = _stockfish.GetActiveOptions();
        var logicalCores = Math.Max(1, Environment.ProcessorCount);
        var effectiveThreads = EngineOptions.ClampThreadsForHardware(activeEngine.Threads, logicalCores);

        return Ok(new
        {
            stockfishAlive = _stockfish.IsAlive,
            cacheEntries = _cache.Count,
            timestamp = DateTime.UtcNow,
            uptime = uptime.ToString(@"hh\:mm\:ss"),
            enginePreset = activeEngine.Preset,
            logicalCores,
            bulletMode = currentSettings.BulletMode,
            backendPort = currentSettings.BackendPort,
            skillProfile = activeEngine.SkillProfile,
            engine = new
            {
                logicalCores,
                preset = activeEngine.Preset,
                threads = activeEngine.Threads,
                effectiveThreads,
                hashMb = activeEngine.HashMb,
                depth = activeEngine.Depth,
                moveTimeMs = activeEngine.MoveTimeMs,
                multiPv = activeEngine.MultiPv,
                skillProfile = activeEngine.SkillProfile,
                limitStrength = activeEngine.LimitStrength,
                uciElo = activeEngine.UciElo,
                skillLevel = activeEngine.SkillLevel,
                bulletMode = currentSettings.BulletMode
            },
            extension = new
            {
                connected = extConnected,
                lastSeenUtc = extLastSeenUtc,
                version = extVersion
            },
            requests = new
            {
                total,
                ok = _state.AnalysisOk,
                failed = _state.AnalysisFailed,
                cacheHit = cacheHits,
                cancelled = _state.Cancelled,
                cacheHitRate = total > 0
                    ? Math.Round((double)cacheHits / total * 100, 1)
                    : 0.0
            }
        });
    }

    /// <summary>GET /api/analyze/diagnostics — Deep engine diagnostics</summary>
    [HttpGet("diagnostics")]
    public IActionResult Diagnostics()
    {
        RecordExtensionIfPresent();
        var uptime = DateTime.UtcNow - _state.ServiceStart;
        var total = _state.TotalRequests;
        var cacheHits = _state.CacheHits;
        var analysisOk = _state.AnalysisOk;
        var (extConnected, extLastSeenUtc) = _state.GetExtensionStatus();
        var extVersion = _state.GetExtensionVersion();

        _logger.LogDebug("[AnalysisController] Diagnostics requested");
        return Ok(new
        {
            service = new
            {
                uptime = uptime.ToString(@"hh\:mm\:ss"),
                uptimeSeconds = (int)uptime.TotalSeconds,
                startedAt = _state.ServiceStart,
                lastAnalysis = _state.GetLatest()?.Classification,
            },
            extension = new
            {
                connected = extConnected,
                lastSeenUtc = extLastSeenUtc,
                version = extVersion
            },
            requests = new
            {
                total,
                analysisOk,
                analysisFailed = _state.AnalysisFailed,
                cacheHits,
                cancelled = _state.Cancelled,
                cacheHitPct = total > 0
                    ? Math.Round((double)cacheHits / total * 100, 1)
                    : 0.0,
                successPct = total > 0
                    ? Math.Round((double)analysisOk / total * 100, 1)
                    : 0.0
            },
            engine = _stockfish.GetDiagnostics(),
            cache = new { entries = _cache.Count },
            timestamp = DateTime.UtcNow
        });
    }

    /// <summary>GET /api/analyze/latest — Returns the most recent analysis</summary>
    [HttpGet("latest")]
    public IActionResult Latest()
    {
        RecordExtensionIfPresent();
        var latest = _state.GetLatest();
        if (latest == null)
            return NoContent();

        latest.Settings = _settings.Get();
        return Ok(latest);
    }

    /// <summary>POST /api/analyze/reset — Clears per-game state and archives completed review</summary>
    [HttpPost("reset")]
    public async Task<IActionResult> Reset()
    {
        RecordExtensionIfPresent();
        if (_liveArchiveSession != null)
        {
            await _liveArchiveSession.ArchiveAndResetAsync(CancellationToken.None);
        }
        else
        {
            _reviewService?.ArchiveAndStartNewGame();
        }

        _state.Reset();
        _cache.Clear();

        if (_reviewService != null)
        {
            await ChessHub.BroadcastReviewSummaryAsync(_hubContext, _reviewService.GetCurrentSummary());
        }

        _logger.LogInformation(
            "[AnalysisController] Game state RESET | Stats: Requests={Req} | OK={Ok} | Failed={Fail} | CacheHit={Cache} | Cancelled={Cancelled}",
            _state.TotalRequests, _state.AnalysisOk,
            _state.AnalysisFailed, _state.CacheHits, _state.Cancelled);
        return Ok(new { status = "reset" });
    }

    private void RecordExtensionIfPresent()
    {
        if (HttpContext?.Request?.Headers.TryGetValue(AnalysisStateService.ClientHeaderName, out var client) == true &&
            client.ToString().Trim().Equals(AnalysisStateService.ExtensionClientValue, StringComparison.OrdinalIgnoreCase))
        {
            string? extVersion = null;
            if (HttpContext.Request.Headers.TryGetValue(AnalysisStateService.ExtensionVersionHeaderName, out var ver))
            {
                extVersion = ver.ToString();
            }
            _state.RecordExtensionSeen(extVersion);
        }
    }

    internal static string ComputeCacheKey(string fen, EffectiveAnalysisPolicy policy, bool isTimeTrouble = false)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var eng = policy.EffectiveEngineOptions;
        var fastBullet = policy.EffectiveBulletMode || isTimeTrouble;
        var threat = policy.EffectiveShowThreatArrow && !isTimeTrouble;
        var brilliant = policy.EffectiveBrilliantMode && !isTimeTrouble;
        var depth = isTimeTrouble ? EngineOptions.BulletDepth : eng.EffectiveDepth;
        var moveTime = isTimeTrouble ? EngineOptions.BulletMoveTimeMs : eng.EffectiveMoveTimeMs;
        var multiPv = isTimeTrouble ? EngineOptions.BulletMultiPv : eng.EffectiveMultiPv;
        var input =
            $"{fen}" +
            $"|bullet={(fastBullet ? 1 : 0)}" +
            $"|threat={(threat ? 1 : 0)}" +
            $"|brilliant={(brilliant ? 1 : 0)}" +
            $"|d={depth}" +
            $"|mt={moveTime}" +
            $"|pv={multiPv}" +
            $"|ls={(eng.EffectiveLimitStrength ? 1 : 0)}" +
            $"|elo={eng.EffectiveUciElo}" +
            $"|sk={eng.EffectiveSkillLevel}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    internal static string ComputeCacheKey(string fen, bool brilliantMode, EngineOptions? engineOptions = null)
    {
        var opts = (engineOptions ?? EngineOptions.Default).Clamp();
        var isBullet = string.Equals(opts.Preset, EngineOptions.PresetBullet, StringComparison.Ordinal);
        var input =
            $"{fen}" +
            $"|bullet={(isBullet ? 1 : 0)}" +
            $"|threat=0" +
            $"|brilliant={(!isBullet && brilliantMode ? 1 : 0)}" +
            $"|d={opts.Depth}" +
            $"|mt={opts.MoveTimeMs}" +
            $"|pv={opts.MultiPv}" +
            $"|ls={(opts.LimitStrength ? 1 : 0)}" +
            $"|elo={opts.UciElo}" +
            $"|sk={opts.SkillLevel}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
