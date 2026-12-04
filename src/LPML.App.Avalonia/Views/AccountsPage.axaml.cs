using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Auth;
using LPML.Core.Config;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 账户页：只保留一个完整的账户列表大框。
/// 四种登录方式由左侧导航按钮各自弹出的 AccountLoginWindow 完成，不再把表单嵌在本页下方。
/// </summary>
public partial class AccountsPage : UserControl
{
    /// <summary>刷新列表时同步选中项，这时不要当成「用户切换」再存一次。</summary>
    private bool _switching;

    private static LauncherContext? Context => LauncherHost.Context;

    public AccountsPage()
    {
        InitializeComponent();
        AccountList.SelectionChanged += (_, _) =>
        {
            // 选中即切换：不用再点「设为当前」，也不弹二次确认，选中态就代表当前用户
            if (_switching) return;
            var context = Context;
            if (context is null) return;
            if (AccountList.SelectedItem is not Account account) return;

            context.Settings.SelectedAccountId = account.Id;
            context.Save();

            // 侧边栏 / 开始游戏页的账户显示也要跟着变
            if (TopLevel.GetTopLevel(this) is MainWindow main) main.RefreshAccount();
        };
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        var context = Context;
        if (context is null) return;

        AccountList.ItemsSource = null;
        AccountList.ItemsSource = context.Accounts.Accounts;

        // 让列表的选中项就是当前用户（选中态即当前状态，一眼能看出来）
        _switching = true;
        try
        {
            AccountList.SelectedItem = context.Accounts.Current(context.Settings.SelectedAccountId);
        }
        finally { _switching = false; }

        var portable = context.Accounts.Accounts.Count(a => a.StorageLocation == AccountStorageLocation.Portable);
        var userProfile = context.Accounts.Accounts.Count(a => a.StorageLocation == AccountStorageLocation.UserProfile);
        var custom = context.Accounts.Accounts.Count(a => a.StorageLocation == AccountStorageLocation.Custom);
        var defaultName = context.Settings.Account.StorageLocation switch
        {
            AccountStorageLocation.UserProfile => Lang.T("String.Account.StorageUserProfile"),
            AccountStorageLocation.Custom => Lang.T("String.Msg.Account.LocationCustom"),
            _ => Lang.T("String.Msg.Account.LocationPortable")
        };
        StorageText.Text = Lang.F("String.Msg.Account.Summary",
            context.Accounts.Accounts.Count, portable, userProfile, custom, defaultName);
    }

    private async void RefreshToken_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || AccountList.SelectedItem is not Account) return;
        await context.Accounts.RefreshAllAsync();
        Notice.Info(Lang.T("String.Msg.Account.Refreshed"));
        Refresh();
    }

    private void Remove_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || AccountList.SelectedItem is not Account account) return;
        context.Accounts.Remove(account);
        context.Accounts.Save();
        Refresh();
    }

    private async void MoveAccount_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || AccountList.SelectedItem is not Account account) return;

        var location = (AccountStorageLocation)Math.Max(0, MoveStorageCombo.SelectedIndex);
        string? directory = null;

        if (location == AccountStorageLocation.Custom)
        {
            var picked = await PickFolderAsync(Lang.T("String.Msg.Account.PickCustomDir"));
            if (picked is null) return;
            directory = picked;
        }

        if (!context.Accounts.Move(account, location, directory)) return;

        context.Save();
        Refresh();
        Notice.Info(Lang.F("String.Msg.Account.Moved", account.UserName,
            context.Accounts.DirectoryFor(account)));
    }

    private async void ImportCustom_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;

        var path = await PickFolderAsync(Lang.T("String.Msg.Account.PickImportDir"));
        if (path is null) return;

        var count = context.Accounts.ImportCustomDirectory(path);
        context.Save();
        Refresh();
        Notice.Info(Lang.F("String.Msg.Account.Imported", path, count));
    }

    private void OpenStorageDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;
        try
        {
            Directory.CreateDirectory(context.Paths.AccountDirectory);
            ShellHelper.OpenDirectory(context.Paths.AccountDirectory);
        }
        catch (Exception ex)
        {
            Log.Warn("Account", "Open account folder failed: " + ex.Message);
        }
    }

    /// <summary>选目录：外置账户导入与自定义存储位置都用系统文件夹选择器。</summary>
    private async Task<string?> PickFolderAsync(string title)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return null;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
