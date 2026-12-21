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
