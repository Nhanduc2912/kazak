using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public sealed class StockfishProvisionerServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public StockfishProvisionerServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "kazak-sf-prov-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public void ResolveUserDataDirectory_HonorsKazakDataDirEnvOverride()
    {
        var customDir = Path.Combine(_tempRoot, "custom-data");
        var resolved = StockfishProvisionerService.ResolveUserDataDirectory(
            key => key == "KAZAK_DATA_DIR" ? customDir : null);

        Assert.Equal(Path.GetFullPath(customDir), resolved);
    }

    [Fact]
    public void GetCandidateDownloadUrls_SelectsAvx2AndNonAvx2FallbackForX64()
    {
        var winAvx2 = StockfishProvisionerService.GetCandidateDownloadUrls(OSPlatform.Windows, Architecture.X64, avx2Supported: true);
        Assert.Equal(2, winAvx2.Count);
        Assert.EndsWith("stockfish-windows-x86-64-avx2.zip", winAvx2[0]);
        Assert.EndsWith("stockfish-windows-x86-64.zip", winAvx2[1]);

        var winNoAvx2 = StockfishProvisionerService.GetCandidateDownloadUrls(OSPlatform.Windows, Architecture.X64, avx2Supported: false);
        Assert.Single(winNoAvx2);
        Assert.EndsWith("stockfish-windows-x86-64.zip", winNoAvx2[0]);

        var linuxAvx2 = StockfishProvisionerService.GetCandidateDownloadUrls(OSPlatform.Linux, Architecture.X64, avx2Supported: true);
        Assert.Equal(2, linuxAvx2.Count);
        Assert.EndsWith("stockfish-ubuntu-x86-64-avx2.tar", linuxAvx2[0]);
        Assert.EndsWith("stockfish-ubuntu-x86-64.tar", linuxAvx2[1]);

        var macArm = StockfishProvisionerService.GetCandidateDownloadUrls(OSPlatform.OSX, Architecture.Arm64, avx2Supported: false);
        Assert.Single(macArm);
        Assert.EndsWith("stockfish-macos-m1-apple-silicon.tar", macArm[0]);

        var linuxArm = StockfishProvisionerService.GetCandidateDownloadUrls(OSPlatform.Linux, Architecture.Arm64, avx2Supported: false);
        Assert.Empty(linuxArm);
    }

    [Fact]
    public async Task EnsureProvisionedAsync_UsesExistingValidBinaryWithoutDownloading()
    {
        var userDataDir = Path.Combine(_tempRoot, "user-data");
        var appRoot = Path.Combine(_tempRoot, "app");
        var engineDir = Path.Combine(userDataDir, "Engine");
        Directory.CreateDirectory(engineDir);
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "stockfish.exe" : "stockfish";
        var existingBin = Path.Combine(engineDir, exeName);
        File.WriteAllText(existingBin, "fake-binary");

        var httpCalls = 0;
        using var http = new HttpClient(new FakeHttpMessageHandler((_, _) =>
        {
            httpCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }));

        using var service = new StockfishProvisionerService(
            httpClient: http,
            getEnvironmentVariable: key => key == "KAZAK_DATA_DIR" ? userDataDir : null,
            uciVerifier: (path, _) => Task.FromResult(string.Equals(path, existingBin, StringComparison.Ordinal)),
            retryBaseDelay: TimeSpan.Zero);

        var result = await service.EnsureProvisionedAsync(appRoot);

        Assert.True(result.Success);
        Assert.False(result.WasDownloaded);
        Assert.Equal(existingBin, result.EnginePath);
        Assert.Equal(0, httpCalls);
    }

    [Fact]
    public async Task EnsureProvisionedAsync_FallsBackToNonAvx2WhenAvx2FailsUciSmokeTest()
    {
        var userDataDir = Path.Combine(_tempRoot, "user-data-fallback");
        var appRoot = Path.Combine(_tempRoot, "app-empty");
        Directory.CreateDirectory(appRoot);

        var avx2ZipBytes = CreateZipWithFile("stockfish/stockfish-windows-x86-64-avx2.exe", "AVX2_PAYLOAD");
        var baseZipBytes = CreateZipWithFile("stockfish/stockfish-windows-x86-64.exe", "BASE_PAYLOAD");
        var requestedUrls = new List<string>();
        var stages = new List<string>();

        using var http = new HttpClient(new FakeHttpMessageHandler((req, _) =>
        {
            var url = req.RequestUri!.AbsoluteUri;
            requestedUrls.Add(url);
            var payload = url.Contains("avx2", StringComparison.OrdinalIgnoreCase) ? avx2ZipBytes : baseZipBytes;
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload)
            };
            resp.Content.Headers.ContentLength = payload.Length;
            return Task.FromResult(resp);
        }));

        using var service = new StockfishProvisionerService(
            httpClient: http,
            getEnvironmentVariable: key => key == "KAZAK_DATA_DIR" ? userDataDir : null,
            uciVerifier: (path, _) =>
            {
                // Reject AVX2 binary, accept base non-AVX2 binary.
                var content = File.ReadAllText(path);
                return Task.FromResult(content == "BASE_PAYLOAD");
            },
            getOsPlatform: () => OSPlatform.Windows,
            getArchitecture: () => Architecture.X64,
            isAvx2Supported: () => true,
            retryBaseDelay: TimeSpan.Zero);

        var progress = new SyncProgress<StockfishProvisionProgress>(p => stages.Add(p.Stage));
        var result = await service.EnsureProvisionedAsync(appRoot, progress);

        Assert.True(result.Success);
        Assert.True(result.WasDownloaded);
        Assert.Equal(Path.Combine(userDataDir, "Engine", "stockfish.exe"), result.EnginePath);
        Assert.Equal("BASE_PAYLOAD", File.ReadAllText(result.EnginePath!));
        Assert.Equal(2, requestedUrls.Count);
        Assert.EndsWith("stockfish-windows-x86-64-avx2.zip", requestedUrls[0]);
        Assert.EndsWith("stockfish-windows-x86-64.zip", requestedUrls[1]);
        Assert.Contains("fallback", stages);
        Assert.Contains("ready", stages);
    }

    [Fact]
    public async Task EnsureProvisionedAsync_ReturnsFailureWhenAllDownloadsFail()
    {
        var userDataDir = Path.Combine(_tempRoot, "user-data-fail");
        var appRoot = Path.Combine(_tempRoot, "app-fail");
        Directory.CreateDirectory(appRoot);

        using var http = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));

        using var service = new StockfishProvisionerService(
            httpClient: http,
            getEnvironmentVariable: key => key == "KAZAK_DATA_DIR" ? userDataDir : null,
            uciVerifier: (_, _) => Task.FromResult(false),
            getOsPlatform: () => OSPlatform.Windows,
            getArchitecture: () => Architecture.X64,
            isAvx2Supported: () => false,
            retryBaseDelay: TimeSpan.Zero);

        var result = await service.EnsureProvisionedAsync(appRoot);

        Assert.False(result.Success);
        Assert.Null(result.EnginePath);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    private static byte[] CreateZipWithFile(string entryPath, string content)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry(entryPath);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return ms.ToArray();
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
