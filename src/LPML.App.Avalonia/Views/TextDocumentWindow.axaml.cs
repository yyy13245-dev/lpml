using Avalonia.Controls;

namespace LPML.App.Avalonia.Views;

/// <summary>通用只读文本窗：展示内嵌的 LICENSE / NOTICE / 免责声明 / 文档正文。</summary>
public partial class TextDocumentWindow : Window
{
    public TextDocumentWindow()
    {
        InitializeComponent();
    }

    public TextDocumentWindow(string title, string body) : this()
    {
        Title = title;
        TitleText.Text = title;
        BodyBox.Text = body;
    }

    public static void Show(string title, string body, Control owner)
    {
        var window = new TextDocumentWindow(title, body);
        if (TopLevel.GetTopLevel(owner) is Window parent) window.Owner = parent;
        window.Show();
    }
}
