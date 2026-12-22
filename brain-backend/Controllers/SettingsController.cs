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
    private readonly IStockfishService? _stockfish;
    private readonly FenCacheService? _cache;

    public SettingsController(
        SettingsService settings,
        AnalysisStateService state,
        IHubContext<ChessHub> hubContext,
        ILogger<SettingsController> logger,
        IStockfishService? stockfish = null,
        FenCacheService? cache = null)
    {
        _settings = settings;
        _state = state;
        _hubContext = hubContext;
        _logger = logger;
        _stockfish = stockfish;
        _cache = cache;
    }

    /// <summary>GET /api/settings — Returns the current persisted kazak settings.</summary>
    [HttpGet]
    public IActionResult Get()
    {
        RecordExtensionIfPresent();
        return Ok(_settings.Get());
    }

    /// <summary>PUT /api/settings — Validates, clamps, persists, applies engine options, and broadcasts updated settings.</summary>
    [HttpPut]
    public async Task<IActionResult> Put([FromBody] KazakSettings? settings)
    {
        RecordExtensionIfPresent();

        if (settings == null)
        {
            return BadRequest(new { error = "Settings payload is required." });
        }

        var previous = _settings.Get();
        var updated = _settings.Update(settings);

        var engineChanged = HaveEngineSettingsChanged(previous, updated);
        var searchParamsChanged = HaveSearchParametersChanged(previous, updated);

        if (engineChanged && _stockfish != null)
        {
            var targetOptions = EngineOptions.FromSettings(updated, EngineOptions.Default);
            var ct = HttpContext?.RequestAborted ?? CancellationToken.None;
            await _stockfish.ApplyOptionsAsync(targetOptions, ct);
        }

        if (searchParamsChanged && _cache != null)
        {
            _cache.Clear();
            _logger.LogDebug("[SettingsController] Cleared FenCacheService after search parameter change");
        }

        await ChessHub.BroadcastSettings(_hubContext, updated);

        _logger.LogInformation(
            "[SettingsController] Settings updated | Arrows={Arrows} | BestOnly={BestOnly} | Compact={Compact} | Brilliant={Brilliant} | Debug={Debug} | Lang={Lang} | Theme={Theme} | Preset={Preset} | Threads={Threads} | Hash={Hash} | Depth={Depth} | MoveTime={MoveTime}",
            updated.ShowArrows, updated.BestMoveOnly, updated.CompactHint,
            updated.BrilliantMode, updated.DebugLog, updated.Language, updated.Theme,
            updated.EnginePreset ?? "-", updated.EngineThreads?.ToString() ?? "-",
            updated.EngineHashMb?.ToString() ?? "-", updated.EngineDepth?.ToString() ?? "-",
            updated.EngineMoveTimeMs?.ToString() ?? "-");

        return Ok(updated);
    }

    internal static bool HaveEngineSettingsChanged(KazakSettings previous, KazakSettings updated) =>
        !string.Equals(previous.EnginePreset, updated.EnginePreset, StringComparison.Ordinal) ||
        previous.EngineThreads != updated.EngineThreads ||
        previous.EngineHashMb != updated.EngineHashMb ||
        previous.EngineDepth != updated.EngineDepth ||
        previous.EngineMoveTimeMs != updated.EngineMoveTimeMs ||
        previous.EngineMultiPv != updated.EngineMultiPv;

    internal static bool HaveSearchParametersChanged(KazakSettings previous, KazakSettings updated) =>
        !string.Equals(previous.EnginePreset, updated.EnginePreset, StringComparison.Ordinal) ||
        previous.EngineDepth != updated.EngineDepth ||
        previous.EngineMoveTimeMs != updated.EngineMoveTimeMs ||
        previous.EngineMultiPv != updated.EngineMultiPv;

    private void RecordExtensionIfPresent()
    {
        if (HttpContext?.Request?.Headers.TryGetValue(AnalysisStateService.ClientHeaderName, out var client) == true &&
            client.ToString().Trim().Equals(AnalysisStateService.ExtensionClientValue, StringComparison.OrdinalIgnoreCase))
        {
            _state.RecordExtensionSeen();
        }
    }
}
