using Avalonia;
using Avalonia.Controls;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Views.Controls;

/// <summary>
/// Virtualized Saved Games Archive workspace (Tab 3: Lịch sử ván đấu / Saved Games).
/// Automatically triggers initial load when attached to the visual tree.
/// </summary>
public partial class SavedGamesView : UserControl
{
    public SavedGamesView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is SavedGamesViewModel vm)
        {
            _ = vm.EnsureLoadedAsync();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (IsLoaded && DataContext is SavedGamesViewModel vm)
        {
            _ = vm.EnsureLoadedAsync();
        }
    }
}
