using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.Extensions.Configuration;

namespace BrainBackend.Tests;

public class FenCacheServiceTests
{
    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public FakeTimeProvider(DateTimeOffset initialTime)
        {
            _utcNow = initialTime;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
    }

    private static IConfiguration BuildConfig(int maxSize = 500, double ttlMinutes = 5.0)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cache:MaxSize"] = maxSize.ToString(),
                ["Cache:TtlMinutes"] = ttlMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture)
            })
            .Build();
    }

    private static AnalysisResult CreateSampleResult(string fen, int eval = 35) => new()
    {
        Fen = fen,
        Evaluation = eval,
        Classification = "Best",
        Delta = 0,
        IsWhiteBottom = true,
        Bbox = new BoardBBox { X = 10, Y = 20, W = 400, H = 400 },
        BestMoves =
        [
            new MoveInfo { Move = "e2e4", Score = eval, Depth = 12 }
        ]
    };

    [Fact]
    public void TryGet_MissingAndPresentKeys_BehavesAsExpected()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cache = new FenCacheService(BuildConfig(), time);

        Assert.False(cache.TryGet("missing", out var missingResult));
        Assert.Null(missingResult);
        Assert.Equal(0, cache.Count);

        cache.Set("hash-1", CreateSampleResult("fen-1", 42));

        Assert.Equal(1, cache.Count);
        Assert.True(cache.TryGet("hash-1", out var hitResult));
        Assert.NotNull(hitResult);
        Assert.Equal("fen-1", hitResult!.Fen);
        Assert.Equal(42, hitResult.Evaluation);
    }

    [Fact]
    public void Set_EvictsLeastRecentlyUsed_AfterPromotionViaTryGet()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cache = new FenCacheService(BuildConfig(maxSize: 2), time);

        cache.Set("a", CreateSampleResult("fen-a", 1));
        cache.Set("b", CreateSampleResult("fen-b", 2));

        // Promote "a" to most-recently-used so "b" becomes LRU
        Assert.True(cache.TryGet("a", out _));

        // Adding "c" must evict "b", retaining "a" and "c"
        cache.Set("c", CreateSampleResult("fen-c", 3));

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("a", out var aResult));
        Assert.Equal(1, aResult!.Evaluation);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out var cResult));
        Assert.Equal(3, cResult!.Evaluation);
    }

    [Fact]
    public void Set_ExistingKey_UpdatesEntryAndPromotesInLruOrder()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cache = new FenCacheService(BuildConfig(maxSize: 2), time);

        cache.Set("a", CreateSampleResult("fen-a", 10));
        cache.Set("b", CreateSampleResult("fen-b", 20));

        // Updating "a" should promote "a" ahead of "b"
        cache.Set("a", CreateSampleResult("fen-a", 99));
        cache.Set("c", CreateSampleResult("fen-c", 30));

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("a", out var aResult));
        Assert.Equal(99, aResult!.Evaluation);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
    }

    [Fact]
    public void TryGet_ExpiresDeterministicallyAtTtl_WithoutSleeping()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var cache = new FenCacheService(BuildConfig(maxSize: 10, ttlMinutes: 5.0), time);

        cache.Set("k1", CreateSampleResult("fen-ttl", 15));

        // Just before TTL (4m 59s) -> still valid
        time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.True(cache.TryGet("k1", out var beforeExpiry));
        Assert.NotNull(beforeExpiry);

        // Exactly at TTL (5m 00s) -> expired (ExpiresAt > now is false)
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(cache.TryGet("k1", out var atExpiry));
        Assert.Null(atExpiry);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Clear_RemovesAllEntries()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cache = new FenCacheService(BuildConfig(maxSize: 10), time);

        cache.Set("k1", CreateSampleResult("fen-1"));
        cache.Set("k2", CreateSampleResult("fen-2"));
        Assert.Equal(2, cache.Count);

        cache.Clear();

        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet("k1", out _));
        Assert.False(cache.TryGet("k2", out _));
    }

    [Fact]
    public void Set_And_TryGet_IsolatesCachedDataAgainstExternalMutation()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cache = new FenCacheService(BuildConfig(), time);

        var original = CreateSampleResult("fen-iso", 50);
        cache.Set("iso", original);

        // Mutate the caller's object after Set
        original.Evaluation = -999;
        original.Classification = "Blunder";
        original.IsWhiteBottom = false;
        original.Bbox.X = 777;
        original.BestMoves[0].Move = "a2a3";
        original.BestMoves.Add(new MoveInfo { Move = "h2h4", Score = -100, Depth = 1 });

        Assert.True(cache.TryGet("iso", out var firstRead));
        Assert.NotNull(firstRead);
        Assert.Equal(50, firstRead!.Evaluation);
        Assert.Equal("Best", firstRead.Classification);
        Assert.True(firstRead.IsWhiteBottom);
        Assert.Equal(10, firstRead.Bbox.X);
        Assert.Single(firstRead.BestMoves);
        Assert.Equal("e2e4", firstRead.BestMoves[0].Move);

        // Mutate the object returned by TryGet
        firstRead.Evaluation = -555;
        firstRead.Classification = "Mistake";
        firstRead.IsWhiteBottom = false;
        firstRead.Bbox.W = 9999;
        firstRead.BestMoves[0].Score = -888;
        firstRead.BestMoves.Clear();

        Assert.True(cache.TryGet("iso", out var secondRead));
        Assert.NotNull(secondRead);
        Assert.Equal(50, secondRead!.Evaluation);
        Assert.Equal("Best", secondRead.Classification);
        Assert.True(secondRead.IsWhiteBottom);
        Assert.Equal(400, secondRead.Bbox.W);
        Assert.Single(secondRead.BestMoves);
        Assert.Equal(50, secondRead.BestMoves[0].Score);
    }
}
