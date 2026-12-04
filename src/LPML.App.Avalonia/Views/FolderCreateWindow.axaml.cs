using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LPML.App.Avalonia.Localization;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 新建文件夹对话框：名称 + 物理路径（可浏览选择）。
/// 与 WPF 版同一个表单，两个字段都填了才算有效。
/// </summary>
public partial class FolderCreateWindow : Window
{
    public FolderCreateWindow()
    {
        InitializeComponent();
    }

    /// <summary>以模态方式询问名称与路径；取消返回 null。</summary>
    public static async Task<(string Name, string Path)?> AskAsync(Window? owner)
    {
        if (owner is null) return null;
        var window = new FolderCreateWindow();
        return await window.ShowDialog<(string Name, string Path)?>(owner);
    }

    private async void Browse_OnClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Lang.T("String.InstanceSettings.FolderPath"),
            AllowMultiple = false
        });
        var path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (!string.IsNullOrWhiteSpace(path)) PathBox.Text = path;
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? "";
        var path = PathBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path))
        {
            Notice.Info(Lang.T("String.InstanceSettings.FolderNeedBoth"));
            return;
        }
        Close((name, path));
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close((ValueTuple<string, string>?)null);
}
