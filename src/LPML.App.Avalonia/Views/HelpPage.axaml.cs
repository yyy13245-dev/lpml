using Avalonia.Controls;
using Avalonia.Input;
using LPML.App.Data;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版文档中心：直接列 EmbeddedDocuments 的内置文档，
/// 双击用只读文本窗显示 Markdown 原文（Avalonia 无 FlowDocument，先保证内容可读）。
/// </summary>
public partial class HelpPage : UserControl
{
    private static string Language => "zh-CN";

    public HelpPage()
    {
        InitializeComponent();

        var names = EmbeddedDocuments.Names(Language).OrderBy(n => n).ToList();
        DocList.ItemsSource = names.Select(n => new DocRow(n)).ToList();
        DocList.DoubleTapped += (_, _) => OpenSelected();
    }

    private void OpenSelected()
    {
        if (DocList.SelectedItem is not DocRow row) return;
        var body = EmbeddedDocuments.GetWithFallback(Language, row.Name);
        if (body is null) return;
        TextDocumentWindow.Show(row.Name, body, this);
    }

    private sealed class DocRow
    {
        public string Name { get; }
        public DocRow(string name) { Name = name; }
        public string SizeText => Name;
    }
}
