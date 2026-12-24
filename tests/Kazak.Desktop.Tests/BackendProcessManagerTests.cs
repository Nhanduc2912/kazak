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

    [Fact]
    public void BuildStartInfo_PrefersPackagedWindowsBackendBinaryOverDotnetRun()
    {
        var backendDir = Path.Combine(_tempRoot, "backend");
        Directory.CreateDirectory(backendDir);
        var packagedExe = Path.Combine(backendDir, "BrainBackend.exe");
        File.WriteAllText(packagedExe, "stub");
        File.WriteAllText(Path.Combine(_tempRoot, ".env"), "Stockfish__Depth=16\n");

        // On Linux/macOS, _tempRoot uses '/', while BuildStartInfo(..., isWindowsOverride: true)
        // normalizes Windows paths to '\'. Normalize expected paths so this test passes on all OSes.
        var expectedExe = packagedExe.Replace('/', '\\');
        var expectedDir = backendDir.Replace('/', '\\');

        var options = new AppStartupOptions
        {
            RepoRoot = _tempRoot,
            BackendUrl = "http://127.0.0.1:5121"
        };

        var psi = BackendProcessManager.BuildStartInfo(
            options,
            isWindowsOverride: true,
            fileExists: path => string.Equals(path, expectedExe, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(expectedExe, psi.FileName);
        Assert.Equal(expectedDir, psi.WorkingDirectory);
        Assert.Equal(["--urls", "http://127.0.0.1:5121"], psi.ArgumentList);
        Assert.Equal("16", psi.Environment["Stockfish__Depth"]);
        Assert.Equal("http://127.0.0.1:5121", psi.Environment["ASPNETCORE_URLS"]);
    }

    [Fact]
    public void BuildStartInfo_PrefersPackagedPosixBackendBinaryAndAdjacentFallback()
    {
        var existingSubdir = new HashSet<string>(StringComparer.Ordinal)
        {
            "/opt/kazak/backend/BrainBackend"
        };
        var subdirPsi = BackendProcessManager.BuildStartInfo(
            new AppStartupOptions { RepoRoot = "/opt/kazak", BackendUrl = "http://127.0.0.1:5122" },
            isWindowsOverride: false,
            fileExists: existingSubdir.Contains);

        Assert.Equal("/opt/kazak/backend/BrainBackend", subdirPsi.FileName);
        Assert.Equal("/opt/kazak/backend", subdirPsi.WorkingDirectory);
        Assert.Equal(["--urls", "http://127.0.0.1:5122"], subdirPsi.ArgumentList);

        var existingAdjacent = new HashSet<string>(StringComparer.Ordinal)
        {
            "/opt/kazak/BrainBackend"
        };
        var adjacentPsi = BackendProcessManager.BuildStartInfo(
            new AppStartupOptions { RepoRoot = "/opt/kazak", BackendUrl = "http://127.0.0.1:5123" },
            isWindowsOverride: false,
            fileExists: existingAdjacent.Contains);

        Assert.Equal("/opt/kazak/BrainBackend", adjacentPsi.FileName);
        Assert.Equal("/opt/kazak", adjacentPsi.WorkingDirectory);
        Assert.Equal(["--urls", "http://127.0.0.1:5123"], adjacentPsi.ArgumentList);
    }

    [Fact]
    public void BuildStartInfo_PosixDevRepoFallbackUsesLocalDotnetAndPosixPaths()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            "/home/dev/kazak/.dotnet/dotnet",
            "/home/dev/kazak/brain-backend/bin/Release/net9.0/BrainBackend.dll"
        };

        var psi = BackendProcessManager.BuildStartInfo(
            new AppStartupOptions { RepoRoot = "/home/dev/kazak", BackendUrl = "http://127.0.0.1:5124" },
            isWindowsOverride: false,
            fileExists: existing.Contains);

        Assert.Equal("/home/dev/kazak/.dotnet/dotnet", psi.FileName);
        Assert.Equal("/home/dev/kazak", psi.WorkingDirectory);
        Assert.Contains("--no-build", psi.ArgumentList);
        Assert.Contains("brain-backend/brain-backend.csproj", psi.ArgumentList);
        Assert.Equal("/home/dev/kazak/.dotnet", psi.Environment["DOTNET_ROOT"]);
        Assert.StartsWith("/home/dev/kazak/.dotnet:", psi.Environment["PATH"]);
    }

    [Fact]
    public void BuildStartInfo_PackagedModeSetsWritableUserDataDirAndProvisionedStockfishPath()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Users\Alice\AppData\Local\Programs\kazak\backend\BrainBackend.exe",
            @"C:\Users\Alice\AppData\Local\kazak\Engine\stockfish.exe"
        };

        var psi = BackendProcessManager.BuildStartInfo(
            new AppStartupOptions
            {
                RepoRoot = @"C:\Users\Alice\AppData\Local\Programs\kazak",
                BackendUrl = "http://127.0.0.1:5125"
            },
            isWindowsOverride: true,
            fileExists: existing.Contains,
            userDataDirOverride: @"C:\Users\Alice\AppData\Local\kazak");

        Assert.Equal(@"C:\Users\Alice\AppData\Local\kazak", psi.Environment["KAZAK_DATA_DIR"]);
        Assert.Equal(@"C:\Users\Alice\AppData\Local\kazak\settings.json", psi.Environment["KAZAK_SETTINGS_PATH"]);
        Assert.Equal(@"C:\Users\Alice\AppData\Local\kazak\Engine\stockfish.exe", psi.Environment["Stockfish__EnginePath"]);
    }

    [Fact]
    public void ResolvePidDirectory_UsesUserDataDirWhenPackagedAndRepoRootInDevMode()
    {
        var userData = Path.Combine(_tempRoot, "user-data");
        Assert.Equal(userData, BackendProcessManager.ResolvePidDirectory(_tempRoot, isPackaged: true, userDataDirOverride: userData));
        Assert.Equal(_tempRoot, BackendProcessManager.ResolvePidDirectory(_tempRoot, isPackaged: false, userDataDirOverride: userData));
    }
}
