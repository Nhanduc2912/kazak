using System.Net;
using System.Text;
using System.Text.Json;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Tests;

public sealed class MainWindowViewModelTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task PollOnceAsync_PopulatesStatusAnalysisTop3PvAndBrilliantHighlight()
    {
        var serverSettings = new KazakSettings { Language = "vi", Theme = "dark", BrilliantMode = true };
        var handler = CreateMockBackendHandler(
            () => true,
            () => serverSettings,
            updated => serverSettings = updated,
            () => new AnalysisResult
            {
                Evaluation = 185,
                Classification = "Brilliant",
                Fen = "r1bqkb1r/pppp1ppp/2n2n2/4p1N1/2B1P3/8/PPPP1PPP/RNBQK2R w KQkq - 4 4",
                BrilliantMode = true,
                BrilliantMove = new MoveInfo { Move = "g5f7", Score = 185, Depth = 20, San = "Nxf7", IsBrilliant = true },
                BestMoves =
                [
                    new MoveInfo { Move = "g5f7", Score = 185, Depth = 20, San = "Nxf7", IsBrilliant = true },
                    new MoveInfo { Move = "d2d4", Score = 120, Depth = 20, San = "d4", IsBrilliant = false },
                    new MoveInfo { Move = "e1g1", Score = 95, Depth = 20, San = "O-O", IsBrilliant = false },
                    new MoveInfo { Move = "c2c3", Score = 50, Depth = 20, San = "c3", IsBrilliant = false }
                ],
                Settings = serverSettings
            });

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        await vm.PollOnceAsync();

        Assert.True(vm.IsBackendOnline);
        Assert.True(vm.IsStockfishAlive);
        Assert.True(vm.IsExtensionConnected);
        Assert.True(vm.HasAnalysis);
        Assert.Equal("+1.85", vm.EvalScoreText);
        Assert.True(vm.WhiteAdvantagePercent > 60.0);
        Assert.Equal(3, vm.TopPvLines.Count); // Top 3 only
        Assert.Equal("g5 → f7", vm.TopPvLines[0].MoveText);
        Assert.Equal("Nxf7", vm.TopPvLines[0].SanText);
        Assert.True(vm.TopPvLines[0].IsBrilliant);
        Assert.True(vm.HasBrilliantMove);
        Assert.Equal("g5 → f7", vm.BestMoveHintText);
        Assert.True(vm.BrilliantMode);
    }

    [Fact]
    public async Task TogglingSettings_PersistsViaPutSettingsAndUpdatesThemeAndLanguage()
    {
        var serverSettings = new KazakSettings();
        var putCalls = 0;
        var appliedThemes = new List<string>();
        var miniWindowEvents = new List<bool>();

        var handler = CreateMockBackendHandler(
            () => true,
            () => serverSettings,
            updated =>
            {
                putCalls++;
                serverSettings = updated.Clone();
            },
            () => null);

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            onThemeChanged: t => appliedThemes.Add(t));

        vm.MiniWindowOpenChanged += open => miniWindowEvents.Add(open);

        await vm.PollOnceAsync();

        vm.ShowArrows = false;
        vm.BestMoveOnly = true;
        vm.CompactHint = true;
        vm.BrilliantMode = true;
        vm.DebugLog = true;
        vm.ToggleThemeCommand.Execute(null);
        vm.ToggleLanguageCommand.Execute(null);

        // Explicit flush to guarantee all in-flight PUTs finished.
        var ok = await vm.PersistSettingsAsync();
        Assert.True(ok);

        Assert.True(putCalls >= 1);
        Assert.False(serverSettings.ShowArrows);
        Assert.True(serverSettings.BestMoveOnly);
        Assert.True(serverSettings.CompactHint);
        Assert.True(serverSettings.BrilliantMode);
        Assert.True(serverSettings.DebugLog);
        Assert.Equal("light", serverSettings.Theme);
        Assert.Equal("en", serverSettings.Language);
        Assert.Equal("en", vm.L.Language);
        Assert.Contains("light", appliedThemes);
        Assert.Contains(true, miniWindowEvents);
        Assert.True(vm.IsMiniWindowOpen);

        // Independent mini window toggle does not break CompactHint setting.
        vm.ToggleMiniWindowCommand.Execute(null);
        Assert.False(vm.IsMiniWindowOpen);
        Assert.True(vm.CompactHint);
    }

    [Fact]
    public async Task OfflineChanges_SyncWhenBackendComesOnline()
    {
        var isOnline = false;
        var serverSettings = new KazakSettings();

        var handler = CreateMockBackendHandler(
            () => isOnline,
            () => serverSettings,
            updated => serverSettings = updated.Clone(),
            () => null);

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.Stopped);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        vm.BrilliantMode = true;
        var savedOffline = await vm.PersistSettingsAsync();
        Assert.False(savedOffline);
        Assert.True(vm.HasSettingsSyncMessage);

        isOnline = true;
        await vm.PollOnceAsync();

        Assert.True(serverSettings.BrilliantMode);
        Assert.False(vm.HasSettingsSyncMessage);
    }

    [Fact]
    public void DebugLog_CapturesBackendOutputBoundedAndClears()
    {
        var handler = new FakeHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        for (var i = 0; i < MainWindowViewModel.MaxLogLines + 10; i++)
        {
            pm.EmitOutput($"line-{i}");
        }

        Assert.Equal(MainWindowViewModel.MaxLogLines, vm.LogLines.Count);
        Assert.Equal("line-10", vm.LogLines[0]);
        Assert.True(vm.HasLogLines);

        vm.ClearLogCommand.Execute(null);
        Assert.Empty(vm.LogLines);
        Assert.False(vm.HasLogLines);
        Assert.Equal(string.Empty, vm.LogText);
    }

    [Fact]
    public async Task AttachedExternalBackend_DisablesStopCommand()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.AttachedExternal);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        await vm.PollOnceAsync();

        Assert.True(vm.IsAttachedExternal);
        Assert.False(vm.CanStartBackend);
        Assert.False(vm.CanStopBackend);
    }

    [Fact]
    public async Task EnginePresetsAndManualEdits_UpdatePresetAndDebouncePersist()
    {
        var serverSettings = new KazakSettings();
        var putCount = 0;

        var handler = CreateMockBackendHandler(
            () => true,
            () => serverSettings,
            updated =>
            {
                Interlocked.Increment(ref putCount);
                serverSettings = updated.Clone();
            },
            () => null);

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            engineDebounceDelay: TimeSpan.FromMilliseconds(40));

        await vm.PollOnceAsync();

        // Preset switching updates depth & moveTimeMs immediately and persists.
        vm.SelectEnginePresetCommand.Execute("deep");
        Assert.True(vm.IsPresetDeep);
        Assert.Equal(18, vm.EngineDepth);
        Assert.Equal(2000, vm.EngineMoveTimeMs);
        await vm.PersistSettingsAsync();
        Assert.Equal("deep", serverSettings.EnginePreset);
        Assert.Equal(18, serverSettings.EngineDepth);

        // Manual edit of Depth switches preset to "custom" and debounces rapid edits.
        var putsBefore = Volatile.Read(ref putCount);
        vm.EngineDepth = 15;
        vm.EngineDepth = 16;
        vm.EngineThreads = 6;
        vm.EngineHashMb = 512;
        Assert.True(vm.IsPresetCustom);
        Assert.Contains("6", vm.EngineSummaryText);
        Assert.Contains("512 MB", vm.EngineSummaryText);
        Assert.Contains("d16", vm.EngineSummaryText);

        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        while (Volatile.Read(ref putCount) < putsBefore + 1 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }
        Assert.True(Volatile.Read(ref putCount) >= putsBefore + 1);
        Assert.Equal("custom", serverSettings.EnginePreset);
        Assert.Equal(16, serverSettings.EngineDepth);
        Assert.Equal(6, serverSettings.EngineThreads);
        Assert.Equal(512, serverSettings.EngineHashMb);

        // Reset restores balanced defaults.
        vm.ResetEngineSettingsCommand.Execute(null);
        await vm.PersistSettingsAsync();
        Assert.True(vm.IsPresetBalanced);
        Assert.Equal(12, vm.EngineDepth);
        Assert.Equal(600, vm.EngineMoveTimeMs);
        Assert.Equal(256, vm.EngineHashMb);
        Assert.Equal("balanced", serverSettings.EnginePreset);
    }

    [Fact]
    public async Task PollOnceAsync_RefreshesExternalSettingsEvenWhenLatestReturns204()
    {
        // Regression test for QA Bug #3: external /api/settings edits must sync even while /api/analyze/latest returns 204.
        var serverSettings = new KazakSettings { Language = "vi", Theme = "dark", BrilliantMode = false, EnginePreset = "balanced" };
        var handler = CreateMockBackendHandler(
            () => true,
            () => serverSettings,
            updated => serverSettings = updated.Clone(),
            () => null);

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        // First poll loads initial remote settings (latest = 204).
        await vm.PollOnceAsync();
        Assert.Equal("vi", vm.Language);
        Assert.False(vm.BrilliantMode);

        // External client modifies /api/settings while latest still returns 204.
        serverSettings = new KazakSettings
        {
            Language = "en",
            Theme = "light",
            BrilliantMode = true,
            EnginePreset = "fast",
            EngineDepth = 10,
            EngineMoveTimeMs = 300,
            EngineThreads = 2,
            EngineHashMb = 128
        };

        await vm.PollOnceAsync();
        Assert.Equal("en", vm.Language);
        Assert.Equal("light", vm.Theme);
        Assert.True(vm.BrilliantMode);
        Assert.True(vm.IsPresetFast);
        Assert.Equal(10, vm.EngineDepth);
        Assert.Equal(2, vm.EngineThreads);
        Assert.Equal(128, vm.EngineHashMb);
    }

    [Fact]
    public void ApplyAnalysis_UpdatesOpeningAndClearsWhenNull()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b - - 0 1",
            Evaluation = 25,
            Classification = "Best",
            BestMoves = [new MoveInfo { Move = "g8f6", San = "Nf6", Score = -25, Depth = 14 }],
            Opening = new OpeningInfo { Eco = "c50", Name = "Italian Game", IsBookPosition = true, MatchedPly = 5 }
        });

        Assert.True(vm.HasOpening);
        Assert.True(vm.HasOpeningEco);
        Assert.Equal("C50", vm.OpeningEcoCode);
        Assert.Equal("Khai cuộc Ý (Italian Game)", vm.OpeningName);
        Assert.Equal("C50 · Khai cuộc Ý (Italian Game)", vm.OpeningDisplayText);
        Assert.True(vm.IsInOpeningBook);

        // Switching to English updates bilingual opening display immediately via OpeningLocalizer.
        vm.Language = "en";
        Assert.Equal("Italian Game", vm.OpeningName);
        Assert.Equal("C50 · Italian Game", vm.OpeningDisplayText);
        vm.Language = "vi";
        Assert.Equal("C50 · Khai cuộc Ý (Italian Game)", vm.OpeningDisplayText);

        // Out-of-book sticky opening
        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = "r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w - - 0 1",
            Evaluation = 15,
            Classification = "Good",
            BestMoves = [new MoveInfo { Move = "e1g1", San = "O-O", Score = 15, Depth = 14 }],
            Opening = new OpeningInfo { Eco = "C50", Name = "Italian Game", IsBookPosition = false, MatchedPly = 5 }
        });

        Assert.True(vm.HasOpening);
        Assert.False(vm.IsInOpeningBook);

        // Cleared when Opening is null
        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
            Evaluation = 0,
            Classification = "Unknown",
            BestMoves = [],
            Opening = null
        });

        Assert.False(vm.HasOpening);
        Assert.False(vm.HasOpeningEco);
        Assert.Equal(string.Empty, vm.OpeningDisplayText);
    }

    [Fact]
    public async Task GameReviewPanel_ToggleScopeSwitchAndResetWorkCleanly()
    {
        var currentReview = new GameReviewSummary
        {
            GameId = "game-current",
            UserMovesCount = 10,
            UserAccuracyPercent = 88.5,
            AverageCentipawnLoss = 24.2,
            Opening = new OpeningInfo { Eco = "B20", Name = "Sicilian Defense", IsBookPosition = false, MatchedPly = 2 },
            Counts = new MoveClassificationCounts { Brilliant = 1, Best = 5, Good = 2, Inaccuracy = 1, Mistake = 1, Blunder = 0 },
            KeyMoments =
            [
                new ReviewKeyMoment
                {
                    MoveIndex = 7,
                    Fen = "rnbqkbnr/pp1ppppp/8/2p5/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 0 2",
                    EvalAfterCp = -180,
                    DeltaCp = -175,
                    Classification = "Mistake",
                    SuggestedMove = "g1f3",
                    SuggestedSan = "Nf3"
                }
            ]
        };
        var lastReview = new GameReviewSummary
        {
            GameId = "game-last",
            IsCompleted = true,
            UserMovesCount = 18,
            UserAccuracyPercent = 91.2,
            AverageCentipawnLoss = 16.0,
            Counts = new MoveClassificationCounts { Best = 12, Good = 4, Inaccuracy = 2 }
        };

        var handler = CreateMockBackendHandler(
            () => true,
            () => new KazakSettings(),
            _ => { },
            () => null,
            getCurrentReview: () => currentReview,
            getLastReview: () => lastReview,
            onResetReview: () =>
            {
                currentReview = new GameReviewSummary { GameId = "game-fresh", UserMovesCount = 0 };
                return currentReview;
            });

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        Assert.False(vm.IsReviewPanelOpen);
        vm.ToggleReviewPanelCommand.Execute(null);
        Assert.True(vm.IsReviewPanelOpen);

        await vm.PollOnceAsync();
        Assert.True(vm.HasActiveReviewMoves);
        Assert.True(vm.IsReviewCurrentScope);
        Assert.True(vm.HasLastReview);
        Assert.Equal("88.5%", vm.ActiveReviewAccuracyText);
        Assert.Equal("24.2", vm.ActiveReviewAcplText);
        Assert.Equal("10", vm.ActiveReviewMovesCountText);
        Assert.Equal("B20", vm.ActiveReviewOpeningEco);
        Assert.Equal("Sicilian Defense", vm.ActiveReviewOpeningName);
        Assert.Single(vm.ActiveReviewKeyMoments);

        // Switch to Last Game tab
        vm.SelectReviewScopeCommand.Execute("last");
        Assert.True(vm.IsReviewLastScope);
        Assert.Equal("91.2%", vm.ActiveReviewAccuracyText);
        Assert.Equal("18", vm.ActiveReviewMovesCountText);

        // Copy FEN command
        vm.CopyFenCommand.Execute(currentReview.KeyMoments[0].Fen);
        Assert.Equal(currentReview.KeyMoments[0].Fen, vm.LastCopiedFen);

        // Reset review clears current game and switches back to current tab
        await vm.ResetReviewCommand.ExecuteAsync(null);
        Assert.True(vm.IsReviewCurrentScope);
        Assert.False(vm.HasActiveReviewMoves);
        Assert.Empty(vm.ActiveReviewKeyMoments);
    }

    [Fact]
    public async Task InitializeAsync_ProvisionsMissingStockfishBeforeStartingBackendAndSupportsRetry()
    {
        var shouldSucceed = false;
        var provisionCalls = 0;
        var provisioner = new FakeStockfishProvisioner(
            findExisting: _ => null,
            ensureProvisioned: (_, progress, _) =>
            {
                provisionCalls++;
                progress?.Report(new StockfishProvisionProgress("downloading", 50));
                if (!shouldSucceed)
                {
                    return Task.FromResult(new StockfishProvisionResult(false, null, false, "Network offline"));
                }

                progress?.Report(new StockfishProvisionProgress("ready", 100, "/data/Engine/stockfish"));
                return Task.FromResult(new StockfishProvisionResult(true, "/data/Engine/stockfish", WasDownloaded: true));
            });

        var handler = CreateMockBackendHandler(() => false, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.Stopped);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = true },
            api,
            pm,
            stockfishProvisioner: provisioner);

        // First attempt fails -> error banner visible, backend not started.
        await vm.InitializeAsync();
        Assert.Equal(1, provisionCalls);
        Assert.True(vm.HasProvisioningError);
        Assert.True(vm.ShowProvisioningBanner);
        Assert.Equal("Network offline", vm.ProvisioningErrorText);
        Assert.Equal(BackendProcessState.Stopped, pm.State);

        // Retry succeeds -> error cleared, backend started.
        shouldSucceed = true;
        await vm.RetryProvisionStockfishCommand.ExecuteAsync(null);
        Assert.Equal(2, provisionCalls);
        Assert.False(vm.HasProvisioningError);
        Assert.False(vm.IsProvisioningStockfish);
        Assert.False(vm.ShowProvisioningBanner);
        Assert.Equal(BackendProcessState.RunningOwned, pm.State);
    }

    [Fact]
    public async Task ExtensionOnboardingCommands_OpenFolderAndCopyExtensionsUrl()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "kazak-vm-ext-" + Guid.NewGuid().ToString("N"));
        var extDir = Path.Combine(tempRoot, "chrome-extension");
        Directory.CreateDirectory(extDir);

        try
        {
            string? openedFolder = null;
            string? copiedText = null;

            var handler = CreateMockBackendHandler(() => false, () => new KazakSettings(), _ => { }, () => null);
            using var api = new KazakApiClient("http://localhost:5102", handler);
            using var pm = new FakeBackendProcessManager(BackendProcessState.Stopped);
            using var vm = new MainWindowViewModel(
                new AppStartupOptions { RepoRoot = tempRoot, BackendUrl = "http://localhost:5102", AutoStartBackend = false },
                api,
                pm,
                openFolder: path => openedFolder = path,
                copyToClipboard: text =>
                {
                    copiedText = text;
                    return Task.CompletedTask;
                });

            Assert.True(vm.ShowExtensionOnboarding);

            vm.OpenExtensionFolderCommand.Execute(null);
            Assert.Equal(extDir, openedFolder);

            await vm.CopyExtensionsUrlCommand.ExecuteAsync(null);
            Assert.Equal(MainWindowViewModel.ChromeExtensionsUrl, copiedText);
            Assert.True(vm.ExtensionUrlCopied);
            Assert.True(vm.HasExtensionActionNotice);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    [Fact]
    public async Task ConnectionStatusPanel_CollapsesToHeaderReadyWhenAllGreenAndExpandsOnIssue()
    {
        var isOnline = true;
        var isStockfishAlive = true;
        var isExtensionConnected = true;

        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            if (!isOnline)
                throw new HttpRequestException("Simulated offline");

            if (req.RequestUri!.AbsolutePath == "/api/analyze/status")
            {
                return Task.FromResult(JsonResponse(new BackendStatusResponse
                {
                    StockfishAlive = isStockfishAlive,
                    Extension = new ExtensionStatus { Connected = isExtensionConnected, LastSeenUtc = DateTime.UtcNow }
                }));
            }

            if (req.RequestUri.AbsolutePath == "/api/settings")
                return Task.FromResult(JsonResponse(new KazakSettings()));

            if (req.RequestUri.AbsolutePath == "/api/analyze/latest")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        // 1. All green -> collapses to single-line header "Sẵn sàng" / "Ready"
        await vm.PollOnceAsync();
        Assert.True(vm.IsAllSystemsReady);
        Assert.False(vm.HasConnectionIssue);
        Assert.False(vm.ShowConnectionStatusPanel);
        Assert.True(vm.IsHeaderStatusReady);
        Assert.False(vm.IsHeaderStatusWarning);
        Assert.False(vm.IsHeaderStatusError);
        Assert.Equal("Sẵn sàng", vm.HeaderStatusText);

        vm.L.Language = "en";
        Assert.Equal("Ready", vm.HeaderStatusText);
        vm.L.Language = "vi";

        // 2. Extension disconnected -> warning state & panel expands
        isExtensionConnected = false;
        await vm.PollOnceAsync();
        Assert.False(vm.IsAllSystemsReady);
        Assert.True(vm.HasConnectionIssue);
        Assert.True(vm.ShowConnectionStatusPanel);
        Assert.True(vm.IsHeaderStatusWarning);
        Assert.False(vm.IsHeaderStatusError);

        // 3. Stockfish dead -> error state & panel remains expanded
        isExtensionConnected = true;
        isStockfishAlive = false;
        await vm.PollOnceAsync();
        Assert.False(vm.IsAllSystemsReady);
        Assert.True(vm.ShowConnectionStatusPanel);
        Assert.True(vm.IsHeaderStatusError);

        // 4. Backend offline -> error state & panel remains expanded
        isOnline = false;
        await vm.PollOnceAsync();
        Assert.False(vm.IsAllSystemsReady);
        Assert.True(vm.ShowConnectionStatusPanel);
        Assert.True(vm.IsHeaderStatusError);

        // 5. All recovered -> collapses back automatically
        isOnline = true;
        isStockfishAlive = true;
        isExtensionConnected = true;
        await vm.PollOnceAsync();
        Assert.True(vm.IsAllSystemsReady);
        Assert.False(vm.ShowConnectionStatusPanel);
        Assert.True(vm.IsHeaderStatusReady);
    }

    [Fact]
    public void AdvancedSection_DefaultsCollapsedAndExposesTechnicalTelemetry()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        Assert.False(vm.IsAdvancedExpanded);
        Assert.Equal("▸", vm.AdvancedExpandChevron);
        Assert.Equal("—", vm.CurrentDepthBadgeText);
        Assert.Equal("MultiPV 3", vm.ActiveMultiPvText);

        vm.ToggleAdvancedCommand.Execute(null);
        Assert.True(vm.IsAdvancedExpanded);
        Assert.Equal("▾", vm.AdvancedExpandChevron);

        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1",
            Evaluation = 20,
            Classification = "Best",
            BestMoves = [new MoveInfo { Move = "e7e5", San = "e5", Score = -20, Depth = 16 }]
        });
        Assert.Equal("d16", vm.CurrentDepthBadgeText);

        vm.BrilliantMode = true;
        Assert.Equal("MultiPV 5", vm.ActiveMultiPvText);
    }

    [Fact]
    public void MainScreenCopy_NeverLeaksTechnicalJargonOutsideAdvanced()
    {
        string[] primaryVisibleKeys =
        [
            "HeaderStatusReady",
            "HeaderStatusStarting",
            "HeaderStatusWaitingExtension",
            "HeaderStatusOffline",
            "HeaderStatusError",
            "StatusServiceLabel",
            "BtnStartService",
            "ConnectionIssueTitle",
            "ConnectionIssueStartingDesc",
            "ConnectionIssueOfflineDesc",
            "ConnectionIssueEngineDesc",
            "ConnectionIssueExtensionDesc",
            "SectionEval",
            "SectionSettings",
            "ToggleShowArrows",
            "ToggleShowArrowsDesc",
            "ToggleBestMoveOnly",
            "ToggleBestMoveOnlyDesc",
            "ToggleCompactHint",
            "ToggleCompactHintDesc",
            "ToggleBrilliantMode",
            "ToggleBrilliantModeDesc",
            "SettingsSyncOffline",
            "SettingsSyncError",
            "SectionAdvanced",
            "AdvancedSubtitle",
            "BtnResetToUpdate",
            "ResetToUpdateTooltip",
            "UpdateStatusUpToDate",
            "UpdateStatusAvailable",
            "UpdateStatusDownloading",
            "UpdateStatusLaunching",
            "TopLinesHeader",
            "TabLive",
            "TabReviewBoard",
            "TabSavedGames",
            "TabLiveTooltip",
            "TabReviewBoardTooltip",
            "TabSavedGamesTooltip",
            "ReviewBoardPlaceholderTitle",
            "ReviewBoardPlaceholderDesc",
            "SavedGamesPlaceholderTitle",
            "SavedGamesPlaceholderDesc",
            "ToggleBulletMode",
            "ToggleBulletModeDesc",
            "BtnLaunchKazakBrowser",
            "LaunchKazakBrowserTooltip",
            "ExtensionOutdatedBadge",
            "ExtensionOutdatedNotice",
            "SectionSkillProfile",
            "SkillProfileSubtitle",
            "SkillProfileBeginner",
            "SkillProfileClub",
            "SkillProfileMaster",
            "SkillProfileGm",
            "SkillProfileMax",
            "ToggleShowThreatArrow",
            "ToggleShowThreatArrowDesc",
            "PolicySuspendedBulletMode",
            "PolicySuspendedArrowsOff",
            "PolicySuspendedRetryMistake",
            "PolicySuspendedSkillProfile",
            "PolicySuspendedBulletAndArrowsOff"
        ];

        string[] forbiddenTerms = ["localhost", "backend", "multipv", "d16", "uci_elo", "skill level", "threads", "hash"];

        foreach (var dict in new[] { LocalizationService.Vietnamese, LocalizationService.English })
        {
            foreach (var key in primaryVisibleKeys)
            {
                Assert.True(dict.TryGetValue(key, out var text), $"Missing key '{key}'");
                foreach (var term in forbiddenTerms)
                {
                    Assert.DoesNotContain(term, text!, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void ConnectionIssuePanel_ShowsStartingCopyAndAvoidsDuplicateProvisioningErrorBanner()
    {
        var handler = CreateMockBackendHandler(() => false, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.Starting);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        Assert.True(vm.IsHeaderStatusWarning);
        Assert.False(vm.IsHeaderStatusError);
        Assert.Equal(vm.L["ConnectionIssueStartingDesc"], vm.ConnectionIssueSummaryText);
        Assert.True(vm.ShowConnectionStatusPanel);

        // When Stockfish provisioning fails, ShowProvisioningBanner handles error recovery without stacking a duplicate alert card
        vm.HasProvisioningError = true;
        Assert.True(vm.ShowProvisioningBanner);
        Assert.False(vm.ShowConnectionStatusPanel);
        Assert.True(vm.IsHeaderStatusError);

        // Clearing provisioning error restores connection issue visibility if still offline
        vm.HasProvisioningError = false;
        Assert.False(vm.ShowProvisioningBanner);
        Assert.True(vm.ShowConnectionStatusPanel);
    }

    [Fact]
    public async Task ResetToUpdateCommand_DownloadsStopsBackendLaunchesInstallerAndRequestsShutdown()
    {
        var launchedInstaller = string.Empty;
        var shutdownRequested = false;

        var updater = new FakeAppUpdaterService(
            currentVersion: "1.5.0",
            isWindows: true,
            checkForUpdate: _ => Task.FromResult(new UpdateCheckResult(
                Success: true,
                IsUpdateAvailable: true,
                CurrentVersion: "1.5.0",
                LatestVersion: "1.6.0",
                AssetName: "kazak-Setup-v1.6.0-win-x64.exe",
                DownloadUrl: "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe")),
            downloadInstaller: (_, progress, _) =>
            {
                progress?.Report(50);
                progress?.Report(100);
                return Task.FromResult(new UpdateDownloadResult(true, @"C:\Temp\kazak-Setup-v1.6.0-win-x64.exe"));
            },
            launchInstaller: path =>
            {
                launchedInstaller = path;
                return true;
            });

        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: updater,
            requestAppShutdown: () => shutdownRequested = true);

        Assert.Equal("v1.5.0", vm.CurrentAppVersionText);
        await vm.ResetToUpdateCommand.ExecuteAsync(null);

        Assert.True(vm.IsUpdateAvailable);
        Assert.Equal("1.6.0", vm.AvailableUpdateVersion);
        Assert.Equal(BackendProcessState.Stopped, pm.State);
        Assert.Equal(@"C:\Temp\kazak-Setup-v1.6.0-win-x64.exe", launchedInstaller);
        Assert.True(shutdownRequested);
        Assert.False(vm.HasUpdateError);
    }

    [Fact]
    public async Task ResetToUpdateCommand_UpToDateAndErrorAndNonWindowsFallbackWorkSafely()
    {
        var shutdownRequested = false;
        string? openedReleaseUrl = null;
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);

        // 1. Up to date -> no shutdown, backend untouched
        using (var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned))
        using (var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.0",
                isWindows: true,
                checkForUpdate: _ => Task.FromResult(new UpdateCheckResult(true, false, "1.5.0", "1.5.0"))),
            requestAppShutdown: () => shutdownRequested = true))
        {
            await vm.ResetToUpdateCommand.ExecuteAsync(null);
            Assert.True(vm.IsUpToDate);
            Assert.False(vm.IsUpdateAvailable);
            Assert.False(vm.HasUpdateError);
            Assert.Equal(BackendProcessState.RunningOwned, pm.State);
            Assert.False(shutdownRequested);
        }

        // 2. Download failure -> error shown, backend stays running, no shutdown
        using (var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned))
        using (var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.0",
                isWindows: true,
                checkForUpdate: _ => Task.FromResult(new UpdateCheckResult(
                    true, true, "1.5.0", "1.6.0", "kazak-Setup-v1.6.0-win-x64.exe",
                    "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe")),
                downloadInstaller: (_, _, _) => Task.FromResult(new UpdateDownloadResult(false, ErrorMessage: "Connection reset"))),
            requestAppShutdown: () => shutdownRequested = true))
        {
            await vm.ResetToUpdateCommand.ExecuteAsync(null);
            Assert.True(vm.HasUpdateError);
            Assert.Contains("Connection reset", vm.UpdateStatusText);
            Assert.Equal(BackendProcessState.RunningOwned, pm.State);
            Assert.False(shutdownRequested);
        }

        // 3. Non-Windows platform -> opens GitHub release URL instead of attempting .exe download
        using (var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned))
        using (var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.0",
                isWindows: false,
                checkForUpdate: _ => Task.FromResult(new UpdateCheckResult(
                    true, true, "1.5.0", "1.6.0",
                    ReleaseNotesUrl: "https://github.com/Nhanduc2912/kazak/releases/tag/v1.6.0")),
                openReleasesPage: url =>
                {
                    openedReleaseUrl = url;
                    return true;
                }),
            requestAppShutdown: () => shutdownRequested = true))
        {
            await vm.ResetToUpdateCommand.ExecuteAsync(null);
            Assert.True(vm.HasOpenedReleasePage);
            Assert.Equal("https://github.com/Nhanduc2912/kazak/releases/tag/v1.6.0", openedReleaseUrl);
            Assert.False(shutdownRequested);
        }
    }

    [Fact]
    public async Task CheckForUpdatesSilentlyAsync_HighlightsButtonOnNewReleaseAndStaysSilentOnFailure()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);

        using (var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.0",
                isWindows: true,
                checkForUpdate: _ => Task.FromResult(new UpdateCheckResult(true, true, "1.5.0", "1.7.0")))))
        {
            await vm.CheckForUpdatesSilentlyAsync();
            Assert.True(vm.IsUpdateAvailable);
            Assert.Contains("v1.7.0", vm.UpdateButtonText);
            Assert.False(vm.HasUpdateError);
        }

        // Failure stays silent (no error displayed on startup)
        using (var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.0",
                isWindows: true,
                checkForUpdate: _ => Task.FromResult(new UpdateCheckResult(false, false, "1.5.0", ErrorMessage: "Offline")))))
        {
            await vm.CheckForUpdatesSilentlyAsync();
            Assert.False(vm.IsUpdateAvailable);
            Assert.False(vm.HasUpdateError);
            Assert.Equal(string.Empty, vm.UpdateStatusText);
        }
    }

    [Fact]
    public async Task ResetToUpdateCommand_PreemptsInFlightSilentCheckInsteadOfDroppingClick()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);

        var silentCheckStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkCalls = 0;

        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.0",
                isWindows: true,
                checkForUpdate: async ct =>
                {
                    var callNum = Interlocked.Increment(ref checkCalls);
                    if (callNum == 1)
                    {
                        silentCheckStarted.TrySetResult();
                        await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    }
                    return new UpdateCheckResult(true, false, "1.5.0", "1.5.0");
                }));

        var silentTask = vm.CheckForUpdatesSilentlyAsync();
        await silentCheckStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // User explicitly clicks "Reset to update" while the background silent check is still awaiting GitHub API.
        await vm.ResetToUpdateCommand.ExecuteAsync(null);
        await silentTask;

        Assert.Equal(2, checkCalls);
        Assert.True(vm.IsUpToDate);
        Assert.False(vm.HasUpdateError);
    }

    [Fact]
    public async Task Dispose_WhileSilentUpdateCheckIsInFlight_CancelsCleanlyWithoutThrowing()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);

        var checkStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.0",
                isWindows: true,
                checkForUpdate: async ct =>
                {
                    checkStarted.TrySetResult();
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    return new UpdateCheckResult(true, false, "1.5.0", "1.5.0");
                }));

        var silentTask = vm.CheckForUpdatesSilentlyAsync();
        await checkStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        vm.Dispose();
        await silentTask.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task ResetToUpdateButton_OnlyVisibleWhenUpdateAvailableOrInProgress()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);

        var hasNewRelease = false;
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(
                currentVersion: "1.5.1",
                isWindows: true,
                checkForUpdate: _ => Task.FromResult(hasNewRelease
                    ? new UpdateCheckResult(
                        Success: true,
                        IsUpdateAvailable: true,
                        CurrentVersion: "1.5.1",
                        LatestVersion: "1.6.0",
                        AssetName: "kazak-Setup-v1.6.0-win-x64.exe",
                        DownloadUrl: "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe")
                    : new UpdateCheckResult(true, false, "1.5.1", "1.5.1"))));

        // Hidden by default and when up to date
        Assert.False(vm.ShowUpdateActionButton);
        await vm.CheckForUpdatesSilentlyAsync();
        Assert.False(vm.ShowUpdateActionButton);

        // Visible once a newer release is detected
        hasNewRelease = true;
        await vm.CheckForUpdatesSilentlyAsync();
        Assert.True(vm.IsUpdateAvailable);
        Assert.True(vm.ShowUpdateActionButton);
        Assert.Contains("v1.6.0", vm.UpdateButtonText);
    }

    [Fact]
    public void WorkspaceTabs_SwitchCleanlyWithoutDroppingSignalROrLiveAnalysisOrSettings()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var hub = new ViewModelToggleFuzzTests.FakeHubClient();
        hub.SetConnected(true);

        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            hubClient: hub);

        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1",
            Evaluation = 45,
            Classification = "Best",
            BestMoves = [new MoveInfo { Move = "e7e5", San = "e5", Score = -45, Depth = 16 }]
        });
        var revBefore = vm.SettingsRevision;

        Assert.Equal(WorkspaceTab.Live, vm.ActiveTab);
        Assert.True(vm.IsLiveTab);
        Assert.False(vm.HasReviewBoardContent);
        Assert.False(vm.HasSavedGamesContent);

        vm.IsReviewTabVisible = true;
        vm.SelectWorkspaceTabCommand.Execute("ReviewBoard");
        Assert.Equal(WorkspaceTab.ReviewBoard, vm.ActiveTab);
        Assert.True(vm.IsReviewBoardTab);
        Assert.True(vm.IsSignalRConnected);
        Assert.True(vm.HasAnalysis);
        Assert.Equal(revBefore, vm.SettingsRevision);

        vm.SelectWorkspaceTabCommand.Execute("SavedGames");
        Assert.Equal(WorkspaceTab.SavedGames, vm.ActiveTab);
        Assert.True(vm.IsSavedGamesTab);
        Assert.True(vm.IsSignalRConnected);
        Assert.True(vm.HasAnalysis);
        Assert.Equal(revBefore, vm.SettingsRevision);

        // Plug-in host slots for P6/P7 toggle Has*Content cleanly.
        vm.ReviewBoardContent = new object();
        vm.SavedGamesContent = new object();
        Assert.True(vm.HasReviewBoardContent);
        Assert.True(vm.HasSavedGamesContent);

        vm.SelectWorkspaceTabCommand.Execute(WorkspaceTab.Live);
        Assert.True(vm.IsLiveTab);
        Assert.True(vm.IsSignalRConnected);
        Assert.Equal(revBefore, vm.SettingsRevision);
    }

    [Fact]
    public void ApplyAnalysis_BlackToMove_DoesNotDoubleNegateWhitePerspectiveEvaluation()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        // Matches BrainBackend AnalysisController contract:
        // Evaluation is already White-perspective (+13), while BestMoves[i].Score is active-side perspective (-13 for Black).
        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3",
            Evaluation = 13,
            Classification = "Best",
            BestMoves =
            [
                new MoveInfo { Move = "f8c5", San = "Bc5", Score = -13, Depth = 10 },
                new MoveInfo { Move = "g8f6", San = "Nf6", Score = -27, Depth = 10 }
            ]
        });

        Assert.Equal("+0.13", vm.EvalScoreText);
        Assert.Equal("+0.13", vm.TopPvLines[0].ScoreText);
        Assert.Equal("+0.27", vm.TopPvLines[1].ScoreText);
        Assert.True(vm.WhiteAdvantagePercent > 50.0);
    }

    [Fact]
    public void SignalRHubClient_AdaptivePollingSwitchesBetween3000msAnd750msAndHandlesPushEvents()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var hub = new ViewModelToggleFuzzTests.FakeHubClient();

        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            hubClient: hub);

        // Disconnected -> 750ms fallback polling
        Assert.False(vm.IsSignalRConnected);
        Assert.Equal(TimeSpan.FromMilliseconds(750), vm.ActivePollInterval);

        // Connected -> 3000ms lightweight heartbeat
        hub.SetConnected(true);
        Assert.True(vm.IsSignalRConnected);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), vm.ActivePollInterval);

        // Push analysis & review summary via SignalR
        hub.EmitAnalysis(new AnalysisResult
        {
            Fen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3",
            Evaluation = 110,
            Classification = "Best",
            ThreatMove = "g8f6",
            BestMoves = [new MoveInfo { Move = "g8f6", San = "Nf6", Score = -110, Depth = 18 }],
            Opening = new OpeningInfo { Eco = "C50", Name = "Italian Game", IsBookPosition = true, MatchedPly = 5 }
        });
        Assert.True(vm.HasAnalysis);
        Assert.Equal("g8 → f6", vm.BestMoveHintText);
        Assert.Equal("g8 → f6", vm.ThreatMoveText);
        Assert.False(vm.ShowThreatMoveBadge); // ShowArrows & ShowThreatArrow are false by default
        vm.ShowArrows = true;
        vm.ShowThreatArrow = true;
        Assert.True(vm.ShowThreatMoveBadge);

        hub.EmitReviewSummary(new GameReviewSummary
        {
            GameId = "live-sr-1",
            UserMovesCount = 6,
            UserAccuracyPercent = 92.4,
            AverageCentipawnLoss = 15.2
        });
        Assert.Equal("92.4%", vm.ActiveReviewAccuracyText);
        Assert.Equal("6", vm.ReviewBadgeCountText);

        // Disconnected again -> immediate fallback to 750ms
        hub.SetConnected(false);
        Assert.False(vm.IsSignalRConnected);
        Assert.Equal(TimeSpan.FromMilliseconds(750), vm.ActivePollInterval);
    }

    [Fact]
    public async Task LaunchKazakBrowserAndExtensionOutdated_WorkWithInFlightGuard()
    {
        var extVersion = "1.4.0";
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/analyze/status")
            {
                return Task.FromResult(JsonResponse(new BackendStatusResponse
                {
                    StockfishAlive = true,
                    Extension = new ExtensionStatus { Connected = true, Version = extVersion }
                }));
            }
            if (req.RequestUri.AbsolutePath == "/api/settings")
                return Task.FromResult(JsonResponse(new KazakSettings()));
            if (req.RequestUri.AbsolutePath == "/api/analyze/latest")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var launchCalls = 0;
        var launchGate = new TaskCompletionSource<BrowserLaunchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var browserLauncher = new FakeBrowserLauncher(
            onLaunch: () =>
            {
                Interlocked.Increment(ref launchCalls);
                return launchGate.Task.GetAwaiter().GetResult();
            });

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            appUpdater: new FakeAppUpdaterService(currentVersion: "1.5.1"),
            browserLauncher: browserLauncher);

        // Outdated extension detected on status poll
        await vm.PollOnceAsync();
        Assert.Equal("1.4.0", vm.ConnectedExtensionVersion);
        Assert.True(vm.IsExtensionOutdated);

        // Updated extension clears outdated warning
        extVersion = "1.5.1";
        await vm.PollOnceAsync();
        Assert.False(vm.IsExtensionOutdated);

        // Concurrent double-click on LaunchKazakBrowserCommand executes only once due to in-flight guard
        var first = vm.LaunchKazakBrowserCommand.ExecuteAsync(null);
        var second = vm.LaunchKazakBrowserCommand.ExecuteAsync(null);
        launchGate.TrySetResult(new BrowserLaunchResult(true, BrowserName: "Google Chrome"));
        await Task.WhenAll(first, second);

        Assert.Equal(1, launchCalls);
        Assert.False(vm.IsLaunchingBrowser);
        Assert.True(vm.HasBrowserLaunchStatusMessage);
        Assert.False(vm.IsBrowserLaunchError);
        Assert.Contains("Google Chrome", vm.BrowserLaunchStatusMessage);
    }

    [Fact]
    public async Task ApplyBackendPortCommand_ValidatesPortUpdatesApiClientUrlAndReconnectsSignalR()
    {
        var savedSettings = new KazakSettings();
        var handler = CreateMockBackendHandler(() => true, () => savedSettings, s => savedSettings = s.Clone(), () => null);
        using var api = new KazakApiClient("http://localhost:5000", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var hub = new ViewModelToggleFuzzTests.FakeHubClient();

        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5000", AutoStartBackend = false },
            api,
            pm,
            hubClient: hub);

        // Invalid port rejected without changing URL
        vm.BackendPortText = "80";
        await vm.ApplyBackendPortCommand.ExecuteAsync(null);
        Assert.True(vm.IsBackendPortError);
        Assert.Equal("http://localhost:5000", vm.BackendUrl);
        Assert.Equal(0, hub.ReconnectCalls);

        // Valid custom port updates API client base URL, persists setting, and reconnects SignalR
        vm.BackendPortText = "5155";
        await vm.ApplyBackendPortCommand.ExecuteAsync(null);
        Assert.False(vm.IsBackendPortError);
        Assert.Equal(5155, vm.BackendPort);
        Assert.Equal("http://localhost:5155", vm.BackendUrl);
        Assert.Equal(new Uri("http://localhost:5155/"), api.BaseAddress);
        Assert.Equal(1, hub.ReconnectCalls);
        Assert.Equal("http://localhost:5155/chessHub", hub.CurrentHubUrl);
        Assert.Equal(5155, savedSettings.BackendPort);
    }

    private sealed class FakeBrowserLauncher : IBrowserLauncherService
    {
        private readonly Func<BrowserLaunchResult> _onLaunch;

        public FakeBrowserLauncher(Func<BrowserLaunchResult> onLaunch)
        {
            _onLaunch = onLaunch;
        }

        public DetectedBrowser? DetectBrowser() => new("Google Chrome", "chrome.exe");
        public DetectedBrowser? DetectDefaultBrowser() => new("Google Chrome", "chrome.exe", IsDefault: true);
        public IReadOnlyList<DetectedBrowser> DetectAllBrowsers() => [new("Google Chrome", "chrome.exe", IsDefault: true)];
        public IReadOnlyList<DetectedBrowserProfile> DetectProfiles(DetectedBrowser? browser) =>
            [new(BrowserLauncherService.IsolatedProfileId, BrowserLauncherService.IsolatedProfileDisplayName, Path.GetTempPath(), IsIsolatedKazakProfile: true)];
        public BrowserExtensionDiagnostics InspectExtensionStatus(
            DetectedBrowser? browser,
            DetectedBrowserProfile? profile,
            string? appRoot,
            bool isExtensionConnectedLive,
            string? liveExtensionVersion,
            string appVersion) =>
            new(true, appVersion, true, true, appVersion, false, isExtensionConnectedLive, liveExtensionVersion,
                isExtensionConnectedLive ? "connected" : "waiting_chess_tab", browser?.ExtensionsUrl ?? "chrome://extensions/");
        public string ResolveProfileDirectory() => Path.GetTempPath();
        public string? ResolveExtensionDirectory(string? appRoot = null) => appRoot;
        public System.Diagnostics.ProcessStartInfo BuildLaunchStartInfo(string browserPath, string profileDir, string extensionDir, string? startUrl = null) => new(browserPath);
        public System.Diagnostics.ProcessStartInfo BuildUserProfileLaunchStartInfo(string browserPath, string profileId, string? startUrl = null) => new(browserPath);
        public BrowserLaunchResult LaunchIsolatedBrowser(string? appRoot = null, string? startUrl = null) => _onLaunch();
        public BrowserLaunchResult LaunchBrowser(DetectedBrowser browser, DetectedBrowserProfile? profile = null, string? appRoot = null, string? startUrl = null) => _onLaunch();
        public bool IsExtensionOutdated(string? extensionVersion, string appVersion) =>
            !string.IsNullOrWhiteSpace(extensionVersion) && AppUpdaterService.IsNewerVersion(extensionVersion, appVersion);
        public bool TryOpenPlayerProfile(string? profileUrl) => true;
    }

    private static FakeHttpMessageHandler CreateMockBackendHandler(
        Func<bool> isOnline,
        Func<KazakSettings> getSettings,
        Action<KazakSettings> setSettings,
        Func<AnalysisResult?> getLatest,
        Func<GameReviewSummary?>? getCurrentReview = null,
        Func<GameReviewSummary?>? getLastReview = null,
        Func<GameReviewSummary>? onResetReview = null)
    {
        return new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (!isOnline())
                throw new HttpRequestException("Simulated offline backend");

            if (req.RequestUri!.AbsolutePath == "/api/analyze/status")
            {
                var status = new BackendStatusResponse
                {
                    StockfishAlive = true,
                    CacheEntries = 3,
                    Extension = new ExtensionStatus { Connected = true, LastSeenUtc = DateTime.UtcNow }
                };
                return JsonResponse(status);
            }

            if (req.RequestUri.AbsolutePath == "/api/settings")
            {
                if (req.Method == HttpMethod.Get)
                    return JsonResponse(getSettings());

                if (req.Method == HttpMethod.Put)
                {
                    var body = await req.Content!.ReadAsStringAsync(ct);
                    var parsed = JsonSerializer.Deserialize<KazakSettings>(body, JsonOptions)!;
                    setSettings(parsed);
                    return JsonResponse(parsed);
                }
            }

            if (req.RequestUri.AbsolutePath == "/api/analyze/latest")
            {
                var latest = getLatest();
                if (latest == null)
                    return new HttpResponseMessage(HttpStatusCode.NoContent);

                return JsonResponse(latest);
            }

            if (req.RequestUri.AbsolutePath == "/api/review/current")
            {
                var rev = getCurrentReview?.Invoke() ?? new GameReviewSummary();
                return JsonResponse(rev);
            }

            if (req.RequestUri.AbsolutePath == "/api/review/last")
            {
                var last = getLastReview?.Invoke();
                if (last == null)
                    return new HttpResponseMessage(HttpStatusCode.NoContent);

                return JsonResponse(last);
            }

            if (req.RequestUri.AbsolutePath == "/api/review/reset" && req.Method == HttpMethod.Post)
            {
                var fresh = onResetReview?.Invoke() ?? new GameReviewSummary();
                return JsonResponse(fresh);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
    }

    private static HttpResponseMessage JsonResponse<T>(T value) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json")
        };

    private sealed class FakeBackendProcessManager : IBackendProcessManager
    {
        public FakeBackendProcessManager(BackendProcessState initialState)
        {
            State = initialState;
        }

        public BackendProcessState State { get; private set; }
        public int? OwnedPid => State == BackendProcessState.RunningOwned ? 12345 : null;
        public bool CanStart => State == BackendProcessState.Stopped;
        public bool CanStop => State == BackendProcessState.RunningOwned;

        public event Action<BackendProcessState>? StateChanged;
        public event Action<string>? OutputReceived;

        public Task<BackendProcessState> StartOrAttachAsync(CancellationToken cancellationToken = default)
        {
            State = BackendProcessState.RunningOwned;
            StateChanged?.Invoke(State);
            return Task.FromResult(State);
        }

        public Task StopOwnedAsync(CancellationToken cancellationToken = default)
        {
            if (State == BackendProcessState.RunningOwned)
            {
                State = BackendProcessState.Stopped;
                StateChanged?.Invoke(State);
            }
            return Task.CompletedTask;
        }

        public void MarkExternalReachability(bool isReachable) { }
        public void EmitOutput(string line) => OutputReceived?.Invoke(line);
        public void Dispose() { }
    }

    private sealed class FakeStockfishProvisioner : IStockfishProvisioner
    {
        private readonly Func<string, string?> _findExisting;
        private readonly Func<string, IProgress<StockfishProvisionProgress>?, CancellationToken, Task<StockfishProvisionResult>> _ensureProvisioned;

        public FakeStockfishProvisioner(
            Func<string, string?> findExisting,
            Func<string, IProgress<StockfishProvisionProgress>?, CancellationToken, Task<StockfishProvisionResult>> ensureProvisioned)
        {
            _findExisting = findExisting;
            _ensureProvisioned = ensureProvisioned;
        }

        public string GetUserDataDirectory() => Path.GetTempPath();
        public string? FindExistingBinary(string appRoot) => _findExisting(appRoot);
        public Task<StockfishProvisionResult> EnsureProvisionedAsync(
            string appRoot,
            IProgress<StockfishProvisionProgress>? progress = null,
            CancellationToken cancellationToken = default)
            => _ensureProvisioned(appRoot, progress, cancellationToken);
    }

    private sealed class FakeAppUpdaterService : IAppUpdaterService
    {
        private readonly Func<CancellationToken, Task<UpdateCheckResult>> _checkForUpdate;
        private readonly Func<UpdateCheckResult, IProgress<double>?, CancellationToken, Task<UpdateDownloadResult>> _downloadInstaller;
        private readonly Func<string, bool> _launchInstaller;
        private readonly Func<string?, bool> _openReleasesPage;

        public FakeAppUpdaterService(
            string currentVersion = "1.5.0",
            bool isWindows = true,
            Func<CancellationToken, Task<UpdateCheckResult>>? checkForUpdate = null,
            Func<UpdateCheckResult, IProgress<double>?, CancellationToken, Task<UpdateDownloadResult>>? downloadInstaller = null,
            Func<string, bool>? launchInstaller = null,
            Func<string?, bool>? openReleasesPage = null)
        {
            CurrentVersion = currentVersion;
            IsWindowsPlatform = isWindows;
            _checkForUpdate = checkForUpdate ?? (_ => Task.FromResult(new UpdateCheckResult(true, false, currentVersion, currentVersion)));
            _downloadInstaller = downloadInstaller ?? ((_, _, _) => Task.FromResult(new UpdateDownloadResult(false, ErrorMessage: "Not configured")));
            _launchInstaller = launchInstaller ?? (_ => true);
            _openReleasesPage = openReleasesPage ?? (_ => true);
        }

        public string CurrentVersion { get; }
        public bool IsWindowsPlatform { get; }

        public Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default)
            => _checkForUpdate(cancellationToken);

        public Task<UpdateDownloadResult> DownloadInstallerAsync(
            UpdateCheckResult update,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
            => _downloadInstaller(update, progress, cancellationToken);

        public bool LaunchInstallerInPlace(string installerPath)
            => _launchInstaller(installerPath);

        public bool OpenReleasesPage(string? url = null)
            => _openReleasesPage(url);
    }
}
