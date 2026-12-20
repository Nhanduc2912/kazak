using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace BrainBackend.Controllers;

[ApiController]
[Route("api/analyze")]
public class AnalysisController : ControllerBase
{
    private readonly IStockfishService _stockfish;
    private readonly FenCacheService _cache;
    private readonly EvaluationService _evaluator;
    private readonly AnalysisStateService _state;
    private readonly IHubContext<ChessHub> _hubContext;
    private readonly ILogger<AnalysisController> _logger;

    public AnalysisController(
        IStockfishService stockfish,
        FenCacheService cache,
        EvaluationService evaluator,
        AnalysisStateService state,
        IHubContext<ChessHub> hubContext,
        ILogger<AnalysisController> logger)
    {
        _stockfish = stockfish;
        _cache = cache;
        _evaluator = evaluator;
        _state = state;
        _hubContext = hubContext;
        _logger = logger;
    }

    /// <summary>
    /// POST /api/analyze
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Analyze([FromBody] AnalysisRequest? request)
    {
        var sw = Stopwatch.StartNew();
        var reqNum = _state.IncrementTotalRequests();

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
            _state.IncrementAnalysisFailed();
            _logger.LogError(
                "[AnalysisController] Engine DEAD (not restarting) | FEN: {Fen}",
                request.Fen);
            return StatusCode(503, new { error = "Stockfish engine is unavailable.", restarting = false });
        }

        var fenHash = ComputeSha256(request.Fen);
        if (_cache.TryGet(fenHash, out var cached) && cached != null)
        {
            var cacheHits = _state.IncrementCacheHits();
            _logger.LogInformation(
                "[AnalysisController] Cache HIT | Hash={Hash} | Class={Class} | Score={Score} | Elapsed={Elapsed}ms | HitRate={Rate:P0}",
                fenHash[..8], cached.Classification, cached.Evaluation,
                sw.ElapsedMilliseconds,
                reqNum > 0 ? (double)cacheHits / reqNum : 0);

            var response = cached.CloneWithContext(request.Bbox, request.IsWhiteBottom);
            _state.SupersedeWithCachedResult(response);
            await ChessHub.BroadcastAnalysis(_hubContext, response);
            return Ok(response);
        }

        var requestAborted = HttpContext?.RequestAborted ?? CancellationToken.None;
        var (generationId, linkedToken) = _state.BeginNewAnalysis(requestAborted);

        try
        {
            var moves = await _stockfish.AnalyzeAsync(request.Fen, linkedToken);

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

            var currentScore = moves[0].Score;
            var parts = request.Fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var activeColor = parts.Length > 1 ? parts[1] : "w";
            var activeScore = activeColor == "b" ? -currentScore : currentScore;

            var isUserTurn = (request.IsWhiteBottom && activeColor == "w") || (!request.IsWhiteBottom && activeColor == "b");
            var userScore = isUserTurn ? activeScore : -activeScore;

            var result = new AnalysisResult
            {
                BestMoves = moves.Select(m => m.Clone()).ToList(),
                Evaluation = activeScore,
                Bbox = (request.Bbox ?? new BoardBBox()).Clone(),
                IsWhiteBottom = request.IsWhiteBottom,
                Fen = request.Fen
            };

            if (!_state.CompleteAnalysis(generationId, result, userScore, _evaluator))
            {
                _state.IncrementCancelled();
                _logger.LogDebug(
                    "[AnalysisController] Analysis superseded before completion | FEN: {Fen}",
                    request.Fen);
                return StatusCode(499, new { status = "cancelled", message = "Analysis superseded by a newer position." });
            }

            _cache.Set(fenHash, result);
            await ChessHub.BroadcastAnalysis(_hubContext, result);

            var okCount = _state.IncrementAnalysisOk();
            _logger.LogInformation(
                "[AnalysisController] Analysis OK | Score={Score} | Class={Class} | BestMove={Move} | PVs={Count} | Elapsed={Elapsed}ms | TotalOK={Total}",
                currentScore, result.Classification, moves[0].Move, moves.Count,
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
        var uptime = DateTime.UtcNow - _state.ServiceStart;
        var total = _state.TotalRequests;
        var cacheHits = _state.CacheHits;

        return Ok(new
        {
            stockfishAlive = _stockfish.IsAlive,
            cacheEntries = _cache.Count,
            timestamp = DateTime.UtcNow,
            uptime = uptime.ToString(@"hh\:mm\:ss"),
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
        var uptime = DateTime.UtcNow - _state.ServiceStart;
        var total = _state.TotalRequests;
        var cacheHits = _state.CacheHits;
        var analysisOk = _state.AnalysisOk;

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
        var latest = _state.GetLatest();
        if (latest == null)
            return NoContent();
        return Ok(latest);
    }

    /// <summary>POST /api/analyze/reset — Clears per-game state</summary>
    [HttpPost("reset")]
    public IActionResult Reset()
    {
        _state.Reset();
        _cache.Clear();
        _logger.LogInformation(
            "[AnalysisController] Game state RESET | Stats: Requests={Req} | OK={Ok} | Failed={Fail} | CacheHit={Cache} | Cancelled={Cancelled}",
            _state.TotalRequests, _state.AnalysisOk,
            _state.AnalysisFailed, _state.CacheHits, _state.Cancelled);
        return Ok(new { status = "reset" });
    }

    private static string ComputeSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
