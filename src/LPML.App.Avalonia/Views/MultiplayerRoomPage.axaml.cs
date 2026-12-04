using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.Core;
using LPML.Core.Multiplayer;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 房间页：创建 / 加入成功后跳转到这里。关闭房间与返回都会结束当前房间，区别只在文案。
/// </summary>
public partial class MultiplayerRoomPage : UserControl
{
    private readonly MainWindow _main;
    private readonly TerracottaCore? _core;
    private readonly TerracottaSessionMode _mode;
    private readonly EventHandler<TerracottaStateSnapshot>? _onState;
    private readonly EventHandler<string>? _onCode;
    private bool _closing;

    public MultiplayerRoomPage(MainWindow main, LauncherContext ctx, TerracottaSessionMode mode)
    {
        _main = main;
        _core = MultiplayerSession.Core;
        _mode = mode;
        InitializeComponent();

        if (_core is not null)
        {
            _onState = (_, _) => Dispatcher.UIThread.Post(Refresh);
            _onCode = (_, _) => Dispatcher.UIThread.Post(Refresh);
            _core.StateUpdated += _onState;
            _core.RoomCodeChanged += _onCode;
        }
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => Detach();
    }

    private bool IsHost => _mode == TerracottaSessionMode.Create;

    private string ModeText() => IsHost ? Lang.T("String.Multi.CreateRoom") : Lang.T("String.Multi.JoinRoom");

    private void Refresh()
    {
        var core = _core;
        if (core is null) return;

        TitleText.Text = IsHost
            ? Lang.T("String.Multi.Room.TitleHost")
            : Lang.T("String.Multi.Room.TitleGuest");
        HintText.Text = IsHost
            ? Lang.T("String.Multi.Room.HintHost")
            : Lang.T("String.Multi.Room.HintGuest");
        ActionHint.Text = IsHost
            ? Lang.T("String.Multi.Room.ActionHost")
            : Lang.T("String.Multi.Room.ActionGuest");
        CloseButton.Content = IsHost
            ? Lang.T("String.Multi.Room.CloseRoom")
            : Lang.T("String.Multi.Room.LeaveRoom");

        StateText.Text = StateTextFor(core.StateKind);
        CodeBorder.IsVisible = IsHost;
        RoomCodeText.Text = string.IsNullOrWhiteSpace(core.RoomCode)
            ? Lang.T("String.Multi.Room.WaitingCode") : core.RoomCode;

        UrlBorder.IsVisible = !IsHost && !string.IsNullOrWhiteSpace(core.GuestUrl);
        UrlText.Text = core.GuestUrl ?? "";
        PeerList.ItemsSource = core.Peers;
    }

    private static string StateTextFor(TerracottaStateKind kind) => kind switch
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

    /// <summary>侧栏 / 关闭窗口导致离开时，也把房间结束掉。</summary>
    public async Task<bool> ConfirmLeaveAsync()
    {
        if (_closing) return true;
        if (_core is null) return true;
        if (_core.HasActiveRoom &&
            !await Notice.AskAsync(Lang.F("String.Multi.ConfirmLeave", ModeText()))) return false;
        _closing = true;
        _ = _core.ExitRoomAsync();
        return true;
    }

    private async void Close_OnClick(object? sender, RoutedEventArgs e) => await LeaveAsync();

    private async void Back_OnClick(object? sender, RoutedEventArgs e) => await LeaveAsync();

    private async Task LeaveAsync()
    {
        if (_closing) return;
        if (_core is not null && _core.HasActiveRoom &&
            !await Notice.AskAsync(Lang.F("String.Multi.ConfirmLeave", ModeText()))) return;
        _closing = true;
        try
        {
            if (_core is not null) await _core.ExitRoomAsync();
        }
        catch (Exception ex)
        {
            Log.Warn("Multi", $"关闭房间失败：{ex.GetType().Name}: {ex.Message}");
        }
        _main.ShowMultiplayer();
    }

    private async void Copy_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null) return;
            var transfer = new global::Avalonia.Input.DataTransfer();
            transfer.Add(global::Avalonia.Input.DataTransferItem.CreateText(RoomCodeText.Text ?? ""));
            await clipboard.SetDataAsync(transfer);
            Notice.Info(Lang.T("String.Multi.Title"), Lang.T("String.Multi.Copied"));
        }
        catch (Exception ex)
        {
            Log.Warn("Multi", $"复制邀请码失败：{ex.Message}");
        }
    }

    private void Detach()
    {
        if (_core is null) return;
        if (_onState is not null) _core.StateUpdated -= _onState;
        if (_onCode is not null) _core.RoomCodeChanged -= _onCode;
    }
}
