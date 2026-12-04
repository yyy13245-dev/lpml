using System.Windows;
using System.Windows.Input;
using LPML.App.Services;
using LPML.App.Utils;
using LPML.Core.Update;

namespace LPML.App.Windows;

/// <summary>
/// 「查看更新详情」：左右并排展示 API 同机的两份 Readme（中文 / 英文），
/// 右上角可随时切换语言；正文用与更新窗口相同的 Markdown 渲染器。
/// 默认语言跟随界面语言，取不到对应语言时回退到另一份。
/// </summary>
public partial class UpdateDetailsWindow : Window
{
    private readonly UpdateCheckResult _result;
    private bool _chinese;

    public UpdateDetailsWindow(UpdateCheckResult result, bool chinese)
    {
        InitializeComponent();
        _result = result;
        _chinese = chinese;

        CloseButton.Content = Lang.T("String.Update.DetailsClose");
        Refresh();

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        Loaded += (_, _) => CloseButton.Focus();
    }

    private void Refresh()
    {
        TitleText.Text = Lang.F("String.Update.DetailsTitle", _result.DisplayName(_chinese));
        HintText.Text = Lang.T("String.Update.DetailsHint");

        var text = _result.Detail(_chinese);
        if (string.IsNullOrWhiteSpace(text)) text = Lang.T("String.Update.DetailsEmpty");
        DocViewer.Document = MarkdownRenderer.Render(text);

        MarkActive(LangZhButton, _chinese);
        MarkActive(LangEnButton, !_chinese);
    }

    /// <summary>当前语言按钮加粗并高亮，另一个保持普通样式。</summary>
    private void MarkActive(System.Windows.Controls.Button button, bool active)
        => button.Style = (Style)FindResource(active ? "LangToggleActive" : "LangToggle");

    private void LangZh_OnClick(object sender, RoutedEventArgs e)
    {
        if (_chinese) return;
        _chinese = true;
        Refresh();
    }

    private void LangEn_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_chinese) return;
        _chinese = false;
        Refresh();
    }

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();
}
