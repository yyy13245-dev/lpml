using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Utils;
using LPML.Core.Update;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 「查看更新详情」：展示 API 同机的两份 Readme（中文 / 英文），
/// 右上角可随时切换语言；正文用与更新窗口相同的 Markdown 渲染器。
/// 默认语言跟随界面语言，取不到对应语言时回退到另一份。
/// </summary>
public partial class UpdateDetailsWindow : Window
{
    private UpdateCheckResult _result;
    private bool _chinese;

    public UpdateDetailsWindow()
    {
        InitializeComponent();
        _result = new UpdateCheckResult();
        Init();
    }

    public UpdateDetailsWindow(UpdateCheckResult result, bool chinese)
    {
        InitializeComponent();
        _result = result;
        _chinese = chinese;
        Init();
    }

    private void Init()
    {
        CloseButton.Content = Lang.T("String.Update.DetailsClose");
        Refresh();

        TitleText.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        Opened += (_, _) => CloseButton.Focus();
    }

    private void Refresh()
    {
        TitleText.Text = Lang.F("String.Update.DetailsTitle", _result.DisplayName(_chinese));
        HintText.Text = Lang.T("String.Update.DetailsHint");

        var text = _result.Detail(_chinese);
        if (string.IsNullOrWhiteSpace(text)) text = Lang.T("String.Update.DetailsEmpty");

        DocHost.Children.Clear();
        DocHost.Children.Add(MarkdownView.Render(text));

        MarkActive(LangZhButton, _chinese);
        MarkActive(LangEnButton, !_chinese);
    }

    /// <summary>当前语言按钮加粗并高亮，另一个保持普通样式。</summary>
    private static void MarkActive(Button button, bool active)
    {
        button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
        button.Foreground = active
            ? new SolidColorBrush(Color.FromArgb(255, 90, 160, 240))
            : null;
    }

    private void LangZh_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_chinese) return;
        _chinese = true;
        Refresh();
    }

    private void LangEn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_chinese) return;
        _chinese = false;
        Refresh();
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
