using System.Net;
using System.Text;
using System.Text.Json;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Tests;

public sealed class V3DesktopUpgradeTests
{
    private const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private const string AfterE4Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
    private const string AfterE5Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2";
    private const string AfterNf3Fen = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R b KQkq - 1 2";
    private const string AfterF6BlunderFen = "rnbqkbnr/pppp2pp/5p2/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 0 3";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public void VersionBrandingAndDefaultCleanWebBoard_MatchV300Spec()
    {
        Assert.Equal("3.0.1", AppUpdaterService.FallbackCurrentVersion);
        using var updater = new AppUpdaterService();
        Assert.Equal("3.0.1", updater.CurrentVersion);

        Assert.Equal("kazak", LocalizationService.Vietnamese["AppTitle"]);
        Assert.Equal("kazak", LocalizationService.English["AppTitle"]);

        Assert.Equal("Mũi tên trên bàn cờ web", LocalizationService.Vietnamese["ToggleShowArrows"]);
        Assert.Equal("Web Board Arrows", LocalizationService.English["ToggleShowArrows"]);

        var freshSettings = new KazakSettings();
        Assert.False(freshSettings.ShowArrows);

        using var harness = new V3DesktopHarness();
        var vm = harness.ViewModel;
        Assert.False(vm.ShowArrows);
        Assert.Equal("v3.0.1", vm.CurrentAppVersionText);

        Assert.False(vm.IsWindowMaximized);
        Assert.Equal(vm.L["TitlebarMaximizeTooltip"], vm.MaximizeRestoreTooltip);
        vm.IsWindowMaximized = true;
        Assert.Equal(vm.L["TitlebarRestoreTooltip"], vm.MaximizeRestoreTooltip);
    }

    [Fact]
    public async Task ContextualTwoTabNavigation_HidesReviewByDefault_GuardsCtrl2_AndRevealsOnExplicitOpenOrImport()
    {
        var detail = CreateArchivedDetail("arch-301", "Nhanduc2912", "Nelson");
        using var harness = new V3DesktopHarness(
            archivedGames: [detail.Summary],
            details: new Dictionary<string, ArchivedGameDetailDto> { ["arch-301"] = detail });

        var vm = harness.ViewModel;

        // Default startup: only 2 tabs (Live + SavedGames), Review tab hidden.
        Assert.Equal(WorkspaceTab.Live, vm.ActiveTab);
        Assert.False(vm.IsReviewTabVisible);

        // Guard Ctrl+D2: SelectWorkspaceTab("ReviewBoard") is a no-op while IsReviewTabVisible == false.
        vm.SelectWorkspaceTabCommand.Execute("ReviewBoard");
        Assert.Equal(WorkspaceTab.Live, vm.ActiveTab);
        Assert.False(vm.IsReviewTabVisible);

        // 1. Open saved game from SavedGames -> reveals contextual ReviewBoard tab and activates it.
        vm.SelectWorkspaceTabCommand.Execute("SavedGames");
        Assert.Equal(WorkspaceTab.SavedGames, vm.ActiveTab);
        await WaitUntilAsync(() => vm.SavedGames.Games.Count == 1);

        vm.SavedGames.Games[0].OpenGameCommand.Execute(null);
        Assert.True(vm.IsReviewTabVisible);
        Assert.Equal(WorkspaceTab.ReviewBoard, vm.ActiveTab);
        await WaitUntilAsync(() => vm.ReviewWorkspace.HasLoadedGame && vm.ReviewWorkspace.CurrentGameId == "arch-301");

        // Ctrl+D2 IS allowed while IsReviewTabVisible == true.
        vm.SelectWorkspaceTabCommand.Execute("Live");
        Assert.Equal(WorkspaceTab.Live, vm.ActiveTab);
        Assert.True(vm.IsReviewTabVisible);
        vm.SelectWorkspaceTabCommand.Execute("ReviewBoard");
        Assert.Equal(WorkspaceTab.ReviewBoard, vm.ActiveTab);

        // "<- Quay lại Lịch sử" inside GameReviewWorkspaceView closes contextual tab and returns to SavedGames.
        vm.ReviewWorkspace.BackToHistoryCommand.Execute(null);
        Assert.False(vm.IsReviewTabVisible);
        Assert.Equal(WorkspaceTab.SavedGames, vm.ActiveTab);

        // 2. Import PGN -> reveals contextual ReviewBoard tab and activates it.
        vm.SavedGames.ToggleImportPgnCommand.Execute(null);
        vm.SavedGames.ImportPgnText = "1. e4 e5 2. Nf3 f6 *";
        await vm.SavedGames.ImportPgnCommand.ExecuteAsync(null);
        Assert.True(vm.IsReviewTabVisible);
        Assert.Equal(WorkspaceTab.ReviewBoard, vm.ActiveTab);

        // Close button "✕" on contextual tab returns cleanly and hides tab.
        vm.CloseReviewWorkspaceCommand.Execute(null);
        Assert.False(vm.IsReviewTabVisible);
        Assert.NotEqual(WorkspaceTab.ReviewBoard, vm.ActiveTab);

        // 3. Open from Live "Tổng kết" ("Mở Bàn cờ Xem lại") -> opens ReviewBoard, and "✕" returns to Live.
        vm.SelectWorkspaceTabCommand.Execute("Live");
        harness.Hub.EmitReviewSummary(new GameReviewSummary
        {
            GameId = "session-301",
            ArchivedGameId = "arch-301",
            GamePhase = "ended",
            Result = "1-0",
            UserMovesCount = 2,
            WhitePlayer = new PlayerProfileDto { Username = "Nhanduc2912", Rating = 1850 },
            BlackPlayer = new PlayerProfileDto { Username = "Nelson", Rating = 1300 }
        });

        Assert.True(vm.CanOpenActiveReviewOnBoard);
        await vm.OpenActiveReviewOnBoardCommand.ExecuteAsync(null);
        Assert.True(vm.IsReviewTabVisible);
        Assert.Equal(WorkspaceTab.ReviewBoard, vm.ActiveTab);

        vm.CloseReviewWorkspaceCommand.Execute(null);
        Assert.False(vm.IsReviewTabVisible);
        Assert.Equal(WorkspaceTab.Live, vm.ActiveTab);
    }

    [Fact]
    public async Task ClientDtosApiAndSignalR_DeserializeAllV3ContractsAndForwardArchivedGameUpdated()
    {
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/analyze/latest")
            {
                const string json = """
                {
                  "bestMoves": [{ "move": "f3e5", "san": "Nxe5", "score": 310, "depth": 15, "isBrilliant": true }],
                  "evaluation": 310,
                  "classification": "Best",
                  "fen": "rnbqkbnr/pppp2pp/5p2/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 0 3",
                  "isWhiteBottom": true,
                  "isTimeTroubleTurbo": true,
                  "gamePhase": "playing",
                  "wdl": { "whiteWinPercent": 78.4, "drawPercent": 15.6, "blackWinPercent": 6.0 },
                  "material": {
                    "whitePoints": 39,
                    "blackPoints": 38,
                    "netWhiteAdvantage": 1,
                    "capturedByWhite": ["p"],
                    "capturedByBlack": []
                  }
                }
                """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            if (path == "/api/review/current")
            {
                const string json = """
                {
                  "gameId": "live-1",
                  "archivedGameId": "arch-1",
                  "externalGameId": "123456789",
                  "platform": "chess.com",
                  "gamePhase": "playing",
                  "result": "*",
                  "timeControl": "180+0",
                  "userColor": "w",
                  "whitePlayer": { "username": "Nhanduc2912", "rating": 1850 },
                  "blackPlayer": { "username": "Cô giáo Mai", "rating": 1500 },
                  "whiteClockSeconds": 165,
                  "blackClockSeconds": 12,
                  "isTimeTroubleTurbo": true,
                  "whiteAccuracyPercent": 94.5,
                  "blackAccuracyPercent": 71.2,
                  "userAccuracyPercent": 94.5,
                  "estimatedWhiteElo": 2100,
                  "estimatedBlackElo": 1450,
                  "whiteTenTierCounts": { "brilliant": 1, "best": 2 },
                  "blackTenTierCounts": { "book": 1, "mistake": 1 },
                  "wdl": { "whiteWinPercent": 78.4, "drawPercent": 15.6, "blackWinPercent": 6.0 },
                  "material": { "whitePoints": 39, "blackPoints": 38, "netWhiteAdvantage": 1, "capturedByWhite": ["p"], "capturedByBlack": [] },
                  "hasCounterAttackOpportunity": true,
                  "counterAttackReason": "f6?! (-2.80)",
                  "userMovesCount": 2,
                  "liveMoves": [
                    {
                      "ply": 1,
                      "moveNumber": 1,
                      "color": "w",
                      "san": "e4",
                      "uci": "e2e4",
                      "fenBefore": "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
                      "fenAfter": "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1",
                      "evalWhiteCp": 30,
                      "deltaCp": 0,
                      "moveAccuracyPercent": 99.1,
                      "classification": "Book",
                      "bestMoveUci": "e2e4",
                      "bestMoveSan": "e4"
                    }
                  ]
                }
                """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            if (path == "/api/games/insights")
            {
                const string json = """
                {
                  "totalGames": 25,
                  "completedGames": 24,
                  "inProgressGames": 1,
                  "wins": 15,
                  "draws": 3,
                  "losses": 6,
                  "winRatePercent": 62.5,
                  "averageUserAccuracyPercent": 86.8,
                  "bestOpeningEco": "C50",
                  "bestOpeningName": "Italian Game",
                  "bestOpeningGames": 8,
                  "bestOpeningWinRatePercent": 75.0
                }
                """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var api = new KazakApiClient("http://localhost:5145", handler);

        var latest = await api.GetLatestAnalysisAsync();
        Assert.NotNull(latest);
        Assert.True(latest!.IsTimeTroubleTurbo);
        Assert.Equal("playing", latest.GamePhase);
        Assert.Equal(78.4, latest.Wdl.WhiteWinPercent);
        Assert.Equal(15.6, latest.Wdl.DrawPercent);
        Assert.Equal(6.0, latest.Wdl.BlackWinPercent);
        Assert.Equal(1, latest.Material.NetWhiteAdvantage);
        Assert.Equal(["p"], latest.Material.CapturedByWhite);

        var review = await api.GetCurrentReviewAsync();
        Assert.NotNull(review);
        Assert.Equal("arch-1", review!.ArchivedGameId);
        Assert.Equal("playing", review.GamePhase);
        Assert.Equal("Cô giáo Mai", review.BlackPlayer.Username);
        Assert.Equal(165, review.WhiteClockSeconds);
        Assert.Equal(12, review.BlackClockSeconds);
        Assert.True(review.IsTimeTroubleTurbo);
        Assert.Equal(94.5, review.WhiteAccuracyPercent);
        Assert.Equal(71.2, review.BlackAccuracyPercent);
        Assert.Equal(2100, review.EstimatedWhiteElo);
        Assert.Equal(1450, review.EstimatedBlackElo);
        Assert.Equal(1, review.WhiteTenTierCounts.Brilliant);
        Assert.True(review.HasCounterAttackOpportunity);
        Assert.Equal("f6?! (-2.80)", review.CounterAttackReason);
        Assert.Single(review.LiveMoves);
        Assert.Equal("e4", review.LiveMoves[0].San);

        var insights = await api.GetPlayerInsightsAsync();
        Assert.NotNull(insights);
        Assert.Equal(25, insights!.TotalGames);
        Assert.Equal(1, insights.InProgressGames);
        Assert.Equal(15, insights.Wins);
        Assert.Equal(62.5, insights.WinRatePercent);
        Assert.Equal(86.8, insights.AverageUserAccuracyPercent);
        Assert.Equal("C50", insights.BestOpeningEco);
        Assert.Equal(75.0, insights.BestOpeningWinRatePercent);

        Assert.Equal("ReceiveArchivedGameUpdate", KazakHubClient.MethodReceiveArchivedGameUpdate);
    }

    [Fact]
    public void LiveVirtualBoardCompanion_ScrubberWdlMaterialClocksTurboCounterAttackAndMiniBoard_WorkSeamlessly()
    {
        using var harness = new V3DesktopHarness();
        var vm = harness.ViewModel;

        // Even with web ShowArrows == false, Desktop Virtual Board ALWAYS renders arrows!
        Assert.False(vm.ShowArrows);
        Assert.True(vm.LiveBoardShowBestArrow);

        Assert.False(vm.IsLiveBoardOpen);
        vm.ToggleLiveBoardCommand.Execute(null);
        Assert.True(vm.IsLiveBoardOpen);

        Assert.False(vm.IsMiniBoardExpanded);
        vm.ToggleMiniBoardCommand.Execute(null);
        Assert.True(vm.IsMiniBoardExpanded);

        // Push 3-ply live session + analysis (opponent Black just blundered 2... f6?? -> White has Nxe5!).
        var summary3Plies = new GameReviewSummary
        {
            GameId = "live-match-1",
            ArchivedGameId = "arch-match-1",
            Platform = "chess.com",
            GamePhase = "playing",
            Result = "*",
            UserColor = "b",
            WhitePlayer = new PlayerProfileDto { Username = "OpponentW", Rating = 1720 },
            BlackPlayer = new PlayerProfileDto { Username = "Nhanduc2912", Rating = 1750 },
            WhiteClockSeconds = 272,
            BlackClockSeconds = 11,
            IsTimeTroubleTurbo = true,
            HasCounterAttackOpportunity = true,
            CounterAttackReason = "f6??",
            Wdl = new WdlInfo { WhiteWinPercent = 76.0, DrawPercent = 16.0, BlackWinPercent = 8.0 },
            Material = new MaterialBalanceInfo
            {
                WhitePoints = 39,
                BlackPoints = 36,
                NetWhiteAdvantage = 3,
                CapturedByWhite = ["n"],
                CapturedByBlack = []
            },
            LiveMoves =
            [
                new LiveMoveFeedItem { Ply = 1, MoveNumber = 1, Color = "w", San = "e4", Uci = "e2e4", FenBefore = StartFen, FenAfter = AfterE4Fen, EvalWhiteCp = 25, Classification = "Book", BestMoveUci = "e2e4" },
                new LiveMoveFeedItem { Ply = 2, MoveNumber = 1, Color = "b", San = "e5", Uci = "e7e5", FenBefore = AfterE4Fen, FenAfter = AfterE5Fen, EvalWhiteCp = 20, Classification = "Best", BestMoveUci = "e7e5" },
                new LiveMoveFeedItem { Ply = 3, MoveNumber = 2, Color = "w", San = "Nf3", Uci = "g1f3", FenBefore = AfterE5Fen, FenAfter = AfterNf3Fen, EvalWhiteCp = 30, Classification = "Good", BestMoveUci = "g1f3" }
            ]
        };

        harness.Hub.EmitReviewSummary(summary3Plies);
        harness.Hub.EmitAnalysis(new AnalysisResult
        {
            Fen = AfterNf3Fen,
            IsWhiteBottom = false,
            Evaluation = 30,
            IsTimeTroubleTurbo = true,
            GamePhase = "playing",
            Wdl = new WdlInfo { WhiteWinPercent = 76.0, DrawPercent = 16.0, BlackWinPercent = 8.0 },
            Material = summary3Plies.Material!,
            BrilliantMove = new MoveInfo { Move = "b8c6", San = "Nc6", Score = -30, Depth = 14, IsBrilliant = true },
            BestMoves =
            [
                new MoveInfo { Move = "b8c6", San = "Nc6", Score = -30, Depth = 14, IsBrilliant = true },
                new MoveInfo { Move = "d7d6", San = "d6", Score = -45, Depth = 14 }
            ]
        });

        // Verify Match Header, Clocks, Turbo, Orientation, WDL, Material, Counter-Attack, Sparkline & Move List
        Assert.True(vm.IsLiveMatchPlaying);
        Assert.Equal("04:32", vm.LiveWhiteClockText);
        Assert.Equal("00:11", vm.LiveBlackClockText);
        Assert.True(vm.IsTimeTroubleTurbo);
        Assert.True(vm.IsLiveBoardFlipped); // User is Black -> board auto-oriented to Black at bottom!
        Assert.True(vm.HasCounterAttackOpportunity);
        Assert.Equal(76.0, vm.LiveWdlWhitePercent);
        Assert.Equal(16.0, vm.LiveWdlDrawPercent);
        Assert.Equal(8.0, vm.LiveWdlBlackPercent);
        Assert.Contains("+3", vm.LiveMaterialAdvantageText);
        Assert.Contains("N", vm.LiveCapturedByWhiteText);
        Assert.Equal(2, vm.LiveMoveRows.Count);
        Assert.Equal(4, vm.LiveEvalGraphPoints.Count); // Start + 3 plies
        Assert.True(vm.IsLiveBoardFollowingHead);
        Assert.Equal(3, vm.LiveBoardSelectedPly);
        Assert.Equal(3, vm.LiveBoardMaxPly);
        Assert.Equal("b8c6", vm.LiveBoardBestMoveUci);
        Assert.True(vm.LiveBoardBestIsBrilliant);
        Assert.True(vm.LiveBoardShowBestArrow);
        Assert.True(vm.LiveBoardShowTopPvArrows);

        // Scrub backward mid-game ("xem tới đâu") to ply 1 -> stops following head, pins ply 1 FEN!
        vm.JumpLiveBoardToPlyCommand.Execute(1);
        Assert.False(vm.IsLiveBoardFollowingHead);
        Assert.Equal(1, vm.LiveBoardSelectedPly);
        Assert.Equal(AfterE4Fen, vm.LiveBoardFen);
        Assert.Equal("e2e4", vm.LiveBoardLastMoveUci);

        // Ply 4 arrives live while user is inspecting ply 1 -> max ply becomes 4, but board stays pinned on ply 1!
        var summary4Plies = new GameReviewSummary
        {
            GameId = "live-match-1",
            GamePhase = "playing",
            UserColor = "b",
            LiveMoves =
            [
                .. summary3Plies.LiveMoves,
                new LiveMoveFeedItem { Ply = 4, MoveNumber = 2, Color = "b", San = "f6", Uci = "f7f6", FenBefore = AfterNf3Fen, FenAfter = AfterF6BlunderFen, EvalWhiteCp = 280, Classification = "Blunder", BestMoveUci = "b8c6" }
            ]
        };
        harness.Hub.EmitReviewSummary(summary4Plies);

        Assert.Equal(4, vm.LiveBoardMaxPly);
        Assert.False(vm.IsLiveBoardFollowingHead);
        Assert.Equal(1, vm.LiveBoardSelectedPly);
        Assert.Equal(AfterE4Fen, vm.LiveBoardFen);

        // Clicking [● Trực tiếp] (LiveBoardJumpToLiveCommand) snaps back to head (ply 4) and resumes auto-follow!
        vm.LiveBoardJumpToLiveCommand.Execute(null);
        Assert.True(vm.IsLiveBoardFollowingHead);
        Assert.Equal(4, vm.LiveBoardSelectedPly);
        Assert.Equal(AfterF6BlunderFen, vm.LiveBoardFen);
    }

    [Fact]
    public async Task GameOverTransition_AutoOpensUnifiedReviewPanel_AndSavedGamesUpdatesLiveViaSignalR()
    {
        var insights = new PlayerInsightsDto
        {
            TotalGames = 10,
            CompletedGames = 9,
            InProgressGames = 1,
            Wins = 6,
            Draws = 1,
            Losses = 2,
            WinRatePercent = 66.7,
            AverageUserAccuracyPercent = 88.4,
            BestOpeningEco = "C50",
            BestOpeningName = "Italian Game",
            BestOpeningGames = 4,
            BestOpeningWinRatePercent = 75.0
        };

        using var harness = new V3DesktopHarness(insights: insights);
        var vm = harness.ViewModel;

        await vm.SavedGames.LoadGamesAsync();
        Assert.True(vm.SavedGames.HasInsights);
        Assert.Contains("66.7%", vm.SavedGames.InsightsWinRateText);
        Assert.Contains("88.4%", vm.SavedGames.InsightsAvgAccuracyText);
        Assert.Contains("C50", vm.SavedGames.InsightsBestOpeningText);

        // 1. Live game starts -> SignalR pushes in-progress ArchivedGameSummaryDto (Result = "*")
        harness.Hub.EmitArchivedGameUpdated(new ArchivedGameSummaryDto
        {
            GameId = "live-g-77",
            Platform = "chess.com",
            Result = "*",
            UserColor = "b",
            TotalPlies = 4,
            WhitePlayer = new PlayerProfileDto { Username = "Nelson", Rating = 1300 },
            BlackPlayer = new PlayerProfileDto { Username = "Nhanduc2912", Rating = 1800 }
        });

        Assert.Single(vm.SavedGames.Games);
        Assert.Equal("live-g-77", vm.SavedGames.Games[0].GameId);
        Assert.True(vm.SavedGames.Games[0].IsInProgress);
        Assert.Equal("Đang đấu", vm.SavedGames.Games[0].ResultDisplayText);

        // 2. Live session transitions from "playing" -> "ended" ("Bạn thắng!" as Black -> "0-1")
        Assert.False(vm.IsReviewPanelOpen);
        harness.Hub.EmitReviewSummary(new GameReviewSummary
        {
            GameId = "session-77",
            ArchivedGameId = "live-g-77",
            GamePhase = "playing",
            Result = "*",
            UserColor = "b",
            UserMovesCount = 2,
            WhitePlayer = new PlayerProfileDto { Username = "Nelson", Rating = 1300 },
            BlackPlayer = new PlayerProfileDto { Username = "Nhanduc2912", Rating = 1800 }
        });
        Assert.False(vm.IsReviewPanelOpen);

        harness.Hub.EmitReviewSummary(new GameReviewSummary
        {
            GameId = "session-77",
            ArchivedGameId = "live-g-77",
            GamePhase = "ended",
            IsCompleted = true,
            Result = "0-1",
            UserColor = "b",
            UserMovesCount = 12,
            WhiteAccuracyPercent = 68.4,
            BlackAccuracyPercent = 93.2,
            UserAccuracyPercent = 93.2,
            EstimatedWhiteElo = 1250,
            EstimatedBlackElo = 2050,
            WhitePlayer = new PlayerProfileDto { Username = "Nelson", Rating = 1300 },
            BlackPlayer = new PlayerProfileDto { Username = "Nhanduc2912", Rating = 1800 }
        });

        // Tổng kết auto-opens on "playing" -> "ended" transition with unified 2-player comparison!
        Assert.True(vm.IsReviewPanelOpen);
        Assert.Equal("93.2%", vm.ActiveReviewUserAccuracyText);
        Assert.Equal("68.4%", vm.ActiveReviewOpponentAccuracyText);
        Assert.Contains("2050", vm.ActiveReviewUserEstEloText);
        Assert.Contains("1250", vm.ActiveReviewOpponentEstEloText);
        Assert.Contains("0–1", vm.ActiveReviewResultBadgeText);

        // SignalR archived game finalized -> row updates from "Đang đấu" to "0–1" automatically!
        harness.Hub.EmitArchivedGameUpdated(new ArchivedGameSummaryDto
        {
            GameId = "live-g-77",
            Platform = "chess.com",
            Result = "0-1",
            UserColor = "b",
            TotalPlies = 24,
            WhiteAccuracyPercent = 68.4,
            BlackAccuracyPercent = 93.2,
            WhitePlayer = new PlayerProfileDto { Username = "Nelson", Rating = 1300 },
            BlackPlayer = new PlayerProfileDto { Username = "Nhanduc2912", Rating = 1800 }
        });

        Assert.Single(vm.SavedGames.Games);
        Assert.False(vm.SavedGames.Games[0].IsInProgress);
        Assert.Equal("0–1", vm.SavedGames.Games[0].ResultDisplayText);
    }

    [Fact]
    public void AllDesktopAxamlFiles_ContainZeroEmojisAndUseFramelessMonolithicChrome()
    {
        var repoRoot = FindDesktopProjectDirectory();
        var axamlFiles = Directory.GetFiles(repoRoot, "*.axaml", SearchOption.AllDirectories);
        Assert.NotEmpty(axamlFiles);

        foreach (var file in axamlFiles)
        {
            var content = File.ReadAllText(file, Encoding.UTF8);
            foreach (var rune in content.EnumerateRunes())
            {
                var v = rune.Value;
                var isEmoji =
                    (v >= 0x1F300 && v <= 0x1FAFF) ||
                    (v >= 0x2600 && v <= 0x27BF) ||
                    v == 0xFE0F;
                Assert.False(isEmoji, $"Forbidden emoji U+{v:X4} ('{rune}') found in {Path.GetFileName(file)}");
            }
        }

        var mainWindowXaml = File.ReadAllText(Path.Combine(repoRoot, "Views", "MainWindow.axaml"), Encoding.UTF8);
        Assert.Contains("ExtendClientAreaToDecorationsHint=\"True\"", mainWindowXaml);
        Assert.Contains("ExtendClientAreaChromeHints=\"NoChrome\"", mainWindowXaml);
        Assert.Contains("ExtendClientAreaTitleBarHeightHint=\"-1\"", mainWindowXaml);
    }

    private static string FindDesktopProjectDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "desktop-app", "Kazak.Desktop");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate desktop-app/Kazak.Desktop from test base directory.");
    }

    private static ArchivedGameDetailDto CreateArchivedDetail(string id, string white, string black) => new()
    {
        Summary = new ArchivedGameSummaryDto
        {
            GameId = id,
            Platform = "chess.com",
            Result = "1-0",
            UserColor = "w",
            TotalPlies = 2,
            WhitePlayer = new PlayerProfileDto { Username = white, Rating = 1850 },
            BlackPlayer = new PlayerProfileDto { Username = black, Rating = 1300 },
            WhiteAccuracyPercent = 92.0,
            BlackAccuracyPercent = 75.0
        },
        Moves =
        [
            new ArchivedGameMoveDto { Ply = 1, MoveNumber = 1, Color = "w", FenBefore = StartFen, FenAfter = AfterE4Fen, PlayedMoveUci = "e2e4", PlayedMoveSan = "e4", Classification = "Book" },
            new ArchivedGameMoveDto { Ply = 2, MoveNumber = 1, Color = "b", FenBefore = AfterE4Fen, FenAfter = AfterE5Fen, PlayedMoveUci = "e7e5", PlayedMoveSan = "e5", Classification = "Best" }
        ]
    };

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 2500)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(predicate());
    }

    private sealed class V3DesktopHarness : IDisposable
    {
        private readonly FakeHttpMessageHandler _handler;
        private readonly KazakApiClient _api;
        private readonly FakeProcessManager _pm = new();

        public ViewModelToggleFuzzTests.FakeHubClient Hub { get; } = new();
        public MainWindowViewModel ViewModel { get; }

        public V3DesktopHarness(
            IReadOnlyList<ArchivedGameSummaryDto>? archivedGames = null,
            Dictionary<string, ArchivedGameDetailDto>? details = null,
            PlayerInsightsDto? insights = null)
        {
            var settings = new KazakSettings();
            var games = archivedGames?.ToList() ?? [];
            var detailMap = details ?? new Dictionary<string, ArchivedGameDetailDto>(StringComparer.Ordinal);

            _handler = new FakeHttpMessageHandler(async (req, ct) =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/api/analyze/status")
                {
                    return Json(new BackendStatusResponse
                    {
                        StockfishAlive = true,
                        Extension = new ExtensionStatus { Connected = true, Version = "3.0.0" }
                    });
                }

                if (path == "/api/settings")
                {
                    if (req.Method == HttpMethod.Get)
                        return Json(settings);
                    var body = await req.Content!.ReadAsStringAsync(ct);
                    settings = JsonSerializer.Deserialize<KazakSettings>(body, JsonOptions) ?? settings;
                    return Json(settings);
                }

                if (path == "/api/analyze/latest")
                    return new HttpResponseMessage(HttpStatusCode.NoContent);

                if (path == "/api/games/insights")
                    return Json(insights ?? new PlayerInsightsDto());

                if (path == "/api/games" && req.Method == HttpMethod.Get)
                    return Json(games);

                if (path == "/api/games/import-pgn" && req.Method == HttpMethod.Post)
                {
                    var imported = CreateArchivedDetail("imported-v3", "WhitePgn", "BlackPgn");
                    detailMap["imported-v3"] = imported;
                    return Json(imported);
                }

                if (path.StartsWith("/api/games/", StringComparison.Ordinal) && req.Method == HttpMethod.Get)
                {
                    var id = path["/api/games/".Length..];
                    return detailMap.TryGetValue(id, out var found)
                        ? Json(found)
                        : new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            _api = new KazakApiClient("http://localhost:5149", _handler);
            ViewModel = new MainWindowViewModel(
                new AppStartupOptions { BackendUrl = "http://localhost:5149", AutoStartBackend = false },
                _api,
                _pm,
                localization: new LocalizationService { Language = "vi" },
                marshalToUi: action => action(),
                engineDebounceDelay: TimeSpan.FromMilliseconds(15),
                hubClient: Hub);
        }

        private static HttpResponseMessage Json<T>(T payload) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
            };

        public void Dispose()
        {
            ViewModel.Dispose();
            Hub.Dispose();
            _pm.Dispose();
            _api.Dispose();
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
