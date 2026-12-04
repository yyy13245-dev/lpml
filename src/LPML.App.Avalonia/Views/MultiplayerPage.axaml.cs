using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Multiplayer;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 联机入口页：下载 / 管理联机核心，然后选「创建房间」或「加入房间」。
/// 与 WPF 版同一套流程：首次进入预热核心，状态实时刷新，失败给重试入口。
/// </summary>
public partial class MultiplayerPage : UserControl
{
    private readonly LauncherContext? _ctx;
    private readonly TerracottaCore? _core;
    private readonly Progress<DownloadAggregate> _installProgress;
    private bool _busy;
    private bool _coreStartFailed;
    private bool _restarting;
    private static readonly object WarmLock = new();
    private static bool _warmStarted;

    public MultiplayerPage()
    {
        InitializeComponent();
        _ctx = LauncherHost.Context;
        if (_ctx is not null)
        {
            _core = MultiplayerSession.Core;
            _core.StateUpdated += (_, _) => Dispatcher.UIThread.Post(Refresh);
        }
        _installProgress = new Progress<DownloadAggregate>(OnInstallProgress);

        Loaded += (_, _) =>
        {
            Refresh();
            TryWarmCoreOnce();
        };
    }

    private MainWindow? Host => TopLevel.GetTopLevel(this) as MainWindow;

    /// <summary>本次启动第一次打开联机页时唤醒核心，把等待提前到进页面时。</summary>
    private void TryWarmCoreOnce()
    {
        if (_core is null) return;
        lock (WarmLock)
        {
            if (_warmStarted) return;
            if (!_core.IsInstalled) return;
            if (_core.IsRunning && _core.ApiPort > 0) return;
            _warmStarted = true;
        }

        _ = Task.Run(() =>
        {
            try
            {
                _core.EnsureDaemon();
                Log.Info("Multi", "首次打开联机功能，核心预热完成");
                Dispatcher.UIThread.Post(() =>
                {
                    _coreStartFailed = false;
                    CoreErrorText.IsVisible = false;
                    Refresh();
                });
            }
            catch (Exception ex)
            {
                Log.Warn("Multi", $"首次预热联机核心失败：{ex.GetType().Name}: {ex.Message}");
                Dispatcher.UIThread.Post(() =>
                {
                    if (!MultiplayerCoreRetry.NeedsRestart(_core, _core.IsInstalled)) return;
                    ShowStartFailure(Lang.F("String.Multi.Err.WarmFailed", ex.Message));
                    Refresh();
                });
            }
        });
    }

    public void Refresh()
    {
        var context = _ctx;
        var core = _core;
        if (context is null || core is null) return;

        var installed = core.IsInstalled;
        var starting = core.StateKind == TerracottaStateKind.CoreStarting;
        CoreDot.Background = new SolidColorBrush(Color.Parse(installed || starting ? "#7C6BFF" : "#7C7C90"));
        CoreStatusText.Text = starting
            ? Lang.T("String.Multi.CoreStarting")
            : installed ? Lang.T("String.Multi.Installed") : Lang.T("String.Multi.NotInstalled");
        CoreVersionText.Text = starting
            ? Lang.T("String.Multi.CoreStartingHint")
            : installed && !string.IsNullOrEmpty(core.InstalledVersion)
                ? Lang.F("String.Multi.VersionFormat", core.InstalledVersion) +
                  (core.IsRunning ? " · " + StateText() : "")
                : "";
        CoreActionButton.Content = installed
            ? Lang.T("String.Multi.UninstallCore")
            : Lang.T("String.Multi.DownloadCore");
        CoreActionButton.IsEnabled = !starting && !_busy;

        var version = string.IsNullOrWhiteSpace(context.Settings.Terracotta.VersionOverride)
            ? TerracottaDefaults.Version
            : context.Settings.Terracotta.VersionOverride.Trim();
        DefaultRouteText.Text = Lang.F("String.Multi.DefaultRoute", version, TerracottaPlatform.Classifier());

        var canRestart = installed && !starting && !_restarting
            && (_warmStarted || _coreStartFailed)
            && MultiplayerCoreRetry.NeedsRestart(core, installed);
        CoreRestartRow.IsVisible = canRestart;
        if (canRestart) CoreRestartHint.Text = Lang.T("String.Multi.RestartCoreHint");
    }

    private string StateText() => _core is null ? "" : _core.StateKind switch
    {
        TerracottaStateKind.CoreStarting => Lang.T("String.Multi.CoreStarting"),
        TerracottaStateKind.HostScanning => Lang.T("String.Multi.StateHostScanning"),
        TerracottaStateKind.HostStarting => Lang.T("String.Multi.StateHostStarting"),
        TerracottaStateKind.HostOk => Lang.T("String.Multi.StateHostOk"),
        TerracottaStateKind.GuestConnecting => Lang.T("String.Multi.StateGuestConnecting"),
        TerracottaStateKind.GuestStarting => Lang.T("String.Multi.StateGuestStarting"),
        TerracottaStateKind.GuestOk => Lang.T("String.Multi.StateGuestOk"),
        TerracottaStateKind.Exception => Lang.F("String.Multi.StateException", ""),
        _ => Lang.T("String.Multi.StateWaiting")
    };

    /// <summary>侧栏 / 关闭窗口离开时：房间还开着就先问一次。</summary>
    public async Task<bool> ConfirmLeaveAsync()
    {
        if (_core is null || !_core.IsRunning || !_core.HasActiveRoom) return true;
        if (!await Notice.AskAsync(Lang.F("String.Multi.ConfirmLeave", Lang.T("String.Multi.CreateRoom")))) return false;
        _core.Stop();
        return true;
    }

    private async void CoreConfigure_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_ctx is null) return;
        await MultiplayerCoreDialog.ShowAsync(Host, _ctx);
        Refresh();
    }

    private async void CoreAction_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _core is null) return;

        if (_core.IsInstalled)
        {
            if (!await Notice.AskAsync(Lang.T("String.Multi.ConfirmUninstall"))) return;
            if (_core.IsRunning) await Task.Run(() => _core.Stop());
            _core.Uninstall();
            Refresh();
            return;
        }

        _busy = true;
        CoreActionButton.IsEnabled = false;
        CoreProgressBorder.IsVisible = true;
        CoreErrorText.IsVisible = false;
        try
        {
            await _core.InstallAsync(
                expectedChecksum: _ctx?.Settings.Terracotta.ExpectedChecksum,
                progress: _installProgress,
                token: CancellationToken.None);
            Refresh();
            TryWarmCoreOnce();
        }
        catch (OperationCanceledException)
        {
            ShowError(Lang.T("String.Multi.Err.Canceled"));
        }
        catch (Exception ex)
        {
            Log.Warn("Multi", $"联机核心安装失败：{ex.GetType().Name}: {ex.Message}");
            ShowError(Lang.F("String.Multi.Err.InstallFailed", ex.Message));
        }
        finally
        {
            _busy = false;
            CoreActionButton.IsEnabled = _core.StateKind != TerracottaStateKind.CoreStarting;
        }
    }

    private void ShowError(string text)
    {
        _coreStartFailed = false;
        CoreErrorText.Text = text;
        CoreErrorText.IsVisible = true;
        CoreRestartRow.IsVisible = false;
    }

    private void ShowStartFailure(string text)
    {
        _coreStartFailed = true;
        CoreErrorText.Text = text;
        CoreErrorText.IsVisible = true;
    }

    private async void CoreRestart_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null || _restarting || _busy) return;
        CoreRestartRow.IsVisible = false;
        CoreErrorText.Text = Lang.T("String.Multi.RestartingCore");
        CoreErrorText.IsVisible = true;

        await MultiplayerCoreRetry.RunAsync(
            _core,
            busy => { _restarting = busy; CoreRestartButton.IsEnabled = !busy; },
            () =>
            {
                _coreStartFailed = false;
                CoreErrorText.IsVisible = false;
                Refresh();
            },
            message =>
            {
                ShowStartFailure(message);
                Refresh();
            });

        Refresh();
    }

    private void OnInstallProgress(DownloadAggregate aggregate)
    {
        CoreProgressBar.Value = aggregate.TotalBytes > 0
            ? aggregate.ReceivedBytes * 100.0 / aggregate.TotalBytes
            : 0;
        CoreProgressText.Text = aggregate.TotalBytes > 0
            ? $"{FileHelper.HumanSize(aggregate.ReceivedBytes)} / {FileHelper.HumanSize(aggregate.TotalBytes)}"
            : aggregate.Summary;
    }

    private void GoCreate_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_ctx is null) return;
        Host?.ShowDetail(new MultiplayerCreatePage(Host!, _ctx));
    }

    private void GoJoin_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_ctx is null) return;
        Host?.ShowDetail(new MultiplayerJoinPage(Host!, _ctx));
    }
}

/// <summary>
/// 联机核心的共享实例：入口页创建，创建 / 加入 / 房间页复用同一个核心，
/// 避免每页各起一份进程。与 WPF 版「核心由入口页持有」的约定一致。
/// </summary>
internal static class MultiplayerSession
{
    private static TerracottaCore? _core;
    private static readonly object Sync = new();

    public static TerracottaCore? Core
    {
        get
        {
            var context = LauncherHost.Context;
            if (context is null) return null;
            lock (Sync)
            {
                return _core ??= new TerracottaCore(context.Paths, context.Http, context.Settings.Terracotta);
            }
        }
    }
}
