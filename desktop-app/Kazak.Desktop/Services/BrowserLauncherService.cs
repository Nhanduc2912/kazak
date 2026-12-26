using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Kazak.Desktop.Services;

/// <summary>
/// Detects installed Chromium-based browsers (honoring OS default browser when supported),
/// lists real browser profiles read-only alongside kazak's isolated auto-preload profile,
/// performs read-only extension setup diagnostics (developer mode, installed state, version),
/// and launches cleanly without ever modifying personal browser state or security settings.
/// </summary>
public sealed partial class BrowserLauncherService : IBrowserLauncherService
{
    public const string DefaultChessUrl = "https://www.chess.com/play/online";
    public const string DefaultLichessUrl = "https://lichess.org/";
    public const string ProfileFolderName = "browser-profile";
    public const string IsolatedProfileId = "__kazak_isolated__";
    public const string IsolatedProfileDisplayName = "kazak Isolated Profile";

    private static readonly string[] AllowedStartHosts =
    [
        "www.chess.com",
        "chess.com",
        "lichess.org"
    ];

    private readonly Func<OSPlatform> _getOsPlatform;
    private readonly Func<string, string?> _getEnvironmentVariable;
    private readonly Func<string, bool> _fileExists;
    private readonly Func<string, bool> _directoryExists;
    private readonly Func<string, string?> _readAllText;
    private readonly Func<string?> _getDefaultBrowserProgId;
    private readonly Action<string> _ensureDirectory;
    private readonly Func<ProcessStartInfo, bool> _startProcess;
    private readonly Func<string, bool> _openUrl;

    public BrowserLauncherService(
        Func<OSPlatform>? getOsPlatform = null,
        Func<string, string?>? getEnvironmentVariable = null,
        Func<string, bool>? fileExists = null,
        Action<string>? ensureDirectory = null,
        Func<ProcessStartInfo, bool>? startProcess = null,
        Func<string, bool>? openUrl = null,
        Func<string, bool>? directoryExists = null,
        Func<string, string?>? readAllText = null,
        Func<string?>? getDefaultBrowserProgId = null)
    {
        _getOsPlatform = getOsPlatform ?? GetCurrentOsPlatform;
        _getEnvironmentVariable = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        _fileExists = fileExists ?? File.Exists;
        _directoryExists = directoryExists ?? Directory.Exists;
        _readAllText = readAllText ?? ReadTextSafe;
        _getDefaultBrowserProgId = getDefaultBrowserProgId ?? DetectSystemDefaultProgId;
        _ensureDirectory = ensureDirectory ?? (path => Directory.CreateDirectory(path));
        _startProcess = startProcess ?? StartDetachedProcess;
        _openUrl = openUrl ?? OpenBrowserUrl;
    }

    public DetectedBrowser? DetectBrowser()
    {
        var all = DetectAllBrowsers();
        return all.Count > 0 ? all[0] : null;
    }

    public DetectedBrowser? DetectDefaultBrowser()
    {
        var all = DetectAllBrowsers();
        var def = all.FirstOrDefault(b => b.IsDefault);
        return def ?? (all.Count > 0 ? all[0] : null);
    }

    public IReadOnlyList<DetectedBrowser> DetectAllBrowsers()
    {
        var defaultProgId = SafeGetDefaultProgId();
        var defaultBrowserName = MapProgIdToBrowserName(defaultProgId);

        var installed = new List<DetectedBrowser>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in GetBrowserCandidates())
        {
            if (string.IsNullOrWhiteSpace(candidate.ExecutablePath) ||
                !_fileExists(candidate.ExecutablePath))
            {
                continue;
            }

            if (!seenNames.Add(candidate.Name))
                continue;

            var isDefault = defaultBrowserName != null &&
                string.Equals(candidate.Name, defaultBrowserName, StringComparison.OrdinalIgnoreCase);

            installed.Add(candidate with { IsDefault = isDefault });
        }

        // Put OS default browser first if detected & Chromium-supported.
        return installed
            .OrderByDescending(b => b.IsDefault)
            .ToList();
    }

    public IReadOnlyList<DetectedBrowserProfile> DetectProfiles(DetectedBrowser? browser)
    {
        var profiles = new List<DetectedBrowserProfile>
        {
            new(
                Id: IsolatedProfileId,
                DisplayName: IsolatedProfileDisplayName,
                DirectoryPath: ResolveProfileDirectory(),
                IsIsolatedKazakProfile: true)
        };

        if (browser == null || string.IsNullOrWhiteSpace(browser.UserDataDirectory))
            return profiles;

        var userDataDir = browser.UserDataDirectory.Trim();
        var localStatePath = CombineChild(userDataDir, "Local State");
        if (_fileExists(localStatePath))
        {
            var json = _readAllText(localStatePath);
            if (!string.IsNullOrWhiteSpace(json))
            {
                TryAppendProfilesFromLocalState(json, userDataDir, profiles);
            }
        }

        // Fallback: check Default folder directly if Local State wasn't readable/populated.
        if (profiles.Count == 1)
        {
            var defaultProfileDir = CombineChild(userDataDir, "Default");
            if (_directoryExists(defaultProfileDir) || _fileExists(CombineChild(defaultProfileDir, "Preferences")))
            {
                profiles.Add(new DetectedBrowserProfile(
                    Id: "Default",
                    DisplayName: "Default",
                    DirectoryPath: defaultProfileDir,
                    IsIsolatedKazakProfile: false));
            }
        }

        return profiles;
    }

    public BrowserExtensionDiagnostics InspectExtensionStatus(
        DetectedBrowser? browser,
        DetectedBrowserProfile? profile,
        string? appRoot,
        bool isExtensionConnectedLive,
        string? liveExtensionVersion,
        string appVersion)
    {
        var extensionsUrl = browser?.ExtensionsUrl ?? "chrome://extensions/";
        var extDir = ResolveExtensionDirectory(appRoot);
        var folderReady = !string.IsNullOrWhiteSpace(extDir);
        string? localVersion = null;

        if (folderReady)
        {
            var manifestPath = Path.Combine(extDir!, "manifest.json");
            localVersion = ReadManifestVersion(manifestPath);
        }

        if (!folderReady)
        {
            return new BrowserExtensionDiagnostics(
                FolderReady: false,
                LocalExtensionVersion: null,
                DeveloperModeEnabled: null,
                ExtensionInstalledInProfile: null,
                InstalledExtensionVersion: null,
                IsOutdated: false,
                IsConnectedLive: isExtensionConnectedLive,
                LiveExtensionVersion: liveExtensionVersion,
                SummaryIssueKey: "folder_missing",
                ExtensionsUrl: extensionsUrl);
        }

        var isIsolated = profile == null || profile.IsIsolatedKazakProfile;
        bool? devModeEnabled = null;
        bool? installedInProfile = null;
        string? installedVersion = null;

        if (!isIsolated && !string.IsNullOrWhiteSpace(profile!.DirectoryPath))
        {
            var prefsPath = CombineChild(profile.DirectoryPath, "Preferences");
            var securePrefsPath = CombineChild(profile.DirectoryPath, "Secure Preferences");

            if (_fileExists(prefsPath))
            {
                var prefsJson = _readAllText(prefsPath);
                if (!string.IsNullOrWhiteSpace(prefsJson))
                {
                    ParseProfilePreferences(prefsJson, extDir!, out devModeEnabled, out installedInProfile, out installedVersion);
                }
            }

            if (installedInProfile != true && _fileExists(securePrefsPath))
            {
                var secJson = _readAllText(securePrefsPath);
                if (!string.IsNullOrWhiteSpace(secJson))
                {
                    ParseProfilePreferences(secJson, extDir!, out var secDevMode, out var secInstalled, out var secVersion);
                    devModeEnabled ??= secDevMode;
                    if (secInstalled == true)
                    {
                        installedInProfile = true;
                        installedVersion ??= secVersion;
                    }
                    else
                    {
                        installedInProfile ??= secInstalled;
                    }
                }
            }

            // If we read a valid Preferences file and found no matching extension, mark explicitly not installed.
            if (installedInProfile == null && _fileExists(prefsPath))
            {
                installedInProfile = false;
            }
        }

        var versionToCheck = !string.IsNullOrWhiteSpace(liveExtensionVersion)
            ? liveExtensionVersion
            : installedVersion;

        var isOutdated = IsExtensionOutdated(versionToCheck, appVersion);

        string summaryKey;
        if (isOutdated)
        {
            summaryKey = "outdated";
        }
        else if (isExtensionConnectedLive)
        {
            summaryKey = "connected";
        }
        else if (!isIsolated && devModeEnabled == false)
        {
            summaryKey = "dev_mode_off";
        }
        else if (!isIsolated && installedInProfile == false)
        {
            summaryKey = "not_installed";
        }
        else
        {
            summaryKey = "waiting_chess_tab";
        }

        return new BrowserExtensionDiagnostics(
            FolderReady: true,
            LocalExtensionVersion: localVersion,
            DeveloperModeEnabled: isIsolated ? true : devModeEnabled,
            ExtensionInstalledInProfile: isIsolated ? true : installedInProfile,
            InstalledExtensionVersion: installedVersion,
            IsOutdated: isOutdated,
            IsConnectedLive: isExtensionConnectedLive,
            LiveExtensionVersion: liveExtensionVersion,
            SummaryIssueKey: summaryKey,
            ExtensionsUrl: extensionsUrl);
    }

    public IReadOnlyList<DetectedBrowser> GetBrowserCandidates()
    {
        var os = _getOsPlatform();
        var candidates = new List<DetectedBrowser>();

        if (os == OSPlatform.Windows)
        {
            var programFiles = _getEnvironmentVariable("ProgramFiles");
            var programFilesX86 = _getEnvironmentVariable("ProgramFiles(x86)");
            var localAppData = _getEnvironmentVariable("LOCALAPPDATA");

            var chromeData = CombineOptional(localAppData, @"Google\Chrome\User Data", isWindows: true);
            var edgeData = CombineOptional(localAppData, @"Microsoft\Edge\User Data", isWindows: true);
            var braveData = CombineOptional(localAppData, @"BraveSoftware\Brave-Browser\User Data", isWindows: true);
            var coccocData = CombineOptional(localAppData, @"CocCoc\Browser\User Data", isWindows: true);
            var vivaldiData = CombineOptional(localAppData, @"Vivaldi\User Data", isWindows: true);
            var operaData = CombineOptional(_getEnvironmentVariable("APPDATA"), @"Opera Software\Opera Stable", isWindows: true);

            AddWindowsCandidates(candidates, "Google Chrome",
                [programFiles, programFilesX86, localAppData],
                @"Google\Chrome\Application\chrome.exe",
                "chrome://extensions/",
                chromeData);

            AddWindowsCandidates(candidates, "Microsoft Edge",
                [programFilesX86, programFiles, localAppData],
                @"Microsoft\Edge\Application\msedge.exe",
                "edge://extensions/",
                edgeData);

            AddWindowsCandidates(candidates, "Brave",
                [programFiles, programFilesX86, localAppData],
                @"BraveSoftware\Brave-Browser\Application\brave.exe",
                "brave://extensions/",
                braveData);

            AddWindowsCandidates(candidates, "Cốc Cốc",
                [programFiles, programFilesX86, localAppData],
                @"CocCoc\Browser\Application\browser.exe",
                "coccoc://extensions/",
                coccocData);

            AddWindowsCandidates(candidates, "Vivaldi",
                [localAppData, programFiles, programFilesX86],
                @"Vivaldi\Application\vivaldi.exe",
                "vivaldi://extensions/",
                vivaldiData);

            AddWindowsCandidates(candidates, "Opera",
                [localAppData, programFiles, programFilesX86],
                @"Programs\Opera\opera.exe",
                "opera://extensions/",
                operaData);
        }
        else if (os == OSPlatform.OSX)
        {
            var home = _getEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidates.Add(new DetectedBrowser(
                "Google Chrome",
                "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
                ExtensionsUrl: "chrome://extensions/",
                UserDataDirectory: CombineOptional(home, "Library/Application Support/Google/Chrome", isWindows: false)));
            candidates.Add(new DetectedBrowser(
                "Microsoft Edge",
                "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
                ExtensionsUrl: "edge://extensions/",
                UserDataDirectory: CombineOptional(home, "Library/Application Support/Microsoft Edge", isWindows: false)));
            candidates.Add(new DetectedBrowser(
                "Brave",
                "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser",
                ExtensionsUrl: "brave://extensions/",
                UserDataDirectory: CombineOptional(home, "Library/Application Support/BraveSoftware/Brave-Browser", isWindows: false)));
        }
        else
        {
            var home = _getEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var chromeData = CombineOptional(home, ".config/google-chrome", isWindows: false);
            var edgeData = CombineOptional(home, ".config/microsoft-edge", isWindows: false);
            var braveData = CombineOptional(home, ".config/BraveSoftware/Brave-Browser", isWindows: false);

            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/google-chrome", ExtensionsUrl: "chrome://extensions/", UserDataDirectory: chromeData));
            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/google-chrome-stable", ExtensionsUrl: "chrome://extensions/", UserDataDirectory: chromeData));
            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/chromium", ExtensionsUrl: "chrome://extensions/", UserDataDirectory: CombineOptional(home, ".config/chromium", isWindows: false)));
            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/chromium-browser", ExtensionsUrl: "chrome://extensions/", UserDataDirectory: CombineOptional(home, ".config/chromium", isWindows: false)));
            candidates.Add(new DetectedBrowser("Microsoft Edge", "/usr/bin/microsoft-edge", ExtensionsUrl: "edge://extensions/", UserDataDirectory: edgeData));
            candidates.Add(new DetectedBrowser("Microsoft Edge", "/usr/bin/microsoft-edge-stable", ExtensionsUrl: "edge://extensions/", UserDataDirectory: edgeData));
            candidates.Add(new DetectedBrowser("Brave", "/usr/bin/brave-browser", ExtensionsUrl: "brave://extensions/", UserDataDirectory: braveData));
            candidates.Add(new DetectedBrowser("Brave", "/usr/bin/brave", ExtensionsUrl: "brave://extensions/", UserDataDirectory: braveData));
        }

        return candidates;
    }

    public string ResolveProfileDirectory()
    {
        var dataDirOverride = _getEnvironmentVariable("KAZAK_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(dataDirOverride))
        {
            return Path.Combine(Path.GetFullPath(dataDirOverride.Trim()), ProfileFolderName);
        }

        var os = _getOsPlatform();
        if (os == OSPlatform.Windows)
        {
            var localAppData = _getEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }

            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                return CombineForOs(localAppData.Trim(), "kazak", ProfileFolderName, isWindows: true);
            }
        }
        else
        {
            var xdgDataHome = _getEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdgDataHome))
            {
                return CombineForOs(xdgDataHome.Trim(), "kazak", ProfileFolderName, isWindows: false);
            }

            var home = _getEnvironmentVariable("HOME");
            if (string.IsNullOrWhiteSpace(home))
            {
                home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }

            if (!string.IsNullOrWhiteSpace(home))
            {
                return CombineForOs(home.Trim(), ".local/share/kazak", ProfileFolderName, isWindows: false);
            }
        }

        return Path.Combine(Path.GetTempPath(), "kazak", ProfileFolderName);
    }

    public string? ResolveExtensionDirectory(string? appRoot = null)
    {
        var candidates = new List<string>(5);

        if (!string.IsNullOrWhiteSpace(appRoot))
        {
            var normalizedRoot = appRoot.Trim();
            candidates.Add(Path.Combine(normalizedRoot, "chrome-extension"));
            candidates.Add(normalizedRoot);
        }
        else
        {
            var resolvedRoot = RepoLocator.ResolveRepoRoot(null);
            candidates.Add(Path.Combine(resolvedRoot, "chrome-extension"));

            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                candidates.Add(Path.Combine(baseDir, "chrome-extension"));
                var parent = Directory.GetParent(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent != null)
                {
                    candidates.Add(Path.Combine(parent.FullName, "chrome-extension"));
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !seen.Add(candidate))
                continue;

            var manifestPath = Path.Combine(candidate, "manifest.json");
            if (_fileExists(manifestPath))
            {
                return candidate;
            }
        }

        return null;
    }

    public ProcessStartInfo BuildLaunchStartInfo(
        string browserPath,
        string profileDir,
        string extensionDir,
        string? startUrl = null)
    {
        if (string.IsNullOrWhiteSpace(browserPath))
            throw new ArgumentException("Browser executable path is required.", nameof(browserPath));
        if (string.IsNullOrWhiteSpace(profileDir))
            throw new ArgumentException("Isolated profile directory is required.", nameof(profileDir));
        if (string.IsNullOrWhiteSpace(extensionDir))
            throw new ArgumentException("Extension directory is required.", nameof(extensionDir));

        var resolvedUrl = ResolveSafeStartUrl(startUrl);
        var safeProfile = profileDir.Trim().Replace("\"", string.Empty);
        var safeExt = extensionDir.Trim().Replace("\"", string.Empty);

        return new ProcessStartInfo
        {
            FileName = browserPath.Trim(),
            Arguments = $"--user-data-dir=\"{safeProfile}\" --load-extension=\"{safeExt}\" --no-first-run {resolvedUrl}",
            UseShellExecute = false,
            CreateNoWindow = false
        };
    }

    public ProcessStartInfo BuildUserProfileLaunchStartInfo(
        string browserPath,
        string profileId,
        string? startUrl = null)
    {
        if (string.IsNullOrWhiteSpace(browserPath))
            throw new ArgumentException("Browser executable path is required.", nameof(browserPath));
        if (string.IsNullOrWhiteSpace(profileId))
            throw new ArgumentException("Profile ID is required.", nameof(profileId));

        var resolvedUrl = ResolveSafeStartUrl(startUrl);
        var safeProfileId = profileId.Trim().Replace("\"", string.Empty);

        return new ProcessStartInfo
        {
            FileName = browserPath.Trim(),
            Arguments = $"--profile-directory=\"{safeProfileId}\" {resolvedUrl}",
            UseShellExecute = false,
            CreateNoWindow = false
        };
    }

    public BrowserLaunchResult LaunchIsolatedBrowser(string? appRoot = null, string? startUrl = null)
    {
        var browser = DetectBrowser();
        if (browser == null)
        {
            return new BrowserLaunchResult(
                Success: false,
                ErrorMessage: "No supported Chromium browser (Google Chrome, Microsoft Edge, Brave, Cốc Cốc, Vivaldi, or Opera) was found.");
        }

        return LaunchBrowser(browser, profile: null, appRoot: appRoot, startUrl: startUrl);
    }

    public BrowserLaunchResult LaunchBrowser(
        DetectedBrowser browser,
        DetectedBrowserProfile? profile = null,
        string? appRoot = null,
        string? startUrl = null)
    {
        if (browser == null || string.IsNullOrWhiteSpace(browser.ExecutablePath))
        {
            return new BrowserLaunchResult(
                Success: false,
                ErrorMessage: "No supported Chromium browser was selected.");
        }

        var useIsolated = profile == null || profile.IsIsolatedKazakProfile;
        var extensionDir = ResolveExtensionDirectory(appRoot);

        if (useIsolated)
        {
            if (string.IsNullOrWhiteSpace(extensionDir))
            {
                return new BrowserLaunchResult(
                    Success: false,
                    BrowserName: browser.Name,
                    BrowserPath: browser.ExecutablePath,
                    ExtensionsUrl: browser.ExtensionsUrl,
                    ErrorMessage: "Chrome extension folder (chrome-extension/manifest.json) was not found.");
            }

            var profileDir = ResolveProfileDirectory();
            try
            {
                _ensureDirectory(profileDir);
                var startInfo = BuildLaunchStartInfo(browser.ExecutablePath, profileDir, extensionDir, startUrl);
                var started = _startProcess(startInfo);
                if (!started)
                {
                    return new BrowserLaunchResult(
                        Success: false,
                        BrowserName: browser.Name,
                        BrowserPath: browser.ExecutablePath,
                        ProfileDirectory: profileDir,
                        ExtensionDirectory: extensionDir,
                        UsedIsolatedProfile: true,
                        ExtensionsUrl: browser.ExtensionsUrl,
                        ErrorMessage: $"Failed to start {browser.Name}.");
                }

                return new BrowserLaunchResult(
                    Success: true,
                    BrowserName: browser.Name,
                    BrowserPath: browser.ExecutablePath,
                    ProfileDirectory: profileDir,
                    ExtensionDirectory: extensionDir,
                    UsedIsolatedProfile: true,
                    ExtensionsUrl: browser.ExtensionsUrl);
            }
            catch (Exception ex)
            {
                return new BrowserLaunchResult(
                    Success: false,
                    BrowserName: browser.Name,
                    BrowserPath: browser.ExecutablePath,
                    ProfileDirectory: profileDir,
                    ExtensionDirectory: extensionDir,
                    UsedIsolatedProfile: true,
                    ExtensionsUrl: browser.ExtensionsUrl,
                    ErrorMessage: ex.Message);
            }
        }

        // Real personal profile selected — launch cleanly with --profile-directory (no --load-extension override).
        try
        {
            var startInfo = BuildUserProfileLaunchStartInfo(browser.ExecutablePath, profile!.Id, startUrl);
            var started = _startProcess(startInfo);
            if (!started)
            {
                return new BrowserLaunchResult(
                    Success: false,
                    BrowserName: browser.Name,
                    BrowserPath: browser.ExecutablePath,
                    ProfileDirectory: profile.DirectoryPath,
                    ExtensionDirectory: extensionDir,
                    UsedIsolatedProfile: false,
                    ExtensionsUrl: browser.ExtensionsUrl,
                    ErrorMessage: $"Failed to start {browser.Name}.");
            }

            return new BrowserLaunchResult(
                Success: true,
                BrowserName: browser.Name,
                BrowserPath: browser.ExecutablePath,
                ProfileDirectory: profile.DirectoryPath,
                ExtensionDirectory: extensionDir,
                UsedIsolatedProfile: false,
                ExtensionsUrl: browser.ExtensionsUrl);
        }
        catch (Exception ex)
        {
            return new BrowserLaunchResult(
                Success: false,
                BrowserName: browser.Name,
                BrowserPath: browser.ExecutablePath,
                ProfileDirectory: profile!.DirectoryPath,
                ExtensionDirectory: extensionDir,
                UsedIsolatedProfile: false,
                ExtensionsUrl: browser.ExtensionsUrl,
                ErrorMessage: ex.Message);
        }
    }

    public bool IsExtensionOutdated(string? extensionVersion, string appVersion)
    {
        if (string.IsNullOrWhiteSpace(extensionVersion) || string.IsNullOrWhiteSpace(appVersion))
            return false;

        return AppUpdaterService.IsNewerVersion(extensionVersion, appVersion);
    }

    public bool TryOpenPlayerProfile(string? profileUrl)
    {
        if (!IsAllowedPlayerProfileUrl(profileUrl, out var normalizedUrl))
            return false;

        try
        {
            return _openUrl(normalizedUrl);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsAllowedPlayerProfileUrl(string? profileUrl) =>
        IsAllowedPlayerProfileUrl(profileUrl, out _);

    public static bool IsAllowedPlayerProfileUrl(string? profileUrl, out string normalizedUrl)
    {
        normalizedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(profileUrl))
            return false;

        var raw = profileUrl.Trim();

        if (raw.IndexOfAny(['\r', '\n', '\t', ' ', '\\', '%', '?', '#']) >= 0 ||
            raw.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (!ChessComProfileRegex().IsMatch(raw) && !LichessProfileRegex().IsMatch(raw))
        {
            return false;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host == "www.chess.com")
        {
            if (!uri.AbsolutePath.StartsWith("/member/", StringComparison.Ordinal))
                return false;

            var username = uri.AbsolutePath["/member/".Length..];
            if (!ValidUsernameRegex().IsMatch(username))
                return false;

            normalizedUrl = $"https://www.chess.com/member/{username}";
            return true;
        }

        if (host == "lichess.org")
        {
            if (!uri.AbsolutePath.StartsWith("/@/", StringComparison.Ordinal))
                return false;

            var username = uri.AbsolutePath["/@/".Length..];
            if (!ValidUsernameRegex().IsMatch(username))
                return false;

            normalizedUrl = $"https://lichess.org/@/{username}";
            return true;
        }

        return false;
    }

    public static string? MapProgIdToBrowserName(string? progId)
    {
        if (string.IsNullOrWhiteSpace(progId))
            return null;

        var id = progId.Trim().ToLowerInvariant();
        if (id.Contains("chrome"))
            return "Google Chrome";
        if (id.Contains("msedge") || id.Contains("edge"))
            return "Microsoft Edge";
        if (id.Contains("brave"))
            return "Brave";
        if (id.Contains("coccoc"))
            return "Cốc Cốc";
        if (id.Contains("vivaldi"))
            return "Vivaldi";
        if (id.Contains("opera"))
            return "Opera";

        return null;
    }

    private string? ReadManifestVersion(string manifestPath)
    {
        try
        {
            var json = _readAllText(manifestPath);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString()?.Trim();
        }
        catch
        {
            // Malformed manifest treated as unknown version.
        }

        return null;
    }

    private static void TryAppendProfilesFromLocalState(
        string json,
        string userDataDir,
        List<DetectedBrowserProfile> target)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("profile", out var profileObj) ||
                !profileObj.TryGetProperty("info_cache", out var infoCache) ||
                infoCache.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var prop in infoCache.EnumerateObject())
            {
                var id = prop.Name?.Trim();
                if (string.IsNullOrWhiteSpace(id))
                    continue;

                string displayName = id;
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    if (prop.Value.TryGetProperty("name", out var nameProp) &&
                        nameProp.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(nameProp.GetString()))
                    {
                        var friendly = nameProp.GetString()!.Trim();
                        displayName = string.Equals(friendly, id, StringComparison.OrdinalIgnoreCase)
                            ? id
                            : $"{friendly} ({id})";
                    }
                }

                target.Add(new DetectedBrowserProfile(
                    Id: id,
                    DisplayName: displayName,
                    DirectoryPath: CombineChild(userDataDir, id),
                    IsIsolatedKazakProfile: false));
            }
        }
        catch
        {
            // Ignore malformed Local State JSON safely.
        }
    }

    private static void ParseProfilePreferences(
        string json,
        string expectedExtensionDir,
        out bool? devModeEnabled,
        out bool? installed,
        out string? installedVersion)
    {
        devModeEnabled = null;
        installed = null;
        installedVersion = null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("extensions", out var extObj) && extObj.ValueKind == JsonValueKind.Object)
            {
                if (extObj.TryGetProperty("ui", out var uiObj) &&
                    uiObj.ValueKind == JsonValueKind.Object &&
                    uiObj.TryGetProperty("developer_mode", out var devProp) &&
                    (devProp.ValueKind == JsonValueKind.True || devProp.ValueKind == JsonValueKind.False))
                {
                    devModeEnabled = devProp.GetBoolean();
                }

                if (extObj.TryGetProperty("settings", out var settingsObj) &&
                    settingsObj.ValueKind == JsonValueKind.Object)
                {
                    var normExpected = NormalizePathForCompare(expectedExtensionDir);
                    foreach (var entry in settingsObj.EnumerateObject())
                    {
                        if (entry.Value.ValueKind != JsonValueKind.Object)
                            continue;

                        var pathMatches = false;
                        if (entry.Value.TryGetProperty("path", out var pathProp) &&
                            pathProp.ValueKind == JsonValueKind.String)
                        {
                            var extPath = pathProp.GetString();
                            if (!string.IsNullOrWhiteSpace(extPath))
                            {
                                var normPath = NormalizePathForCompare(extPath);
                                pathMatches = string.Equals(normPath, normExpected, StringComparison.OrdinalIgnoreCase);
                            }
                        }

                        string? entryName = null;
                        string? entryVersion = null;
                        if (entry.Value.TryGetProperty("manifest", out var manifestObj) &&
                            manifestObj.ValueKind == JsonValueKind.Object)
                        {
                            if (manifestObj.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                                entryName = n.GetString();
                            if (manifestObj.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                                entryVersion = v.GetString()?.Trim();
                        }

                        var nameMatches = !string.IsNullOrWhiteSpace(entryName) &&
                            entryName.Contains("kazak", StringComparison.OrdinalIgnoreCase);

                        if (pathMatches || nameMatches)
                        {
                            installed = true;
                            installedVersion = entryVersion;
                            return;
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed Preferences JSON safely.
        }
    }

    private static string NormalizePathForCompare(string path) =>
        path.Trim().Replace('/', '\\').TrimEnd('\\');

    private static string CombineChild(string parent, string child)
    {
        var sep = parent.Contains('\\') && !parent.Contains('/') ? '\\' : Path.DirectorySeparatorChar;
        return $"{parent.TrimEnd('\\', '/')}{sep}{child.Trim('\\', '/')}";
    }

    private static string? CombineOptional(string? root, string relative, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(root))
            return null;

        var sep = isWindows ? '\\' : '/';
        var r = root.Trim().TrimEnd('\\', '/');
        var rel = isWindows ? relative.Replace('/', '\\').Trim('\\') : relative.Replace('\\', '/').Trim('/');
        return $"{r}{sep}{rel}";
    }

    private string? SafeGetDefaultProgId()
    {
        try
        {
            return _getDefaultBrowserProgId();
        }
        catch
        {
            return null;
        }
    }

    private static string? DetectSystemDefaultProgId()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
                return key?.GetValue("ProgId") as string;
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static string? ReadTextSafe(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch
        {
            return null;
        }
    }

    private static string ResolveSafeStartUrl(string? startUrl)
    {
        if (string.IsNullOrWhiteSpace(startUrl))
            return DefaultChessUrl;

        var trimmed = startUrl.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            uri.IsDefaultPort &&
            string.IsNullOrEmpty(uri.UserInfo) &&
            AllowedStartHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
        {
            return uri.AbsoluteUri;
        }

        return DefaultChessUrl;
    }

    private static void AddWindowsCandidates(
        List<DetectedBrowser> candidates,
        string browserName,
        string?[] roots,
        string relativeExePath,
        string extensionsUrl,
        string? userDataDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
                continue;

            var trimmedRoot = root.Trim().TrimEnd('\\', '/');
            var combined = $"{trimmedRoot}\\{relativeExePath}";
            if (seen.Add(combined))
            {
                candidates.Add(new DetectedBrowser(
                    Name: browserName,
                    ExecutablePath: combined,
                    IsDefault: false,
                    ExtensionsUrl: extensionsUrl,
                    UserDataDirectory: userDataDir));
            }
        }
    }

    private static string CombineForOs(string root, string middle, string leaf, bool isWindows)
    {
        if (isWindows)
        {
            var r = root.TrimEnd('\\', '/');
            var m = middle.Replace('/', '\\').Trim('\\');
            var l = leaf.Replace('/', '\\').Trim('\\');
            return $"{r}\\{m}\\{l}";
        }

        var ur = root.TrimEnd('/');
        var um = middle.Replace('\\', '/').Trim('/');
        var ul = leaf.Replace('\\', '/').Trim('/');
        return $"{ur}/{um}/{ul}";
    }

    private static bool StartDetachedProcess(ProcessStartInfo psi) =>
        Process.Start(psi) != null;

    private static bool OpenBrowserUrl(string url)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }) != null;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return Process.Start(new ProcessStartInfo("open", url) { UseShellExecute = false }) != null;
        }

        return Process.Start(new ProcessStartInfo("xdg-open", url) { UseShellExecute = false }) != null;
    }

    private static OSPlatform GetCurrentOsPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return OSPlatform.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return OSPlatform.OSX;
        return OSPlatform.Linux;
    }

    [GeneratedRegex(@"^https://www\.chess\.com/member/[A-Za-z0-9_-]{1,50}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChessComProfileRegex();

    [GeneratedRegex(@"^https://lichess\.org/@/[A-Za-z0-9_-]{1,50}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LichessProfileRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,50}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidUsernameRegex();
}
