using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;
using Kazak.Desktop.Views;

namespace Kazak.Desktop;

public partial class App : Application
{
    private MainWindowViewModel? _viewModel;
    private BackendProcessManager? _processManager;
    private KazakApiClient? _apiClient;
    private KazakHubClient? _hubClient;
    private BrowserLauncherService? _browserLauncher;
    private AppUpdaterService? _appUpdater;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var options = RepoLocator.ParseStartupOptions(Program.StartupArgs);
            _apiClient = new KazakApiClient(options.BackendUrl);
            _hubClient = new KazakHubClient();
            _browserLauncher = new BrowserLauncherService();
            _processManager = new BackendProcessManager(options, _apiClient);
            _appUpdater = new AppUpdaterService();
            var localization = new LocalizationService();

            _viewModel = new MainWindowViewModel(
                options,
                _apiClient,
                _processManager,
                localization,
                marshalToUi: action => Dispatcher.UIThread.Post(action),
                onThemeChanged: ApplyTheme,
                appUpdater: _appUpdater,
                requestAppShutdown: () => Dispatcher.UIThread.Post(() => desktop.Shutdown()),
                autoCheckUpdatesOnStartup: true,
                hubClient: _hubClient,
                browserLauncher: _browserLauncher);

            ApplyTheme(_viewModel.Theme);

            var mainWindow = new MainWindow(_viewModel);
            desktop.MainWindow = mainWindow;

            desktop.ShutdownRequested += (_, _) => CleanupResources();
            mainWindow.Closed += (_, _) => CleanupResources();

            _ = _viewModel.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void ApplyTheme(string theme)
    {
        var variant = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase)
            ? ThemeVariant.Light
            : ThemeVariant.Dark;

        if (Dispatcher.UIThread.CheckAccess())
        {
            RequestedThemeVariant = variant;
        }
        else
        {
            Dispatcher.UIThread.Post(() => RequestedThemeVariant = variant);
        }
    }

    private void CleanupResources()
    {
        var vm = Interlocked.Exchange(ref _viewModel, null);
        vm?.Dispose();

        var hub = Interlocked.Exchange(ref _hubClient, null);
        hub?.Dispose();

        var pm = Interlocked.Exchange(ref _processManager, null);
        pm?.Dispose();

        var api = Interlocked.Exchange(ref _apiClient, null);
        api?.Dispose();

        var updater = Interlocked.Exchange(ref _appUpdater, null);
        updater?.Dispose();
    }
}
