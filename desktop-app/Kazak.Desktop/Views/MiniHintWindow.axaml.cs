using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Views;

public partial class MiniHintWindow : Window
{
    private bool _forceClosing;

    public event Action? UserClosed;

    public MiniHintWindow()
    {
        InitializeComponent();
        Position = new PixelPoint(40, 40);
    }

    public MiniHintWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    public void ForceClose()
    {
        _forceClosing = true;
        Close();
    }

    private void OnDragPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (!_forceClosing)
        {
            UserClosed?.Invoke();
        }
    }
}
