using BrainBackend.Models;
using Microsoft.AspNetCore.SignalR;

namespace BrainBackend.Hubs;

/// <summary>
/// SignalR Hub — emits "ReceiveAnalysis" to all connected clients.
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
}
