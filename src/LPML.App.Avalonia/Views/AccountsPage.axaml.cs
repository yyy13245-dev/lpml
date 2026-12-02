using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Auth;

namespace LPML.App.Avalonia.Views;

/// <summary>Avalonia 版账户页：接 AccountManager 的列表 / 离线创建 / 设为当前 / 删除。</summary>
public partial class AccountsPage : UserControl
{
    private Account? _selected;

    public AccountsPage()
    {
        InitializeComponent();
        Reload();
    }

    private void Reload()
    {
        var context = LauncherHost.Context;
        var accounts = context?.Accounts.Accounts ?? new List<Account>();
        AccountList.ItemsSource = accounts.Select(a => new AccountRow(a)).ToList();

        var currentId = context?.Settings.SelectedAccountId;
        var row = AccountList.Items.OfType<AccountRow>()
            .FirstOrDefault(r => r.Entry.Id == currentId)
            ?? AccountList.Items.OfType<AccountRow>().FirstOrDefault();
        if (row is not null) AccountList.SelectedItem = row;
        else ShowDetail(null);
    }

    private void AccountList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _selected = (AccountList.SelectedItem as AccountRow)?.Entry;
        ShowDetail(_selected);
    }

    private void ShowDetail(Account? account)
    {
        if (account is null)
        {
            DetailText.Text = Lang.T("String.Help.NotFound");
            StorageText.Text = "";
            return;
        }
        DetailText.Text = $"{account.UserName} · {account.Uuid}";
        StorageText.Text = account.TypeName + " · " + account.StorageDisplayName;
    }

    private async void AddOffline_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null) return;

        var dialog = new TextInputWindow(Lang.T("String.Account.PlayerName"), "", this);
        var name = await dialog.Ask();
        if (string.IsNullOrWhiteSpace(name)) return;

        context.Accounts.Add(context.Accounts.CreateOffline(name));
        context.Accounts.Save();
        Reload();
    }

    private void SetCurrent_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null || _selected is null) return;
        context.Settings.SelectedAccountId = _selected.Id;
        context.SettingsService.Save(context.Paths.SettingsFile);
        Reload();
    }

    private async void Delete_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var ok = await ConfirmWindow.Ask(
            Lang.T("String.Account.Delete"),
            Lang.F("String.Avalonia.ConfirmDelete", _selected.UserName), this);
        if (!ok) return;

        var context = LauncherHost.Context;
        if (context is null) return;
        context.Accounts.Remove(_selected);
        context.Accounts.Save();
        Reload();
    }

    private sealed class AccountRow
    {
        public Account Entry { get; }
        public AccountRow(Account entry) { Entry = entry; }
        public string UserName => Entry.UserName;
        public string TypeText => Entry.TypeName + " · " + Entry.Uuid;
    }
}
