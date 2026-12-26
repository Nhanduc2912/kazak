using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public class OpeningLocalizerTests
{
    [Fact]
    public void Mappings_ContainsAtLeast150DistinctValidEntries()
    {
        Assert.True(
            OpeningLocalizer.Mappings.Count >= 150,
            $"Expected at least 150 opening localizations, but found {OpeningLocalizer.Mappings.Count}.");

        foreach (var (key, value) in OpeningLocalizer.Mappings)
        {
            Assert.False(string.IsNullOrWhiteSpace(key));
            Assert.False(string.IsNullOrWhiteSpace(value));
        }
    }

    [Theory]
    [InlineData("Italian Game", "Khai cuộc Ý")]
    [InlineData("Sicilian Defense", "Phòng thủ Sicilia")]
    [InlineData("Queen's Gambit", "Gambit Hậu")]
    [InlineData("Ruy Lopez", "Khai cuộc Tây Ban Nha")]
    [InlineData("French Defense", "Phòng thủ Pháp")]
    [InlineData("Caro-Kann Defense", "Phòng thủ Caro-Kann")]
    [InlineData("King's Indian Defense", "Phòng thủ Ấn Độ Vua")]
    [InlineData("Nimzo-Indian Defense", "Phòng thủ Nimzo-Ấn Độ")]
    [InlineData("Slav Defense", "Phòng thủ Slav")]
    [InlineData("English Opening", "Khai cuộc Anh")]
    [InlineData("London System", "Hệ thống London")]
    [InlineData("Scandinavian Defense", "Phòng thủ Scandinavia")]
    [InlineData("Petrov's Defense", "Phòng thủ Petrov")]
    [InlineData("Scotch Game", "Khai cuộc Scotland")]
    [InlineData("Vienna Game", "Khai cuộc Vienna")]
    [InlineData("King's Gambit", "Gambit Vua")]
    [InlineData("Grunfeld Defense", "Phòng thủ Grunfeld")]
    [InlineData("Dutch Defense", "Phòng thủ Hà Lan")]
    [InlineData("Benoni Defense", "Phòng thủ Benoni")]
    [InlineData("Alekhine's Defense", "Phòng thủ Alekhine")]
    [InlineData("Pirc Defense", "Phòng thủ Pirc")]
    [InlineData("Modern Defense", "Phòng thủ Hiện đại")]
    [InlineData("Bird's Opening", "Khai cuộc Bird")]
    [InlineData("Reti Opening", "Khai cuộc Reti")]
    [InlineData("Catalan Opening", "Khai cuộc Catalan")]
    public void GetVietnameseName_CoversAllMajorEcoFamilies(string englishName, string expectedVietnamese)
    {
        var actual = OpeningLocalizer.GetVietnameseName(englishName);
        Assert.Equal(expectedVietnamese, actual);
    }

    [Fact]
    public void FormatOpening_FormatsVietnameseAndEnglishCorrectly()
    {
        Assert.Equal(
            "C50 · Khai cuộc Ý (Italian Game)",
            OpeningLocalizer.FormatOpening("C50", "Italian Game", "vi"));

        Assert.Equal(
            "C50 · Italian Game",
            OpeningLocalizer.FormatOpening("C50", "Italian Game", "en"));

        Assert.Equal(
            "B20 · Phòng thủ Sicilia (Sicilian Defense)",
            OpeningLocalizer.FormatOpening("B20", "Sicilian Defense", "vi"));

        Assert.Equal(
            "Khai cuộc Tây Ban Nha (Ruy Lopez)",
            OpeningLocalizer.FormatOpening(null, "Ruy Lopez", "vi"));

        Assert.Equal(
            "Ruy Lopez",
            OpeningLocalizer.FormatOpening(null, "Ruy Lopez", "en"));
    }

    [Fact]
    public void GetVietnameseName_SupportsVariationPrefixAndDiacriticNormalization()
    {
        // Specific sub-variation falls back to Najdorf variation entry
        Assert.Equal(
            "Phòng thủ Sicilia: Biến Najdorf",
            OpeningLocalizer.GetVietnameseName("Sicilian Defense: Najdorf, Poisoned Pawn"));

        // Rare sub-variation falls back cleanly to base family
        Assert.Equal(
            "Khai cuộc Ý",
            OpeningLocalizer.GetVietnameseName("Italian Game: Ultra Rare Club Subline"));

        // Diacritics & typographic apostrophe normalization
        Assert.Equal(
            "Phòng thủ Grunfeld",
            OpeningLocalizer.GetVietnameseName("Grünfeld Defense"));

        Assert.Equal(
            "Khai cuộc Reti",
            OpeningLocalizer.GetVietnameseName("Réti Opening"));

        Assert.Equal(
            "Gambit Hậu",
            OpeningLocalizer.GetVietnameseName("Queen\u2019s Gambit"));
    }

    [Fact]
    public void FormatOpening_UnknownOpeningFallsBackCleanlyToOriginalEnglish()
    {
        Assert.Equal(
            "A00 · Cosmic Hyperspace Gambit",
            OpeningLocalizer.FormatOpening("A00", "Cosmic Hyperspace Gambit", "vi"));

        Assert.Equal(
            "A00 · Cosmic Hyperspace Gambit",
            OpeningLocalizer.FormatOpening("A00", "Cosmic Hyperspace Gambit", "en"));

        Assert.Null(OpeningLocalizer.GetVietnameseName("Cosmic Hyperspace Gambit"));
    }

    [Fact]
    public void FormatOpening_HandlesNullEmptyAndOpeningInfoOverload()
    {
        Assert.Equal(string.Empty, OpeningLocalizer.FormatOpening(null, null, "vi"));
        Assert.Equal("D06", OpeningLocalizer.FormatOpening("D06", "", "vi"));
        Assert.Equal(string.Empty, OpeningLocalizer.FormatOpening((OpeningInfo?)null, "vi"));

        var info = new OpeningInfo { Eco = "D06", Name = "Queen's Gambit" };
        Assert.Equal("D06 · Gambit Hậu (Queen's Gambit)", OpeningLocalizer.FormatOpening(info, "vi"));
        Assert.Equal("D06 · Queen's Gambit", OpeningLocalizer.FormatOpening(info, "en"));
    }
}
