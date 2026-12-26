using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public class KazakHubClientTests
{
    private sealed class FakeHubConnectionAdapter : IHubConnectionAdapter
    {
        private readonly Dictionary<string, List<Delegate>> _handlers = new(StringComparer.Ordinal);
        private readonly bool _failOnStart;

        public FakeHubConnectionAdapter(string hubUrl, bool failOnStart = false)
        {
            HubUrl = hubUrl;
            _failOnStart = failOnStart;
        }

        public string HubUrl { get; }
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        public int DisposeCalls { get; private set; }

        public event Func<Exception?, Task>? Closed;
        public event Func<Exception?, Task>? Reconnecting;
        public event Func<string?, Task>? Reconnected;

        public IDisposable On<T>(string methodName, Action<T> handler)
        {
            if (!_handlers.TryGetValue(methodName, out var list))
            {
                list = [];
                _handlers[methodName] = list;
            }
            list.Add(handler);
            return new ActionDisposable(() => list.Remove(handler));
        }

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            StartCalls++;
            if (_failOnStart)
                throw new InvalidOperationException("Simulated backend offline");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            StopCalls++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return ValueTask.CompletedTask;
        }

        public void Emit<T>(string methodName, T payload)
        {
            if (!_handlers.TryGetValue(methodName, out var list))
                return;

            foreach (var d in list.ToArray())
            {
                if (d is Action<T> typed)
                    typed(payload);
            }
        }

        public Task TriggerReconnectingAsync(Exception? ex = null) =>
            Reconnecting?.Invoke(ex) ?? Task.CompletedTask;

        public Task TriggerReconnectedAsync(string? id = "conn-2") =>
            Reconnected?.Invoke(id) ?? Task.CompletedTask;

        public Task TriggerClosedAsync(Exception? ex = null) =>
            Closed?.Invoke(ex) ?? Task.CompletedTask;

        private sealed class ActionDisposable(Action onDispose) : IDisposable
        {
            private bool _disposed;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                onDispose();
            }
        }
    }

    private static int GetUnusedTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task StartAsync_WhenBackendOffline_FailsGracefullyWithoutThrowing()
    {
        var port = GetUnusedTcpPort();
        await using var client = new KazakHubClient();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await client.StartAsync($"http://127.0.0.1:{port}", cts.Token);

        Assert.False(client.IsConnected);
        Assert.Equal($"http://127.0.0.1:{port}/chessHub", client.CurrentHubUrl);
    }

    [Fact]
    public async Task ReconnectAsync_UpdatesHubUrlGracefullyEvenWhenOffline()
    {
        var port1 = GetUnusedTcpPort();
        var port2 = GetUnusedTcpPort();
        await using var client = new KazakHubClient();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await client.StartAsync($"http://127.0.0.1:{port1}", cts.Token);
        Assert.Equal($"http://127.0.0.1:{port1}/chessHub", client.CurrentHubUrl);
        Assert.False(client.IsConnected);

        await client.ReconnectAsync($"http://127.0.0.1:{port2}", cts.Token);
        Assert.Equal($"http://127.0.0.1:{port2}/chessHub", client.CurrentHubUrl);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task DisposeAsync_AndDispose_AreIdempotentAndSafe()
    {
        var created = new List<FakeHubConnectionAdapter>();
        var client = new KazakHubClient(url =>
        {
            var fake = new FakeHubConnectionAdapter(url);
            created.Add(fake);
            return fake;
        });

        await client.StartAsync("http://localhost:5000");
        Assert.True(client.IsConnected);

        await client.DisposeAsync();
        await client.DisposeAsync();
        client.Dispose();
        client.Dispose();

        // Subsequent calls after disposal must remain no-ops and never throw.
        await client.StartAsync("http://localhost:5001");
        await client.ReconnectAsync("http://localhost:5002");
        await client.StopAsync();

        Assert.False(client.IsConnected);
        Assert.Single(created);
        Assert.Equal(1, created[0].DisposeCalls);
    }

    [Fact]
    public async Task StartAsync_EmitsConnectionStateAndForwardsAllHubEvents()
    {
        FakeHubConnectionAdapter? fake = null;
        await using var client = new KazakHubClient(url =>
        {
            fake = new FakeHubConnectionAdapter(url);
            return fake;
        });

        var states = new List<bool>();
        AnalysisResult? receivedAnalysis = null;
        KazakSettings? receivedSettings = null;
        GameReviewSummary? receivedReview = null;
        BatchReviewProgressDto? receivedBatch = null;

        client.ConnectionStateChanged += connected => states.Add(connected);
        client.AnalysisReceived += a => receivedAnalysis = a;
        client.SettingsReceived += s => receivedSettings = s;
        client.ReviewSummaryReceived += r => receivedReview = r;
        client.BatchReviewProgressReceived += b => receivedBatch = b;

        await client.StartAsync("http://localhost:5000/");

        Assert.NotNull(fake);
        Assert.True(client.IsConnected);
        Assert.Equal("http://localhost:5000/chessHub", client.CurrentHubUrl);
        Assert.Equal([true], states);

        // Calling StartAsync again for the same already-connected URL should be a no-op.
        await client.StartAsync("http://localhost:5000");
        Assert.Equal(1, fake!.StartCalls);

        fake.Emit(KazakHubClient.MethodReceiveAnalysis, new AnalysisResult
        {
            Fen = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1",
            Evaluation = 35,
            ThreatMove = "d7d5"
        });
        fake.Emit(KazakHubClient.MethodReceiveSettings, new KazakSettings
        {
            BulletMode = true,
            BackendPort = 5150
        });
        fake.Emit(KazakHubClient.MethodReceiveReviewSummary, new GameReviewSummary
        {
            GameId = "game-42",
            UserAccuracyPercent = 91.5
        });
        fake.Emit(KazakHubClient.MethodReceiveBatchReviewProgress, new BatchReviewProgressDto
        {
            GameId = "game-42",
            CompletedPlies = 15,
            TotalPlies = 40,
            TargetDepth = 16,
            PercentComplete = 37.5,
            Status = "running"
        });

        Assert.NotNull(receivedAnalysis);
        Assert.Equal("d7d5", receivedAnalysis!.ThreatMove);
        Assert.NotNull(receivedSettings);
        Assert.True(receivedSettings!.BulletMode);
        Assert.Equal(5150, receivedSettings.BackendPort);
        Assert.NotNull(receivedReview);
        Assert.Equal("game-42", receivedReview!.GameId);
        Assert.NotNull(receivedBatch);
        Assert.Equal(15, receivedBatch!.CompletedPlies);
        Assert.Equal("running", receivedBatch.Status);
    }

    [Fact]
    public async Task LifecycleCallbacks_ReconnectingReconnectedClosed_EmitExpectedStateTransitions()
    {
        FakeHubConnectionAdapter? fake = null;
        await using var client = new KazakHubClient(url =>
        {
            fake = new FakeHubConnectionAdapter(url);
            return fake;
        });

        var states = new List<bool>();
        client.ConnectionStateChanged += connected => states.Add(connected);

        await client.StartAsync("http://localhost:5000");
        await fake!.TriggerReconnectingAsync(new IOException("dropped"));
        Assert.False(client.IsConnected);

        await fake.TriggerReconnectedAsync("new-conn-id");
        Assert.True(client.IsConnected);

        await fake.TriggerClosedAsync();
        Assert.False(client.IsConnected);

        Assert.Equal([true, false, true, false], states);
    }

    [Fact]
    public async Task ReconnectAsync_SwitchesUrlAndTearsDownPreviousConnection()
    {
        var created = new List<FakeHubConnectionAdapter>();
        await using var client = new KazakHubClient(url =>
        {
            var fake = new FakeHubConnectionAdapter(url);
            created.Add(fake);
            return fake;
        });

        var states = new List<bool>();
        client.ConnectionStateChanged += connected => states.Add(connected);

        await client.StartAsync("http://localhost:5000");
        await client.ReconnectAsync("http://localhost:5199");

        Assert.Equal(2, created.Count);
        Assert.Equal("http://localhost:5000/chessHub", created[0].HubUrl);
        Assert.Equal(1, created[0].StopCalls);
        Assert.Equal(1, created[0].DisposeCalls);
        Assert.Equal("http://localhost:5199/chessHub", created[1].HubUrl);
        Assert.Equal("http://localhost:5199/chessHub", client.CurrentHubUrl);
        Assert.True(client.IsConnected);
        Assert.Equal([true, false, true], states);
    }

    [Fact]
    public async Task ReconnectAsync_WhenNewBackendOffline_ReportsDisconnectedCleanly()
    {
        var call = 0;
        await using var client = new KazakHubClient(url =>
        {
            call++;
            return new FakeHubConnectionAdapter(url, failOnStart: call > 1);
        });

        var states = new List<bool>();
        client.ConnectionStateChanged += connected => states.Add(connected);

        await client.StartAsync("http://localhost:5000");
        Assert.True(client.IsConnected);

        await client.ReconnectAsync("http://localhost:5999");
        Assert.False(client.IsConnected);
        Assert.Equal("http://localhost:5999/chessHub", client.CurrentHubUrl);
        Assert.Equal([true, false], states);
    }

    [Fact]
    public async Task StopAsync_DisconnectsAndSuppressesDuplicateStateNotifications()
    {
        await using var client = new KazakHubClient(url => new FakeHubConnectionAdapter(url));
        var states = new List<bool>();
        client.ConnectionStateChanged += connected => states.Add(connected);

        await client.StartAsync("http://localhost:5000");
        await client.StopAsync();
        await client.StopAsync();

        Assert.False(client.IsConnected);
        Assert.Equal([true, false], states);
    }

    [Fact]
    public void DesktopModels_StatusAndGameArchiveDtos_RoundTripCamelCaseJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true
        };

        const string statusJson = """
            {
              "stockfishAlive": true,
              "cacheEntries": 12,
              "backendPort": 5055,
              "skillProfile": "club",
              "bulletMode": false,
              "extension": {
                "connected": true,
                "version": "1.5.1"
              }
            }
            """;

        var status = JsonSerializer.Deserialize<BackendStatusResponse>(statusJson, options);
        Assert.NotNull(status);
        Assert.Equal("1.5.1", status!.EffectiveExtensionVersion);
        Assert.Equal(5055, status.BackendPort);
        Assert.Equal("club", status.SkillProfile);

        var detail = new ArchivedGameDetailDto
        {
            Summary = new ArchivedGameSummaryDto
            {
                GameId = "g-1",
                Platform = "chess.com",
                WhitePlayer = new PlayerProfileDto { Username = "Alice", Rating = 1850, ProfileUrl = "https://www.chess.com/member/Alice" },
                BlackPlayer = new PlayerProfileDto { Username = "Bob", Rating = 1820, ProfileUrl = "https://www.chess.com/member/Bob" },
                Counts = new TenTierCountsDto { Brilliant = 1, Great = 2, Best = 10, Excellent = 5, Good = 4, Book = 6, Inaccuracy = 2, Mistake = 1, Miss = 1, Blunder = 0 }
            },
            Moves =
            [
                new ArchivedGameMoveDto
                {
                    Ply = 1,
                    MoveNumber = 1,
                    Color = "w",
                    PlayedMoveUci = "e2e4",
                    PlayedMoveSan = "e4",
                    Classification = "Book"
                }
            ]
        };

        var json = JsonSerializer.Serialize(detail, options);
        var roundTripped = JsonSerializer.Deserialize<ArchivedGameDetailDto>(json, options);

        Assert.NotNull(roundTripped);
        Assert.Equal(32, roundTripped!.Summary.Counts.Total);
        Assert.Single(roundTripped.Moves);
        Assert.Equal("Alice", roundTripped.Summary.WhitePlayer.Username);
    }
}
