using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.App.Data;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

public partial class AboutPage : UserControl
{
    private string? _rootDirectory;

    public AboutPage()
    {
        InitializeComponent();
        VersionText.Text = "版本 " + LPML.Core.BuildInfo.Version + " · Avalonia";

        var paths = LauncherHost.Context?.Paths;
        _rootDirectory = paths?.RootDirectory;
        RootText.Text = paths?.RootDirectory ?? LauncherHost.Error ?? "—";
        GameDirText.Text = paths?.GameDirectory ?? "—";
        CacheDirText.Text = paths?.CacheDirectory ?? "—";
        LogDirText.Text = paths?.LogDirectory ?? "—";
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
