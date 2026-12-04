using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.App.Data;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 关于页：版本信息、绿色运行承诺、数据位置、许可与法律通知。
/// 布局与 WPF 版一致；版本号取 BuildInfo，不再写死在语言包里。
/// </summary>
public partial class AboutPage : UserControl
{
    private string? _rootDirectory;

    public AboutPage()
    {
        InitializeComponent();

        VersionText.Text = Lang.Current == "en-US"
            ? $"Version {LPML.Core.BuildInfo.Version} · .NET 10 + Avalonia"
            : $"版本 {LPML.Core.BuildInfo.Version} · .NET 10 + Avalonia";

        var paths = LauncherHost.Context?.Paths;
        _rootDirectory = paths?.RootDirectory;
        RootText.Text = paths?.RootDirectory ?? LauncherHost.Error ?? "—";
        GameDirText.Text = paths?.GameDirectory ?? "—";
        CacheDirText.Text = paths?.CacheDirectory ?? "—";
        LogDirText.Text = paths?.LogDirectory ?? "—";

        ApplyPortableLines();
    }

    /// <summary>WPF 版这里写的是中文字面量，英文界面会串语言；这里按当前语言取对应文案。</summary>
    private void ApplyPortableLines()
    {
        var english = Lang.Current == "en-US";
        PortableLine1.Text = english
            ? "· All configuration, caches and logs live next to the launcher — nothing goes to the system drive, the registry, or AppData."
            : "· 所有配置、缓存、日志都写入启动器所在目录，不写系统盘、不写注册表、不写 AppData。";
        PortableLine2.Text = english
            ? "· The system TEMP directory is never used by default; you can enable it and cap its size, and it is cleaned on exit."
            : "· 默认完全不使用系统 TEMP；你可以手动开启，并可设置写入量上限，退出时自动清理。";
        PortableLine3.Text = english
            ? "· The game directory follows the official .minecraft layout and stays interoperable with the vanilla launcher, HMCL and PCL."
            : "· 游戏目录采用官方 .minecraft 结构，可与官方启动器 / HMCL / PCL 互通。";
        PortableLine4.Text = english
            ? "· No telemetry at all; account tokens are stored only in config\\accounts.json on this machine."
            : "· 无任何遥测，账户令牌只保存在本机 config\\accounts.json。";
    }

    private void OpenRoot_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_rootDirectory is null) return;
        FileHelper.EnsureDirectory(_rootDirectory);
        ShellHelper.OpenDirectory(_rootDirectory);
    }

    private void ViewLicense_OnClick(object? sender, RoutedEventArgs e)
        => TextDocumentWindow.Show("LICENSE + NOTICE",
            EmbeddedDocuments.License + Environment.NewLine + Environment.NewLine + EmbeddedDocuments.Notice, this);

    private void ViewDisclaimer_OnClick(object? sender, RoutedEventArgs e)
        => TextDocumentWindow.Show(Lang.T("String.Cli.CmdDisclaimer"), EmbeddedDocuments.Disclaimer, this);
}
