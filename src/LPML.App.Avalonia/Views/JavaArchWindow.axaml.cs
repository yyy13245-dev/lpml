using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.Core.Java;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Java 运行时架构选择：跨芯片架构不能假设本机架构，必须让用户确认。
/// 与 WPF 版同一个对话框——列出远程索引里真实存在的架构，并预选推荐项。
/// </summary>
public partial class JavaArchWindow : Window
{
    public JavaArchWindow()
    {
        InitializeComponent();
    }

    /// <summary>询问架构；取消返回 null。</summary>
    public static async Task<JavaArchOption?> AskAsync(Window? owner, IReadOnlyList<JavaArchOption> options)
    {
        if (owner is null || options.Count == 0) return null;
        var window = new JavaArchWindow();
        window.ArchList.ItemsSource = options;
        window.ArchList.SelectedItem = options.FirstOrDefault(o => o.IsSuggested) ?? options[0];
        return await window.ShowDialog<JavaArchOption?>(owner);
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
        => Close(ArchList.SelectedItem as JavaArchOption);

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close(null);
}
