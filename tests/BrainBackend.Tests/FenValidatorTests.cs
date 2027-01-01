using BrainBackend.Services;

namespace BrainBackend.Tests;

public class FenValidatorTests
{
    [Theory]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1")]
    [InlineData("r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 4 4")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 w")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 b")]
    // Legal check, checkmate, stalemate, en-passant, and partial castling
    [InlineData("4k3/8/8/8/8/8/4R3/4K3 b - - 0 1")]
    [InlineData("r1bqkb1r/pppp1Qpp/2n2n2/4p3/2B1P3/8/PPPP1PPP/RNB1K1NR b KQkq - 0 4")]
    [InlineData("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1")]
    [InlineData("rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2")]
    [InlineData("r1b1kb2/pppppp2/5n2/8/8/8/PPPPPPP1/RNBQK1NR w KQq - 0 10")]
    public void IsValidFen_ValidInputs_ReturnsTrue(string fen)
    {
        Assert.True(FenValidator.IsValidFen(fen));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    // Invalid rank count
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP w KQkq - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR/ w")]
    [InlineData("rnbqkbnr/pppppppp//8/8/8/PPPPPPPP/RNBQKBNR w")]
    // Invalid rank square sum (<8 or >8)
    [InlineData("rnbqkbnr/pppppppp/7/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR1 w KQkq - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/4p4/8/8/8/PPPPPPPP/RNBQKBNR w")]
    // '0' and '9' digits
    [InlineData("rnbqkbnr/pppppppp/08/8/8/8/PPPPPPPP/RNBQKBNR w")]
    [InlineData("rnbqkbnr/pppppppp/9/8/8/8/PPPPPPPP/RNBQKBNR w")]
    // Invalid piece chars
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBXKBNR w")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBZKBNR w")]
    // Missing kings
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQ1BNR w")]
    [InlineData("rnbq1bnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w")]
    [InlineData("8/8/8/8/8/8/8/8 w")]
    // Duplicate kings
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBKKBNR w")]
    [InlineData("rnbkkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w")]
    // Invalid active color
    [InlineData("4k3/8/8/8/8/8/8/4K3 x")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 W")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 white")]
    // Non-moving side in check / adjacent kings (crashes Stockfish 17 with 0xc0000005)
    [InlineData("rnb1kbnr/pppp1ppp/8/4p3/6Pq/5P2/PPPPP2P/RNBQKBNR b - - 0 1")]
    [InlineData("rnb1kbnr/pppp1ppp/8/4p3/6Pq/5P2/PPPPP2P/RNBQKBNR b KQkq - 1 3")]
    [InlineData("4k3/4Q3/8/8/8/8/8/4K3 w - - 0 1")]
    [InlineData("8/8/8/3kK3/8/8/8/8 w - - 0 1")]
    // Pawns on rank 1 or 8
    [InlineData("4k2P/8/8/8/8/8/8/4K3 w - - 0 1")]
    [InlineData("4k3/8/8/8/8/8/8/4K2p w - - 0 1")]
    // Impossible piece / pawn counts (DOM ghost pieces)
    [InlineData("rnbqkbnr/pppppppp/pppppppp/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1")]
    [InlineData("QQQQkQQQ/QQQQQQQQ/8/8/8/8/QQQQQQQQ/QQQQKQQQ w - - 0 1")]
    // Invalid castling rights (hangs Stockfish 17)
    [InlineData("4k3/8/8/8/8/8/8/4K3 w KQkq - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KK - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w XYZ - 0 1")]
    // Invalid en-passant square
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e3 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e5 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq z9 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq a3 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq d3 0 1")]
    [InlineData("rnbqkbnr/pppp1ppp/8/8/4p3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1")]
    // Invalid move counters & signed values
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - -1 1")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - 0 0")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - +0 1")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - 0 +1")]
    // Control characters / command injection / trailing extra tokens
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1 \nquit")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1\r")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0\t1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1 extra")]
    public void IsValidFen_InvalidInputs_ReturnsFalse(string? fen)
    {
        Assert.False(FenValidator.IsValidFen(fen));
    }
}
