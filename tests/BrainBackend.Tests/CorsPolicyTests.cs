using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class CorsPolicyTests
{
    private sealed class StubStockfishService : IStockfishService
    {
        public bool IsAlive => true;
        public bool IsRestarting => false;
        public Task<List<BrainBackend.Models.MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => Task.FromResult<List<BrainBackend.Models.MoveInfo>?>([]);
        public object GetDiagnostics() => new { alive = true };
    }

    private sealed class TestCorsFactory : WebApplicationFactory<Program>
    {
        private readonly string _settingsPath = Path.Combine(
            Path.GetTempPath(), $"kazak-cors-settings-{Guid.NewGuid():N}.json");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<StockfishService>();
                services.RemoveAll<IStockfishService>();
                services.AddSingleton<IStockfishService>(new StubStockfishService());
                services.RemoveAll<SettingsService>();
                services.AddSingleton(new SettingsService(NullLogger<SettingsService>.Instance, _settingsPath));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { if (File.Exists(_settingsPath)) File.Delete(_settingsPath); } catch { }
        }
    }

    [Theory]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop", true)]
    [InlineData("http://localhost:5173", true)]
    [InlineData("http://localhost", true)]
    [InlineData("https://localhost:5001", true)]
    [InlineData("http://127.0.0.1:3000", true)]
    [InlineData("https://127.0.0.1:8443", true)]
    [InlineData("https://evil.com", false)]
    [InlineData("https://chess.com", false)]
    [InlineData("http://localhost.evil.com", false)]
    [InlineData("http://127.0.0.1.evil.com", false)]
    [InlineData("chrome-extension://", false)]
    [InlineData("ftp://localhost:21", false)]
    [InlineData("not-a-uri", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsAllowedOrigin_ValidatesOriginsCorrectly(string? origin, bool expected)
    {
        Assert.Equal(expected, CorsOriginValidator.IsAllowedOrigin(origin));
    }

    [Fact]
    public void IsAllowedOrigin_RespectsConfiguredExtraOrigins()
    {
        var extras = new[] { "https://custom.local:8080" };

        Assert.True(CorsOriginValidator.IsAllowedOrigin("https://custom.local:8080", extras));
        Assert.False(CorsOriginValidator.IsAllowedOrigin("https://evil.com", extras));
    }

    [Theory]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop")]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:3000")]
    public async Task HttpCors_AllowedOrigins_ReceiveAllowOriginHeaders(string origin)
    {
        using var factory = new TestCorsFactory();
        using var client = factory.CreateClient();

        using var apiRequest = new HttpRequestMessage(HttpMethod.Get, "/api/analyze/status");
        apiRequest.Headers.Add("Origin", origin);
        var apiResponse = await client.SendAsync(apiRequest);

        Assert.True(apiResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var apiOrigins));
        Assert.Contains(origin, apiOrigins);

        using var signalRRequest = new HttpRequestMessage(HttpMethod.Post, "/chessHub/negotiate?negotiateVersion=1");
        signalRRequest.Headers.Add("Origin", origin);
        var signalRResponse = await client.SendAsync(signalRRequest);

        Assert.True(signalRResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var hubOrigins));
        Assert.Contains(origin, hubOrigins);
        Assert.True(signalRResponse.Headers.TryGetValues("Access-Control-Allow-Credentials", out var creds));
        Assert.Contains("true", creds);
    }

    [Theory]
    [InlineData("https://evil.com")]
    [InlineData("https://chess.com")]
    [InlineData("http://localhost.evil.com")]
    [InlineData("http://127.0.0.1.evil.com")]
    public async Task HttpCors_DisallowedOrigins_DoNotReceiveAllowOriginHeaders(string origin)
    {
        using var factory = new TestCorsFactory();
        using var client = factory.CreateClient();

        using var apiRequest = new HttpRequestMessage(HttpMethod.Get, "/api/analyze/status");
        apiRequest.Headers.Add("Origin", origin);
        var apiResponse = await client.SendAsync(apiRequest);

        Assert.False(apiResponse.Headers.Contains("Access-Control-Allow-Origin"));

        using var signalRRequest = new HttpRequestMessage(HttpMethod.Post, "/chessHub/negotiate?negotiateVersion=1");
        signalRRequest.Headers.Add("Origin", origin);
        var signalRResponse = await client.SendAsync(signalRRequest);

        Assert.False(signalRResponse.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop")]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:3000")]
    public async Task HttpCors_PreflightPutAndExtensionHeader_AllowedForPermittedOrigins(string origin)
    {
        using var factory = new TestCorsFactory();
        using var client = factory.CreateClient();

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/settings");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "PUT");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type, x-kazak-client");

        var response = await client.SendAsync(preflight);

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins));
        Assert.Contains(origin, origins);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Methods", out var methods));
        Assert.Contains("PUT", string.Join(",", methods), StringComparison.OrdinalIgnoreCase);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Headers", out var headers));
        Assert.Contains("x-kazak-client", string.Join(",", headers), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https://evil.com")]
    [InlineData("https://chess.com")]
    public async Task HttpCors_PreflightPutAndExtensionHeader_BlockedForDisallowedOrigins(string origin)
    {
        using var factory = new TestCorsFactory();
        using var client = factory.CreateClient();

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/settings");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "PUT");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type, x-kazak-client");

        var response = await client.SendAsync(preflight);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
