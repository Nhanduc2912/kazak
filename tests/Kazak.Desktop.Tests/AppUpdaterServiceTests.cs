using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public sealed class AppUpdaterServiceTests : IDisposable
{
    private readonly string _tempDir;

    public AppUpdaterServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "kazak-updater-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    [Theory]
    [InlineData("1.5.0", "v1.6.0", true)]
    [InlineData("1.5.0", "v1.10.0", true)]
    [InlineData("1.5.0", "2.0.0", true)]
    [InlineData("1.5.0", "v1.5.1", true)]
    [InlineData("1.5.0", "v1.5.0", false)]
    [InlineData("1.5.0", "1.4.9", false)]
    [InlineData("1.5.0", "v1.6.0-beta.1", true)]
    [InlineData("1.5.0-beta.1", "1.5.0", true)]
    [InlineData("1.5.0", "1.5.0-beta.1", false)]
    [InlineData("1.5.0-beta.1", "1.5.0-beta.2", true)]
    [InlineData("1.5.0", "invalid", false)]
    [InlineData("1.4.0", "invalid", false)]
    [InlineData("1.4.0", "nightly", false)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string current, string candidate, bool expected)
    {
        Assert.Equal(expected, AppUpdaterService.IsNewerVersion(current, candidate));
    }

    [Fact]
    public void ParseSemVer_ReturnsNullForInvalidInputs()
    {
        Assert.Null(AppUpdaterService.ParseSemVer(null));
        Assert.Null(AppUpdaterService.ParseSemVer(""));
        Assert.Null(AppUpdaterService.ParseSemVer("invalid"));
        Assert.Null(AppUpdaterService.ParseSemVer("nightly"));
        Assert.Null(AppUpdaterService.ParseSemVer("v1.5.0-"));
        Assert.Equal(new Version(1, 5, 0), AppUpdaterService.ParseSemVer("v1.5.0"));
    }

    [Theory]
    [InlineData("https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/foo.exe", true)]
    [InlineData("https://release-assets.githubusercontent.com/foo.exe", true)]
    [InlineData("http://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe", false)]
    [InlineData("https://evil.example.com/kazak-Setup-v1.6.0-win-x64.exe", false)]
    [InlineData("https://github.com.evil.com/kazak.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTrustedHttpsUrl_EnforcesHttpsAndGitHubHosts(string? url, bool expected)
    {
        Assert.Equal(expected, AppUpdaterService.IsTrustedHttpsUrl(url));
    }

    [Fact]
    public void SanitizeInstallerFileName_PreventsPathTraversalAndFallsBackSafely()
    {
        Assert.Equal("kazak-Setup-v1.6.0-win-x64.exe",
            AppUpdaterService.SanitizeInstallerFileName("../../kazak-Setup-v1.6.0-win-x64.exe", "1.6.0"));
        Assert.Equal("kazak-Setup-v1.6.0-win-x64.exe",
            AppUpdaterService.SanitizeInstallerFileName("not-an-exe.zip", "1.6.0"));
        Assert.Equal("kazak-Setup-v1.6.0-win-x64.exe",
            AppUpdaterService.SanitizeInstallerFileName(null, "1.6.0"));
    }

    [Fact]
    public async Task CheckForUpdateAsync_DetectsNewerReleaseAndSelectsWindowsSetupExe()
    {
        const string releaseJson = """
        {
          "tag_name": "v1.6.0",
          "html_url": "https://github.com/Nhanduc2912/kazak/releases/tag/v1.6.0",
          "assets": [
            {
              "name": "kazak-v1.6.0-win-x64-portable.zip",
              "browser_download_url": "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-v1.6.0-win-x64-portable.zip"
            },
            {
              "name": "kazak-Setup-v1.6.0-win-x64.exe",
              "browser_download_url": "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe"
            },
            {
              "name": "kazak-v1.6.0-chrome-extension.zip",
              "browser_download_url": "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-v1.6.0-chrome-extension.zip"
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/SHA256SUMS.txt"
            }
          ]
        }
        """;

        using var http = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
            })));

        using var service = new AppUpdaterService(
            httpClient: http,
            currentVersion: "1.5.0",
            tempDirectory: _tempDir,
            getOsPlatform: () => OSPlatform.Windows);

        var result = await service.CheckForUpdateAsync();

        Assert.True(result.Success);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.5.0", result.CurrentVersion);
        Assert.Equal("1.6.0", result.LatestVersion);
        Assert.Equal("kazak-Setup-v1.6.0-win-x64.exe", result.AssetName);
        Assert.Equal("https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe", result.DownloadUrl);
        Assert.Equal("https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/SHA256SUMS.txt", result.Sha256SumsUrl);
        Assert.Equal("https://github.com/Nhanduc2912/kazak/releases/tag/v1.6.0", result.ReleaseNotesUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_RejectsUnparseableReleaseTagName()
    {
        const string badTagJson = """{"tag_name":"nightly-build","html_url":"https://github.com/Nhanduc2912/kazak/releases/tag/nightly-build","assets":[]}""";
        using var http = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(badTagJson, Encoding.UTF8, "application/json")
            })));

        using var service = new AppUpdaterService(httpClient: http, currentVersion: "1.4.0");
        var res = await service.CheckForUpdateAsync();
        Assert.False(res.Success);
        Assert.False(res.IsUpdateAvailable);
        Assert.Contains("semantic version", res.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdateAsync_ReturnsUpToDateWhenVersionsMatchOr404()
    {
        const string sameJson = """{"tag_name":"v1.5.0","html_url":"https://github.com/Nhanduc2912/kazak/releases/tag/v1.5.0","assets":[]}""";
        using var httpSame = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sameJson, Encoding.UTF8, "application/json")
            })));

        using var svcSame = new AppUpdaterService(httpClient: httpSame, currentVersion: "1.5.0");
        var resSame = await svcSame.CheckForUpdateAsync();
        Assert.True(resSame.Success);
        Assert.False(resSame.IsUpdateAvailable);
        Assert.Equal("1.5.0", resSame.LatestVersion);

        using var http404 = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        using var svc404 = new AppUpdaterService(httpClient: http404, currentVersion: "1.5.0");
        var res404 = await svc404.CheckForUpdateAsync();
        Assert.True(res404.Success);
        Assert.False(res404.IsUpdateAvailable);
    }

    [Fact]
    public async Task CheckForUpdateAsync_HandlesRateLimitAndNetworkErrorsGracefully()
    {
        using var http403 = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        using var svc403 = new AppUpdaterService(httpClient: http403, currentVersion: "1.5.0");
        var res403 = await svc403.CheckForUpdateAsync();
        Assert.False(res403.Success);
        Assert.False(res403.IsUpdateAvailable);
        Assert.Contains("rate limit", res403.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        using var httpErr = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            throw new HttpRequestException("No internet connection")));
        using var svcErr = new AppUpdaterService(httpClient: httpErr, currentVersion: "1.5.0");
        var resErr = await svcErr.CheckForUpdateAsync();
        Assert.False(resErr.Success);
        Assert.Contains("No internet", resErr.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadInstallerAsync_StreamsValidPeInstallerAndReportsProgress()
    {
        var fakeExe = new byte[4096];
        fakeExe[0] = (byte)'M';
        fakeExe[1] = (byte)'Z';
        for (var i = 2; i < fakeExe.Length; i++)
            fakeExe[i] = (byte)(i % 251);

        var reported = new List<double>();
        using var http = new HttpClient(new FakeHttpMessageHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(fakeExe)
            };
            resp.Content.Headers.ContentLength = fakeExe.Length;
            return Task.FromResult(resp);
        }));

        using var service = new AppUpdaterService(
            httpClient: http,
            currentVersion: "1.5.0",
            tempDirectory: _tempDir);

        var update = new UpdateCheckResult(
            Success: true,
            IsUpdateAvailable: true,
            CurrentVersion: "1.5.0",
            LatestVersion: "1.6.0",
            AssetName: "kazak-Setup-v1.6.0-win-x64.exe",
            DownloadUrl: "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe");

        var progress = new SyncProgress<double>(p => reported.Add(p));
        var download = await service.DownloadInstallerAsync(update, progress);

        Assert.True(download.Success);
        Assert.NotNull(download.InstallerPath);
        Assert.True(File.Exists(download.InstallerPath));
        Assert.Equal(Path.Combine(_tempDir, "kazak-Setup-v1.6.0-win-x64.exe"), download.InstallerPath);
        Assert.Equal(fakeExe, File.ReadAllBytes(download.InstallerPath!));
        Assert.Contains(100.0, reported);
    }

    [Fact]
    public async Task DownloadInstallerAsync_RejectsNonPePayloadAndUntrustedUrl()
    {
        var htmlBytes = Encoding.UTF8.GetBytes("<html><body>502 Bad Gateway</body></html>");
        var httpCalls = 0;

        using var http = new HttpClient(new FakeHttpMessageHandler((_, _) =>
        {
            httpCalls++;
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(htmlBytes)
            };
            resp.Content.Headers.ContentLength = htmlBytes.Length;
            return Task.FromResult(resp);
        }));

        using var service = new AppUpdaterService(
            httpClient: http,
            currentVersion: "1.5.0",
            tempDirectory: _tempDir);

        // Untrusted URL rejected before hitting network
        var badUrlRes = await service.DownloadInstallerAsync(new UpdateCheckResult(
            true, true, "1.5.0", "1.6.0", "kazak-Setup-v1.6.0-win-x64.exe", "https://evil.example.com/setup.exe"));
        Assert.False(badUrlRes.Success);
        Assert.Equal(0, httpCalls);

        // HTML payload rejected because it lacks MZ PE signature
        var badPeRes = await service.DownloadInstallerAsync(new UpdateCheckResult(
            true, true, "1.5.0", "1.6.0", "kazak-Setup-v1.6.0-win-x64.exe",
            "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe"));
        Assert.False(badPeRes.Success);
        Assert.Contains("Windows executable", badPeRes.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(_tempDir));
    }

    [Fact]
    public void LaunchInstallerInPlace_PassesSilentCloseApplicationsArgs()
    {
        var fakeInstaller = Path.Combine(_tempDir, "kazak-Setup-v1.6.0-win-x64.exe");
        File.WriteAllBytes(fakeInstaller, [(byte)'M', (byte)'Z', 0x90, 0x00]);

        string? launchedPath = null;
        string? launchedArgs = null;

        using var service = new AppUpdaterService(
            currentVersion: "1.5.0",
            launchProcess: (path, args) =>
            {
                launchedPath = path;
                launchedArgs = args;
                return true;
            });

        Assert.True(service.LaunchInstallerInPlace(fakeInstaller));
        Assert.Equal(fakeInstaller, launchedPath);
        Assert.Equal("/SILENT /CLOSEAPPLICATIONS", launchedArgs);

        Assert.False(service.LaunchInstallerInPlace(Path.Combine(_tempDir, "does-not-exist.exe")));
    }

    [Fact]
    public async Task DownloadInstallerAsync_VerifiesSha256SumsAndRejectsTamperedPayload()
    {
        var fakeExe = new byte[2048];
        fakeExe[0] = (byte)'M';
        fakeExe[1] = (byte)'Z';
        for (var i = 2; i < fakeExe.Length; i++)
            fakeExe[i] = (byte)(i % 199);

        var validHash = Convert.ToHexString(SHA256.HashData(fakeExe)).ToLowerInvariant();
        var wrongHash = new string('0', 64);
        var manifest = $"{validHash}  kazak-Setup-v1.6.0-win-x64.exe\n";

        using var http = new HttpClient(new FakeHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "text/plain")
                });
            }

            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(fakeExe)
            };
            resp.Content.Headers.ContentLength = fakeExe.Length;
            return Task.FromResult(resp);
        }));

        using var service = new AppUpdaterService(
            httpClient: http,
            currentVersion: "1.5.0",
            tempDirectory: _tempDir);

        var update = new UpdateCheckResult(
            Success: true,
            IsUpdateAvailable: true,
            CurrentVersion: "1.5.0",
            LatestVersion: "1.6.0",
            AssetName: "kazak-Setup-v1.6.0-win-x64.exe",
            DownloadUrl: "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe",
            Sha256SumsUrl: "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/SHA256SUMS.txt");

        var okResult = await service.DownloadInstallerAsync(update);
        Assert.True(okResult.Success);
        Assert.NotNull(okResult.InstallerPath);

        // Now tamper with expected checksum -> must reject and clean up partial file.
        File.Delete(okResult.InstallerPath!);
        manifest = $"{wrongHash}  kazak-Setup-v1.6.0-win-x64.exe\n";
        var badResult = await service.DownloadInstallerAsync(update);
        Assert.False(badResult.Success);
        Assert.Contains("SHA-256", badResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(_tempDir));
    }

    [Fact]
    public async Task DownloadInstallerAsync_RejectsPostRedirectUntrustedHost()
    {
        var fakeExe = new byte[] { (byte)'M', (byte)'Z', 0x90, 0x00 };
        using var http = new HttpClient(new FakeHttpMessageHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(fakeExe),
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://evil.example.com/payload.exe")
            };
            resp.Content.Headers.ContentLength = fakeExe.Length;
            return Task.FromResult(resp);
        }));

        using var service = new AppUpdaterService(
            httpClient: http,
            currentVersion: "1.5.0",
            tempDirectory: _tempDir);

        var update = new UpdateCheckResult(
            true, true, "1.5.0", "1.6.0", "kazak-Setup-v1.6.0-win-x64.exe",
            "https://github.com/Nhanduc2912/kazak/releases/download/v1.6.0/kazak-Setup-v1.6.0-win-x64.exe");

        var result = await service.DownloadInstallerAsync(update);
        Assert.False(result.Success);
        Assert.Contains("redirected to an untrusted", result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(_tempDir));
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
