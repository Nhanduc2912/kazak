using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public sealed class BackendProcessManagerTests : IDisposable
{
    private readonly string _tempRoot;

    public BackendProcessManagerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "kazak-pm-tests-" + Guid.NewGuid().ToString("N"));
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
    public void BuildStartInfo_HonorsDotNetBootstrapDotEnvAndNoBuild()
    {
        var dotnetDir = Path.Combine(_tempRoot, ".dotnet");
        Directory.CreateDirectory(dotnetDir);
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet";
        var localDotnet = Path.Combine(dotnetDir, exeName);
        File.WriteAllText(localDotnet, "stub");

        var releaseDir = Path.Combine(_tempRoot, "brain-backend", "bin", "Release", "net9.0");
        Directory.CreateDirectory(releaseDir);
        File.WriteAllText(Path.Combine(releaseDir, "BrainBackend.dll"), "stub");

        File.WriteAllText(Path.Combine(_tempRoot, ".env"), "Stockfish__Depth=15\nASPNETCORE_URLS=http://localhost:5000\n");

        var options = new AppStartupOptions
        {
            RepoRoot = _tempRoot,
            BackendUrl = "http://localhost:5102",
            ExplicitBackendUrl = true
        };

        var psi = BackendProcessManager.BuildStartInfo(options);

        Assert.Equal(localDotnet, psi.FileName);
        Assert.Equal(_tempRoot, psi.WorkingDirectory);
        Assert.Contains("--no-build", psi.ArgumentList);
        Assert.Contains("--no-launch-profile", psi.ArgumentList);
        Assert.Contains("Release", psi.ArgumentList);
        Assert.Contains("--urls", psi.ArgumentList);
        Assert.Contains("http://localhost:5102", psi.ArgumentList);
        Assert.Equal("15", psi.Environment["Stockfish__Depth"]);
        Assert.Equal("http://localhost:5102", psi.Environment["ASPNETCORE_URLS"]);
        Assert.Equal(dotnetDir, psi.Environment["DOTNET_ROOT"]);
        Assert.StartsWith(dotnetDir, psi.Environment["PATH"]);
    }

    [Fact]
    public void BuildStartInfo_OmitsNoBuildWhenReleaseDllMissing()
    {
        var options = new AppStartupOptions
        {
            RepoRoot = _tempRoot,
            BackendUrl = "http://localhost:5102"
        };

        var psi = BackendProcessManager.BuildStartInfo(options);
        Assert.DoesNotContain("--no-build", psi.ArgumentList);
    }

    [Fact]
    public void PidFileHelper_WritesAsciiAndOnlyDeletesOwnedPid()
    {
        BackendProcessManager.WritePidFile(_tempRoot, 42424);
        var pidPath = Path.Combine(_tempRoot, ".backend.pid");

        Assert.True(File.Exists(pidPath));
        Assert.Equal("42424", File.ReadAllText(pidPath, Encoding.ASCII));

        // Different PID should NOT delete the file.
        BackendProcessManager.CleanupPidFileIfOwned(_tempRoot, 99999);
        Assert.True(File.Exists(pidPath));

        // Matching PID deletes the file.
        BackendProcessManager.CleanupPidFileIfOwned(_tempRoot, 42424);
        Assert.False(File.Exists(pidPath));
    }

    [Fact]
    public async Task StartOrAttachAsync_AttachesWhenBackendAlreadyReachableWithoutWritingPid()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"stockfishAlive":true}""", Encoding.UTF8, "application/json")
            }));

        using var api = new KazakApiClient("http://localhost:5102", handler);
        var options = new AppStartupOptions
        {
            RepoRoot = _tempRoot,
            BackendUrl = "http://localhost:5102"
        };
        using var pm = new BackendProcessManager(options, api);

        var state = await pm.StartOrAttachAsync();

        Assert.Equal(BackendProcessState.AttachedExternal, state);
        Assert.Null(pm.OwnedPid);
        Assert.False(pm.CanStart);
        Assert.False(pm.CanStop);
        Assert.False(File.Exists(Path.Combine(_tempRoot, ".backend.pid")));

        // Stopping an attached external backend is a safe no-op.
        await pm.StopOwnedAsync();
        Assert.Equal(BackendProcessState.AttachedExternal, pm.State);
    }
}
