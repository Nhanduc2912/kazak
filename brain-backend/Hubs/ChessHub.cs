using BrainBackend.Models;
using Microsoft.AspNetCore.SignalR;

namespace BrainBackend.Hubs;

/// <summary>
/// SignalR Hub — emits "ReceiveAnalysis", "ReceiveSettings", and "ReceiveReviewSummary" to all connected clients.
/// URL: /chessHub
/// </summary>
public class ChessHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Broadcasts an analysis result to all connected clients.
    /// </summary>
    public static async Task BroadcastAnalysis(
        IHubContext<ChessHub> hubContext,
        AnalysisResult result)
    {
        await hubContext.Clients.All.SendAsync("ReceiveAnalysis", result);
    }

    /// <summary>
    /// Broadcasts updated settings to all connected clients.
    /// </summary>
    public static async Task BroadcastSettings(
        IHubContext<ChessHub> hubContext,
        KazakSettings settings)
    {
        await hubContext.Clients.All.SendAsync("ReceiveSettings", settings);
    }

    /// <summary>
    /// Broadcasts the latest passive game review summary to all connected clients.
    /// </summary>
    public static async Task BroadcastReviewSummaryAsync(
        IHubContext<ChessHub> hubContext,
        GameReviewSummary summary,
        CancellationToken ct = default)
    {
        await hubContext.Clients.All.SendAsync("ReceiveReviewSummary", summary, ct);
    }

    /// <summary>
    /// Broadcasts real-time batch deep review progress to all connected clients.
    /// </summary>
    public static async Task BroadcastBatchReviewProgress(
        IHubContext<ChessHub> hubContext,
        BatchReviewProgress progress,
        CancellationToken ct = default)
    {
        await hubContext.Clients.All.SendAsync("ReceiveBatchReviewProgress", progress, ct);
    }

    /// <summary>
    /// Broadcasts an updated or newly persisted archived game summary to all connected clients.
    /// </summary>
    public static async Task BroadcastArchivedGameUpdatedAsync(
        IHubContext<ChessHub> hubContext,
        ArchivedGameSummary summary,
        CancellationToken ct = default)
    {
        await hubContext.Clients.All.SendAsync("ReceiveArchivedGameUpdate", summary, ct);
    }
}
