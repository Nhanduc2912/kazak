using Avalonia.Controls;
using Avalonia.Input;

namespace Kazak.Desktop.Views.Controls;

public partial class GameReviewWorkspaceView : UserControl
{
    public GameReviewWorkspaceView()
    {
        InitializeComponent();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsFocused && e.Source is not TextBox)
            Focus();
    }
}
