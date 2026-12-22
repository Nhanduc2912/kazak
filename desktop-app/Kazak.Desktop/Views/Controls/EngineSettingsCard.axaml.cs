using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Kazak.Desktop.Views.Controls;

/// <summary>
/// Collapsible Stockfish engine configuration card (presets, Threads, Hash MB, Depth, MoveTime).
/// Defaults to collapsed to keep the main dashboard compact.
/// </summary>
public partial class EngineSettingsCard : UserControl
{
    public static readonly IReadOnlyList<int> HashMbOptions =
    [
        16, 32, 64, 128, 256, 512, 1024, 2048
    ];

    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<EngineSettingsCard, bool>(nameof(IsExpanded), defaultValue: false);

    public static readonly DirectProperty<EngineSettingsCard, string> ExpandChevronProperty =
        AvaloniaProperty.RegisterDirect<EngineSettingsCard, string>(
            nameof(ExpandChevron),
            o => o.ExpandChevron);

    private string _expandChevron = "▸";

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public string ExpandChevron
    {
        get => _expandChevron;
        private set => SetAndRaise(ExpandChevronProperty, ref _expandChevron, value);
    }

    public EngineSettingsCard()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsExpandedProperty)
        {
            ExpandChevron = IsExpanded ? "▾" : "▸";
        }
    }

    private void OnToggleExpandedClicked(object? sender, RoutedEventArgs e)
    {
        IsExpanded = !IsExpanded;
    }
}
