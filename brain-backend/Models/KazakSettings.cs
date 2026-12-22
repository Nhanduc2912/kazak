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

    // Optional engine tuning fields carried in the DTO.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EnginePreset { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineDepth { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineMoveTimeMs { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineMultiPv { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineThreads { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineHashMb { get; set; }

    public KazakSettings Clone() => new()
    {
        ShowArrows = ShowArrows,
        BestMoveOnly = BestMoveOnly,
        CompactHint = CompactHint,
        BrilliantMode = BrilliantMode,
        DebugLog = DebugLog,
        Language = Language,
        Theme = Theme,
        EnginePreset = EnginePreset,
        EngineDepth = EngineDepth,
        EngineMoveTimeMs = EngineMoveTimeMs,
        EngineMultiPv = EngineMultiPv,
        EngineThreads = EngineThreads,
        EngineHashMb = EngineHashMb
    };

    public static KazakSettings Normalize(KazakSettings? input)
    {
        var s = input?.Clone() ?? new KazakSettings();

        var lang = s.Language?.Trim().ToLowerInvariant();
        s.Language = lang is "vi" or "en" ? lang : DefaultLanguage;

        var theme = s.Theme?.Trim().ToLowerInvariant();
        s.Theme = theme is "dark" or "light" ? theme : DefaultTheme;

        if (s.EnginePreset != null)
        {
            s.EnginePreset = string.IsNullOrWhiteSpace(s.EnginePreset)
                ? null
                : EngineOptions.NormalizePreset(s.EnginePreset);
        }

        if (s.EngineDepth.HasValue)
            s.EngineDepth = Math.Clamp(s.EngineDepth.Value, EngineOptions.MinDepth, EngineOptions.MaxDepth);

        if (s.EngineMoveTimeMs.HasValue)
            s.EngineMoveTimeMs = Math.Clamp(s.EngineMoveTimeMs.Value, EngineOptions.MinMoveTimeMs, EngineOptions.MaxMoveTimeMs);

        if (s.EngineMultiPv.HasValue)
            s.EngineMultiPv = Math.Clamp(s.EngineMultiPv.Value, EngineOptions.MinMultiPv, EngineOptions.MaxMultiPv);

        if (s.EngineThreads.HasValue)
            s.EngineThreads = Math.Clamp(s.EngineThreads.Value, EngineOptions.MinThreads, EngineOptions.MaxThreads);

        if (s.EngineHashMb.HasValue)
            s.EngineHashMb = Math.Clamp(s.EngineHashMb.Value, EngineOptions.MinHashMb, EngineOptions.MaxHashMb);

        return s;
    }
}
