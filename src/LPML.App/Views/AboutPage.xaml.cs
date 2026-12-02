using LPML.App.Windows;
using LPML.Core;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace LPML.App.Views;

public partial class AboutPage : UserControl, IRefreshablePage
{
    public LauncherContext Context { get; }

    public AboutPage(LauncherContext context)
    {
        Context = context;
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        RootText.Text = Context.Paths.RootDirectory;
        GameText.Text = Context.Paths.GameDirectory;
        CacheText.Text = Context.Paths.CacheDirectory;
        LogText.Text = Context.Paths.LogDirectory;
    }

    private void OpenRoot_OnClick(object sender, RoutedEventArgs e)
    {
        Core.Utils.ShellHelper.OpenDirectory(Context.Paths.RootDirectory);
    }

    /// <summary>许可文本已内嵌进 C#，直接用内置窗口查看，不再找磁盘上的 LICENSE/NOTICE。</summary>
    private void ViewLicense_OnClick(object sender, RoutedEventArgs e)
    {
        var window = new LicenseWindow { Owner = Window.GetWindow(this) };
        window.ShowDialog();
    }
}
