using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LPML.App.Avalonia.Views;

/// <summary>轻量文本输入窗：用 ShowDialog 返回用户输入，取消返回 null。</summary>
public partial class TextInputWindow : Window
{
    private readonly TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TextInputWindow()
    {
        InitializeComponent();
    }

    public TextInputWindow(string label, string initial, Control owner) : this()
    {
        LabelText.Text = label;
        InputBox.Text = initial;
        if (TopLevel.GetTopLevel(owner) is Window parent) Owner = parent;
        Closing += (_, _) => _result.TrySetResult(null);
    }

    /// <summary>显示窗口并等待用户输入；取消或关闭返回 null。</summary>
    public async Task<string?> Ask()
    {
        Show();
        return await _result.Task;
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        _result.TrySetResult(string.IsNullOrWhiteSpace(InputBox.Text) ? null : InputBox.Text.Trim());
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        _result.TrySetResult(null);
        Close();
    }
}
