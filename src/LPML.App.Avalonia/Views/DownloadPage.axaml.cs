using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Game;
using LPML.Core.Game.Models;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版下载页：从 Core 的版本清单拉数据，提供类型筛选与搜索，
/// 版本以圆角卡片呈现并有空闲 / 悬停 / 选中色态。选中后可「快速安装原版」：
/// 拉 JSON → 构建下载清单 → 创建实例 → 入队下载，全程走 Core。
/// </summary>
public partial class DownloadPage : UserControl
{
    private List<ManifestVersion> _all = new();

    public DownloadPage()
    {
        InitializeComponent();

        // 事件在代码里订阅：签名由编译器校验，不依赖 XAML 里的方法名匹配
        TypeCombo.SelectionChanged += (_, _) => ApplyFilter();
        SearchBox.TextChanged += (_, _) => ApplyFilter();
        VersionList.SelectionChanged += (_, _) => ShowDetail();

        Loaded += async (_, _) => await LoadVersionsAsync();
    }

    private async Task LoadVersionsAsync()
    {
        var context = LauncherHost.Context;
        if (context is null)
        {
            StatusText.Text = LauncherHost.Error ?? Lang.T("String.Download.NoVersionsHint");
            return;
        }

        StatusText.Text = Lang.T("String.Download.LoadingVersions");
        try
        {
            var manifest = await context.ManifestService.GetManifestAsync();
            _all = manifest?.Versions ?? new List<ManifestVersion>();
        }
        catch (Exception ex)
        {
            StatusText.Text = Lang.T("String.Download.NoVersionsHint") + " " + ex.Message;
            return;
        }

        if (_all.Count == 0)
        {
            StatusText.Text = Lang.F("String.Download.NoVersions",
                context.Settings.Mirror.Default.ToString()) + " " + Lang.T("String.Download.NoVersionsHint");
            return;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (_all.Count == 0) return;

        var channel = TypeCombo.SelectedIndex switch
        {
            0 => VersionChannel.Release,
            1 => VersionChannel.Snapshot,
            _ => (VersionChannel?)null
        };

        var query = channel is null
            ? _all.AsEnumerable()
            : _all.Where(v => VersionClassifier.Classify(v) == channel.Value);

        var keyword = SearchBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(keyword))
            query = query.Where(v => v.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        var rows = query.Select(v => new VersionRow(v)).ToList();
        VersionList.ItemsSource = rows;
        StatusText.Text = Lang.F("String.Download.FilteredVersionCount", _all.Count, rows.Count);
        DetailTitle.Text = Lang.T("String.Avalonia.Download.SelectHint");
        DetailMeta.Text = "";
        InstallButton.IsEnabled = false;
        InstallHint.Text = "";
    }

    private void ShowDetail()
    {
        if (VersionList.SelectedItem is not VersionRow row) return;
        DetailTitle.Text = row.Id;
        var released = string.IsNullOrWhiteSpace(row.ReleaseText)
            ? ""
            : Lang.F("String.Avalonia.Download.Released", row.ReleaseText);
        DetailMeta.Text = row.TypeText + (string.IsNullOrEmpty(released) ? "" : " · " + released);
        InstallButton.IsEnabled = true;
        InstallHint.Text = "";
    }

    /// <summary>快速安装原版：与 WPF 版同一套 Core 流程，加载器安装仍留在 WPF 版。</summary>
    private async void Install_OnClick(object? sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not VersionRow row) return;
        var context = LauncherHost.Context;
        if (context is null)
        {
            InstallHint.Text = LauncherHost.Error ?? Lang.T("String.Download.NoVersionsHint");
            return;
        }

        InstallButton.IsEnabled = false;
        DownloadTask? task = null;
        try
        {
            InstallHint.Text = Lang.F("String.Avalonia.InstallingVersion", row.Id);
            task = context.Downloads.BeginTask(row.Id, "game");
            context.Downloads.MarkTaskReady();

            var json = await context.ManifestService.FetchVersionJsonAsync(row.Entry);
            if (json is null) throw new InvalidOperationException(Lang.T("String.Msg.Download.JsonFailed"));

            var items = await context.Installer.BuildInstallItemsAsync(json);
            if (items.Count > 0)
            {
                context.Downloads.Enqueue(items, task);
                await context.Downloads.RunAsync();
            }
            context.Downloads.MarkFinished(task);

            var instance = context.Instances.Create(row.Id, row.Id,
                context.Settings.Paths.InstanceIsolation);
            context.Settings.SelectedInstanceId = instance.Id;
            context.Save();

            InstallHint.Text = Lang.F("String.Avalonia.InstallDone", instance.Name);
        }
        catch (Exception ex)
        {
            if (task is not null) context.Downloads.MarkFinished(task);
            InstallHint.Text = Lang.T("String.Msg.Common.ImportFailedTitle") + " " + ex.Message;
            Log.Error("Download", "Avalonia quick install failed", ex);
        }
        finally
        {
            InstallButton.IsEnabled = true;
        }
    }

    /// <summary>列表行：类型列显示本地化分类名，同时保留原始条目供以后接安装流程。</summary>
    private sealed class VersionRow
    {
        public ManifestVersion Entry { get; }
        public VersionRow(ManifestVersion entry) { Entry = entry; }

        public string Id => Entry.Id;
        public string TypeText => Lang.T(VersionClassifier.ChannelKey(VersionClassifier.Classify(Entry)));
        public string ReleaseText => Entry.ReleaseTime ?? "";
    }
}
