using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Modrinth;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>Avalonia 版内容页：按 Modrinth 类型（整合包/资源包/光影）搜索，结果可打开项目页。</summary>
public partial class ContentPage : UserControl
{
    public ContentPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await SearchAsync();
    }

    private async void Search_OnClick(object? sender, RoutedEventArgs e) => await SearchAsync();

    private ModrinthProjectType CurrentType => TypeCombo.SelectedIndex switch
    {
        1 => ModrinthProjectType.ResourcePack,
        2 => ModrinthProjectType.Shader,
        _ => ModrinthProjectType.Modpack
    };

    private async Task SearchAsync()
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
                SearchBox.Text?.Trim() ?? "", CurrentType, null, null, 0, 30, "downloads");
            var hits = response?.Hits ?? new List<ModrinthProject>();
            ResultList.ItemsSource = hits.Select(p => new ProjectRow(p)).ToList();
            StatusText.Text = hits.Count == 0
                ? Lang.T("String.ModDownload.NoResults")
                : Lang.F("String.ModDownload.ResultCount", hits.Count);
        }
        catch (Exception ex)
        {
            StatusText.Text = Lang.T("String.ModDownload.NoResults") + " " + ex.Message;
        }
    }

    private void OpenWeb_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url } || string.IsNullOrWhiteSpace(url)) return;
        ShellHelper.OpenUrl(url);
    }

    private sealed class ProjectRow
    {
        public ModrinthProject Entry { get; }
        public ProjectRow(ModrinthProject entry) { Entry = entry; }

        public string Title => Entry.Title ?? Entry.Slug ?? "";
        public string Description => Entry.Description ?? "";
        public string WebUrl => Entry.WebUrl;
        public string SummaryText => Entry.DownloadsText + " · " + (Entry.ProjectType ?? "");
    }
}
