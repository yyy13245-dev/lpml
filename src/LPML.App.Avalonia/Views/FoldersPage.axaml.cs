using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Instances;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 文件夹页：每个文件夹都是一套独立的游戏目录。
/// 文件夹决定当前能看到哪些实例、名称在哪一档里查重、文件装到哪里，
/// 而不是反过来由某个实例的下拉框把实例「搬」进新文件夹。与 WPF 版同一套布局。
/// </summary>
public partial class FoldersPage : UserControl
{
    private bool _ready;

    private static LauncherContext? Context => LauncherHost.Context;

    public FoldersPage()
    {
        InitializeComponent();
        _ready = true;
        FolderList.SelectionChanged += (_, _) =>
        {
            if (!_ready) return;
            LoadDetail();
        };
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        var context = Context;
        if (context is null) return;

        var current = context.CurrentFolderId;
        var rows = new List<FolderRow>
        {
            new()
            {
                Folder = new InstanceFolder { Id = "", Name = Lang.T("String.InstanceSettings.FolderDefault") },
                IsCurrent = string.IsNullOrEmpty(current)
            }
        };
        foreach (var folder in context.Folders.Folders)
            rows.Add(new FolderRow
            {
                Folder = folder,
                IsCurrent = string.Equals(folder.Id, current, StringComparison.Ordinal)
            });

        FolderList.ItemsSource = rows;
        FolderList.SelectedItem = rows.FirstOrDefault(r => r.IsCurrent) ?? rows[0];
        LoadDetail();
    }

    private FolderRow? Current => FolderList.SelectedItem as FolderRow;

    private static string PathOf(InstanceFolder folder, LauncherContext context)
        => string.IsNullOrEmpty(folder.Id) ? context.Paths.GameDirectory : context.Folders.Resolve(folder);

    private void LoadDetail()
    {
        var context = Context;
        var row = Current;
        if (context is null || row is null) return;

        var path = PathOf(row.Folder, context);
        DetailTitle.Text = row.Name;
        DetailPath.Text = path;
        CurrentBadge.IsVisible = row.IsCurrent;
        SetCurrentButton.IsEnabled = !row.IsCurrent;

        // 磁盘里装过版本但注册表还没登记时先补齐，避免「资源管理器里有、启动器里 0 个」
        var id = row.Folder.Id;
        if (!string.IsNullOrEmpty(id)) context.RescanFolderInstances(id);
        // 只列真正登记在这个文件夹里的实例，不再把别的实例显示成"这里也有"
        var instances = context.Instances.Instances
            .Where(i => string.Equals(i.FolderId ?? "", id, StringComparison.Ordinal))
            .ToList();
        DetailInstanceList.ItemsSource = instances;
        if (instances.Count > 0) DetailInstanceList.SelectedIndex = 0;
        InstanceCountText.Text = Lang.F("String.Folder.InstanceCount", instances.Count);

        // 按物理目录扫描，不读共享 .minecraft 的缓存
        VersionCountText.Text = Lang.F("String.Folder.VersionCount", context.InstalledVersionsIn(path).Count);

        // 存储方式区块始终可见；即便布局数据读取失败也不留白，用户仍可手动切换
        LayoutSection.IsVisible = true;
        try
        {
            var layout = context.FolderLayoutFor(id);
            var modeName = Lang.T(layout == "merged"
                ? "String.Folder.LayoutMergedName" : "String.Folder.LayoutSplitName");
            LayoutText.Text = Lang.F("String.Folder.LayoutCurrent", modeName);
            LayoutToggleButton.Content = Lang.T(layout == "merged"
                ? "String.Folder.LayoutToSplit" : "String.Folder.LayoutToMerged");
        }
        catch (Exception ex)
        {
            Log.Warn("Folder", "Read layout failed: " + ex.Message);
            LayoutText.Text = Lang.F("String.Folder.LayoutCurrent", Lang.T("String.Folder.LayoutSplitName"));
            LayoutToggleButton.Content = Lang.T("String.Folder.LayoutToMerged");
        }
        StatusText.Text = "";
    }

    /// <summary>切换当前文件夹：会顺带把选中实例重算成本文件夹里的，避免幽灵实例。</summary>
    private void SetCurrent_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var row = Current;
        if (context is null || row is null) return;
        context.CurrentFolderId = row.Folder.Id;
        Refresh();
        Notice.Info(Lang.F("String.Folder.SetCurrentDone", row.Name));
        ToastService.Success(Lang.T("String.Toast.Done"));
    }

    /// <summary>新建文件夹：只登记目录并切过去，绝不改动任何现有实例的归属。</summary>
    private async void NewFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;

        var owner = TopLevel.GetTopLevel(this) as Window;
        var input = await FolderCreateWindow.AskAsync(owner);
        if (input is null) return;

        var folder = context.Folders.Create(input.Value.Name, input.Value.Path);
        context.Folders.EnsureLayout(folder);
        // 新建即用：下载中心与实例页会跟着这个文件夹走，但不碰任何现有实例
        context.CurrentFolderId = folder.Id;
        context.Folders.Save();
        Refresh();
    }

    /// <summary>整夹在「分离存储」与「合在一起存储（PCL / HMCL 式）」之间切换。</summary>
    private async void LayoutToggle_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var row = Current;
        if (context is null || row is null) return;

        var id = row.Folder.Id;
        var next = context.FolderLayoutFor(id) == "merged" ? "split" : "merged";
        LayoutToggleButton.IsEnabled = false;
        try
        {
            var changed = await ToastService.RunAsync(
                Lang.T("String.Toast.Working"),
                () => Task.Run(() => context.SetFolderLayout(id, next)));
            StatusText.Text = Lang.F("String.Folder.LayoutDone", changed);
            ToastService.Success(Lang.T("String.Toast.Done"));
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Error("Folder", "Switch layout failed", ex);
            StatusText.Text = Lang.T("String.Msg.Common.Failed") + ex.Message;
            ToastService.Failure(Lang.T("String.Toast.Failed"));
        }
        finally { LayoutToggleButton.IsEnabled = true; }
    }

    /// <summary>只移除登记，不动磁盘文件；里面还有实例时拒绝，避免留下指向空目录的实例。</summary>
    private async void DeleteFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var row = Current;
        if (context is null || row is null) return;

        if (string.IsNullOrEmpty(row.Folder.Id))
        {
            Notice.Info(Lang.T("String.Folder.CannotDeleteDefault"));
            return;
        }
        var count = context.Instances.Instances.Count(i =>
            string.Equals(i.FolderId ?? "", row.Folder.Id, StringComparison.Ordinal));
        if (count > 0)
        {
            Notice.Info(Lang.F("String.Folder.CannotDeleteHasInstances", count));
            return;
        }
        if (!await Notice.AskAsync(Lang.F("String.Folder.ConfirmDelete", row.Name))) return;
        if (row.IsCurrent) context.CurrentFolderId = "";
        context.Folders.Delete(row.Folder);
        context.Folders.Save();
        Refresh();
    }

    private void OpenDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var row = Current;
        if (context is null || row is null) return;
        try
        {
            var path = PathOf(row.Folder, context);
            FileHelper.EnsureDirectory(path);
            ShellHelper.OpenDirectory(path);
        }
        catch (System.ComponentModel.Win32Exception) { }
        catch (InvalidOperationException) { }
        catch (Exception ex) { Log.Warn("Folder", "Open dir failed: " + ex.Message); }
    }

    /// <summary>
    /// 给选中实例把游戏文件补齐到这个文件夹。
    /// 目标目录里没有版本 JSON 时会联网补 JSON 再列文件，不会再误判「文件已完整」。
    /// </summary>
    private async void InstallToFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var launcher = LauncherHost.Launcher;
        var row = Current;
        if (context is null || launcher is null || row is null) return;
        if (DetailInstanceList.SelectedItem is not GameInstance instance)
        {
            Notice.Info(Lang.T("String.Folder.NeedInstance"));
            return;
        }

        var target = PathOf(row.Folder, context);
        try
        {
            InstallToFolderButton.IsEnabled = false;
            StatusText.Text = Lang.F("String.InstanceSettings.InstallingTo", target);
            var progress = new Progress<DownloadAggregate>(agg =>
                StatusText.Text = Lang.F("String.InstanceSettings.CompletingProgress", agg.Completed, agg.Total));

            var result = await launcher.CompleteFilesAsync(instance, progress, CancellationToken.None, target);
            if (!result.Success)
                StatusText.Text = result.Message ?? "";
            else if (result.Count == 0)
                StatusText.Text = Lang.T("String.InstanceSettings.InstallUpToDate");
            else
                StatusText.Text = Lang.F("String.InstanceSettings.InstallDone", result.Count, target);
            VersionCountText.Text = Lang.F("String.Folder.VersionCount", context.InstalledVersionsIn(target).Count);
            ToastService.Success(Lang.T("String.Toast.Done"));
        }
        catch (Exception ex)
        {
            Log.Error("Folder", "Install to folder failed", ex);
            StatusText.Text = Lang.T("String.Msg.Common.Failed") + ex.Message;
        }
        finally
        {
            InstallToFolderButton.IsEnabled = true;
        }
    }

    /// <summary>列表行：默认文件夹也参与列表，所以名称与路径都从内部 Folder 取。</summary>
    private sealed class FolderRow
    {
        public InstanceFolder Folder { get; init; } = new();
        public string Name => Folder.Name;
        public string PathText => string.IsNullOrWhiteSpace(Folder.Path)
            ? Lang.T("String.InstanceSettings.FolderDefault")
            : Folder.Path;
        public bool IsCurrent { get; init; }
        public string Mark => IsCurrent ? Lang.T("String.Folder.Current") : "";
    }
}
