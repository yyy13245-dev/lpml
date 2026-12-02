using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 轻量确认窗：替代 WPF 版的 Notice.Ask（那个依赖系统 MessageBox / NoticeWindow）。
/// 文案由调用方传入，按钮文字保持简短，避免再引一套语言包词条。
/// </summary>
public partial class ConfirmWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConfirmWindow()
    {
        InitializeComponent();
        Closing += (_, _) => _result.TrySetResult(false);
    }

    public static async Task<bool> Ask(string title, string message, Control owner)
    {
        var window = new ConfirmWindow();
        window.TitleText.Text = title;
        window.MessageText.Text = message;
        if (TopLevel.GetTopLevel(owner) is Window parent) window.Owner = parent;
        window.Show();
        var ok = await window._result.Task;
        window.Close();
        return ok;
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        _result.TrySetResult(true);
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        _result.TrySetResult(false);
        Close();
    }
}
