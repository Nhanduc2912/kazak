namespace Kazak.Desktop.Models;

/// <summary>
/// Interaction mode of the virtual analysis/review board.
/// Aligned 1:1 with BrainBackend.Models.BoardInteractionMode.
/// </summary>
public enum BoardInteractionMode
{
    Live = 0,
    ReviewNormal = 1,
    ReviewRetryMistake = 2,
    ReviewWhatIfSandbox = 3
}

/// <summary>
/// Canonical localization/diagnostic keys explaining why a child control is temporarily suspended.
/// Aligned 1:1 with BrainBackend.Models.PolicySuspensionReasons.
/// </summary>
public static class PolicySuspensionReasons
{
    public const string BulletMode = "policy.suspended.bullet_mode";
    public const string ArrowsOff = "policy.suspended.arrows_off";
    public const string RetryMistake = "policy.suspended.retry_mistake";
    public const string SkillProfileLocked = "policy.suspended.skill_profile";
}

/// <summary>
/// Interactivity and non-destructive suspension metadata for an individual UI child control.
/// </summary>
public sealed record ControlInteractivityState(
    bool IsInteractive,
    bool IsSuspended,
    bool IsSuspendedByBullet,
    bool IsSuspendedByArrowsOff,
    bool IsSuspendedByRetryMistake,
    bool IsSuspendedBySkillProfile,
    string? SuspensionReasonKey)
{
    public static ControlInteractivityState Create(
        bool byBullet = false,
        bool byArrowsOff = false,
        bool byRetryMistake = false,
        bool bySkillProfile = false)
    {
        var isSuspended = byBullet || byArrowsOff || byRetryMistake || bySkillProfile;
        var reasonKey = byRetryMistake
            ? PolicySuspensionReasons.RetryMistake
            : byBullet
                ? PolicySuspensionReasons.BulletMode
                : byArrowsOff
                    ? PolicySuspensionReasons.ArrowsOff
                    : bySkillProfile
                        ? PolicySuspensionReasons.SkillProfileLocked
                        : null;

        return new ControlInteractivityState(
            IsInteractive: !isSuspended,
            IsSuspended: isSuspended,
            IsSuspendedByBullet: byBullet,
            IsSuspendedByArrowsOff: byArrowsOff,
            IsSuspendedByRetryMistake: byRetryMistake,
            IsSuspendedBySkillProfile: bySkillProfile,
            SuspensionReasonKey: reasonKey);
    }
}

/// <summary>
/// Resolved effective Stockfish engine options derived non-destructively from user settings.
/// Aligned 1:1 with BrainBackend.Models.EffectiveEngineOptions.
/// </summary>
public sealed record EffectiveEngineOptions(
    string EffectivePreset,
    int EffectiveThreads,
    int EffectiveHashMb,
    int EffectiveDepth,
    int EffectiveMoveTimeMs,
    int EffectiveMultiPv,
    string EffectiveSkillProfile,
    bool EffectiveLimitStrength,
    int EffectiveUciElo,
    int EffectiveSkillLevel)
{
    public static EffectiveEngineOptions Default { get; } = new(
        EffectivePreset: KazakSettings.DefaultPreset,
        EffectiveThreads: KazakSettings.DefaultThreads,
        EffectiveHashMb: KazakSettings.DefaultHashMb,
        EffectiveDepth: KazakSettings.DefaultDepth,
        EffectiveMoveTimeMs: KazakSettings.DefaultMoveTimeMs,
        EffectiveMultiPv: KazakSettings.DefaultMultiPv,
        EffectiveSkillProfile: KazakSettings.DefaultSkillProfile,
        EffectiveLimitStrength: false,
        EffectiveUciElo: KazakSettings.DefaultUciElo,
        EffectiveSkillLevel: KazakSettings.DefaultSkillLevel);

    public static (string SkillProfile, bool LimitStrength, int UciElo, int SkillLevel) ResolveSkillSettings(
        string? skillProfile,
        bool? limitStrength = null,
        int? uciElo = null,
        int? skillLevel = null)
    {
        var normalized = KazakSettings.NormalizeSkillProfileOrDefault(skillProfile);
        return normalized switch
        {
            KazakSettings.SkillProfileBeginner => (KazakSettings.SkillProfileBeginner, true, KazakSettings.BeginnerUciElo, KazakSettings.MaxSkillLevel),
            KazakSettings.SkillProfileClub => (KazakSettings.SkillProfileClub, true, KazakSettings.ClubUciElo, KazakSettings.MaxSkillLevel),
            KazakSettings.SkillProfileMaster => (KazakSettings.SkillProfileMaster, true, KazakSettings.MasterUciElo, KazakSettings.MaxSkillLevel),
            KazakSettings.SkillProfileGm => (KazakSettings.SkillProfileGm, true, KazakSettings.GmUciElo, KazakSettings.MaxSkillLevel),
            KazakSettings.SkillProfileCustom => (
                KazakSettings.SkillProfileCustom,
                limitStrength ?? false,
                Math.Clamp(uciElo ?? KazakSettings.DefaultUciElo, KazakSettings.MinUciElo, KazakSettings.MaxUciElo),
                Math.Clamp(skillLevel ?? KazakSettings.DefaultSkillLevel, KazakSettings.MinSkillLevel, KazakSettings.MaxSkillLevel)),
            _ => (KazakSettings.SkillProfileMax, false, KazakSettings.MaxUciElo, KazakSettings.MaxSkillLevel)
        };
    }

    public static EffectiveEngineOptions FromSettings(KazakSettings? settings, EffectiveEngineOptions? fallback = null)
    {
        var baseOpts = fallback ?? Default;
        if (settings == null)
            return baseOpts;

        var normalized = KazakSettings.Normalize(settings);
        var resolvedSkill = ResolveSkillSettings(
            string.IsNullOrWhiteSpace(normalized.EngineSkillProfile) ? baseOpts.EffectiveSkillProfile : normalized.EngineSkillProfile,
            normalized.EngineLimitStrength ?? baseOpts.EffectiveLimitStrength,
            normalized.EngineUciElo ?? baseOpts.EffectiveUciElo,
            normalized.EngineSkillLevel ?? baseOpts.EffectiveSkillLevel);

        if (normalized.BulletMode)
        {
            return new EffectiveEngineOptions(
                EffectivePreset: KazakSettings.PresetBullet,
                EffectiveThreads: Math.Clamp(normalized.EngineThreads ?? baseOpts.EffectiveThreads, KazakSettings.MinThreads, KazakSettings.MaxThreads),
                EffectiveHashMb: Math.Clamp(normalized.EngineHashMb ?? baseOpts.EffectiveHashMb, KazakSettings.MinHashMb, KazakSettings.MaxHashMb),
                EffectiveDepth: KazakSettings.BulletDepth,
                EffectiveMoveTimeMs: KazakSettings.BulletMoveTimeMs,
                EffectiveMultiPv: KazakSettings.BulletMultiPv,
                EffectiveSkillProfile: resolvedSkill.SkillProfile,
                EffectiveLimitStrength: resolvedSkill.LimitStrength,
                EffectiveUciElo: resolvedSkill.UciElo,
                EffectiveSkillLevel: resolvedSkill.SkillLevel);
        }

        var hasPreset = !string.IsNullOrWhiteSpace(normalized.EnginePreset);
        var preset = hasPreset ? normalized.EnginePreset! : baseOpts.EffectivePreset;

        int depth;
        int moveTimeMs;
        int multiPv;
        if (hasPreset && preset is KazakSettings.PresetBullet or KazakSettings.PresetFast or KazakSettings.PresetBalanced or KazakSettings.PresetDeep)
        {
            var (presetDepth, presetMoveTime, presetMultiPv) = preset switch
            {
                KazakSettings.PresetBullet => (KazakSettings.BulletDepth, KazakSettings.BulletMoveTimeMs, KazakSettings.BulletMultiPv),
                KazakSettings.PresetFast => (KazakSettings.FastDepth, KazakSettings.FastMoveTimeMs, KazakSettings.DefaultMultiPv),
                KazakSettings.PresetDeep => (KazakSettings.DeepDepth, KazakSettings.DeepMoveTimeMs, KazakSettings.DefaultMultiPv),
                _ => (KazakSettings.DefaultDepth, KazakSettings.DefaultMoveTimeMs, KazakSettings.DefaultMultiPv)
            };
            depth = normalized.EngineDepth ?? presetDepth;
            moveTimeMs = normalized.EngineMoveTimeMs ?? presetMoveTime;
            multiPv = normalized.EngineMultiPv ?? presetMultiPv;
        }
        else
        {
            depth = normalized.EngineDepth ?? baseOpts.EffectiveDepth;
            moveTimeMs = normalized.EngineMoveTimeMs ?? baseOpts.EffectiveMoveTimeMs;
            multiPv = normalized.EngineMultiPv ?? baseOpts.EffectiveMultiPv;
        }

        return new EffectiveEngineOptions(
            EffectivePreset: preset,
            EffectiveThreads: Math.Clamp(normalized.EngineThreads ?? baseOpts.EffectiveThreads, KazakSettings.MinThreads, KazakSettings.MaxThreads),
            EffectiveHashMb: Math.Clamp(normalized.EngineHashMb ?? baseOpts.EffectiveHashMb, KazakSettings.MinHashMb, KazakSettings.MaxHashMb),
            EffectiveDepth: Math.Clamp(depth, KazakSettings.MinDepth, KazakSettings.MaxDepth),
            EffectiveMoveTimeMs: Math.Clamp(moveTimeMs, KazakSettings.MinMoveTimeMs, KazakSettings.MaxMoveTimeMs),
            EffectiveMultiPv: Math.Clamp(multiPv, KazakSettings.MinMultiPv, KazakSettings.MaxMultiPv),
            EffectiveSkillProfile: resolvedSkill.SkillProfile,
            EffectiveLimitStrength: resolvedSkill.LimitStrength,
            EffectiveUciElo: resolvedSkill.UciElo,
            EffectiveSkillLevel: resolvedSkill.SkillLevel);
    }
}

/// <summary>
/// Pure, deterministic, non-destructive effective policy resolved from stored <see cref="KazakSettings"/>
/// and the active <see cref="BoardInteractionMode"/>. Never mutates caller preferences.
/// Aligned 1:1 with BrainBackend.Models.EffectiveAnalysisPolicy.
/// </summary>
public sealed record EffectiveAnalysisPolicy(
    BoardInteractionMode BoardMode,
    bool EffectiveBulletMode,
    bool EffectiveBrilliantMode,
    bool EffectiveShowArrows,
    bool EffectiveBestMoveOnly,
    bool EffectiveShowThreatArrow,
    string EffectiveArrowTheme,
    double EffectiveArrowOpacity,
    int EffectiveBackendPort,
    bool EffectiveBoardShowBestArrow,
    bool EffectiveBoardShowTopPv,
    bool EffectiveBoardShowThreatArrow,
    EffectiveEngineOptions EffectiveEngineOptions,
    bool IsSuspendedByBullet,
    bool IsSuspendedByArrowsOff,
    bool IsSuspendedByRetryMistake,
    bool IsSuspendedBySkillProfile,
    string? BulletSuspensionReasonKey,
    string? ArrowsOffSuspensionReasonKey,
    string? RetryMistakeSuspensionReasonKey,
    string? SkillProfileSuspensionReasonKey,
    ControlInteractivityState BrilliantModeControl,
    ControlInteractivityState BestMoveOnlyControl,
    ControlInteractivityState ShowThreatArrowControl,
    ControlInteractivityState ArrowThemeControl,
    ControlInteractivityState ArrowOpacityControl,
    ControlInteractivityState EnginePresetControl,
    ControlInteractivityState EngineDepthControl,
    ControlInteractivityState EngineMoveTimeControl,
    ControlInteractivityState EngineMultiPvControl,
    ControlInteractivityState EngineLimitStrengthControl,
    ControlInteractivityState EngineUciEloControl,
    ControlInteractivityState EngineSkillLevelControl,
    ControlInteractivityState BoardBestArrowControl,
    ControlInteractivityState BoardTopPvControl,
    ControlInteractivityState BoardThreatArrowControl)
{
    public IReadOnlyDictionary<string, ControlInteractivityState> GetAllControls() =>
        new Dictionary<string, ControlInteractivityState>(StringComparer.Ordinal)
        {
            [nameof(BrilliantModeControl)] = BrilliantModeControl,
            [nameof(BestMoveOnlyControl)] = BestMoveOnlyControl,
            [nameof(ShowThreatArrowControl)] = ShowThreatArrowControl,
            [nameof(ArrowThemeControl)] = ArrowThemeControl,
            [nameof(ArrowOpacityControl)] = ArrowOpacityControl,
            [nameof(EnginePresetControl)] = EnginePresetControl,
            [nameof(EngineDepthControl)] = EngineDepthControl,
            [nameof(EngineMoveTimeControl)] = EngineMoveTimeControl,
            [nameof(EngineMultiPvControl)] = EngineMultiPvControl,
            [nameof(EngineLimitStrengthControl)] = EngineLimitStrengthControl,
            [nameof(EngineUciEloControl)] = EngineUciEloControl,
            [nameof(EngineSkillLevelControl)] = EngineSkillLevelControl,
            [nameof(BoardBestArrowControl)] = BoardBestArrowControl,
            [nameof(BoardTopPvControl)] = BoardTopPvControl,
            [nameof(BoardThreatArrowControl)] = BoardThreatArrowControl
        };

    public static EffectiveAnalysisPolicy Resolve(
        KazakSettings? settings,
        BoardInteractionMode boardMode = BoardInteractionMode.Live,
        EffectiveEngineOptions? engineFallback = null)
    {
        var normalized = KazakSettings.Normalize(settings);
        var effectiveEngine = EffectiveEngineOptions.FromSettings(normalized, engineFallback);

        var bulletOn = normalized.BulletMode;
        var arrowsOn = bulletOn || normalized.ShowArrows;
        var retryMistake = boardMode == BoardInteractionMode.ReviewRetryMistake;
        var skillProfileLocked = !string.Equals(
            effectiveEngine.EffectiveSkillProfile,
            KazakSettings.SkillProfileCustom,
            StringComparison.Ordinal);

        var effectiveBrilliant = !bulletOn && normalized.BrilliantMode;
        var effectiveBestMoveOnly = arrowsOn && (bulletOn || normalized.BestMoveOnly);
        var effectiveShowThreatArrow = arrowsOn && !bulletOn && normalized.ShowThreatArrow;

        var effectiveBoardShowBestArrow = !retryMistake && arrowsOn;
        var effectiveBoardShowTopPv = !retryMistake && arrowsOn && !effectiveBestMoveOnly;
        var effectiveBoardShowThreatArrow = !retryMistake && effectiveShowThreatArrow;

        return new EffectiveAnalysisPolicy(
            BoardMode: boardMode,
            EffectiveBulletMode: bulletOn,
            EffectiveBrilliantMode: effectiveBrilliant,
            EffectiveShowArrows: arrowsOn,
            EffectiveBestMoveOnly: effectiveBestMoveOnly,
            EffectiveShowThreatArrow: effectiveShowThreatArrow,
            EffectiveArrowTheme: normalized.ArrowTheme,
            EffectiveArrowOpacity: normalized.ArrowOpacity,
            EffectiveBackendPort: normalized.BackendPort,
            EffectiveBoardShowBestArrow: effectiveBoardShowBestArrow,
            EffectiveBoardShowTopPv: effectiveBoardShowTopPv,
            EffectiveBoardShowThreatArrow: effectiveBoardShowThreatArrow,
            EffectiveEngineOptions: effectiveEngine,
            IsSuspendedByBullet: bulletOn,
            IsSuspendedByArrowsOff: !arrowsOn,
            IsSuspendedByRetryMistake: retryMistake,
            IsSuspendedBySkillProfile: skillProfileLocked,
            BulletSuspensionReasonKey: bulletOn ? PolicySuspensionReasons.BulletMode : null,
            ArrowsOffSuspensionReasonKey: !arrowsOn ? PolicySuspensionReasons.ArrowsOff : null,
            RetryMistakeSuspensionReasonKey: retryMistake ? PolicySuspensionReasons.RetryMistake : null,
            SkillProfileSuspensionReasonKey: skillProfileLocked ? PolicySuspensionReasons.SkillProfileLocked : null,
            BrilliantModeControl: ControlInteractivityState.Create(byBullet: bulletOn),
            BestMoveOnlyControl: ControlInteractivityState.Create(byBullet: bulletOn, byArrowsOff: !arrowsOn),
            ShowThreatArrowControl: ControlInteractivityState.Create(byBullet: bulletOn, byArrowsOff: !arrowsOn),
            ArrowThemeControl: ControlInteractivityState.Create(byArrowsOff: !arrowsOn),
            ArrowOpacityControl: ControlInteractivityState.Create(byArrowsOff: !arrowsOn),
            EnginePresetControl: ControlInteractivityState.Create(byBullet: bulletOn),
            EngineDepthControl: ControlInteractivityState.Create(byBullet: bulletOn),
            EngineMoveTimeControl: ControlInteractivityState.Create(byBullet: bulletOn),
            EngineMultiPvControl: ControlInteractivityState.Create(byBullet: bulletOn),
            EngineLimitStrengthControl: ControlInteractivityState.Create(bySkillProfile: skillProfileLocked),
            EngineUciEloControl: ControlInteractivityState.Create(bySkillProfile: skillProfileLocked),
            EngineSkillLevelControl: ControlInteractivityState.Create(bySkillProfile: skillProfileLocked),
            BoardBestArrowControl: ControlInteractivityState.Create(byArrowsOff: !arrowsOn, byRetryMistake: retryMistake),
            BoardTopPvControl: ControlInteractivityState.Create(byBullet: bulletOn, byArrowsOff: !arrowsOn, byRetryMistake: retryMistake),
            BoardThreatArrowControl: ControlInteractivityState.Create(byBullet: bulletOn, byArrowsOff: !arrowsOn, byRetryMistake: retryMistake));
    }
}
