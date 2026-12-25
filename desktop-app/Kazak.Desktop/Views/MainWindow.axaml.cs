using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel? _viewModel;
    private MiniHintWindow? _miniHintWindow;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;

        viewModel.MiniWindowOpenChanged += OnMiniWindowOpenChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnMiniWindowOpenChanged(bool open)
    {
        if (open)
        {
            ShowMiniWindow();
        }
        else
        {
            HideMiniWindow();
        }
    }

    private void ShowMiniWindow()
    {
        if (_viewModel == null)
            return;

        if (_miniHintWindow == null)
        {
            _miniHintWindow = new MiniHintWindow(_viewModel);
            _miniHintWindow.UserClosed += () =>
            {
                _miniHintWindow = null;
                _viewModel.SetMiniWindowOpen(false);
            };
            _miniHintWindow.Show();
        }
        else
        {
            _miniHintWindow.Show();
            _miniHintWindow.Activate();
        }
    }

    private void HideMiniWindow()
    {
        if (_miniHintWindow != null)
        {
            var win = _miniHintWindow;
            _miniHintWindow = null;
            win.ForceClose();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.LogText))
        {
            LogScrollViewer?.ScrollToEnd();
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsAdvancedExpanded) &&
                 _viewModel?.IsAdvancedExpanded == true)
        {
            Dispatcher.UIThread.Post(
                () => AdvancedSectionCard?.BringIntoView(),
                DispatcherPriority.Background);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.MiniWindowOpenChanged -= OnMiniWindowOpenChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        HideMiniWindow();
        base.OnClosed(e);
    }
}
