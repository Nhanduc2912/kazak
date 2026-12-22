namespace BrainBackend.Models;

/// <summary>
/// Validated runtime Stockfish engine tuning parameters and safety bounds.
/// </summary>
public sealed record EngineOptions(
    string Preset,
    int Threads,
    int HashMb,
    int Depth,
    int MoveTimeMs,
    int MultiPv)
{
    public const string PresetFast = "fast";
    public const string PresetBalanced = "balanced";
    public const string PresetDeep = "deep";
    public const string PresetCustom = "custom";
    public const string DefaultPreset = PresetBalanced;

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
        MultiPv: DefaultMultiPv);

    public static string NormalizePreset(string? preset)
    {
        var value = preset?.Trim().ToLowerInvariant();
        return value switch
        {
            PresetFast => PresetFast,
            PresetBalanced => PresetBalanced,
            PresetDeep => PresetDeep,
            PresetCustom => PresetCustom,
            _ => DefaultPreset
        };
    }

    public static EngineOptions ForPreset(
        string? preset,
        int? threads = null,
        int? hashMb = null,
        int? multiPv = null)
    {
        var normalized = NormalizePreset(preset);
        var (depth, moveTimeMs) = normalized switch
        {
            PresetFast => (FastDepth, FastMoveTimeMs),
            PresetDeep => (DeepDepth, DeepMoveTimeMs),
            _ => (DefaultDepth, DefaultMoveTimeMs)
        };

        return new EngineOptions(
            Preset: normalized,
            Threads: threads ?? DefaultThreads,
            HashMb: hashMb ?? DefaultHashMb,
            Depth: depth,
            MoveTimeMs: moveTimeMs,
            MultiPv: multiPv ?? DefaultMultiPv).Clamp();
    }

    public EngineOptions Clamp() => new(
        Preset: NormalizePreset(Preset),
        Threads: Math.Clamp(Threads, MinThreads, MaxThreads),
        HashMb: Math.Clamp(HashMb, MinHashMb, MaxHashMb),
        Depth: Math.Clamp(Depth, MinDepth, MaxDepth),
        MoveTimeMs: Math.Clamp(MoveTimeMs, MinMoveTimeMs, MaxMoveTimeMs),
        MultiPv: Math.Clamp(MultiPv, MinMultiPv, MaxMultiPv));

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

        var hasPreset = !string.IsNullOrWhiteSpace(settings.EnginePreset);
        var preset = hasPreset ? NormalizePreset(settings.EnginePreset) : baseOpts.Preset;

        int depth;
        int moveTimeMs;
        if (hasPreset && preset is PresetFast or PresetBalanced or PresetDeep)
        {
            var presetDefaults = ForPreset(preset);
            depth = settings.EngineDepth ?? presetDefaults.Depth;
            moveTimeMs = settings.EngineMoveTimeMs ?? presetDefaults.MoveTimeMs;
        }
        else
        {
            depth = settings.EngineDepth ?? baseOpts.Depth;
            moveTimeMs = settings.EngineMoveTimeMs ?? baseOpts.MoveTimeMs;
        }

        return new EngineOptions(
            Preset: preset,
            Threads: settings.EngineThreads ?? baseOpts.Threads,
            HashMb: settings.EngineHashMb ?? baseOpts.HashMb,
            Depth: depth,
            MoveTimeMs: moveTimeMs,
            MultiPv: settings.EngineMultiPv ?? baseOpts.MultiPv).Clamp();
    }
}
