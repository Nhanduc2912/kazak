using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BrainBackend.Controllers;
using BrainBackend.Hubs;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BrainBackend.Tests;

public class SettingsTests
{
    private sealed class StubStockfishService : IStockfishService
    {
        public bool IsAlive => true;
        public bool IsRestarting => false;
        public Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default)
            => Task.FromResult<List<MoveInfo>?>([]);
        public object GetDiagnostics() => new { alive = true };
    }

    private sealed class RecordingClientProxy : IClientProxy
    {
        public List<(string Method, object?[] Args)> Calls { get; } = [];

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Calls.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHubContext : IHubContext<ChessHub>
    {
        public RecordingClientProxy Proxy { get; } = new();
        public IHubClients Clients { get; }
        public IGroupManager Groups => throw new NotSupportedException();

        public RecordingHubContext()
        {
            Clients = new SingleProxyHubClients(Proxy);
        }

        private sealed class SingleProxyHubClients(IClientProxy proxy) : IHubClients
        {
            public IClientProxy All => proxy;
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => proxy;
            public IClientProxy Client(string connectionId) => proxy;
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => proxy;
            public IClientProxy Group(string groupName) => proxy;
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => proxy;
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => proxy;
            public IClientProxy User(string userId) => proxy;
            public IClientProxy Users(IReadOnlyList<string> userIds) => proxy;
        }
    }

    private sealed class SettingsBackendFactory : WebApplicationFactory<Program>
    {
        public string SettingsPath { get; }
        public RecordingHubContext HubContext { get; } = new();

        public SettingsBackendFactory(string? settingsPath = null)
        {
            SettingsPath = settingsPath ?? Path.Combine(
                Path.GetTempPath(), $"kazak-settings-api-{Guid.NewGuid():N}", "settings.json");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<StockfishService>();
                services.RemoveAll<IStockfishService>();
                services.AddSingleton<IStockfishService>(new StubStockfishService());
                services.RemoveAll<SettingsService>();
                services.AddSingleton(new SettingsService(NullLogger<SettingsService>.Instance, SettingsPath));
                services.RemoveAll<IHubContext<ChessHub>>();
                services.AddSingleton<IHubContext<ChessHub>>(HubContext);
            });
        }
    }

    [Fact]
    public void ResolveDefaultSettingsPath_HonorsEnvOverrideAndOsDefaults()
    {
        var envPath = SettingsService.ResolveDefaultSettingsPath(
            envOverride: "/tmp/custom-kazak/settings.json",
            isWindowsOverride: true,
            localAppDataOverride: @"C:\Users\Test\AppData\Local");
        Assert.Equal("/tmp/custom-kazak/settings.json", envPath);

        var winPath = SettingsService.ResolveDefaultSettingsPath(
            envOverride: "",
            isWindowsOverride: true,
            localAppDataOverride: @"C:\Users\Test\AppData\Local");
        Assert.Equal(Path.Combine(@"C:\Users\Test\AppData\Local", "kazak", "settings.json"), winPath);

        var xdgPath = SettingsService.ResolveDefaultSettingsPath(
            envOverride: "",
            isWindowsOverride: false,
            xdgConfigHomeOverride: "/home/u/.xdg",
            userHomeOverride: "/home/u");
        Assert.Equal(Path.Combine("/home/u/.xdg", "kazak", "settings.json"), xdgPath);

        var linuxFallback = SettingsService.ResolveDefaultSettingsPath(
            envOverride: "",
            isWindowsOverride: false,
            xdgConfigHomeOverride: "",
            userHomeOverride: "/home/u");
        Assert.Equal(Path.Combine("/home/u", ".config", "kazak", "settings.json"), linuxFallback);

        var dataDirSettingsPath = SettingsService.ResolveDefaultSettingsPath(
            envOverride: "",
            isWindowsOverride: true,
            dataDirEnvOverride: "/custom/kazak-data");
        Assert.Equal(Path.Combine("/custom/kazak-data", "settings.json"), dataDirSettingsPath);
    }

    [Fact]
    public void ResolveUserDataDir_HonorsDataDirEnvAndOsDefaults()
    {
        var envOverride = SettingsService.ResolveUserDataDir(
            dataDirEnvOverride: " /custom/data/kazak ",
            isWindowsOverride: true,
            localAppDataOverride: @"C:\Users\Test\AppData\Local");
        Assert.Equal("/custom/data/kazak", envOverride);

        var winDefault = SettingsService.ResolveUserDataDir(
            dataDirEnvOverride: "",
            isWindowsOverride: true,
            localAppDataOverride: @"C:\Users\Test\AppData\Local");
        Assert.Equal(Path.Combine(@"C:\Users\Test\AppData\Local", "kazak"), winDefault);

        var xdgData = SettingsService.ResolveUserDataDir(
            dataDirEnvOverride: "",
            isWindowsOverride: false,
            xdgDataHomeOverride: "/home/u/.xdg-data",
            userHomeOverride: "/home/u");
        Assert.Equal(Path.Combine("/home/u/.xdg-data", "kazak"), xdgData);

        var posixHomeFallback = SettingsService.ResolveUserDataDir(
            dataDirEnvOverride: "",
            isWindowsOverride: false,
            xdgDataHomeOverride: "",
            userHomeOverride: "/home/u");
        Assert.Equal(Path.Combine("/home/u", ".local", "share", "kazak"), posixHomeFallback);
    }

    [Fact]
    public void SettingsService_ReadOnlyPrimaryDirectory_FallsBackToWritableUserDataDirWithoutThrowing()
    {
        var fallbackDir = Path.Combine(Path.GetTempPath(), $"kazak-fallback-data-{Guid.NewGuid():N}");
        var readOnlyPath = Path.Combine(Path.GetTempPath(), $"kazak-ro-app-{Guid.NewGuid():N}", "settings.json");
        var readOnlyDir = Path.GetDirectoryName(readOnlyPath)!;

        try
        {
            var svc = new SettingsService(
                NullLogger<SettingsService>.Instance,
                explicitPath: readOnlyPath,
                fallbackUserDataDir: fallbackDir,
                canWriteDirectoryOverride: dir => !string.Equals(dir, readOnlyDir, StringComparison.OrdinalIgnoreCase));

            var updated = svc.Update(new KazakSettings
            {
                ShowArrows = false,
                Language = "en",
                Theme = "light"
            });

            Assert.False(updated.ShowArrows);
            Assert.Equal("en", updated.Language);
            Assert.Equal(Path.Combine(fallbackDir, "settings.json"), svc.SettingsPath);
            Assert.True(File.Exists(svc.SettingsPath));

            var reloaded = new SettingsService(NullLogger<SettingsService>.Instance, svc.SettingsPath);
            Assert.False(reloaded.Get().ShowArrows);
            Assert.Equal("en", reloaded.Get().Language);
        }
        finally
        {
            try { if (Directory.Exists(fallbackDir)) Directory.Delete(fallbackDir, recursive: true); } catch { }
            try { if (Directory.Exists(readOnlyDir)) Directory.Delete(readOnlyDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Normalize_ClampsInvalidLanguageThemeAndOptionalEngineFields()
    {
        var normalized = KazakSettings.Normalize(new KazakSettings
        {
            ShowArrows = false,
            BestMoveOnly = true,
            CompactHint = true,
            BrilliantMode = true,
            DebugLog = true,
            Language = "FR",
            Theme = "solarized",
            EnginePreset = "INVALID_PRESET",
            EngineDepth = 999,
            EngineMoveTimeMs = 10,
            EngineMultiPv = 0,
            EngineThreads = 500,
            EngineHashMb = 99999
        });

        Assert.False(normalized.ShowArrows);
        Assert.True(normalized.BestMoveOnly);
        Assert.True(normalized.CompactHint);
        Assert.True(normalized.BrilliantMode);
        Assert.True(normalized.DebugLog);
        Assert.Equal("vi", normalized.Language);
        Assert.Equal("dark", normalized.Theme);
        Assert.Equal("balanced", normalized.EnginePreset);
        Assert.Equal(30, normalized.EngineDepth);
        Assert.Equal(50, normalized.EngineMoveTimeMs);
        Assert.Equal(1, normalized.EngineMultiPv);
        Assert.Equal(64, normalized.EngineThreads);
        Assert.Equal(2048, normalized.EngineHashMb);

        var lowHashAndValidPreset = KazakSettings.Normalize(new KazakSettings
        {
            Language = " EN ",
            Theme = " LIGHT ",
            EnginePreset = " FAST ",
            EngineHashMb = 4
        });
        Assert.Equal("en", lowHashAndValidPreset.Language);
        Assert.Equal("light", lowHashAndValidPreset.Theme);
        Assert.Equal("fast", lowHashAndValidPreset.EnginePreset);
        Assert.Equal(16, lowHashAndValidPreset.EngineHashMb);
    }

    [Fact]
    public async Task GetAndPutSettings_PersistsAcrossRestartIgnoresUnknownFieldsAndBroadcastsSignalR()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"kazak-settings-test-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "settings.json");

        try
        {
            using (var factory = new SettingsBackendFactory(path))
            using (var client = factory.CreateClient())
            {
                // Default GET matches contract shape exactly.
                var initialResp = await client.GetAsync("/api/settings");
                Assert.Equal(HttpStatusCode.OK, initialResp.StatusCode);

                using var initialDoc = JsonDocument.Parse(await initialResp.Content.ReadAsStringAsync());
                var root = initialDoc.RootElement;
                Assert.False(root.GetProperty("showArrows").GetBoolean());
                Assert.False(root.GetProperty("bestMoveOnly").GetBoolean());
                Assert.False(root.GetProperty("compactHint").GetBoolean());
                Assert.False(root.GetProperty("brilliantMode").GetBoolean());
                Assert.False(root.GetProperty("debugLog").GetBoolean());
                Assert.Equal("vi", root.GetProperty("language").GetString());
                Assert.Equal("dark", root.GetProperty("theme").GetString());

                // PUT with unknown fields + invalid theme/language should normalize and persist.
                const string rawPayload = """
                {
                  "showArrows": false,
                  "bestMoveOnly": true,
                  "compactHint": true,
                  "brilliantMode": true,
                  "debugLog": true,
                  "language": "EN",
                  "theme": "light",
                  "unknownFutureField": 12345
                }
                """;
                var putResp = await client.PutAsync(
                    "/api/settings",
                    new StringContent(rawPayload, Encoding.UTF8, "application/json"));

                Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
                var updated = await putResp.Content.ReadFromJsonAsync<KazakSettings>();
                Assert.NotNull(updated);
                Assert.False(updated!.ShowArrows);
                Assert.True(updated.BestMoveOnly);
                Assert.True(updated.CompactHint);
                Assert.True(updated.BrilliantMode);
                Assert.True(updated.DebugLog);
                Assert.Equal("en", updated.Language);
                Assert.Equal("light", updated.Theme);

                // SignalR ReceiveSettings was broadcast.
                Assert.Single(factory.HubContext.Proxy.Calls);
                Assert.Equal("ReceiveSettings", factory.HubContext.Proxy.Calls[0].Method);
                var broadcastPayload = Assert.IsType<KazakSettings>(factory.HubContext.Proxy.Calls[0].Args[0]);
                Assert.True(broadcastPayload.BrilliantMode);
                Assert.Equal("en", broadcastPayload.Language);
            }

            Assert.True(File.Exists(path));

            // Fresh factory instance reloads persisted settings from disk.
            using (var factory2 = new SettingsBackendFactory(path))
            using (var client2 = factory2.CreateClient())
            {
                var reloaded = await client2.GetFromJsonAsync<KazakSettings>("/api/settings");
                Assert.NotNull(reloaded);
                Assert.False(reloaded!.ShowArrows);
                Assert.True(reloaded.BestMoveOnly);
                Assert.True(reloaded.CompactHint);
                Assert.True(reloaded.BrilliantMode);
                Assert.True(reloaded.DebugLog);
                Assert.Equal("en", reloaded.Language);
                Assert.Equal("light", reloaded.Theme);
            }
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SettingsService_CorruptJsonOnDisk_FallsBackToDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kazak-corrupt-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ not valid json !!!");
            var svc = new SettingsService(NullLogger<SettingsService>.Instance, path);
            var settings = svc.Get();

            Assert.False(settings.ShowArrows);
            Assert.False(settings.BrilliantMode);
            Assert.Equal("vi", settings.Language);
            Assert.Equal("dark", settings.Theme);
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }

    [Fact]
    public async Task SettingsController_NullBody_Returns400()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kazak-null-{Guid.NewGuid():N}.json");
        var svc = new SettingsService(NullLogger<SettingsService>.Instance, path);
        var controller = new SettingsController(
            svc,
            new AnalysisStateService(),
            new RecordingHubContext(),
            NullLogger<SettingsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.Put(null);
        var badReq = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(400, badReq.StatusCode);
    }

    [Fact]
    public void ProgramStartupUrl_RespectsExplicitUrlsEnvAndPersistedBackendPort()
    {
        // Explicit --urls or ASPNETCORE_URLS always win (returns null so Program does not override).
        Assert.Null(Program.ResolveFallbackStartupUrl("http://localhost:5101", null, 5055));
        Assert.Null(Program.ResolveFallbackStartupUrl(null, "http://localhost:5102", 5055));

        // When neither is set, uses clamped persisted BackendPort (defaulting to 5000).
        Assert.Equal("http://localhost:5000", Program.ResolveFallbackStartupUrl(null, null, null));
        Assert.Equal("http://localhost:5055", Program.ResolveFallbackStartupUrl(null, null, 5055));
        Assert.Equal("http://localhost:1024", Program.ResolveFallbackStartupUrl(null, null, 80));
        Assert.Equal("http://localhost:65535", Program.ResolveFallbackStartupUrl(null, null, 70000));

        // ReadPersistedBackendPortSafe reads valid JSON and falls back cleanly on missing/corrupt files.
        var dir = Path.Combine(Path.GetTempPath(), $"kazak-port-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var missing = Path.Combine(dir, "missing.json");
            Assert.Equal(5000, Program.ReadPersistedBackendPortSafe(missing));

            var valid = Path.Combine(dir, "settings.json");
            File.WriteAllText(valid, """{"backendPort": 5234}""");
            Assert.Equal(5234, Program.ReadPersistedBackendPortSafe(valid));

            var corrupt = Path.Combine(dir, "corrupt.json");
            File.WriteAllText(corrupt, "{ broken json");
            Assert.Equal(5000, Program.ReadPersistedBackendPortSafe(corrupt));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
