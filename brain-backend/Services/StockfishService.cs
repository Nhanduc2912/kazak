using System.Diagnostics;
using System.Threading.Channels;
using BrainBackend.Models;
using Microsoft.Extensions.Logging;

namespace BrainBackend.Services;

/// <summary>
/// Manages a persistent Stockfish UCI process via stdin/stdout and an unbounded Channel reader.
/// Auto-restarts on unexpected exit and cancels superseded analyses cleanly.
/// </summary>
public class StockfishService : IStockfishService, IDisposable
{
    public const int ThreatSearchDepth = 8;
    public const int ThreatSearchMoveTimeMs = 120;
    public const int ThreatSearchMultiPv = 1;
    public const int ThreatSearchTimeoutMs = 1500;

    private readonly IConfiguration _config;
    private readonly ILogger<StockfishService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly object _ctsLock = new();
    private readonly object _optionsLock = new();
    private readonly Action<string>? _commandSinkOverride;
    private readonly Func<int, CancellationToken, Task<bool>>? _waitReadyOverride;
    private readonly Func<bool>? _startProcessOverride;
    private readonly Func<TimeSpan, CancellationToken, Task>? _delayOverride;
    private readonly TimeSpan _restartLockTimeout;
    private readonly int? _logicalCoresOverride;
    private readonly bool _simulateAlive;
    private CancellationTokenSource? _currentCts;
    private readonly CancellationTokenSource _disposeCts = new();

    private volatile Process? _process;
    private volatile StreamWriter? _stdin;
    private volatile Channel<string>? _stdoutChannel;
    private volatile bool _disposed;
    private volatile bool _isRestarting;
    private volatile bool _searchMayBeActive;
    private int _restartInProgress;
    private int _consecutiveRestartFailures;
    private long _lastRestartAttemptTicks;

    private const int MaxRestartAttemptsPerEvent = 3;
    private static readonly TimeSpan RestartCooldown = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultRestartLockTimeout = TimeSpan.FromSeconds(5);

    private int _restartCount;
    private int _totalAnalyzed;
    private int _totalErrors;
    private int _totalCancelled;
    private DateTime _startedAt;

    private readonly int _baseTimeoutMs;
    private readonly int _brilliantMultiPv;
    private readonly int _brilliantDepth;
    private readonly int _brilliantMoveTimeMs;
    private readonly int _brilliantTimeoutMs;
    private readonly string _enginePath;

    // Dynamic engine options guarded by _optionsLock (and _lock when sending UCI commands).
    private string _preset;
    private int _multiPv;
    private int _depth;
    private int _moveTimeMs;
    private int _threads;
    private int _effectiveThreads;
    private int _hashMb;
    private int _timeoutMs;
    private string _skillProfile;
    private bool _limitStrength;
    private int _uciElo;
    private int _skillLevel;

    // Last UCI values confirmed sent to the active Stockfish process.
    private int _activeMultiPv;
    private int _activeThreads;
    private int _activeHashMb;
    private bool _activeLimitStrength;
    private int _activeUciElo;
    private int _activeSkillLevel;

    public bool IsAlive => (IsProcessRunning(_process) || _simulateAlive) && !_isRestarting && !_disposed;
    public bool IsRestarting => _isRestarting;

    public StockfishService(IConfiguration config, ILogger<StockfishService> logger)
        : this(config, logger, autoStartProcess: true)
    {
    }

    internal StockfishService(
        IConfiguration config,
        ILogger<StockfishService> logger,
        bool autoStartProcess,
        Action<string>? commandSinkOverride = null,
        Func<int, CancellationToken, Task<bool>>? waitReadyOverride = null,
        int? logicalCoresOverride = null,
        Channel<string>? stdoutChannelOverride = null,
        bool simulateAlive = false,
        Func<bool>? startProcessOverride = null,
        Func<TimeSpan, CancellationToken, Task>? delayOverride = null,
        TimeSpan? restartLockTimeoutOverride = null)
    {
        _config = config;
        _logger = logger;
        _commandSinkOverride = commandSinkOverride;
        _waitReadyOverride = waitReadyOverride;
        _startProcessOverride = startProcessOverride;
        _delayOverride = delayOverride;
        _restartLockTimeout = restartLockTimeoutOverride ?? DefaultRestartLockTimeout;
        _logicalCoresOverride = logicalCoresOverride;
        _stdoutChannel = stdoutChannelOverride;
        _simulateAlive = simulateAlive;

        _preset = EngineOptions.DefaultPreset;
        _multiPv = Math.Clamp(config.GetValue("Stockfish:MultiPV", EngineOptions.DefaultMultiPv), EngineOptions.MinMultiPv, EngineOptions.MaxMultiPv);
        _depth = Math.Clamp(config.GetValue("Stockfish:Depth", EngineOptions.DefaultDepth), EngineOptions.MinDepth, EngineOptions.MaxDepth);
        _moveTimeMs = Math.Clamp(config.GetValue("Stockfish:MoveTimeMs", EngineOptions.DefaultMoveTimeMs), EngineOptions.MinMoveTimeMs, EngineOptions.MaxMoveTimeMs);
        _threads = Math.Clamp(config.GetValue("Stockfish:Threads", EngineOptions.DefaultThreads), EngineOptions.MinThreads, EngineOptions.MaxThreads);
        _effectiveThreads = EngineOptions.ClampThreadsForHardware(_threads, _logicalCoresOverride);
        _hashMb = Math.Clamp(config.GetValue("Stockfish:HashMB", EngineOptions.DefaultHashMb), EngineOptions.MinHashMb, EngineOptions.MaxHashMb);
        _baseTimeoutMs = config.GetValue("Stockfish:TimeoutMs", 5000);
        _timeoutMs = Math.Max(_baseTimeoutMs, _moveTimeMs + 3000);
        _brilliantMultiPv = config.GetValue("Stockfish:BrilliantMultiPV", Math.Max(_multiPv, 5));
        _brilliantDepth = config.GetValue("Stockfish:BrilliantDepth", Math.Max(_depth + 4, 16));
        _brilliantMoveTimeMs = config.GetValue("Stockfish:BrilliantMoveTimeMs", Math.Max(_moveTimeMs * 3, 1800));
        _brilliantTimeoutMs = config.GetValue("Stockfish:BrilliantTimeoutMs", Math.Max(_baseTimeoutMs, 10000));
        _enginePath = config.GetValue("Stockfish:EnginePath", "") ?? string.Empty;

        var resolvedSkill = EngineOptions.ResolveSkillSettings(
            config.GetValue<string?>("Stockfish:SkillProfile"),
            config.GetValue<bool?>("Stockfish:LimitStrength"),
            config.GetValue<int?>("Stockfish:UciElo"),
            config.GetValue<int?>("Stockfish:SkillLevel"));
        _skillProfile = resolvedSkill.SkillProfile;
        _limitStrength = resolvedSkill.LimitStrength;
        _uciElo = resolvedSkill.UciElo;
        _skillLevel = resolvedSkill.SkillLevel;

        _activeMultiPv = _multiPv;
        _activeThreads = _effectiveThreads;
        _activeHashMb = _hashMb;
        _activeLimitStrength = _limitStrength;
        _activeUciElo = _uciElo;
        _activeSkillLevel = _skillLevel;

        _logger.LogInformation(
            "[StockfishService] Initializing with config -> MultiPV={MultiPV} (Brilliant={BMultiPV}) | Depth={Depth} (Brilliant={BDepth}) | MoveTime={MoveTime}ms (Brilliant={BMoveTime}ms) | Threads={Threads} (Effective={EffThreads}) | Hash={Hash}MB | Skill={Skill} (Limit={Limit}, Elo={Elo}, Level={Level}) | Timeout={Timeout}ms",
            _multiPv, _brilliantMultiPv, _depth, _brilliantDepth, _moveTimeMs, _brilliantMoveTimeMs,
            _threads, _effectiveThreads, _hashMb, _skillProfile, _limitStrength, _uciElo, _skillLevel, _timeoutMs);

        if (autoStartProcess)
        {
            StartProcess();
        }
    }

    public readonly record struct SearchParameters(int MultiPv, int Depth, int MoveTimeMs, int TimeoutMs);

    public static int ComputeBulletTimeoutMs(int moveTimeMs) =>
        Math.Max(1500, moveTimeMs + 800);

    public static int ComputeExactDepthTimeoutMs(int depth) =>
        Math.Max(15000, Math.Clamp(depth, EngineOptions.MinDepth, EngineOptions.MaxDepth) * 2000);

    public static bool IsKingInCheck(string? fen)
    {
        if (!ChessBoard.TryParseFen(fen, out var board))
            return false;

        return board.IsInCheck(board.WhiteToMove);
    }

    /// <summary>
    /// Validates a legal-looking FEN, swaps side-to-move (<c>w</c> &lt;-&gt; <c>b</c>),
    /// and clears the en-passant square to <c>-</c> so Stockfish never rejects an illegal
    /// en-passant square after a null-move flip. Returns null if the FEN is invalid or
    /// either king is already in check.
    /// </summary>
    public static string? FlipFenSideToMove(string? fen)
    {
        if (!FenValidator.IsValidFen(fen))
            return null;

        var parts = fen!.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[1] is not ("w" or "b"))
            return null;

        if (!ChessBoard.TryParseFen(fen, out var board))
            return null;

        // Flipping side-to-move when either king is in check creates an illegal position
        // where the side to move could capture the opponent's king directly.
        if (board.IsInCheck(board.WhiteToMove) || board.IsInCheck(!board.WhiteToMove))
            return null;

        var flippedSide = parts[1] == "w" ? "b" : "w";
        var castling = parts.Length >= 3 && IsValidCastlingField(parts[2]) ? parts[2] : "-";
        var halfmove = parts.Length >= 5 && int.TryParse(parts[4], out var hm) && hm >= 0 ? hm.ToString() : "0";
        var fullmove = parts.Length >= 6 && int.TryParse(parts[5], out var fm) && fm >= 1 ? fm.ToString() : "1";

        return $"{parts[0]} {flippedSide} {castling} - {halfmove} {fullmove}";
    }

    private static bool IsValidCastlingField(string field)
    {
        if (field == "-")
            return true;
        if (string.IsNullOrEmpty(field) || field.Length > 4)
            return false;

        foreach (var c in field)
        {
            if (c is not ('K' or 'Q' or 'k' or 'q'))
                return false;
        }

        return true;
    }

    public static SearchParameters ComputeSearchParameters(
        int baseMultiPv,
        int baseDepth,
        int baseMoveTimeMs,
        int baseTimeoutMs,
        bool brilliantMode,
        int? brilliantMultiPv = null,
        int? brilliantDepth = null,
        int? brilliantMoveTimeMs = null,
        int? brilliantTimeoutMs = null)
    {
        if (!brilliantMode)
            return new SearchParameters(baseMultiPv, baseDepth, baseMoveTimeMs, baseTimeoutMs);

        return new SearchParameters(
            MultiPv: brilliantMultiPv ?? Math.Max(baseMultiPv, 5),
            Depth: brilliantDepth ?? Math.Max(baseDepth + 4, 16),
            MoveTimeMs: brilliantMoveTimeMs ?? Math.Max(baseMoveTimeMs * 3, 1800),
            TimeoutMs: brilliantTimeoutMs ?? Math.Max(baseTimeoutMs, 10000));
    }

    internal SearchParameters ResolveSearchParameters(bool brilliantMode, bool bulletMode = false)
    {
        string preset;
        int multiPv, depth, moveTimeMs, timeoutMs;
        lock (_optionsLock)
        {
            preset = _preset;
            multiPv = _multiPv;
            depth = _depth;
            moveTimeMs = _moveTimeMs;
            timeoutMs = _timeoutMs;
        }

        if (bulletMode || (!brilliantMode && string.Equals(preset, EngineOptions.PresetBullet, StringComparison.Ordinal)))
        {
            return new SearchParameters(
                MultiPv: EngineOptions.BulletMultiPv,
                Depth: EngineOptions.BulletDepth,
                MoveTimeMs: EngineOptions.BulletMoveTimeMs,
                TimeoutMs: ComputeBulletTimeoutMs(EngineOptions.BulletMoveTimeMs));
        }

        if (!brilliantMode)
            return ComputeSearchParameters(multiPv, depth, moveTimeMs, timeoutMs, brilliantMode: false);

        var brilliantMultiPv = Math.Max(_brilliantMultiPv, Math.Max(multiPv, 5));
        var brilliantDepth = Math.Min(EngineOptions.MaxDepth, Math.Max(_brilliantDepth, depth + 4));
        var brilliantMoveTimeMs = Math.Min(EngineOptions.MaxMoveTimeMs, Math.Max(_brilliantMoveTimeMs, Math.Max(moveTimeMs * 2, 1800)));
        var brilliantTimeoutMs = Math.Max(_brilliantTimeoutMs, Math.Max(timeoutMs, brilliantMoveTimeMs + 3000));

        return ComputeSearchParameters(
            multiPv, depth, moveTimeMs, timeoutMs,
            brilliantMode: true,
            brilliantMultiPv, brilliantDepth, brilliantMoveTimeMs, brilliantTimeoutMs);
    }

    public static IReadOnlyList<string> BuildOptionCommands(
        int activeThreads, int desiredThreads,
        int activeHashMb, int desiredHashMb,
        int activeMultiPv, int desiredMultiPv,
        bool activeLimitStrength, bool desiredLimitStrength,
        int activeUciElo, int desiredUciElo,
        int activeSkillLevel, int desiredSkillLevel)
    {
        var commands = new List<string>(6);
        if (desiredThreads != activeThreads)
            commands.Add($"setoption name Threads value {desiredThreads}");
        if (desiredHashMb != activeHashMb)
            commands.Add($"setoption name Hash value {desiredHashMb}");
        if (desiredMultiPv != activeMultiPv)
            commands.Add($"setoption name MultiPV value {desiredMultiPv}");

        var clampedElo = Math.Clamp(desiredUciElo, EngineOptions.MinUciElo, EngineOptions.MaxUciElo);
        var clampedSkill = Math.Clamp(desiredSkillLevel, EngineOptions.MinSkillLevel, EngineOptions.MaxSkillLevel);

        if (desiredLimitStrength != activeLimitStrength)
        {
            commands.Add($"setoption name UCI_LimitStrength value {(desiredLimitStrength ? "true" : "false")}");
            if (desiredLimitStrength)
                commands.Add($"setoption name UCI_Elo value {clampedElo}");
        }
        else if (desiredLimitStrength && clampedElo != activeUciElo)
        {
            commands.Add($"setoption name UCI_Elo value {clampedElo}");
        }

        if (clampedSkill != activeSkillLevel)
            commands.Add($"setoption name Skill Level value {clampedSkill}");

        return commands;
    }

    public static IReadOnlyList<string> BuildStartupOptionCommands(
        int multiPv,
        int effectiveThreads,
        int hashMb,
        bool limitStrength,
        int uciElo,
        int skillLevel)
    {
        var clampedElo = Math.Clamp(uciElo, EngineOptions.MinUciElo, EngineOptions.MaxUciElo);
        var clampedSkill = Math.Clamp(skillLevel, EngineOptions.MinSkillLevel, EngineOptions.MaxSkillLevel);

        var commands = new List<string>(7)
        {
            $"setoption name MultiPV value {multiPv}",
            $"setoption name Threads value {effectiveThreads}",
            $"setoption name Hash value {hashMb}",
            $"setoption name UCI_LimitStrength value {(limitStrength ? "true" : "false")}"
        };

        if (limitStrength)
            commands.Add($"setoption name UCI_Elo value {clampedElo}");

        commands.Add($"setoption name Skill Level value {clampedSkill}");
        commands.Add("isready");
        return commands;
    }

    internal static IReadOnlyList<string> BuildChangedUciOptionCommands(
        int activeThreads, int desiredThreads,
        int activeHashMb, int desiredHashMb,
        int activeMultiPv, int desiredMultiPv) =>
        BuildOptionCommands(
            activeThreads, desiredThreads,
            activeHashMb, desiredHashMb,
            activeMultiPv, desiredMultiPv,
            activeLimitStrength: false, desiredLimitStrength: false,
            activeUciElo: EngineOptions.DefaultUciElo, desiredUciElo: EngineOptions.DefaultUciElo,
            activeSkillLevel: EngineOptions.DefaultSkillLevel, desiredSkillLevel: EngineOptions.DefaultSkillLevel);

    internal static int ComputeReadyOkTimeoutMs(int desiredHashMb, bool hashChanged) =>
        hashChanged && desiredHashMb >= 512 ? 4000 : 2000;

    public static string BuildGoCommand(int depth, int moveTimeMs)
        => UciParser.BuildGoCommand(depth, moveTimeMs);

    public static string? ResolveEnginePath(
        string? configuredPath,
        string baseDirectory,
        string currentDirectory,
        bool isWindows,
        Func<string, bool> fileExists,
        string? pathEnv,
        string? userDataDir = null)
    {
        var candidates = new List<string>();
        var brainBackendDir = CombinePath(currentDirectory, "brain-backend", isWindows);
        var packagedBackendDir = CombinePath(currentDirectory, "backend", isWindows);
        var baseParentDir = GetParentPath(baseDirectory, isWindows);
        var baseSiblingBrainBackendDir = !string.IsNullOrEmpty(baseParentDir)
            ? CombinePath(baseParentDir, "brain-backend", isWindows)
            : string.Empty;

        void AddRelativeCandidates(string relPath)
        {
            if (string.IsNullOrWhiteSpace(relPath))
                return;

            if (IsPathRootedForOs(relPath, isWindows))
            {
                candidates.Add(relPath);
                return;
            }

            if (!string.IsNullOrWhiteSpace(baseDirectory))
                candidates.Add(CombinePath(baseDirectory, relPath, isWindows));

            if (!string.IsNullOrWhiteSpace(currentDirectory))
            {
                candidates.Add(CombinePath(currentDirectory, relPath, isWindows));
                candidates.Add(CombinePath(packagedBackendDir, relPath, isWindows));
                candidates.Add(CombinePath(brainBackendDir, relPath, isWindows));
            }

            // Packaged release fallback: BrainBackend runs inside <release-root>/backend/
            // while setup_windows.ps1 / setup_linux.sh may place Engine/stockfish(.exe)
            // under <release-root>/Engine/ or <release-root>/brain-backend/Engine/.
            if (!string.IsNullOrWhiteSpace(baseParentDir))
            {
                candidates.Add(CombinePath(baseParentDir, relPath, isWindows));
                candidates.Add(CombinePath(baseSiblingBrainBackendDir, relPath, isWindows));
            }

            // Per-user writable data directory (e.g. %LOCALAPPDATA%\kazak\Engine\stockfish.exe
            // or ~/.local/share/kazak/Engine/stockfish) populated by the first-run provisioner.
            if (!string.IsNullOrWhiteSpace(userDataDir))
            {
                candidates.Add(CombinePath(userDataDir, relPath, isWindows));
            }
        }

        // 1. Explicit configured path (plus OS-adjusted extension fallback)
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var trimmed = configuredPath.Trim();
            AddRelativeCandidates(trimmed);

            if (!isWindows && trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                AddRelativeCandidates(trimmed[..^4]);
            }
            else if (isWindows && !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                AddRelativeCandidates(trimmed + ".exe");
            }
        }

        // 2. OS convention candidates
        if (isWindows)
        {
            AddRelativeCandidates("Engine\\stockfish.exe");
            AddRelativeCandidates("stockfish.exe");
        }
        else
        {
            AddRelativeCandidates("Engine/stockfish");
            AddRelativeCandidates("stockfish");
            candidates.Add("/usr/bin/stockfish");
            candidates.Add("/usr/local/bin/stockfish");
            candidates.Add("/opt/homebrew/bin/stockfish");
        }

        // 3. PATH environment variable search
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            var separator = isWindows ? ';' : ':';
            var binaryName = isWindows ? "stockfish.exe" : "stockfish";
            foreach (var dir in pathEnv.Split(separator, StringSplitOptions.RemoveEmptyEntries))
            {
                var cleanedDir = dir.Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(cleanedDir))
                {
                    candidates.Add(CombinePath(cleanedDir, binaryName, isWindows));
                }
            }
        }

        foreach (var candidate in candidates.Distinct(isWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            if (fileExists(candidate))
                return candidate;
        }

        return null;
    }

    private static bool IsPathRootedForOs(string path, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        if (isWindows)
        {
            return (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':')
                || path[0] == '\\'
                || path[0] == '/';
        }

        return path[0] == '/';
    }

    private static string CombinePath(string root, string relative, bool isWindows)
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

    private static string? GetParentPath(string? path, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var sep = isWindows ? '\\' : '/';
        var normalized = path.Replace(isWindows ? '/' : '\\', sep).TrimEnd(sep);
        var idx = normalized.LastIndexOf(sep);
        return idx > 0 ? normalized[..idx] : null;
    }

    private static bool IsProcessRunning(Process? process)
    {
        if (process == null) return false;
        try { return !process.HasExited; }
        catch (InvalidOperationException) { return false; }
    }

    private static int? TryGetProcessId(Process? process)
    {
        if (process == null) return null;
        try { return process.Id; }
        catch (InvalidOperationException) { return null; }
    }

    private static int? TryGetExitCode(Process? process)
    {
        if (process == null) return null;
        try { return process.HasExited ? process.ExitCode : null; }
        catch (InvalidOperationException) { return null; }
    }

    private static TimeSpan ComputeRestartBackoff(int consecutiveFailures)
    {
        var ms = Math.Min(5000, 250 * (1 << Math.Clamp(consecutiveFailures, 0, 5)));
        return TimeSpan.FromMilliseconds(ms);
    }

    private void KillAndDisposeProcess(Process? process)
    {
        if (process == null) return;
        process.Exited -= OnProcessExited;
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch { /* ignore */ }
        try { process.Dispose(); } catch { /* ignore */ }
    }

    private bool StartProcess()
    {
        if (_startProcessOverride != null)
            return _startProcessOverride();

        Process? process = null;
        try
        {
            var isWindows = OperatingSystem.IsWindows();
            var baseDir = AppContext.BaseDirectory;
            var currentDir = Directory.GetCurrentDirectory();
            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            var userDataDir = SettingsService.ResolveUserDataDir();

            var exePath = ResolveEnginePath(_enginePath, baseDir, currentDir, isWindows, File.Exists, pathEnv, userDataDir);
            if (exePath == null)
            {
                _logger.LogCritical(
                    "[StockfishService] Engine binary NOT FOUND." +
                    "\n  -> ConfiguredPath: '{Configured}'" +
                    "\n  -> BaseDir: {Base}" +
                    "\n  -> CurrentDir: {Current}" +
                    "\n  -> UserDataDir: {UserData}" +
                    "\n  -> Checked Engine/{Bin}, UserDataDir, system paths, and PATH.",
                    _enginePath, baseDir, currentDir, userDataDir, isWindows ? "stockfish.exe" : "stockfish");
                return false;
            }

            _logger.LogDebug("[StockfishService] Starting engine: {Path}", exePath);

            var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
            {
                SingleReader = false,
                SingleWriter = false
            });

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    channel.Writer.TryComplete();
                else
                    channel.Writer.TryWrite(e.Data);
            };
            process.ErrorDataReceived += (_, _) => { };
            process.Exited += OnProcessExited;

            var oldProcess = _process;
            _process = null;
            _stdin = null;
            KillAndDisposeProcess(oldProcess);

            _stdoutChannel = channel;
            _searchMayBeActive = false;

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            _process = process;
            _stdin = process.StandardInput;

            _logger.LogDebug("[StockfishService] UCI handshake in progress...");
            SendCommand("uci");
            if (!WaitForResponse(channel, "uciok", 3000))
            {
                _logger.LogCritical("[StockfishService] Engine did not respond with uciok (PID={PID})", TryGetProcessId(process));
                _process = null;
                _stdin = null;
                channel.Writer.TryComplete();
                KillAndDisposeProcess(process);
                return false;
            }

            var (startupMultiPv, startupThreads, startupHashMb, startupDepth, startupMoveTimeMs, startupTimeoutMs) =
                SendStartupUciOptions();
            var readyTimeoutMs = startupHashMb >= 512 ? 4000 : 3000;
            if (!WaitForResponse(channel, "readyok", readyTimeoutMs) || !IsProcessRunning(process))
            {
                _logger.LogCritical("[StockfishService] Engine did not respond with readyok (PID={PID})", TryGetProcessId(process));
                _process = null;
                _stdin = null;
                channel.Writer.TryComplete();
                KillAndDisposeProcess(process);
                return false;
            }

            if (_disposed)
            {
                _process = null;
                _stdin = null;
                channel.Writer.TryComplete();
                KillAndDisposeProcess(process);
                return false;
            }

            _startedAt = DateTime.UtcNow;
            _consecutiveRestartFailures = 0;
            _logger.LogInformation(
                "[StockfishService] Engine READY — PID={PID} | MultiPV={MultiPV} | Depth={Depth} | MoveTime={MoveTime}ms | Threads={Threads} | Hash={Hash}MB | Timeout={Timeout}ms | Restart#{Restart}",
                process.Id, startupMultiPv, startupDepth, startupMoveTimeMs, startupThreads, startupHashMb, startupTimeoutMs, _restartCount);
            return true;
        }
        catch (Exception ex)
        {
            _process = null;
            _stdin = null;
            KillAndDisposeProcess(process);
            _logger.LogCritical(ex,
                "[StockfishService] FAILED to start Stockfish engine (EnginePath='{Path}')",
                _enginePath);
            return false;
        }
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        if (_disposed) return;

        // Ignore stale exit events from an already-replaced process.
        var current = _process;
        if (sender is Process exitedProc && !ReferenceEquals(exitedProc, current))
            return;

        var uptime = _startedAt == default ? TimeSpan.Zero : DateTime.UtcNow - _startedAt;
        var exitCode = TryGetExitCode(sender as Process ?? current);

        _logger.LogCritical(
            "[StockfishService] Engine process DIED unexpectedly (ExitCode={ExitCode}, Uptime={Uptime:hh\\:mm\\:ss}, Restart#{Restart})",
            exitCode, uptime, _restartCount + 1);

        CancelActiveSearchAndCompleteOutput();
        ScheduleRestart($"process exited (code={exitCode})");
    }

    private void CancelActiveSearchAndCompleteOutput()
    {
        lock (_ctsLock)
        {
            try { _currentCts?.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        _stdoutChannel?.Writer.TryComplete();
    }

    internal void HandleProcessExitedForTest(object? sender) => OnProcessExited(sender, EventArgs.Empty);

    internal Task RestartNowAsync(string reason) => RunRestartAsync(reason);

    public void TryEnsureAlive() => TryScheduleLazyRestart();

    private void TryScheduleLazyRestart()
    {
        if (_disposed || _simulateAlive || _isRestarting)
            return;

        var lastTicks = Interlocked.Read(ref _lastRestartAttemptTicks);
        if (lastTicks > 0 && DateTime.UtcNow - new DateTime(lastTicks, DateTimeKind.Utc) < RestartCooldown)
            return;

        ScheduleRestart("engine unavailable on request");
    }

    private void ScheduleRestart(string reason)
    {
        if (_disposed) return;

        if (Interlocked.CompareExchange(ref _restartInProgress, 1, 0) != 0)
            return;

        _isRestarting = true;
        _ = Task.Run(() => RunRestartCoreAsync(reason));
    }

    private async Task RunRestartAsync(string reason)
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _restartInProgress, 1, 0) != 0)
            return;

        _isRestarting = true;
        await RunRestartCoreAsync(reason);
    }

    private async Task RunRestartCoreAsync(string reason)
    {
        var lockHeld = false;
        try
        {
            Interlocked.Exchange(ref _lastRestartAttemptTicks, DateTime.UtcNow.Ticks);
            Interlocked.Increment(ref _restartCount);

            if (_disposed) return;

            try
            {
                lockHeld = await _lock.WaitAsync(_restartLockTimeout, _disposeCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (!lockHeld)
            {
                _logger.LogCritical(
                    "[StockfishService] Timed out waiting for engine lock during restart ({Reason}) — force-killing wedged process",
                    reason);
                var stuck = _process;
                _process = null;
                _stdin = null;
                CancelActiveSearchAndCompleteOutput();
                KillAndDisposeProcess(stuck);

                // Killing the wedged process should unblock the lock holder; wait briefly to finish restarting now.
                var postKillWait = TimeSpan.FromMilliseconds(Math.Min(500, Math.Max(50, _restartLockTimeout.TotalMilliseconds)));
                try
                {
                    lockHeld = await _lock.WaitAsync(postKillWait, _disposeCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (!lockHeld)
                {
                    _consecutiveRestartFailures++;
                    return;
                }
            }

            for (int attempt = 1; attempt <= MaxRestartAttemptsPerEvent && !_disposed; attempt++)
            {
                var delay = ComputeRestartBackoff(_consecutiveRestartFailures);
                try
                {
                    if (_delayOverride != null)
                        await _delayOverride(delay, _disposeCts.Token);
                    else
                        await Task.Delay(delay, _disposeCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (_disposed) return;

                try
                {
                    if (StartProcess())
                    {
                        _consecutiveRestartFailures = 0;
                        return;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogCritical(ex, "[StockfishService] Restart attempt {Attempt} threw unexpectedly", attempt);
                }

                _consecutiveRestartFailures++;
                _logger.LogWarning(
                    "[StockfishService] Restart attempt {Attempt}/{Max} failed ({Reason}); backoff will apply",
                    attempt, MaxRestartAttemptsPerEvent, reason);
            }
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "[StockfishService] Unhandled error in restart loop ({Reason})", reason);
        }
        finally
        {
            if (lockHeld)
            {
                try { _lock.Release(); } catch (ObjectDisposedException) { }
            }
            // Always clear restarting flags so the service can never stay permanently wedged.
            _isRestarting = false;
            Interlocked.Exchange(ref _restartInProgress, 0);
            _logger.LogInformation("[StockfishService] Restart sequence finished ({Reason}) | Alive={Alive}", reason, IsAlive);
        }
    }

    internal (int MultiPv, int EffectiveThreads, int HashMb, int Depth, int MoveTimeMs, int TimeoutMs) SendStartupUciOptions()
    {
        int multiPv, effectiveThreads, hashMb, depth, moveTimeMs, timeoutMs, uciElo, skillLevel;
        bool limitStrength;
        lock (_optionsLock)
        {
            multiPv = _multiPv;
            effectiveThreads = _effectiveThreads;
            hashMb = _hashMb;
            depth = _depth;
            moveTimeMs = _moveTimeMs;
            timeoutMs = _timeoutMs;
            limitStrength = _limitStrength;
            uciElo = _uciElo;
            skillLevel = _skillLevel;
        }

        var startupCommands = BuildStartupOptionCommands(
            multiPv, effectiveThreads, hashMb, limitStrength, uciElo, skillLevel);
        foreach (var cmd in startupCommands)
        {
            SendCommand(cmd);
        }

        _activeMultiPv = multiPv;
        _activeThreads = effectiveThreads;
        _activeHashMb = hashMb;
        _activeLimitStrength = limitStrength;
        _activeUciElo = uciElo;
        _activeSkillLevel = skillLevel;

        return (multiPv, effectiveThreads, hashMb, depth, moveTimeMs, timeoutMs);
    }

    private void SendCommand(string cmd)
    {
        if (_commandSinkOverride != null)
        {
            _commandSinkOverride(cmd);
            return;
        }

        var stdin = _stdin;
        if (stdin == null)
            return;

        try
        {
            stdin.WriteLine(cmd);
            stdin.Flush();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[StockfishService] Failed to send command '{Cmd}'", cmd);
        }
    }

    private static bool WaitForResponse(Channel<string> channel, string token, int timeoutMs)
    {
        return WaitForResponseAsync(channel, token, timeoutMs).GetAwaiter().GetResult();
    }

    private static async Task<bool> WaitForResponseAsync(Channel<string> channel, string token, int timeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            while (await channel.Reader.WaitToReadAsync(cts.Token))
            {
                while (channel.Reader.TryRead(out var line))
                {
                    if (line.Contains(token, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }
        catch (OperationCanceledException)
        {
            // Handshake timeout elapsed
            return false;
        }
        catch (ChannelClosedException)
        {
            // Process exited during handshake
            return false;
        }
    }

    public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
        => AnalyzeAsync(fen, brilliantMode: false, bulletMode: false, ct);

    public Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
        => AnalyzeAsync(fen, brilliantMode, bulletMode: false, ct);

    public async Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, bool bulletMode, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
        {
            Interlocked.Increment(ref _totalCancelled);
            throw new OperationCanceledException(ct);
        }

        if (!IsAlive)
        {
            _logger.LogError(
                "[StockfishService] Engine NOT RUNNING — cannot analyze FEN: {Fen} | IsAlive={Alive} | RestartCount={Restart}",
                fen, IsAlive, _restartCount);
            TryScheduleLazyRestart();
            return null;
        }

        CancellationTokenSource myCts;
        try
        {
            myCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        }
        catch (ObjectDisposedException)
        {
            Interlocked.Increment(ref _totalCancelled);
            throw new OperationCanceledException(ct);
        }

        CancellationTokenSource? prevCts;
        CancellationToken linkedCt;

        lock (_ctsLock)
        {
            prevCts = _currentCts;
            _currentCts = myCts;
            linkedCt = myCts.Token;
        }

        if (prevCts != null)
        {
            try
            {
                prevCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by owning finally block
            }
        }

        try
        {
            await _lock.WaitAsync(linkedCt);
            try
            {
                linkedCt.ThrowIfCancellationRequested();
                return await AnalyzeInternalAsync(fen, brilliantMode: !bulletMode && brilliantMode, bulletMode, linkedCt);
            }
            finally
            {
                try { _lock.Release(); } catch (ObjectDisposedException) { }
            }
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _totalCancelled);
            throw;
        }
        finally
        {
            lock (_ctsLock)
            {
                if (ReferenceEquals(_currentCts, myCts))
                {
                    _currentCts = null;
                }
            }
            myCts.Dispose();
        }
    }

    public async Task<string?> AnalyzeThreatAsync(string fen, CancellationToken ct = default)
    {
        var flippedFen = FlipFenSideToMove(fen);
        if (flippedFen == null)
            return null;

        ct.ThrowIfCancellationRequested();

        if (!IsAlive)
        {
            TryScheduleLazyRestart();
            return null;
        }

        await _lock.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();

            var channel = _stdoutChannel;
            if (channel == null || (_stdin == null && _commandSinkOverride == null))
                return null;

            if (!await EnsureSearchStoppedAsync(channel))
                return null;

            SyncSearchUciOptions(
                targetMultiPv: ThreatSearchMultiPv,
                targetLimitStrength: false,
                targetUciElo: EngineOptions.MaxUciElo,
                targetSkillLevel: EngineOptions.MaxSkillLevel);

            var goCommand = BuildGoCommand(ThreatSearchDepth, ThreatSearchMoveTimeMs);
            var (moves, bestMoveToken, _, _) = await RunUciSearchAsync(
                channel, flippedFen, goCommand, ThreatSearchTimeoutMs, cancelDrainMs: 200, ct);

            var candidate = moves is { Count: > 0 } ? moves[0].Move : bestMoveToken;
            if (string.IsNullOrWhiteSpace(candidate) ||
                candidate.Equals("(none)", StringComparison.OrdinalIgnoreCase) ||
                candidate.Equals("0000", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return candidate;
        }
        finally
        {
            try { _lock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    public async Task<AnalysisResult> AnalyzePositionExactAsync(
        string fen,
        int depth,
        int multiPv = 3,
        CancellationToken ct = default)
    {
        if (!FenValidator.IsValidFen(fen))
            throw new ArgumentException("Invalid FEN string.", nameof(fen));

        ct.ThrowIfCancellationRequested();

        var clampedDepth = Math.Clamp(depth, EngineOptions.MinDepth, EngineOptions.MaxDepth);
        var clampedMultiPv = Math.Clamp(multiPv, EngineOptions.MinMultiPv, EngineOptions.MaxMultiPv);

        if (!IsAlive)
        {
            TryScheduleLazyRestart();
            return new AnalysisResult { Fen = fen };
        }

        await _lock.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();

            var channel = _stdoutChannel;
            if (channel == null || (_stdin == null && _commandSinkOverride == null))
                return new AnalysisResult { Fen = fen };

            if (!await EnsureSearchStoppedAsync(channel))
                return new AnalysisResult { Fen = fen };

            // Exact-depth review uses objective full-strength search at the requested MultiPV
            // without mutating stored user preferences or flushing Hash.
            SyncSearchUciOptions(
                targetMultiPv: clampedMultiPv,
                targetLimitStrength: false,
                targetUciElo: EngineOptions.MaxUciElo,
                targetSkillLevel: EngineOptions.MaxSkillLevel);

            var goCommand = BuildGoCommand(clampedDepth, moveTimeMs: 0);
            var timeoutMs = ComputeExactDepthTimeoutMs(clampedDepth);
            var (moves, _, _, _) = await RunUciSearchAsync(
                channel, fen, goCommand, timeoutMs, cancelDrainMs: 300, ct);

            if (moves == null || moves.Count == 0)
                return new AnalysisResult { Fen = fen };

            var ordered = moves.Take(clampedMultiPv).Select(m => m.Clone()).ToList();
            if (ChessBoard.TryParseFen(fen, out var board))
            {
                foreach (var m in ordered)
                {
                    m.San = board.ToSan(m.Move);
                }
            }

            var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var activeColor = parts.Length > 1 ? parts[1] : "w";
            var evalWhiteCp = activeColor == "b" ? -ordered[0].Score : ordered[0].Score;

            return new AnalysisResult
            {
                Fen = fen,
                BestMoves = ordered,
                Evaluation = evalWhiteCp,
                Classification = "Unknown"
            };
        }
        finally
        {
            try { _lock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private void SyncSearchUciOptions(int targetMultiPv, bool targetLimitStrength, int targetUciElo, int targetSkillLevel)
    {
        var cmds = BuildOptionCommands(
            _activeThreads, _activeThreads,
            _activeHashMb, _activeHashMb,
            _activeMultiPv, targetMultiPv,
            _activeLimitStrength, targetLimitStrength,
            _activeUciElo, targetUciElo,
            _activeSkillLevel, targetSkillLevel);

        foreach (var cmd in cmds)
        {
            SendCommand(cmd);
        }

        _activeMultiPv = targetMultiPv;
        _activeLimitStrength = targetLimitStrength;
        if (targetLimitStrength)
            _activeUciElo = Math.Clamp(targetUciElo, EngineOptions.MinUciElo, EngineOptions.MaxUciElo);
        _activeSkillLevel = Math.Clamp(targetSkillLevel, EngineOptions.MinSkillLevel, EngineOptions.MaxSkillLevel);
    }

    private async Task<bool> EnsureSearchStoppedAsync(Channel<string> channel)
    {
        if (!_searchMayBeActive || channel.Reader.Completion.IsCompleted)
            return true;

        SendCommand("stop");
        if (await DrainUntilBestMoveAsync(channel, 500))
        {
            _searchMayBeActive = false;
            return true;
        }

        if (!channel.Reader.Completion.IsCompleted)
        {
            Interlocked.Increment(ref _totalErrors);
            _logger.LogWarning("[StockfishService] Engine failed to stop previous search — scheduling restart");
            ScheduleRestart("previous search unresponsive to stop");
            return false;
        }

        _searchMayBeActive = false;
        return true;
    }

    private async Task<List<MoveInfo>?> AnalyzeInternalAsync(string fen, bool brilliantMode, bool bulletMode, CancellationToken ct)
    {
        if (!FenValidator.IsValidFen(fen))
        {
            _logger.LogWarning("[StockfishService] Refusing illegal FEN before sending to Stockfish: {Fen}", fen);
            return null;
        }

        var channel = _stdoutChannel;
        if (channel == null || (_stdin == null && _commandSinkOverride == null))
        {
            _logger.LogError("[StockfishService] Streams/channel not initialized");
            return null;
        }

        var sw = Stopwatch.StartNew();
        var searchParams = ResolveSearchParameters(brilliantMode, bulletMode);

        bool desiredLimitStrength;
        int desiredUciElo, desiredSkillLevel;
        lock (_optionsLock)
        {
            desiredLimitStrength = _limitStrength;
            desiredUciElo = _uciElo;
            desiredSkillLevel = _skillLevel;
        }

        try
        {
            if (!await EnsureSearchStoppedAsync(channel))
                return null;

            SyncSearchUciOptions(
                searchParams.MultiPv,
                desiredLimitStrength,
                desiredUciElo,
                desiredSkillLevel);

            var goCommand = BuildGoCommand(searchParams.Depth, searchParams.MoveTimeMs);
            _logger.LogDebug(
                "[StockfishService] Search started | Bullet={Bullet} | Brilliant={Brilliant} | MultiPV={MultiPV} | FEN: {Fen} | Cmd: {Cmd} | Timeout={Timeout}ms",
                bulletMode, brilliantMode, searchParams.MultiPv, fen, goCommand, searchParams.TimeoutMs);

            var cancelDrainMs = bulletMode ? 250 : 350;
            var (ordered, _, timedOut, channelClosed) = await RunUciSearchAsync(
                channel, fen, goCommand, searchParams.TimeoutMs, cancelDrainMs, ct);

            if (channelClosed && !_disposed && !_simulateAlive)
            {
                _logger.LogError("[StockfishService] Engine stdout closed mid-analysis for FEN: {Fen}", fen);
                ScheduleRestart("stdout closed mid-analysis");
            }

            if (channelClosed && !timedOut && (ordered == null || ordered.Count == 0))
            {
                Interlocked.Increment(ref _totalErrors);
                return null;
            }

            if (ordered == null || ordered.Count == 0)
            {
                Interlocked.Increment(ref _totalErrors);
                _logger.LogWarning(
                    "[StockfishService] No results returned for FEN: {Fen} | Elapsed={Elapsed}ms | Alive={Alive}",
                    fen, sw.ElapsedMilliseconds, IsAlive);
                return null;
            }

            Interlocked.Increment(ref _totalAnalyzed);

            _logger.LogDebug(
                "[StockfishService] Analysis complete | Elapsed={Elapsed}ms | PVs={Count} | Best={Move} ({Score}cp, d{Depth})",
                sw.ElapsedMilliseconds, ordered.Count, ordered[0].Move, ordered[0].Score, ordered[0].Depth);

            return ordered;
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("[StockfishService] Analysis cancelled for FEN: {Fen} after {Elapsed}ms", fen, sw.ElapsedMilliseconds);
            throw;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _totalErrors);
            _logger.LogError(ex,
                "[StockfishService] Unexpected error during analysis | FEN: {Fen} | Elapsed={Elapsed}ms",
                fen, sw.ElapsedMilliseconds);
            return null;
        }
    }

    private async Task<(List<MoveInfo>? Moves, string? BestMoveToken, bool TimedOut, bool ChannelClosed)> RunUciSearchAsync(
        Channel<string> channel,
        string fen,
        string goCommand,
        int timeoutMs,
        int cancelDrainMs,
        CancellationToken ct)
    {
        // Sync with isready and discard any leftover info/bestmove lines before starting search.
        SendCommand("isready");
        var ready = _waitReadyOverride != null
            ? await _waitReadyOverride(1000, ct)
            : await WaitForReadyOkAsync(channel, 1000, ct);
        ct.ThrowIfCancellationRequested();
        if (!ready)
        {
            _logger.LogWarning("[StockfishService] Engine did not respond readyok for FEN: {Fen}", fen);
            if (!channel.Reader.Completion.IsCompleted && IsProcessRunning(_process))
            {
                ScheduleRestart("readyok timeout while process running");
            }
            return (null, null, false, channel.Reader.Completion.IsCompleted);
        }

        _searchMayBeActive = true;
        SendCommand($"position fen {fen}");
        SendCommand(goCommand);

        var results = new Dictionary<int, MoveInfo>();
        string? bestMoveToken = null;
        using var timeoutCts = new CancellationTokenSource(timeoutMs);
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        var timedOut = false;
        var searchDone = false;

        try
        {
            while (!searchDone && await channel.Reader.WaitToReadAsync(readCts.Token))
            {
                while (channel.Reader.TryRead(out var line))
                {
                    if (line.StartsWith("bestmove", StringComparison.Ordinal))
                    {
                        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (tokens.Length >= 2)
                            bestMoveToken = tokens[1];
                        searchDone = true;
                        _searchMayBeActive = false;
                        break;
                    }

                    if (UciParser.TryParseInfoLine(line, out var pvNum, out var moveInfo))
                    {
                        if (!results.TryGetValue(pvNum, out var existing) || moveInfo.Depth >= existing.Depth)
                        {
                            results[pvNum] = moveInfo;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (!channel.Reader.Completion.IsCompleted)
            {
                SendCommand("stop");
                _searchMayBeActive = !await DrainUntilBestMoveAsync(channel, cancelDrainMs);
            }
            else
            {
                _searchMayBeActive = false;
            }
            throw new OperationCanceledException(ct);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            timedOut = true;
            _logger.LogWarning(
                "[StockfishService] Search timeout reached ({Timeout}ms) for FEN: {Fen} | Partial PVs: {Count}",
                timeoutMs, fen, results.Count);
            if (!channel.Reader.Completion.IsCompleted)
            {
                SendCommand("stop");
                _searchMayBeActive = !await DrainUntilBestMoveAsync(channel, 500);
            }
            else
            {
                _searchMayBeActive = false;
            }
        }

        if (ct.IsCancellationRequested)
        {
            if (!channel.Reader.Completion.IsCompleted)
            {
                SendCommand("stop");
                _searchMayBeActive = !await DrainUntilBestMoveAsync(channel, cancelDrainMs);
            }
            else
            {
                _searchMayBeActive = false;
            }
            throw new OperationCanceledException(ct);
        }

        var channelClosed = !searchDone && !timedOut && channel.Reader.Completion.IsCompleted;
        if (channelClosed)
        {
            _searchMayBeActive = false;
        }
        var ordered = results.Count > 0
            ? results.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList()
            : null;

        return (ordered, bestMoveToken, timedOut, channelClosed);
    }

    private static async Task<bool> WaitForReadyOkAsync(Channel<string> channel, int timeoutMs, CancellationToken ct)
    {
        using var readyTimeoutCts = new CancellationTokenSource(timeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, readyTimeoutCts.Token);

        try
        {
            while (await channel.Reader.WaitToReadAsync(linkedCts.Token))
            {
                while (channel.Reader.TryRead(out var line))
                {
                    if (line.StartsWith("readyok", StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (ChannelClosedException)
        {
            return false;
        }
    }

    private static async Task<bool> DrainUntilBestMoveAsync(Channel<string> channel, int maxMs)
    {
        using var drainCts = new CancellationTokenSource(maxMs);
        try
        {
            while (await channel.Reader.WaitToReadAsync(drainCts.Token))
            {
                while (channel.Reader.TryRead(out var line))
                {
                    if (line.StartsWith("bestmove", StringComparison.Ordinal))
                        return true;
                }
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            // Drain timeout elapsed
            return false;
        }
        catch (ChannelClosedException)
        {
            // Process exited
            return true;
        }
    }

    public async Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();

        var clamped = options.Clamp();
        var logicalCores = Math.Max(1, _logicalCoresOverride ?? Environment.ProcessorCount);
        var effectiveThreads = EngineOptions.ClampThreadsForHardware(clamped.Threads, logicalCores);
        var effectiveTimeoutMs = string.Equals(clamped.Preset, EngineOptions.PresetBullet, StringComparison.Ordinal)
            ? ComputeBulletTimeoutMs(clamped.MoveTimeMs)
            : clamped.ComputeEffectiveTimeoutMs(_baseTimeoutMs);

        if (clamped.Threads != effectiveThreads)
        {
            _logger.LogInformation(
                "[StockfishService] Clamping requested Threads={Requested} to hardware LogicalCores={Cores}",
                clamped.Threads, logicalCores);
        }

        // Cancel any in-flight search so updated engine options take effect promptly.
        CancellationTokenSource? inFlightCts;
        lock (_ctsLock)
        {
            inFlightCts = _currentCts;
        }

        if (inFlightCts != null)
        {
            try
            {
                inFlightCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already completed and disposed.
            }
        }

        await _lock.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();

            lock (_optionsLock)
            {
                _preset = clamped.Preset;
                _threads = clamped.Threads;
                _effectiveThreads = effectiveThreads;
                _hashMb = clamped.HashMb;
                _depth = clamped.Depth;
                _moveTimeMs = clamped.MoveTimeMs;
                _multiPv = clamped.MultiPv;
                _timeoutMs = effectiveTimeoutMs;
                _skillProfile = clamped.SkillProfile;
                _limitStrength = clamped.LimitStrength;
                _uciElo = clamped.UciElo;
                _skillLevel = clamped.SkillLevel;
            }

            var hashChanged = clamped.HashMb != _activeHashMb;
            var uciCommands = BuildOptionCommands(
                _activeThreads, effectiveThreads,
                _activeHashMb, clamped.HashMb,
                _activeMultiPv, clamped.MultiPv,
                _activeLimitStrength, clamped.LimitStrength,
                _activeUciElo, clamped.UciElo,
                _activeSkillLevel, clamped.SkillLevel);

            if (uciCommands.Count > 0 && (IsAlive || _commandSinkOverride != null))
            {
                foreach (var cmd in uciCommands)
                {
                    SendCommand(cmd);
                }

                _activeThreads = effectiveThreads;
                _activeHashMb = clamped.HashMb;
                _activeMultiPv = clamped.MultiPv;
                _activeLimitStrength = clamped.LimitStrength;
                if (clamped.LimitStrength)
                    _activeUciElo = clamped.UciElo;
                _activeSkillLevel = clamped.SkillLevel;

                SendCommand("isready");
                var readyTimeoutMs = ComputeReadyOkTimeoutMs(clamped.HashMb, hashChanged);
                var ready = await WaitForAppliedOptionsReadyAsync(readyTimeoutMs, ct);
                if (!ready)
                {
                    _logger.LogWarning(
                        "[StockfishService] Engine did not reply readyok within {Timeout}ms after applying options",
                        readyTimeoutMs);
                    if (!_disposed && !_simulateAlive && IsProcessRunning(_process))
                    {
                        ScheduleRestart("readyok timeout after applying options");
                    }
                }
            }

            _logger.LogInformation(
                "[StockfishService] Active engine options updated | Preset={Preset} | Threads={Threads} (Effective={EffThreads}) | Hash={Hash}MB | Depth={Depth} | MoveTime={MoveTime}ms | MultiPV={MultiPV} | Skill={Skill} (Limit={Limit}, Elo={Elo}, Level={Level}) | Timeout={Timeout}ms | UciSent={UciCount}",
                clamped.Preset, clamped.Threads, effectiveThreads, clamped.HashMb,
                clamped.Depth, clamped.MoveTimeMs, clamped.MultiPv,
                clamped.SkillProfile, clamped.LimitStrength, clamped.UciElo, clamped.SkillLevel,
                effectiveTimeoutMs, uciCommands.Count);
        }
        finally
        {
            try { _lock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private Task<bool> WaitForAppliedOptionsReadyAsync(int timeoutMs, CancellationToken ct)
    {
        if (_waitReadyOverride != null)
            return _waitReadyOverride(timeoutMs, ct);

        var channel = _stdoutChannel;
        if (channel == null)
            return Task.FromResult(true);

        return WaitForReadyOkAsync(channel, timeoutMs, ct);
    }

    public EngineOptions GetActiveOptions()
    {
        lock (_optionsLock)
        {
            return new EngineOptions(
                Preset: _preset,
                Threads: _threads,
                HashMb: _hashMb,
                Depth: _depth,
                MoveTimeMs: _moveTimeMs,
                MultiPv: _multiPv,
                SkillProfile: _skillProfile,
                LimitStrength: _limitStrength,
                UciElo: _uciElo,
                SkillLevel: _skillLevel);
        }
    }

    public object GetDiagnostics()
    {
        string preset, skillProfile;
        int multiPv, depth, moveTimeMs, threads, effectiveThreads, hashMb, timeoutMs, uciElo, skillLevel;
        bool limitStrength;
        lock (_optionsLock)
        {
            preset = _preset;
            multiPv = _multiPv;
            depth = _depth;
            moveTimeMs = _moveTimeMs;
            threads = _threads;
            effectiveThreads = _effectiveThreads;
            hashMb = _hashMb;
            timeoutMs = _timeoutMs;
            skillProfile = _skillProfile;
            limitStrength = _limitStrength;
            uciElo = _uciElo;
            skillLevel = _skillLevel;
        }

        var logicalCores = Math.Max(1, _logicalCoresOverride ?? Environment.ProcessorCount);
        var brilliantParams = ResolveSearchParameters(brilliantMode: true);

        return new
        {
            alive = IsAlive,
            restarting = IsRestarting,
            pid = TryGetProcessId(_process),
            uptime = _startedAt == default ? "00:00:00" : (DateTime.UtcNow - _startedAt).ToString(@"hh\:mm\:ss"),
            restartCount = _restartCount,
            stats = new
            {
                analyzed = _totalAnalyzed,
                errors = _totalErrors,
                cancelled = _totalCancelled,
            },
            config = new
            {
                preset,
                multiPv,
                depth,
                moveTimeMs,
                brilliantMultiPv = brilliantParams.MultiPv,
                brilliantDepth = brilliantParams.Depth,
                brilliantMoveTimeMs = brilliantParams.MoveTimeMs,
                brilliantTimeoutMs = brilliantParams.TimeoutMs,
                threads,
                effectiveThreads,
                logicalCores,
                hashMb,
                timeoutMs,
                skillProfile,
                limitStrength,
                uciElo,
                skillLevel
            }
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _logger.LogInformation(
            "[StockfishService] Shutting down — Analyzed={Analyzed} | Errors={Errors} | Cancelled={Cancelled} | Restarts={Restarts}",
            _totalAnalyzed, _totalErrors, _totalCancelled, _restartCount);

        lock (_ctsLock)
        {
            try { _currentCts?.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        try { _disposeCts.Cancel(); } catch (ObjectDisposedException) { }
        _stdoutChannel?.Writer.TryComplete();

        try
        {
            SendCommand("quit");
            var proc = _process;
            _process = null;
            _stdin = null;
            if (proc != null)
            {
                proc.Exited -= OnProcessExited;
                try { proc.WaitForExit(2000); } catch { }
                KillAndDisposeProcess(proc);
            }
        }
        catch
        {
            // Ignore shutdown errors
        }

        try { _disposeCts.Dispose(); } catch { }
        _lock.Dispose();
        GC.SuppressFinalize(this);
    }
}
