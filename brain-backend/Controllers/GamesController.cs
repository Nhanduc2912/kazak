using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Mvc;

namespace BrainBackend.Controllers;

/// <summary>
/// Local SQLite Game Archive, Batch Deep Review, PGN Import/Export, and Sandbox Analysis API.
/// </summary>
[ApiController]
[Route("api/games")]
public class GamesController : ControllerBase
{
    private readonly IGameArchiveRepository _repository;
    private readonly PgnService _pgnService;
    private readonly BatchGameReviewService _batchReview;
    private readonly IStockfishService _stockfish;
    private readonly IOpeningBookService? _openingBook;
    private readonly ILogger<GamesController> _logger;

    public GamesController(
        IGameArchiveRepository repository,
        PgnService pgnService,
        BatchGameReviewService batchReview,
        IStockfishService stockfish,
        ILogger<GamesController> logger,
        IOpeningBookService? openingBook = null)
    {
        _repository = repository;
        _pgnService = pgnService;
        _batchReview = batchReview;
        _stockfish = stockfish;
        _logger = logger;
        _openingBook = openingBook;
    }

    /// <summary>GET /api/games?q=&amp;platform=&amp;opening=&amp;limit=50</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ArchivedGameSummary>>> ListGames(
        [FromQuery] string? q = null,
        [FromQuery] string? platform = null,
        [FromQuery] string? opening = null,
        [FromQuery] int limit = GameArchiveRepository.DefaultSearchLimit,
        CancellationToken ct = default)
    {
        var games = await _repository.SearchGamesAsync(q, platform, opening, limit, ct);
        return Ok(games);
    }

    /// <summary>GET /api/games/insights</summary>
    [HttpGet("insights")]
    public async Task<ActionResult<PlayerInsightsDto>> GetInsights(CancellationToken ct = default)
    {
        var insights = await _repository.GetPlayerInsightsAsync(ct);
        return Ok(insights);
    }

    /// <summary>GET /api/games/{id}</summary>
    [HttpGet("{id}")]
    public async Task<ActionResult<ArchivedGameDetail>> GetGame(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return BadRequest(new { error = "Game ID is required." });

        var detail = await _repository.GetGameDetailAsync(id, ct);
        if (detail == null)
            return NotFound(new { error = $"Game '{id}' not found." });

        return Ok(detail);
    }

    /// <summary>POST /api/games/{id}/analyze?depth=14</summary>
    [HttpPost("{id}/analyze")]
    public async Task<IActionResult> StartDeepReview(
        string id,
        [FromQuery] int depth = BatchGameReviewService.DefaultReviewDepth,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return BadRequest(new { error = "Game ID is required." });

        var start = await _batchReview.StartReviewAsync(id, depth, ct);
        if (!start.Found)
            return NotFound(new { error = $"Game '{id}' not found." });

        if (start.AlreadyRunning)
            return Ok(start.Progress);

        return AcceptedAtAction(nameof(GetGame), new { id }, start.Progress);
    }

    /// <summary>DELETE /api/games/{id}/analyze</summary>
    [HttpDelete("{id}/analyze")]
    public IActionResult CancelDeepReview(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return BadRequest(new { error = "Game ID is required." });

        var cancelled = _batchReview.CancelReview(id);
        var progress = _batchReview.GetProgress(id);
        return Ok(new
        {
            gameId = id,
            cancelled,
            status = cancelled ? "cancelling" : (progress?.Status ?? "idle")
        });
    }

    /// <summary>POST /api/games/import-pgn</summary>
    [HttpPost("import-pgn")]
    public async Task<ActionResult<ArchivedGameDetail>> ImportPgn(
        [FromBody] PgnImportRequest? request,
        CancellationToken ct = default)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Pgn))
            return BadRequest(new { error = "PGN text is required." });

        ArchivedGameDetail detail;
        try
        {
            detail = _pgnService.ImportPgn(request);
        }
        catch (FormatException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        await _repository.SaveOrUpdateGameAsync(detail, ct);

        if (request.RunDeepReview)
        {
            var depth = request.TargetDepth ?? BatchGameReviewService.DefaultReviewDepth;
            await _batchReview.StartReviewAsync(detail.Summary.GameId, depth, ct);
        }

        _logger.LogInformation(
            "[GamesController] Imported PGN game {GameId} | Platform={Platform} | Plies={Plies}",
            detail.Summary.GameId, detail.Summary.Platform, detail.Summary.TotalPlies);

        return CreatedAtAction(nameof(GetGame), new { id = detail.Summary.GameId }, detail);
    }

    /// <summary>GET /api/games/{id}/pgn</summary>
    [HttpGet("{id}/pgn")]
    public async Task<IActionResult> ExportPgn(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return BadRequest(new { error = "Game ID is required." });

        var detail = await _repository.GetGameDetailAsync(id, ct);
        if (detail == null)
            return NotFound(new { error = $"Game '{id}' not found." });

        var pgn = _pgnService.ExportPgn(detail);
        return Content(pgn, "text/plain; charset=utf-8");
    }

    /// <summary>
    /// POST /api/games/sandbox-analyze — Analyzes a What-if / Retry Mistake position via
    /// AnalyzePositionExactAsync (+ optional AnalyzeThreatAsync) without mutating live AnalysisStateService.
    /// </summary>
    [HttpPost("sandbox-analyze")]
    public async Task<IActionResult> SandboxAnalyze(
        [FromBody] SandboxAnalyzeRequest? request,
        CancellationToken ct = default)
    {
        if (request == null || !FenValidator.IsValidFen(request.Fen))
            return BadRequest(new { error = "Invalid FEN string." });

        if (_stockfish.IsRestarting)
            return StatusCode(503, new { error = "Engine is restarting, retry shortly.", restarting = true });

        if (!_stockfish.IsAlive)
        {
            _stockfish.TryEnsureAlive();
            if (_stockfish.IsRestarting)
                return StatusCode(503, new { error = "Engine is restarting, retry shortly.", restarting = true });

            return StatusCode(503, new { error = "Stockfish engine is unavailable.", restarting = false });
        }

        var depth = Math.Clamp(
            request.Depth ?? BatchGameReviewService.DefaultReviewDepth,
            EngineOptions.MinDepth,
            EngineOptions.MaxDepth);
        var multiPv = Math.Clamp(
            request.MultiPv ?? BatchGameReviewService.ReviewMultiPv,
            EngineOptions.MinMultiPv,
            EngineOptions.MaxMultiPv);

        var result = await _stockfish.AnalyzePositionExactAsync(request.Fen, depth, multiPv, ct);
        result ??= new AnalysisResult { Fen = request.Fen };

        if (result.BestMoves.Count > 0)
        {
            var clonedMoves = result.BestMoves.Select(m => m.Clone()).ToList();
            result.BestMoves = clonedMoves;
            result.BrilliantMove = BrilliantMoveDetector.AnnotateMoves(request.Fen, clonedMoves, brilliantMode: true);
            result.BrilliantMode = true;
        }

        if (request.IncludeThreat && !StockfishService.IsKingInCheck(request.Fen))
        {
            try
            {
                result.ThreatMove = await _stockfish.AnalyzeThreatAsync(request.Fen, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[GamesController] Sandbox threat lookup failed (non-fatal) | FEN={Fen}", request.Fen);
            }
        }

        if (_openingBook != null)
        {
            result.Opening = _openingBook.LookupByFen(request.Fen);
        }

        result.Wdl = EvaluationService.ComputeWdl(result.Evaluation, request.Fen);
        result.Material = EvaluationService.ComputeMaterialBalance(request.Fen);

        return Ok(result);
    }

    /// <summary>DELETE /api/games/{id}</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteGame(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return BadRequest(new { error = "Game ID is required." });

        _batchReview.CancelReview(id);
        var deleted = await _repository.DeleteGameAsync(id, ct);
        if (!deleted)
            return NotFound(new { error = $"Game '{id}' not found." });

        return NoContent();
    }
}
