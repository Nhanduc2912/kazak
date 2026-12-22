using System.Text.Json.Serialization;

namespace Kazak.Desktop.Models;

/// <summary>
/// Settings contract shared with brain-backend (/api/settings).
/// </summary>
public sealed class KazakSettings
{
    public bool ShowArrows { get; set; } = true;
    public bool BestMoveOnly { get; set; } = false;
    public bool CompactHint { get; set; } = false;
    public bool BrilliantMode { get; set; } = false;
    public bool DebugLog { get; set; } = false;
    public string Language { get; set; } = "vi";
    public string Theme { get; set; } = "dark";

    // Optional engine tuning fields aligned 1:1 with brain-backend KazakSettings JSON contract.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EnginePreset { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineThreads { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineHashMb { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineDepth { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineMoveTimeMs { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineMultiPv { get; set; }

    public KazakSettings Clone() => new()
    {
        ShowArrows = ShowArrows,
        BestMoveOnly = BestMoveOnly,
        CompactHint = CompactHint,
        BrilliantMode = BrilliantMode,
        DebugLog = DebugLog,
        Language = NormalizeLanguage(Language),
        Theme = NormalizeTheme(Theme),
        EnginePreset = NormalizeEnginePreset(EnginePreset),
        EngineThreads = EngineThreads.HasValue ? Math.Clamp(EngineThreads.Value, 1, 64) : null,
        EngineHashMb = EngineHashMb.HasValue ? Math.Clamp(EngineHashMb.Value, 16, 2048) : null,
        EngineDepth = EngineDepth.HasValue ? Math.Clamp(EngineDepth.Value, 1, 30) : null,
        EngineMoveTimeMs = EngineMoveTimeMs.HasValue ? Math.Clamp(EngineMoveTimeMs.Value, 50, 15000) : null,
        EngineMultiPv = EngineMultiPv.HasValue ? Math.Clamp(EngineMultiPv.Value, 1, 10) : null
    };

    public static string? NormalizeEnginePreset(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim().ToLowerInvariant() switch
        {
            "fast" => "fast",
            "balanced" => "balanced",
            "deep" => "deep",
            "custom" => "custom",
            _ => "balanced"
        };
    }

    public static string NormalizeLanguage(string? value)
    {
        if (string.Equals(value, "en", StringComparison.OrdinalIgnoreCase))
            return "en";
        return "vi";
    }

    public static string NormalizeTheme(string? value)
    {
        if (string.Equals(value, "light", StringComparison.OrdinalIgnoreCase))
            return "light";
        return "dark";
    }
}
