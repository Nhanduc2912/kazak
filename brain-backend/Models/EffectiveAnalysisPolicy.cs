namespace BrainBackend.Models;

/// <summary>
/// Interaction mode of the virtual analysis/review board.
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
    public EngineOptions ToEngineOptions() => new(
        Preset: EffectivePreset,
        Threads: EffectiveThreads,
        HashMb: EffectiveHashMb,
        Depth: EffectiveDepth,
        MoveTimeMs: EffectiveMoveTimeMs,
        MultiPv: EffectiveMultiPv,
        SkillProfile: EffectiveSkillProfile,
        LimitStrength: EffectiveLimitStrength,
        UciElo: EffectiveUciElo,
        SkillLevel: EffectiveSkillLevel);
}

/// <summary>
/// Pure, deterministic, non-destructive effective policy resolved from stored <see cref="KazakSettings"/>
/// and the active <see cref="BoardInteractionMode"/>. Never mutates caller preferences.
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
        EngineOptions? engineFallback = null)
    {
        var normalized = KazakSettings.Normalize(settings);
        var resolvedEngine = EngineOptions.FromSettings(normalized, engineFallback);

        var bulletOn = normalized.BulletMode;
        var arrowsOn = bulletOn || normalized.ShowArrows;
        var retryMistake = boardMode == BoardInteractionMode.ReviewRetryMistake;
        var skillProfileLocked = !string.Equals(
            resolvedEngine.SkillProfile,
            EngineOptions.SkillProfileCustom,
            StringComparison.Ordinal);

        var effectiveBrilliant = !bulletOn && normalized.BrilliantMode;
        var effectiveBestMoveOnly = arrowsOn && (bulletOn || normalized.BestMoveOnly);
        var effectiveShowThreatArrow = arrowsOn && !bulletOn && normalized.ShowThreatArrow;

        var effectiveBoardShowBestArrow = !retryMistake && arrowsOn;
        var effectiveBoardShowTopPv = !retryMistake && arrowsOn && !effectiveBestMoveOnly;
        var effectiveBoardShowThreatArrow = !retryMistake && effectiveShowThreatArrow;

        var effectiveEngine = new EffectiveEngineOptions(
            EffectivePreset: resolvedEngine.Preset,
            EffectiveThreads: resolvedEngine.Threads,
            EffectiveHashMb: resolvedEngine.HashMb,
            EffectiveDepth: resolvedEngine.Depth,
            EffectiveMoveTimeMs: resolvedEngine.MoveTimeMs,
            EffectiveMultiPv: resolvedEngine.MultiPv,
            EffectiveSkillProfile: resolvedEngine.SkillProfile,
            EffectiveLimitStrength: resolvedEngine.LimitStrength,
            EffectiveUciElo: resolvedEngine.UciElo,
            EffectiveSkillLevel: resolvedEngine.SkillLevel);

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
