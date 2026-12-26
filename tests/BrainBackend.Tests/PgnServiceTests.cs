using BrainBackend.Models;
using BrainBackend.Services;

namespace BrainBackend.Tests;

public class PgnServiceTests
{
    private readonly OpeningBookService _openingBook = new();
    private readonly PgnService _sut;

    public PgnServiceTests()
    {
        _sut = new PgnService(_openingBook);
    }

    [Fact]
    public void ImportPgn_ChessComWithClockComments_ParsesHeadersProfileUrlsAndEco()
    {
        const string chessComPgn = """
            [Event "Live Chess"]
            [Site "Chess.com"]
            [Date "2026.04.15"]
            [White "Hikaru"]
            [Black "MagnusCarlsen"]
            [Result "1-0"]
            [WhiteElo "3200"]
            [BlackElo "3250"]
            [TimeControl "180"]
            [Link "https://www.chess.com/game/live/104556677"]

            1. e4 {[%clk 0:02:59.9]} 1... e5 {[%clk 0:02:59.5]} 2. Nf3 {[%clk 0:02:58.1]} 2... Nc6 {[%clk 0:02:57.9]} 3. Bc4 {[%clk 0:02:56.8]} 3... Bc5 {[%clk 0:02:55.4]} 4. O-O {[%clk 0:02:54.0]} 1-0
            """;

        var detail = _sut.ImportPgn(new PgnImportRequest { Pgn = chessComPgn, UserColor = "w" });

        Assert.Equal("chess.com", detail.Summary.Platform);
        Assert.Equal("104556677", detail.Summary.ExternalGameId);
        Assert.Equal("Hikaru", detail.Summary.WhitePlayer.Username);
        Assert.Equal(3200, detail.Summary.WhitePlayer.Rating);
        Assert.Equal("https://www.chess.com/member/Hikaru", detail.Summary.WhitePlayer.ProfileUrl);
        Assert.Equal("MagnusCarlsen", detail.Summary.BlackPlayer.Username);
        Assert.Equal(3250, detail.Summary.BlackPlayer.Rating);
        Assert.Equal("https://www.chess.com/member/MagnusCarlsen", detail.Summary.BlackPlayer.ProfileUrl);
        Assert.Equal("1-0", detail.Summary.Result);
        Assert.Equal("180", detail.Summary.TimeControl);
        Assert.Equal(7, detail.Moves.Count);
        Assert.Equal("e2e4", detail.Moves[0].PlayedMoveUci);
        Assert.Equal("e4", detail.Moves[0].PlayedMoveSan);
        Assert.Equal("e1g1", detail.Moves[6].PlayedMoveUci);
        Assert.Equal("O-O", detail.Moves[6].PlayedMoveSan);
        Assert.False(string.IsNullOrWhiteSpace(detail.Summary.OpeningEco));
        Assert.False(string.IsNullOrWhiteSpace(detail.Summary.OpeningName));
    }

    [Fact]
    public void ImportPgn_LichessWithNestedVariationsEvalAndNags_StripsCleanlyAndBuildsProfileUrl()
    {
        const string lichessPgn = """
            [Event "Rated Blitz game"]
            [Site "https://lichess.org/AbCd1234"]
            [Date "2026.04.20"]
            [White "DrNykterstein"]
            [Black "Firouzja2003"]
            [Result "0-1"]
            [WhiteElo "2950"]
            [BlackElo "2920"]
            [TimeControl "180+0"]

            1. e4 { [%eval 0.25] } 1... c5 $1 (1... e5 2. Nf3 (2. f4 exf4) 2... Nc6) 2. Nf3 d6 $6 3. d4 cxd4 4. Nxd4 Nf6 0-1
            """;

        var detail = _sut.ImportPgn(lichessPgn);

        Assert.Equal("lichess", detail.Summary.Platform);
        Assert.Equal("AbCd1234", detail.Summary.ExternalGameId);
        Assert.Equal("https://lichess.org/@/DrNykterstein", detail.Summary.WhitePlayer.ProfileUrl);
        Assert.Equal("https://lichess.org/@/Firouzja2003", detail.Summary.BlackPlayer.ProfileUrl);
        Assert.Equal("0-1", detail.Summary.Result);
        Assert.Equal(8, detail.Moves.Count);
        Assert.Equal(
            new[] { "e4", "c5", "Nf3", "d6", "d4", "cxd4", "Nxd4", "Nf6" },
            detail.Moves.Select(m => m.PlayedMoveSan ?? string.Empty).ToArray());
    }

    [Fact]
    public void ImportPgn_UnsafeUsername_DoesNotProduceProfileUrl()
    {
        const string pgn = """
            [Site "Chess.com"]
            [White "bad/user?x=1"]
            [Black "valid_user-9"]
            [Result "*"]

            1. e4 e5 *
            """;

        var detail = _sut.ImportPgn(pgn);
        Assert.Null(detail.Summary.WhitePlayer.ProfileUrl);
        Assert.Equal("https://www.chess.com/member/valid_user-9", detail.Summary.BlackPlayer.ProfileUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[Event \"Empty\"]\n")]
    [InlineData("1. e4 e5 2. Qxh8")] // Illegal move
    [InlineData("[SetUp \"1\"]\n[FEN \"not-a-valid-fen\"]\n\n1. e4")]
    public void ImportPgn_InvalidInput_ThrowsFormatException(string invalidPgn)
    {
        Assert.Throws<FormatException>(() => _sut.ImportPgn(invalidPgn));
    }

    [Fact]
    public void ExportPgn_IncludesEvalCommentsMateAndNags_AndRoundTripsCleanly()
    {
        const string raw = """
            [Event "Test"]
            [Site "https://lichess.org/ZyXw9876"]
            [Date "2026.05.01"]
            [White "WhitePlayer"]
            [Black "BlackPlayer"]
            [WhiteElo "1800"]
            [BlackElo "1750"]
            [Result "1-0"]

            1. f3 e5 2. g4 Qh4# 1-0
            """;

        var imported = _sut.ImportPgn(raw);
        imported.Summary.IsDeepReviewed = true;
        imported.Moves[0].EvalAfterCp = -45;
        imported.Moves[0].Classification = EvaluationService.TierInaccuracy; // $6
        imported.Moves[1].EvalAfterCp = 45;
        imported.Moves[1].Classification = EvaluationService.TierGreat;      // $1
        imported.Moves[2].EvalAfterCp = -29999;
        imported.Moves[2].Classification = EvaluationService.TierBlunder;    // $4
        imported.Moves[3].EvalAfterCp = 29997;
        imported.Moves[3].Classification = EvaluationService.TierBrilliant;  // $3

        var exported = _sut.ExportPgn(imported);

        Assert.Contains("[White \"WhitePlayer\"]", exported);
        Assert.Contains("[Black \"BlackPlayer\"]", exported);
        Assert.Contains("[WhiteElo \"1800\"]", exported);
        Assert.Contains("[BlackElo \"1750\"]", exported);
        Assert.Contains("[Result \"1-0\"]", exported);
        Assert.Contains("$6", exported);
        Assert.Contains("$1", exported);
        Assert.Contains("$4", exported);
        Assert.Contains("$3", exported);
        Assert.Contains("{[%eval -0.45]}", exported);
        Assert.Contains("{[%eval +0.45]}", exported);
        Assert.Contains("{[%eval #-1]}", exported);
        Assert.Contains("{[%eval #3]}", exported);

        // Full export -> import round-trip preserves moves and FENs cleanly
        var roundTripped = _sut.ImportPgn(exported);
        Assert.Equal(imported.Moves.Count, roundTripped.Moves.Count);
        for (int i = 0; i < imported.Moves.Count; i++)
        {
            Assert.Equal(imported.Moves[i].PlayedMoveUci, roundTripped.Moves[i].PlayedMoveUci);
            Assert.Equal(imported.Moves[i].PlayedMoveSan, roundTripped.Moves[i].PlayedMoveSan);
            Assert.Equal(imported.Moves[i].FenAfter, roundTripped.Moves[i].FenAfter);
        }
    }
}
