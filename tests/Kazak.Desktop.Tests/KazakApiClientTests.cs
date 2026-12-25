using System.Net;
using System.Text;
using System.Text.Json;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Tests;

public sealed class KazakApiClientTests
{
    [Fact]
    public async Task SettingsRoundTrip_UsesCamelCaseAndDesktopClientHeader()
    {
        KazakSettings? serverSettings = new()
        {
            ShowArrows = true,
            BestMoveOnly = false,
            CompactHint = false,
            BrilliantMode = false,
            DebugLog = false,
            Language = "vi",
            Theme = "dark"
        };

        string? capturedPutBody = null;
        string? capturedClientHeader = null;

        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            capturedClientHeader = req.Headers.TryGetValues(KazakApiClient.ClientHeaderName, out var vals)
                ? vals.FirstOrDefault()
                : null;

            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/settings")
            {
                var json = """
                {
                  "showArrows": true,
                  "bestMoveOnly": false,
                  "compactHint": false,
                  "brilliantMode": false,
                  "debugLog": false,
                  "language": "vi",
                  "theme": "dark",
                  "unknownFutureField": 123
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (req.Method == HttpMethod.Put && req.RequestUri!.AbsolutePath == "/api/settings")
            {
                capturedPutBody = await req.Content!.ReadAsStringAsync(ct);
                serverSettings = JsonSerializer.Deserialize<KazakSettings>(
                    capturedPutBody,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(capturedPutBody, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new KazakApiClient("http://localhost:5102", handler);

        var initial = await client.GetSettingsAsync();
        Assert.NotNull(initial);
        Assert.Equal("desktop", capturedClientHeader);
        Assert.Equal("vi", initial!.Language);
        Assert.Equal("dark", initial.Theme);

        initial.CompactHint = true;
        initial.BrilliantMode = true;
        initial.Theme = "light";
        initial.Language = "en";

        var saved = await client.PutSettingsAsync(initial);
        Assert.NotNull(saved);
        Assert.NotNull(capturedPutBody);
        Assert.Contains("\"compactHint\":true", capturedPutBody);
        Assert.Contains("\"brilliantMode\":true", capturedPutBody);
        Assert.Contains("\"theme\":\"light\"", capturedPutBody);
        Assert.Contains("\"language\":\"en\"", capturedPutBody);
        Assert.DoesNotContain("\"depth\"", capturedPutBody);
        Assert.True(saved!.CompactHint);
        Assert.True(saved.BrilliantMode);
        Assert.Equal("light", saved.Theme);
        Assert.Equal("en", saved.Language);
        Assert.Equal(saved.Theme, serverSettings!.Theme);
    }

    [Fact]
    public async Task StatusAndLatestAnalysis_DeserializesFullContract()
    {
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/analyze/status")
            {
                var json = """
                {
                  "stockfishAlive": true,
                  "cacheEntries": 12,
                  "uptime": "00:05:10",
                  "extension": {
                    "connected": true,
                    "lastSeenUtc": "2026-12-21T21:30:00Z"
                  }
                }
                """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            if (req.RequestUri!.AbsolutePath == "/api/analyze/latest")
            {
                var json = """
                {
                  "bestMoves": [
                    { "move": "g5f7", "score": 215, "depth": 18, "san": "Nxf7", "isBrilliant": true },
                    { "move": "e2e4", "score": 190, "depth": 18, "san": "e4", "isBrilliant": false }
                  ],
                  "evaluation": 215,
                  "classification": "Brilliant",
                  "delta": 40,
                  "isWhiteBottom": true,
                  "fen": "r1bqkb1r/pppp1ppp/2n2n2/4p1N1/2B1P3/8/PPPP1PPP/RNBQK2R w KQkq - 4 4",
                  "brilliantMove": { "move": "g5f7", "score": 215, "depth": 18, "san": "Nxf7", "isBrilliant": true },
                  "brilliantMode": true,
                  "settings": {
                    "showArrows": true,
                    "bestMoveOnly": false,
                    "compactHint": false,
                    "brilliantMode": true,
                    "debugLog": false,
                    "language": "vi",
                    "theme": "dark"
                  }
                }
                """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var client = new KazakApiClient("http://localhost:5102", handler);

        var status = await client.GetStatusAsync();
        Assert.NotNull(status);
        Assert.True(status!.StockfishAlive);
        Assert.True(status.Extension?.Connected);

        var latest = await client.GetLatestAnalysisAsync();
        Assert.NotNull(latest);
        Assert.True(latest!.BrilliantMode);
        Assert.NotNull(latest.BrilliantMove);
        Assert.Equal("Nxf7", latest.BrilliantMove!.San);
        Assert.Equal(2, latest.BestMoves.Count);
        Assert.True(latest.BestMoves[0].IsBrilliant);
        Assert.NotNull(latest.Settings);
        Assert.True(latest.Settings!.BrilliantMode);
    }

    [Fact]
    public async Task LatestAnalysis_NoContent_ReturnsNull()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)));

        using var client = new KazakApiClient("http://localhost:5102", handler);
        var latest = await client.GetLatestAnalysisAsync();
        Assert.Null(latest);
    }

    [Fact]
    public async Task SettingsRoundTrip_SerializesAndDeserializesAllEngineFields()
    {
        string? capturedPutBody = null;
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Put && req.RequestUri!.AbsolutePath == "/api/settings")
            {
                capturedPutBody = await req.Content!.ReadAsStringAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(capturedPutBody, Encoding.UTF8, "application/json")
                };
            }

            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/settings")
            {
                var json = """
                {
                  "showArrows": true,
                  "bestMoveOnly": false,
                  "compactHint": false,
                  "brilliantMode": true,
                  "debugLog": false,
                  "language": "vi",
                  "theme": "dark",
                  "enginePreset": "deep",
                  "engineThreads": 8,
                  "engineHashMb": 512,
                  "engineDepth": 18,
                  "engineMoveTimeMs": 2000,
                  "engineMultiPv": 4
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new KazakApiClient("http://localhost:5102", handler);

        var loaded = await client.GetSettingsAsync();
        Assert.NotNull(loaded);
        Assert.Equal("deep", loaded!.EnginePreset);
        Assert.Equal(8, loaded.EngineThreads);
        Assert.Equal(512, loaded.EngineHashMb);
        Assert.Equal(18, loaded.EngineDepth);
        Assert.Equal(2000, loaded.EngineMoveTimeMs);
        Assert.Equal(4, loaded.EngineMultiPv);

        loaded.EnginePreset = "custom";
        loaded.EngineThreads = 6;
        loaded.EngineHashMb = 1024;
        loaded.EngineDepth = 16;
        loaded.EngineMoveTimeMs = 1500;
        loaded.EngineMultiPv = 5;

        var saved = await client.PutSettingsAsync(loaded);
        Assert.NotNull(saved);
        Assert.NotNull(capturedPutBody);
        Assert.Contains("\"enginePreset\":\"custom\"", capturedPutBody);
        Assert.Contains("\"engineThreads\":6", capturedPutBody);
        Assert.Contains("\"engineHashMb\":1024", capturedPutBody);
        Assert.Contains("\"engineDepth\":16", capturedPutBody);
        Assert.Contains("\"engineMoveTimeMs\":1500", capturedPutBody);
        Assert.Contains("\"engineMultiPv\":5", capturedPutBody);
        Assert.Equal("custom", saved!.EnginePreset);
        Assert.Equal(6, saved.EngineThreads);
        Assert.Equal(1024, saved.EngineHashMb);
        Assert.Equal(16, saved.EngineDepth);
        Assert.Equal(1500, saved.EngineMoveTimeMs);
        Assert.Equal(5, saved.EngineMultiPv);
    }

    [Fact]
    public async Task ReviewEndpoints_CurrentLastAndReset_Handle200And204()
    {
        var lastReturnsNoContent = false;
        var resetCalled = false;

        var sampleSummaryJson = """
        {
          "gameId": "20261222-001",
          "startedAtUtc": "2026-12-22T00:00:00Z",
          "endedAtUtc": null,
          "isCompleted": false,
          "opening": {
            "eco": "C50",
            "name": "Italian Game",
            "isBookPosition": false,
            "matchedPly": 5
          },
          "totalPositionsRecorded": 24,
          "userMovesCount": 12,
          "userAccuracyPercent": 86.4,
          "averageCentipawnLoss": 31.5,
          "counts": {
            "brilliant": 1,
            "best": 5,
            "good": 3,
            "inaccuracy": 2,
            "mistake": 1,
            "blunder": 0
          },
          "keyMoments": [
            {
              "moveIndex": 9,
              "fen": "r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w KQkq - 4 4",
              "evalAfterCp": -190,
              "deltaCp": -185,
              "classification": "Mistake",
              "suggestedMove": "e1g1",
              "suggestedSan": "O-O"
            }
          ]
        }
        """;

        var emptySummaryJson = """
        {
          "gameId": "20261222-002",
          "startedAtUtc": "2026-12-22T00:10:00Z",
          "endedAtUtc": null,
          "isCompleted": false,
          "opening": null,
          "totalPositionsRecorded": 0,
          "userMovesCount": 0,
          "userAccuracyPercent": 0,
          "averageCentipawnLoss": 0,
          "counts": {
            "brilliant": 0,
            "best": 0,
            "good": 0,
            "inaccuracy": 0,
            "mistake": 0,
            "blunder": 0
          },
          "keyMoments": []
        }
        """;

        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/review/current")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sampleSummaryJson, Encoding.UTF8, "application/json")
                });
            }

            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/review/last")
            {
                if (lastReturnsNoContent)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sampleSummaryJson.Replace("\"isCompleted\": false", "\"isCompleted\": true"), Encoding.UTF8, "application/json")
                });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/review/reset")
            {
                resetCalled = true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(emptySummaryJson, Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var client = new KazakApiClient("http://localhost:5102", handler);

        var current = await client.GetCurrentReviewAsync();
        Assert.NotNull(current);
        Assert.Equal("20261222-001", current!.GameId);
        Assert.Equal("C50", current.Opening?.Eco);
        Assert.Equal("Italian Game", current.Opening?.Name);
        Assert.Equal(12, current.UserMovesCount);
        Assert.Equal(86.4, current.UserAccuracyPercent);
        Assert.Equal(31.5, current.AverageCentipawnLoss);
        Assert.Equal(1, current.Counts.Brilliant);
        Assert.Equal(5, current.Counts.Best);
        Assert.Single(current.KeyMoments);
        Assert.Equal("O-O", current.KeyMoments[0].SuggestedSan);

        var last = await client.GetLastReviewAsync();
        Assert.NotNull(last);
        Assert.True(last!.IsCompleted);

        lastReturnsNoContent = true;
        var noLast = await client.GetLastReviewAsync();
        Assert.Null(noLast);

        var reset = await client.ResetReviewAsync();
        Assert.True(resetCalled);
        Assert.NotNull(reset);
        Assert.Equal("20261222-002", reset!.GameId);
        Assert.Equal(0, reset.UserMovesCount);
        Assert.Empty(reset.KeyMoments);
    }

    [Fact]
    public async Task UpdateBaseUrl_SwitchesTargetHostSafelyAfterPreviousRequests()
    {
        var seenAuthorities = new List<string>();
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            seenAuthorities.Add(req.RequestUri!.GetLeftPart(UriPartial.Authority));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"stockfishAlive":true}""", Encoding.UTF8, "application/json")
            });
        });

        using var client = new KazakApiClient("http://localhost:5102", handler);
        Assert.NotNull(await client.GetStatusAsync());

        // Switching base URL AFTER a request has already been sent must not throw InvalidOperationException.
        client.UpdateBaseUrl("http://localhost:5222");
        Assert.Equal(new Uri("http://localhost:5222/"), client.BaseAddress);
        Assert.NotNull(await client.GetStatusAsync());

        Assert.Equal(["http://localhost:5102", "http://localhost:5222"], seenAuthorities);
    }

    [Fact]
    public async Task ArchivedGamesAndSandboxEndpoints_RoundTripAllP6P7Contracts()
    {
        var capturedRoutes = new List<string>();

        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            var route = $"{req.Method} {req.RequestUri!.PathAndQuery}";
            capturedRoutes.Add(route);

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath == "/api/games")
            {
                var json = """
                {
                  "items": [
                    {
                      "gameId": "g-101",
                      "platform": "chesscom",
                      "whitePlayer": { "username": "alice", "rating": 1850 },
                      "blackPlayer": { "username": "bob", "rating": 1820 },
                      "result": "1-0",
                      "openingEco": "C50",
                      "openingName": "Italian Game",
                      "totalPlies": 42,
                      "userAccuracyPercent": 89.5
                    }
                  ]
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath == "/api/games/g-101")
            {
                var json = """
                {
                  "summary": { "gameId": "g-101", "platform": "chesscom", "result": "1-0" },
                  "pgn": "1. e4 e5 1-0",
                  "moves": [{ "ply": 1, "moveNumber": 1, "color": "w", "playedMoveUci": "e2e4", "playedMoveSan": "e4" }]
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath == "/api/games/g-101/analyze")
            {
                Assert.Contains("depth=16", req.RequestUri.Query);
                var json = """{"gameId":"g-101","completedPlies":0,"totalPlies":42,"targetDepth":16,"status":"running"}""";
                return new HttpResponseMessage(HttpStatusCode.Accepted)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri.AbsolutePath == "/api/games/g-101/analyze")
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath == "/api/games/import-pgn")
            {
                var body = await req.Content!.ReadAsStringAsync(ct);
                Assert.Contains("1. e4 e5", body);
                var json = """{"summary":{"gameId":"g-imported","result":"*"},"pgn":"1. e4 e5 *"}""";
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath == "/api/games/g-101/pgn")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[ECO \"C50\"]\n\n1. e4 e5 1-0", Encoding.UTF8, "text/plain")
                };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath == "/api/games/sandbox-analyze")
            {
                var body = await req.Content!.ReadAsStringAsync(ct);
                Assert.Contains("\"depth\":18", body);
                Assert.Contains("\"multiPv\":3", body);
                Assert.Contains("\"includeThreat\":true", body);
                var json = """
                {
                  "evaluation": 30,
                  "classification": "Best",
                  "fen": "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1",
                  "bestMoves": [{ "move": "e7e5", "san": "e5", "score": -30, "depth": 18 }]
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri.AbsolutePath == "/api/games/g-101")
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new KazakApiClient("http://localhost:5102", handler);

        var games = await client.GetArchivedGamesAsync(limit: 25, offset: 5, platform: "chesscom", search: "alice", opening: "C50");
        Assert.Single(games);
        Assert.Equal("g-101", games[0].GameId);
        Assert.Equal("alice", games[0].WhitePlayer.Username);
        Assert.Contains(capturedRoutes, r => r.Contains("q=alice") && r.Contains("opening=C50") && r.Contains("platform=chesscom"));

        var detail = await client.GetArchivedGameDetailAsync("g-101");
        Assert.NotNull(detail);
        Assert.Single(detail!.Moves);

        var progress = await client.StartBatchReviewAsync("g-101", targetDepth: 16);
        Assert.NotNull(progress);
        Assert.Equal("running", progress!.Status);
        Assert.Equal(16, progress.TargetDepth);

        Assert.True(await client.CancelBatchReviewAsync("g-101"));

        var imported = await client.ImportPgnAsync(new PgnImportRequestDto { Pgn = "1. e4 e5 *", RunDeepReview = false });
        Assert.NotNull(imported);
        Assert.Equal("g-imported", imported!.Summary.GameId);

        var exportedPgn = await client.ExportPgnAsync("g-101");
        Assert.NotNull(exportedPgn);
        Assert.Contains("[ECO \"C50\"]", exportedPgn);

        var sandbox = await client.AnalyzeSandboxPositionAsync(
            "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1",
            depth: 18,
            multiPv: 3,
            includeThreat: true);
        Assert.NotNull(sandbox);
        Assert.Equal("e7e5", sandbox!.BestMoves[0].Move);

        Assert.True(await client.DeleteArchivedGameAsync("g-101"));
    }
}

internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

    public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        _responder = responder;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => _responder(request, cancellationToken);
}
