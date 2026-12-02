using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Instances;
using LPML.Core.Modrinth;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版模组下载页：接 Modrinth 搜索 → 版本选择 → ToDownloadItem 下载入队，
/// 版本列表按当前实例的 MC 版本与加载器过滤，与 WPF 版一致。
/// </summary>
public partial class ModDownloadPage : UserControl
{
    private ModrinthProject? _project;
    private ModrinthVersion? _version;
    private GameInstance? _instance;

    public ModDownloadPage()
    {
        InitializeComponent();

        var instances = LauncherHost.Context?.Instances.Instances ?? new List<GameInstance>();
        InstanceCombo.ItemsSource = instances;
        InstanceCombo.SelectedItem = instances.FirstOrDefault();

        Loaded += async (_, _) => await SearchAsync("");
    }

    private async void Search_OnClick(object? sender, RoutedEventArgs e)
        => await SearchAsync(SearchBox.Text?.Trim() ?? "");

    private async Task SearchAsync(string query)
    {
        var context = LauncherHost.Context;
        if (context is null)
        {
            StatusText.Text = LauncherHost.Error ?? Lang.T("String.ModDownload.NoResults");
            return;
        }

        StatusText.Text = Lang.T("String.ModDownload.Searching");
        try
        {
            var response = await context.Modrinth.SearchAsync(
                query, ModrinthProjectType.Mod, null, null, 0, 30, "downloads");
            var hits = response?.Hits ?? new List<ModrinthProject>();
            ResultList.ItemsSource = hits.Select(p => new ProjectRow(p)).ToList();
            StatusText.Text = hits.Count == 0
                ? Lang.T("String.ModDownload.NoResults")
                : Lang.F("String.ModDownload.ResultCount", hits.Count);
            VersionList.ItemsSource = null;
            VersionHint.Text = Lang.T("String.ModDownload.VersionHint");
        }
        catch (Exception ex)
        {
            StatusText.Text = Lang.T("String.ModDownload.NoResults") + " " + ex.Message;
        }
    }

    private void ResultList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _project = (ResultList.SelectedItem as ProjectRow)?.Entry;
        _version = null;
        if (_project is not null) _ = LoadVersionsAsync(_project);
    }

    private async Task LoadVersionsAsync(ModrinthProject project)
    {
        var context = LauncherHost.Context;
        if (context is null) return;
        var slug = project.Slug ?? "";
        if (string.IsNullOrWhiteSpace(slug)) return;

        VersionHint.Text = Lang.T("String.ModDownload.LoadingVersions");
        try
        {
            // 按当前实例的游戏版本与加载器过滤；无实例时不过滤
            string[]? gameVersions = _instance is null ? null : new[] { _instance.VersionId };
            string[]? loaders = _instance is null ? null : LoaderNames(_instance);
            var versions = await context.Modrinth.GetVersionsAsync(slug, gameVersions, loaders);

            VersionList.ItemsSource = versions.Select(v => new VersionRow(v)).ToList();
            VersionHint.Text = versions.Count == 0
                ? Lang.T("String.ModDownload.NoVersion")
                : Lang.F("String.ModDownload.VersionCount", versions.Count);
        }
        catch (Exception ex)
        {
            VersionHint.Text = Lang.T("String.ModDownload.NoVersion") + " " + ex.Message;
        }
    }

    private static string[]? LoaderNames(GameInstance instance)
    {
        var name = instance.LoaderName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var normalized = name.ToLowerInvariant() switch
        {
            "forge" => "forge",
            "neoforge" => "neoforge",
            "fabric" => "fabric",
            "quilt" => "quilt",
            _ => null
        };
        return normalized is null ? null : new[] { normalized };
    }

    private void VersionList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => _version = (VersionList.SelectedItem as VersionRow)?.Entry;

    private void InstanceCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _instance = InstanceCombo.SelectedItem as GameInstance;
        if (_project is not null) _ = LoadVersionsAsync(_project);
    }

    private async void Download_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null)
        {
            InstallHint.Text = LauncherHost.Error ?? "—";
            return;
        }
        if (_instance is null)
        {
            InstallHint.Text = Lang.T("String.ModDownload.NeedInstance");
            return;
        }
        if (_project is null || _version is null)
        {
            InstallHint.Text = Lang.T("String.ModDownload.NeedSelection");
            return;
        }

        try
        {
            var target = context.WorkingDirectoryFor(_instance);
            FileHelper.EnsureDirectory(context.ModsDirectoryFor(_instance));
            var item = context.Modrinth.ToDownloadItem(_version, ModrinthProjectType.Mod, target,
                _project.Title ?? _project.Slug ?? "");
            item.Section = DownloadSections.General;

            var task = context.Downloads.BeginTask(_project.Title ?? "mod", "mod");
            context.Downloads.MarkTaskReady();
            InstallHint.Text = Lang.F("String.ModDownload.Downloading", item.Name);
            await context.Downloads.RunWithAsync(new[] { item }, task);
            context.Downloads.MarkFinished(task);

            InstallHint.Text = item.Status is DownloadStatus.Failed or DownloadStatus.Canceled or DownloadStatus.Paused
                ? Lang.F("String.ModDownload.Failed", item.Error ?? "")
                : Lang.F("String.ModDownload.Done", _instance.Name);
        }
        catch (Exception ex)
        {
            InstallHint.Text = Lang.F("String.ModDownload.Failed", ex.Message);
            Log.Error("Modrinth", "Avalonia mod download failed", ex);
        }
    }

    private sealed class ProjectRow
    {
        public ModrinthProject Entry { get; }
        public ProjectRow(ModrinthProject entry) { Entry = entry; }
        public string Title => Entry.Title ?? Entry.Slug ?? "";
        public string Description => Entry.Description ?? "";
        public string SummaryText => Entry.DownloadsText + " · " + (Entry.ProjectType ?? "mod");
    }

    private sealed class VersionRow
    {
        public ModrinthVersion Entry { get; }
        public VersionRow(ModrinthVersion entry) { Entry = entry; }
        public string Name => Entry.Name ?? Entry.VersionNumber ?? "";
        public string DetailText => Entry.VersionTypeText + " · " +
            string.Join(", ", Entry.Loaders ?? new List<string>()) + " · " +
            string.Join(", ", Entry.GameVersions?.Take(3) ?? new List<string>());
    }
}
