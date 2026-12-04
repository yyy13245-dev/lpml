using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Auth;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 账户登录小窗口：微软 / 离线 / 外置 / LittleSkin 四种方式各自一页，
/// 由账户页左侧导航按钮按 kind 弹出，主页面始终保留完整的账户列表。与 WPF 版一致。
/// </summary>
public partial class AccountLoginWindow : Window
{
    private readonly string _kind;
    private string? _verifyUri;
    private CancellationTokenSource? _loginCts;

    private static LauncherContext? Context => LauncherHost.Context;

    public AccountLoginWindow()
    {
        InitializeComponent();
        _kind = "offline";
    }

    public AccountLoginWindow(string kind)
    {
        _kind = kind;
        InitializeComponent();

        var context = Context;
        TitleText.Text = kind switch
        {
            "offline" => Lang.T("String.Account.TabOffline"),
            "yggdrasil" => Lang.T("String.Account.TabYggdrasil"),
            "littleskin" => Lang.T("String.Account.LittleSkinTitle"),
            _ => Lang.T("String.Account.TabMicrosoft")
        };
        PaneMicrosoft.IsVisible = kind == "microsoft";
        PaneOffline.IsVisible = kind == "offline";
        PaneYggdrasil.IsVisible = kind == "yggdrasil";
        PaneLittleSkin.IsVisible = kind == "littleskin";

        if (context is not null)
        {
            ClientIdBox.Text = context.Settings.Account.MicrosoftClientId ?? "";
            LittleSkinServerBox.Text = context.Settings.Account.LittleSkinServer;
        }
        OfflineUuidHint.Text = Lang.T("String.Account.UuidAutoHint");

        if (PaneMicrosoft.IsVisible)
            ClientIdBox.LostFocus += (_, _) => SaveClientId();
        OfflineUuidBox.TextChanged += (_, _) => UpdateUuidHint();

        Closed += (_, _) => _loginCts?.Cancel();
    }

    private void SaveClientId()
    {
        var context = Context;
        if (context is null) return;
        context.Settings.Account.MicrosoftClientId = ClientIdBox.Text?.Trim() ?? "";
        context.ApplySettings();
        context.Save();
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();

    private static void RefreshMainAccountPage()
    {
        if (App.Current?.ApplicationLifetime is
            global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime
            { MainWindow: MainWindow main })
            main.RefreshAccountsPage();
    }

    // ── 微软 ──────────────────────────────────────────────
    private async void MicrosoftLogin_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;

        context.Settings.Account.MicrosoftClientId = ClientIdBox.Text?.Trim() ?? "";
        context.ApplySettings();

        if (string.IsNullOrWhiteSpace(ClientIdBox.Text))
        {
            Notice.Info(Lang.T("String.Msg.Account.NeedClientId"));
            return;
        }

        _loginCts = new CancellationTokenSource();
        CodePanel.IsVisible = true;
        MicrosoftStatus.Text = Lang.T("String.Msg.Account.RequestingCode");
        try
        {
            var progress = new Progress<string>(text => MicrosoftStatus.Text = text);

            void OnUserCode(string code, string uri)
            {
                UserCodeText.Text = code;
                CodeHint.Text = Lang.T("String.Msg.Account.EnterCodeHint");
                _ = CopyToClipboardAsync(code);
                _verifyUri = uri;
            }

            var account = await context.Accounts.LoginMicrosoftAsync(progress, _loginCts.Token, OnUserCode);
            context.Accounts.Add(account);
            context.Settings.SelectedAccountId = account.Id;
            context.Save();
            MicrosoftStatus.Text = Lang.F("String.Msg.Account.LoginSuccess", account.UserName);
            RefreshMainAccountPage();
            Notice.Info(Lang.F("String.Msg.Account.LoginSuccess", account.UserName));
            Close();
        }
        catch (Exception ex)
        {
            MicrosoftStatus.Text = Lang.F("String.Msg.Account.LoginFailed", ex.Message);
            Log.Warn("Account", "Microsoft login failed: " + ex.Message);
        }
    }

    /// <summary>把设备码复制到剪贴板，省得用户手抄。</summary>
    private async Task CopyToClipboardAsync(string code)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null) return;
            var transfer = new global::Avalonia.Input.DataTransfer();
            transfer.Add(global::Avalonia.Input.DataTransferItem.CreateText(code));
            await clipboard.SetDataAsync(transfer);
        }
        catch (Exception ex) { Log.Warn("Account", "Copy code failed: " + ex.Message); }
    }

    private void OpenVerify_OnClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_verifyUri)) return;
        try { ShellHelper.OpenUrl(_verifyUri); }
        catch (Exception ex) { Log.Warn("Account", "Open verify page failed: " + ex.Message); }
    }

    // ── 离线 ──────────────────────────────────────────────
    private void AddOffline_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;

        var name = OfflineNameBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(name))
        {
            Notice.Info(Lang.T("String.Msg.Account.NeedPlayerName"));
            return;
        }
        var uuid = OfflineUuidBox.Text?.Trim();
        if (!string.IsNullOrEmpty(uuid) && !OfflineUuidHelper.IsValid(uuid))
        {
            Notice.Info(Lang.T("String.Msg.Account.UuidInvalid"));
            return;
        }
        var account = context.Accounts.CreateOffline(name, string.IsNullOrEmpty(uuid) ? null : uuid);
        context.Accounts.Add(account);
        context.Settings.SelectedAccountId = account.Id;
        context.Save();
        RefreshMainAccountPage();
        Notice.Info(Lang.F("String.Msg.Account.LoginSuccess", account.UserName));
        Close();
    }

    private void UpdateUuidHint()
    {
        if (OfflineUuidBox is null || OfflineUuidHint is null) return;
        var text = OfflineUuidBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(text))
        {
            OfflineUuidHint.Text = Lang.T("String.Account.UuidAutoHint");
            return;
        }
        OfflineUuidHint.Text = OfflineUuidHelper.IsValid(text)
            ? Lang.T("String.Account.UuidFixedHint")
            : Lang.T("String.Msg.Account.UuidInvalid");
    }

    private void RandomUuid_OnClick(object? sender, RoutedEventArgs e)
    {
        var hex = Convert.ToHexString(Guid.NewGuid().ToByteArray()).ToLowerInvariant();
        OfflineUuidBox.Text = OfflineUuidHelper.Normalize(hex);
    }

    private void ResetUuid_OnClick(object? sender, RoutedEventArgs e) => OfflineUuidBox.Text = "";

    // ── 外置 / LittleSkin ──────────────────────────────────
    private async void YggdrasilLogin_OnClick(object? sender, RoutedEventArgs e)
    {
        var server = AuthServerBox.Text?.Trim() ?? "";
        var user = AuthUserBox.Text?.Trim() ?? "";
        var password = AuthPasswordBox.Text ?? "";
        if (string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password))
        {
            Notice.Info(Lang.T("String.Msg.Account.NeedServerCreds"));
            return;
        }
        await DoYggdrasilLoginAsync(server, user, password, AccountType.Yggdrasil);
    }

    private async void LittleSkinLogin_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;
        var user = LittleSkinUserBox.Text?.Trim() ?? "";
        var password = LittleSkinPasswordBox.Text ?? "";
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password))
        {
            Notice.Info(Lang.T("String.Msg.Account.NeedCreds"));
            return;
        }
        await DoYggdrasilLoginAsync(context.Settings.Account.LittleSkinServer, user, password,
            AccountType.LittleSkin);
    }

    private async Task DoYggdrasilLoginAsync(string server, string user, string password, AccountType type)
    {
        var context = Context;
        if (context is null) return;
        try
        {
            var account = await context.Accounts.LoginYggdrasilAsync(server, user, password, type,
                CancellationToken.None);
            await EnsureAuthlibInjectorAsync(context);
            context.Accounts.Add(account);
            context.Settings.SelectedAccountId = account.Id;
            context.Save();
            RefreshMainAccountPage();
            Notice.Info(Lang.F("String.Msg.Account.LoginSuccess", account.UserName));
            Close();
        }
        catch (Exception ex)
        {
            Log.Warn("Account", "External login failed: " + ex.Message);
            Notice.Error(Lang.T("String.Msg.Common.LoginFailedTitle"), ex.Message);
        }
    }

    /// <summary>确保 authlib-injector 存在（外置登录注入用），缺失时自动下载到缓存目录。</summary>
    private static async Task EnsureAuthlibInjectorAsync(LauncherContext context)
    {
        var configured = context.Settings.Account.AuthlibInjectorPath;
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return;

        var target = Path.Combine(context.Paths.CacheDirectory, "authlib-injector.jar");
        if (!File.Exists(target))
        {
            try
            {
                var provider = context.Mirrors.For(LPML.Core.Config.ResourceCategory.AuthlibInjector);
                var metaUrl = provider.AuthlibInjectorLatestUrl();
                var json = await context.Http.GetStringAsync(metaUrl);
                var match = System.Text.RegularExpressions.Regex.Match(
                    json, @"""download_url""\s*:\s*""(?<url>[^""]+)""");
                if (!match.Success) return;
                var url = provider.Rewrite(match.Groups["url"].Value);
                await context.Http.DownloadToFileAsync(url, target);
            }
            catch (Exception ex)
            {
                Log.Warn("Account", "authlib-injector download failed: " + ex.Message);
                return;
            }
        }
        context.Settings.Account.AuthlibInjectorPath = target;
        context.Save();
    }
}
