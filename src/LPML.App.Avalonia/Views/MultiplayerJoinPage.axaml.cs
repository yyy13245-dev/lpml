using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Instances;
using LPML.Core.Multiplayer;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 加入房间：把 U/XXXX-XXXX-XXXX-XXXX 邀请码交给联机核心做 P2P 组网。
/// 加入成功后在游戏「多人游戏」列表里会出现陶瓦联机大厅。
/// </summary>
public partial class MultiplayerJoinPage : UserControl
{
    private readonly MainWindow _main;
    private readonly LauncherContext _ctx;
    private readonly TerracottaCore? _core;
    private bool _launching;

    public MultiplayerJoinPage(MainWindow main, LauncherContext ctx)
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

        CodeBox.TextChanged += (_, _) =>
        {
            JoinStatusText.Text = Lang.T("String.Multi.CodeNeedResolve");
            UpdateNotice();
        };

        Loaded += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_ctx.Settings.Terracotta.LastRoomCode) &&
                string.IsNullOrWhiteSpace(CodeBox.Text))
                CodeBox.Text = _ctx.Settings.Terracotta.LastRoomCode;
            UpdateNotice();
        };

        if (_core is not null)
            _core.StateUpdated += (_, state) => Dispatcher.UIThread.Post(() => OnState(state));
    }

    private async void Join_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null) return;
        var code = TerracottaCore.NormalizeRoomCode(CodeBox.Text);
        if (code.Length == 0)
        {
            Notice.Warn(Lang.T("String.Multi.Title"), Lang.T("String.Multi.Err.CodeInvalid"));
            return;
        }

        JoinButton.IsEnabled = false;
        _ctx.Settings.Terracotta.LastRoomCode = code;
        _ctx.Settings.Terracotta.LastMode = TerracottaSessionMode.Join;
        _ctx.Save();

        try
        {
            // 校验位只作提示，不作为拒绝依据：最终由联机核心判定
            JoinStatusText.Text = TerracottaRoomCode.HasValidChecksum(code)
                ? Lang.T("String.Multi.Joining")
                : Lang.T("String.Multi.ChecksumWarning");

            var player = _ctx.Settings.Terracotta.PlayerName?.Trim();
            if (string.IsNullOrWhiteSpace(player)) player = Environment.UserName;

            await _core.JoinRoomAsync(code, player);
            JoinStatusText.Text = Lang.T("String.Multi.StateGuestConnecting");
            UpdateNotice();
            _main.ShowDetail(new MultiplayerRoomPage(_main, _ctx, TerracottaSessionMode.Join));
        }
        catch (OperationCanceledException)
        {
            JoinStatusText.Text = Lang.T("String.Multi.Err.Canceled");
        }
        catch (Exception ex)
        {
            Log.Warn("Multi", $"加入房间失败：{ex.GetType().Name}: {ex.Message}");
            JoinStatusText.Text = Lang.F("String.Multi.Err.ResolveDetail", ex.Message);
            if (MultiplayerCoreRetry.NeedsRestart(_core, _core.IsInstalled))
                ShowRestartFailure(ex.Message);
        }
        finally
        {
            JoinButton.IsEnabled = true;
        }
    }

    private void OnState(TerracottaStateSnapshot state)
    {
        JoinStatusText.Text = StateText(state.Kind, state.Error);
        if (state.Kind != TerracottaStateKind.GuestOk) return;
        var url = _core?.GuestUrl;
        JoinNoticeText.Text = string.IsNullOrWhiteSpace(url)
            ? Lang.T("String.Multi.JoinOkNoUrl")
            : Lang.F("String.Multi.JoinOk", url);
    }

    private static string StateText(TerracottaStateKind kind, string? error) => kind switch
    {
        TerracottaStateKind.CoreStarting => Lang.T("String.Multi.CoreStarting"),
        TerracottaStateKind.HostScanning => Lang.T("String.Multi.StateHostScanning"),
        TerracottaStateKind.HostStarting => Lang.T("String.Multi.StateHostStarting"),
        TerracottaStateKind.HostOk => Lang.T("String.Multi.StateHostOk"),
        TerracottaStateKind.GuestConnecting => Lang.T("String.Multi.StateGuestConnecting"),
        TerracottaStateKind.GuestStarting => Lang.T("String.Multi.StateGuestStarting"),
        TerracottaStateKind.GuestOk => Lang.T("String.Multi.StateGuestOk"),
        TerracottaStateKind.Exception => Lang.F("String.Multi.StateException", error ?? ""),
        _ => Lang.T("String.Multi.StateWaiting")
    };

    /// <summary>选实例直接启动，并带上房间地址，启动后进服时自动连到联机大厅。</summary>
    private async void LaunchJoin_OnClick(object? sender, RoutedEventArgs e)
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
            if (!string.IsNullOrWhiteSpace(_core?.GuestUrl))
                PendingSessionStore.RequestedAddress = _core.GuestUrl;
            var result = await launcher.LaunchAsync(instance, false);
            JoinStatusText.Text = result.Success
                ? Lang.F("String.Multi.JoinLaunched", instance.Name)
                : Lang.T("String.Msg.Play.LaunchFailedPrefix") + result.ErrorMessage;
        }
        finally
        {
            _launching = false;
        }
    }

    private void UpdateNotice()
    {
        JoinNoticeText.Text = string.IsNullOrWhiteSpace(CodeBox.Text)
            ? Lang.T("String.Multi.OneClickNoticePending")
            : Lang.T("String.Multi.RoomCodeFormat");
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

    private void Back_OnClick(object? sender, RoutedEventArgs e) => GoBack();

    private async void GoBack()
    {
        if (_core is not null && _core.IsRunning && _core.HasActiveRoom &&
            !await Notice.AskAsync(Lang.F("String.Multi.ConfirmLeave", Lang.T("String.Multi.JoinRoom")))) return;
        if (_core is not null) _ = _core.ExitRoomAsync();
        PendingSessionStore.RequestedAddress = null;
        _main.ShowMultiplayer();
    }
}
