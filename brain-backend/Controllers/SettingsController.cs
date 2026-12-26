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

        var engineFallback = _stockfish?.GetActiveOptions() ?? EngineOptions.Default;
        var previousPolicy = EffectiveAnalysisPolicy.Resolve(previous, BoardInteractionMode.Live, engineFallback);
        var updatedPolicy = EffectiveAnalysisPolicy.Resolve(updated, BoardInteractionMode.Live, engineFallback);

        var engineChanged = previousPolicy.EffectiveEngineOptions != updatedPolicy.EffectiveEngineOptions;
        var searchParamsChanged = HaveSearchParametersChanged(previous, updated, engineFallback);

        if (engineChanged && _stockfish != null)
        {
            var targetOptions = updatedPolicy.EffectiveEngineOptions.ToEngineOptions();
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
            "[SettingsController] Settings updated | Arrows={Arrows} | BestOnly={BestOnly} | Compact={Compact} | Brilliant={Brilliant} | Bullet={Bullet} | Threat={Threat} | Debug={Debug} | Lang={Lang} | Theme={Theme} | Preset={Preset} | Skill={Skill} | Threads={Threads} | Hash={Hash} | Depth={Depth} | MoveTime={MoveTime}",
            updated.ShowArrows, updated.BestMoveOnly, updated.CompactHint,
            updated.BrilliantMode, updated.BulletMode, updated.ShowThreatArrow,
            updated.DebugLog, updated.Language, updated.Theme,
            updated.EnginePreset ?? "-", updated.EngineSkillProfile ?? "-",
            updated.EngineThreads?.ToString() ?? "-",
            updated.EngineHashMb?.ToString() ?? "-", updated.EngineDepth?.ToString() ?? "-",
            updated.EngineMoveTimeMs?.ToString() ?? "-");

        return Ok(updated);
    }

    internal static bool HaveEngineSettingsChanged(
        KazakSettings previous,
        KazakSettings updated,
        EngineOptions? engineFallback = null)
    {
        var prevEng = EffectiveAnalysisPolicy.Resolve(previous, BoardInteractionMode.Live, engineFallback).EffectiveEngineOptions;
        var nextEng = EffectiveAnalysisPolicy.Resolve(updated, BoardInteractionMode.Live, engineFallback).EffectiveEngineOptions;
        return prevEng != nextEng;
    }

    internal static bool HaveSearchParametersChanged(
        KazakSettings previous,
        KazakSettings updated,
        EngineOptions? engineFallback = null)
    {
        var prev = EffectiveAnalysisPolicy.Resolve(previous, BoardInteractionMode.Live, engineFallback).EffectiveEngineOptions;
        var next = EffectiveAnalysisPolicy.Resolve(updated, BoardInteractionMode.Live, engineFallback).EffectiveEngineOptions;
        return !string.Equals(prev.EffectivePreset, next.EffectivePreset, StringComparison.Ordinal) ||
               prev.EffectiveDepth != next.EffectiveDepth ||
               prev.EffectiveMoveTimeMs != next.EffectiveMoveTimeMs ||
               prev.EffectiveMultiPv != next.EffectiveMultiPv ||
               !string.Equals(prev.EffectiveSkillProfile, next.EffectiveSkillProfile, StringComparison.Ordinal) ||
               prev.EffectiveLimitStrength != next.EffectiveLimitStrength ||
               prev.EffectiveUciElo != next.EffectiveUciElo ||
               prev.EffectiveSkillLevel != next.EffectiveSkillLevel;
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
}
