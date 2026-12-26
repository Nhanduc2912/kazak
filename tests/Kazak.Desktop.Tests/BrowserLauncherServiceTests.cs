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
            fileExists: p => existing.Contains(p));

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
}
