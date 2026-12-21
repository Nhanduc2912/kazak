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
    private readonly IConfiguration _config;
    private readonly ILogger<StockfishService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly object _ctsLock = new();
    private CancellationTokenSource? _currentCts;

    private Process? _process;
    private StreamWriter? _stdin;
    private Channel<string>? _stdoutChannel;
    private volatile bool _disposed;
    private volatile bool _isRestarting;

    private int _restartCount;
    private int _totalAnalyzed;
    private int _totalErrors;
    private int _totalCancelled;
    private DateTime _startedAt;

    private readonly int _multiPv;
    private readonly int _depth;
    private readonly int _moveTimeMs;
    private readonly int _threads;
    private readonly int _hashMb;
    private readonly int _timeoutMs;
    private readonly int _brilliantMultiPv;
    private readonly int _brilliantDepth;
    private readonly int _brilliantMoveTimeMs;
    private readonly int _brilliantTimeoutMs;
    private readonly string _enginePath;
    private int _activeMultiPv;

    public bool IsAlive => _process is { HasExited: false } && !_isRestarting && !_disposed;
    public bool IsRestarting => _isRestarting;

    public StockfishService(IConfiguration config, ILogger<StockfishService> logger)
    {
        _config = config;
        _logger = logger;

        _multiPv = config.GetValue("Stockfish:MultiPV", 3);
        _depth = config.GetValue("Stockfish:Depth", 12);
        _moveTimeMs = config.GetValue("Stockfish:MoveTimeMs", 600);
        _threads = config.GetValue("Stockfish:Threads", 4);
        _hashMb = config.GetValue("Stockfish:HashMB", 256);
        _timeoutMs = config.GetValue("Stockfish:TimeoutMs", 5000);
        _brilliantMultiPv = config.GetValue("Stockfish:BrilliantMultiPV", Math.Max(_multiPv, 5));
        _brilliantDepth = config.GetValue("Stockfish:BrilliantDepth", Math.Max(_depth + 4, 16));
        _brilliantMoveTimeMs = config.GetValue("Stockfish:BrilliantMoveTimeMs", Math.Max(_moveTimeMs * 3, 1800));
        _brilliantTimeoutMs = config.GetValue("Stockfish:BrilliantTimeoutMs", Math.Max(_timeoutMs, 10000));
        _enginePath = config.GetValue("Stockfish:EnginePath", "") ?? string.Empty;
        _activeMultiPv = _multiPv;

        _logger.LogInformation(
            "[StockfishService] Initializing with config -> MultiPV={MultiPV} (Brilliant={BMultiPV}) | Depth={Depth} (Brilliant={BDepth}) | MoveTime={MoveTime}ms (Brilliant={BMoveTime}ms) | Threads={Threads} | Hash={Hash}MB | Timeout={Timeout}ms",
            _multiPv, _brilliantMultiPv, _depth, _brilliantDepth, _moveTimeMs, _brilliantMoveTimeMs, _threads, _hashMb, _timeoutMs);

        StartProcess();
    }

    public readonly record struct SearchParameters(int MultiPv, int Depth, int MoveTimeMs, int TimeoutMs);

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

    internal SearchParameters ResolveSearchParameters(bool brilliantMode) => ComputeSearchParameters(
        _multiPv, _depth, _moveTimeMs, _timeoutMs,
        brilliantMode,
        _brilliantMultiPv, _brilliantDepth, _brilliantMoveTimeMs, _brilliantTimeoutMs);

    public static string BuildGoCommand(int depth, int moveTimeMs)
        => UciParser.BuildGoCommand(depth, moveTimeMs);

    public static string? ResolveEnginePath(
        string? configuredPath,
        string baseDirectory,
        string currentDirectory,
        bool isWindows,
        Func<string, bool> fileExists,
        string? pathEnv)
    {
        var candidates = new List<string>();
        var brainBackendDir = CombinePath(currentDirectory, "brain-backend", isWindows);

        void AddRelativeCandidates(string relPath)
        {
            if (string.IsNullOrWhiteSpace(relPath))
                return;

            if (Path.IsPathRooted(relPath))
            {
                candidates.Add(relPath);
                return;
            }

            if (!string.IsNullOrWhiteSpace(baseDirectory))
                candidates.Add(CombinePath(baseDirectory, relPath, isWindows));

            if (!string.IsNullOrWhiteSpace(currentDirectory))
            {
                candidates.Add(CombinePath(currentDirectory, relPath, isWindows));
                candidates.Add(CombinePath(brainBackendDir, relPath, isWindows));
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

    private void StartProcess()
    {
        try
        {
            var isWindows = OperatingSystem.IsWindows();
            var baseDir = AppContext.BaseDirectory;
            var currentDir = Directory.GetCurrentDirectory();
            var pathEnv = Environment.GetEnvironmentVariable("PATH");

            var exePath = ResolveEnginePath(_enginePath, baseDir, currentDir, isWindows, File.Exists, pathEnv);
            if (exePath == null)
            {
                _logger.LogCritical(
                    "[StockfishService] Engine binary NOT FOUND." +
                    "\n  -> ConfiguredPath: '{Configured}'" +
                    "\n  -> BaseDir: {Base}" +
                    "\n  -> CurrentDir: {Current}" +
                    "\n  -> Checked Engine/{Bin}, system paths, and PATH.",
                    _enginePath, baseDir, currentDir, isWindows ? "stockfish.exe" : "stockfish");
                return;
            }

            _logger.LogDebug("[StockfishService] Starting engine: {Path}", exePath);

            var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
            {
                SingleReader = false,
                SingleWriter = false
            });
            _stdoutChannel = channel;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    channel.Writer.TryComplete();
                else
                    channel.Writer.TryWrite(e.Data);
            };
            process.ErrorDataReceived += (_, _) => { };
            process.Exited += OnProcessExited;

            if (_process != null)
            {
                var oldProcess = _process;
                _process = null;
                oldProcess.Exited -= OnProcessExited;
                try { oldProcess.Dispose(); } catch { /* ignore */ }
            }

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            _process = process;
            _stdin = process.StandardInput;
            _startedAt = DateTime.UtcNow;

            _logger.LogDebug("[StockfishService] UCI handshake in progress...");
            SendCommand("uci");
            WaitForResponse(channel, "uciok", 3000);
            SendCommand($"setoption name MultiPV value {_multiPv}");
            _activeMultiPv = _multiPv;
            SendCommand($"setoption name Threads value {_threads}");
            SendCommand($"setoption name Hash value {_hashMb}");
            SendCommand("isready");
            WaitForResponse(channel, "readyok", 3000);

            _logger.LogInformation(
                "[StockfishService] Engine READY — PID={PID} | MultiPV={MultiPV} | Depth={Depth} | MoveTime={MoveTime}ms | Threads={Threads} | Hash={Hash}MB | Timeout={Timeout}ms | Restart#{Restart}",
                process.Id, _multiPv, _depth, _moveTimeMs, _threads, _hashMb, _timeoutMs, _restartCount);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex,
                "[StockfishService] FAILED to start Stockfish engine (EnginePath='{Path}')",
                _enginePath);
        }
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        if (_disposed) return;

        var uptime = DateTime.UtcNow - _startedAt;
        _restartCount++;
        _isRestarting = true;

        lock (_ctsLock)
        {
            _currentCts?.Cancel();
        }
        _stdoutChannel?.Writer.TryComplete();

        _logger.LogCritical(
            "[StockfishService] Engine process DIED unexpectedly (ExitCode={ExitCode}, Uptime={Uptime:hh\\:mm\\:ss}, Restart#{Restart})",
            _process?.ExitCode, uptime, _restartCount);

        try
        {
            _lock.Wait();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (_disposed) return;
            Thread.Sleep(500);
            if (_disposed) return;
            StartProcess();
        }
        finally
        {
            _isRestarting = false;
            try { _lock.Release(); } catch (ObjectDisposedException) { }
            _logger.LogInformation("[StockfishService] Lock released after restart attempt");
        }
    }

    private void SendCommand(string cmd)
    {
        try
        {
            _stdin?.WriteLine(cmd);
            _stdin?.Flush();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[StockfishService] Failed to send command '{Cmd}'", cmd);
        }
    }

    private static void WaitForResponse(Channel<string> channel, string token, int timeoutMs)
    {
        WaitForResponseAsync(channel, token, timeoutMs).GetAwaiter().GetResult();
    }

    private static async Task WaitForResponseAsync(Channel<string> channel, string token, int timeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            while (await channel.Reader.WaitToReadAsync(cts.Token))
            {
                while (channel.Reader.TryRead(out var line))
                {
                    if (line.Contains(token, StringComparison.Ordinal))
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Handshake timeout elapsed
        }
        catch (ChannelClosedException)
        {
            // Process exited during handshake
        }
    }

    public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
        => AnalyzeAsync(fen, brilliantMode: false, ct);

    public async Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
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
                return await AnalyzeInternalAsync(fen, brilliantMode, linkedCt);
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

    private async Task<List<MoveInfo>?> AnalyzeInternalAsync(string fen, bool brilliantMode, CancellationToken ct)
    {
        var channel = _stdoutChannel;
        var stdin = _stdin;
        if (channel == null || stdin == null)
        {
            _logger.LogError("[StockfishService] Streams/channel not initialized");
            return null;
        }

        var sw = Stopwatch.StartNew();
        var searchParams = ResolveSearchParameters(brilliantMode);

        try
        {
            if (_activeMultiPv != searchParams.MultiPv)
            {
                SendCommand($"setoption name MultiPV value {searchParams.MultiPv}");
                _activeMultiPv = searchParams.MultiPv;
            }

            // Sync with isready and discard any leftover info/bestmove lines before starting search
            SendCommand("isready");
            var ready = await WaitForReadyOkAsync(channel, 1000, ct);
            ct.ThrowIfCancellationRequested();
            if (!ready)
            {
                _logger.LogWarning("[StockfishService] Engine did not respond readyok for FEN: {Fen}", fen);
                return null;
            }

            var goCommand = BuildGoCommand(searchParams.Depth, searchParams.MoveTimeMs);
            SendCommand($"position fen {fen}");
            SendCommand(goCommand);

            _logger.LogDebug(
                "[StockfishService] Search started | Brilliant={Brilliant} | MultiPV={MultiPV} | FEN: {Fen} | Cmd: {Cmd} | Timeout={Timeout}ms",
                brilliantMode, searchParams.MultiPv, fen, goCommand, searchParams.TimeoutMs);

            var results = new Dictionary<int, MoveInfo>();
            using var timeoutCts = new CancellationTokenSource(searchParams.TimeoutMs);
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
                            searchDone = true;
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
                SendCommand("stop");
                await DrainUntilBestMoveAsync(channel, 300);
                _logger.LogDebug("[StockfishService] Analysis cancelled for FEN: {Fen} after {Elapsed}ms", fen, sw.ElapsedMilliseconds);
                throw new OperationCanceledException(ct);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
            {
                timedOut = true;
                _logger.LogWarning(
                    "[StockfishService] Search timeout reached ({Timeout}ms) for FEN: {Fen} | Partial PVs: {Count}",
                    searchParams.TimeoutMs, fen, results.Count);
                SendCommand("stop");
                await DrainUntilBestMoveAsync(channel, 500);
            }

            if (ct.IsCancellationRequested)
            {
                SendCommand("stop");
                await DrainUntilBestMoveAsync(channel, 300);
                throw new OperationCanceledException(ct);
            }

            if (!searchDone && !timedOut && channel.Reader.Completion.IsCompleted)
            {
                Interlocked.Increment(ref _totalErrors);
                _logger.LogError("[StockfishService] Engine stdout closed mid-analysis for FEN: {Fen}", fen);
                return null;
            }

            if (results.Count == 0)
            {
                Interlocked.Increment(ref _totalErrors);
                _logger.LogWarning(
                    "[StockfishService] No results returned for FEN: {Fen} | Elapsed={Elapsed}ms | Alive={Alive}",
                    fen, sw.ElapsedMilliseconds, IsAlive);
                return null;
            }

            Interlocked.Increment(ref _totalAnalyzed);
            var ordered = results.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();

            _logger.LogDebug(
                "[StockfishService] Analysis complete | Elapsed={Elapsed}ms | PVs={Count} | Best={Move} ({Score}cp, d{Depth})",
                sw.ElapsedMilliseconds, ordered.Count, ordered[0].Move, ordered[0].Score, ordered[0].Depth);

            return ordered;
        }
        catch (OperationCanceledException)
        {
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

    private static async Task DrainUntilBestMoveAsync(Channel<string> channel, int maxMs)
    {
        using var drainCts = new CancellationTokenSource(maxMs);
        try
        {
            while (await channel.Reader.WaitToReadAsync(drainCts.Token))
            {
                while (channel.Reader.TryRead(out var line))
                {
                    if (line.StartsWith("bestmove", StringComparison.Ordinal))
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Drain timeout elapsed
        }
        catch (ChannelClosedException)
        {
            // Process exited
        }
    }

    public object GetDiagnostics() => new
    {
        alive = IsAlive,
        restarting = IsRestarting,
        pid = _process?.Id,
        uptime = (DateTime.UtcNow - _startedAt).ToString(@"hh\:mm\:ss"),
        restartCount = _restartCount,
        stats = new
        {
            analyzed = _totalAnalyzed,
            errors = _totalErrors,
            cancelled = _totalCancelled,
        },
        config = new
        {
            multiPv = _multiPv,
            depth = _depth,
            moveTimeMs = _moveTimeMs,
            brilliantMultiPv = _brilliantMultiPv,
            brilliantDepth = _brilliantDepth,
            brilliantMoveTimeMs = _brilliantMoveTimeMs,
            brilliantTimeoutMs = _brilliantTimeoutMs,
            threads = _threads,
            hashMb = _hashMb,
            timeoutMs = _timeoutMs,
        }
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _logger.LogInformation(
            "[StockfishService] Shutting down — Analyzed={Analyzed} | Errors={Errors} | Cancelled={Cancelled} | Restarts={Restarts}",
            _totalAnalyzed, _totalErrors, _totalCancelled, _restartCount);

        lock (_ctsLock)
        {
            _currentCts?.Cancel();
        }
        _stdoutChannel?.Writer.TryComplete();

        try
        {
            SendCommand("quit");
            _process?.WaitForExit(2000);
            if (_process is { HasExited: false })
            {
                _process.Kill();
            }
            _process?.Dispose();
        }
        catch
        {
            // Ignore shutdown errors
        }

        _lock.Dispose();
        GC.SuppressFinalize(this);
    }
}
