using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace BrainBackend.Controllers;

/// <summary>
/// Passive game review endpoints exposing current and last completed game summaries.
/// </summary>
[ApiController]
[Route("api/review")]
public class ReviewController : ControllerBase
{
    private readonly GameReviewService _reviewService;
    private readonly IHubContext<ChessHub> _hubContext;
    private readonly ILogger<ReviewController> _logger;
    private readonly LiveGameArchiveSession? _liveArchiveSession;

    public ReviewController(
        GameReviewService reviewService,
        IHubContext<ChessHub> hubContext,
        ILogger<ReviewController> logger,
        LiveGameArchiveSession? liveArchiveSession = null)
    {
        _reviewService = reviewService;
        _hubContext = hubContext;
        _logger = logger;
        _liveArchiveSession = liveArchiveSession;
    }

    /// <summary>GET /api/review/current — Returns the current game review summary (empty if no moves yet).</summary>
    [HttpGet("current")]
    public ActionResult<GameReviewSummary> GetCurrent()
    {
        return Ok(_reviewService.GetCurrentSummary());
    }

    /// <summary>GET /api/review/last — Returns the last completed game review summary, or 204 No Content if none.</summary>
    [HttpGet("last")]
    public ActionResult<GameReviewSummary> GetLast()
    {
        var last = _reviewService.GetLastCompletedSummary();
        if (last == null)
            return NoContent();

        return Ok(last);
    }

    /// <summary>POST /api/review/reset — Clears the current review session and returns the fresh summary.</summary>
    [HttpPost("reset")]
    public async Task<ActionResult<GameReviewSummary>> Reset(CancellationToken ct)
    {
        _liveArchiveSession?.ResetSessionWithoutArchiving();
        var fresh = _reviewService.ResetCurrent();
        await ChessHub.BroadcastReviewSummaryAsync(_hubContext, fresh, ct);

        _logger.LogInformation(
            "[ReviewController] Current review reset | GameId={GameId}",
            fresh.GameId);

        return Ok(fresh);
    }
}
