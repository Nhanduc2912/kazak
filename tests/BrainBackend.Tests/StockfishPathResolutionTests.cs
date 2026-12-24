using BrainBackend.Services;

namespace BrainBackend.Tests;

public class StockfishPathResolutionTests
{
    [Fact]
    public void ResolveEnginePath_RootedConfigOverride_ReturnsConfiguredPath()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\engines\custom-sf.exe",
            @"F:\app\Engine\stockfish.exe"
        };

        var resolved = StockfishService.ResolveEnginePath(
            configuredPath: @"C:\engines\custom-sf.exe",
            baseDirectory: @"F:\app",
            currentDirectory: @"F:\kazak",
            isWindows: true,
            fileExists: existing.Contains,
            pathEnv: null);

        Assert.Equal(@"C:\engines\custom-sf.exe", resolved);
    }

    [Fact]
    public void ResolveEnginePath_RelativeConfigOverrideFromRepoRoot_ResolvesBrainBackendEngine()
    {
        var expected = @"F:\kazak\brain-backend\Engine\stockfish.exe";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { expected };

        var resolvedFromEngineRel = StockfishService.ResolveEnginePath(
            configuredPath: "Engine/stockfish.exe",
            baseDirectory: @"F:\kazak\brain-backend\bin\Release\net9.0",
            currentDirectory: @"F:\kazak",
            isWindows: true,
            fileExists: existing.Contains,
            pathEnv: null);

        Assert.Equal(expected, resolvedFromEngineRel);

        var resolvedFromBrainBackendRel = StockfishService.ResolveEnginePath(
            configuredPath: "brain-backend/Engine/stockfish.exe",
            baseDirectory: @"F:\kazak\brain-backend\bin\Release\net9.0",
            currentDirectory: @"F:\kazak",
            isWindows: true,
            fileExists: existing.Contains,
            pathEnv: null);

        Assert.Equal(expected, resolvedFromBrainBackendRel);
    }

    [Fact]
    public void ResolveEnginePath_WindowsDefaultPreference_SelectsExeOverExtensionless()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"F:\app\Engine\stockfish",
            @"F:\app\stockfish.exe",
            @"F:\app\Engine\stockfish.exe",
            @"C:\tools\stockfish.exe"
        };

        var resolved = StockfishService.ResolveEnginePath(
            configuredPath: "",
            baseDirectory: @"F:\app",
            currentDirectory: @"F:\kazak",
            isWindows: true,
            fileExists: existing.Contains,
            pathEnv: @"C:\tools");

        Assert.Equal(@"F:\app\Engine\stockfish.exe", resolved);
    }

    [Fact]
    public void ResolveEnginePath_LinuxPreference_SelectsExtensionlessAndAdjustsExeConfig()
    {
        var unixOnlyExisting = new HashSet<string>(StringComparer.Ordinal)
        {
            "/app/Engine/stockfish",
            "/usr/bin/stockfish"
        };

        // Even if Windows default "Engine/stockfish.exe" is configured, Linux falls back to "Engine/stockfish"
        var resolvedFromWinConfig = StockfishService.ResolveEnginePath(
            configuredPath: "Engine/stockfish.exe",
            baseDirectory: "/app",
            currentDirectory: "/repo",
            isWindows: false,
            fileExists: unixOnlyExisting.Contains,
            pathEnv: null);

        Assert.Equal("/app/Engine/stockfish", resolvedFromWinConfig);

        // Without config override, Linux preference selects extensionless Engine/stockfish and ignores .exe
        var bothExisting = new HashSet<string>(StringComparer.Ordinal)
        {
            "/app/Engine/stockfish.exe",
            "/app/Engine/stockfish",
            "/usr/bin/stockfish"
        };

        var resolvedDefault = StockfishService.ResolveEnginePath(
            configuredPath: null,
            baseDirectory: "/app",
            currentDirectory: "/repo",
            isWindows: false,
            fileExists: bothExisting.Contains,
            pathEnv: "/usr/local/bin:/usr/bin");

        Assert.Equal("/app/Engine/stockfish", resolvedDefault);
    }

    [Fact]
    public void ResolveEnginePath_LinuxSystemFallback_ResolvesUsrBinStockfish()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            "/usr/bin/stockfish"
        };

        var resolved = StockfishService.ResolveEnginePath(
            configuredPath: null,
            baseDirectory: "/app",
            currentDirectory: "/repo",
            isWindows: false,
            fileExists: existing.Contains,
            pathEnv: null);

        Assert.Equal("/usr/bin/stockfish", resolved);
    }

    [Fact]
    public void ResolveEnginePath_PathEnvResolution_WorksOnWindowsAndUnix()
    {
        var winExisting = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"D:\ChessTools\stockfish.exe"
        };

        var winResolved = StockfishService.ResolveEnginePath(
            configuredPath: "",
            baseDirectory: @"F:\app",
            currentDirectory: @"F:\kazak",
            isWindows: true,
            fileExists: winExisting.Contains,
            pathEnv: @"C:\Windows\System32;""D:\ChessTools""");

        Assert.Equal(@"D:\ChessTools\stockfish.exe", winResolved);

        var unixExisting = new HashSet<string>(StringComparer.Ordinal)
        {
            "/custom/bin/stockfish"
        };

        var unixResolved = StockfishService.ResolveEnginePath(
            configuredPath: "",
            baseDirectory: "/app",
            currentDirectory: "/repo",
            isWindows: false,
            fileExists: unixExisting.Contains,
            pathEnv: "/bin:/custom/bin");

        Assert.Equal("/custom/bin/stockfish", unixResolved);
    }

    [Fact]
    public void ResolveEnginePath_MissingEverywhere_ReturnsNull()
    {
        var resolved = StockfishService.ResolveEnginePath(
            configuredPath: "Engine/missing.exe",
            baseDirectory: @"F:\app",
            currentDirectory: @"F:\kazak",
            isWindows: true,
            fileExists: _ => false,
            pathEnv: @"C:\Windows\System32;D:\Other");

        Assert.Null(resolved);
    }

    [Fact]
    public void ResolveEnginePath_UserDataDir_FindsProvisionedBinaryOnWindowsAndUnix()
    {
        var winProvisioned = @"C:\Users\Player\AppData\Local\kazak\Engine\stockfish.exe";
        var winExisting = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { winProvisioned };

        // Installed read-only app under %LOCALAPPDATA%\Programs\kazak\backend with default appsettings Engine/stockfish.exe
        var winResolvedConfigured = StockfishService.ResolveEnginePath(
            configuredPath: "Engine/stockfish.exe",
            baseDirectory: @"C:\Users\Player\AppData\Local\Programs\kazak\backend",
            currentDirectory: @"C:\Users\Player\AppData\Local\Programs\kazak",
            isWindows: true,
            fileExists: winExisting.Contains,
            pathEnv: null,
            userDataDir: @"C:\Users\Player\AppData\Local\kazak");

        Assert.Equal(winProvisioned, winResolvedConfigured);

        // Also resolves when configuredPath is empty
        var winResolvedDefault = StockfishService.ResolveEnginePath(
            configuredPath: "",
            baseDirectory: @"C:\Users\Player\AppData\Local\Programs\kazak\backend",
            currentDirectory: @"C:\Users\Player\AppData\Local\Programs\kazak",
            isWindows: true,
            fileExists: winExisting.Contains,
            pathEnv: null,
            userDataDir: @"C:\Users\Player\AppData\Local\kazak");

        Assert.Equal(winProvisioned, winResolvedDefault);

        // Linux/macOS provisioned binary under ~/.local/share/kazak/Engine/stockfish
        var unixProvisioned = "/home/player/.local/share/kazak/Engine/stockfish";
        var unixExisting = new HashSet<string>(StringComparer.Ordinal) { unixProvisioned };

        var unixResolved = StockfishService.ResolveEnginePath(
            configuredPath: "Engine/stockfish.exe",
            baseDirectory: "/opt/kazak/backend",
            currentDirectory: "/opt/kazak",
            isWindows: false,
            fileExists: unixExisting.Contains,
            pathEnv: null,
            userDataDir: "/home/player/.local/share/kazak");

        Assert.Equal(unixProvisioned, unixResolved);
    }

    [Fact]
    public void ResolveEnginePath_UnixRootedConfigOverride_ReturnsConfiguredPath()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            "/opt/engines/custom-sf",
            "/app/Engine/stockfish"
        };

        var resolved = StockfishService.ResolveEnginePath(
            configuredPath: "/opt/engines/custom-sf",
            baseDirectory: "/app",
            currentDirectory: "/repo",
            isWindows: false,
            fileExists: existing.Contains,
            pathEnv: null);

        Assert.Equal("/opt/engines/custom-sf", resolved);
    }
}
