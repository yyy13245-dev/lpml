using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Instances;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>Avalonia 版文件夹页：接 InstanceFolderManager 的列表 / 新建 / 删除 / 切换当前。</summary>
public partial class FoldersPage : UserControl
{
    private InstanceFolder? _selected;

    public FoldersPage()
    {
        InitializeComponent();
        Reload();
    }

    private void Reload()
    {
        var context = LauncherHost.Context;
        var folders = context?.Folders.Folders ?? new List<InstanceFolder>();
        FolderList.ItemsSource = folders.Select(f => new FolderRow(f, context)).ToList();

        if (folders.Count == 0)
        {
            EmptyHint.IsVisible = true;
            EmptyHint.Text = Lang.T("String.Avalonia.NoInstanceHint");
            DetailTitle.Text = "—";
            DetailPath.Text = "—";
            DetailMeta.Text = "";
        }
        else
        {
            EmptyHint.IsVisible = false;
            var current = context?.CurrentFolderId;
            var row = FolderList.Items.OfType<FolderRow>()
                .FirstOrDefault(r => r.Entry.Id == current)
                ?? FolderList.Items.OfType<FolderRow>().First();
            FolderList.SelectedItem = row;
        }
    }

    private void FolderList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // XAML 解析期间可能提前触发选中事件，此时详情区的控件尚未创建
        if (DetailTitle is null || DetailPath is null || DetailMeta is null) return;
        if (FolderList.SelectedItem is not FolderRow row) return;
        _selected = row.Entry;

        var context = LauncherHost.Context;
        DetailTitle.Text = _selected.Name + (context?.CurrentFolderId == _selected.Id
            ? "  " + Lang.T("String.Folder.Current") : "");
        var full = context?.Folders.Resolve(_selected) ?? "—";
        DetailPath.Text = full;
        var count = context?.Instances.Instances.Count(i => i.FolderId == _selected.Id) ?? 0;
        DetailMeta.Text = Lang.F("String.Avalonia.CardCount", count);

        if (context is not null && !string.Equals(context.CurrentFolderId, _selected.Id, StringComparison.Ordinal))
            context.CurrentFolderId = _selected.Id;
    }

    private async void NewFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null) return;

        var dialog = new TextInputWindow(Lang.T("String.Avalonia.NewFolderName"), "", this);
        var name = await dialog.Ask();
        if (string.IsNullOrWhiteSpace(name)) return;

        var path = Path.Combine("games", name);
        context.Folders.Create(name, path);
        context.Folders.Save();
        Reload();
    }

    private async void DeleteFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var ok = await ConfirmWindow.Ask(
            Lang.T("String.Folder.Delete"),
            Lang.F("String.Avalonia.ConfirmDelete", _selected.Name), this);
        if (!ok) return;

        var context = LauncherHost.Context;
        if (context is null) return;
        context.Folders.Delete(_selected);
        context.Folders.Save();
        Reload();
    }

    private void OpenDir_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var context = LauncherHost.Context;
        if (context is null) return;
        var full = context.Folders.Resolve(_selected);
        FileHelper.EnsureDirectory(full);
        ShellHelper.OpenDirectory(full);
    }

    private sealed class FolderRow
    {
        public InstanceFolder Entry { get; }
        private readonly LauncherContext? _context;
        public FolderRow(InstanceFolder entry, LauncherContext? context) { Entry = entry; _context = context; }

        public string Name => Entry.Name;
        public string PathText => Entry.Path;
    }
}
