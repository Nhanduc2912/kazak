using System.Text.Json.Serialization;

namespace Kazak.Desktop.Models;

/// <summary>
/// Settings contract shared 1:1 with brain-backend (/api/settings).
/// </summary>
public sealed class KazakSettings
{
    public const string DefaultLanguage = "vi";
    public const string DefaultTheme = "dark";

    public const string PresetBullet = "bullet";
    public const string PresetFast = "fast";
    public const string PresetBalanced = "balanced";
    public const string PresetDeep = "deep";
    public const string PresetCustom = "custom";
    public const string DefaultPreset = PresetBalanced;

    public const string SkillProfileBeginner = "beginner";
    public const string SkillProfileClub = "club";
    public const string SkillProfileMaster = "master";
    public const string SkillProfileGm = "gm";
    public const string SkillProfileMax = "max";
    public const string SkillProfileCustom = "custom";
    public const string DefaultSkillProfile = SkillProfileMax;

    public const int MinUciElo = 1320;
    public const int MaxUciElo = 3190;
    public const int DefaultUciElo = MaxUciElo;
    public const int BeginnerUciElo = 1350;
    public const int ClubUciElo = 1800;
    public const int MasterUciElo = 2200;
    public const int GmUciElo = 2600;

    public const int MinSkillLevel = 0;
    public const int MaxSkillLevel = 20;
    public const int DefaultSkillLevel = MaxSkillLevel;

    public const int MinDepth = 1;
    public const int MaxDepth = 30;
    public const int DefaultDepth = 12;

    public const int MinMoveTimeMs = 50;
    public const int MaxMoveTimeMs = 15000;
    public const int DefaultMoveTimeMs = 600;

    public const int MinMultiPv = 1;
    public const int MaxMultiPv = 10;
    public const int DefaultMultiPv = 3;

    public const int MinThreads = 1;
    public const int MaxThreads = 64;
    public const int DefaultThreads = 4;

    public const int MinHashMb = 16;
    public const int MaxHashMb = 2048;
    public const int DefaultHashMb = 256;

    public const int BulletDepth = 9;
    public const int BulletMoveTimeMs = 80;
    public const int BulletMultiPv = 1;
    public const int FastDepth = 10;
    public const int FastMoveTimeMs = 300;
    public const int DeepDepth = 18;
    public const int DeepMoveTimeMs = 2000;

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

    // v2.0.0 analysis & visual overlay preferences aligned 1:1 with brain-backend.
    public bool BulletMode { get; set; } = false;
    public bool ShowThreatArrow { get; set; } = false;
    public string ArrowTheme { get; set; } = DefaultArrowTheme;
    public double ArrowOpacity { get; set; } = DefaultArrowOpacity;
    public int BackendPort { get; set; } = DefaultBackendPort;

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
        Language = NormalizeLanguage(Language),
        Theme = NormalizeTheme(Theme),
        BulletMode = BulletMode,
        ShowThreatArrow = ShowThreatArrow,
        ArrowTheme = NormalizeArrowTheme(ArrowTheme),
        ArrowOpacity = NormalizeArrowOpacity(ArrowOpacity),
        BackendPort = NormalizeBackendPort(BackendPort),
        EnginePreset = NormalizeEnginePreset(EnginePreset),
        EngineThreads = EngineThreads.HasValue ? Math.Clamp(EngineThreads.Value, MinThreads, MaxThreads) : null,
        EngineHashMb = EngineHashMb.HasValue ? Math.Clamp(EngineHashMb.Value, MinHashMb, MaxHashMb) : null,
        EngineDepth = EngineDepth.HasValue ? Math.Clamp(EngineDepth.Value, MinDepth, MaxDepth) : null,
        EngineMoveTimeMs = EngineMoveTimeMs.HasValue ? Math.Clamp(EngineMoveTimeMs.Value, MinMoveTimeMs, MaxMoveTimeMs) : null,
        EngineMultiPv = EngineMultiPv.HasValue ? Math.Clamp(EngineMultiPv.Value, MinMultiPv, MaxMultiPv) : null,
        EngineSkillProfile = NormalizeEngineSkillProfile(EngineSkillProfile),
        EngineLimitStrength = EngineLimitStrength,
        EngineUciElo = EngineUciElo.HasValue ? Math.Clamp(EngineUciElo.Value, MinUciElo, MaxUciElo) : null,
        EngineSkillLevel = EngineSkillLevel.HasValue ? Math.Clamp(EngineSkillLevel.Value, MinSkillLevel, MaxSkillLevel) : null
    };

    public static KazakSettings Normalize(KazakSettings? input) =>
        input?.Clone() ?? new KazakSettings();

    public static string? NormalizeEnginePreset(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim().ToLowerInvariant() switch
        {
            PresetBullet => PresetBullet,
            PresetFast => PresetFast,
            PresetBalanced => PresetBalanced,
            PresetDeep => PresetDeep,
            PresetCustom => PresetCustom,
            _ => DefaultPreset
        };
    }

    public static string? NormalizeEngineSkillProfile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return NormalizeSkillProfileOrDefault(value);
    }

    public static string NormalizeSkillProfileOrDefault(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        return normalized switch
        {
            SkillProfileBeginner => SkillProfileBeginner,
            SkillProfileClub => SkillProfileClub,
            SkillProfileMaster => SkillProfileMaster,
            SkillProfileGm => SkillProfileGm,
            SkillProfileMax => SkillProfileMax,
            SkillProfileCustom => SkillProfileCustom,
            _ => DefaultSkillProfile
        };
    }

    public static string NormalizeArrowTheme(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        return normalized switch
        {
            ArrowThemeClassic => ArrowThemeClassic,
            ArrowThemeHighContrast => ArrowThemeHighContrast,
            ArrowThemeColorblind => ArrowThemeColorblind,
            _ => DefaultArrowTheme
        };
    }

    public static double NormalizeArrowOpacity(double value)
    {
        if (!double.IsFinite(value))
            return DefaultArrowOpacity;
        return Math.Clamp(value, MinArrowOpacity, MaxArrowOpacity);
    }

    public static int NormalizeBackendPort(int value) =>
        Math.Clamp(value, MinBackendPort, MaxBackendPort);

    public static string NormalizeLanguage(string? value)
    {
        if (string.Equals(value?.Trim(), "en", StringComparison.OrdinalIgnoreCase))
            return "en";
        return DefaultLanguage;
    }

    public static string NormalizeTheme(string? value)
    {
        if (string.Equals(value?.Trim(), "light", StringComparison.OrdinalIgnoreCase))
            return "light";
        return DefaultTheme;
    }
}
