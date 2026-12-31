using System.Net;
using System.Text;
using System.Text.Json;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Tests;

public sealed class ViewModelToggleFuzzTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void BulletMode_NonDestructiveParentChildRoundTrip_PreservesBrilliantThreatBestMoveOnlyAndPreset()
    {
        using var harness = new ViewModelHarness();
        var vm = harness.ViewModel;

        // Configure user preferences before enabling Bullet mode.
        vm.ShowArrows = true;
        vm.BrilliantMode = true;
        vm.ShowThreatArrow = true;
        vm.BestMoveOnly = false;
        vm.SelectEnginePresetCommand.Execute("deep");
        vm.EngineMultiPv = 4;

        Assert.True(vm.IsBrilliantInteractive);
        Assert.True(vm.IsThreatArrowInteractive);
        Assert.True(vm.IsBestMoveOnlyInteractive);
        Assert.True(vm.IsEnginePresetInteractive);
        Assert.True(vm.IsEngineDepthInteractive);
        Assert.True(vm.IsEngineMoveTimeInteractive);
        Assert.True(vm.IsEngineMultiPvInteractive);

        // Enable Bullet Mode -> children suspended non-destructively with localized hints.
        vm.BulletMode = true;

        // Stored user preferences MUST remain intact.
        Assert.True(vm.BrilliantMode);
        Assert.True(vm.ShowThreatArrow);
        Assert.False(vm.BestMoveOnly);
        Assert.Equal("deep", vm.EnginePreset);
        Assert.Equal(18, vm.EngineDepth);
        Assert.Equal(2000, vm.EngineMoveTimeMs);
        Assert.Equal(4, vm.EngineMultiPv);

        // UI child controls are suspended with clear localized reason hints.
        Assert.False(vm.IsBrilliantInteractive);
        Assert.True(vm.IsBrilliantSuspended);
        Assert.True(vm.HasBrilliantSuspensionHint);
        Assert.Contains("Cờ chớp 1'", vm.BrilliantSuspensionHint);

        Assert.False(vm.IsThreatArrowInteractive);
        Assert.True(vm.IsThreatArrowSuspended);
        Assert.Contains("Cờ chớp 1'", vm.ThreatArrowSuspensionHint);

        Assert.False(vm.IsBestMoveOnlyInteractive);
        Assert.False(vm.IsEnginePresetInteractive);
        Assert.False(vm.IsEngineDepthInteractive);
        Assert.False(vm.IsEngineMoveTimeInteractive);
        Assert.False(vm.IsEngineMultiPvInteractive);
        Assert.True(vm.HasEngineBulletSuspensionHint);

        // Effective policy reflects bullet-safe runtime values.
        Assert.False(vm.EffectivePolicy.EffectiveBrilliantMode);
        Assert.False(vm.EffectivePolicy.EffectiveShowThreatArrow);
        Assert.True(vm.EffectivePolicy.EffectiveBestMoveOnly);
        Assert.Equal("MultiPV 1", vm.ActiveMultiPvText);

        // Language switch updates suspension hints dynamically.
        vm.Language = "en";
        Assert.Contains("Bullet", vm.BrilliantSuspensionHint);
        Assert.Contains("Bullet", vm.ThreatArrowSuspensionHint);
        vm.Language = "vi";

        // Disable Bullet Mode -> ALL children immediately become interactive & active again!
        vm.BulletMode = false;

        Assert.True(vm.BrilliantMode);
        Assert.True(vm.ShowThreatArrow);
        Assert.False(vm.BestMoveOnly);
        Assert.Equal("deep", vm.EnginePreset);
        Assert.Equal(18, vm.EngineDepth);
        Assert.Equal(4, vm.EngineMultiPv);

        Assert.True(vm.IsBrilliantInteractive);
        Assert.False(vm.IsBrilliantSuspended);
        Assert.False(vm.HasBrilliantSuspensionHint);
        Assert.True(vm.IsThreatArrowInteractive);
        Assert.True(vm.IsBestMoveOnlyInteractive);
        Assert.True(vm.IsEnginePresetInteractive);
        Assert.True(vm.IsEngineDepthInteractive);
        Assert.True(vm.IsEngineMoveTimeInteractive);
        Assert.True(vm.IsEngineMultiPvInteractive);
        Assert.True(vm.EffectivePolicy.EffectiveBrilliantMode);
        Assert.True(vm.EffectivePolicy.EffectiveShowThreatArrow);
        Assert.Equal("MultiPV 5", vm.ActiveMultiPvText);
    }

    [Fact]
    public void ShowArrows_NonDestructiveParentChildRoundTrip_AndOverlapWithBulletMode()
    {
        using var harness = new ViewModelHarness();
        var vm = harness.ViewModel;

        vm.ShowArrows = true;
        vm.BestMoveOnly = true;
        vm.ShowThreatArrow = true;
        vm.SelectArrowThemeCommand.Execute("colorblind");
        vm.ArrowOpacityPercent = 65;

        // Turn ShowArrows OFF -> child preferences untouched, child controls suspended.
        vm.ShowArrows = false;

        Assert.True(vm.BestMoveOnly);
        Assert.True(vm.ShowThreatArrow);
        Assert.Equal("colorblind", vm.ArrowTheme);
        Assert.Equal(65, vm.ArrowOpacityPercent);

        Assert.False(vm.IsBestMoveOnlyInteractive);
        Assert.False(vm.IsThreatArrowInteractive);
        Assert.False(vm.IsArrowThemeInteractive);
        Assert.False(vm.IsArrowOpacityInteractive);
        Assert.True(vm.HasArrowsChildSuspensionHint);

        // Overlap with BulletMode ON while ShowArrows is OFF -> BulletMode forces EffectiveShowArrows = true.
        vm.BulletMode = true;
        Assert.True(vm.EffectivePolicy.EffectiveShowArrows);
        Assert.True(vm.IsArrowThemeInteractive);
        Assert.True(vm.IsArrowOpacityInteractive);
        Assert.False(vm.IsThreatArrowInteractive);
        Assert.Equal(vm.L["PolicySuspendedBulletMode"], vm.ThreatArrowSuspensionHint);

        // Release ShowArrows first while Bullet still ON -> ArrowTheme/Opacity unlock, Threat stays suspended by Bullet.
        vm.ShowArrows = true;
        Assert.True(vm.IsArrowThemeInteractive);
        Assert.True(vm.IsArrowOpacityInteractive);
        Assert.False(vm.IsThreatArrowInteractive);
        Assert.Equal(vm.L["PolicySuspendedBulletMode"], vm.ThreatArrowSuspensionHint);

        // Release Bullet -> everything unlocked with zero stuck controls and exact original values!
        vm.BulletMode = false;
        Assert.True(vm.IsBestMoveOnlyInteractive);
        Assert.True(vm.IsThreatArrowInteractive);
        Assert.True(vm.IsArrowThemeInteractive);
        Assert.True(vm.IsArrowOpacityInteractive);
        Assert.True(vm.BestMoveOnly);
        Assert.True(vm.ShowThreatArrow);
        Assert.Equal("colorblind", vm.ArrowTheme);
        Assert.Equal(65, vm.ArrowOpacityPercent);
    }

    [Fact]
    public void SkillProfile_NonDestructiveRoundTrip_PreservesCustomEloAndSkillLevel()
    {
        using var harness = new ViewModelHarness();
        var vm = harness.ViewModel;

        // Switch to Custom and configure specific Elo/Skill values.
        vm.SelectSkillProfileCommand.Execute("custom");
        vm.EngineLimitStrength = true;
        vm.EngineUciElo = 2050;
        vm.EngineSkillLevel = 13;

        Assert.True(vm.IsSkillCustom);
        Assert.True(vm.IsEngineLimitStrengthInteractive);
        Assert.True(vm.IsEngineUciEloInteractive);
        Assert.True(vm.IsEngineSkillLevelInteractive);
        Assert.False(vm.HasSkillProfileSuspensionHint);

        // Cycle through all 5 named tiers -> custom sliders lock, but custom values are NEVER overwritten.
        foreach (var tier in new[] { "beginner", "club", "master", "gm", "max" })
        {
            vm.SelectSkillProfileCommand.Execute(tier);
            Assert.Equal(tier, vm.EngineSkillProfile);
            Assert.False(vm.IsEngineLimitStrengthInteractive);
            Assert.False(vm.IsEngineUciEloInteractive);
            Assert.False(vm.IsEngineSkillLevelInteractive);
            Assert.True(vm.HasSkillProfileSuspensionHint);

            // Stored user custom preferences remain intact!
            Assert.True(vm.EngineLimitStrength);
            Assert.Equal(2050, vm.EngineUciElo);
            Assert.Equal(13, vm.EngineSkillLevel);
        }

        // Return to Custom -> exact saved values are immediately interactive again.
        vm.SelectSkillProfileCommand.Execute("custom");
        Assert.True(vm.IsEngineLimitStrengthInteractive);
        Assert.True(vm.IsEngineUciEloInteractive);
        Assert.True(vm.IsEngineSkillLevelInteractive);
        Assert.True(vm.EngineLimitStrength);
        Assert.Equal(2050, vm.EngineUciElo);
        Assert.Equal(13, vm.EngineSkillLevel);
    }

    [Fact]
    public async Task SignalREchoGuard_RemoteSettingsEchoNeverTriggersRedundantPutOrRevisionLoop()
    {
        using var harness = new ViewModelHarness();
        var vm = harness.ViewModel;
        harness.Hub.SetConnected(true);

        var initialRevision = vm.SettingsRevision;
        var initialPuts = harness.PutCount;

        // Emit 20 remote SignalR SettingsReceived pushes -> zero PUTs, zero revision increments.
        for (var i = 0; i < 20; i++)
        {
            harness.Hub.EmitSettings(new KazakSettings
            {
                BulletMode = (i % 2) == 0,
                ShowArrows = (i % 3) != 0,
                BrilliantMode = (i % 4) == 0,
                ShowThreatArrow = (i % 5) == 0,
                ArrowTheme = (i % 3) switch { 0 => "classic", 1 => "high-contrast", _ => "colorblind" },
                ArrowOpacity = 0.50 + (i % 5) * 0.10,
                EngineSkillProfile = (i % 2) == 0 ? "club" : "max",
                Language = (i % 2) == 0 ? "vi" : "en",
                Theme = (i % 2) == 0 ? "dark" : "light"
            });
        }

        await Task.Delay(60);
        Assert.Equal(initialRevision, vm.SettingsRevision);
        Assert.Equal(initialPuts, harness.PutCount);

        // Local toggle fires PUT once; subsequent SignalR echo of the same state fires ZERO additional PUTs.
        vm.ShowThreatArrow = !vm.ShowThreatArrow;
        await vm.PersistSettingsAsync();
        var putsAfterLocalEdit = harness.PutCount;
        var revAfterLocalEdit = vm.SettingsRevision;
        Assert.True(putsAfterLocalEdit >= initialPuts + 1);
        Assert.True(revAfterLocalEdit > initialRevision);

        var echoSnapshot = vm.BuildSettingsSnapshot();
        harness.Hub.EmitSettings(echoSnapshot);
        harness.Hub.EmitSettings(echoSnapshot);
        await Task.Delay(60);

        Assert.Equal(putsAfterLocalEdit, harness.PutCount);
        Assert.Equal(revAfterLocalEdit, vm.SettingsRevision);
    }

    [Fact]
    public async Task Deterministic100StepToggleTabAndSignalREchoFuzz_ZeroExceptionsZeroStuckButtonsZeroEchoLoops()
    {
        using var harness = new ViewModelHarness();
        var vm = harness.ViewModel;
        harness.Hub.SetConnected(true);

        // Seed an initial live analysis so we can assert tab switching never wipes live state.
        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1",
            Evaluation = 35,
            Classification = "Best",
            ThreatMove = "d7d5",
            BestMoves = [new MoveInfo { Move = "e7e5", San = "e5", Score = -35, Depth = 16 }],
            Opening = new OpeningInfo { Eco = "C20", Name = "King's Pawn Game", IsBookPosition = true, MatchedPly = 1 }
        });

        var rng = new DeterministicRng(0xCAFE_2026u);
        string[] skillProfiles = ["beginner", "club", "master", "gm", "max", "custom"];
        string[] presets = ["fast", "balanced", "deep", "custom"];
        string[] arrowThemes = ["classic", "high-contrast", "colorblind"];
        WorkspaceTab[] tabs = [WorkspaceTab.Live, WorkspaceTab.ReviewBoard, WorkspaceTab.SavedGames];

        for (var step = 0; step < 100; step++)
        {
            var action = rng.Next() % 17;
            // Execute each step + its policy invariant assertions on the serialized UI gate
            // (matching Avalonia's single-threaded UI dispatcher) so background PersistSettingsAsync
            // completions cannot mutate properties mid-assertion.
            lock (harness.UiGate)
            {
                switch (action)
                {
                    case 0:
                        vm.ToggleBulletModeCommand.Execute(null);
                        break;
                    case 1:
                        vm.ShowArrows = !vm.ShowArrows;
                        break;
                    case 2:
                        vm.BestMoveOnly = !vm.BestMoveOnly;
                        break;
                    case 3:
                        vm.ShowThreatArrow = !vm.ShowThreatArrow;
                        break;
                    case 4:
                        vm.BrilliantMode = !vm.BrilliantMode;
                        break;
                    case 5:
                        vm.CompactHint = !vm.CompactHint;
                        break;
                    case 6:
                        vm.DebugLog = !vm.DebugLog;
                        break;
                    case 7:
                        vm.SelectSkillProfileCommand.Execute(skillProfiles[rng.Next() % (uint)skillProfiles.Length]);
                        break;
                    case 8:
                        vm.SelectEnginePresetCommand.Execute(presets[rng.Next() % (uint)presets.Length]);
                        break;
                    case 9:
                        vm.SelectArrowThemeCommand.Execute(arrowThemes[rng.Next() % (uint)arrowThemes.Length]);
                        break;
                    case 10:
                        vm.ArrowOpacityPercent = 40 + (int)(rng.Next() % 61);
                        break;
                    case 11:
                        vm.EngineLimitStrength = !vm.EngineLimitStrength;
                        vm.EngineUciElo = 1320 + (int)(rng.Next() % 1871);
                        vm.EngineSkillLevel = (int)(rng.Next() % 21);
                        break;
                    case 12:
                        vm.ToggleLanguageCommand.Execute(null);
                        break;
                    case 13:
                        vm.ToggleThemeCommand.Execute(null);
                        break;
                    case 14:
                    {
                        // Tab switch MUST NOT drop SignalR, reset live analysis, or mutate settings revision.
                        var revBeforeTab = vm.SettingsRevision;
                        var connectedBeforeTab = vm.IsSignalRConnected;
                        var prevTab = vm.ActiveTab;
                        var nextTab = tabs[rng.Next() % (uint)tabs.Length];
                        if (nextTab == WorkspaceTab.ReviewBoard && (step % 2 == 0))
                        {
                            vm.IsReviewTabVisible = true;
                        }
                        var expectedTab = (nextTab == WorkspaceTab.ReviewBoard && !vm.IsReviewTabVisible)
                            ? prevTab
                            : nextTab;
                        vm.SelectWorkspaceTabCommand.Execute(nextTab);
                        Assert.Equal(expectedTab, vm.ActiveTab);
                        Assert.Equal(revBeforeTab, vm.SettingsRevision);
                        Assert.Equal(connectedBeforeTab, vm.IsSignalRConnected);
                        Assert.True(vm.HasAnalysis);
                        break;
                    }
                    case 15:
                    {
                        // Interleaved SignalR echo MUST NEVER increment revision or cause an echo loop.
                        var revBeforeEcho = vm.SettingsRevision;
                        var echo = vm.BuildSettingsSnapshot();
                        harness.Hub.EmitSettings(echo);
                        Assert.Equal(revBeforeEcho, vm.SettingsRevision);
                        break;
                    }
                    case 16:
                    {
                        // Interleaved SignalR live analysis push & connection jitter.
                        harness.Hub.SetConnected((step % 3) != 0);
                        harness.Hub.EmitAnalysis(new AnalysisResult
                        {
                            Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3",
                            Evaluation = 20 + (step % 50),
                            Classification = "Best",
                            ThreatMove = "g8f6",
                            BestMoves = [new MoveInfo { Move = "g8f6", San = "Nf6", Score = -20, Depth = 15 }],
                            Opening = new OpeningInfo { Eco = "C50", Name = "Italian Game", IsBookPosition = true, MatchedPly = 5 }
                        });
                        break;
                    }
                }

                // Invariant check at every single step: ViewModel's EffectivePolicy matches pure policy resolution 1:1.
                var expectedPolicy = EffectiveAnalysisPolicy.Resolve(vm.BuildSettingsSnapshot(), BoardInteractionMode.Live);
                Assert.Equal(expectedPolicy.BrilliantModeControl.IsInteractive, vm.IsBrilliantInteractive);
                Assert.Equal(expectedPolicy.BestMoveOnlyControl.IsInteractive, vm.IsBestMoveOnlyInteractive);
                Assert.Equal(expectedPolicy.ShowThreatArrowControl.IsInteractive, vm.IsThreatArrowInteractive);
                Assert.Equal(expectedPolicy.ArrowThemeControl.IsInteractive, vm.IsArrowThemeInteractive);
                Assert.Equal(expectedPolicy.ArrowOpacityControl.IsInteractive, vm.IsArrowOpacityInteractive);
                Assert.Equal(expectedPolicy.EnginePresetControl.IsInteractive, vm.IsEnginePresetInteractive);
                Assert.Equal(expectedPolicy.EngineDepthControl.IsInteractive, vm.IsEngineDepthInteractive);
                Assert.Equal(expectedPolicy.EngineMoveTimeControl.IsInteractive, vm.IsEngineMoveTimeInteractive);
                Assert.Equal(expectedPolicy.EngineMultiPvControl.IsInteractive, vm.IsEngineMultiPvInteractive);
                Assert.Equal(expectedPolicy.EngineLimitStrengthControl.IsInteractive, vm.IsEngineLimitStrengthInteractive);
                Assert.Equal(expectedPolicy.EngineUciEloControl.IsInteractive, vm.IsEngineUciEloInteractive);
                Assert.Equal(expectedPolicy.EngineSkillLevelControl.IsInteractive, vm.IsEngineSkillLevelInteractive);
            }
        }

        // Record child preferences right before clearing all parents, and verify clearing restores all controls.
        lock (harness.UiGate)
        {
            var savedBrilliant = vm.BrilliantMode;
            var savedBestMoveOnly = vm.BestMoveOnly;
            var savedThreat = vm.ShowThreatArrow;
            var savedArrowTheme = vm.ArrowTheme;
            var savedArrowOpacity = vm.ArrowOpacity;
            var savedUciElo = vm.EngineUciElo;
            var savedSkillLevel = vm.EngineSkillLevel;
            var savedLimitStrength = vm.EngineLimitStrength;

            // Clear ALL parents -> ZERO stuck disabled buttons and ZERO preference corruption!
            vm.BulletMode = false;
            vm.ShowArrows = true;
            vm.SelectSkillProfileCommand.Execute("custom");

            Assert.True(vm.IsBrilliantInteractive);
            Assert.True(vm.IsBestMoveOnlyInteractive);
            Assert.True(vm.IsThreatArrowInteractive);
            Assert.True(vm.IsArrowThemeInteractive);
            Assert.True(vm.IsArrowOpacityInteractive);
            Assert.True(vm.IsEnginePresetInteractive);
            Assert.True(vm.IsEngineDepthInteractive);
            Assert.True(vm.IsEngineMoveTimeInteractive);
            Assert.True(vm.IsEngineMultiPvInteractive);
            Assert.True(vm.IsEngineLimitStrengthInteractive);
            Assert.True(vm.IsEngineUciEloInteractive);
            Assert.True(vm.IsEngineSkillLevelInteractive);

            Assert.False(vm.HasBrilliantSuspensionHint);
            Assert.False(vm.HasBestMoveOnlySuspensionHint);
            Assert.False(vm.HasThreatArrowSuspensionHint);
            Assert.False(vm.HasArrowsChildSuspensionHint);
            Assert.False(vm.HasEngineBulletSuspensionHint);
            Assert.False(vm.HasSkillProfileSuspensionHint);

            // User's child preferences survived all 100 steps intact!
            Assert.Equal(savedBrilliant, vm.BrilliantMode);
            Assert.Equal(savedBestMoveOnly, vm.BestMoveOnly);
            Assert.Equal(savedThreat, vm.ShowThreatArrow);
            Assert.Equal(savedArrowTheme, vm.ArrowTheme);
            Assert.Equal(savedArrowOpacity, vm.ArrowOpacity);
            Assert.Equal(savedUciElo, vm.EngineUciElo);
            Assert.Equal(savedSkillLevel, vm.EngineSkillLevel);
            Assert.Equal(savedLimitStrength, vm.EngineLimitStrength);
        }

        // Flush final settings & verify echo produces zero additional PUTs.
        await vm.PersistSettingsAsync();
        await Task.Delay(50);
        var finalPuts = harness.PutCount;
        var finalRev = vm.SettingsRevision;
        harness.Hub.EmitSettings(vm.BuildSettingsSnapshot());
        await Task.Delay(40);
        Assert.Equal(finalPuts, harness.PutCount);
        Assert.Equal(finalRev, vm.SettingsRevision);
    }

    private sealed class ViewModelHarness : IDisposable
    {
        private readonly object _serverGate = new();
        private int _putCount;
        private KazakSettings _serverSettings = new();

        public object UiGate { get; } = new();
        public int PutCount => Volatile.Read(ref _putCount);
        public FakeHubClient Hub { get; } = new();
        public KazakApiClient Api { get; }
        public FuzzProcessManager ProcessManager { get; } = new();
        public MainWindowViewModel ViewModel { get; }

        public ViewModelHarness()
        {
            var handler = new FakeHttpMessageHandler(async (req, ct) =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/analyze/status")
                {
                    return JsonResponse(new BackendStatusResponse
                    {
                        StockfishAlive = true,
                        Extension = new ExtensionStatus { Connected = true, Version = "1.5.1" }
                    });
                }

                if (req.RequestUri.AbsolutePath == "/api/settings")
                {
                    if (req.Method == HttpMethod.Get)
                    {
                        lock (_serverGate)
                        {
                            return JsonResponse(_serverSettings);
                        }
                    }

                    if (req.Method == HttpMethod.Put)
                    {
                        Interlocked.Increment(ref _putCount);
                        var body = await req.Content!.ReadAsStringAsync(ct);
                        var parsed = JsonSerializer.Deserialize<KazakSettings>(body, JsonOptions)!;
                        lock (_serverGate)
                        {
                            _serverSettings = parsed.Clone();
                            return JsonResponse(_serverSettings);
                        }
                    }
                }

                if (req.RequestUri.AbsolutePath == "/api/analyze/latest")
                    return new HttpResponseMessage(HttpStatusCode.NoContent);

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            Api = new KazakApiClient("http://localhost:5109", handler);
            ViewModel = new MainWindowViewModel(
                new AppStartupOptions { BackendUrl = "http://localhost:5109", AutoStartBackend = false },
                Api,
                ProcessManager,
                marshalToUi: action =>
                {
                    lock (UiGate)
                    {
                        action();
                    }
                },
                engineDebounceDelay: TimeSpan.FromMilliseconds(15),
                hubClient: Hub);
        }

        private static HttpResponseMessage JsonResponse<T>(T value) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json")
            };

        public void Dispose()
        {
            ViewModel.Dispose();
            Hub.Dispose();
            ProcessManager.Dispose();
            Api.Dispose();
        }
    }

    internal sealed class FakeHubClient : IKazakHubClient
    {
        public bool IsConnected { get; private set; }
        public string? CurrentHubUrl { get; private set; }
        public int StartCalls { get; private set; }
        public int ReconnectCalls { get; private set; }

        public event Action<AnalysisResult>? AnalysisReceived;
        public event Action<KazakSettings>? SettingsReceived;
        public event Action<GameReviewSummary>? ReviewSummaryReceived;
        public event Action<BatchReviewProgressDto>? BatchReviewProgressReceived;
        public event Action<ArchivedGameSummaryDto>? ArchivedGameUpdated;
        public event Action<bool>? ConnectionStateChanged;

        public Task StartAsync(string backendBaseUrl, CancellationToken ct = default)
        {
            StartCalls++;
            CurrentHubUrl = KazakHubClient.BuildHubUrl(backendBaseUrl);
            SetConnected(true);
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            SetConnected(false);
            return Task.CompletedTask;
        }

        public Task ReconnectAsync(string newBackendBaseUrl, CancellationToken ct = default)
        {
            ReconnectCalls++;
            CurrentHubUrl = KazakHubClient.BuildHubUrl(newBackendBaseUrl);
            SetConnected(true);
            return Task.CompletedTask;
        }

        public void SetConnected(bool connected)
        {
            if (IsConnected == connected)
                return;
            IsConnected = connected;
            ConnectionStateChanged?.Invoke(connected);
        }

        public void EmitAnalysis(AnalysisResult result) => AnalysisReceived?.Invoke(result);
        public void EmitSettings(KazakSettings settings) => SettingsReceived?.Invoke(settings);
        public void EmitReviewSummary(GameReviewSummary summary) => ReviewSummaryReceived?.Invoke(summary);
        public void EmitBatchProgress(BatchReviewProgressDto progress) => BatchReviewProgressReceived?.Invoke(progress);
        public void EmitArchivedGameUpdated(ArchivedGameSummaryDto summary) => ArchivedGameUpdated?.Invoke(summary);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public void Dispose() { }
    }

    internal sealed class FuzzProcessManager : IBackendProcessManager
    {
        public BackendProcessState State => BackendProcessState.RunningOwned;
        public int? OwnedPid => 4242;
        public bool CanStart => false;
        public bool CanStop => true;
        public event Action<BackendProcessState>? StateChanged;
        public event Action<string>? OutputReceived;
        public Task<BackendProcessState> StartOrAttachAsync(CancellationToken cancellationToken = default) => Task.FromResult(State);
        public Task StopOwnedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void MarkExternalReachability(bool isReachable) { }
        public void RaiseStateChanged(BackendProcessState s) => StateChanged?.Invoke(s);
        public void RaiseOutput(string line) => OutputReceived?.Invoke(line);
        public void Dispose() { }
    }

    private struct DeterministicRng(uint seed)
    {
        private uint _state = seed == 0 ? 1u : seed;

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
