using BrainBackend.Hubs;
using BrainBackend.Logging;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.Extensions.Logging.Console;

var builder = WebApplication.CreateBuilder(args);

var fallbackStartupUrl = Program.ResolveFallbackStartupUrl(
    builder.Configuration["urls"],
    Environment.GetEnvironmentVariable("ASPNETCORE_URLS"),
    Program.ReadPersistedBackendPortSafe());
if (!string.IsNullOrWhiteSpace(fallbackStartupUrl))
{
    builder.WebHost.UseUrls(fallbackStartupUrl);
}

// 1. Services
builder.Services.AddControllers();

builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

builder.Services.AddSingleton<StockfishService>();
builder.Services.AddSingleton<IStockfishService>(sp => sp.GetRequiredService<StockfishService>());
builder.Services.AddSingleton<FenCacheService>();
builder.Services.AddSingleton<AnalysisStateService>();
builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<IOpeningBookService, OpeningBookService>();
builder.Services.AddSingleton<GameReviewService>();
builder.Services.AddSingleton<IGameArchiveRepository, GameArchiveRepository>();
builder.Services.AddSingleton<PgnService>();
builder.Services.AddSingleton<BatchGameReviewService>();
builder.Services.AddSingleton<LiveGameArchiveSession>();
builder.Services.AddScoped<EvaluationService>();

// CORS: Restrict both REST API and SignalR to localhost/127.0.0.1, chrome-extension://, and configured extra origins
var corsSection = builder.Configuration.GetSection("Cors:AllowedOrigins");
var extraOrigins = corsSection.Get<string[]>() ?? [];
if (extraOrigins.Length == 0 && !string.IsNullOrWhiteSpace(corsSection.Value))
{
    extraOrigins = corsSection.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("SignalRPolicy", policy =>
    {
        policy
            .SetIsOriginAllowed(origin => CorsOriginValidator.IsAllowedOrigin(origin, extraOrigins))
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });

    options.AddPolicy("ApiPolicy", policy =>
    {
        policy
            .SetIsOriginAllowed(origin => CorsOriginValidator.IsAllowedOrigin(origin, extraOrigins))
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// Logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options =>
{
    options.FormatterName = ChessConsoleFormatter.FormatterName;
})
.AddConsoleFormatter<ChessConsoleFormatter, ConsoleFormatterOptions>();
builder.Logging.AddDebug();

builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
builder.Logging.AddFilter("System", LogLevel.Warning);
builder.Logging.AddFilter("BrainBackend", LogLevel.Debug);

// 2. Build app
var app = builder.Build();

// Apply persisted engine options via EffectiveAnalysisPolicy so BulletMode, SkillProfile, and tuning survive restarts.
{
    var savedSettings = app.Services.GetRequiredService<SettingsService>().Get();
    var hasPersistedEngineOptions =
        savedSettings.BulletMode ||
        !string.IsNullOrWhiteSpace(savedSettings.EnginePreset) ||
        savedSettings.EngineThreads.HasValue ||
        savedSettings.EngineHashMb.HasValue ||
        savedSettings.EngineDepth.HasValue ||
        savedSettings.EngineMoveTimeMs.HasValue ||
        savedSettings.EngineMultiPv.HasValue ||
        !string.IsNullOrWhiteSpace(savedSettings.EngineSkillProfile) ||
        savedSettings.EngineLimitStrength.HasValue ||
        savedSettings.EngineUciElo.HasValue ||
        savedSettings.EngineSkillLevel.HasValue;

    if (hasPersistedEngineOptions)
    {
        var stockfishSvc = app.Services.GetRequiredService<IStockfishService>();
        var startupPolicy = EffectiveAnalysisPolicy.Resolve(
            savedSettings,
            BoardInteractionMode.Live,
            stockfishSvc.GetActiveOptions());
        var startupOptions = startupPolicy.EffectiveEngineOptions.ToEngineOptions();
        stockfishSvc.ApplyOptionsAsync(startupOptions).GetAwaiter().GetResult();
    }
}

if (app.Environment.IsDevelopment())
    app.UseDeveloperExceptionPage();

app.UseRouting();
app.UseCors("ApiPolicy");

// 3. Endpoints
app.MapControllers();
app.MapHub<ChessHub>("/chessHub").RequireCors("SignalRPolicy");

app.MapGet("/", () => Results.Ok(new
{
    service = "Chess Brain Backend",
    version = "3.0.0",
    status = "running",
    endpoints = new[]
    {
        "POST /api/analyze",
        "GET  /api/analyze/status",
        "GET  /api/analyze/diagnostics",
        "GET  /api/analyze/latest",
        "POST /api/analyze/reset",
        "GET  /api/settings",
        "PUT  /api/settings",
        "GET  /api/review/current",
        "GET  /api/review/last",
        "POST /api/review/reset",
        "GET  /api/games",
        "GET  /api/games/insights",
        "GET  /api/games/{id}",
        "POST /api/games/{id}/analyze",
        "DELETE /api/games/{id}/analyze",
        "POST /api/games/import-pgn",
        "GET  /api/games/{id}/pgn",
        "POST /api/games/sandbox-analyze",
        "DELETE /api/games/{id}",
        "WS   /chessHub"
    }
}));

// 4. Graceful shutdown — dispose batch review, SQLite pool, and Stockfish
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
lifetime.ApplicationStopping.Register(() =>
{
    app.Services.GetService<BatchGameReviewService>()?.Dispose();
    app.Services.GetService<IGameArchiveRepository>()?.Dispose();
    var stockfish = app.Services.GetService<StockfishService>();
    stockfish?.Dispose();
});

app.Run();

public partial class Program
{
    internal static string? ResolveFallbackStartupUrl(
        string? configuredUrls,
        string? aspNetCoreUrlsEnv,
        int? persistedBackendPort)
    {
        if (!string.IsNullOrWhiteSpace(configuredUrls) ||
            !string.IsNullOrWhiteSpace(aspNetCoreUrlsEnv))
        {
            return null;
        }

        var port = KazakSettings.NormalizeBackendPort(persistedBackendPort ?? KazakSettings.DefaultBackendPort);
        return $"http://localhost:{port}";
    }

    internal static int ReadPersistedBackendPortSafe(string? settingsPath = null)
    {
        try
        {
            var path = string.IsNullOrWhiteSpace(settingsPath)
                ? SettingsService.ResolveDefaultSettingsPath()
                : settingsPath;
            if (!File.Exists(path))
                return KazakSettings.DefaultBackendPort;

            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return KazakSettings.DefaultBackendPort;

            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("backendPort", out var prop) && prop.TryGetInt32(out var port))
                return KazakSettings.NormalizeBackendPort(port);

            if (doc.RootElement.TryGetProperty("BackendPort", out var pascalProp) && pascalProp.TryGetInt32(out var pascalPort))
                return KazakSettings.NormalizeBackendPort(pascalPort);
        }
        catch
        {
            // Fall back cleanly to default port if settings file is missing, unreadable, or corrupt.
        }

        return KazakSettings.DefaultBackendPort;
    }
}
