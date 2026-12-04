using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.App.Avalonia.Utils;
using LPML.App.Data;
using LPML.App.Utils;
using LPML.Core;
using LPML.Core.Config;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 内置文档中心：先按分类列出文档条目，点进去才看内容。
/// 与 WPF 版共用同一份文档清单（HelpDocuments）与内嵌正文（EmbeddedDocuments），
/// 正文用 Avalonia 版 Markdown 渲染器铺成控件。
/// </summary>
public partial class HelpPage : UserControl
{
    /// <summary>列表条目：标题与简介随当前语言取值。</summary>
    private sealed class DocItem
    {
        private readonly HelpDocument _document;
        public DocItem(HelpDocument document) => _document = document;
        public string Id => _document.Id;
        public string IconNow => _document.Icon;
        public string TitleNow => _document.Title(CurrentLanguage);
        public string SummaryNow => _document.Summary(CurrentLanguage);
    }

    /// <summary>分类条目：分类标题 + 该分类下的文档。</summary>
    private sealed class CategoryItem
    {
        private readonly HelpCategory _category;
        public CategoryItem(HelpCategory category, IEnumerable<DocItem> items)
        {
            _category = category;
            Items = items.ToList();
        }
        public string Icon => _category.Icon;
        public string TitleNow => _category.Title(CurrentLanguage);
        public List<DocItem> Items { get; }
    }

    private HelpDocument? _current;

    public HelpPage()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshList();
    }

    private static LauncherLanguage CurrentLanguage
        => LauncherHost.Context?.Settings?.Language ?? LauncherLanguage.ZhHans;

    private void RefreshList()
    {
        var language = CurrentLanguage;
        // 文档正文已经编译进 C#，这里只按语言列出内嵌条目
        var docsRoot = LauncherHost.Context?.Paths.DocsDirectory ?? "";
        var documents = HelpDocuments.Resolve(docsRoot, language);
        CategoryList.ItemsSource = HelpDocuments.Categories
            .Select(c => new CategoryItem(c,
                documents.Where(d => d.CategoryId == c.Id).Select(d => new DocItem(d))))
            .Where(g => g.Items.Count > 0)
            .ToList();

        // 语言切换后如果正在看文档，重新加载对应语言版本
        if (_current is not null && DocumentView.IsVisible)
            OpenDocument(_current);
    }

    private void Document_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id) return;
        var document = HelpDocuments.Find(id);
        if (document is null) return;
        OpenDocument(document);
    }

    private void OpenDocument(HelpDocument document)
    {
        _current = document;

        ListView.IsVisible = false;
        DocumentView.IsVisible = true;
        BackButton.IsVisible = true;
        ToolPanel.IsVisible = true;
        LoadingMask.IsVisible = true;

        HeadTitle.Text = document.Title(CurrentLanguage);
        HeadSubtitle.Text = document.Summary(CurrentLanguage);

        _ = LoadAsync(document);
    }

    /// <summary>
    /// 读文件放到后台，渲染回到 UI 线程（控件有线程亲和性）。
    /// 解析很快，提示通常一闪而过，但慢机器上不会白屏。
    /// </summary>
    private async Task LoadAsync(HelpDocument document)
    {
        var language = CurrentLanguage;

        // 让出一帧，保证「正在解析中」有机会渲染出来
        await Task.Yield();

        var text = await Task.Run(() => ReadDocument(document, language)).ConfigureAwait(true);

        DocHost.Children.Clear();
        try
        {
            if (text is null)
                DocHost.Children.Add(new SelectableTextBlock { Text = Lang.T("String.Help.NotFound") });
            else
                DocHost.Children.Add(MarkdownView.Render(text));
        }
        catch (Exception ex)
        {
            Log.Warn("Help", Lang.T("String.Help.ParseFailed") + " " + ex.Message);
            DocHost.Children.Add(new SelectableTextBlock { Text = Lang.T("String.Help.ParseFailed") });
        }

        DocScroller.Offset = new global::Avalonia.Vector(0, 0);
        LoadingMask.IsVisible = false;
    }

    /// <summary>从内嵌的 C# 数据源取正文；当前语言缺失时回退另一种语言。</summary>
    private static string? ReadDocument(HelpDocument document, LauncherLanguage language)
        => EmbeddedDocuments.GetWithFallback(
            HelpDocuments.FolderName(language),
            document.FileName(language));

    private void Back_OnClick(object? sender, RoutedEventArgs e)
    {
        _current = null;
        DocumentView.IsVisible = false;
        ListView.IsVisible = true;
        BackButton.IsVisible = false;
        HeadTitle.Text = Lang.T("String.Help.Title");
        HeadSubtitle.Text = Lang.T("String.Help.Subtitle");
    }

    /// <summary>
    /// 用外部程序查看：正文是内嵌字符串，没有真实文件可开，
    /// 所以临时导出一份 .md 到系统临时目录再交给默认程序。
    /// 程序目录里不再产生任何文档文件。
    /// </summary>
    private async void OpenExternal_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        var text = ReadDocument(_current, CurrentLanguage);
        if (text is null)
        {
            Notice.Info(Lang.T("String.Help.NotFound"));
            return;
        }

        try
        {
            var path = Path.Combine(Path.GetTempPath(),
                "lpml-doc-" + Guid.NewGuid().ToString("N") + ".md");
            await File.WriteAllTextAsync(path, text);
            ShellHelper.OpenUrl(path);
        }
        catch (Exception ex)
        {
            Notice.Info(Lang.T("String.Help.OpenExternalFailed") + " " + ex.Message);
        }
    }
}
