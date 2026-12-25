using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Thread-safe singleton holding analysis metrics, latest result, previous evaluation score,
/// and active in-flight cancellation tracking (replacing static fields on AnalysisController).
/// </summary>
public class AnalysisStateService
{
    public const string ClientHeaderName = "X-Kazak-Client";
    public const string ExtensionClientValue = "extension";
    public const string ExtensionVersionHeaderName = "X-Kazak-Extension-Version";
    public const int MaxExtensionVersionLength = 32;
    public const string StartingPositionKey = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w";
    public static readonly TimeSpan ExtensionConnectedWindow = TimeSpan.FromSeconds(10);

    private readonly object _stateLock = new();
    private readonly object _ctsLock = new();
    private readonly TimeProvider _timeProvider;

    private long _currentGeneration;
    private CancellationTokenSource? _activeCts;
    private readonly Dictionary<long, CancellationTokenSource> _activeCtsByGeneration = new();
    private int? _lastScore;
    private OpeningInfo? _currentOpening;
    private AnalysisResult? _latestResult;
    private DateTime? _extensionLastSeenUtc;
    private string? _extensionVersion;

    private int _totalRequests;
    private int _cacheHits;
    private int _analysisOk;
    private int _analysisFailed;
    private int _cancelled;

    public AnalysisStateService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        ServiceStart = _timeProvider.GetUtcNow().UtcDateTime;
    }

    public DateTime ServiceStart { get; }

    public int TotalRequests => Volatile.Read(ref _totalRequests);
    public int CacheHits => Volatile.Read(ref _cacheHits);
    public int AnalysisOk => Volatile.Read(ref _analysisOk);
    public int AnalysisFailed => Volatile.Read(ref _analysisFailed);
    public int Cancelled => Volatile.Read(ref _cancelled);

    public int? LastScore
    {
        get { lock (_stateLock) return _lastScore; }
    }

    public OpeningInfo? CurrentOpening
    {
        get { lock (_stateLock) return _currentOpening?.Clone(); }
    }

    public int IncrementTotalRequests() => Interlocked.Increment(ref _totalRequests);
    public int IncrementCacheHits() => Interlocked.Increment(ref _cacheHits);
    public int IncrementAnalysisOk() => Interlocked.Increment(ref _analysisOk);
    public int IncrementAnalysisFailed() => Interlocked.Increment(ref _analysisFailed);
    public int IncrementCancelled() => Interlocked.Increment(ref _cancelled);

    /// <summary>
    /// Cancels any previous active CTS, creates a new linked CTS,
    /// and returns the monotonic generation ID paired with the new cancellation token.
    /// </summary>
    public (long generationId, CancellationToken token) BeginNewAnalysis(CancellationToken requestAborted)
    {
        var newCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        CancellationTokenSource? previousCts;
        long generationId;
        CancellationToken token;

        lock (_ctsLock)
        {
            previousCts = _activeCts;
            _activeCts = newCts;
            token = newCts.Token;
            lock (_stateLock)
            {
                generationId = ++_currentGeneration;
            }
            _activeCtsByGeneration[generationId] = newCts;
        }

        if (previousCts != null)
        {
            try
            {
                previousCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by owning EndAnalysis
            }
        }

        return (generationId, token);
    }

    /// <summary>
    /// Disposes the CTS owned by a completed or cancelled analysis request once it is no longer in use.
    /// </summary>
    public void EndAnalysis(long generationId)
    {
        CancellationTokenSource? cts;
        lock (_ctsLock)
        {
            if (_activeCtsByGeneration.Remove(generationId, out cts) &&
                ReferenceEquals(_activeCts, cts))
            {
                _activeCts = null;
            }
        }

        cts?.Dispose();
    }

    /// <summary>
    /// Atomically supersedes any in-flight uncached analysis with a cache-hit result,
    /// advancing the generation and cancelling any active CTS.
    /// </summary>
    public void SupersedeWithCachedResult(AnalysisResult result)
    {
        CancellationTokenSource? previousCts;

        lock (_ctsLock)
        {
            previousCts = _activeCts;
            _activeCts = null;
            lock (_stateLock)
            {
                _currentGeneration++;
                _latestResult = result.Clone();
            }
        }

        if (previousCts != null)
        {
            try
            {
                previousCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by owning EndAnalysis
            }
        }
    }

    /// <summary>
    /// Resolves opening metadata for <paramref name="fen"/> using sticky session tracking:
    /// standard starting position clears sticky state; book hits update and return IsBookPosition=true;
    /// book misses retain the deepest matched opening with IsBookPosition=false until reset.
    /// </summary>
    public OpeningInfo? ResolveStickyOpening(string? fen, IOpeningBookService? openingBook)
    {
        if (openingBook == null)
            return null;

        var positionKey = openingBook.NormalizePositionKey(fen);
        var bookMatch = openingBook.LookupByFen(fen);

        lock (_stateLock)
        {
            return ResolveStickyOpeningLocked(positionKey, bookMatch);
        }
    }

    private OpeningInfo? ResolveStickyOpeningLocked(string? positionKey, OpeningInfo? bookMatch)
    {
        if (string.Equals(positionKey, StartingPositionKey, StringComparison.Ordinal))
        {
            _currentOpening = null;
            return null;
        }

        if (bookMatch != null)
        {
            _currentOpening = bookMatch.Clone();
            return bookMatch.Clone();
        }

        return _currentOpening?.CloneOutOfBook();
    }

    /// <summary>
    /// Atomically evaluates delta/classification against LastScore, resolves sticky opening,
    /// and stores LatestResult only if generationId is still the current generation.
    /// On the first position after startup/reset (_lastScore is null), records delta=0 and "Best"
    /// to avoid spurious Blunder/Brilliant labels against an imaginary 0cp baseline.
    /// </summary>
    public bool CompleteAnalysis(
        long generationId,
        AnalysisResult result,
        int userScore,
        EvaluationService evaluator,
        IOpeningBookService? openingBook = null)
    {
        var positionKey = openingBook?.NormalizePositionKey(result.Fen);
        var bookMatch = openingBook?.LookupByFen(result.Fen);

        lock (_stateLock)
        {
            if (generationId != _currentGeneration)
                return false;

            if (!_lastScore.HasValue)
            {
                result.Delta = 0;
                result.Classification = "Best";
            }
            else
            {
                var (delta, classification) = evaluator.Evaluate(_lastScore.Value, userScore);
                result.Delta = delta;
                result.Classification = classification;
            }

            if (openingBook != null)
            {
                result.Opening = ResolveStickyOpeningLocked(positionKey, bookMatch);
            }

            _lastScore = userScore;
            _latestResult = result.Clone();
            return true;
        }
    }

    public AnalysisResult? GetLatest()
    {
        lock (_stateLock)
        {
            return _latestResult?.Clone();
        }
    }

    public void SetLatest(AnalysisResult result)
    {
        lock (_stateLock)
        {
            _latestResult = result.Clone();
        }
    }

    public void RecordExtensionSeen(string? version = null)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var sanitizedVersion = SanitizeExtensionVersion(version);
        lock (_stateLock)
        {
            _extensionLastSeenUtc = nowUtc;
            if (sanitizedVersion != null)
            {
                _extensionVersion = sanitizedVersion;
            }
        }
    }

    public string? GetExtensionVersion()
    {
        lock (_stateLock)
        {
            return _extensionVersion;
        }
    }

    public (bool Connected, DateTime? LastSeenUtc) GetExtensionStatus()
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        lock (_stateLock)
        {
            if (!_extensionLastSeenUtc.HasValue)
                return (false, null);

            var elapsed = nowUtc - _extensionLastSeenUtc.Value;
            return (elapsed >= TimeSpan.Zero && elapsed <= ExtensionConnectedWindow, _extensionLastSeenUtc);
        }
    }

    private static string? SanitizeExtensionVersion(string? rawVersion)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
            return null;

        var trimmed = rawVersion.Trim();
        return trimmed.Length <= MaxExtensionVersionLength
            ? trimmed
            : trimmed[..MaxExtensionVersionLength];
    }

    public void Reset()
    {
        CancellationTokenSource? previousCts;

        lock (_ctsLock)
        {
            previousCts = _activeCts;
            _activeCts = null;
            lock (_stateLock)
            {
                _currentGeneration++;
                _lastScore = null;
                _currentOpening = null;
                _latestResult = null;
            }
        }

        if (previousCts != null)
        {
            try
            {
                previousCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by owning EndAnalysis
            }
        }
    }
}
