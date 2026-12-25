namespace BrainBackend.Models;

/// <summary>
/// Validated runtime Stockfish engine tuning parameters, skill profiles, and safety bounds.
/// </summary>
public sealed record EngineOptions(
    string Preset,
    int Threads,
    int HashMb,
    int Depth,
    int MoveTimeMs,
    int MultiPv,
    string SkillProfile = EngineOptions.DefaultSkillProfile,
    bool LimitStrength = false,
    int UciElo = EngineOptions.DefaultUciElo,
    int SkillLevel = EngineOptions.DefaultSkillLevel)
{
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

    public static readonly int[] RecommendedHashMbValues = [16, 32, 64, 128, 256, 512, 1024, 2048];

    public static EngineOptions Default { get; } = new(
        Preset: DefaultPreset,
        Threads: DefaultThreads,
        HashMb: DefaultHashMb,
        Depth: DefaultDepth,
        MoveTimeMs: DefaultMoveTimeMs,
        MultiPv: DefaultMultiPv,
        SkillProfile: DefaultSkillProfile,
        LimitStrength: false,
        UciElo: DefaultUciElo,
        SkillLevel: DefaultSkillLevel);

    public static string NormalizePreset(string? preset)
    {
        var value = preset?.Trim().ToLowerInvariant();
        return value switch
        {
            PresetBullet => PresetBullet,
            PresetFast => PresetFast,
            PresetBalanced => PresetBalanced,
            PresetDeep => PresetDeep,
            PresetCustom => PresetCustom,
            _ => DefaultPreset
        };
    }

    public static string NormalizeSkillProfile(string? profile)
    {
        var value = profile?.Trim().ToLowerInvariant();
        return value switch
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

    public static (string SkillProfile, bool LimitStrength, int UciElo, int SkillLevel) ResolveSkillSettings(
        string? skillProfile,
        bool? limitStrength = null,
        int? uciElo = null,
        int? skillLevel = null)
    {
        var normalized = NormalizeSkillProfile(skillProfile);
        return normalized switch
        {
            SkillProfileBeginner => (SkillProfileBeginner, true, BeginnerUciElo, MaxSkillLevel),
            SkillProfileClub => (SkillProfileClub, true, ClubUciElo, MaxSkillLevel),
            SkillProfileMaster => (SkillProfileMaster, true, MasterUciElo, MaxSkillLevel),
            SkillProfileGm => (SkillProfileGm, true, GmUciElo, MaxSkillLevel),
            SkillProfileCustom => (
                SkillProfileCustom,
                limitStrength ?? false,
                Math.Clamp(uciElo ?? DefaultUciElo, MinUciElo, MaxUciElo),
                Math.Clamp(skillLevel ?? DefaultSkillLevel, MinSkillLevel, MaxSkillLevel)),
            _ => (SkillProfileMax, false, MaxUciElo, MaxSkillLevel)
        };
    }

    public static EngineOptions ForPreset(
        string? preset,
        int? threads = null,
        int? hashMb = null,
        int? multiPv = null)
    {
        var normalized = NormalizePreset(preset);
        var (depth, moveTimeMs, defaultMultiPv) = normalized switch
        {
            PresetBullet => (BulletDepth, BulletMoveTimeMs, BulletMultiPv),
            PresetFast => (FastDepth, FastMoveTimeMs, DefaultMultiPv),
            PresetDeep => (DeepDepth, DeepMoveTimeMs, DefaultMultiPv),
            _ => (DefaultDepth, DefaultMoveTimeMs, DefaultMultiPv)
        };

        return new EngineOptions(
            Preset: normalized,
            Threads: threads ?? DefaultThreads,
            HashMb: hashMb ?? DefaultHashMb,
            Depth: depth,
            MoveTimeMs: moveTimeMs,
            MultiPv: multiPv ?? defaultMultiPv).Clamp();
    }

    public EngineOptions Clamp()
    {
        var resolvedSkill = ResolveSkillSettings(SkillProfile, LimitStrength, UciElo, SkillLevel);
        return new(
            Preset: NormalizePreset(Preset),
            Threads: Math.Clamp(Threads, MinThreads, MaxThreads),
            HashMb: Math.Clamp(HashMb, MinHashMb, MaxHashMb),
            Depth: Math.Clamp(Depth, MinDepth, MaxDepth),
            MoveTimeMs: Math.Clamp(MoveTimeMs, MinMoveTimeMs, MaxMoveTimeMs),
            MultiPv: Math.Clamp(MultiPv, MinMultiPv, MaxMultiPv),
            SkillProfile: resolvedSkill.SkillProfile,
            LimitStrength: resolvedSkill.LimitStrength,
            UciElo: resolvedSkill.UciElo,
            SkillLevel: resolvedSkill.SkillLevel);
    }

    public static int ClampThreadsForHardware(int threads, int? logicalCoresOverride = null)
    {
        var maxCores = Math.Max(1, logicalCoresOverride ?? Environment.ProcessorCount);
        return Math.Clamp(threads, MinThreads, Math.Min(MaxThreads, maxCores));
    }

    public int ComputeEffectiveTimeoutMs(int configuredTimeoutMs) =>
        Math.Max(configuredTimeoutMs, MoveTimeMs + 3000);

    public static EngineOptions FromSettings(KazakSettings? settings, EngineOptions? fallback = null)
    {
        var baseOpts = (fallback ?? Default).Clamp();
        if (settings == null)
            return baseOpts;

        var resolvedSkill = ResolveSkillSettings(
            string.IsNullOrWhiteSpace(settings.EngineSkillProfile) ? baseOpts.SkillProfile : settings.EngineSkillProfile,
            settings.EngineLimitStrength ?? baseOpts.LimitStrength,
            settings.EngineUciElo ?? baseOpts.UciElo,
            settings.EngineSkillLevel ?? baseOpts.SkillLevel);

        if (settings.BulletMode)
        {
            return new EngineOptions(
                Preset: PresetBullet,
                Threads: settings.EngineThreads ?? baseOpts.Threads,
                HashMb: settings.EngineHashMb ?? baseOpts.HashMb,
                Depth: BulletDepth,
                MoveTimeMs: BulletMoveTimeMs,
                MultiPv: BulletMultiPv,
                SkillProfile: resolvedSkill.SkillProfile,
                LimitStrength: resolvedSkill.LimitStrength,
                UciElo: resolvedSkill.UciElo,
                SkillLevel: resolvedSkill.SkillLevel).Clamp();
        }

        var hasPreset = !string.IsNullOrWhiteSpace(settings.EnginePreset);
        var preset = hasPreset ? NormalizePreset(settings.EnginePreset) : baseOpts.Preset;

        int depth;
        int moveTimeMs;
        int multiPv;
        if (hasPreset && preset is PresetBullet or PresetFast or PresetBalanced or PresetDeep)
        {
            var presetDefaults = ForPreset(preset);
            depth = settings.EngineDepth ?? presetDefaults.Depth;
            moveTimeMs = settings.EngineMoveTimeMs ?? presetDefaults.MoveTimeMs;
            multiPv = settings.EngineMultiPv ?? presetDefaults.MultiPv;
        }
        else
        {
            depth = settings.EngineDepth ?? baseOpts.Depth;
            moveTimeMs = settings.EngineMoveTimeMs ?? baseOpts.MoveTimeMs;
            multiPv = settings.EngineMultiPv ?? baseOpts.MultiPv;
        }

        return new EngineOptions(
            Preset: preset,
            Threads: settings.EngineThreads ?? baseOpts.Threads,
            HashMb: settings.EngineHashMb ?? baseOpts.HashMb,
            Depth: depth,
            MoveTimeMs: moveTimeMs,
            MultiPv: multiPv,
            SkillProfile: resolvedSkill.SkillProfile,
            LimitStrength: resolvedSkill.LimitStrength,
            UciElo: resolvedSkill.UciElo,
            SkillLevel: resolvedSkill.SkillLevel).Clamp();
    }
}
