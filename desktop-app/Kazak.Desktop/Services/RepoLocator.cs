using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

public static class RepoLocator
{
    public const string DefaultBackendUrl = "http://localhost:5000";

    public static AppStartupOptions ParseStartupOptions(
        string[] args,
        string? startDirectory = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        getEnvironmentVariable ??= Environment.GetEnvironmentVariable;
        startDirectory ??= AppContext.BaseDirectory;

        string? cliRepoRoot = null;
        string? cliBackendUrl = null;
        var autoStart = true;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--repo-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                cliRepoRoot = args[++i];
            }
            else if (arg.StartsWith("--repo-root=", StringComparison.OrdinalIgnoreCase))
            {
                cliRepoRoot = arg["--repo-root=".Length..];
            }
            else if (arg.Equals("--backend-url", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                cliBackendUrl = args[++i];
            }
            else if (arg.StartsWith("--backend-url=", StringComparison.OrdinalIgnoreCase))
            {
                cliBackendUrl = arg["--backend-url=".Length..];
            }
            else if (arg.Equals("--no-autostart", StringComparison.OrdinalIgnoreCase))
            {
                autoStart = false;
            }
        }

        var repoRoot = ResolveRepoRoot(cliRepoRoot, startDirectory);
        var envVars = LoadDotEnv(repoRoot);
        var processUrls = getEnvironmentVariable("ASPNETCORE_URLS");
        envVars.TryGetValue("ASPNETCORE_URLS", out var dotEnvUrls);

        string resolvedUrl;
        var explicitUrl = false;
        if (!string.IsNullOrWhiteSpace(cliBackendUrl))
        {
            resolvedUrl = NormalizeBackendUrl(cliBackendUrl);
            explicitUrl = true;
        }
        else if (!string.IsNullOrWhiteSpace(processUrls))
        {
            resolvedUrl = NormalizeBackendUrl(processUrls);
            explicitUrl = true;
        }
        else if (!string.IsNullOrWhiteSpace(dotEnvUrls))
        {
            resolvedUrl = NormalizeBackendUrl(dotEnvUrls);
        }
        else
        {
            resolvedUrl = DefaultBackendUrl;
        }

        return new AppStartupOptions
        {
            RepoRoot = repoRoot,
            BackendUrl = resolvedUrl,
            ExplicitBackendUrl = explicitUrl,
            AutoStartBackend = autoStart
        };
    }

    public static string ResolveRepoRoot(string? explicitRepoRoot, string? startDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitRepoRoot))
        {
            return Path.GetFullPath(explicitRepoRoot.Trim());
        }

        var searchStart = !string.IsNullOrWhiteSpace(startDirectory)
            ? startDirectory
            : AppContext.BaseDirectory;

        var found = FindPackagedRootDirectory(searchStart)
            ?? FindSolutionDirectory(searchStart)
            ?? FindPackagedRootDirectory(Directory.GetCurrentDirectory())
            ?? FindSolutionDirectory(Directory.GetCurrentDirectory());

        return found ?? Path.GetFullPath(searchStart);
    }

    public static string? FindPackagedRootDirectory(string? startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
            return null;

        DirectoryInfo? dir;
        try
        {
            dir = new DirectoryInfo(Path.GetFullPath(startDirectory));
        }
        catch
        {
            return null;
        }

        // Check startDirectory (Windows layout: Kazak.Desktop.exe + backend\BrainBackend.exe)
        // and its parent (Unix layout: desktop/Kazak.Desktop + backend/BrainBackend).
        for (var depth = 0; depth < 2 && dir != null; depth++, dir = dir.Parent)
        {
            if (IsPackagedRootDirectory(dir.FullName))
                return dir.FullName;
        }

        return null;
    }

    public static bool IsPackagedRootDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return false;

        try
        {
            return File.Exists(Path.Combine(directory, "backend", "BrainBackend.exe")) ||
                   File.Exists(Path.Combine(directory, "backend", "BrainBackend")) ||
                   File.Exists(Path.Combine(directory, "BrainBackend.exe")) ||
                   File.Exists(Path.Combine(directory, "BrainBackend"));
        }
        catch
        {
            return false;
        }
    }

    public static string? FindSolutionDirectory(string? startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
            return null;

        DirectoryInfo? dir;
        try
        {
            dir = new DirectoryInfo(Path.GetFullPath(startDirectory));
        }
        catch
        {
            return null;
        }

        while (dir != null)
        {
            var slnPath = Path.Combine(dir.FullName, "kazak.sln");
            if (File.Exists(slnPath))
                return dir.FullName;

            dir = dir.Parent;
        }

        return null;
    }

    public static Dictionary<string, string> LoadDotEnv(string repoRoot)
    {
        if (string.IsNullOrWhiteSpace(repoRoot))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var envFile = Path.Combine(repoRoot, ".env");
        return DotEnvParser.ParseFile(envFile);
    }

    public static string NormalizeBackendUrl(string? rawUrls)
    {
        if (string.IsNullOrWhiteSpace(rawUrls))
            return DefaultBackendUrl;

        var candidates = rawUrls
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (candidates.Length == 0)
            return DefaultBackendUrl;

        var selected = candidates.FirstOrDefault(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ?? candidates[0];

        selected = selected
            .Replace("://0.0.0.0", "://localhost", StringComparison.OrdinalIgnoreCase)
            .Replace("://*:", "://localhost:", StringComparison.OrdinalIgnoreCase)
            .Replace("://+:", "://localhost:", StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');

        if (!selected.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !selected.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            selected = "http://" + selected;
        }

        return Uri.TryCreate(selected, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Authority).TrimEnd('/')
            : DefaultBackendUrl;
    }
}
