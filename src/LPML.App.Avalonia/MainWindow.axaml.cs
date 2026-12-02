using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Views;

namespace LPML.App.Avalonia;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, Control> _pages = new(StringComparer.Ordinal);
    private Button? _activeNav;

    public MainWindow()
    {
        InitializeComponent();

        VersionText.Text = "v" + LPML.Core.BuildInfo.Version;
        UpdateThemeHint();

        _activeNav = NavPlay;
        Navigate("play", NavPlay);
    }

    private void OnNavClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key) return;
        Navigate(key, button);
    }

    private void Navigate(string key, Button nav)
    {
        if (_activeNav is not null) _activeNav.Classes.Remove("active");
        nav.Classes.Add("active");
        _activeNav = nav;

        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "download" => new DownloadPage(),
                "instances" => new InstancesPage(),
                "folders" => new FoldersPage(),
                "mods" => new ModsPage(),
                "instancesettings" => new InstanceSettingsPage(),
                "content" => new Views.ContentPage(),
                "multiplayer" => new MultiplayerPage(),
                "moddownload" => new ModDownloadPage(),
                "loader" => new LoaderInstallPage(),
                "tasks" => new TaskCenterPage(),
                "accounts" => new AccountsPage(),
                "logs" => new LogPage(),
                "help" => new HelpPage(),
                "about" => new AboutPage(),
                "settings" => new SettingsPage(),
                _ => new PlayPage()
            };
            _pages[key] = page;
        }

        PageHost.Content = page;
        UpdateThemeHint();
    }

    /// <summary>左下角显示当前生效的主题，方便对照 WPF 版。</summary>
    private void UpdateThemeHint()
        => ThemeText.Text = Application.Current?.ActualThemeVariant.ToString() ?? Lang.T("String.Settings.Appearance");
}
