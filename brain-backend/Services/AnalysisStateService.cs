using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Thread-safe singleton holding analysis metrics, latest result, previous evaluation score,
/// and active in-flight cancellation tracking (replacing static fields on AnalysisController).
/// </summary>
public class AnalysisStateService
{
    private readonly object _stateLock = new();
    private readonly object _ctsLock = new();

    private long _currentGeneration;
    private CancellationTokenSource? _activeCts;
    private int _lastScore;
    private AnalysisResult? _latestResult;

    private int _totalRequests;
    private int _cacheHits;
    private int _analysisOk;
    private int _analysisFailed;
    private int _cancelled;

    public DateTime ServiceStart { get; } = DateTime.UtcNow;

    public int TotalRequests => Volatile.Read(ref _totalRequests);
    public int CacheHits => Volatile.Read(ref _cacheHits);
    public int AnalysisOk => Volatile.Read(ref _analysisOk);
    public int AnalysisFailed => Volatile.Read(ref _analysisFailed);
    public int Cancelled => Volatile.Read(ref _cancelled);

    public int LastScore
    {
        get { lock (_stateLock) return _lastScore; }
    }

    public int IncrementTotalRequests() => Interlocked.Increment(ref _totalRequests);
    public int IncrementCacheHits() => Interlocked.Increment(ref _cacheHits);
    public int IncrementAnalysisOk() => Interlocked.Increment(ref _analysisOk);
    public int IncrementAnalysisFailed() => Interlocked.Increment(ref _analysisFailed);
    public int IncrementCancelled() => Interlocked.Increment(ref _cancelled);

    /// <summary>
    /// Cancels and disposes any previous active CTS, creates a new linked CTS,
    /// and returns the monotonic generation ID paired with the new cancellation token.
    /// </summary>
    public (long generationId, CancellationToken token) BeginNewAnalysis(CancellationToken requestAborted)
    {
        var newCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        CancellationTokenSource? previousCts;
        long generationId;

        lock (_ctsLock)
        {
            previousCts = _activeCts;
            _activeCts = newCts;
            lock (_stateLock)
            {
                generationId = ++_currentGeneration;
            }
        }

        if (previousCts != null)
        {
            try
            {
                previousCts.Cancel();
            }
            finally
            {
                previousCts.Dispose();
            }
        }

        return (generationId, newCts.Token);
    }

    /// <summary>
    /// Atomically evaluates delta/classification against LastScore and stores LatestResult
    /// only if generationId is still the current generation. Returns false if superseded.
    /// </summary>
    public bool CompleteAnalysis(
        long generationId,
        AnalysisResult result,
        int userScore,
        EvaluationService evaluator)
    {
        lock (_stateLock)
        {
            if (generationId != _currentGeneration)
                return false;

            var (delta, classification) = evaluator.Evaluate(_lastScore, userScore);
            _lastScore = userScore;
            result.Delta = delta;
            result.Classification = classification;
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
                _lastScore = 0;
                _latestResult = null;
            }
        }

        if (previousCts != null)
        {
            try
            {
                previousCts.Cancel();
            }
            finally
            {
                previousCts.Dispose();
            }
        }
    }
}
