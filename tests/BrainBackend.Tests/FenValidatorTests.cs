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
    public void IsValidFen_InvalidInputs_ReturnsFalse(string? fen)
    {
        Assert.False(FenValidator.IsValidFen(fen));
    }
}
