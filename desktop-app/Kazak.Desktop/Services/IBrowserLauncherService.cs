using System.Diagnostics;

namespace Kazak.Desktop.Services;

public sealed record DetectedBrowser(
    string Name,
    string ExecutablePath,
    bool IsDefault = false,
    string ExtensionsUrl = "chrome://extensions/",
    string? UserDataDirectory = null);

public sealed record DetectedBrowserProfile(
    string Id,
    string DisplayName,
    string DirectoryPath,
    bool IsIsolatedKazakProfile = false);

public sealed record BrowserExtensionDiagnostics(
    bool FolderReady,
    string? LocalExtensionVersion,
    bool? DeveloperModeEnabled,
    bool? ExtensionInstalledInProfile,
    string? InstalledExtensionVersion,
    bool IsOutdated,
    bool IsConnectedLive,
    string? LiveExtensionVersion,
    string SummaryIssueKey,
    string ExtensionsUrl = "chrome://extensions/");

public sealed record BrowserLaunchResult(
    bool Success,
    string? BrowserName = null,
    string? BrowserPath = null,
    string? ProfileDirectory = null,
    string? ExtensionDirectory = null,
    string? ErrorMessage = null,
    bool UsedIsolatedProfile = true,
    string? ExtensionsUrl = null);

/// <summary>
/// Hybrid Chromium launcher & onboarding assistant: detects OS default browser, lists installed
/// Chromium browsers & real profiles (plus kazak's isolated auto-preload profile), inspects
/// extension link readiness read-only (developer mode, installed status, version currency),
/// and safely opens validated Chess.com/Lichess player profile URLs.
/// </summary>
public interface IBrowserLauncherService
{
    DetectedBrowser? DetectBrowser();
    DetectedBrowser? DetectDefaultBrowser();
    IReadOnlyList<DetectedBrowser> DetectAllBrowsers();
    IReadOnlyList<DetectedBrowserProfile> DetectProfiles(DetectedBrowser? browser);
    BrowserExtensionDiagnostics InspectExtensionStatus(
        DetectedBrowser? browser,
        DetectedBrowserProfile? profile,
        string? appRoot,
        bool isExtensionConnectedLive,
        string? liveExtensionVersion,
        string appVersion);
    string ResolveProfileDirectory();
    string? ResolveExtensionDirectory(string? appRoot = null);
    ProcessStartInfo BuildLaunchStartInfo(
        string browserPath,
        string profileDir,
        string extensionDir,
        string? startUrl = null);
    ProcessStartInfo BuildUserProfileLaunchStartInfo(
        string browserPath,
        string profileId,
        string? startUrl = null);
    BrowserLaunchResult LaunchIsolatedBrowser(string? appRoot = null, string? startUrl = null);
    BrowserLaunchResult LaunchBrowser(
        DetectedBrowser browser,
        DetectedBrowserProfile? profile = null,
        string? appRoot = null,
        string? startUrl = null);
    bool IsExtensionOutdated(string? extensionVersion, string appVersion);
    bool TryOpenPlayerProfile(string? profileUrl);
}
