using System.Diagnostics;

namespace Kazak.Desktop.Services;

public sealed record DetectedBrowser(
    string Name,
    string ExecutablePath);

public sealed record BrowserLaunchResult(
    bool Success,
    string? BrowserName = null,
    string? BrowserPath = null,
    string? ProfileDirectory = null,
    string? ExtensionDirectory = null,
    string? ErrorMessage = null);

/// <summary>
/// 1-click hybrid Chromium launcher that detects Chrome/Edge/Brave, launches an isolated
/// kazak profile with the bundled chrome-extension preloaded, checks extension version currency,
/// and safely opens validated Chess.com/Lichess player profile URLs.
/// </summary>
public interface IBrowserLauncherService
{
    DetectedBrowser? DetectBrowser();
    string ResolveProfileDirectory();
    string? ResolveExtensionDirectory(string? appRoot = null);
    ProcessStartInfo BuildLaunchStartInfo(
        string browserPath,
        string profileDir,
        string extensionDir,
        string? startUrl = null);
    BrowserLaunchResult LaunchIsolatedBrowser(string? appRoot = null, string? startUrl = null);
    bool IsExtensionOutdated(string? extensionVersion, string appVersion);
    bool TryOpenPlayerProfile(string? profileUrl);
}
