using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Instances;
using LPML.Core.Launch;
using LPML.Core.Multiplayer;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 创建房间：端口从游戏日志里识别（语言无关），识别错了也能手改；
/// 成功后跳到独立的房间页。
/// </summary>
public partial class MultiplayerCreatePage : UserControl
{
    private readonly MainWindow _main;
    private readonly LauncherContext _ctx;
    private readonly TerracottaCore? _core;
    private readonly EventHandler<string> _onGameLine;
    private bool _launching;

    public MultiplayerCreatePage(MainWindow main, LauncherContext ctx)
    {
        _main = main;
        _ctx = ctx;
        _core = MultiplayerSession.Core;
        InitializeComponent();

        var instances = ctx.Instances.Instances;
        InstanceCombo.ItemsSource = instances;
        var last = string.IsNullOrWhiteSpace(ctx.Settings.SelectedInstanceId)
            ? null
            : ctx.Instances.Find(ctx.Settings.SelectedInstanceId);
        InstanceCombo.SelectedItem = last ?? instances.FirstOrDefault();

        _onGameLine = (_, line) =>
        {
            if (!GamePortDetector.TryDetectBracket(line, out var port)) return;
            Dispatcher.UIThread.Post(() => FillPort(port));
        };

        Loaded += (_, _) =>
        {
            GameOutputHub.LinePushed += _onGameLine;
            ScanExisting();
        };
        Unloaded += (_, _) => GameOutputHub.LinePushed -= _onGameLine;

        if (_core is not null)
        {
            _core.StateUpdated += (_, state) =>
                Dispatcher.UIThread.Post(() => LaunchStatusDetail.Text = StateText(state.Kind));
        }
    }

    private static string StateText(TerracottaStateKind kind) => kind switch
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

    private void FillPort(int port)
    {
        PortBox.Text = port.ToString(CultureInfo.InvariantCulture);
        LaunchStatusBorder.IsVisible = true;
        LaunchStatusDetail.Text = Lang.F("String.Multi.PortDetected", PortBox.Text);
        LaunchStatusDetail.Foreground = new SolidColorBrush(Color.Parse("#7C6BFF"));
    }

    private void ScanExisting()
    {
        var port = GamePortDetector.Scan(GameOutputHub.Recent());
        if (port.HasValue) FillPort(port.Value);
    }

    private void FillDetected_OnClick(object? sender, RoutedEventArgs e)
    {
        var port = GamePortDetector.Scan(GameOutputHub.Recent());
        if (port.HasValue) FillPort(port.Value);
        else Notice.Info(Lang.T("String.Multi.Title"), Lang.T("String.Multi.Err.NoDetectionYet"));
    }

    /// <summary>启动选中的实例：走统一的启动编排，日志会进 GameOutputHub，供端口识别使用。</summary>
    private async void Launch_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_launching) return;
        if (InstanceCombo.SelectedItem is not GameInstance instance)
        {
            Notice.Info(Lang.T("String.Multi.Title"), Lang.T("String.Msg.Play.SelectInstanceFirst"));
            return;
        }
        var launcher = LauncherHost.Launcher;
        if (launcher is null) return;

        _launching = true;
        try
        {
            LaunchStatusBorder.IsVisible = true;
            LaunchStatusText.Text = Lang.T("String.Multi.DetectingPort");
            LaunchStatusDetail.Text = Lang.T("String.Msg.Play.Launching");

            var result = await launcher.LaunchAsync(instance, false);
            if (!result.Success)
            {
                LaunchStatusText.Text = Lang.T("String.Msg.Play.LaunchFailedPrefix") + result.ErrorMessage;
                return;
            }
            LaunchStatusText.Text = Lang.F("String.Multi.LaunchSuccess", instance.Name);
            LaunchStatusDetail.Text = Lang.T("String.Multi.DetectingPort");
            ScanExisting();
        }
        finally
        {
            _launching = false;
        }
    }

    private async void Generate_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null) return;
        if (!GenerateButton.IsEnabled) return;
        GenerateButton.IsEnabled = false;
        try
        {
            var raw = (PortBox.Text ?? "").Trim();
            var port = 0;
            if (raw.Length > 0)
            {
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) ||
                    port is <= 0 or > 65535)
                {
                    Notice.Warn(Lang.T("String.Multi.Title"), Lang.T("String.Multi.Err.PortInvalid"));
                    return;
                }
            }

            var fixedCode = _ctx.Settings.Terracotta.FixedRoomCode?.Trim();
            var player = _ctx.Settings.Terracotta.PlayerName?.Trim();
            if (string.IsNullOrWhiteSpace(player)) player = Environment.UserName;

            await _core.CreateRoomAsync(string.IsNullOrWhiteSpace(fixedCode) ? null : fixedCode, player, port);

            _ctx.Settings.Terracotta.LastMode = TerracottaSessionMode.Create;
            _ctx.Save();
            _main.ShowDetail(new MultiplayerRoomPage(_main, _ctx, TerracottaSessionMode.Create));
        }
        catch (OperationCanceledException)
        {
            Notice.Info(Lang.T("String.Multi.Title"), Lang.T("String.Multi.Err.Canceled"));
        }
        catch (Exception ex)
        {
            Log.Warn("Multi", $"创建房间失败：{ex.GetType().Name}: {ex.Message}");
            Notice.Warn(Lang.T("String.Multi.Title"), ex.Message);
            if (MultiplayerCoreRetry.NeedsRestart(_core, _core.IsInstalled))
                ShowRestartFailure(ex.Message);
        }
        finally
        {
            GenerateButton.IsEnabled = true;
        }
    }

    private void ShowRestartFailure(string message)
    {
        RestartPanel.IsVisible = true;
        RestartButton.IsVisible = true;
        RestartStatusText.Text = message;
    }

    private async void RestartCore_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null || !RestartButton.IsEnabled) return;
        RestartStatusText.Text = Lang.T("String.Multi.RestartingCore");
        await MultiplayerCoreRetry.RunAsync(
            _core,
            busy => { RestartButton.IsEnabled = !busy; },
            () =>
            {
                RestartStatusText.Text = Lang.T("String.Multi.RestartCoreOk");
                RestartButton.IsVisible = false;
            },
            message => ShowRestartFailure(message));
    }

    private void Back_OnClick(object? sender, RoutedEventArgs e)
    {
        PendingSessionStore.RequestedAddress = null;
        _main.ShowMultiplayer();
    }
}
