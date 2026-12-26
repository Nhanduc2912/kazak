using System.Diagnostics;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Tests;

public sealed class SavedGamesViewModelTests
{
    [Fact]
    public async Task LoadGamesAsync_PopulatesRowsPlayersAccuracyOpeningAndBadges()
    {
        var game = CreateSampleGame(
            gameId: "game-1",
            platform: "chess.com",
            whiteName: "MagnusCarlsen",
            whiteRating: 2850,
            blackName: "Hikaru",
            blackRating: 2820,
            result: "1-0",
            eco: "C50",
            openingName: "Italian Game",
            totalPlies: 67,
            isDeepReviewed: true,
            reviewDepth: 14,
            whiteAccuracy: 94.2,
            blackAccuracy: 87.6,
            brilliant: 2,
            blunder: 1);

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([game])
        };
        var loc = new LocalizationService { Language = "vi" };
        using var vm = new SavedGamesViewModel(api, loc, new FakeBrowserLauncherService());

        await vm.LoadGamesAsync();

        Assert.False(vm.IsLoading);
        Assert.False(vm.HasError);
        Assert.False(vm.IsEmpty);
        Assert.True(vm.HasGames);
        Assert.Single(vm.Games);
        Assert.Equal("1 ván", vm.GamesCountBadgeText);

        var row = vm.Games[0];
        Assert.Equal("game-1", row.GameId);
        Assert.Equal("Chess.com", row.PlatformBadgeText);
        Assert.Equal("MagnusCarlsen", row.WhiteName);
        Assert.Equal("(2850)", row.WhiteRatingText);
        Assert.Equal("Hikaru", row.BlackName);
        Assert.Equal("(2820)", row.BlackRatingText);
        Assert.Equal("1–0", row.ResultDisplayText);
        Assert.True(row.IsWhiteWin);
        Assert.Equal(OpeningLocalizer.FormatOpening("C50", "Italian Game", "vi"), row.OpeningDisplayText);
        Assert.Equal("94.2%", row.WhiteAccuracyText);
        Assert.Equal("87.6%", row.BlackAccuracyText);
        Assert.Equal(34, row.FullMovesCount);
        Assert.Equal("34 nước", row.MovesCountText);
        Assert.True(row.HasBrilliantCount);
        Assert.Equal("!! 2", row.BrilliantBadgeText);
        Assert.True(row.HasBlunderCount);
        Assert.Equal("?? 1", row.BlunderBadgeText);
        Assert.Equal("d14", row.ReviewDepthBadgeText);
    }

    [Fact]
    public async Task EmptyStates_DistinguishArchiveEmptyVsFilteredEmptyAndClearFiltersRecovers()
    {
        var sample = CreateSampleGame("g-chess", platform: "chess.com", whiteName: "Alice", blackName: "Bob");
        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, platform, search, _, _) =>
            {
                if (string.IsNullOrEmpty(platform) && string.IsNullOrEmpty(search))
                    return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([]);
                return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([]);
            }
        };

        var loc = new LocalizationService { Language = "en" };
        using var vm = new SavedGamesViewModel(
            api,
            loc,
            new FakeBrowserLauncherService(),
            searchDebounceDelay: TimeSpan.FromMilliseconds(20));

        // 1. Archive empty (no active filters)
        await vm.LoadGamesAsync();
        Assert.True(vm.IsEmpty);
        Assert.True(vm.IsArchiveEmpty);
        Assert.False(vm.IsFilteredEmpty);
        Assert.Equal("No games saved yet", vm.EmptyStateTitle);

        // 2. Filtered empty (platform filter active)
        api.GetGamesHandler = (_, _, platform, search, _, _) =>
        {
            if (platform == "lichess" || !string.IsNullOrEmpty(search))
                return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([]);
            return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([sample]);
        };

        await vm.SelectPlatformCommand.ExecuteAsync("lichess");
        Assert.True(vm.IsEmpty);
        Assert.True(vm.IsFilteredEmpty);
        Assert.False(vm.IsArchiveEmpty);
        Assert.Equal("No games match your filter", vm.EmptyStateTitle);

        // 3. Clear filters reloads full list
        await vm.ClearFiltersCommand.ExecuteAsync(null);
        Assert.False(vm.HasActiveFilters);
        Assert.True(vm.IsPlatformAll);
        Assert.False(vm.IsEmpty);
        Assert.Single(vm.Games);
        Assert.Equal("g-chess", vm.Games[0].GameId);
    }

    [Fact]
    public async Task LoadGamesAsync_ErrorStateAndRetryRecovery()
    {
        var shouldFail = true;
        var sample = CreateSampleGame("g-ok");

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) =>
            {
                if (shouldFail)
                    throw new HttpRequestException("Backend offline (503)");
                return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([sample]);
            }
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService(), new FakeBrowserLauncherService());

        await vm.LoadGamesAsync();
        Assert.True(vm.HasError);
        Assert.Contains("Backend offline", vm.ErrorMessage);
        Assert.False(vm.IsEmpty);
        Assert.False(vm.IsLoading);

        shouldFail = false;
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.False(vm.HasError);
        Assert.Equal(string.Empty, vm.ErrorMessage);
        Assert.Single(vm.Games);
        Assert.Equal("g-ok", vm.Games[0].GameId);
    }

    [Fact]
    public async Task SearchDebounceAndPlatformFilter_CoalesceTypingAndPassFiltersToApi()
    {
        var queries = new List<(string? Platform, string? Search)>();
        var finalQueryTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, platform, search, _, _) =>
            {
                lock (queries)
                {
                    queries.Add((platform, search));
                }

                if (search == "sicilian")
                {
                    finalQueryTcs.TrySetResult(true);
                    return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                        CreateSampleGame("g-sicilian", platform: platform ?? "lichess", eco: "B90", openingName: "Sicilian Defense: Najdorf")
                    ]);
                }

                return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([]);
            }
        };

        using var vm = new SavedGamesViewModel(
            api,
            new LocalizationService(),
            new FakeBrowserLauncherService(),
            searchDebounceDelay: TimeSpan.FromMilliseconds(50));

        await vm.SelectPlatformCommand.ExecuteAsync("lichess");
        Assert.True(vm.IsPlatformLichess);

        // Rapid typing should coalesce into a single debounced call for "sicilian".
        vm.SearchQuery = "s";
        vm.SearchQuery = "si";
        vm.SearchQuery = "sic";
        vm.SearchQuery = "sicilian";

        var completed = await Task.WhenAny(finalQueryTcs.Task, Task.Delay(2000));
        Assert.Same(finalQueryTcs.Task, completed);

        // Wait briefly for marshal completion.
        var deadline = DateTime.UtcNow.AddMilliseconds(1000);
        while (vm.Games.Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.Single(vm.Games);
        Assert.Equal("g-sicilian", vm.Games[0].GameId);
        lock (queries)
        {
            Assert.DoesNotContain(queries, q => q.Search is "s" or "si" or "sic");
            Assert.Contains(queries, q => q.Platform == "lichess" && q.Search == "sicilian");
        }
    }

    [Fact]
    public async Task OutOfOrderSearchCancellationGuard_NeverRendersStaleResults()
    {
        var firstRequestStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstRequest = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstWasCancelled = false;

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = async (_, _, _, search, _, ct) =>
            {
                if (search == "slow")
                {
                    firstRequestStarted.TrySetResult(true);
                    using var reg = ct.Register(() => firstWasCancelled = true);
                    // Intentionally ignore ct here to also verify sequence guard if a provider doesn't throw on cancel.
                    await releaseFirstRequest.Task.ConfigureAwait(false);
                    return [CreateSampleGame("stale-game", whiteName: "StalePlayer")];
                }

                return [CreateSampleGame("fresh-game", whiteName: "FreshPlayer")];
            }
        };

        using var vm = new SavedGamesViewModel(
            api,
            new LocalizationService(),
            new FakeBrowserLauncherService(),
            searchDebounceDelay: TimeSpan.FromMilliseconds(10));

        vm.SearchQuery = "slow";
        var firstStarted = await Task.WhenAny(firstRequestStarted.Task, Task.Delay(1500));
        Assert.Same(firstRequestStarted.Task, firstStarted);

        // Issue newer search while "slow" is still in flight.
        vm.SearchQuery = "fast";
        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        while ((vm.Games.Count == 0 || vm.Games[0].GameId != "fresh-game") && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(firstWasCancelled);
        Assert.Single(vm.Games);
        Assert.Equal("fresh-game", vm.Games[0].GameId);

        // Now release the stale first response — sequence guard MUST drop it!
        releaseFirstRequest.TrySetResult(true);
        await Task.Delay(60);

        Assert.Single(vm.Games);
        Assert.Equal("fresh-game", vm.Games[0].GameId);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task TwoStepInlineDeleteConfirmation_CancelPreservesAndConfirmDeletes()
    {
        var deletedIds = new List<string>();
        var g1 = CreateSampleGame("game-1", whiteName: "PlayerA");
        var g2 = CreateSampleGame("game-2", whiteName: "PlayerB");

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([g1, g2]),
            DeleteGameHandler = (id, _) =>
            {
                deletedIds.Add(id);
                return Task.FromResult(true);
            }
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService(), new FakeBrowserLauncherService());
        await vm.LoadGamesAsync();

        var row1 = vm.Games[0];
        var row2 = vm.Games[1];

        // Step 1: RequestDelete opens inline confirmation without calling API.
        row1.RequestDeleteCommand.Execute(null);
        Assert.Equal("game-1", vm.PendingDeleteGameId);
        Assert.True(row1.IsConfirmingDelete);
        Assert.False(row2.IsConfirmingDelete);
        Assert.Empty(deletedIds);

        // Cancel preserves item and never touches API.
        row1.CancelDeleteCommand.Execute(null);
        Assert.Null(vm.PendingDeleteGameId);
        Assert.False(row1.IsConfirmingDelete);
        Assert.Equal(2, vm.Games.Count);
        Assert.Empty(deletedIds);

        // Confirm without pending state is ignored safely.
        await vm.ConfirmDeleteCommand.ExecuteAsync("game-1");
        Assert.Empty(deletedIds);

        // Request on row1 then switch to row2 cancels row1 confirmation automatically.
        row1.RequestDeleteCommand.Execute(null);
        row2.RequestDeleteCommand.Execute(null);
        Assert.Equal("game-2", vm.PendingDeleteGameId);
        Assert.False(row1.IsConfirmingDelete);
        Assert.True(row2.IsConfirmingDelete);

        // Step 2: Confirm delete calls API and removes item from collection.
        await row2.ConfirmDeleteCommand.ExecuteAsync(null);
        Assert.Single(deletedIds);
        Assert.Equal("game-2", deletedIds[0]);
        Assert.Null(vm.PendingDeleteGameId);
        Assert.Single(vm.Games);
        Assert.Equal("game-1", vm.Games[0].GameId);
        Assert.True(vm.HasStatusMessage);
        Assert.False(vm.IsStatusError);
    }

    [Fact]
    public async Task OpenGameCommand_RaisesOpenGameRequestedWithGameId()
    {
        var openedIds = new List<string>();
        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                CreateSampleGame("game-42")
            ])
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService(), new FakeBrowserLauncherService());
        vm.OpenGameRequested += id => openedIds.Add(id);

        await vm.LoadGamesAsync();
        vm.Games[0].OpenGameCommand.Execute(null);

        Assert.Single(openedIds);
        Assert.Equal("game-42", openedIds[0]);
    }

    [Fact]
    public async Task PlayerProfileCommands_RouteThroughBrowserLauncherAndRejectUnsafeLinks()
    {
        var launcher = new FakeBrowserLauncherService();
        var chessComGame = CreateSampleGame(
            "g-chess",
            platform: "chess.com",
            whiteName: "Hikaru",
            whiteProfileUrl: "https://www.chess.com/member/Hikaru",
            blackName: "DanielNaroditsky",
            blackProfileUrl: null); // Inferred from chess.com + username

        var pgnGame = CreateSampleGame(
            "g-pgn",
            platform: "pgn",
            whiteName: "LocalWhite",
            whiteProfileUrl: "javascript:alert(1)",
            blackName: "LocalBlack",
            blackProfileUrl: null);

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                chessComGame,
                pgnGame
            ])
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService(), launcher);
        await vm.LoadGamesAsync();

        var chessRow = vm.Games[0];
        Assert.True(chessRow.CanOpenWhiteProfile);
        Assert.True(chessRow.CanOpenBlackProfile);

        chessRow.OpenWhiteProfileCommand.Execute(null);
        chessRow.OpenBlackProfileCommand.Execute(null);

        Assert.Equal(2, launcher.OpenedProfileUrls.Count);
        Assert.Equal("https://www.chess.com/member/Hikaru", launcher.OpenedProfileUrls[0]);
        Assert.Equal("https://www.chess.com/member/DanielNaroditsky", launcher.OpenedProfileUrls[1]);

        var pgnRow = vm.Games[1];
        Assert.False(pgnRow.CanOpenWhiteProfile);
        Assert.False(pgnRow.CanOpenBlackProfile);
        Assert.False(pgnRow.OpenWhiteProfileCommand.CanExecute(null));
        Assert.False(pgnRow.OpenBlackProfileCommand.CanExecute(null));
    }

    [Fact]
    public async Task ExportPgnCommand_CopiesExportedPgnAndSetsStatusFeedback()
    {
        const string expectedPgn = "[Event \"Rated Blitz\"]\n1. e4 e5 2. Nf3 Nc6 1-0";
        var copiedTexts = new List<string>();
        var exportedEvents = new List<(string Id, string Pgn)>();

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                CreateSampleGame("g-export")
            ]),
            ExportPgnHandler = (id, _) => Task.FromResult<string?>(id == "g-export" ? expectedPgn : null)
        };

        using var vm = new SavedGamesViewModel(
            api,
            new LocalizationService { Language = "en" },
            new FakeBrowserLauncherService(),
            copyToClipboard: text =>
            {
                copiedTexts.Add(text);
                return Task.CompletedTask;
            });

        vm.PgnExported += (id, pgn) => exportedEvents.Add((id, pgn));

        await vm.LoadGamesAsync();
        await vm.Games[0].ExportPgnCommand.ExecuteAsync(null);

        Assert.Single(copiedTexts);
        Assert.Equal(expectedPgn, copiedTexts[0]);
        Assert.Single(exportedEvents);
        Assert.Equal(("g-export", expectedPgn), exportedEvents[0]);
        Assert.True(vm.HasStatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.Contains("copied", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportPgnCommand_ImportsGameClosesDrawerAndOpensOnBoard()
    {
        var openedIds = new List<string>();
        PgnImportRequestDto? capturedRequest = null;

        var importedSummary = CreateSampleGame(
            gameId: "imported-99",
            platform: "pgn",
            whiteName: "Kasparov",
            blackName: "Topalov",
            result: "1-0",
            eco: "B07",
            openingName: "Pirc Defense");

        using var api = new FakeSavedGamesApiClient
        {
            ImportPgnHandler = (req, _) =>
            {
                capturedRequest = req;
                return Task.FromResult<ArchivedGameDetailDto?>(new ArchivedGameDetailDto
                {
                    Summary = importedSummary,
                    Pgn = req.Pgn
                });
            }
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService { Language = "vi" }, new FakeBrowserLauncherService());
        vm.OpenGameRequested += id => openedIds.Add(id);

        vm.ToggleImportPgnCommand.Execute(null);
        Assert.True(vm.IsImportPgnOpen);
        Assert.False(vm.CanImportPgn);

        vm.ImportPgnText = "[Event \"Wijk aan Zee\"]\n1. e4 d6 2. d4 Nf6 1-0";
        Assert.True(vm.CanImportPgn);

        await vm.ImportPgnCommand.ExecuteAsync(null);

        Assert.NotNull(capturedRequest);
        Assert.Equal("pgn", capturedRequest!.Platform);
        Assert.False(vm.IsImportPgnOpen);
        Assert.Equal(string.Empty, vm.ImportPgnText);
        Assert.False(vm.HasImportPgnError);
        Assert.Single(vm.Games);
        Assert.Equal("imported-99", vm.Games[0].GameId);
        Assert.Single(openedIds);
        Assert.Equal("imported-99", openedIds[0]);
    }

    [Fact]
    public async Task DeepReview_GuardsInFlightUpdatesLiveProgressAndRefreshesOnComplete()
    {
        var startCalls = 0;
        var loadCalls = 0;
        var isCompletedOnServer = false;

        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) =>
            {
                Interlocked.Increment(ref loadCalls);
                var dto = CreateSampleGame(
                    "g-review",
                    isDeepReviewed: isCompletedOnServer,
                    reviewDepth: isCompletedOnServer ? 14 : null,
                    whiteAccuracy: isCompletedOnServer ? 91.5 : 0,
                    blackAccuracy: isCompletedOnServer ? 84.0 : 0,
                    brilliant: isCompletedOnServer ? 1 : 0);
                return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([dto]);
            },
            StartBatchReviewHandler = (id, _, _) =>
            {
                Interlocked.Increment(ref startCalls);
                return Task.FromResult<BatchReviewProgressDto?>(new BatchReviewProgressDto
                {
                    GameId = id,
                    CompletedPlies = 1,
                    TotalPlies = 40,
                    TargetDepth = 14,
                    PercentComplete = 2.5,
                    Status = "running",
                    CurrentMoveSan = "e4"
                });
            }
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService { Language = "en" }, new FakeBrowserLauncherService());
        await vm.LoadGamesAsync();

        var row = vm.Games[0];
        Assert.False(row.IsDeepReviewInFlight);
        Assert.True(row.CanStartDeepReview);

        await row.StartDeepReviewCommand.ExecuteAsync(null);
        Assert.Equal(1, startCalls);
        Assert.True(row.IsDeepReviewInFlight);
        Assert.False(row.CanStartDeepReview);
        Assert.Equal(2.5, row.ReviewProgressPercent);
        Assert.Contains("e4", row.ReviewProgressText);

        // Duplicate start while already running is guarded cleanly.
        await vm.StartDeepReviewCommand.ExecuteAsync("g-review");
        Assert.Equal(1, startCalls);

        // Mid-run SignalR progress update.
        vm.ApplyBatchReviewProgress(new BatchReviewProgressDto
        {
            GameId = "g-review",
            CompletedPlies = 20,
            TotalPlies = 40,
            TargetDepth = 14,
            PercentComplete = 50.0,
            Status = "running",
            CurrentMoveSan = "Nf3"
        });
        Assert.Equal(50.0, row.ReviewProgressPercent);
        Assert.Contains("50%", row.ReviewProgressText);
        Assert.Contains("Nf3", row.ReviewProgressText);

        // Completion triggers archive refresh so row gets updated accuracy & badges.
        isCompletedOnServer = true;
        var loadsBeforeComplete = Volatile.Read(ref loadCalls);
        vm.ApplyBatchReviewProgress(new BatchReviewProgressDto
        {
            GameId = "g-review",
            CompletedPlies = 40,
            TotalPlies = 40,
            TargetDepth = 14,
            PercentComplete = 100.0,
            Status = "completed"
        });

        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        while (Volatile.Read(ref loadCalls) <= loadsBeforeComplete && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(Volatile.Read(ref loadCalls) > loadsBeforeComplete);
        Assert.Single(vm.Games);
        Assert.False(vm.Games[0].IsDeepReviewInFlight);
        Assert.True(vm.Games[0].IsDeepReviewed);
        Assert.Equal("91.5%", vm.Games[0].WhiteAccuracyText);
        Assert.Equal("84.0%", vm.Games[0].BlackAccuracyText);
        Assert.Equal("!! 1", vm.Games[0].BrilliantBadgeText);
    }

    [Fact]
    public async Task LocalizationSwitch_UpdatesViewModelLabelsAndRowBilingualOpenings()
    {
        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                CreateSampleGame("g-i18n", eco: "C60", openingName: "Ruy Lopez", totalPlies: 20)
            ])
        };

        var loc = new LocalizationService { Language = "vi" };
        using var vm = new SavedGamesViewModel(api, loc, new FakeBrowserLauncherService());
        await vm.LoadGamesAsync();

        var row = vm.Games[0];
        Assert.Equal("Lịch sử ván đấu", vm.TitleText);
        Assert.Equal("Tất cả", vm.FilterAllText);
        Assert.Equal("Mở bàn cờ", row.OpenBoardLabel);
        Assert.Equal("10 nước", row.MovesCountText);
        Assert.Contains("Khai cuộc Tây Ban Nha", row.OpeningDisplayText);

        // Switch runtime language to English — all ViewModel and row properties react immediately.
        loc.Language = "en";

        Assert.Equal("Saved Games", vm.TitleText);
        Assert.Equal("All", vm.FilterAllText);
        Assert.Equal("Open Board", row.OpenBoardLabel);
        Assert.Equal("10 moves", row.MovesCountText);
        Assert.Equal("C60 · Ruy Lopez", row.OpeningDisplayText);
    }

    [Fact]
    public async Task DeleteFailure_PreservesRowAndSetsErrorStatus()
    {
        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                CreateSampleGame("g-keep")
            ]),
            DeleteGameHandler = (_, _) => Task.FromResult(false)
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService { Language = "en" }, new FakeBrowserLauncherService());
        await vm.LoadGamesAsync();

        var row = vm.Games[0];
        row.RequestDeleteCommand.Execute(null);
        await row.ConfirmDeleteCommand.ExecuteAsync(null);

        Assert.Single(vm.Games);
        Assert.Equal("g-keep", vm.Games[0].GameId);
        Assert.Null(vm.PendingDeleteGameId);
        Assert.False(row.IsDeleting);
        Assert.True(vm.HasStatusMessage);
        Assert.True(vm.IsStatusError);
    }

    [Fact]
    public async Task ImportPgnFailureAndExportMissing_SurfaceInlineErrorsGracefully()
    {
        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                CreateSampleGame("g-nopgn")
            ]),
            ImportPgnHandler = (_, _) => Task.FromResult<ArchivedGameDetailDto?>(null),
            ExportPgnHandler = (_, _) => Task.FromResult<string?>(null)
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService { Language = "en" }, new FakeBrowserLauncherService());
        await vm.LoadGamesAsync();

        vm.ToggleImportPgnCommand.Execute(null);
        vm.ImportPgnText = "invalid-pgn-content";
        await vm.ImportPgnCommand.ExecuteAsync(null);

        Assert.True(vm.IsImportPgnOpen);
        Assert.True(vm.HasImportPgnError);

        await vm.Games[0].ExportPgnCommand.ExecuteAsync(null);
        Assert.True(vm.HasStatusMessage);
        Assert.True(vm.IsStatusError);
    }

    [Fact]
    public async Task DeepReviewFailedAndCancelled_ClearsInFlightStateAndReportsStatus()
    {
        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                CreateSampleGame("g-fail")
            ])
        };

        using var vm = new SavedGamesViewModel(api, new LocalizationService { Language = "en" }, new FakeBrowserLauncherService());
        await vm.LoadGamesAsync();
        var row = vm.Games[0];

        vm.ApplyBatchReviewProgress(new BatchReviewProgressDto
        {
            GameId = "g-fail",
            CompletedPlies = 5,
            TotalPlies = 20,
            PercentComplete = 25,
            Status = "running"
        });
        Assert.True(row.IsDeepReviewInFlight);

        vm.ApplyBatchReviewProgress(new BatchReviewProgressDto
        {
            GameId = "g-fail",
            CompletedPlies = 5,
            TotalPlies = 20,
            PercentComplete = 25,
            Status = "failed",
            ErrorMessage = "Stockfish busy"
        });

        Assert.False(row.IsDeepReviewInFlight);
        Assert.True(row.CanStartDeepReview);
        Assert.True(vm.IsStatusError);
        Assert.Equal("Stockfish busy", vm.StatusMessage);
    }

    [Fact]
    public async Task LichessProfileInferenceAndClearSearch_WorkCleanly()
    {
        var launcher = new FakeBrowserLauncherService();
        using var api = new FakeSavedGamesApiClient
        {
            GetGamesHandler = (_, _, _, _, _, _) => Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([
                CreateSampleGame(
                    "g-lichess",
                    platform: "lichess",
                    whiteName: "DrNykterstein",
                    whiteProfileUrl: null,
                    blackName: "penguingim1",
                    blackProfileUrl: null)
            ])
        };

        using var vm = new SavedGamesViewModel(
            api,
            new LocalizationService(),
            launcher,
            searchDebounceDelay: TimeSpan.FromMilliseconds(200));

        await vm.LoadGamesAsync();
        var row = vm.Games[0];

        Assert.Equal("Lichess", row.PlatformBadgeText);
        Assert.True(row.CanOpenWhiteProfile);
        Assert.True(row.CanOpenBlackProfile);

        row.OpenWhiteProfileCommand.Execute(null);
        row.OpenBlackProfileCommand.Execute(null);

        Assert.Equal(["https://lichess.org/@/DrNykterstein", "https://lichess.org/@/penguingim1"], launcher.OpenedProfileUrls);

        vm.SearchQuery = "DrNyk";
        Assert.True(vm.HasSearchQuery);
        await vm.ClearSearchCommand.ExecuteAsync(null);
        Assert.False(vm.HasSearchQuery);
        Assert.Equal(string.Empty, vm.SearchQuery);
    }

    private static ArchivedGameSummaryDto CreateSampleGame(
        string gameId,
        string platform = "chess.com",
        string whiteName = "WhitePlayer",
        int? whiteRating = 1600,
        string? whiteProfileUrl = null,
        string blackName = "BlackPlayer",
        int? blackRating = 1580,
        string? blackProfileUrl = null,
        string result = "1-0",
        string? eco = "C50",
        string? openingName = "Italian Game",
        int totalPlies = 40,
        bool isDeepReviewed = false,
        int? reviewDepth = null,
        double whiteAccuracy = 0,
        double blackAccuracy = 0,
        int brilliant = 0,
        int blunder = 0)
    {
        return new ArchivedGameSummaryDto
        {
            GameId = gameId,
            Platform = platform,
            StartedAtUtc = new DateTime(2026, 3, 15, 14, 30, 0, DateTimeKind.Utc),
            WhitePlayer = new PlayerProfileDto
            {
                Username = whiteName,
                Rating = whiteRating,
                ProfileUrl = whiteProfileUrl,
                Platform = platform
            },
            BlackPlayer = new PlayerProfileDto
            {
                Username = blackName,
                Rating = blackRating,
                ProfileUrl = blackProfileUrl,
                Platform = platform
            },
            Result = result,
            TimeControl = "3+0",
            OpeningEco = eco,
            OpeningName = openingName,
            TotalPlies = totalPlies,
            IsDeepReviewed = isDeepReviewed,
            ReviewDepth = reviewDepth,
            WhiteAccuracyPercent = whiteAccuracy,
            BlackAccuracyPercent = blackAccuracy,
            Counts = new TenTierCountsDto
            {
                Brilliant = brilliant,
                Blunder = blunder
            }
        };
    }

    private sealed class FakeSavedGamesApiClient : IKazakApiClient
    {
        public Uri BaseAddress { get; } = new("http://localhost:5199/");

        public Func<int, int, string?, string?, string?, CancellationToken, Task<IReadOnlyList<ArchivedGameSummaryDto>>>? GetGamesHandler { get; set; }
        public Func<string, int?, CancellationToken, Task<BatchReviewProgressDto?>>? StartBatchReviewHandler { get; set; }
        public Func<PgnImportRequestDto, CancellationToken, Task<ArchivedGameDetailDto?>>? ImportPgnHandler { get; set; }
        public Func<string, CancellationToken, Task<string?>>? ExportPgnHandler { get; set; }
        public Func<string, CancellationToken, Task<bool>>? DeleteGameHandler { get; set; }

        public Task<BackendStatusResponse?> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<BackendStatusResponse?>(null);

        public Task<AnalysisResult?> GetLatestAnalysisAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<AnalysisResult?>(null);

        public Task<KazakSettings?> GetSettingsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<KazakSettings?>(null);

        public Task<KazakSettings?> PutSettingsAsync(KazakSettings settings, CancellationToken cancellationToken = default)
            => Task.FromResult<KazakSettings?>(settings);

        public Task<bool> IsReachableAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task<IReadOnlyList<ArchivedGameSummaryDto>> GetArchivedGamesAsync(
            int limit = 50,
            int offset = 0,
            string? platform = null,
            string? search = null,
            string? opening = null,
            CancellationToken cancellationToken = default)
        {
            if (GetGamesHandler != null)
                return GetGamesHandler(limit, offset, platform, search, opening, cancellationToken);
            return Task.FromResult<IReadOnlyList<ArchivedGameSummaryDto>>([]);
        }

        public Task<BatchReviewProgressDto?> StartBatchReviewAsync(
            string gameId,
            int? targetDepth = null,
            CancellationToken cancellationToken = default)
        {
            if (StartBatchReviewHandler != null)
                return StartBatchReviewHandler(gameId, targetDepth, cancellationToken);
            return Task.FromResult<BatchReviewProgressDto?>(null);
        }

        public Task<ArchivedGameDetailDto?> ImportPgnAsync(
            PgnImportRequestDto request,
            CancellationToken cancellationToken = default)
        {
            if (ImportPgnHandler != null)
                return ImportPgnHandler(request, cancellationToken);
            return Task.FromResult<ArchivedGameDetailDto?>(null);
        }

        public Task<string?> ExportPgnAsync(
            string gameId,
            CancellationToken cancellationToken = default)
        {
            if (ExportPgnHandler != null)
                return ExportPgnHandler(gameId, cancellationToken);
            return Task.FromResult<string?>(null);
        }

        public Task<bool> DeleteArchivedGameAsync(
            string gameId,
            CancellationToken cancellationToken = default)
        {
            if (DeleteGameHandler != null)
                return DeleteGameHandler(gameId, cancellationToken);
            return Task.FromResult(false);
        }

        public void Dispose() { }
    }

    private sealed class FakeBrowserLauncherService : IBrowserLauncherService
    {
        public List<string> OpenedProfileUrls { get; } = [];

        public DetectedBrowser? DetectBrowser() => null;
        public DetectedBrowser? DetectDefaultBrowser() => null;
        public IReadOnlyList<DetectedBrowser> DetectAllBrowsers() => [];
        public IReadOnlyList<DetectedBrowserProfile> DetectProfiles(DetectedBrowser? browser) => [];
        public BrowserExtensionDiagnostics InspectExtensionStatus(
            DetectedBrowser? browser, DetectedBrowserProfile? profile, string? appRoot,
            bool isExtensionConnectedLive, string? liveExtensionVersion, string appVersion)
            => new(false, null, null, null, null, false, isExtensionConnectedLive, liveExtensionVersion, "folder_missing");
        public string ResolveProfileDirectory() => string.Empty;
        public string? ResolveExtensionDirectory(string? appRoot = null) => null;

        public ProcessStartInfo BuildLaunchStartInfo(string browserPath, string profileDir, string extensionDir, string? startUrl = null)
            => new(browserPath);

        public ProcessStartInfo BuildUserProfileLaunchStartInfo(string browserPath, string profileId, string? startUrl = null)
            => new(browserPath);

        public BrowserLaunchResult LaunchIsolatedBrowser(string? appRoot = null, string? startUrl = null)
            => new(false);

        public BrowserLaunchResult LaunchBrowser(DetectedBrowser browser, DetectedBrowserProfile? profile = null, string? appRoot = null, string? startUrl = null)
            => new(false);

        public bool IsExtensionOutdated(string? extensionVersion, string appVersion) => false;

        public bool TryOpenPlayerProfile(string? profileUrl)
        {
            if (!BrowserLauncherService.IsAllowedPlayerProfileUrl(profileUrl, out var normalized))
                return false;

            OpenedProfileUrls.Add(normalized);
            return true;
        }
    }
}
