using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace BrainBackend.Controllers;

[ApiController]
[Route("api/settings")]
public class SettingsController : ControllerBase
{
    private readonly SettingsService _settings;
    private readonly AnalysisStateService _state;
    private readonly IHubContext<ChessHub> _hubContext;
    private readonly ILogger<SettingsController> _logger;

    public SettingsController(
        SettingsService settings,
        AnalysisStateService state,
        IHubContext<ChessHub> hubContext,
        ILogger<SettingsController> logger)
    {
        _settings = settings;
        _state = state;
        _hubContext = hubContext;
        _logger = logger;
    }

    /// <summary>GET /api/settings — Returns the current persisted kazak settings.</summary>
    [HttpGet]
    public IActionResult Get()
    {
        RecordExtensionIfPresent();
        return Ok(_settings.Get());
    }

    /// <summary>PUT /api/settings — Validates, clamps, persists, and broadcasts updated settings.</summary>
    [HttpPut]
    public async Task<IActionResult> Put([FromBody] KazakSettings? settings)
    {
        RecordExtensionIfPresent();

        if (settings == null)
        {
            return BadRequest(new { error = "Settings payload is required." });
        }

        var updated = _settings.Update(settings);
        await ChessHub.BroadcastSettings(_hubContext, updated);

        _logger.LogInformation(
            "[SettingsController] Settings updated | Arrows={Arrows} | BestOnly={BestOnly} | Compact={Compact} | Brilliant={Brilliant} | Debug={Debug} | Lang={Lang} | Theme={Theme}",
            updated.ShowArrows, updated.BestMoveOnly, updated.CompactHint,
            updated.BrilliantMode, updated.DebugLog, updated.Language, updated.Theme);

        return Ok(updated);
    }

    private void RecordExtensionIfPresent()
    {
        if (HttpContext?.Request?.Headers.TryGetValue(AnalysisStateService.ClientHeaderName, out var client) == true &&
            client.ToString().Trim().Equals(AnalysisStateService.ExtensionClientValue, StringComparison.OrdinalIgnoreCase))
        {
            _state.RecordExtensionSeen();
        }
    }
}
