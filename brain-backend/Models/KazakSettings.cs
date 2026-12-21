using System.Text.Json.Serialization;

namespace BrainBackend.Models;

public class KazakSettings
{
    public const string DefaultLanguage = "vi";
    public const string DefaultTheme = "dark";

    public bool ShowArrows { get; set; } = true;
    public bool BestMoveOnly { get; set; } = false;
    public bool CompactHint { get; set; } = false;
    public bool BrilliantMode { get; set; } = false;
    public bool DebugLog { get; set; } = false;
    public string Language { get; set; } = DefaultLanguage;
    public string Theme { get; set; } = DefaultTheme;

    // Optional engine tuning fields carried in the DTO for forward compatibility.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineDepth { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineMoveTimeMs { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineMultiPv { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineThreads { get; set; }

    public KazakSettings Clone() => new()
    {
        ShowArrows = ShowArrows,
        BestMoveOnly = BestMoveOnly,
        CompactHint = CompactHint,
        BrilliantMode = BrilliantMode,
        DebugLog = DebugLog,
        Language = Language,
        Theme = Theme,
        EngineDepth = EngineDepth,
        EngineMoveTimeMs = EngineMoveTimeMs,
        EngineMultiPv = EngineMultiPv,
        EngineThreads = EngineThreads
    };

    public static KazakSettings Normalize(KazakSettings? input)
    {
        var s = input?.Clone() ?? new KazakSettings();

        var lang = s.Language?.Trim().ToLowerInvariant();
        s.Language = lang is "vi" or "en" ? lang : DefaultLanguage;

        var theme = s.Theme?.Trim().ToLowerInvariant();
        s.Theme = theme is "dark" or "light" ? theme : DefaultTheme;

        if (s.EngineDepth.HasValue)
            s.EngineDepth = Math.Clamp(s.EngineDepth.Value, 1, 30);

        if (s.EngineMoveTimeMs.HasValue)
            s.EngineMoveTimeMs = Math.Clamp(s.EngineMoveTimeMs.Value, 50, 15000);

        if (s.EngineMultiPv.HasValue)
            s.EngineMultiPv = Math.Clamp(s.EngineMultiPv.Value, 1, 10);

        if (s.EngineThreads.HasValue)
            s.EngineThreads = Math.Clamp(s.EngineThreads.Value, 1, 64);

        return s;
    }
}
