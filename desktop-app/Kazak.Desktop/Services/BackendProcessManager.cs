using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

public sealed class BackendProcessManager : IBackendProcessManager
{
    private readonly AppStartupOptions _options;
    private readonly IKazakApiClient _apiClient;
    private readonly object _sync = new();

    private Process? _ownedProcess;
    private int? _ownedPid;
    private string? _pidDirectory;
    private BackendProcessState _state = BackendProcessState.Stopped;
    private bool _disposed;

    public BackendProcessManager(AppStartupOptions options, IKazakApiClient apiClient)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
    }

    public BackendProcessState State
    {
        get
        {
            lock (_sync)
                return _state;
        }
    }

    public int? OwnedPid
    {
        get
        {
            lock (_sync)
                return _ownedPid;
        }
    }

    public bool CanStart
    {
        get
        {
            lock (_sync)
                return _state == BackendProcessState.Stopped;
        }
    }

    public bool CanStop
    {
        get
        {
            lock (_sync)
                return _state == BackendProcessState.RunningOwned || _state == BackendProcessState.Starting;
        }
    }

    public event Action<BackendProcessState>? StateChanged;
    public event Action<string>? OutputReceived;

    public async Task<BackendProcessState> StartOrAttachAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_state is BackendProcessState.RunningOwned or BackendProcessState.AttachedExternal or BackendProcessState.Starting)
                return _state;

            SetStateLocked(BackendProcessState.Starting);
        }

        // Attach if a backend is already reachable on the configured URL.
        if (await _apiClient.IsReachableAsync(cancellationToken).ConfigureAwait(false))
        {
            EmitOutput($"[Desktop] Backend already reachable at {_options.BackendUrl} — attached (external process).");
            lock (_sync)
            {
                SetStateLocked(BackendProcessState.AttachedExternal);
                return _state;
            }
        }

        try
        {
            var packagedBinary = ResolvePackagedBackendBinary(_options.RepoRoot);
            var projectPath = Path.Combine(_options.RepoRoot, "brain-backend", "brain-backend.csproj");
            if (packagedBinary == null && !File.Exists(projectPath))
            {
                EmitOutput($"[Desktop] Error: neither packaged BrainBackend binary nor backend project found under '{_options.RepoRoot}'.");
                lock (_sync)
                {
                    SetStateLocked(BackendProcessState.Stopped);
                    return _state;
                }
            }

            var startInfo = BuildStartInfo(_options);
            EmitOutput($"[Desktop] Starting backend: {startInfo.FileName} {string.Join(' ', startInfo.ArgumentList)}");
            EmitOutput($"[Desktop] WorkingDirectory={startInfo.WorkingDirectory} | ASPNETCORE_URLS={_options.BackendUrl}");

            var process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true
            };

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    EmitOutput(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    EmitOutput("[ERR] " + e.Data);
            };
            process.Exited += (_, _) => OnOwnedProcessExited(process);

            if (!process.Start())
            {
                process.Dispose();
                EmitOutput("[Desktop] Failed to start backend process.");
                lock (_sync)
                {
                    SetStateLocked(BackendProcessState.Stopped);
                    return _state;
                }
            }

            var pid = process.Id;
            var pidDir = ResolvePidDirectory(_options.RepoRoot, !string.IsNullOrEmpty(packagedBinary));
            lock (_sync)
            {
                _ownedProcess = process;
                _ownedPid = pid;
                _pidDirectory = pidDir;
                SetStateLocked(BackendProcessState.RunningOwned);
            }

            WritePidFile(pidDir, pid);
            EmitOutput($"[Desktop] Backend started (PID={pid}), tracked in {Path.Combine(pidDir, ".backend.pid")}.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            return BackendProcessState.RunningOwned;
        }
        catch (Exception ex)
        {
            EmitOutput($"[Desktop] Exception while starting backend: {ex.Message}");
            lock (_sync)
            {
                SetStateLocked(BackendProcessState.Stopped);
                return _state;
            }
        }
    }

    public async Task StopOwnedAsync(CancellationToken cancellationToken = default)
    {
        Process? procToStop;
        int? pidToStop;
        string pidDirToClean;

        lock (_sync)
        {
            if (_state == BackendProcessState.AttachedExternal)
            {
                EmitOutput("[Desktop] Backend is external (attached); not stopping processes owned outside this app.");
                return;
            }

            if (_ownedProcess == null)
            {
                SetStateLocked(BackendProcessState.Stopped);
                return;
            }

            procToStop = _ownedProcess;
            pidToStop = _ownedPid;
            pidDirToClean = _pidDirectory ?? _options.RepoRoot;
            _ownedProcess = null;
            _ownedPid = null;
            _pidDirectory = null;
            SetStateLocked(BackendProcessState.Stopping);
        }

        await Task.Run(() =>
        {
            try
            {
                if (!procToStop.HasExited)
                {
                    EmitOutput($"[Desktop] Stopping owned backend process tree (PID={pidToStop})...");
                    procToStop.Kill(entireProcessTree: true);
                    procToStop.WaitForExit(3000);
                }
            }
            catch (Exception ex)
            {
                EmitOutput($"[Desktop] Error stopping backend PID={pidToStop}: {ex.Message}");
            }
            finally
            {
                procToStop.Dispose();
                if (pidToStop.HasValue)
                {
                    CleanupPidFileIfOwned(pidDirToClean, pidToStop.Value);
                }
            }
        }, cancellationToken).ConfigureAwait(false);

        lock (_sync)
        {
            SetStateLocked(BackendProcessState.Stopped);
        }

        EmitOutput("[Desktop] Owned backend stopped.");
    }

    public void MarkExternalReachability(bool isReachable)
    {
        lock (_sync)
        {
            if (_ownedProcess != null)
                return;

            if (isReachable && _state == BackendProcessState.Stopped)
            {
                SetStateLocked(BackendProcessState.AttachedExternal);
            }
            else if (!isReachable && _state == BackendProcessState.AttachedExternal)
            {
                SetStateLocked(BackendProcessState.Stopped);
            }
        }
    }

    internal static string? ResolvePackagedBackendBinary(
        string rootDir,
        bool? isWindowsOverride = null,
        Func<string, bool>? fileExists = null)
    {
        if (string.IsNullOrWhiteSpace(rootDir))
            return null;

        var isWindows = isWindowsOverride ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var exists = fileExists ?? File.Exists;
        var binaryName = isWindows ? "BrainBackend.exe" : "BrainBackend";

        var backendSubdirCandidate = CombineOsPath(CombineOsPath(rootDir, "backend", isWindows), binaryName, isWindows);
        if (exists(backendSubdirCandidate))
            return backendSubdirCandidate;

        var adjacentCandidate = CombineOsPath(rootDir, binaryName, isWindows);
        if (exists(adjacentCandidate))
            return adjacentCandidate;

        return null;
    }

    internal static string ResolvePidDirectory(
        string repoRoot,
        bool isPackaged,
        string? userDataDirOverride = null)
    {
        if (isPackaged)
        {
            return !string.IsNullOrWhiteSpace(userDataDirOverride)
                ? userDataDirOverride
                : StockfishProvisionerService.ResolveUserDataDirectory();
        }

        return repoRoot;
    }

    internal static ProcessStartInfo BuildStartInfo(AppStartupOptions options) =>
        BuildStartInfo(options, isWindowsOverride: null, fileExists: null, userDataDirOverride: null);

    internal static ProcessStartInfo BuildStartInfo(
        AppStartupOptions options,
        bool? isWindowsOverride,
        Func<string, bool>? fileExists,
        string? userDataDirOverride = null)
    {
        var isWindows = isWindowsOverride ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var exists = fileExists ?? File.Exists;
        var repoRoot = options.RepoRoot;
        var packagedBinary = ResolvePackagedBackendBinary(repoRoot, isWindows, exists);
        var isPackaged = !string.IsNullOrEmpty(packagedBinary);

        ProcessStartInfo startInfo;
        string? localDotnetDir = null;

        if (!string.IsNullOrEmpty(packagedBinary))
        {
            var backendWorkDir = GetOsDirectoryName(packagedBinary, isWindows) ?? repoRoot;
            startInfo = new ProcessStartInfo
            {
                FileName = packagedBinary,
                WorkingDirectory = backendWorkDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.ArgumentList.Add("--urls");
            startInfo.ArgumentList.Add(options.BackendUrl);
        }
        else
        {
            var (dotnetExe, resolvedLocalDotnetDir) = ResolveDotnetExecutable(repoRoot, isWindows, exists);
            localDotnetDir = resolvedLocalDotnetDir;
            var projectRelPath = CombineOsPath("brain-backend", "brain-backend.csproj", isWindows);
            var releaseDll = CombineOsPath(
                CombineOsPath(CombineOsPath(CombineOsPath(repoRoot, "brain-backend", isWindows), "bin", isWindows), "Release", isWindows),
                CombineOsPath("net9.0", "BrainBackend.dll", isWindows),
                isWindows);
            var hasReleaseBuild = exists(releaseDll);

            startInfo = new ProcessStartInfo
            {
                FileName = dotnetExe,
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            startInfo.ArgumentList.Add("run");
            if (hasReleaseBuild)
            {
                startInfo.ArgumentList.Add("--no-build");
            }
            startInfo.ArgumentList.Add("--no-launch-profile");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("Release");
            startInfo.ArgumentList.Add("--project");
            startInfo.ArgumentList.Add(projectRelPath);
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add("--urls");
            startInfo.ArgumentList.Add(options.BackendUrl);
        }

        // Load .env into child process environment (same behavior as START_HERE.bat).
        var dotEnv = RepoLocator.LoadDotEnv(repoRoot);
        foreach (var kvp in dotEnv)
        {
            if (!string.IsNullOrWhiteSpace(kvp.Key))
            {
                startInfo.Environment[kvp.Key] = kvp.Value;
            }
        }

        // In packaged/installed mode (or when explicit user data dir is supplied), pass writable
        // user data paths so the install directory can remain read-only with zero admin prompts.
        var resolvedUserDataDir = !string.IsNullOrWhiteSpace(userDataDirOverride)
            ? userDataDirOverride
            : (fileExists == null ? StockfishProvisionerService.ResolveUserDataDirectory() : null);

        if (isPackaged && !string.IsNullOrWhiteSpace(resolvedUserDataDir))
        {
            var normalizedDataDir = CombineOsPath(resolvedUserDataDir, string.Empty, isWindows);
            if (!dotEnv.ContainsKey("KAZAK_DATA_DIR"))
            {
                startInfo.Environment["KAZAK_DATA_DIR"] = normalizedDataDir;
            }

            if (!dotEnv.ContainsKey("KAZAK_SETTINGS_PATH"))
            {
                startInfo.Environment["KAZAK_SETTINGS_PATH"] = CombineOsPath(normalizedDataDir, "settings.json", isWindows);
            }
        }

        if (!string.IsNullOrWhiteSpace(resolvedUserDataDir) && !dotEnv.ContainsKey("Stockfish__EnginePath"))
        {
            var sfExeName = isWindows ? "stockfish.exe" : "stockfish";
            var provisionedEnginePath = CombineOsPath(
                CombineOsPath(resolvedUserDataDir, "Engine", isWindows),
                sfExeName,
                isWindows);
            if (exists(provisionedEnginePath))
            {
                startInfo.Environment["Stockfish__EnginePath"] = provisionedEnginePath;
            }
        }

        // Honor .dotnet bootstrap when present (dev-repo mode).
        if (!string.IsNullOrEmpty(localDotnetDir))
        {
            startInfo.Environment["DOTNET_ROOT"] = localDotnetDir;
            var currentPath = startInfo.Environment.TryGetValue("PATH", out var envPath)
                ? envPath
                : Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            var sep = isWindows ? ';' : ':';
            startInfo.Environment["PATH"] = string.IsNullOrEmpty(currentPath)
                ? localDotnetDir
                : $"{localDotnetDir}{sep}{currentPath}";
        }

        // Ensure ASPNETCORE_URLS matches the configured backend URL.
        startInfo.Environment["ASPNETCORE_URLS"] = options.BackendUrl;

        return startInfo;
    }

    internal static (string Executable, string? LocalDotnetDir) ResolveDotnetExecutable(
        string repoRoot,
        bool? isWindowsOverride = null,
        Func<string, bool>? fileExists = null)
    {
        var isWindows = isWindowsOverride ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var exists = fileExists ?? File.Exists;
        var exeName = isWindows ? "dotnet.exe" : "dotnet";
        var localDotnetDir = CombineOsPath(repoRoot, ".dotnet", isWindows);
        var localDotnetExe = CombineOsPath(localDotnetDir, exeName, isWindows);
        if (exists(localDotnetExe))
            return (localDotnetExe, localDotnetDir);

        if (isWindows && fileExists == null)
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                var userDotnet = Path.Combine(localAppData, "Microsoft", "dotnet", "dotnet.exe");
                if (File.Exists(userDotnet) && !IsDotnetOnPath())
                    return (userDotnet, null);
            }
        }

        return ("dotnet", null);
    }

    private static string CombineOsPath(string root, string relative, bool isWindows)
    {
        var sep = isWindows ? '\\' : '/';
        var cleanRoot = (root ?? string.Empty).Replace(isWindows ? '/' : '\\', sep).TrimEnd(sep);
        var cleanRel = (relative ?? string.Empty).Replace(isWindows ? '/' : '\\', sep).TrimStart(sep);
        if (string.IsNullOrEmpty(cleanRoot))
            return cleanRel;
        if (string.IsNullOrEmpty(cleanRel))
            return cleanRoot;
        return $"{cleanRoot}{sep}{cleanRel}";
    }

    private static string? GetOsDirectoryName(string path, bool isWindows)
    {
        var sep = isWindows ? '\\' : '/';
        var normalized = path.Replace(isWindows ? '/' : '\\', sep).TrimEnd(sep);
        var idx = normalized.LastIndexOf(sep);
        return idx > 0 ? normalized[..idx] : null;
    }

    private static bool IsDotnetOnPath()
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            return false;

        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(dir.Trim(), exeName)))
                    return true;
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        return false;
    }

    internal static void WritePidFile(string directory, int pid)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var pidPath = Path.Combine(directory, ".backend.pid");
            File.WriteAllText(pidPath, pid.ToString(CultureInfo.InvariantCulture), Encoding.ASCII);
        }
        catch
        {
            // Non-fatal if target directory is read-only.
        }
    }

    internal static void CleanupPidFileIfOwned(string directory, int ownedPid)
    {
        try
        {
            var pidPath = Path.Combine(directory, ".backend.pid");
            if (!File.Exists(pidPath))
                return;

            var content = File.ReadAllText(pidPath, Encoding.ASCII).Trim();
            if (int.TryParse(content, NumberStyles.Integer, CultureInfo.InvariantCulture, out var filePid) &&
                filePid == ownedPid)
            {
                File.Delete(pidPath);
            }
        }
        catch
        {
            // Non-fatal cleanup error.
        }
    }

    private void OnOwnedProcessExited(Process exitedProcess)
    {
        int? exitCode = null;
        try
        {
            exitCode = exitedProcess.ExitCode;
        }
        catch
        {
            // Ignore if process already disposed.
        }

        int? pidToClean = null;
        string? pidDirToClean = null;
        var shouldTransition = false;

        lock (_sync)
        {
            if (ReferenceEquals(_ownedProcess, exitedProcess))
            {
                pidToClean = _ownedPid;
                pidDirToClean = _pidDirectory ?? _options.RepoRoot;
                _ownedProcess = null;
                _ownedPid = null;
                _pidDirectory = null;
                if (_state != BackendProcessState.Stopping)
                {
                    SetStateLocked(BackendProcessState.Stopped);
                    shouldTransition = true;
                }
            }
        }

        if (pidToClean.HasValue && !string.IsNullOrEmpty(pidDirToClean))
        {
            CleanupPidFileIfOwned(pidDirToClean, pidToClean.Value);
        }

        if (shouldTransition)
        {
            EmitOutput($"[Desktop] Backend process exited (code={exitCode?.ToString(CultureInfo.InvariantCulture) ?? "?"}).");
        }
    }

    private void SetStateLocked(BackendProcessState newState)
    {
        if (_state == newState)
            return;

        _state = newState;
        StateChanged?.Invoke(newState);
    }

    private void EmitOutput(string line)
    {
        OutputReceived?.Invoke(line);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Process? procToStop;
        int? pidToStop;
        string pidDirToClean;

        lock (_sync)
        {
            procToStop = _ownedProcess;
            pidToStop = _ownedPid;
            pidDirToClean = _pidDirectory ?? _options.RepoRoot;
            _ownedProcess = null;
            _ownedPid = null;
            _pidDirectory = null;
            _state = BackendProcessState.Stopped;
        }

        if (procToStop != null)
        {
            try
            {
                if (!procToStop.HasExited)
                {
                    procToStop.Kill(entireProcessTree: true);
                    procToStop.WaitForExit(2000);
                }
            }
            catch
            {
                // Best-effort shutdown on exit.
            }
            finally
            {
                procToStop.Dispose();
                if (pidToStop.HasValue)
                {
                    CleanupPidFileIfOwned(pidDirToClean, pidToStop.Value);
                }
            }
        }
    }
}
