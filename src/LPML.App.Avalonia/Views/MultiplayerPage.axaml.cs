using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Multiplayer;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版联机页：接 TerracottaCore 的安装状态、房间码生成/规范化与创建/加入动作。
/// 房间真正连上仍需游戏内「对局域网开放」，页面会如实显示核心返回的状态。
/// </summary>
public partial class MultiplayerPage : UserControl
{
    private TerracottaCore? _core;

    public MultiplayerPage()
    {
        InitializeComponent();
        var context = LauncherHost.Context;
        if (context is not null)
        {
            _core = new TerracottaCore(context.Paths, context.Http, new TerracottaSettings());
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_core is null)
        {
            CoreStatus.Text = LauncherHost.Error ?? Lang.T("String.Multi.StatusUnknown");
            return;
        }
        CoreStatus.Text = _core.IsInstalled
            ? Lang.T("String.Multi.Installed") + " · " + Lang.F("String.Multi.VersionFormat", _core.InstalledVersion)
            : Lang.T("String.Multi.NotInstalled");
    }

    private string PlayerName => string.IsNullOrWhiteSpace(PlayerBox.Text)
        ? LauncherHost.Context?.Settings.SelectedAccountId ?? "Player"
        : PlayerBox.Text.Trim();

    private async void Install_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null) return;
        HintText.Text = Lang.T("String.Multi.Installing");
        try
        {
            await _core.InstallAsync();
            UpdateStatus();
            HintText.Text = Lang.T("String.Multi.Installed");
        }
        catch (Exception ex)
        {
            HintText.Text = Lang.F("String.Multi.Err.WarmFailed", ex.Message);
        }
    }

    private async void Uninstall_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null) return;
        var ok = await ConfirmWindow.Ask(Lang.T("String.Multi.UninstallCore"),
            Lang.T("String.Multi.ConfirmUninstall"), this);
        if (!ok) return;
        _core.Uninstall();
        UpdateStatus();
    }

    private void Generate_OnClick(object? sender, RoutedEventArgs e)
    {
        RoomBox.Text = TerracottaCore.GenerateRoomCode();
        HintText.Text = "";
    }

    private async void Create_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null) return;
        HintText.Text = Lang.T("String.Multi.CoreStarting");
        try
        {
            await _core.CreateRoomAsync(null, PlayerName);
            HintText.Text = Lang.T("String.Multi.CreateRoomHint");
        }
        catch (Exception ex)
        {
            HintText.Text = Lang.F("String.Multi.Err.WarmFailed", ex.Message);
        }
    }

    private async void Join_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_core is null) return;
        var normalized = TerracottaCore.NormalizeRoomCode(RoomBox.Text);
        if (normalized.Length == 0)
        {
            HintText.Text = Lang.T("String.Multi.Err.CodeInvalid");
            return;
        }
        HintText.Text = Lang.T("String.Multi.Resolving");
        try
        {
            await _core.JoinRoomAsync(normalized, PlayerName);
            HintText.Text = Lang.F("String.Multi.Resolved", normalized);
        }
        catch (Exception ex)
        {
            HintText.Text = Lang.F("String.Multi.Err.WarmFailed", ex.Message);
        }
    }
}
