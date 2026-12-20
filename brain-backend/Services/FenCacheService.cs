using BrainBackend.Models;

namespace BrainBackend.Services;

/// <summary>
/// Thread-safe in-memory LRU cache with TTL expiry for AnalysisResult keyed by FEN hash.
/// Clones entries on Set and TryGet so external mutations cannot corrupt cached data.
/// </summary>
public class FenCacheService
{
    private readonly int _maxSize;
    private readonly TimeSpan _ttl;
    private readonly TimeProvider _timeProvider;

    private readonly record struct CacheEntry(AnalysisResult Result, DateTimeOffset ExpiresAt);
    private readonly Dictionary<string, CacheEntry> _cache = new();
    private readonly LinkedList<string> _lruList = new();
    private readonly Dictionary<string, LinkedListNode<string>> _nodeMap = new();
    private readonly object _cacheLock = new();

    public FenCacheService(IConfiguration config, TimeProvider? timeProvider = null)
    {
        _maxSize = config.GetValue("Cache:MaxSize", 500);
        _ttl = TimeSpan.FromMinutes(config.GetValue("Cache:TtlMinutes", 5.0));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool TryGet(string fenHash, out AnalysisResult? result)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(fenHash, out var entry))
            {
                if (entry.ExpiresAt > _timeProvider.GetUtcNow())
                {
                    _lruList.Remove(_nodeMap[fenHash]);
                    _nodeMap[fenHash] = _lruList.AddFirst(fenHash);
                    result = entry.Result.Clone();
                    return true;
                }

                Evict(fenHash);
            }
        }

        result = null;
        return false;
    }

    public void Set(string fenHash, AnalysisResult result)
    {
        if (_maxSize <= 0 || _ttl <= TimeSpan.Zero)
            return;

        var cloned = result.Clone();
        var expiresAt = _timeProvider.GetUtcNow().Add(_ttl);

        lock (_cacheLock)
        {
            if (_cache.ContainsKey(fenHash))
            {
                _lruList.Remove(_nodeMap[fenHash]);
                _nodeMap.Remove(fenHash);
            }
            else if (_cache.Count >= _maxSize && _lruList.Last != null)
            {
                var lruKey = _lruList.Last.Value;
                Evict(lruKey);
            }

            var node = _lruList.AddFirst(fenHash);
            _nodeMap[fenHash] = node;
            _cache[fenHash] = new CacheEntry(cloned, expiresAt);
        }
    }

    private void Evict(string key)
    {
        if (_nodeMap.TryGetValue(key, out var node))
        {
            _lruList.Remove(node);
            _nodeMap.Remove(key);
        }
        _cache.Remove(key);
    }

    public int Count
    {
        get { lock (_cacheLock) return _cache.Count; }
    }

    /// <summary>Clears all cache entries (called on new game).</summary>
    public void Clear()
    {
        lock (_cacheLock)
        {
            _cache.Clear();
            _lruList.Clear();
            _nodeMap.Clear();
        }
    }
}
