using System.Diagnostics;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;
using Kazak.Desktop.Views.Controls;

namespace Kazak.Desktop.Tests;

public sealed class VirtualBoardViewModelTests
{
    // =========================================================================
    // DesktopChessBoard Pure Legal Engine Tests
    // =========================================================================

    [Fact]
    public void DesktopChessBoard_StartPos_Generates20LegalMoves_AndPlaysE4()
    {
        var board = DesktopChessBoard.CreateStartingPosition();
        Assert.Equal(20, board.GenerateAllLegalMoves().Count);

        var e2Moves = board.GetLegalMovesFrom("e2");
        Assert.Equal(2, e2Moves.Count);
        Assert.Contains(e2Moves, m => m.ToSquare == "e3");
        Assert.Contains(e2Moves, m => m.ToSquare == "e4");

        var move = board.TryMakeMove("e2", "e4");
        Assert.NotNull(move);
        Assert.Equal("e2e4", move!.Uci);
        Assert.Equal("e4", move.San);
        Assert.Equal("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1", move.FenAfter);
        Assert.False(move.BoardAfter.WhiteToMove);
    }

    [Fact]
    public void DesktopChessBoard_Castling_KingsideAndQueenside_AndBlocksWhenAttacked()
    {
        Assert.True(DesktopChessBoard.TryParseFen("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1", out var board));

        var ks = board.TryMakeMove("e1", "g1");
        Assert.NotNull(ks);
        Assert.True(ks!.IsCastling);
        Assert.Equal("O-O", ks.San);
        Assert.Equal('K', ks.BoardAfter.GetPieceAt("g1"));
        Assert.Equal('R', ks.BoardAfter.GetPieceAt("f1"));
        Assert.Equal('\0', ks.BoardAfter.GetPieceAt("h1"));

        var qs = board.TryMakeMove("e1", "c1");
        Assert.NotNull(qs);
        Assert.True(qs!.IsCastling);
        Assert.Equal("O-O-O", qs.San);
        Assert.Equal('K', qs.BoardAfter.GetPieceAt("c1"));
        Assert.Equal('R', qs.BoardAfter.GetPieceAt("d1"));

        // Black rook on f8 attacks f1 -> kingside castling must be illegal
        Assert.True(DesktopChessBoard.TryParseFen("4kr2/8/8/8/8/8/8/R3K2R w KQ - 0 1", out var attacked));
        Assert.Null(attacked.TryMakeMove("e1", "g1"));
        Assert.NotNull(attacked.TryMakeMove("e1", "c1"));
    }

    [Fact]
    public void DesktopChessBoard_EnPassant_CapturesPawnBehindTargetSquare()
    {
        Assert.True(DesktopChessBoard.TryParseFen("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 1", out var board));

        var ep = board.TryMakeMove("e5", "d6");
        Assert.NotNull(ep);
        Assert.True(ep!.IsEnPassant);
        Assert.True(ep.IsCapture);
        Assert.Equal("exd6", ep.San);
        Assert.Equal('P', ep.BoardAfter.GetPieceAt("d6"));
        Assert.Equal('\0', ep.BoardAfter.GetPieceAt("d5"));
    }

    [Fact]
    public void DesktopChessBoard_PawnPromotion_SupportsDefaultQueenAndUnderpromotion()
    {
        Assert.True(DesktopChessBoard.TryParseFen("7k/4P3/8/8/8/8/8/4K3 w - - 0 1", out var board));

        var queenPromo = board.TryMakeMove("e7", "e8");
        Assert.NotNull(queenPromo);
        Assert.True(queenPromo!.IsPromotion);
        Assert.Equal("e7e8q", queenPromo.Uci);
        Assert.Equal("e8=Q+", queenPromo.San);
        Assert.Equal('Q', queenPromo.BoardAfter.GetPieceAt("e8"));

        var knightPromo = board.TryMakeMove("e7", "e8", 'n');
        Assert.NotNull(knightPromo);
        Assert.Equal("e7e8n", knightPromo!.Uci);
        Assert.Equal("e8=N", knightPromo.San);
        Assert.Equal('N', knightPromo.BoardAfter.GetPieceAt("e8"));
    }

    [Fact]
    public void DesktopChessBoard_RejectsIllegalMovesAndEnforcesPins()
    {
        var start = DesktopChessBoard.CreateStartingPosition();
        Assert.Null(start.TryMakeMove("e7", "e5")); // Black's piece on White's turn
        Assert.Null(start.TryMakeMove("e2", "e5")); // Triple pawn jump
        Assert.Null(start.TryMakeMove("g1", "g3")); // Illegal knight move

        // White rook on e2 is pinned to White king on e1 by Black rook on e8
        Assert.True(DesktopChessBoard.TryParseFen("4r1k1/8/8/8/8/8/4R3/4K3 w - - 0 1", out var pinned));
        Assert.Null(pinned.TryMakeMove("e2", "a2")); // Would expose king on e1
        Assert.NotNull(pinned.TryMakeMove("e2", "e5")); // Stays along pin file
    }

    [Fact]
    public void DesktopChessBoard_DetectsCheckmateAndStalemate()
    {
        // Fool's Mate: 1. f3 e5 2. g4 Qh4#
        var b = DesktopChessBoard.CreateStartingPosition();
        b = b.TryMakeMove("f2", "f3")!.BoardAfter;
        b = b.TryMakeMove("e7", "e5")!.BoardAfter;
        b = b.TryMakeMove("g2", "g4")!.BoardAfter;
        var mate = b.TryMakeMove("d8", "h4");

        Assert.NotNull(mate);
        Assert.True(mate!.IsCheck);
        Assert.True(mate.IsCheckmate);
        Assert.False(mate.IsStalemate);
        Assert.Equal("Qh4#", mate.San);
        Assert.True(mate.BoardAfter.IsCheckmate);
        Assert.Empty(mate.BoardAfter.GenerateAllLegalMoves());

        // Classic Stalemate: Black king on h8, White queen on f7, White king on g6 (Black to move)
        Assert.True(DesktopChessBoard.TryParseFen("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1", out var stalemateBoard));
        Assert.False(stalemateBoard.IsSideToMoveInCheck);
        Assert.False(stalemateBoard.IsCheckmate);
        Assert.True(stalemateBoard.IsStalemate);
    }

    // =========================================================================
    // GameReviewWorkspaceViewModel Tests
    // =========================================================================

    [Fact]
    public void LoadGame_PopulatesPlayersTallyGraphMoveListAndNavigation()
    {
        var api = new FakeReviewApiClient();
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService { Language = "vi" };
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);

        var detail = CreateSampleGameDetail();
        vm.LoadGame(detail);

        Assert.True(vm.HasLoadedGame);
        Assert.Equal("game-101", vm.CurrentGameId);
        Assert.Equal("Nhanduc", vm.WhitePlayerName);
        Assert.Equal("1920", vm.WhiteRatingText);
        Assert.Equal("91.4%", vm.WhiteAccuracyText);
        Assert.Equal("2150", vm.WhiteEstEloText);
        Assert.Equal("OpponentGM", vm.BlackPlayerName);
        Assert.Equal("1905", vm.BlackRatingText);
        Assert.Equal("78.2%", vm.BlackAccuracyText);
        Assert.Equal("1720", vm.BlackEstEloText);

        Assert.Equal(10, vm.ClassificationTallyRows.Count);
        Assert.Equal(1, vm.ClassificationTallyRows[0].WhiteCount); // Brilliant
        Assert.Equal(1, vm.ClassificationTallyRows[9].BlackCount); // Blunder
        Assert.True(vm.HasSummaryBadges);

        Assert.Equal(5, vm.EvalGraphPoints.Count); // Startpos + 4 plies
        Assert.Equal(2, vm.MoveRows.Count); // 4 plies -> 2 full-move rows
        Assert.Equal(4, vm.MaxPly);
        Assert.Equal(0, vm.SelectedPly);
        Assert.Contains("C50", vm.OpeningDisplayText);

        // Ply navigation: Next -> Last -> Prev -> First -> Jump
        vm.NextMoveCommand.Execute(null);
        Assert.Equal(1, vm.SelectedPly);
        Assert.Equal("e2e4", vm.LastMoveUci);

        vm.LastMoveCommand.Execute(null);
        Assert.Equal(4, vm.SelectedPly);
        Assert.Equal("d7d6", vm.LastMoveUci);

        vm.PreviousMoveCommand.Execute(null);
        Assert.Equal(3, vm.SelectedPly);
        Assert.Equal("f1c4", vm.LastMoveUci);

        vm.FirstMoveCommand.Execute(null);
        Assert.Equal(0, vm.SelectedPly);
        Assert.Null(vm.LastMoveUci);

        vm.JumpToPlyCommand.Execute(2);
        Assert.Equal(2, vm.SelectedPly);
        Assert.Equal("e7e5", vm.LastMoveUci);

        // Flip board swaps Top/Bottom player bars
        Assert.False(vm.IsFlipped);
        Assert.Equal("OpponentGM", vm.TopPlayerName);
        Assert.Equal("Nhanduc", vm.BottomPlayerName);
        vm.FlipBoardCommand.Execute(null);
        Assert.True(vm.IsFlipped);
        Assert.Equal("Nhanduc", vm.TopPlayerName);
        Assert.Equal("OpponentGM", vm.BottomPlayerName);
    }

    [Fact]
    public async Task WhatIfSandbox_PlaysVariationAndReturnsCleanlyWithoutCorruptingMainLine()
    {
        var api = new FakeReviewApiClient
        {
            SandboxResult = new AnalysisResult
            {
                Evaluation = 145,
                BestMoves =
                [
                    new MoveInfo { Move = "g8f6", San = "Nf6", Score = -145, Depth = 16 },
                    new MoveInfo { Move = "b8c6", San = "Nc6", Score = -160, Depth = 16 }
                ],
                ThreatMove = "f1c4"
            }
        };
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService();
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);

        var detail = CreateSampleGameDetail();
        vm.LoadGame(detail);
        vm.JumpToPlyCommand.Execute(1); // After 1. e4
        var mainFenAtPly1 = vm.BoardFen;
        var mainMoveCountBefore = vm.MoveRows.Count;
        var graphCountBefore = vm.EvalGraphPoints.Count;

        // Play alternative What-If move 1... c5
        Assert.True(DesktopChessBoard.TryParseFen(mainFenAtPly1, out var boardAtPly1));
        var outcome = boardAtPly1.TryMakeMove("c7", "c5")!;

        await vm.BoardMovePlayedCommand.ExecuteAsync(new BoardMovePlayedArgs(
            outcome.FromSquare, outcome.ToSquare, '\0', outcome.Uci, outcome.San, outcome.FenAfter));

        Assert.Equal(BoardInteractionMode.ReviewWhatIfSandbox, vm.InteractionMode);
        Assert.True(vm.IsInSandboxMode);
        Assert.Equal(outcome.FenAfter, vm.BoardFen);
        Assert.Equal("c5", vm.SandboxLineText);
        Assert.Equal(1, api.SandboxCalls);
        Assert.Equal(2, vm.SandboxPvLines.Count);
        Assert.Equal(mainMoveCountBefore, vm.MoveRows.Count);
        Assert.Equal(graphCountBefore, vm.EvalGraphPoints.Count);

        // Return to main line restores exact anchor ply cleanly
        vm.ReturnToMainLineCommand.Execute(null);
        Assert.Equal(BoardInteractionMode.ReviewNormal, vm.InteractionMode);
        Assert.False(vm.IsInSandboxMode);
        Assert.Equal(1, vm.SelectedPly);
        Assert.Equal(mainFenAtPly1, vm.BoardFen);
        Assert.Equal("e2e4", vm.LastMoveUci);
        Assert.Equal(string.Empty, vm.SandboxLineText);
    }

    [Fact]
    public async Task WhatIfSandbox_WhiteMove_DoesNotDoubleNegateWhitePerspectiveEvaluation()
    {
        // After a White move, FenAfter has Black to move (" b ").
        // Backend AnalysisResult.Evaluation is ALREADY White-perspective (+185 cp),
        // while BestMoves[i].Score is active-side perspective (-185 cp for Black to move).
        var api = new FakeReviewApiClient
        {
            SandboxResult = new AnalysisResult
            {
                Evaluation = 185,
                BestMoves =
                [
                    new MoveInfo { Move = "e7e5", San = "e5", Score = -185, Depth = 16 }
                ]
            }
        };
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService();
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);

        vm.LoadGame(CreateSampleGameDetail());
        vm.FirstMoveCommand.Execute(null); // Start position, White to move

        var startBoard = DesktopChessBoard.CreateStartingPosition();
        var whiteOutcome = startBoard.TryMakeMove("d2", "d4")!;
        Assert.Contains(" b ", whiteOutcome.FenAfter);

        await vm.BoardMovePlayedCommand.ExecuteAsync(new BoardMovePlayedArgs(
            whiteOutcome.FromSquare, whiteOutcome.ToSquare, '\0', whiteOutcome.Uci, whiteOutcome.San, whiteOutcome.FenAfter));

        Assert.Equal(185, vm.EvaluationWhiteCp);
        Assert.Equal("+1.85", vm.EvaluationText);
        Assert.Single(vm.SandboxPvLines);
        Assert.Equal("+1.85", vm.SandboxPvLines[0].ScoreText);
    }

    [Fact]
    public async Task RetryMistake_WhiteMistake_DoesNotDoubleNegateEvaluationOnPassAndFail()
    {
        // Build a game where White commits a Blunder on ply 3 (FenAfter has Black to move " b ").
        var b0 = DesktopChessBoard.CreateStartingPosition();
        var m1 = b0.TryMakeMove("e2", "e4")!;
        var m2 = m1.BoardAfter.TryMakeMove("e7", "e5")!;
        var m3 = m2.BoardAfter.TryMakeMove("f2", "f4")!; // Pretend blunder: +250 -> -300

        var detail = new ArchivedGameDetailDto
        {
            Summary = new ArchivedGameSummaryDto { GameId = "white-retry-test", UserColor = "w" },
            Moves =
            [
                new ArchivedGameMoveDto
                {
                    Ply = 1, MoveNumber = 1, Color = "w",
                    FenBefore = b0.ToFen(), FenAfter = m1.FenAfter,
                    PlayedMoveUci = m1.Uci, PlayedMoveSan = m1.San,
                    EvalBeforeCp = 20, EvalAfterCp = 30, Classification = "Best"
                },
                new ArchivedGameMoveDto
                {
                    Ply = 2, MoveNumber = 1, Color = "b",
                    FenBefore = m1.FenAfter, FenAfter = m2.FenAfter,
                    PlayedMoveUci = m2.Uci, PlayedMoveSan = m2.San,
                    EvalBeforeCp = 30, EvalAfterCp = 250, Classification = "Mistake"
                },
                new ArchivedGameMoveDto
                {
                    Ply = 3, MoveNumber = 2, Color = "w",
                    FenBefore = m2.FenAfter, FenAfter = m3.FenAfter,
                    PlayedMoveUci = m3.Uci, PlayedMoveSan = m3.San,
                    BestMoveUci = "g1f3", BestMoveSan = "Nf3",
                    EvalBeforeCp = 250, EvalAfterCp = -300, DeltaCp = -550,
                    Classification = "Blunder"
                }
            ]
        };

        var api = new FakeReviewApiClient();
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService();
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);

        vm.LoadGame(detail);
        vm.ToggleRetryMistakeCommand.Execute(null); // Jumps to ply 2 (Black mistake)
        vm.NextMistakeCommand.Execute(null);        // Advances to ply 3 (White blunder, White to move)

        Assert.True(DesktopChessBoard.TryParseFen(vm.BoardFen, out var retryBoard));
        Assert.True(retryBoard.WhiteToMove);

        // 1. White plays a terrible blunder -> backend returns -450 (White-perspective).
        // Must NOT flip to +450; must be Failed!
        api.SandboxResult = new AnalysisResult { Evaluation = -450 };
        var blunderOutcome = retryBoard.TryMakeMove("g2", "g4")!;
        Assert.Contains(" b ", blunderOutcome.FenAfter);
        await vm.BoardMovePlayedCommand.ExecuteAsync(new BoardMovePlayedArgs(
            blunderOutcome.FromSquare, blunderOutcome.ToSquare, '\0', blunderOutcome.Uci, blunderOutcome.San, blunderOutcome.FenAfter));

        Assert.Equal(-450, vm.EvaluationWhiteCp);
        Assert.Equal("-4.50", vm.RetryEvalDeltaText);
        Assert.Equal(RetryVerdictKind.Failed, vm.RetryVerdict);

        // 2. Reset & play a strong non-exact move -> backend returns +250 (White-perspective).
        // Must NOT flip to -250; must be Passed!
        vm.ResetRetryAttemptCommand.Execute(null);
        api.SandboxResult = new AnalysisResult { Evaluation = 250 };
        var strongOutcome = retryBoard.TryMakeMove("f1", "c4")!;
        Assert.Contains(" b ", strongOutcome.FenAfter);
        await vm.BoardMovePlayedCommand.ExecuteAsync(new BoardMovePlayedArgs(
            strongOutcome.FromSquare, strongOutcome.ToSquare, '\0', strongOutcome.Uci, strongOutcome.San, strongOutcome.FenAfter));

        Assert.Equal(250, vm.EvaluationWhiteCp);
        Assert.Equal("+2.50", vm.RetryEvalDeltaText);
        Assert.Equal(RetryVerdictKind.Passed, vm.RetryVerdict);
    }

    [Fact]
    public async Task RetryMistake_NonDestructivelySuspendsAndRestoresArrows_AndEvaluatesPassFail()
    {
        var api = new FakeReviewApiClient
        {
            SandboxResult = new AnalysisResult
            {
                Evaluation = 20, // White +0.20 (after Black plays stronger move Nf6)
                BestMoves = [new MoveInfo { Move = "b1c3", San = "Nc3", Score = 20, Depth = 14 }]
            }
        };
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService();
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);

        vm.LoadGame(CreateSampleGameDetail());

        // Set user preferences (including Threat Arrow ON + Top PV ON + Best Arrow ON)
        vm.ToggleThreatArrowCommand.Execute(null);
        Assert.True(vm.UserShowBestArrow);
        Assert.True(vm.UserShowTopPvArrows);
        Assert.True(vm.UserShowThreatArrow);
        Assert.True(vm.EffectiveShowBestArrow);
        Assert.True(vm.EffectiveShowTopPvArrows);
        Assert.True(vm.EffectiveShowThreatArrow);

        // Enter Retry Mistake -> policy hides all arrows WITHOUT mutating UserShow* preferences!
        vm.ToggleRetryMistakeCommand.Execute(null);
        Assert.Equal(BoardInteractionMode.ReviewRetryMistake, vm.InteractionMode);
        Assert.True(vm.IsInRetryMistakeMode);
        Assert.False(vm.EffectiveShowBestArrow);
        Assert.False(vm.EffectiveShowTopPvArrows);
        Assert.False(vm.EffectiveShowThreatArrow);
        Assert.False(vm.IsBestArrowControlEnabled);
        Assert.False(vm.IsTopPvControlEnabled);
        Assert.False(vm.IsThreatArrowControlEnabled);
        Assert.True(vm.UserShowBestArrow);
        Assert.True(vm.UserShowTopPvArrows);
        Assert.True(vm.UserShowThreatArrow);

        // Attempt toggling while suspended -> ignored, preserving user intent
        vm.ToggleTopPvCommand.Execute(null);
        vm.ToggleThreatArrowCommand.Execute(null);
        Assert.True(vm.UserShowTopPvArrows);
        Assert.True(vm.UserShowThreatArrow);

        // Play the exact best move g8f6 (Nf6) on the mistake position -> Pass!
        Assert.True(DesktopChessBoard.TryParseFen(vm.BoardFen, out var retryBoard));
        var bestOutcome = retryBoard.TryMakeMove("g8", "f6")!;
        await vm.BoardMovePlayedCommand.ExecuteAsync(new BoardMovePlayedArgs(
            bestOutcome.FromSquare, bestOutcome.ToSquare, '\0', bestOutcome.Uci, bestOutcome.San, bestOutcome.FenAfter));

        Assert.Equal(RetryVerdictKind.Passed, vm.RetryVerdict);
        Assert.True(vm.IsRetryPassed);
        Assert.Equal(1, vm.RetrySolvedCount);

        // Reset attempt & play a terrible move with bad eval -> Failed!
        vm.ResetRetryAttemptCommand.Execute(null);
        api.SandboxResult = new AnalysisResult { Evaluation = 450 }; // White +4.50 -> bad for Black
        Assert.True(DesktopChessBoard.TryParseFen(vm.BoardFen, out var retryBoard2));
        var badOutcome = retryBoard2.TryMakeMove("a7", "a6")!;
        await vm.BoardMovePlayedCommand.ExecuteAsync(new BoardMovePlayedArgs(
            badOutcome.FromSquare, badOutcome.ToSquare, '\0', badOutcome.Uci, badOutcome.San, badOutcome.FenAfter));

        Assert.Equal(RetryVerdictKind.Failed, vm.RetryVerdict);
        Assert.True(vm.IsRetryFailed);

        // Exit Retry Mistake -> exact user arrow preferences restored non-destructively!
        vm.ToggleRetryMistakeCommand.Execute(null);
        Assert.Equal(BoardInteractionMode.ReviewNormal, vm.InteractionMode);
        Assert.False(vm.IsInRetryMistakeMode);
        Assert.True(vm.EffectiveShowBestArrow);
        Assert.True(vm.EffectiveShowTopPvArrows);
        Assert.True(vm.EffectiveShowThreatArrow);
        Assert.True(vm.IsBestArrowControlEnabled);
        Assert.True(vm.IsTopPvControlEnabled);
        Assert.True(vm.IsThreatArrowControlEnabled);
    }

    [Fact]
    public void OpenPlayerProfileCommand_DelegatesToBrowserLauncherSafely()
    {
        var api = new FakeReviewApiClient();
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService();
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);

        vm.OpenPlayerProfileCommand.Execute("https://www.chess.com/member/nhanduc");
        Assert.Single(browser.OpenedUrls);
        Assert.Equal("https://www.chess.com/member/nhanduc", browser.OpenedUrls[0]);

        // Empty/invalid profile URL does not throw and sets status notice
        vm.OpenPlayerProfileCommand.Execute("");
        Assert.Single(browser.OpenedUrls);
        Assert.True(vm.HasStatusNotice);
    }

    [Fact]
    public async Task StartAndCancelBatchReview_TracksProgressAndUnlocksInFinally()
    {
        var api = new FakeReviewApiClient
        {
            BatchStartResult = new BatchReviewProgressDto
            {
                GameId = "game-101",
                CompletedPlies = 1,
                TotalPlies = 4,
                PercentComplete = 25,
                Status = "running"
            }
        };
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService();
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);
        vm.LoadGame(CreateSampleGameDetail());

        await vm.StartBatchReviewCommand.ExecuteAsync(null);
        Assert.True(vm.IsBatchReviewRunning);
        Assert.False(vm.IsBatchReviewBusy);
        Assert.Equal(25, vm.BatchReviewPercent);

        vm.ApplyBatchReviewProgress(new BatchReviewProgressDto
        {
            GameId = "game-101",
            CompletedPlies = 3,
            TotalPlies = 4,
            PercentComplete = 75,
            Status = "running"
        });
        Assert.Equal(75, vm.BatchReviewPercent);
        Assert.Equal(3, vm.BatchReviewCompletedPlies);

        await vm.CancelBatchReviewCommand.ExecuteAsync(null);
        Assert.Equal(1, api.CancelBatchCalls);
        Assert.False(vm.IsBatchReviewRunning);
        Assert.False(vm.IsBatchReviewBusy);
        Assert.True(vm.CanStartBatchReview);

        // Verify try/finally unlocks cleanly even when backend throws
        api.ThrowOnBatchStart = true;
        await vm.StartBatchReviewCommand.ExecuteAsync(null);
        Assert.False(vm.IsBatchReviewRunning);
        Assert.False(vm.IsBatchReviewBusy);
        Assert.True(vm.CanStartBatchReview);
    }

    [Fact]
    public async Task PgnImportAndExportCommands_LoadImportedGameAndCopyExportedPgn()
    {
        var importedDetail = CreateSampleGameDetail();
        importedDetail.Summary.GameId = "pgn-imported-99";
        importedDetail.Pgn = "1. e4 e5 2. Bc4 d6 *";

        var api = new FakeReviewApiClient
        {
            ImportResult = importedDetail,
            ExportedPgn = "1. e4 e5 2. Bc4 d6 *"
        };
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService();
        string? copiedClipboard = null;

        using var vm = new GameReviewWorkspaceViewModel(
            api,
            browser,
            loc,
            clipboardCopyAsync: text =>
            {
                copiedClipboard = text;
                return Task.CompletedTask;
            });

        vm.TogglePgnImportPanelCommand.Execute(null);
        Assert.True(vm.IsPgnImportOpen);

        vm.PgnImportText = "1. e4 e5 2. Bc4 d6 *";
        await vm.ImportPgnCommand.ExecuteAsync(null);

        Assert.False(vm.IsPgnImportOpen);
        Assert.False(vm.IsImportingPgn);
        Assert.Equal("pgn-imported-99", vm.CurrentGameId);
        Assert.Equal(string.Empty, vm.PgnImportText);

        await vm.ExportPgnCommand.ExecuteAsync(null);
        Assert.False(vm.IsExportingPgn);
        Assert.Equal("1. e4 e5 2. Bc4 d6 *", vm.LastExportedPgn);
        Assert.Equal("1. e4 e5 2. Bc4 d6 *", copiedClipboard);
    }

    [Fact]
    public void LocalizationSwitch_UpdatesReviewLabelsTallyBadgesAndOpeningReactively()
    {
        var api = new FakeReviewApiClient();
        var browser = new FakeBrowserLauncher();
        var loc = new LocalizationService { Language = "vi" };
        using var vm = new GameReviewWorkspaceViewModel(api, browser, loc);

        vm.LoadGame(CreateSampleGameDetail());

        Assert.Equal("Thử lại nước sai", vm.T["BtnStartRetry"]);
        Assert.Equal("Thiên tài", vm.ClassificationTallyRows[0].Label);
        Assert.Contains("Khai cuộc Ý", vm.OpeningDisplayText);

        loc.Language = "en";

        Assert.Equal("Retry Mistakes", vm.T["BtnStartRetry"]);
        Assert.Equal("Brilliant", vm.ClassificationTallyRows[0].Label);
        Assert.Equal("C50 · Italian Game", vm.OpeningDisplayText);
    }

    private static ArchivedGameDetailDto CreateSampleGameDetail()
    {
        var b0 = DesktopChessBoard.CreateStartingPosition();
        var m1 = b0.TryMakeMove("e2", "e4")!;
        var m2 = m1.BoardAfter.TryMakeMove("e7", "e5")!;
        var m3 = m2.BoardAfter.TryMakeMove("f1", "c4")!;
        var m4 = m3.BoardAfter.TryMakeMove("d7", "d6")!;

        return new ArchivedGameDetailDto
        {
            Pgn = "1. e4 e5 2. Bc4 d6 *",
            Summary = new ArchivedGameSummaryDto
            {
                GameId = "game-101",
                Platform = "chess.com",
                UserColor = "w",
                Result = "1-0",
                OpeningEco = "C50",
                OpeningName = "Italian Game",
                TotalPlies = 4,
                WhiteAccuracyPercent = 91.4,
                BlackAccuracyPercent = 78.2,
                EstimatedWhiteElo = 2150,
                EstimatedBlackElo = 1720,
                WhitePlayer = new PlayerProfileDto
                {
                    Username = "Nhanduc",
                    Rating = 1920,
                    ProfileUrl = "https://www.chess.com/member/nhanduc"
                },
                BlackPlayer = new PlayerProfileDto
                {
                    Username = "OpponentGM",
                    Rating = 1905,
                    ProfileUrl = "https://www.chess.com/member/opponentgm"
                }
            },
            WhiteCounts = new TenTierCountsDto { Brilliant = 1, Best = 1 },
            BlackCounts = new TenTierCountsDto { Book = 1, Blunder = 1 },
            Moves =
            [
                new ArchivedGameMoveDto
                {
                    Ply = 1, MoveNumber = 1, Color = "w",
                    FenBefore = b0.ToFen(), FenAfter = m1.FenAfter,
                    PlayedMoveUci = m1.Uci, PlayedMoveSan = m1.San,
                    BestMoveUci = "e2e4", BestMoveSan = "e4",
                    EvalBeforeCp = 20, EvalAfterCp = 30, DeltaCp = 0,
                    Classification = "Best"
                },
                new ArchivedGameMoveDto
                {
                    Ply = 2, MoveNumber = 1, Color = "b",
                    FenBefore = m1.FenAfter, FenAfter = m2.FenAfter,
                    PlayedMoveUci = m2.Uci, PlayedMoveSan = m2.San,
                    BestMoveUci = "e7e5", BestMoveSan = "e5",
                    EvalBeforeCp = 30, EvalAfterCp = 25, DeltaCp = 0,
                    Classification = "Book"
                },
                new ArchivedGameMoveDto
                {
                    Ply = 3, MoveNumber = 2, Color = "w",
                    FenBefore = m2.FenAfter, FenAfter = m3.FenAfter,
                    PlayedMoveUci = m3.Uci, PlayedMoveSan = m3.San,
                    BestMoveUci = "f1c4", BestMoveSan = "Bc4",
                    EvalBeforeCp = 25, EvalAfterCp = 40, DeltaCp = 0,
                    Classification = "Brilliant"
                },
                new ArchivedGameMoveDto
                {
                    Ply = 4, MoveNumber = 2, Color = "b",
                    FenBefore = m3.FenAfter, FenAfter = m4.FenAfter,
                    PlayedMoveUci = m4.Uci, PlayedMoveSan = m4.San,
                    BestMoveUci = "g8f6", BestMoveSan = "Nf6",
                    EvalBeforeCp = 40, EvalAfterCp = 320, DeltaCp = -280,
                    Classification = "Blunder"
                }
            ]
        };
    }

    private sealed class FakeReviewApiClient : IKazakApiClient
    {
        public Uri BaseAddress => new("http://localhost:5000");
        public AnalysisResult? SandboxResult { get; set; }
        public BatchReviewProgressDto? BatchStartResult { get; set; }
        public ArchivedGameDetailDto? ImportResult { get; set; }
        public string? ExportedPgn { get; set; }
        public bool ThrowOnBatchStart { get; set; }
        public int SandboxCalls { get; private set; }
        public int CancelBatchCalls { get; private set; }

        public Task<BackendStatusResponse?> GetStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult<BackendStatusResponse?>(null);
        public Task<AnalysisResult?> GetLatestAnalysisAsync(CancellationToken cancellationToken = default) => Task.FromResult<AnalysisResult?>(null);
        public Task<KazakSettings?> GetSettingsAsync(CancellationToken cancellationToken = default) => Task.FromResult<KazakSettings?>(new KazakSettings());
        public Task<KazakSettings?> PutSettingsAsync(KazakSettings settings, CancellationToken cancellationToken = default) => Task.FromResult<KazakSettings?>(settings);
        public Task<bool> IsReachableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<AnalysisResult?> AnalyzeSandboxPositionAsync(
            string fen, int depth = 16, int multiPv = 3, bool includeThreat = false, CancellationToken cancellationToken = default)
        {
            SandboxCalls++;
            return Task.FromResult(SandboxResult);
        }

        public Task<BatchReviewProgressDto?> StartBatchReviewAsync(string gameId, int? targetDepth = null, CancellationToken cancellationToken = default)
        {
            if (ThrowOnBatchStart)
                throw new InvalidOperationException("Simulated backend error");
            return Task.FromResult(BatchStartResult);
        }

        public Task<bool> CancelBatchReviewAsync(string gameId, CancellationToken cancellationToken = default)
        {
            CancelBatchCalls++;
            return Task.FromResult(true);
        }

        public Task<ArchivedGameDetailDto?> ImportPgnAsync(PgnImportRequestDto request, CancellationToken cancellationToken = default)
            => Task.FromResult(ImportResult);

        public Task<string?> ExportPgnAsync(string gameId, CancellationToken cancellationToken = default)
            => Task.FromResult(ExportedPgn);

        public void Dispose() { }
    }

    private sealed class FakeBrowserLauncher : IBrowserLauncherService
    {
        public List<string> OpenedUrls { get; } = [];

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
        public ProcessStartInfo BuildLaunchStartInfo(string browserPath, string profileDir, string extensionDir, string? startUrl = null) => new();
        public ProcessStartInfo BuildUserProfileLaunchStartInfo(string browserPath, string profileId, string? startUrl = null) => new();
        public BrowserLaunchResult LaunchIsolatedBrowser(string? appRoot = null, string? startUrl = null) => new(false);
        public BrowserLaunchResult LaunchBrowser(DetectedBrowser browser, DetectedBrowserProfile? profile = null, string? appRoot = null, string? startUrl = null) => new(false);
        public bool IsExtensionOutdated(string? extensionVersion, string appVersion) => false;

        public bool TryOpenPlayerProfile(string? profileUrl)
        {
            if (string.IsNullOrWhiteSpace(profileUrl))
                return false;
            OpenedUrls.Add(profileUrl);
            return true;
        }
    }
}
