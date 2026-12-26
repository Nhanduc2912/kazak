using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Views;

public partial class MainWindow : Window
{
    public const double CompactLiveMinWidth = 440;
    public const double CompactLiveDefaultWidth = 500;
    public const double WideWorkspaceMinWidth = 860;
    public const double WideWorkspaceDefaultWidth = 980;

    private readonly MainWindowViewModel? _viewModel;
    private MiniHintWindow? _miniHintWindow;
    private double _lastLiveWidth = CompactLiveDefaultWidth;
    private double _lastWideWidth = WideWorkspaceDefaultWidth;
    private WorkspaceTab _lastAppliedTab = WorkspaceTab.Live;
    private bool _isAdjustingWindowWidth;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        _viewModel = viewModel;
        _lastAppliedTab = viewModel.ActiveTab;
        DataContext = viewModel;

        viewModel.SetClipboardWriter(CopyToClipboardAsync);
        viewModel.MiniWindowOpenChanged += OnMiniWindowOpenChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AddHandler(KeyDownEvent, OnWindowKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    private void OnWindowKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (_viewModel == null || _viewModel.ActiveTab != WorkspaceTab.ReviewBoard)
            return;

        // Do not hijack arrow keys / F while the user is typing in a TextBox (e.g. PGN import or search).
        if (FocusManager?.GetFocusedElement() is TextBox)
            return;

        if (e.KeyModifiers != KeyModifiers.None)
            return;

        var review = _viewModel.ReviewWorkspace;
        if (review == null)
            return;

        switch (e.Key)
        {
            case Key.Left:
                if (review.PreviousMoveCommand.CanExecute(null))
                {
                    review.PreviousMoveCommand.Execute(null);
                    e.Handled = true;
                }
                break;
            case Key.Right:
                if (review.NextMoveCommand.CanExecute(null))
                {
                    review.NextMoveCommand.Execute(null);
                    e.Handled = true;
                }
                break;
            case Key.Home:
                if (review.FirstMoveCommand.CanExecute(null))
                {
                    review.FirstMoveCommand.Execute(null);
                    e.Handled = true;
                }
                break;
            case Key.End:
                if (review.LastMoveCommand.CanExecute(null))
                {
                    review.LastMoveCommand.Execute(null);
                    e.Handled = true;
                }
                break;
            case Key.F:
                if (review.FlipBoardCommand.CanExecute(null))
                {
                    review.FlipBoardCommand.Execute(null);
                    e.Handled = true;
                }
                break;
        }
    }

    private Task CopyToClipboardAsync(string text)
    {
        if (string.IsNullOrEmpty(text))
            return Task.CompletedTask;

        if (Dispatcher.UIThread.CheckAccess())
        {
            return TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(
            () => TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (!_isAdjustingWindowWidth &&
            change.Property == WidthProperty &&
            WindowState == WindowState.Normal &&
            !double.IsNaN(Width) &&
            Width > 0)
        {
            if (_lastAppliedTab == WorkspaceTab.Live)
            {
                _lastLiveWidth = Math.Clamp(Width, CompactLiveMinWidth, 680);
            }
            else
            {
                _lastWideWidth = Math.Max(Width, WideWorkspaceMinWidth);
            }
        }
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

    private void ApplyTabWindowErgonomics(WorkspaceTab nextTab)
    {
        if (_lastAppliedTab == nextTab)
            return;

        var wasLive = _lastAppliedTab == WorkspaceTab.Live;
        var isLive = nextTab == WorkspaceTab.Live;

        _isAdjustingWindowWidth = true;
        try
        {
            if (WindowState == WindowState.Normal && !double.IsNaN(Width) && Width > 0)
            {
                if (wasLive)
                {
                    _lastLiveWidth = Math.Clamp(Width, CompactLiveMinWidth, 680);
                }
                else
                {
                    _lastWideWidth = Math.Max(Width, WideWorkspaceMinWidth);
                }
            }

            if (isLive)
            {
                MinWidth = CompactLiveMinWidth;
                if (WindowState == WindowState.Normal)
                {
                    Width = Math.Clamp(_lastLiveWidth, CompactLiveMinWidth, 680);
                }
            }
            else
            {
                MinWidth = WideWorkspaceMinWidth;
                if (WindowState == WindowState.Normal && (double.IsNaN(Width) || Width < _lastWideWidth))
                {
                    Width = Math.Max(WideWorkspaceDefaultWidth, _lastWideWidth);
                }
            }

            _lastAppliedTab = nextTab;
        }
        finally
        {
            _isAdjustingWindowWidth = false;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.LogText))
        {
            LogScrollViewer?.ScrollToEnd();
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.ActiveTab) && _viewModel != null)
        {
            var nextTab = _viewModel.ActiveTab;
            if (Dispatcher.UIThread.CheckAccess())
            {
                ApplyTabWindowErgonomics(nextTab);
            }
            else
            {
                Dispatcher.UIThread.Post(() => ApplyTabWindowErgonomics(nextTab));
            }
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
        RemoveHandler(KeyDownEvent, OnWindowKeyDownTunnel);
        if (_viewModel != null)
        {
            _viewModel.MiniWindowOpenChanged -= OnMiniWindowOpenChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        HideMiniWindow();
        base.OnClosed(e);
    }
}
