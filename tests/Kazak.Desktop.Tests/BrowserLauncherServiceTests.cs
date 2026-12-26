using System.Diagnostics;
using System.Runtime.InteropServices;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public class BrowserLauncherServiceTests
{
    private static Func<string, string?> MapEnv(Dictionary<string, string?> values) =>
        key => values.TryGetValue(key, out var val) ? val : null;

    [Fact]
    public void DetectBrowser_Windows_PrioritizesChromeOverEdgeOverBrave()
    {
        var env = MapEnv(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ProgramFiles"] = @"C:\Program Files",
            ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
            ["LOCALAPPDATA"] = @"C:\Users\tester\AppData\Local"
        });

        var chromePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
        var edgePath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
        var bravePath = @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe";

        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chromePath, edgePath, bravePath };
        var svc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: env,
            fileExists: p => existing.Contains(p),
            getDefaultBrowserProgId: () => null);

        var first = svc.DetectBrowser();
        Assert.NotNull(first);
        Assert.Equal("Google Chrome", first!.Name);
        Assert.Equal(chromePath, first.ExecutablePath);

        existing.Remove(chromePath);
        var second = svc.DetectBrowser();
        Assert.NotNull(second);
        Assert.Equal("Microsoft Edge", second!.Name);
        Assert.Equal(edgePath, second.ExecutablePath);

        existing.Remove(edgePath);
        var third = svc.DetectBrowser();
        Assert.NotNull(third);
        Assert.Equal("Brave", third!.Name);
        Assert.Equal(bravePath, third.ExecutablePath);

        existing.Remove(bravePath);
        Assert.Null(svc.DetectBrowser());
    }

    [Fact]
    public void DetectBrowser_Windows_SupportsLocalAppDataChromeInstall()
    {
        var env = MapEnv(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ProgramFiles"] = @"C:\Program Files",
            ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
            ["LOCALAPPDATA"] = @"C:\Users\tester\AppData\Local"
        });

        var localChrome = @"C:\Users\tester\AppData\Local\Google\Chrome\Application\chrome.exe";
        var svc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: env,
            fileExists: p => string.Equals(p, localChrome, StringComparison.OrdinalIgnoreCase));

        var detected = svc.DetectBrowser();
        Assert.NotNull(detected);
        Assert.Equal("Google Chrome", detected!.Name);
        Assert.Equal(localChrome, detected.ExecutablePath);
    }

    [Fact]
    public void DetectBrowser_LinuxAndMacOS_RespectsPriorityOrder()
    {
        var linuxEdgeOnly = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Linux,
            fileExists: p => p is "/usr/bin/microsoft-edge" or "/usr/bin/brave-browser");

        var linuxDetected = linuxEdgeOnly.DetectBrowser();
        Assert.NotNull(linuxDetected);
        Assert.Equal("Microsoft Edge", linuxDetected!.Name);
        Assert.Equal("/usr/bin/microsoft-edge", linuxDetected.ExecutablePath);

        var macChrome = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.OSX,
            fileExists: p => p == "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome");

        var macDetected = macChrome.DetectBrowser();
        Assert.NotNull(macDetected);
        Assert.Equal("Google Chrome", macDetected!.Name);
    }

    [Fact]
    public void ResolveProfileDirectory_UsesIsolatedKazakDirectoryAndRespectsOverrides()
    {
        // Windows default (%LOCALAPPDATA%\kazak\browser-profile)
        var winSvc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: MapEnv(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["LOCALAPPDATA"] = @"C:\Users\tester\AppData\Local"
            }));

        var winProfile = winSvc.ResolveProfileDirectory();
        Assert.Equal(@"C:\Users\tester\AppData\Local\kazak\browser-profile", winProfile);
        Assert.DoesNotContain("Google\\Chrome\\User Data", winProfile, StringComparison.OrdinalIgnoreCase);

        // Unix with XDG_DATA_HOME
        var xdgSvc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Linux,
            getEnvironmentVariable: MapEnv(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["XDG_DATA_HOME"] = "/home/tester/.xdg-data"
            }));
        Assert.Equal("/home/tester/.xdg-data/kazak/browser-profile", xdgSvc.ResolveProfileDirectory());

        // KAZAK_DATA_DIR override takes precedence over OS defaults
        var customDataDir = Path.Combine(Path.GetTempPath(), "kazak-custom-data-dir-test");
        var overrideSvc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: MapEnv(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["KAZAK_DATA_DIR"] = customDataDir,
                ["LOCALAPPDATA"] = @"C:\Users\tester\AppData\Local"
            }));
        Assert.Equal(
            Path.Combine(Path.GetFullPath(customDataDir), "browser-profile"),
            overrideSvc.ResolveProfileDirectory());
    }

    [Fact]
    public void BuildLaunchStartInfo_ConstructsIsolatedUserDataDirAndLoadExtensionArguments()
    {
        var svc = new BrowserLauncherService();
        var psi = svc.BuildLaunchStartInfo(
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Users\tester\AppData\Local\kazak\browser-profile",
            @"C:\Program Files\kazak\chrome-extension");

        Assert.False(psi.UseShellExecute);
        Assert.Equal(@"C:\Program Files\Google\Chrome\Application\chrome.exe", psi.FileName);
        Assert.Equal(
            "--user-data-dir=\"C:\\Users\\tester\\AppData\\Local\\kazak\\browser-profile\" " +
            "--load-extension=\"C:\\Program Files\\kazak\\chrome-extension\" " +
            "--no-first-run https://www.chess.com/play/online",
            psi.Arguments);
    }

    [Fact]
    public void BuildLaunchStartInfo_RejectsUntrustedStartUrlAndFallsBackToChessCom()
    {
        var svc = new BrowserLauncherService();

        var malicious = svc.BuildLaunchStartInfo("/usr/bin/google-chrome", "/tmp/p", "/tmp/ext", "javascript:alert(1)");
        Assert.EndsWith("https://www.chess.com/play/online", malicious.Arguments);

        var lichess = svc.BuildLaunchStartInfo("/usr/bin/google-chrome", "/tmp/p", "/tmp/ext", "https://lichess.org/");
        Assert.EndsWith("https://lichess.org/", lichess.Arguments);
    }

    [Fact]
    public void LaunchIsolatedBrowser_SucceedsWithInjectedSeamsAndCreatesProfileDirectory()
    {
        var chromePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
        var appRoot = @"C:\Apps\kazak";
        var extManifest = Path.Combine(appRoot, "chrome-extension", "manifest.json");
        var ensuredDirs = new List<string>();
        ProcessStartInfo? launchedPsi = null;

        var svc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: MapEnv(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ProgramFiles"] = @"C:\Program Files",
                ["LOCALAPPDATA"] = @"C:\Users\tester\AppData\Local"
            }),
            fileExists: p =>
                string.Equals(p, chromePath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p, extManifest, StringComparison.OrdinalIgnoreCase),
            ensureDirectory: dir => ensuredDirs.Add(dir),
            startProcess: psi =>
            {
                launchedPsi = psi;
                return true;
            });

        var result = svc.LaunchIsolatedBrowser(appRoot);

        Assert.True(result.Success);
        Assert.Equal("Google Chrome", result.BrowserName);
        Assert.Equal(chromePath, result.BrowserPath);
        Assert.Equal(@"C:\Users\tester\AppData\Local\kazak\browser-profile", result.ProfileDirectory);
        Assert.Equal(Path.Combine(appRoot, "chrome-extension"), result.ExtensionDirectory);
        Assert.Single(ensuredDirs);
        Assert.NotNull(launchedPsi);
        Assert.False(launchedPsi!.UseShellExecute);
        Assert.Contains("--user-data-dir=", launchedPsi.Arguments);
        Assert.Contains("--load-extension=", launchedPsi.Arguments);
        Assert.Contains("--no-first-run", launchedPsi.Arguments);
    }

    [Fact]
    public void LaunchIsolatedBrowser_WhenExtensionMissing_ReturnsGracefulError()
    {
        var chromePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
        var startInvoked = false;

        var svc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: MapEnv(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ProgramFiles"] = @"C:\Program Files",
                ["LOCALAPPDATA"] = @"C:\Users\tester\AppData\Local"
            }),
            fileExists: p => string.Equals(p, chromePath, StringComparison.OrdinalIgnoreCase),
            startProcess: _ =>
            {
                startInvoked = true;
                return true;
            });

        var result = svc.LaunchIsolatedBrowser(@"C:\MissingRoot");

        Assert.False(result.Success);
        Assert.False(startInvoked);
        Assert.Contains("manifest.json", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LaunchIsolatedBrowser_WhenNoBrowserInstalled_ReturnsGracefulError()
    {
        var svc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            fileExists: _ => false);

        var result = svc.LaunchIsolatedBrowser(@"C:\Apps\kazak");

        Assert.False(result.Success);
        Assert.Contains("Chromium", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("1.5.1", "2.0.0", true)]
    [InlineData("v1.4.0", "v1.5.1", true)]
    [InlineData("2.0.0-beta.1", "2.0.0", true)]
    [InlineData("2.0.0", "2.0.0", false)]
    [InlineData("2.1.0", "2.0.0", false)]
    [InlineData("1.5.1", "1.5.1", false)]
    [InlineData(null, "2.0.0", false)]
    [InlineData("", "2.0.0", false)]
    [InlineData("not-a-semver", "2.0.0", false)]
    [InlineData("1.5.1", "", false)]
    public void IsExtensionOutdated_ComparesSemVerCleanly(string? extensionVersion, string appVersion, bool expected)
    {
        var svc = new BrowserLauncherService();
        Assert.Equal(expected, svc.IsExtensionOutdated(extensionVersion, appVersion));
    }

    [Theory]
    [InlineData("https://www.chess.com/member/MagnusCarlsen", "https://www.chess.com/member/MagnusCarlsen")]
    [InlineData("https://www.chess.com/member/hikaru_123-abc", "https://www.chess.com/member/hikaru_123-abc")]
    [InlineData("https://lichess.org/@/DrNykterstein", "https://lichess.org/@/DrNykterstein")]
    [InlineData("https://lichess.org/@/player_01-test", "https://lichess.org/@/player_01-test")]
    [InlineData("  HTTPS://WWW.CHESS.COM/member/CaseHost  ", "https://www.chess.com/member/CaseHost")]
    public void TryOpenPlayerProfile_AllowsValidChessComAndLichessUrls(string inputUrl, string expectedOpenedUrl)
    {
        string? opened = null;
        var svc = new BrowserLauncherService(openUrl: url =>
        {
            opened = url;
            return true;
        });

        Assert.True(svc.TryOpenPlayerProfile(inputUrl));
        Assert.Equal(expectedOpenedUrl, opened);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("http://www.chess.com/member/MagnusCarlsen")]
    [InlineData("http://lichess.org/@/DrNykterstein")]
    [InlineData("https://chess.com/member/MagnusCarlsen")]
    [InlineData("https://evil.com/member/MagnusCarlsen")]
    [InlineData("https://www.chess.com.evil.com/member/MagnusCarlsen")]
    [InlineData("https://lichess.org.evil.com/@/DrNykterstein")]
    [InlineData("https://www.chess.com/member/../../admin")]
    [InlineData("https://www.chess.com/member/user/extra")]
    [InlineData("https://www.chess.com/member/user%2f..%2fadmin")]
    [InlineData("https://www.chess.com/member/user?redirect=https://evil.com")]
    [InlineData("https://www.chess.com/member/user#fragment")]
    [InlineData("https://user:pass@www.chess.com/member/MagnusCarlsen")]
    [InlineData("https://www.chess.com:8443/member/MagnusCarlsen")]
    [InlineData("https://lichess.org/@/user;calc.exe")]
    [InlineData("https://lichess.org/@/user name")]
    [InlineData("https://www.chess.com/member/")]
    [InlineData("https://lichess.org/@/")]
    public void TryOpenPlayerProfile_RejectsUnsafeOrDisallowedUrls(string? unsafeUrl)
    {
        var openCalled = false;
        var svc = new BrowserLauncherService(openUrl: _ =>
        {
            openCalled = true;
            return true;
        });

        Assert.False(BrowserLauncherService.IsAllowedPlayerProfileUrl(unsafeUrl));
        Assert.False(svc.TryOpenPlayerProfile(unsafeUrl));
        Assert.False(openCalled);
    }

    [Fact]
    public void DetectAllBrowsers_PlacesOsDefaultFirstAndIncludesCocCoc()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
            @"C:\Program Files\CocCoc\Browser\Application\browser.exe"
        };

        var svc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: key => key switch
            {
                "ProgramFiles" => @"C:\Program Files",
                "LOCALAPPDATA" => @"C:\Users\Tester\AppData\Local",
                _ => null
            },
            fileExists: files.Contains,
            getDefaultBrowserProgId: () => "BraveHTML");

        var all = svc.DetectAllBrowsers();
        Assert.Equal(3, all.Count);
        Assert.Equal("Brave", all[0].Name);
        Assert.True(all[0].IsDefault);
        Assert.Equal("brave://extensions/", all[0].ExtensionsUrl);
        Assert.Contains(all, b => b.Name == "Cốc Cốc" && b.ExtensionsUrl == "coccoc://extensions/");
        Assert.Equal("Brave", svc.DetectDefaultBrowser()!.Name);
    }

    [Fact]
    public void DetectProfiles_ReadsLocalStateAndIncludesIsolatedProfileFirst()
    {
        const string userData = @"C:\Users\Tester\AppData\Local\BraveSoftware\Brave-Browser\User Data";
        const string localState = """
            {
              "profile": {
                "info_cache": {
                  "Default": { "name": "Personal" },
                  "Profile 2": { "name": "Chess Work" }
                }
              }
            }
            """;

        var svc = new BrowserLauncherService(
            getOsPlatform: () => OSPlatform.Windows,
            getEnvironmentVariable: key => key == "LOCALAPPDATA" ? @"C:\Users\Tester\AppData\Local" : null,
            fileExists: p => p.Equals($@"{userData}\Local State", StringComparison.OrdinalIgnoreCase),
            readAllText: p => p.Equals($@"{userData}\Local State", StringComparison.OrdinalIgnoreCase) ? localState : null);

        var browser = new DetectedBrowser("Brave", "brave.exe", IsDefault: true, "brave://extensions/", userData);
        var profiles = svc.DetectProfiles(browser);

        Assert.Equal(3, profiles.Count);
        Assert.True(profiles[0].IsIsolatedKazakProfile);
        Assert.Equal("Default", profiles[1].Id);
        Assert.Equal("Personal (Default)", profiles[1].DisplayName);
        Assert.False(profiles[1].IsIsolatedKazakProfile);
        Assert.Equal("Profile 2", profiles[2].Id);
        Assert.Equal("Chess Work (Profile 2)", profiles[2].DisplayName);
    }

    [Fact]
    public void LaunchBrowser_RealUserProfile_UsesProfileDirectoryWithoutLoadExtension()
    {
        ProcessStartInfo? captured = null;
        var svc = new BrowserLauncherService(
            fileExists: _ => false,
            startProcess: psi =>
            {
                captured = psi;
                return true;
            });

        var browser = new DetectedBrowser("Brave", @"C:\brave.exe", true, "brave://extensions/");
        var profile = new DetectedBrowserProfile("Profile 2", "Chess Work", @"C:\User Data\Profile 2", IsIsolatedKazakProfile: false);

        var result = svc.LaunchBrowser(browser, profile, appRoot: @"C:\kazak");
        Assert.True(result.Success);
        Assert.False(result.UsedIsolatedProfile);
        Assert.NotNull(captured);
        Assert.Contains("--profile-directory=\"Profile 2\"", captured!.Arguments);
        Assert.DoesNotContain("--load-extension", captured.Arguments);
        Assert.DoesNotContain("--user-data-dir", captured.Arguments);
    }

    [Fact]
    public void InspectExtensionStatus_ReportsDevModeOffNotInstalledOutdatedAndConnected()
    {
        const string manifestPath = @"C:\kazak\chrome-extension\manifest.json";
        const string profileDir = @"C:\User Data\Default";
        const string prefsPath = @"C:\User Data\Default\Preferences";

        string currentPrefs = """{ "extensions": { "ui": { "developer_mode": false }, "settings": {} } }""";
        var svc = new BrowserLauncherService(
            fileExists: p => p.Equals(manifestPath, StringComparison.OrdinalIgnoreCase) ||
                             p.Equals(prefsPath, StringComparison.OrdinalIgnoreCase),
            readAllText: p => p.Equals(manifestPath, StringComparison.OrdinalIgnoreCase)
                ? """{ "name": "kazak", "version": "2.0.0" }"""
                : currentPrefs);

        var browser = new DetectedBrowser("Brave", "brave.exe", true, "brave://extensions/", @"C:\User Data");
        var profile = new DetectedBrowserProfile("Default", "Default", profileDir, IsIsolatedKazakProfile: false);

        // 1. Developer mode OFF
        var d1 = svc.InspectExtensionStatus(browser, profile, @"C:\kazak", false, null, "2.0.0");
        Assert.True(d1.FolderReady);
        Assert.False(d1.DeveloperModeEnabled);
        Assert.Equal("dev_mode_off", d1.SummaryIssueKey);

        // 2. Developer mode ON, not installed yet
        currentPrefs = """{ "extensions": { "ui": { "developer_mode": true }, "settings": {} } }""";
        var d2 = svc.InspectExtensionStatus(browser, profile, @"C:\kazak", false, null, "2.0.0");
        Assert.True(d2.DeveloperModeEnabled);
        Assert.False(d2.ExtensionInstalledInProfile);
        Assert.Equal("not_installed", d2.SummaryIssueKey);

        // 3. Installed with older version (1.5.1 < 2.0.0)
        currentPrefs = """
            { "extensions": { "ui": { "developer_mode": true }, "settings": { "abc": { "path": "C:\\kazak\\chrome-extension", "manifest": { "name": "kazak", "version": "1.5.1" } } } } }
            """;
        var d3 = svc.InspectExtensionStatus(browser, profile, @"C:\kazak", false, null, "2.0.0");
        Assert.True(d3.ExtensionInstalledInProfile);
        Assert.True(d3.IsOutdated);
        Assert.Equal("outdated", d3.SummaryIssueKey);

        // 4. Installed current version and live connected
        var d4 = svc.InspectExtensionStatus(browser, profile, @"C:\kazak", true, "2.0.0", "2.0.0");
        Assert.False(d4.IsOutdated);
        Assert.True(d4.IsConnectedLive);
        Assert.Equal("connected", d4.SummaryIssueKey);
    }
}
