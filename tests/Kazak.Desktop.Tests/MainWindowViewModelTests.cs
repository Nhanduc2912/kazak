using System.Net;
using System.Text;
using System.Text.Json;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;
using Kazak.Desktop.ViewModels;

namespace Kazak.Desktop.Tests;

public sealed class MainWindowViewModelTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task PollOnceAsync_PopulatesStatusAnalysisTop3PvAndBrilliantHighlight()
    {
        var serverSettings = new KazakSettings { Language = "vi", Theme = "dark", BrilliantMode = true };
        var handler = CreateMockBackendHandler(
            () => true,
            () => serverSettings,
            updated => serverSettings = updated,
            () => new AnalysisResult
            {
                Evaluation = 185,
                Classification = "Brilliant",
                Fen = "r1bqkb1r/pppp1ppp/2n2n2/4p1N1/2B1P3/8/PPPP1PPP/RNBQK2R w KQkq - 4 4",
                BrilliantMode = true,
                BrilliantMove = new MoveInfo { Move = "g5f7", Score = 185, Depth = 20, San = "Nxf7", IsBrilliant = true },
                BestMoves =
                [
                    new MoveInfo { Move = "g5f7", Score = 185, Depth = 20, San = "Nxf7", IsBrilliant = true },
                    new MoveInfo { Move = "d2d4", Score = 120, Depth = 20, San = "d4", IsBrilliant = false },
                    new MoveInfo { Move = "e1g1", Score = 95, Depth = 20, San = "O-O", IsBrilliant = false },
                    new MoveInfo { Move = "c2c3", Score = 50, Depth = 20, San = "c3", IsBrilliant = false }
                ],
                Settings = serverSettings
            });

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        await vm.PollOnceAsync();

        Assert.True(vm.IsBackendOnline);
        Assert.True(vm.IsStockfishAlive);
        Assert.True(vm.IsExtensionConnected);
        Assert.True(vm.HasAnalysis);
        Assert.Equal("+1.85", vm.EvalScoreText);
        Assert.True(vm.WhiteAdvantagePercent > 60.0);
        Assert.Equal(3, vm.TopPvLines.Count); // Top 3 only
        Assert.Equal("g5 → f7", vm.TopPvLines[0].MoveText);
        Assert.Equal("Nxf7", vm.TopPvLines[0].SanText);
        Assert.True(vm.TopPvLines[0].IsBrilliant);
        Assert.True(vm.HasBrilliantMove);
        Assert.Equal("g5 → f7", vm.BestMoveHintText);
        Assert.True(vm.BrilliantMode);
    }

    [Fact]
    public async Task TogglingSettings_PersistsViaPutSettingsAndUpdatesThemeAndLanguage()
    {
        var serverSettings = new KazakSettings();
        var putCalls = 0;
        var appliedThemes = new List<string>();
        var miniWindowEvents = new List<bool>();

        var handler = CreateMockBackendHandler(
            () => true,
            () => serverSettings,
            updated =>
            {
                putCalls++;
                serverSettings = updated.Clone();
            },
            () => null);

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm,
            onThemeChanged: t => appliedThemes.Add(t));

        vm.MiniWindowOpenChanged += open => miniWindowEvents.Add(open);

        await vm.PollOnceAsync();

        vm.ShowArrows = false;
        vm.BestMoveOnly = true;
        vm.CompactHint = true;
        vm.BrilliantMode = true;
        vm.DebugLog = true;
        vm.ToggleThemeCommand.Execute(null);
        vm.ToggleLanguageCommand.Execute(null);

        // Explicit flush to guarantee all in-flight PUTs finished.
        var ok = await vm.PersistSettingsAsync();
        Assert.True(ok);

        Assert.True(putCalls >= 1);
        Assert.False(serverSettings.ShowArrows);
        Assert.True(serverSettings.BestMoveOnly);
        Assert.True(serverSettings.CompactHint);
        Assert.True(serverSettings.BrilliantMode);
        Assert.True(serverSettings.DebugLog);
        Assert.Equal("light", serverSettings.Theme);
        Assert.Equal("en", serverSettings.Language);
        Assert.Equal("en", vm.L.Language);
        Assert.Contains("light", appliedThemes);
        Assert.Contains(true, miniWindowEvents);
        Assert.True(vm.IsMiniWindowOpen);

        // Independent mini window toggle does not break CompactHint setting.
        vm.ToggleMiniWindowCommand.Execute(null);
        Assert.False(vm.IsMiniWindowOpen);
        Assert.True(vm.CompactHint);
    }

    [Fact]
    public async Task OfflineChanges_SyncWhenBackendComesOnline()
    {
        var isOnline = false;
        var serverSettings = new KazakSettings();

        var handler = CreateMockBackendHandler(
            () => isOnline,
            () => serverSettings,
            updated => serverSettings = updated.Clone(),
            () => null);

        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.Stopped);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        vm.BrilliantMode = true;
        var savedOffline = await vm.PersistSettingsAsync();
        Assert.False(savedOffline);
        Assert.True(vm.HasSettingsSyncMessage);

        isOnline = true;
        await vm.PollOnceAsync();

        Assert.True(serverSettings.BrilliantMode);
        Assert.False(vm.HasSettingsSyncMessage);
    }

    [Fact]
    public void DebugLog_CapturesBackendOutputBoundedAndClears()
    {
        var handler = new FakeHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.RunningOwned);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        for (var i = 0; i < MainWindowViewModel.MaxLogLines + 10; i++)
        {
            pm.EmitOutput($"line-{i}");
        }

        Assert.Equal(MainWindowViewModel.MaxLogLines, vm.LogLines.Count);
        Assert.Equal("line-10", vm.LogLines[0]);
        Assert.True(vm.HasLogLines);

        vm.ClearLogCommand.Execute(null);
        Assert.Empty(vm.LogLines);
        Assert.False(vm.HasLogLines);
        Assert.Equal(string.Empty, vm.LogText);
    }

    [Fact]
    public async Task AttachedExternalBackend_DisablesStopCommand()
    {
        var handler = CreateMockBackendHandler(() => true, () => new KazakSettings(), _ => { }, () => null);
        using var api = new KazakApiClient("http://localhost:5102", handler);
        using var pm = new FakeBackendProcessManager(BackendProcessState.AttachedExternal);
        using var vm = new MainWindowViewModel(
            new AppStartupOptions { BackendUrl = "http://localhost:5102", AutoStartBackend = false },
            api,
            pm);

        await vm.PollOnceAsync();

        Assert.True(vm.IsAttachedExternal);
        Assert.False(vm.CanStartBackend);
        Assert.False(vm.CanStopBackend);
    }

    private static FakeHttpMessageHandler CreateMockBackendHandler(
        Func<bool> isOnline,
        Func<KazakSettings> getSettings,
        Action<KazakSettings> setSettings,
        Func<AnalysisResult?> getLatest)
    {
        return new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (!isOnline())
                throw new HttpRequestException("Simulated offline backend");

            if (req.RequestUri!.AbsolutePath == "/api/analyze/status")
            {
                var status = new BackendStatusResponse
                {
                    StockfishAlive = true,
                    CacheEntries = 3,
                    Extension = new ExtensionStatus { Connected = true, LastSeenUtc = DateTime.UtcNow }
                };
                return JsonResponse(status);
            }

            if (req.RequestUri.AbsolutePath == "/api/settings")
            {
                if (req.Method == HttpMethod.Get)
                    return JsonResponse(getSettings());

                if (req.Method == HttpMethod.Put)
                {
                    var body = await req.Content!.ReadAsStringAsync(ct);
                    var parsed = JsonSerializer.Deserialize<KazakSettings>(body, JsonOptions)!;
                    setSettings(parsed);
                    return JsonResponse(parsed);
                }
            }

            if (req.RequestUri.AbsolutePath == "/api/analyze/latest")
            {
                var latest = getLatest();
                if (latest == null)
                    return new HttpResponseMessage(HttpStatusCode.NoContent);

                return JsonResponse(latest);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
    }

    private static HttpResponseMessage JsonResponse<T>(T value) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json")
        };

    private sealed class FakeBackendProcessManager : IBackendProcessManager
    {
        public FakeBackendProcessManager(BackendProcessState initialState)
        {
            State = initialState;
        }

        public BackendProcessState State { get; private set; }
        public int? OwnedPid => State == BackendProcessState.RunningOwned ? 12345 : null;
        public bool CanStart => State == BackendProcessState.Stopped;
        public bool CanStop => State == BackendProcessState.RunningOwned;

        public event Action<BackendProcessState>? StateChanged;
        public event Action<string>? OutputReceived;

        public Task<BackendProcessState> StartOrAttachAsync(CancellationToken cancellationToken = default)
        {
            State = BackendProcessState.RunningOwned;
            StateChanged?.Invoke(State);
            return Task.FromResult(State);
        }

        public Task StopOwnedAsync(CancellationToken cancellationToken = default)
        {
            if (State == BackendProcessState.RunningOwned)
            {
                State = BackendProcessState.Stopped;
                StateChanged?.Invoke(State);
            }
            return Task.CompletedTask;
        }

        public void MarkExternalReachability(bool isReachable) { }
        public void EmitOutput(string line) => OutputReceived?.Invoke(line);
        public void Dispose() { }
    }
}
