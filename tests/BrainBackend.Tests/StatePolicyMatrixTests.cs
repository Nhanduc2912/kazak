using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BrainBackend.Models;

namespace BrainBackend.Tests;

public sealed class StatePolicyMatrixTests
{
    private static readonly JsonSerializerOptions CamelCaseJson = new(JsonSerializerDefaults.Web);

    // Populated and verified identically in Kazak.Desktop.Tests/StatePolicyMatrixTests.cs
    // so any divergence between Backend and Desktop policy resolution breaks both suites.
    private const string Expected200StepFuzzParitySha256 = "05CB5F9D3D8A286D07E7AD57F13C6B35A76BE9CCAA33B94F5115696F3307ECD8";

    [Fact]
    public void LegacyV1Json_DeserializesWithSafeV2DefaultsAndCamelCaseRoundTrip()
    {
        const string legacyJson = """
        {
          "showArrows": true,
          "bestMoveOnly": false,
          "compactHint": true,
          "brilliantMode": true,
          "debugLog": false,
          "language": "en",
          "theme": "light"
        }
        """;

        var parsed = JsonSerializer.Deserialize<KazakSettings>(legacyJson, CamelCaseJson);
        Assert.NotNull(parsed);
        var normalized = KazakSettings.Normalize(parsed);

        Assert.True(normalized.ShowArrows);
        Assert.False(normalized.BestMoveOnly);
        Assert.True(normalized.CompactHint);
        Assert.True(normalized.BrilliantMode);
        Assert.False(normalized.DebugLog);
        Assert.Equal("en", normalized.Language);
        Assert.Equal("light", normalized.Theme);

        // v2.0.0 defaults
        Assert.False(normalized.BulletMode);
        Assert.False(normalized.ShowThreatArrow);
        Assert.Equal(KazakSettings.ArrowThemeClassic, normalized.ArrowTheme);
        Assert.Equal(KazakSettings.DefaultArrowOpacity, normalized.ArrowOpacity);
        Assert.Equal(KazakSettings.DefaultBackendPort, normalized.BackendPort);
        Assert.Null(normalized.EngineSkillProfile);
        Assert.Null(normalized.EngineLimitStrength);
        Assert.Null(normalized.EngineUciElo);
        Assert.Null(normalized.EngineSkillLevel);

        // Full v2.0.0 camelCase wire serialization check
        var full = KazakSettings.Normalize(new KazakSettings
        {
            ShowArrows = true,
            BestMoveOnly = true,
            CompactHint = true,
            BrilliantMode = true,
            DebugLog = true,
            Language = "en",
            Theme = "light",
            BulletMode = true,
            ShowThreatArrow = true,
            ArrowTheme = "COLORBLIND",
            ArrowOpacity = 0.72,
            BackendPort = 5150,
            EnginePreset = "BULLET",
            EngineThreads = 6,
            EngineHashMb = 512,
            EngineDepth = 15,
            EngineMoveTimeMs = 1000,
            EngineMultiPv = 4,
            EngineSkillProfile = "GM",
            EngineLimitStrength = true,
            EngineUciElo = 2450,
            EngineSkillLevel = 17
        });

        var json = JsonSerializer.Serialize(full, CamelCaseJson);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("bulletMode").GetBoolean());
        Assert.True(root.GetProperty("showThreatArrow").GetBoolean());
        Assert.Equal("colorblind", root.GetProperty("arrowTheme").GetString());
        Assert.Equal(0.72, root.GetProperty("arrowOpacity").GetDouble(), precision: 4);
        Assert.Equal(5150, root.GetProperty("backendPort").GetInt32());
        Assert.Equal("bullet", root.GetProperty("enginePreset").GetString());
        Assert.Equal("gm", root.GetProperty("engineSkillProfile").GetString());
        Assert.True(root.GetProperty("engineLimitStrength").GetBoolean());
        Assert.Equal(2450, root.GetProperty("engineUciElo").GetInt32());
        Assert.Equal(17, root.GetProperty("engineSkillLevel").GetInt32());
    }

    [Fact]
    public void NormalizationAndClamping_EnforcesAllV2Bounds()
    {
        var low = KazakSettings.Normalize(new KazakSettings
        {
            ArrowTheme = "invalid-theme",
            ArrowOpacity = 0.05,
            BackendPort = 80,
            EnginePreset = "   ",
            EngineSkillProfile = "   ",
            EngineUciElo = 100,
            EngineSkillLevel = -10
        });

        Assert.Equal("classic", low.ArrowTheme);
        Assert.Equal(0.40, low.ArrowOpacity);
        Assert.Equal(1024, low.BackendPort);
        Assert.Null(low.EnginePreset);
        Assert.Null(low.EngineSkillProfile);
        Assert.Equal(1320, low.EngineUciElo);
        Assert.Equal(0, low.EngineSkillLevel);

        var high = KazakSettings.Normalize(new KazakSettings
        {
            ArrowTheme = " HIGH-CONTRAST ",
            ArrowOpacity = 2.5,
            BackendPort = 99999,
            EnginePreset = "BULLET",
            EngineSkillProfile = "unknown-profile",
            EngineUciElo = 4500,
            EngineSkillLevel = 99
        });

        Assert.Equal("high-contrast", high.ArrowTheme);
        Assert.Equal(1.00, high.ArrowOpacity);
        Assert.Equal(65535, high.BackendPort);
        Assert.Equal("bullet", high.EnginePreset);
        Assert.Equal("max", high.EngineSkillProfile);
        Assert.Equal(3190, high.EngineUciElo);
        Assert.Equal(20, high.EngineSkillLevel);

        var nonFinite = KazakSettings.Normalize(new KazakSettings
        {
            ArrowOpacity = double.NaN
        });
        Assert.Equal(0.85, nonFinite.ArrowOpacity);

        var bulletPreset = EngineOptions.ForPreset(EngineOptions.PresetBullet);
        Assert.Equal("bullet", bulletPreset.Preset);
        Assert.Equal(9, bulletPreset.Depth);
        Assert.Equal(80, bulletPreset.MoveTimeMs);
        Assert.Equal(1, bulletPreset.MultiPv);
    }

    [Theory]
    [InlineData(null, "max", false, 3190, 20, true)]
    [InlineData("max", "max", false, 3190, 20, true)]
    [InlineData("beginner", "beginner", true, 1350, 20, true)]
    [InlineData("club", "club", true, 1800, 20, true)]
    [InlineData("master", "master", true, 2200, 20, true)]
    [InlineData("gm", "gm", true, 2600, 20, true)]
    [InlineData("custom", "custom", true, 1950, 11, false)]
    public void SkillProfiles_ResolveCanonicalEngineIntelligenceAndControlInteractivity(
        string? profile,
        string expectedProfile,
        bool expectedLimitStrength,
        int expectedElo,
        int expectedSkillLevel,
        bool expectedSkillControlsSuspended)
    {
        var settings = new KazakSettings
        {
            EngineSkillProfile = profile,
            EngineLimitStrength = true,
            EngineUciElo = 1950,
            EngineSkillLevel = 11
        };

        var policy = EffectiveAnalysisPolicy.Resolve(settings);

        Assert.Equal(expectedProfile, policy.EffectiveEngineOptions.EffectiveSkillProfile);
        Assert.Equal(expectedLimitStrength, policy.EffectiveEngineOptions.EffectiveLimitStrength);
        Assert.Equal(expectedElo, policy.EffectiveEngineOptions.EffectiveUciElo);
        Assert.Equal(expectedSkillLevel, policy.EffectiveEngineOptions.EffectiveSkillLevel);

        Assert.Equal(expectedSkillControlsSuspended, policy.IsSuspendedBySkillProfile);
        Assert.Equal(expectedSkillControlsSuspended, policy.EngineLimitStrengthControl.IsSuspendedBySkillProfile);
        Assert.Equal(expectedSkillControlsSuspended, policy.EngineUciEloControl.IsSuspendedBySkillProfile);
        Assert.Equal(expectedSkillControlsSuspended, policy.EngineSkillLevelControl.IsSuspendedBySkillProfile);
        Assert.Equal(!expectedSkillControlsSuspended, policy.EngineLimitStrengthControl.IsInteractive);
        Assert.Equal(!expectedSkillControlsSuspended, policy.EngineUciEloControl.IsInteractive);
        Assert.Equal(!expectedSkillControlsSuspended, policy.EngineSkillLevelControl.IsInteractive);

        // User's stored custom values were never corrupted by named profile resolution.
        Assert.True(settings.EngineLimitStrength);
        Assert.Equal(1950, settings.EngineUciElo);
        Assert.Equal(11, settings.EngineSkillLevel);
    }

    [Fact]
    public void ParentChildToggleOrders_BothDirectionsRestoreExactUserPreferencesAndInteractivity()
    {
        // Order 1: A(Bullet) on -> B(Brilliant/Threat/BestMoveOnly) on -> A off -> B off
        var s = new KazakSettings
        {
            ShowArrows = true,
            BulletMode = false,
            BrilliantMode = false,
            ShowThreatArrow = false,
            BestMoveOnly = false,
            EnginePreset = "deep",
            EngineDepth = 18,
            EngineMoveTimeMs = 2000,
            EngineMultiPv = 4,
            EngineSkillProfile = "custom"
        };

        // A on
        s.BulletMode = true;
        var p1 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.True(p1.EffectiveBulletMode);
        Assert.False(p1.EffectiveBrilliantMode);
        Assert.False(p1.EffectiveShowThreatArrow);
        Assert.True(p1.EffectiveBestMoveOnly);
        Assert.Equal(9, p1.EffectiveEngineOptions.EffectiveDepth);
        Assert.Equal(80, p1.EffectiveEngineOptions.EffectiveMoveTimeMs);
        Assert.Equal(1, p1.EffectiveEngineOptions.EffectiveMultiPv);
        Assert.True(p1.BrilliantModeControl.IsSuspendedByBullet);
        Assert.Equal(PolicySuspensionReasons.BulletMode, p1.BrilliantModeControl.SuspensionReasonKey);
        Assert.True(p1.ShowThreatArrowControl.IsSuspendedByBullet);
        Assert.True(p1.EngineMultiPvControl.IsSuspendedByBullet);

        // B on while A is on (stored prefs updated, effective remains bullet-safe)
        s.BrilliantMode = true;
        s.ShowThreatArrow = true;
        var p2 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.False(p2.EffectiveBrilliantMode);
        Assert.False(p2.EffectiveShowThreatArrow);

        // A off -> B preferences take immediate effect and controls unlock!
        s.BulletMode = false;
        var p3 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.False(p3.EffectiveBulletMode);
        Assert.True(p3.EffectiveBrilliantMode);
        Assert.True(p3.EffectiveShowThreatArrow);
        Assert.False(p3.EffectiveBestMoveOnly);
        Assert.Equal("deep", p3.EffectiveEngineOptions.EffectivePreset);
        Assert.Equal(18, p3.EffectiveEngineOptions.EffectiveDepth);
        Assert.Equal(2000, p3.EffectiveEngineOptions.EffectiveMoveTimeMs);
        Assert.Equal(4, p3.EffectiveEngineOptions.EffectiveMultiPv);
        AssertAllControlsInteractive(p3);

        // Reverse order: B on -> A on -> B off -> A off
        s.BulletMode = true;
        var p4 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.False(p4.EffectiveBrilliantMode);
        Assert.False(p4.EffectiveShowThreatArrow);
        s.BrilliantMode = false;
        s.ShowThreatArrow = false;
        s.BulletMode = false;
        var p5 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.False(p5.EffectiveBrilliantMode);
        Assert.False(p5.EffectiveShowThreatArrow);
        AssertAllControlsInteractive(p5);

        // ShowArrows vs BestMoveOnly & ShowThreatArrow: both toggle orders
        s.ShowArrows = true;
        s.BestMoveOnly = true;
        s.ShowThreatArrow = true;
        var a1 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.True(a1.EffectiveBestMoveOnly);
        Assert.True(a1.EffectiveShowThreatArrow);

        // Parent off -> children effectively false & suspended, stored prefs untouched
        s.ShowArrows = false;
        var a2 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.False(a2.EffectiveShowArrows);
        Assert.False(a2.EffectiveBestMoveOnly);
        Assert.False(a2.EffectiveShowThreatArrow);
        Assert.True(a2.IsSuspendedByArrowsOff);
        Assert.True(a2.BestMoveOnlyControl.IsSuspendedByArrowsOff);
        Assert.True(a2.ShowThreatArrowControl.IsSuspendedByArrowsOff);
        Assert.True(a2.ArrowThemeControl.IsSuspendedByArrowsOff);
        Assert.True(a2.ArrowOpacityControl.IsSuspendedByArrowsOff);
        Assert.True(s.BestMoveOnly);
        Assert.True(s.ShowThreatArrow);

        // Parent back on -> exact original child preferences restored!
        s.ShowArrows = true;
        var a3 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.True(a3.EffectiveShowArrows);
        Assert.True(a3.EffectiveBestMoveOnly);
        Assert.True(a3.EffectiveShowThreatArrow);
        AssertAllControlsInteractive(a3);

        // Double parent overlap: BulletMode ON + ShowArrows OFF -> BulletMode forces EffectiveShowArrows=true (single best arrow)
        s.BulletMode = true;
        s.ShowArrows = false;
        var overlap = EffectiveAnalysisPolicy.Resolve(s);
        Assert.True(overlap.EffectiveShowArrows);
        Assert.True(overlap.ShowThreatArrowControl.IsSuspendedByBullet);
        Assert.False(overlap.ShowThreatArrowControl.IsSuspendedByArrowsOff);
        Assert.True(overlap.EffectiveBestMoveOnly);
        Assert.False(overlap.EffectiveShowThreatArrow);
        Assert.False(s.ShowArrows); // Stored user preference untouched

        // Turn ShowArrows back ON while Bullet still ON -> ShowThreatArrow still suspended by Bullet
        s.ShowArrows = true;
        var partial1 = EffectiveAnalysisPolicy.Resolve(s);
        Assert.True(partial1.ShowThreatArrowControl.IsSuspendedByBullet);
        Assert.False(partial1.ShowThreatArrowControl.IsSuspendedByArrowsOff);
        Assert.False(partial1.EffectiveShowThreatArrow);
        Assert.True(partial1.EffectiveBestMoveOnly);

        // Turn Bullet OFF -> everything unlocked and restored
        s.BulletMode = false;
        var restored = EffectiveAnalysisPolicy.Resolve(s);
        Assert.True(restored.EffectiveBestMoveOnly);
        Assert.True(restored.EffectiveShowThreatArrow);
        AssertAllControlsInteractive(restored);

        // Virtual board ReviewRetryMistake vs ReviewNormal / ReviewWhatIfSandbox
        s.BestMoveOnly = false;
        var normalBoard = EffectiveAnalysisPolicy.Resolve(s, BoardInteractionMode.ReviewNormal);
        Assert.True(normalBoard.EffectiveBoardShowBestArrow);
        Assert.True(normalBoard.EffectiveBoardShowTopPv);
        Assert.False(normalBoard.IsSuspendedByRetryMistake);

        var retryBoard = EffectiveAnalysisPolicy.Resolve(s, BoardInteractionMode.ReviewRetryMistake);
        Assert.False(retryBoard.EffectiveBoardShowBestArrow);
        Assert.False(retryBoard.EffectiveBoardShowTopPv);
        Assert.False(retryBoard.EffectiveBoardShowThreatArrow);
        Assert.True(retryBoard.IsSuspendedByRetryMistake);
        Assert.True(retryBoard.BoardBestArrowControl.IsSuspendedByRetryMistake);
        Assert.True(retryBoard.BoardTopPvControl.IsSuspendedByRetryMistake);
        Assert.Equal(PolicySuspensionReasons.RetryMistake, retryBoard.BoardBestArrowControl.SuspensionReasonKey);
        Assert.True(s.ShowArrows); // Never mutated

        var sandboxBoard = EffectiveAnalysisPolicy.Resolve(s, BoardInteractionMode.ReviewWhatIfSandbox);
        Assert.True(sandboxBoard.EffectiveBoardShowBestArrow);
        Assert.True(sandboxBoard.EffectiveBoardShowTopPv);
        Assert.False(sandboxBoard.IsSuspendedByRetryMistake);
        AssertAllControlsInteractive(sandboxBoard);
    }

    [Fact]
    public void FullCartesianMatrix_All896StatesHoldEveryInvariantWithoutMutation()
    {
        bool[] bools = [false, true];
        BoardInteractionMode[] boardModes =
        [
            BoardInteractionMode.Live,
            BoardInteractionMode.ReviewNormal,
            BoardInteractionMode.ReviewRetryMistake,
            BoardInteractionMode.ReviewWhatIfSandbox
        ];
        string?[] skillProfiles = [null, "max", "beginner", "club", "master", "gm", "custom"];

        var evaluated = 0;

        foreach (var bullet in bools)
        foreach (var showArrows in bools)
        foreach (var brilliant in bools)
        foreach (var bestOnly in bools)
        foreach (var threat in bools)
        foreach (var boardMode in boardModes)
        foreach (var skillProfile in skillProfiles)
        {
            var settings = new KazakSettings
            {
                BulletMode = bullet,
                ShowArrows = showArrows,
                BrilliantMode = brilliant,
                BestMoveOnly = bestOnly,
                ShowThreatArrow = threat,
                ArrowTheme = "colorblind",
                ArrowOpacity = 0.78,
                BackendPort = 5055,
                EnginePreset = "deep",
                EngineDepth = 18,
                EngineMoveTimeMs = 2000,
                EngineMultiPv = 4,
                EngineThreads = 6,
                EngineHashMb = 512,
                EngineSkillProfile = skillProfile,
                EngineLimitStrength = true,
                EngineUciElo = 2100,
                EngineSkillLevel = 14
            };

            var snapshotBefore = JsonSerializer.Serialize(settings, CamelCaseJson);
            var policy = EffectiveAnalysisPolicy.Resolve(settings, boardMode);
            var snapshotAfter = JsonSerializer.Serialize(settings, CamelCaseJson);

            // Never mutates caller settings.
            Assert.Equal(snapshotBefore, snapshotAfter);

            // Effective engine options match EngineOptions.FromSettings 1:1.
            Assert.Equal(EngineOptions.FromSettings(settings), policy.EffectiveEngineOptions.ToEngineOptions());

            AssertPolicyInvariants(settings, boardMode, policy);
            evaluated++;
        }

        Assert.Equal(896, evaluated);
    }

    [Fact]
    public void Seeded200StepDeterministicFuzz_NeverCorruptsPreferencesAndMatchesDesktopParityDigest()
    {
        var rng = new DeterministicRng(0x2026_0200u);
        var settings = new KazakSettings();
        var boardMode = BoardInteractionMode.Live;

        string?[] presets = [null, "bullet", "fast", "balanced", "deep", "custom", "invalid"];
        string?[] skillProfiles = [null, "beginner", "club", "master", "gm", "max", "custom", "weird"];
        string[] arrowThemes = ["classic", "high-contrast", "colorblind", "UNKNOWN"];
        BoardInteractionMode[] modes =
        [
            BoardInteractionMode.Live,
            BoardInteractionMode.ReviewNormal,
            BoardInteractionMode.ReviewRetryMistake,
            BoardInteractionMode.ReviewWhatIfSandbox
        ];

        var transcript = new StringBuilder(32_768);

        for (var step = 0; step < 200; step++)
        {
            // Mutate multiple random user settings & board interaction mode each step.
            var mutations = 1 + (int)(rng.Next() % 4);
            for (var m = 0; m < mutations; m++)
            {
                switch (rng.Next() % 18)
                {
                    case 0: settings.BulletMode = !settings.BulletMode; break;
                    case 1: settings.ShowArrows = !settings.ShowArrows; break;
                    case 2: settings.BestMoveOnly = !settings.BestMoveOnly; break;
                    case 3: settings.BrilliantMode = !settings.BrilliantMode; break;
                    case 4: settings.ShowThreatArrow = !settings.ShowThreatArrow; break;
                    case 5: settings.CompactHint = !settings.CompactHint; break;
                    case 6: settings.DebugLog = !settings.DebugLog; break;
                    case 7: settings.ArrowTheme = arrowThemes[rng.Next() % (uint)arrowThemes.Length]; break;
                    case 8: settings.ArrowOpacity = Math.Round(0.10 + (rng.Next() % 120) / 100.0, 2); break;
                    case 9: settings.BackendPort = (int)(500 + (rng.Next() % 70000)); break;
                    case 10: settings.EnginePreset = presets[rng.Next() % (uint)presets.Length]; break;
                    case 11: settings.EngineDepth = (rng.Next() % 3 == 0) ? null : (int)(rng.Next() % 40); break;
                    case 12: settings.EngineMoveTimeMs = (rng.Next() % 3 == 0) ? null : (int)(rng.Next() % 20000); break;
                    case 13: settings.EngineMultiPv = (rng.Next() % 3 == 0) ? null : (int)(rng.Next() % 14); break;
                    case 14: settings.EngineThreads = (rng.Next() % 3 == 0) ? null : (int)(rng.Next() % 80); break;
                    case 15: settings.EngineHashMb = (rng.Next() % 3 == 0) ? null : (int)(rng.Next() % 3000); break;
                    case 16: settings.EngineSkillProfile = skillProfiles[rng.Next() % (uint)skillProfiles.Length]; break;
                    case 17:
                        settings.EngineLimitStrength = (rng.Next() % 3) switch { 0 => null, 1 => false, _ => true };
                        settings.EngineUciElo = (rng.Next() % 3 == 0) ? null : (int)(1000 + (rng.Next() % 2600));
                        settings.EngineSkillLevel = (rng.Next() % 3 == 0) ? null : (int)(-2 + (int)(rng.Next() % 26));
                        boardMode = modes[rng.Next() % (uint)modes.Length];
                        break;
                }
            }

            if (step % 5 == 0)
            {
                boardMode = modes[rng.Next() % (uint)modes.Length];
            }

            var beforeSnapshot = JsonSerializer.Serialize(settings, CamelCaseJson);
            var policy = EffectiveAnalysisPolicy.Resolve(settings, boardMode);
            var afterSnapshot = JsonSerializer.Serialize(settings, CamelCaseJson);

            // 1. User preferences are NEVER mutated by policy resolution.
            Assert.Equal(beforeSnapshot, afterSnapshot);

            // 2. All invariants hold at this fuzzed state.
            AssertPolicyInvariants(settings, boardMode, policy);
            Assert.Equal(EngineOptions.FromSettings(settings), policy.EffectiveEngineOptions.ToEngineOptions());

            // 3. Disabling ALL parents on a clone ALWAYS returns EVERY control to interactive (!IsSuspended)
            //    and restores original child preferences without corruption.
            var parentsCleared = settings.Clone();
            parentsCleared.BulletMode = false;
            parentsCleared.ShowArrows = true;
            parentsCleared.EngineSkillProfile = "custom";
            var unlockedPolicy = EffectiveAnalysisPolicy.Resolve(parentsCleared, BoardInteractionMode.Live);

            AssertAllControlsInteractive(unlockedPolicy);
            Assert.Equal(settings.BrilliantMode, unlockedPolicy.EffectiveBrilliantMode);
            Assert.Equal(settings.BestMoveOnly, unlockedPolicy.EffectiveBestMoveOnly);
            Assert.Equal(settings.ShowThreatArrow, unlockedPolicy.EffectiveShowThreatArrow);
            Assert.True(unlockedPolicy.EffectiveBoardShowBestArrow);
            Assert.Equal(!settings.BestMoveOnly, unlockedPolicy.EffectiveBoardShowTopPv);

            // 4. Record canonical fingerprint for cross-project Backend <-> Desktop parity digest.
            AppendCanonicalPolicyLine(transcript, step, policy);
        }

        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(transcript.ToString())));
        Assert.True(Expected200StepFuzzParitySha256 == digest, $"FULL_PARITY_SHA256={digest}");
    }

    [Fact]
    public void Resolve_NullSettings_ReturnsSafeDefaultPolicyWithoutThrowing()
    {
        var policy = EffectiveAnalysisPolicy.Resolve(null);
        Assert.Equal(BoardInteractionMode.Live, policy.BoardMode);
        Assert.False(policy.EffectiveBulletMode);
        Assert.False(policy.EffectiveBrilliantMode);
        Assert.False(policy.EffectiveShowArrows);
        Assert.False(policy.EffectiveBestMoveOnly);
        Assert.False(policy.EffectiveShowThreatArrow);
        Assert.Equal(KazakSettings.DefaultArrowTheme, policy.EffectiveArrowTheme);
        Assert.Equal(KazakSettings.DefaultArrowOpacity, policy.EffectiveArrowOpacity);
        Assert.Equal(KazakSettings.DefaultBackendPort, policy.EffectiveBackendPort);
        Assert.Equal(EngineOptions.Default, policy.EffectiveEngineOptions.ToEngineOptions());
    }

    private static void AssertAllControlsInteractive(EffectiveAnalysisPolicy policy)
    {
        Assert.False(policy.IsSuspendedByBullet);
        Assert.False(policy.IsSuspendedByArrowsOff);
        Assert.False(policy.IsSuspendedByRetryMistake);
        Assert.False(policy.IsSuspendedBySkillProfile);

        foreach (var (name, state) in policy.GetAllControls())
        {
            Assert.True(state.IsInteractive, $"{name} should be interactive when all parents are disabled.");
            Assert.False(state.IsSuspended, $"{name} should not be suspended when all parents are disabled.");
            Assert.Null(state.SuspensionReasonKey);
        }
    }

    private static void AssertPolicyInvariants(
        KazakSettings rawSettings,
        BoardInteractionMode boardMode,
        EffectiveAnalysisPolicy policy)
    {
        var norm = KazakSettings.Normalize(rawSettings);

        var effectiveArrows = norm.BulletMode || norm.ShowArrows;

        Assert.Equal(boardMode, policy.BoardMode);
        Assert.Equal(norm.BulletMode, policy.EffectiveBulletMode);
        Assert.Equal(effectiveArrows, policy.EffectiveShowArrows);
        Assert.Equal(norm.ArrowTheme, policy.EffectiveArrowTheme);
        Assert.Equal(norm.ArrowOpacity, policy.EffectiveArrowOpacity);
        Assert.Equal(norm.BackendPort, policy.EffectiveBackendPort);

        if (norm.BulletMode)
        {
            Assert.False(policy.EffectiveBrilliantMode);
            Assert.False(policy.EffectiveShowThreatArrow);
            Assert.Equal(EngineOptions.PresetBullet, policy.EffectiveEngineOptions.EffectivePreset);
            Assert.Equal(EngineOptions.BulletDepth, policy.EffectiveEngineOptions.EffectiveDepth);
            Assert.Equal(EngineOptions.BulletMoveTimeMs, policy.EffectiveEngineOptions.EffectiveMoveTimeMs);
            Assert.Equal(EngineOptions.BulletMultiPv, policy.EffectiveEngineOptions.EffectiveMultiPv);
            Assert.True(policy.IsSuspendedByBullet);
            Assert.Equal(PolicySuspensionReasons.BulletMode, policy.BulletSuspensionReasonKey);
            Assert.True(policy.BrilliantModeControl.IsSuspendedByBullet);
            Assert.True(policy.ShowThreatArrowControl.IsSuspendedByBullet);
            Assert.True(policy.EnginePresetControl.IsSuspendedByBullet);
            Assert.True(policy.EngineDepthControl.IsSuspendedByBullet);
            Assert.True(policy.EngineMoveTimeControl.IsSuspendedByBullet);
            Assert.True(policy.EngineMultiPvControl.IsSuspendedByBullet);
        }
        else
        {
            Assert.Equal(norm.BrilliantMode, policy.EffectiveBrilliantMode);
            Assert.False(policy.IsSuspendedByBullet);
            Assert.Null(policy.BulletSuspensionReasonKey);
            Assert.False(policy.BrilliantModeControl.IsSuspended);
            Assert.True(policy.BrilliantModeControl.IsInteractive);
        }

        if (!effectiveArrows)
        {
            Assert.False(policy.EffectiveBestMoveOnly);
            Assert.False(policy.EffectiveShowThreatArrow);
            Assert.False(policy.EffectiveBoardShowBestArrow);
            Assert.False(policy.EffectiveBoardShowTopPv);
            Assert.True(policy.IsSuspendedByArrowsOff);
            Assert.Equal(PolicySuspensionReasons.ArrowsOff, policy.ArrowsOffSuspensionReasonKey);
            Assert.True(policy.BestMoveOnlyControl.IsSuspendedByArrowsOff);
            Assert.True(policy.ShowThreatArrowControl.IsSuspendedByArrowsOff);
            Assert.True(policy.ArrowThemeControl.IsSuspendedByArrowsOff);
            Assert.True(policy.ArrowOpacityControl.IsSuspendedByArrowsOff);
        }
        else
        {
            Assert.False(policy.IsSuspendedByArrowsOff);
            Assert.Null(policy.ArrowsOffSuspensionReasonKey);
            Assert.Equal(norm.BulletMode || norm.BestMoveOnly, policy.EffectiveBestMoveOnly);
            Assert.Equal(!norm.BulletMode && norm.ShowThreatArrow, policy.EffectiveShowThreatArrow);
        }

        if (boardMode == BoardInteractionMode.ReviewRetryMistake)
        {
            Assert.False(policy.EffectiveBoardShowBestArrow);
            Assert.False(policy.EffectiveBoardShowTopPv);
            Assert.False(policy.EffectiveBoardShowThreatArrow);
            Assert.True(policy.IsSuspendedByRetryMistake);
            Assert.Equal(PolicySuspensionReasons.RetryMistake, policy.RetryMistakeSuspensionReasonKey);
            Assert.True(policy.BoardBestArrowControl.IsSuspendedByRetryMistake);
            Assert.True(policy.BoardTopPvControl.IsSuspendedByRetryMistake);
        }
        else
        {
            Assert.False(policy.IsSuspendedByRetryMistake);
            Assert.Null(policy.RetryMistakeSuspensionReasonKey);
            Assert.Equal(policy.EffectiveShowArrows, policy.EffectiveBoardShowBestArrow);
            Assert.Equal(policy.EffectiveShowArrows && !policy.EffectiveBestMoveOnly, policy.EffectiveBoardShowTopPv);
        }

        // Every control's internal boolean consistency must hold unconditionally.
        foreach (var (name, c) in policy.GetAllControls())
        {
            var expectedSuspended = c.IsSuspendedByBullet || c.IsSuspendedByArrowsOff || c.IsSuspendedByRetryMistake || c.IsSuspendedBySkillProfile;
            Assert.Equal(expectedSuspended, c.IsSuspended);
            Assert.Equal(!expectedSuspended, c.IsInteractive);
            Assert.Equal(expectedSuspended, c.SuspensionReasonKey != null);
            Assert.False(string.IsNullOrWhiteSpace(name));
        }
    }

    private static void AppendCanonicalPolicyLine(StringBuilder sb, int step, EffectiveAnalysisPolicy p)
    {
        var e = p.EffectiveEngineOptions;
        sb.Append(step.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append((int)p.BoardMode).Append('|')
          .Append(p.EffectiveBulletMode ? '1' : '0')
          .Append(p.EffectiveBrilliantMode ? '1' : '0')
          .Append(p.EffectiveShowArrows ? '1' : '0')
          .Append(p.EffectiveBestMoveOnly ? '1' : '0')
          .Append(p.EffectiveShowThreatArrow ? '1' : '0')
          .Append(p.EffectiveBoardShowBestArrow ? '1' : '0')
          .Append(p.EffectiveBoardShowTopPv ? '1' : '0')
          .Append(p.EffectiveBoardShowThreatArrow ? '1' : '0').Append('|')
          .Append(p.EffectiveArrowTheme).Append('|')
          .Append(p.EffectiveArrowOpacity.ToString("0.0000", CultureInfo.InvariantCulture)).Append('|')
          .Append(p.EffectiveBackendPort.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(e.EffectivePreset).Append(':')
          .Append(e.EffectiveThreads.ToString(CultureInfo.InvariantCulture)).Append(':')
          .Append(e.EffectiveHashMb.ToString(CultureInfo.InvariantCulture)).Append(':')
          .Append(e.EffectiveDepth.ToString(CultureInfo.InvariantCulture)).Append(':')
          .Append(e.EffectiveMoveTimeMs.ToString(CultureInfo.InvariantCulture)).Append(':')
          .Append(e.EffectiveMultiPv.ToString(CultureInfo.InvariantCulture)).Append(':')
          .Append(e.EffectiveSkillProfile).Append(':')
          .Append(e.EffectiveLimitStrength ? '1' : '0').Append(':')
          .Append(e.EffectiveUciElo.ToString(CultureInfo.InvariantCulture)).Append(':')
          .Append(e.EffectiveSkillLevel.ToString(CultureInfo.InvariantCulture)).Append('|');

        foreach (var (name, c) in p.GetAllControls().OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            sb.Append(name).Append('=')
              .Append(c.IsInteractive ? '1' : '0')
              .Append(c.IsSuspended ? '1' : '0')
              .Append(c.IsSuspendedByBullet ? '1' : '0')
              .Append(c.IsSuspendedByArrowsOff ? '1' : '0')
              .Append(c.IsSuspendedByRetryMistake ? '1' : '0')
              .Append(c.IsSuspendedBySkillProfile ? '1' : '0')
              .Append(':').Append(c.SuspensionReasonKey ?? "-").Append(';');
        }

        sb.Append('\n');
    }

    private struct DeterministicRng(uint seed)
    {
        private uint _state = seed == 0 ? 0x1u : seed;

        public uint Next()
        {
            var x = _state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            return x;
        }
    }
}
