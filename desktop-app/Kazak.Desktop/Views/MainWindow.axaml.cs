using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Views;

public partial class MainWindow : Window
{
    public const double CompactLiveMinWidth = 440;
    public const double CompactLiveDefaultWidth = 500;
    public const double WideWorkspaceMinWidth = 860;
    public const double WideWorkspaceDefaultWidth = 980;
    public const double SafeMaximizedFallbackMargin = 6.0;

    private readonly MainWindowViewModel? _viewModel;
    private MiniHintWindow? _miniHintWindow;
    private double _lastLiveWidth = CompactLiveDefaultWidth;
    private double _lastWideWidth = WideWorkspaceDefaultWidth;
    private bool _lastWideMode;
    private bool _isAdjustingWindowWidth;

    public MainWindow()
    {
        InitializeComponent();
        SyncWindowChromeMetrics();
    }

    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        _viewModel = viewModel;
        _lastWideMode = RequiresWideLayout(viewModel);
        DataContext = viewModel;

        viewModel.SetClipboardWriter(CopyToClipboardAsync);
        viewModel.MiniWindowOpenChanged += OnMiniWindowOpenChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AddHandler(KeyDownEvent, OnWindowKeyDownTunnel, RoutingStrategies.Tunnel);

        SyncWindowChromeMetrics();
        ApplyWindowLayoutErgonomics(forceUpdate: true);
    }

    private static bool RequiresWideLayout(MainWindowViewModel? vm) =>
        vm != null && (vm.ActiveTab != WorkspaceTab.Live || vm.IsLiveBoardOpen);

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.Source is Visual sourceVisual && sourceVisual.FindAncestorOfType<Button>(includeSelf: true) != null)
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximizeRestore();
            e.Handled = true;
            return;
        }

        if (WindowState != WindowState.FullScreen)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnMinimizeClicked(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreClicked(object? sender, RoutedEventArgs e)
    {
        ToggleMaximizeRestore();
    }

    private void OnCloseWindowClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void SyncWindowChromeMetrics()
    {
        var isMaximized = WindowState == WindowState.Maximized;
        if (_viewModel != null)
        {
            _viewModel.IsWindowMaximized = isMaximized;
        }

        if (WindowChromeRootBorder == null)
            return;

        if (isMaximized)
        {
            var m = OffScreenMargin;
            var left = Math.Max(SafeMaximizedFallbackMargin, m.Left);
            var top = Math.Max(SafeMaximizedFallbackMargin, m.Top);
            var right = Math.Max(SafeMaximizedFallbackMargin, m.Right);
            var bottom = Math.Max(SafeMaximizedFallbackMargin, m.Bottom);
            WindowChromeRootBorder.BorderThickness = new Thickness(0);
            WindowChromeRootBorder.Padding = new Thickness(left, top, right, bottom);
        }
        else
        {
            WindowChromeRootBorder.BorderThickness = new Thickness(1);
            WindowChromeRootBorder.Padding = new Thickness(0);
        }
    }

    private void OnWindowKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (_viewModel == null)
            return;

        // Do not hijack arrow keys / F while typing in a TextBox.
        if (FocusManager?.GetFocusedElement() is TextBox)
            return;

        if (e.KeyModifiers != KeyModifiers.None)
            return;

        if (_viewModel.ActiveTab == WorkspaceTab.ReviewBoard)
        {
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
        else if (_viewModel.ActiveTab == WorkspaceTab.Live && _viewModel.IsLiveBoardOpen)
        {
            switch (e.Key)
            {
                case Key.Left:
                    _viewModel.LiveBoardPrevMoveCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Right:
                    _viewModel.LiveBoardNextMoveCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Home:
                    _viewModel.LiveBoardFirstMoveCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.End:
                    _viewModel.LiveBoardLastMoveCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.F:
                    _viewModel.FlipLiveBoardCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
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

        if (change.Property == WindowStateProperty || change.Property == OffScreenMarginProperty)
        {
            SyncWindowChromeMetrics();
        }

        if (!_isAdjustingWindowWidth &&
            change.Property == WidthProperty &&
            WindowState == WindowState.Normal &&
            !double.IsNaN(Width) &&
            Width > 0)
        {
            if (!_lastWideMode)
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

    private void ApplyWindowLayoutErgonomics(bool forceUpdate = false)
    {
        if (LiveWorkspaceGrid != null)
        {
            LiveWorkspaceGrid.ColumnDefinitions = new ColumnDefinitions(
                _viewModel?.IsLiveBoardOpen == true ? "0.94*,1.06*" : "*,0");
        }

        var nextWide = RequiresWideLayout(_viewModel);
        if (!forceUpdate && _lastWideMode == nextWide)
            return;

        _isAdjustingWindowWidth = true;
        try
        {
            if (!forceUpdate && WindowState == WindowState.Normal && !double.IsNaN(Width) && Width > 0)
            {
                if (!_lastWideMode)
                {
                    _lastLiveWidth = Math.Clamp(Width, CompactLiveMinWidth, 680);
                }
                else
                {
                    _lastWideWidth = Math.Max(Width, WideWorkspaceMinWidth);
                }
            }

            if (!nextWide)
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

            _lastWideMode = nextWide;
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
        else if ((e.PropertyName == nameof(MainWindowViewModel.ActiveTab) ||
                  e.PropertyName == nameof(MainWindowViewModel.IsLiveBoardOpen)) &&
                 _viewModel != null)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                ApplyWindowLayoutErgonomics();
            }
            else
            {
                Dispatcher.UIThread.Post(() => ApplyWindowLayoutErgonomics());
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
