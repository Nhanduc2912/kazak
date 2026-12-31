using System.Text.Json.Serialization;

namespace Kazak.Desktop.Models;

public sealed class MoveInfo
{
    public string Move { get; set; } = string.Empty;
    public int Score { get; set; }
    public int Depth { get; set; }
    public string? San { get; set; }
    public bool IsBrilliant { get; set; }
}

public sealed class OpeningInfo
{
    public string Eco { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsBookPosition { get; set; } = true;
    public int MatchedPly { get; set; }
}

public sealed class WdlInfo
{
    public double WhiteWinPercent { get; set; }
    public double DrawPercent { get; set; }
    public double BlackWinPercent { get; set; }
}

public sealed class MaterialBalanceInfo
{
    public int WhitePoints { get; set; }
    public int BlackPoints { get; set; }
    public int NetWhiteAdvantage { get; set; }
    public List<string> CapturedByWhite { get; set; } = [];
    public List<string> CapturedByBlack { get; set; } = [];
}

public sealed class AnalysisResult
{
    public List<MoveInfo> BestMoves { get; set; } = [];
    public int Evaluation { get; set; }
    public string Classification { get; set; } = "Unknown";
    public int Delta { get; set; }
    public bool IsWhiteBottom { get; set; } = true;
    public string Fen { get; set; } = string.Empty;
    public MoveInfo? BrilliantMove { get; set; }
    public bool BrilliantMode { get; set; }
    public string? ThreatMove { get; set; }
    public OpeningInfo? Opening { get; set; }
    public KazakSettings? Settings { get; set; }
    public WdlInfo Wdl { get; set; } = new();
    public MaterialBalanceInfo Material { get; set; } = new();
    public bool IsTimeTroubleTurbo { get; set; }
    public string GamePhase { get; set; } = "playing";
}

public sealed class ExtensionStatus
{
    public bool Connected { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public string? Version { get; set; }
}

public sealed class EngineCapabilities
{
    public int LogicalCores { get; set; }
    public string Preset { get; set; } = "balanced";
    public int Threads { get; set; } = 4;
    public int HashMb { get; set; } = 256;
    public int Depth { get; set; } = 12;
    public int MoveTimeMs { get; set; } = 600;
    public int MultiPv { get; set; } = 3;
    public string? SkillProfile { get; set; }
    public bool? LimitStrength { get; set; }
    public int? UciElo { get; set; }
    public int? SkillLevel { get; set; }
    public bool? BulletMode { get; set; }
}

public sealed class BackendStatusResponse
{
    public bool StockfishAlive { get; set; }
    public int CacheEntries { get; set; }
    public DateTime? Timestamp { get; set; }
    public string? Uptime { get; set; }
    public ExtensionStatus? Extension { get; set; }
    public string? ExtensionVersion { get; set; }
    public string? EnginePreset { get; set; }
    public int? LogicalCores { get; set; }
    public EngineCapabilities? Engine { get; set; }
    public int? BackendPort { get; set; }
    public string? SkillProfile { get; set; }
    public bool? BulletMode { get; set; }

    [JsonIgnore]
    public string? EffectiveExtensionVersion =>
        !string.IsNullOrWhiteSpace(Extension?.Version)
            ? Extension.Version
            : ExtensionVersion;
}

public sealed class AppStartupOptions
{
    public string RepoRoot { get; init; } = string.Empty;
    public string BackendUrl { get; init; } = "http://localhost:5000";
    public bool ExplicitBackendUrl { get; init; }
    public bool AutoStartBackend { get; init; } = true;
}
