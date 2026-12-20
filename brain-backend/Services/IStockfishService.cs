using BrainBackend.Models;

namespace BrainBackend.Services;

public interface IStockfishService
{
    bool IsAlive { get; }
    bool IsRestarting { get; }
    Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default);
    object GetDiagnostics();
}
