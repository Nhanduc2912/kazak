using BrainBackend.Hubs;
using BrainBackend.Logging;
using BrainBackend.Models;
using BrainBackend.Services;
using Microsoft.Extensions.Logging.Console;

var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls("http://localhost:5000");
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

// Apply persisted engine options to Stockfish at startup so tuning survives restarts.
{
    var savedSettings = app.Services.GetRequiredService<SettingsService>().Get();
    var hasPersistedEngineOptions =
        !string.IsNullOrWhiteSpace(savedSettings.EnginePreset) ||
        savedSettings.EngineThreads.HasValue ||
        savedSettings.EngineHashMb.HasValue ||
        savedSettings.EngineDepth.HasValue ||
        savedSettings.EngineMoveTimeMs.HasValue ||
        savedSettings.EngineMultiPv.HasValue;

    if (hasPersistedEngineOptions)
    {
        var stockfishSvc = app.Services.GetRequiredService<IStockfishService>();
        var startupOptions = EngineOptions.FromSettings(savedSettings, stockfishSvc.GetActiveOptions());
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
    version = "1.5.1",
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
        "WS   /chessHub"
    }
}));

// 4. Graceful shutdown — dispose Stockfish
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
lifetime.ApplicationStopping.Register(() =>
{
    var stockfish = app.Services.GetService<StockfishService>();
    stockfish?.Dispose();
});

app.Run();

public partial class Program { }
