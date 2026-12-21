using BrainBackend.Models;

namespace BrainBackend.Services;

public interface IStockfishService
{
    bool IsAlive { get; }
    bool IsRestarting { get; }
    Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default);
    Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
        => AnalyzeAsync(fen, ct);
    object GetDiagnostics();
}
