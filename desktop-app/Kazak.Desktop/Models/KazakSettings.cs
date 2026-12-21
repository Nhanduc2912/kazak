using System.Text.Json.Serialization;

namespace Kazak.Desktop.Models;

/// <summary>
/// Settings contract shared with brain-backend (/api/settings).
/// </summary>
public sealed class KazakSettings
{
    public bool ShowArrows { get; set; } = true;
    public bool BestMoveOnly { get; set; } = false;
    public bool CompactHint { get; set; } = false;
    public bool BrilliantMode { get; set; } = false;
    public bool DebugLog { get; set; } = false;
    public string Language { get; set; } = "vi";
    public string Theme { get; set; } = "dark";

    // Optional engine tuning fields preserved for forward compatibility.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Depth { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MoveTimeMs { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MultiPv { get; set; }

    public KazakSettings Clone() => new()
    {
        ShowArrows = ShowArrows,
        BestMoveOnly = BestMoveOnly,
        CompactHint = CompactHint,
        BrilliantMode = BrilliantMode,
        DebugLog = DebugLog,
        Language = NormalizeLanguage(Language),
        Theme = NormalizeTheme(Theme),
        Depth = Depth,
        MoveTimeMs = MoveTimeMs,
        MultiPv = MultiPv
    };

    public static string NormalizeLanguage(string? value)
    {
        if (string.Equals(value, "en", StringComparison.OrdinalIgnoreCase))
            return "en";
        return "vi";
    }

    public static string NormalizeTheme(string? value)
    {
        if (string.Equals(value, "light", StringComparison.OrdinalIgnoreCase))
            return "light";
        return "dark";
    }
}
