using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Kazak.Desktop.Services;

/// <summary>
/// Detects installed Chromium-based browsers (Chrome -> Edge -> Brave) and launches an isolated
/// profile directory with kazak's Chrome extension preloaded via <c>--load-extension</c>,
/// without ever touching the user's personal browser profile.
/// </summary>
public sealed partial class BrowserLauncherService : IBrowserLauncherService
{
    public const string DefaultChessUrl = "https://www.chess.com/play/online";
    public const string DefaultLichessUrl = "https://lichess.org/";
    public const string ProfileFolderName = "browser-profile";

    private static readonly string[] AllowedStartHosts =
    [
        "www.chess.com",
        "chess.com",
        "lichess.org"
    ];

    private readonly Func<OSPlatform> _getOsPlatform;
    private readonly Func<string, string?> _getEnvironmentVariable;
    private readonly Func<string, bool> _fileExists;
    private readonly Action<string> _ensureDirectory;
    private readonly Func<ProcessStartInfo, bool> _startProcess;
    private readonly Func<string, bool> _openUrl;

    public BrowserLauncherService(
        Func<OSPlatform>? getOsPlatform = null,
        Func<string, string?>? getEnvironmentVariable = null,
        Func<string, bool>? fileExists = null,
        Action<string>? ensureDirectory = null,
        Func<ProcessStartInfo, bool>? startProcess = null,
        Func<string, bool>? openUrl = null)
    {
        _getOsPlatform = getOsPlatform ?? GetCurrentOsPlatform;
        _getEnvironmentVariable = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        _fileExists = fileExists ?? File.Exists;
        _ensureDirectory = ensureDirectory ?? (path => Directory.CreateDirectory(path));
        _startProcess = startProcess ?? StartDetachedProcess;
        _openUrl = openUrl ?? OpenBrowserUrl;
    }

    public DetectedBrowser? DetectBrowser()
    {
        foreach (var candidate in GetBrowserCandidates())
        {
            if (!string.IsNullOrWhiteSpace(candidate.ExecutablePath) &&
                _fileExists(candidate.ExecutablePath))
            {
                return candidate;
            }
        }

        return null;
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

            AddWindowsCandidates(candidates, "Google Chrome",
                [programFiles, programFilesX86, localAppData],
                @"Google\Chrome\Application\chrome.exe");

            AddWindowsCandidates(candidates, "Microsoft Edge",
                [programFilesX86, programFiles, localAppData],
                @"Microsoft\Edge\Application\msedge.exe");

            AddWindowsCandidates(candidates, "Brave",
                [programFiles, programFilesX86, localAppData],
                @"BraveSoftware\Brave-Browser\Application\brave.exe");
        }
        else if (os == OSPlatform.OSX)
        {
            candidates.Add(new DetectedBrowser("Google Chrome", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"));
            candidates.Add(new DetectedBrowser("Microsoft Edge", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"));
            candidates.Add(new DetectedBrowser("Brave", "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser"));
        }
        else
        {
            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/google-chrome"));
            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/google-chrome-stable"));
            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/chromium"));
            candidates.Add(new DetectedBrowser("Google Chrome", "/usr/bin/chromium-browser"));
            candidates.Add(new DetectedBrowser("Microsoft Edge", "/usr/bin/microsoft-edge"));
            candidates.Add(new DetectedBrowser("Microsoft Edge", "/usr/bin/microsoft-edge-stable"));
            candidates.Add(new DetectedBrowser("Brave", "/usr/bin/brave-browser"));
            candidates.Add(new DetectedBrowser("Brave", "/usr/bin/brave"));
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

    public BrowserLaunchResult LaunchIsolatedBrowser(string? appRoot = null, string? startUrl = null)
    {
        var browser = DetectBrowser();
        if (browser == null)
        {
            return new BrowserLaunchResult(
                Success: false,
                ErrorMessage: "No supported Chromium browser (Google Chrome, Microsoft Edge, or Brave) was found.");
        }

        var extensionDir = ResolveExtensionDirectory(appRoot);
        if (string.IsNullOrWhiteSpace(extensionDir))
        {
            return new BrowserLaunchResult(
                Success: false,
                BrowserName: browser.Name,
                BrowserPath: browser.ExecutablePath,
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
                    ErrorMessage: $"Failed to start {browser.Name}.");
            }

            return new BrowserLaunchResult(
                Success: true,
                BrowserName: browser.Name,
                BrowserPath: browser.ExecutablePath,
                ProfileDirectory: profileDir,
                ExtensionDirectory: extensionDir);
        }
        catch (Exception ex)
        {
            return new BrowserLaunchResult(
                Success: false,
                BrowserName: browser.Name,
                BrowserPath: browser.ExecutablePath,
                ProfileDirectory: profileDir,
                ExtensionDirectory: extensionDir,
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

        // Reject control characters, whitespace, backslashes, percent-encoding, or traversal tokens up front.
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
        string relativeExePath)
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
                candidates.Add(new DetectedBrowser(browserName, combined));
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
