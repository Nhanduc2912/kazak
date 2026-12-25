using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void DefaultLanguage_IsVietnamese()
    {
        var loc = new LocalizationService();
        Assert.Equal("vi", loc.Language);
        Assert.Equal(LocalizationService.Vietnamese["AppTitle"], loc["AppTitle"]);
    }

    [Fact]
    public void VietnameseAndEnglishDictionaries_HaveIdenticalKeySets()
    {
        var viKeys = LocalizationService.Vietnamese.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var enKeys = LocalizationService.English.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

        Assert.NotEmpty(viKeys);
        Assert.Equal(viKeys, enKeys);
    }

    [Fact]
    public void AllLocalizedStrings_AreNonEmpty()
    {
        foreach (var kvp in LocalizationService.Vietnamese)
        {
            Assert.False(string.IsNullOrWhiteSpace(kvp.Value), $"Empty vi value for key '{kvp.Key}'");
        }

        foreach (var kvp in LocalizationService.English)
        {
            Assert.False(string.IsNullOrWhiteSpace(kvp.Value), $"Empty en value for key '{kvp.Key}'");
        }
    }

    [Fact]
    public void SwitchingLanguage_UpdatesStringsAndRaisesNotifications()
    {
        var loc = new LocalizationService();
        var changedProps = new List<string?>();
        loc.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        loc.Language = "en";

        Assert.Equal("en", loc.Language);
        Assert.Equal(LocalizationService.English["BtnStartBackend"], loc["BtnStartBackend"]);
        Assert.Contains(nameof(LocalizationService.Language), changedProps);
        Assert.Contains("Item[]", changedProps);

        loc.Language = "fr"; // Unsupported falls back to vi
        Assert.Equal("vi", loc.Language);
        Assert.Equal(LocalizationService.Vietnamese["BtnStartBackend"], loc["BtnStartBackend"]);
    }

    [Theory]
    [InlineData("Best", "vi", "Tốt nhất")]
    [InlineData("Best", "en", "Best")]
    [InlineData("Brilliant", "vi", "Thiên tài")]
    [InlineData("Brilliant", "en", "Brilliant")]
    [InlineData("Blunder", "vi", "Nước đi tệ")]
    [InlineData("Blunder", "en", "Blunder")]
    [InlineData("Unknown", "en", "Waiting")]
    public void FormatClassification_LocalizesProperly(string classification, string lang, string expected)
    {
        var loc = new LocalizationService { Language = lang };
        Assert.Equal(expected, loc.FormatClassification(classification));
    }

    [Fact]
    public void V120EngineOpeningAndReviewKeys_ExistInBothVietnameseAndEnglish()
    {
        string[] requiredKeys =
        [
            "SectionEngineSettings", "EnginePresetLabel", "EnginePresetFast", "EnginePresetBalanced",
            "EnginePresetDeep", "EnginePresetCustom", "EngineThreadsLabel", "EngineThreadsUnit",
            "EngineThreadsRecommendedPrefix", "EngineHashLabel", "EngineHashHint",
            "EngineDepthLabel", "EngineMoveTimeLabel", "EngineApplyNote", "BtnResetEngineDefaults",
            "OpeningLabel", "OpeningInBook", "OpeningOutOfBook",
            "BtnReview", "ReviewTooltip", "SectionGameReview", "ReviewTabCurrent", "ReviewTabLast",
            "BtnResetReview", "ReviewEmpty", "ReviewAccuracyLabel", "ReviewAcplLabel",
            "ReviewMovesLabel", "ReviewKeyMomentsLabel",
            "ProvisionChecking", "ProvisionDownloading", "ProvisionExtracting",
            "ProvisionVerifying", "ProvisionFallback", "ProvisionFailed", "BtnRetryProvision",
            "ExtensionOnboardingHint", "BtnOpenExtensionFolder", "BtnCopyExtensionsUrl",
            "ExtensionUrlCopiedNotice", "ExtensionFolderMissingNotice",
            "BtnResetToUpdate", "BtnResetToUpdateChecking", "BtnResetToUpdateDownloading",
            "BtnResetToUpdateInstalling", "ResetToUpdateTooltip", "UpdateStatusChecking",
            "UpdateStatusUpToDate", "UpdateStatusAvailable", "UpdateStatusDownloading",
            "UpdateStatusLaunching", "UpdateStatusOpenedRelease", "UpdateStatusError",
            "UpdateStatusNoInstaller", "TopLinesHeader", "HeroEvalBalanced",
            "HeroEvalWhiteEdge", "HeroEvalBlackEdge", "FenCopiedFeedback"
        ];

        foreach (var key in requiredKeys)
        {
            Assert.True(LocalizationService.Vietnamese.ContainsKey(key), $"Missing VI key: {key}");
            Assert.True(LocalizationService.English.ContainsKey(key), $"Missing EN key: {key}");
        }
    }
}
