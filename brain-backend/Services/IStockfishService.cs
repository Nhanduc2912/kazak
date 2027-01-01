using BrainBackend.Models;

namespace BrainBackend.Services;

public interface IStockfishService
{
    bool IsAlive { get; }
    bool IsRestarting { get; }
    /// <summary>Schedules a cooldown-guarded restart if the engine is dead and not already restarting.</summary>
    void TryEnsureAlive() { }
    Task<List<MoveInfo>?> AnalyzeAsync(string fen, CancellationToken ct = default);
    Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, CancellationToken ct = default)
        => AnalyzeAsync(fen, ct);
    Task<List<MoveInfo>?> AnalyzeAsync(string fen, bool brilliantMode, bool bulletMode, CancellationToken ct = default)
        => AnalyzeAsync(fen, !bulletMode && brilliantMode, ct);
    Task<string?> AnalyzeThreatAsync(string fen, CancellationToken ct = default)
        => Task.FromResult<string?>(null);
    Task<AnalysisResult> AnalyzePositionExactAsync(string fen, int depth, int multiPv = 3, CancellationToken ct = default)
        => Task.FromResult(new AnalysisResult { Fen = fen });
    Task ApplyOptionsAsync(EngineOptions options, CancellationToken ct = default)
        => Task.CompletedTask;
    EngineOptions GetActiveOptions()
        => EngineOptions.Default;
    object GetDiagnostics();
}
