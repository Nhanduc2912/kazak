using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public sealed class RepoLocatorTests : IDisposable
{
    private readonly string _tempRoot;

    public RepoLocatorTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "kazak-desktop-tests-" + Guid.NewGuid().ToString("N"));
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
    public void FindSolutionDirectory_WalksUpToKazakSln()
    {
        File.WriteAllText(Path.Combine(_tempRoot, "kazak.sln"), "Microsoft Visual Studio Solution File");
        var nested = Path.Combine(_tempRoot, "desktop-app", "Kazak.Desktop", "bin", "Release", "net9.0");
        Directory.CreateDirectory(nested);

        var found = RepoLocator.FindSolutionDirectory(nested);
        Assert.Equal(_tempRoot, found);
    }

    [Fact]
    public void ParseStartupOptions_UsesDotEnvWhenCliAndProcessEnvUnset()
    {
        File.WriteAllText(Path.Combine(_tempRoot, "kazak.sln"), "");
        File.WriteAllText(Path.Combine(_tempRoot, ".env"), "# comment\nASPNETCORE_URLS=http://localhost:5102\n");
        var nested = Path.Combine(_tempRoot, "sub");
        Directory.CreateDirectory(nested);

        var options = RepoLocator.ParseStartupOptions(
            [],
            startDirectory: nested,
            getEnvironmentVariable: _ => null);

        Assert.Equal(_tempRoot, options.RepoRoot);
        Assert.Equal("http://localhost:5102", options.BackendUrl);
        Assert.False(options.ExplicitBackendUrl);
    }

    [Fact]
    public void ParseStartupOptions_CliOverridesProcessEnvAndDotEnv()
    {
        File.WriteAllText(Path.Combine(_tempRoot, "kazak.sln"), "");
        File.WriteAllText(Path.Combine(_tempRoot, ".env"), "ASPNETCORE_URLS=http://localhost:5100\n");

        var options = RepoLocator.ParseStartupOptions(
            ["--repo-root", _tempRoot, "--backend-url", "http://127.0.0.1:5102/"],
            getEnvironmentVariable: key => key == "ASPNETCORE_URLS" ? "http://localhost:5101" : null);

        Assert.Equal(_tempRoot, options.RepoRoot);
        Assert.Equal("http://127.0.0.1:5102", options.BackendUrl);
        Assert.True(options.ExplicitBackendUrl);
    }

    [Fact]
    public void ParseStartupOptions_DefaultsToPort5000WhenNoConfigPresent()
    {
        File.WriteAllText(Path.Combine(_tempRoot, "kazak.sln"), "");

        var options = RepoLocator.ParseStartupOptions(
            ["--repo-root=" + _tempRoot, "--no-autostart"],
            getEnvironmentVariable: _ => null);

        Assert.Equal(RepoLocator.DefaultBackendUrl, options.BackendUrl);
        Assert.False(options.AutoStartBackend);
    }

    [Theory]
    [InlineData("http://localhost:5102/", "http://localhost:5102")]
    [InlineData("http://0.0.0.0:5102;https://0.0.0.0:5103", "http://localhost:5102")]
    [InlineData("http://*:5102", "http://localhost:5102")]
    [InlineData("http://+:5102", "http://localhost:5102")]
    [InlineData("https://localhost:5102", "https://localhost:5102")]
    [InlineData("", "http://localhost:5000")]
    public void NormalizeBackendUrl_HandlesEdgeCases(string raw, string expected)
    {
        Assert.Equal(expected, RepoLocator.NormalizeBackendUrl(raw));
    }

    [Fact]
    public void DotEnvParser_HandlesBomCommentsAndQuotes()
    {
        var parsed = DotEnvParser.ParseLines(
        [
            "\uFEFF# header",
            "  ",
            "ASPNETCORE_URLS=\"http://localhost:5102\"",
            "Stockfish__Depth=14",
            "QUOTED='hello=world'",
            "NO_EQUALS_LINE"
        ]);

        Assert.Equal("http://localhost:5102", parsed["ASPNETCORE_URLS"]);
        Assert.Equal("14", parsed["Stockfish__Depth"]);
        Assert.Equal("hello=world", parsed["QUOTED"]);
        Assert.False(parsed.ContainsKey("NO_EQUALS_LINE"));
    }

    [Fact]
    public void ResolveRepoRoot_DetectsPackagedWindowsLayoutWithoutKazakSln()
    {
        var backendDir = Path.Combine(_tempRoot, "backend");
        Directory.CreateDirectory(backendDir);
        File.WriteAllText(Path.Combine(backendDir, "BrainBackend.exe"), "stub");

        var resolved = RepoLocator.ResolveRepoRoot(explicitRepoRoot: null, startDirectory: _tempRoot);
        Assert.Equal(_tempRoot, resolved);
        Assert.True(RepoLocator.IsPackagedRootDirectory(_tempRoot));
    }

    [Fact]
    public void ResolveRepoRoot_DetectsPackagedUnixNestedDesktopLayoutWithoutKazakSln()
    {
        var backendDir = Path.Combine(_tempRoot, "backend");
        var desktopDir = Path.Combine(_tempRoot, "desktop");
        Directory.CreateDirectory(backendDir);
        Directory.CreateDirectory(desktopDir);
        File.WriteAllText(Path.Combine(backendDir, "BrainBackend"), "stub");

        var resolved = RepoLocator.ResolveRepoRoot(explicitRepoRoot: null, startDirectory: desktopDir);
        Assert.Equal(_tempRoot, resolved);
        Assert.Equal(_tempRoot, RepoLocator.FindPackagedRootDirectory(desktopDir));
    }

    [Fact]
    public void ResolveRepoRoot_DetectsAdjacentPackagedBinaryAndPrefersPackagedOverParentSln()
    {
        File.WriteAllText(Path.Combine(_tempRoot, "kazak.sln"), "");
        var extracted = Path.Combine(_tempRoot, "dist", "kazak-v1.3.0");
        Directory.CreateDirectory(extracted);
        File.WriteAllText(Path.Combine(extracted, "BrainBackend.exe"), "stub");

        var resolved = RepoLocator.ResolveRepoRoot(explicitRepoRoot: null, startDirectory: extracted);
        Assert.Equal(extracted, resolved);
    }
}
