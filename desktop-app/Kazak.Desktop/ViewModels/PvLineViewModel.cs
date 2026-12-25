namespace Kazak.Desktop.ViewModels;

public sealed class PvLineViewModel
{
    public int Rank { get; init; }
    public bool IsTopLine => Rank == 1;
    public string RankLabel => $"#{Rank}";
    public string MoveText { get; init; } = string.Empty;
    public string SanText { get; init; } = string.Empty;
    public bool HasSan => !string.IsNullOrWhiteSpace(SanText);
    public string ScoreText { get; init; } = "0.00";
    public string DepthText { get; init; } = "d0";
    public bool IsBrilliant { get; init; }
    public bool IsPositiveScore { get; init; }
}
