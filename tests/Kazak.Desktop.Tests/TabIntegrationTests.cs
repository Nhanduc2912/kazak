using System.Net;
using System.Text;
using System.Text.Json;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;
using Kazak.Desktop.Views.Controls;

namespace Kazak.Desktop.Tests;

public sealed class TabIntegrationTests
{
    private const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string AfterE4Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string AfterE5Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2";
    private const string AfterQh5Fen = "rnbqkbnr/pppp1ppp/8/4p2Q/4P3/8/PPPP1PPP/RNB1KBNR b KQkq - 1 2";
    private const string LiveFen = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task SavedGames_OpenGameRequested_SwitchesToReviewBoardLoadsGameAndPreservesLiveTabState()
    {
        var gameDetail = CreateSampleGameDetail("game-101", "MagnusCarlsen", "Hikaru");
        using var harness = new ThreeTabHarness(
            archivedGames: [gameDetail.Summary],
            gameDetails: new Dictionary<string, ArchivedGameDetailDto> { ["game-101"] = gameDetail });

        harness.Hub.SetConnected(true);

        // Prime Tab 1 (Live) with active analysis and user settings.
        var vm = harness.ViewModel;
        vm.BrilliantMode = true;
        vm.ArrowTheme = KazakSettings.ArrowThemeColorblind;
        vm.ArrowOpacity = 0.80;
        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = LiveFen,
            // Matches BrainBackend contract: Evaluation is White-perspective (+135), BestMoves[i].Score is active-side (-135 for Black).
            Evaluation = 135,
            Classification = "Best",
            BestMoves =
            [
                new MoveInfo { Move = "g8f6", San = "Nf6", Score = -135, Depth = 16 },
                new MoveInfo { Move = "f8c5", San = "Bc5", Score = -120, Depth = 16 }
            ]
        });

        Assert.Equal(WorkspaceTab.Live, vm.SelectedTab);
        Assert.True(vm.HasAnalysis);
        Assert.Equal("g8 → f6", vm.BestMoveHintText);
        Assert.Equal("+1.35", vm.EvalScoreText);
        Assert.Equal("+1.35", vm.TopPvLines[0].ScoreText);
        Assert.True(vm.IsSignalRConnected);

        // Switch to Tab 3 (Saved Games) -> automatically triggers SavedGames.LoadGamesAsync().
        vm.SelectedTab = WorkspaceTab.SavedGames;
        Assert.Equal(WorkspaceTab.SavedGames, vm.ActiveTab);
        Assert.True(vm.IsSavedGamesTab);

        await WaitUntilAsync(() => vm.SavedGames.Games.Count == 1);
        Assert.Equal("game-101", vm.SavedGames.Games[0].GameId);

        // Clicking Open Board on Tab 3 fires SavedGames.OpenGameRequested(gameId) -> switches to Tab 2 & loads game!
        vm.SavedGames.Games[0].OpenGameCommand.Execute(null);

        Assert.Equal(WorkspaceTab.ReviewBoard, vm.SelectedTab);
        Assert.Equal(WorkspaceTab.ReviewBoard, vm.ActiveTab);
        Assert.True(vm.IsReviewBoardTab);

        await WaitUntilAsync(() => vm.ReviewWorkspace.HasLoadedGame && vm.ReviewWorkspace.CurrentGameId == "game-101");
        Assert.Equal("MagnusCarlsen", vm.ReviewWorkspace.WhitePlayerName);
        Assert.Equal("Hikaru", vm.ReviewWorkspace.BlackPlayerName);
        Assert.Equal(3, vm.ReviewWorkspace.MaxPly);

        // Switching back to Tab 1 preserves live analysis, SignalR connection, and all settings!
        vm.SelectedTab = WorkspaceTab.Live;
        Assert.True(vm.IsLiveTab);
        Assert.True(vm.IsSignalRConnected);
        Assert.True(vm.HasAnalysis);
        Assert.Equal("g8 → f6", vm.BestMoveHintText);
        Assert.Equal("+1.35", vm.EvalScoreText);
        Assert.True(vm.BrilliantMode);
        Assert.Equal(KazakSettings.ArrowThemeColorblind, vm.ArrowTheme);
        Assert.Equal(0.80, vm.ArrowOpacity, precision: 2);
    }

    [Fact]
    public async Task SwitchingToReviewBoard_AutoLoadsMostRecentArchivedGameOrShowsCleanEmptyState()
    {
        // Part 1: Empty archive -> Tab 2 stays in clean empty / import-PGN state.
        using (var emptyHarness = new ThreeTabHarness())
        {
            emptyHarness.ViewModel.SelectedTab = WorkspaceTab.ReviewBoard;
            await WaitUntilAsync(() => emptyHarness.ListGamesCallCount >= 1);

            Assert.Equal(WorkspaceTab.ReviewBoard, emptyHarness.ViewModel.SelectedTab);
            Assert.False(emptyHarness.ViewModel.ReviewWorkspace.HasLoadedGame);
            Assert.Empty(emptyHarness.ViewModel.ReviewWorkspace.MoveRows);
        }

        // Part 2: Populated archive -> Tab 2 auto-loads the most recent archived game when none is loaded yet.
        var latestGame = CreateSampleGameDetail("game-newest", "AlphaPlayer", "BetaPlayer");
        var olderGame = CreateSampleGameDetail("game-older", "OldWhite", "OldBlack");
        using (var populatedHarness = new ThreeTabHarness(
            archivedGames: [latestGame.Summary, olderGame.Summary],
            gameDetails: new Dictionary<string, ArchivedGameDetailDto>
            {
                ["game-newest"] = latestGame,
                ["game-older"] = olderGame
            }))
        {
            var vm = populatedHarness.ViewModel;
            Assert.False(vm.ReviewWorkspace.HasLoadedGame);

            vm.SelectedTab = WorkspaceTab.ReviewBoard;
            await WaitUntilAsync(() => vm.ReviewWorkspace.HasLoadedGame);

            Assert.Equal("game-newest", vm.ReviewWorkspace.CurrentGameId);
            Assert.Equal("AlphaPlayer", vm.ReviewWorkspace.WhitePlayerName);

            // Switching away and back does NOT overwrite the already-loaded game.
            await vm.OpenGameInReviewAsync("game-older");
            Assert.Equal("game-older", vm.ReviewWorkspace.CurrentGameId);

            vm.SelectedTab = WorkspaceTab.Live;
            vm.SelectedTab = WorkspaceTab.ReviewBoard;
            await Task.Delay(50);
            Assert.Equal("game-older", vm.ReviewWorkspace.CurrentGameId);
        }
    }

    [Fact]
    public async Task SwitchingToSavedGames_SafeWhenAlreadyLoadingAndDoesNotSpamConcurrentLoads()
    {
        var loadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var game = CreateSampleGameDetail("game-debounce", "WhiteOne", "BlackOne");

        using var harness = new ThreeTabHarness(
            archivedGames: [game.Summary],
            gameDetails: new Dictionary<string, ArchivedGameDetailDto> { ["game-debounce"] = game },
            onListGamesAsync: async ct =>
            {
                loadStarted.TrySetResult();
                await releaseLoad.Task.WaitAsync(ct);
            });

        var vm = harness.ViewModel;
        vm.SelectedTab = WorkspaceTab.SavedGames;
        await loadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(vm.SavedGames.IsLoading);

        // Rapidly switch away and back while initial load is still in flight -> must not trigger a second concurrent load.
        vm.SelectedTab = WorkspaceTab.Live;
        vm.SelectedTab = WorkspaceTab.SavedGames;
        await Task.Delay(40);
        Assert.Equal(1, harness.ListGamesCallCount);

        releaseLoad.TrySetResult();
        await WaitUntilAsync(() => !vm.SavedGames.IsLoading && vm.SavedGames.Games.Count == 1);
        Assert.Equal("game-debounce", vm.SavedGames.Games[0].GameId);
    }

    [Fact]
    public async Task SignalR_BatchReviewProgressReceived_UpdatesBothReviewWorkspaceAndSavedGames()
    {
        var game = CreateSampleGameDetail("game-batch-1", "DeepWhite", "DeepBlack");
        var reviewed = CreateSampleGameDetail("game-batch-1", "DeepWhite", "DeepBlack");
        reviewed.Summary.IsDeepReviewed = true;
        reviewed.Summary.ReviewDepth = 14;
        reviewed.Summary.WhiteAccuracyPercent = 93.5;
        reviewed.Summary.BlackAccuracyPercent = 88.2;

        var currentDetail = game;
        using var harness = new ThreeTabHarness(
            archivedGames: [game.Summary],
            gameDetails: new Dictionary<string, ArchivedGameDetailDto> { ["game-batch-1"] = currentDetail },
            getGameDetailOverride: id => id == "game-batch-1" ? currentDetail : null);

        var vm = harness.ViewModel;
        await vm.SavedGames.LoadGamesAsync();
        await vm.OpenGameInReviewAsync("game-batch-1");

        Assert.Single(vm.SavedGames.Games);
        Assert.Equal("game-batch-1", vm.ReviewWorkspace.CurrentGameId);

        // Emit running progress via SignalR -> BOTH Tab 2 and Tab 3 update cleanly.
        harness.Hub.EmitBatchProgress(new BatchReviewProgressDto
        {
            GameId = "game-batch-1",
            CompletedPlies = 2,
            TotalPlies = 4,
            TargetDepth = 14,
            PercentComplete = 50.0,
            Status = "running",
            CurrentMoveSan = "e5"
        });

        Assert.True(vm.ReviewWorkspace.IsBatchReviewRunning);
        Assert.Equal(50.0, vm.ReviewWorkspace.BatchReviewPercent);
        Assert.Equal(2, vm.ReviewWorkspace.BatchReviewCompletedPlies);
        Assert.Equal(4, vm.ReviewWorkspace.BatchReviewTotalPlies);

        var row = vm.SavedGames.Games[0];
        Assert.True(row.IsDeepReviewInFlight);
        Assert.Equal(50.0, row.ReviewProgressPercent);
        Assert.Equal("e5", row.ReviewCurrentMoveSan);

        // Emit completed progress -> both Tab 2 and Tab 3 finish cleanly and reload reviewed stats.
        currentDetail = reviewed;
        harness.Hub.EmitBatchProgress(new BatchReviewProgressDto
        {
            GameId = "game-batch-1",
            CompletedPlies = 4,
            TotalPlies = 4,
            TargetDepth = 14,
            PercentComplete = 100.0,
            Status = "completed"
        });

        Assert.False(vm.ReviewWorkspace.IsBatchReviewRunning);
        Assert.Equal(100.0, vm.ReviewWorkspace.BatchReviewPercent);
        Assert.False(row.IsDeepReviewInFlight);
        Assert.True(row.IsDeepReviewed);

        await WaitUntilAsync(() => vm.ReviewWorkspace.WhiteAccuracyText == "93.5%");
        Assert.Equal("88.2%", vm.ReviewWorkspace.BlackAccuracyText);
    }

    [Fact]
    public async Task SwitchingLanguage_ViAndEn_UpdatesAllThreeTabsReactively()
    {
        var game = CreateSampleGameDetail("game-i18n", "PlayerA", "PlayerB");
        using var harness = new ThreeTabHarness(
            archivedGames: [game.Summary],
            gameDetails: new Dictionary<string, ArchivedGameDetailDto> { ["game-i18n"] = game });

        var vm = harness.ViewModel;
        await vm.SavedGames.LoadGamesAsync();
        await vm.OpenGameInReviewAsync("game-i18n");

        // Initial Vietnamese state across all 3 tabs.
        Assert.Equal("vi", vm.Language);
        Assert.Equal("VI", vm.LanguageSwitchLabel);
        Assert.Equal("Trực tiếp", vm.L["TabLive"]);
        Assert.Equal("Phân tích sâu toàn ván", vm.ReviewWorkspace.T["BtnDeepAnalyze"]);
        Assert.Equal("Thiên tài", vm.ReviewWorkspace.ClassificationTallyRows[0].Label);
        Assert.Equal("Lịch sử ván đấu", vm.SavedGames.TitleText);
        Assert.Equal("Mở bàn cờ", vm.SavedGames.Games[0].OpenBoardLabel);

        // Switch to English -> all 3 tabs reactively update.
        vm.Language = "en";
        Assert.Equal("en", vm.L.Language);
        Assert.Equal("EN", vm.LanguageSwitchLabel);
        Assert.Equal("Live", vm.L["TabLive"]);
        Assert.Equal("Deep Analyze", vm.ReviewWorkspace.T["BtnDeepAnalyze"]);
        Assert.Equal("Brilliant", vm.ReviewWorkspace.ClassificationTallyRows[0].Label);
        Assert.Equal("Saved Games", vm.SavedGames.TitleText);
        Assert.Equal("Open Board", vm.SavedGames.Games[0].OpenBoardLabel);

        // Switch back to Vietnamese -> all 3 tabs revert cleanly.
        vm.ToggleLanguageCommand.Execute(null);
        Assert.Equal("vi", vm.L.Language);
        Assert.Equal("Phân tích sâu toàn ván", vm.ReviewWorkspace.T["BtnDeepAnalyze"]);
        Assert.Equal("Thiên tài", vm.ReviewWorkspace.ClassificationTallyRows[0].Label);
        Assert.Equal("Lịch sử ván đấu", vm.SavedGames.TitleText);
        Assert.Equal("Mở bàn cờ", vm.SavedGames.Games[0].OpenBoardLabel);
    }

    [Fact]
    public async Task BulletModeOnTab1_AndRetryMistakeOrWhatIfSandboxOnTab2_DoNotCorruptEachOther()
    {
        var game = CreateSampleGameDetail("game-modes", "TacticalW", "TacticalB");
        using var harness = new ThreeTabHarness(
            archivedGames: [game.Summary],
            gameDetails: new Dictionary<string, ArchivedGameDetailDto> { ["game-modes"] = game });

        var vm = harness.ViewModel;
        vm.BrilliantMode = true;
        vm.ShowThreatArrow = true;
        vm.ApplyAnalysis(new AnalysisResult
        {
            Fen = LiveFen,
            Evaluation = 95,
            Classification = "Best",
            BestMoves = [new MoveInfo { Move = "g8f6", San = "Nf6", Score = -95, Depth = 14 }]
        });

        await vm.OpenGameInReviewAsync("game-modes");
        Assert.True(vm.ReviewWorkspace.HasMistakesToRetry);

        // 1. Enter Retry Mistake on Tab 2 -> toggle BulletMode ON/OFF on Tab 1.
        vm.ReviewWorkspace.ToggleRetryMistakeCommand.Execute(null);
        Assert.True(vm.ReviewWorkspace.IsInRetryMistakeMode);
        Assert.Equal(BoardInteractionMode.ReviewRetryMistake, vm.ReviewWorkspace.InteractionMode);
        Assert.False(vm.ReviewWorkspace.EffectiveShowBestArrow);
        var retryFenBefore = vm.ReviewWorkspace.BoardFen;
        var retryIdxBefore = vm.ReviewWorkspace.RetryMistakeIndex;

        vm.BulletMode = true;
        Assert.True(vm.ReviewWorkspace.IsInRetryMistakeMode);
        Assert.Equal(BoardInteractionMode.ReviewRetryMistake, vm.ReviewWorkspace.InteractionMode);
        Assert.Equal(retryFenBefore, vm.ReviewWorkspace.BoardFen);
        Assert.Equal(retryIdxBefore, vm.ReviewWorkspace.RetryMistakeIndex);
        Assert.False(vm.ReviewWorkspace.EffectiveShowBestArrow);

        vm.BulletMode = false;
        Assert.True(vm.ReviewWorkspace.IsInRetryMistakeMode);
        Assert.Equal(retryFenBefore, vm.ReviewWorkspace.BoardFen);
        Assert.True(vm.BrilliantMode);
        Assert.True(vm.ShowThreatArrow);

        // Exit Retry Mistake -> arrow preferences restored cleanly on Tab 2.
        vm.ReviewWorkspace.ToggleRetryMistakeCommand.Execute(null);
        Assert.False(vm.ReviewWorkspace.IsInRetryMistakeMode);
        Assert.True(vm.ReviewWorkspace.EffectiveShowBestArrow);

        // 2. Enter What-If Sandbox on Tab 2 -> toggle BulletMode ON/OFF on Tab 1.
        vm.ReviewWorkspace.JumpToPly(0);
        await vm.ReviewWorkspace.BoardMovePlayedCommand.ExecuteAsync(new BoardMovePlayedArgs(
            From: "e2",
            To: "e4",
            Promotion: '\0',
            Uci: "e2e4",
            San: "e4",
            FenAfter: AfterE4Fen));

        Assert.True(vm.ReviewWorkspace.IsInSandboxMode);
        Assert.Equal(BoardInteractionMode.ReviewWhatIfSandbox, vm.ReviewWorkspace.InteractionMode);
        Assert.Equal("e4", vm.ReviewWorkspace.SandboxLineText);
        Assert.Equal(AfterE4Fen, vm.ReviewWorkspace.BoardFen);

        vm.BulletMode = true;
        Assert.True(vm.ReviewWorkspace.IsInSandboxMode);
        Assert.Equal(BoardInteractionMode.ReviewWhatIfSandbox, vm.ReviewWorkspace.InteractionMode);
        Assert.Equal("e4", vm.ReviewWorkspace.SandboxLineText);
        Assert.Equal(AfterE4Fen, vm.ReviewWorkspace.BoardFen);

        vm.BulletMode = false;
        Assert.True(vm.ReviewWorkspace.IsInSandboxMode);
        Assert.Equal("e4", vm.ReviewWorkspace.SandboxLineText);
        Assert.True(vm.ReviewWorkspace.EffectiveShowTopPvArrows);

        // Tab 1 live state & preferences remained completely untouched throughout Tab 2 interactions!
        Assert.False(vm.BulletMode);
        Assert.True(vm.BrilliantMode);
        Assert.True(vm.ShowThreatArrow);
        Assert.True(vm.HasAnalysis);
        Assert.Equal("g8 → f6", vm.BestMoveHintText);
    }

    [Fact]
    public async Task SettingsPropagationAndSharedClipboard_WorkAcrossReviewWorkspaceAndSavedGames()
    {
        var game = CreateSampleGameDetail("game-clip", "ClipWhite", "ClipBlack");
        var clipboardWrites = new List<string>();

        using var harness = new ThreeTabHarness(
            archivedGames: [game.Summary],
            gameDetails: new Dictionary<string, ArchivedGameDetailDto> { ["game-clip"] = game },
            exportedPgnById: new Dictionary<string, string>
            {
                ["game-clip"] = "[White \"ClipWhite\"]\n[Black \"ClipBlack\"]\n\n1. e4 e5 2. Qh5 1-0"
            });

        var vm = harness.ViewModel;
        vm.SetClipboardWriter(text =>
        {
            clipboardWrites.Add(text);
            return Task.CompletedTask;
        });

        await vm.SavedGames.LoadGamesAsync();
        await vm.OpenGameInReviewAsync("game-clip");

        // Enter Retry Mistake before updating ArrowTheme / ArrowOpacity / ShowArrows on Tab 1.
        vm.ReviewWorkspace.ToggleRetryMistakeCommand.Execute(null);
        Assert.True(vm.ReviewWorkspace.IsInRetryMistakeMode);

        vm.ArrowTheme = KazakSettings.ArrowThemeHighContrast;
        vm.ArrowOpacity = 0.65;
        vm.ShowArrows = false;

        Assert.Equal(KazakSettings.ArrowThemeHighContrast, vm.ReviewWorkspace.ArrowTheme);
        Assert.Equal(0.65, vm.ReviewWorkspace.ArrowOpacity, precision: 2);
        Assert.True(vm.ReviewWorkspace.IsInRetryMistakeMode);
        Assert.True(vm.ReviewWorkspace.UserShowBestArrow);

        // Export PGN from both Tab 2 and Tab 3 -> both invoke the wired TopLevel clipboard writer.
        await vm.ReviewWorkspace.ExportPgnCommand.ExecuteAsync(null);
        await vm.SavedGames.Games[0].ExportPgnCommand.ExecuteAsync(null);

        Assert.Equal(2, clipboardWrites.Count);
        Assert.All(clipboardWrites, pgn => Assert.Contains("[White \"ClipWhite\"]", pgn));
    }

    private static ArchivedGameDetailDto CreateSampleGameDetail(string gameId, string white, string black) => new()
    {
        Summary = new ArchivedGameSummaryDto
        {
            GameId = gameId,
            Platform = "chess.com",
            StartedAtUtc = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc),
            EndedAtUtc = new DateTime(2026, 5, 1, 10, 8, 0, DateTimeKind.Utc),
            WhitePlayer = new PlayerProfileDto
            {
                Username = white,
                Rating = 2100,
                ProfileUrl = $"https://www.chess.com/member/{white}",
                Platform = "chess.com"
            },
            BlackPlayer = new PlayerProfileDto
            {
                Username = black,
                Rating = 2080,
                ProfileUrl = $"https://www.chess.com/member/{black}",
                Platform = "chess.com"
            },
            UserColor = "w",
            Result = "1-0",
            TimeControl = "180+0",
            OpeningEco = "C20",
            OpeningName = "King's Pawn Game",
            TotalPlies = 3,
            WhiteAccuracyPercent = 82.0,
            BlackAccuracyPercent = 79.0,
            IsDeepReviewed = false
        },
        Pgn = $"[White \"{white}\"]\n[Black \"{black}\"]\n\n1. e4 e5 2. Qh5 1-0",
        WhiteCounts = new TenTierCountsDto { Best = 1, Blunder = 1 },
        BlackCounts = new TenTierCountsDto { Best = 1 },
        Moves =
        [
            new ArchivedGameMoveDto
            {
                Ply = 1,
                MoveNumber = 1,
                Color = "w",
                FenBefore = StartFen,
                FenAfter = AfterE4Fen,
                PlayedMoveUci = "e2e4",
                PlayedMoveSan = "e4",
                BestMoveUci = "e2e4",
                BestMoveSan = "e4",
                EvalBeforeCp = 20,
                EvalAfterCp = 25,
                Classification = "Best"
            },
            new ArchivedGameMoveDto
            {
                Ply = 2,
                MoveNumber = 1,
                Color = "b",
                FenBefore = AfterE4Fen,
                FenAfter = AfterE5Fen,
                PlayedMoveUci = "e7e5",
                PlayedMoveSan = "e5",
                BestMoveUci = "e7e5",
                BestMoveSan = "e5",
                EvalBeforeCp = 25,
                EvalAfterCp = 20,
                Classification = "Best"
            },
            new ArchivedGameMoveDto
            {
                Ply = 3,
                MoveNumber = 2,
                Color = "w",
                FenBefore = AfterE5Fen,
                FenAfter = AfterQh5Fen,
                PlayedMoveUci = "d1h5",
                PlayedMoveSan = "Qh5",
                BestMoveUci = "g1f3",
                BestMoveSan = "Nf3",
                EvalBeforeCp = 20,
                EvalAfterCp = -220,
                Classification = "Blunder"
            }
        ]
    };

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(predicate(), $"Condition did not become true within {timeoutMs}ms.");
    }

    private sealed class ThreeTabHarness : IDisposable
    {
        private readonly FakeHttpMessageHandler _handler;
        private readonly KazakApiClient _apiClient;
        private readonly FakeProcessManager _processManager;
        private int _listGamesCallCount;

        public ViewModelToggleFuzzTests.FakeHubClient Hub { get; } = new();
        public MainWindowViewModel ViewModel { get; }
        public int ListGamesCallCount => Volatile.Read(ref _listGamesCallCount);

        public ThreeTabHarness(
            IReadOnlyList<ArchivedGameSummaryDto>? archivedGames = null,
            Dictionary<string, ArchivedGameDetailDto>? gameDetails = null,
            Dictionary<string, string>? exportedPgnById = null,
            Func<CancellationToken, Task>? onListGamesAsync = null,
            Func<string, ArchivedGameDetailDto?>? getGameDetailOverride = null)
        {
            var settings = new KazakSettings();
            var gamesList = archivedGames ?? [];
            var detailsMap = gameDetails ?? new Dictionary<string, ArchivedGameDetailDto>(StringComparer.Ordinal);
            var pgnMap = exportedPgnById ?? new Dictionary<string, string>(StringComparer.Ordinal);

            _handler = new FakeHttpMessageHandler(async (req, ct) =>
            {
                var path = req.RequestUri!.AbsolutePath;

                if (path == "/api/analyze/status")
                {
                    return JsonResponse(new BackendStatusResponse
                    {
                        StockfishAlive = true,
                        Extension = new ExtensionStatus { Connected = true, Version = "2.0.0", LastSeenUtc = DateTime.UtcNow }
                    });
                }

                if (path == "/api/settings")
                {
                    if (req.Method == HttpMethod.Get)
                        return JsonResponse(settings);

                    var body = await req.Content!.ReadAsStringAsync(ct);
                    settings = JsonSerializer.Deserialize<KazakSettings>(body, JsonOptions) ?? settings;
                    return JsonResponse(settings);
                }

                if (path == "/api/analyze/latest")
                    return new HttpResponseMessage(HttpStatusCode.NoContent);

                if (path == "/api/games" && req.Method == HttpMethod.Get)
                {
                    Interlocked.Increment(ref _listGamesCallCount);
                    if (onListGamesAsync != null)
                        await onListGamesAsync(ct);

                    return JsonResponse(gamesList);
                }

                if (path == "/api/games/sandbox-analyze" && req.Method == HttpMethod.Post)
                {
                    return JsonResponse(new AnalysisResult
                    {
                        Fen = AfterE4Fen,
                        Evaluation = 25,
                        BestMoves =
                        [
                            new MoveInfo { Move = "e7e5", San = "e5", Score = -25, Depth = 16 },
                            new MoveInfo { Move = "c7c5", San = "c5", Score = -20, Depth = 16 }
                        ]
                    });
                }

                if (path.StartsWith("/api/games/", StringComparison.Ordinal) && path.EndsWith("/pgn", StringComparison.Ordinal))
                {
                    var id = path["/api/games/".Length..^"/pgn".Length];
                    if (pgnMap.TryGetValue(id, out var pgn))
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(pgn, Encoding.UTF8, "text/plain") };

                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                if (path.StartsWith("/api/games/", StringComparison.Ordinal) && req.Method == HttpMethod.Get)
                {
                    var id = path["/api/games/".Length..];
                    var detail = getGameDetailOverride != null
                        ? getGameDetailOverride(id)
                        : (detailsMap.TryGetValue(id, out var found) ? found : null);

                    return detail != null
                        ? JsonResponse(detail)
                        : new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            _apiClient = new KazakApiClient("http://localhost:5109", _handler);
            _processManager = new FakeProcessManager();
            ViewModel = new MainWindowViewModel(
                new AppStartupOptions { BackendUrl = "http://localhost:5109", AutoStartBackend = false },
                _apiClient,
                _processManager,
                localization: new LocalizationService { Language = "vi" },
                marshalToUi: action => action(),
                engineDebounceDelay: TimeSpan.FromMilliseconds(20),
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
            _processManager.Dispose();
            _apiClient.Dispose();
            _handler.Dispose();
        }
    }

    private sealed class FakeProcessManager : IBackendProcessManager
    {
        public BackendProcessState State => BackendProcessState.RunningOwned;
        public int? OwnedPid => 4242;
        public bool CanStart => false;
        public bool CanStop => true;
        public event Action<BackendProcessState>? StateChanged { add { } remove { } }
        public event Action<string>? OutputReceived { add { } remove { } }
        public Task<BackendProcessState> StartOrAttachAsync(CancellationToken ct = default) => Task.FromResult(State);
        public Task StopOwnedAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void MarkExternalReachability(bool isReachable) { }
        public void Dispose() { }
    }
}
