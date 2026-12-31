using System.Text.Json.Serialization;

namespace BrainBackend.Models;

public class KazakSettings
{
    public const string DefaultLanguage = "vi";
    public const string DefaultTheme = "dark";

    public const string ArrowThemeClassic = "classic";
    public const string ArrowThemeHighContrast = "high-contrast";
    public const string ArrowThemeColorblind = "colorblind";
    public const string DefaultArrowTheme = ArrowThemeClassic;

    public const double MinArrowOpacity = 0.40;
    public const double MaxArrowOpacity = 1.00;
    public const double DefaultArrowOpacity = 0.85;

    public const int MinBackendPort = 1024;
    public const int MaxBackendPort = 65535;
    public const int DefaultBackendPort = 5000;

    public bool ShowArrows { get; set; } = false;
    public bool BestMoveOnly { get; set; } = false;
    public bool CompactHint { get; set; } = false;
    public bool BrilliantMode { get; set; } = false;
    public bool DebugLog { get; set; } = false;
    public string Language { get; set; } = DefaultLanguage;
    public string Theme { get; set; } = DefaultTheme;

    // v2.0.0 analysis & visual overlay preferences (strictly passive visual hints; never mutated by policy overrides).
    public bool BulletMode { get; set; } = false;
    public bool ShowThreatArrow { get; set; } = false;
    public string ArrowTheme { get; set; } = DefaultArrowTheme;
    public double ArrowOpacity { get; set; } = DefaultArrowOpacity;
    public int BackendPort { get; set; } = DefaultBackendPort;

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

    // Optional Stockfish Intelligence skill profile & strength-limiting fields.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EngineSkillProfile { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? EngineLimitStrength { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineUciElo { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EngineSkillLevel { get; set; }

    public KazakSettings Clone() => new()
    {
        ShowArrows = ShowArrows,
        BestMoveOnly = BestMoveOnly,
        CompactHint = CompactHint,
        BrilliantMode = BrilliantMode,
        DebugLog = DebugLog,
        Language = Language,
        Theme = Theme,
        BulletMode = BulletMode,
        ShowThreatArrow = ShowThreatArrow,
        ArrowTheme = ArrowTheme,
        ArrowOpacity = ArrowOpacity,
        BackendPort = BackendPort,
        EnginePreset = EnginePreset,
        EngineDepth = EngineDepth,
        EngineMoveTimeMs = EngineMoveTimeMs,
        EngineMultiPv = EngineMultiPv,
        EngineThreads = EngineThreads,
        EngineHashMb = EngineHashMb,
        EngineSkillProfile = EngineSkillProfile,
        EngineLimitStrength = EngineLimitStrength,
        EngineUciElo = EngineUciElo,
        EngineSkillLevel = EngineSkillLevel
    };

    public static string NormalizeArrowTheme(string? theme)
    {
        var value = theme?.Trim().ToLowerInvariant();
        return value switch
        {
            ArrowThemeClassic => ArrowThemeClassic,
            ArrowThemeHighContrast => ArrowThemeHighContrast,
            ArrowThemeColorblind => ArrowThemeColorblind,
            _ => DefaultArrowTheme
        };
    }

    public static double NormalizeArrowOpacity(double opacity)
    {
        if (!double.IsFinite(opacity))
            return DefaultArrowOpacity;
        return Math.Clamp(opacity, MinArrowOpacity, MaxArrowOpacity);
    }

    public static int NormalizeBackendPort(int port) =>
        Math.Clamp(port, MinBackendPort, MaxBackendPort);

    public static KazakSettings Normalize(KazakSettings? input)
    {
        var s = input?.Clone() ?? new KazakSettings();

        var lang = s.Language?.Trim().ToLowerInvariant();
        s.Language = lang is "vi" or "en" ? lang : DefaultLanguage;

        var theme = s.Theme?.Trim().ToLowerInvariant();
        s.Theme = theme is "dark" or "light" ? theme : DefaultTheme;

        s.ArrowTheme = NormalizeArrowTheme(s.ArrowTheme);
        s.ArrowOpacity = NormalizeArrowOpacity(s.ArrowOpacity);
        s.BackendPort = NormalizeBackendPort(s.BackendPort);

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

        if (s.EngineSkillProfile != null)
        {
            s.EngineSkillProfile = string.IsNullOrWhiteSpace(s.EngineSkillProfile)
                ? null
                : EngineOptions.NormalizeSkillProfile(s.EngineSkillProfile);
        }

        if (s.EngineUciElo.HasValue)
            s.EngineUciElo = Math.Clamp(s.EngineUciElo.Value, EngineOptions.MinUciElo, EngineOptions.MaxUciElo);

        if (s.EngineSkillLevel.HasValue)
            s.EngineSkillLevel = Math.Clamp(s.EngineSkillLevel.Value, EngineOptions.MinSkillLevel, EngineOptions.MaxSkillLevel);

        return s;
    }
}
