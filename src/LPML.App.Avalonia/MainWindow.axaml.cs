using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.App.Avalonia.Views;
using LPML.Core;
using LPML.Core.Config;
using LPML.Core.Download;
using LPML.Core.Utils;

namespace LPML.App.Avalonia;

/// <summary>导航项：与 WPF 版同一套分级结构，支持无限子级。</summary>
public sealed class AvaloniaNavItem
{
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "";
    public string? PageKey { get; set; }
    public string? DialogKind { get; set; }
    public List<AvaloniaNavItem> Children { get; set; } = new();
}

/// <summary>支持 ?tab= 参数的页面。</summary>
public interface IAvaloniaParameterizedPage
{
    void ApplyArguments(string arguments);
}

public partial class MainWindow : Window
{
    private readonly Dictionary<string, Control> _pages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<Control>> _factories = new(StringComparer.Ordinal);
    private List<AvaloniaNavItem>? _sections;
    private AvaloniaNavItem? _currentSection;
    private string _currentPageKey = "play";
    private bool _suppressNav;
    private bool _tasksHooked;
    private Bitmap? _background;

    public MainWindow()
    {
        InitializeComponent();

        VersionTextSafe();
        ApplyLauncherTitle();
        ApplyBackground();
        BuildNavigation();
        RefreshAccount();
        HookTasks();
        HookSession();
        Navigate("play");

        Closing += MainWindow_OnClosing;

        // 启动时刷新账户（令牌过期这类问题自动修），与 WPF 版一致
        var context = LauncherHost.Context;
        if (context is not null && context.Settings.Advanced.AutoRefreshAccount)
            _ = Task.Run(() => context.Accounts.RefreshAllAsync());

        // 在线更新：后台检查，不阻塞启动；失败只记日志
        _ = UpdateCoordinator.CheckOnStartupAsync(this);
    }

    private void VersionTextSafe()
    {
        // 老版本 XAML 里可能没有这个控件；找不到时直接跳过
        var node = this.FindControl<TextBlock>("VersionText");
        if (node is not null) node.Text = "v" + LPML.Core.BuildInfo.Version;
    }

    private void ApplyLauncherTitle()
    {
        var context = LauncherHost.Context;
        if (context is null) return;
        var custom = context.Settings.Appearance.LauncherTitle;
        Title = string.IsNullOrWhiteSpace(custom) ? "LPML" : custom.Trim();
    }

    private void ApplyBackground()
    {
        var context = LauncherHost.Context;
        var path = context?.Settings.Appearance.BackgroundImage;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            BackgroundLayer.IsVisible = false;
            return;
        }
        try
        {
            _background?.Dispose();
            _background = new Bitmap(path);
            BackgroundImage.Source = _background;
            BackgroundImage.Opacity = Math.Clamp(context!.Settings.Appearance.BackgroundOpacity, 0.05, 1.0);
            BackgroundImage.Stretch = context.Settings.Appearance.BackgroundStretch switch
            {
                "Uniform" => Stretch.Uniform,
                "None" => Stretch.None,
                _ => Stretch.UniformToFill
            };
            BackgroundLayer.IsVisible = true;
        }
        catch (Exception ex)
        {
            Log.Warn("UI", "加载背景失败：" + ex.Message);
            BackgroundLayer.IsVisible = false;
        }
    }

    private void BuildNavigation()
    {
        _sections = new List<AvaloniaNavItem>
        {
            new() { Title = Lang.T("String.Play.Title"), Icon = "▶", PageKey = "play" },
            new()
            {
                Title = Lang.T("String.Instance.Title"), Icon = "🧩", PageKey = "instances",
                Children =
                {
                    new() { Title = Lang.T("String.Instance.Title"), Icon = "🧩", PageKey = "instances" },
                    new() { Title = Lang.T("String.Nav.Folders"), Icon = "📁", PageKey = "folders" },
                    new() { Title = Lang.T("String.Nav.InstanceSettings"), Icon = "⚙", PageKey = "instancesettings" },
                    new() { Title = Lang.T("String.Nav.Mods"), Icon = "🧰", PageKey = "mods" },
                    new() { Title = Lang.T("String.Content.Title"), Icon = "🌐", PageKey = "content" },
                    new() { Title = Lang.T("String.Multi.Title"), Icon = "🔗", PageKey = "multiplayer" }
                }
            },
            new()
            {
                Title = Lang.T("String.Download.Title"), Icon = "⬇", PageKey = "download",
                Children =
                {
                    new() { Title = Lang.T("String.Download.TabInstall"), Icon = "🎮", PageKey = "download" },
                    new() { Title = Lang.T("String.Download.TabModpack"), Icon = "📦", PageKey = "download?tab=pack" },
                    new() { Title = Lang.T("String.Download.TabModDownload"), Icon = "🧩", PageKey = "moddownload" },
                    new() { Title = Lang.T("String.Download.TabLoader"), Icon = "🧩", PageKey = "loader" }
                }
            },
            new()
            {
                Title = Lang.T("String.Settings.Title"), Icon = "⚙", PageKey = "settings",
                Children =
                {
                    new() { Title = Lang.T("String.Nav.Mirror"), Icon = "🌍", PageKey = "settings?tab=mirror" },
                    new() { Title = Lang.T("String.Nav.DownloadSettings"), Icon = "⚡", PageKey = "settings?tab=download" },
                    new() { Title = Lang.T("String.Nav.Temp"), Icon = "🧹", PageKey = "settings?tab=temp" },
                    new() { Title = Lang.T("String.Settings.GroupPaths"), Icon = "📁", PageKey = "settings?tab=paths" },
                    new() { Title = Lang.T("String.Account.Title"), Icon = "👤", PageKey = "settings?tab=account" },
                    new() { Title = Lang.T("String.Nav.JavaMemory"), Icon = "☕", PageKey = "settings?tab=java" },
                    new() { Title = Lang.T("String.Nav.LaunchSettings"), Icon = "🚀", PageKey = "settings?tab=launch" },
                    new() { Title = Lang.T("String.Nav.Appearance"), Icon = "🎨", PageKey = "settings?tab=appearance" },
                    new() { Title = Lang.T("String.Nav.Update"), Icon = "⬆", PageKey = "settings?tab=update" },
                    new() { Title = Lang.T("String.Nav.Advanced"), Icon = "🛠", PageKey = "settings?tab=advanced" },
                    new() { Title = Lang.T("String.Log.Title"), Icon = "📜", PageKey = "logs" },
                    new() { Title = Lang.T("String.About.Title"), Icon = "ℹ", PageKey = "about" }
                }
            },
            new() { Title = Lang.T("String.Help.Nav"), Icon = "📖", PageKey = "help" }
        };

        NavList.ItemsSource = _sections;

        _factories["play"] = () => new PlayPage();
        _factories["instances"] = () => new InstancesPage();
        _factories["folders"] = () => new FoldersPage();
        _factories["instancesettings"] = () => new InstanceSettingsPage();
        _factories["download"] = () => new DownloadPage();
        _factories["loader"] = () => new LoaderInstallPage();
        _factories["moddownload"] = () => new ModDownloadPage();
        _factories["content"] = () => new Views.ContentPage();
        _factories["mods"] = () => new ModsPage();
        _factories["accounts"] = () => new AccountsPage();
        _factories["settings"] = () => new SettingsPage();
        _factories["logs"] = () => new LogPage();
        _factories["multiplayer"] = () => new MultiplayerPage();
        _factories["tasks"] = () => new TaskCenterPage();
        _factories["about"] = () => new AboutPage();
        _factories["help"] = () => new HelpPage();
    }

    private void NavList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressNav || NavList.SelectedItem is not AvaloniaNavItem item) return;
        if (item.Children.Count == 0)
        {
            ShowLevel1();
            Navigate(item.PageKey ?? "play");
            return;
        }
        OpenSection(item);
    }

    private void OpenSection(AvaloniaNavItem section)
    {
        _currentSection = section;
        BackText.Text = Lang.T("String.Main.Back");
        SubNavList.ItemsSource = section.Children;
        Level1.IsVisible = false;
        Level2.IsVisible = true;
        if (section.Children.Count > 0)
        {
            _suppressNav = true;
            try { SubNavList.SelectedIndex = 0; }
            finally { _suppressNav = false; }
            ShowSubPage(section.Children[0].PageKey ?? section.PageKey ?? "play");
        }
    }

    private void SubNavList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressNav || SubNavList.SelectedItem is not AvaloniaNavItem item) return;
        if (!string.IsNullOrEmpty(item.DialogKind))
        {
            _ = ShowAccountDialog(item.DialogKind!);
            return;
        }
        if (string.IsNullOrEmpty(item.PageKey)) return;
        ShowSubPage(item.PageKey!);
    }

    private async Task ShowAccountDialog(string kind)
    {
        // 与 WPF 版一致：四种登录方式各自一个小窗，主页面始终保留完整账户列表
        var window = new AccountLoginWindow(kind);
        await window.ShowDialog(this);
        ShowSubPage("accounts");
        RefreshAccountsPage();
    }

    /// <summary>登录成功后刷新账户页与侧栏账户显示（供登录窗回调）。</summary>
    public void RefreshAccountsPage()
    {
        RefreshAccount();
        if (FindPage("accounts") is AccountsPage page) page.Refresh();
    }

    private void ShowSubPage(string pageKey)
    {
        var page = GetOrCreatePage(pageKey);
        if (page is null) return;
        SubPageHost.Content = page;
        _currentPageKey = pageKey;
        UpdateStartButton();
    }

    private void Back_OnClick(object? sender, RoutedEventArgs e)
    {
        ShowLevel1();
        _suppressNav = true;
        try { NavList.SelectedItem = null; }
        finally { _suppressNav = false; }
    }

    private void ShowLevel1()
    {
        Level2.IsVisible = false;
        Level1.IsVisible = true;
        StartGameButton.IsVisible = true;
        _currentSection = null;
    }

    private Control? GetOrCreatePage(string pageKey)
    {
        var key = pageKey.Split('?')[0];
        var argument = pageKey.Contains('?') ? pageKey.Split('?')[1] : "";
        if (!_factories.TryGetValue(key, out var factory)) return null;
        if (!_pages.TryGetValue(key, out var page))
        {
            page = factory();
            _pages[key] = page;
        }
        if (page is IAvaloniaParameterizedPage parameterized) parameterized.ApplyArguments(argument);
        return page;
    }

    private void Navigate(string pageKey)
    {
        var page = GetOrCreatePage(pageKey);
        if (page is null) return;
        PageHost.Content = page;
        _currentPageKey = pageKey;
        UpdateStartButton();
    }

    /// <summary>右下角常驻「开始游戏」：在开始页就直接启动，否则先跳回开始页。</summary>
    private async void StartGame_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!Level2.IsVisible && _currentPageKey == "play" && PageHost.Content is PlayPage play)
        {
            await play.LaunchAsync();
            return;
        }
        if (Level2.IsVisible) ShowLevel1();
        _suppressNav = true;
        try { NavList.SelectedItem = _sections?.FirstOrDefault(); }
        finally { _suppressNav = false; }
        Navigate("play");
        UpdateStartButton();
    }

    private void AccountEntry_OnClick(object? sender, RoutedEventArgs e)
    {
        var root = new AvaloniaNavItem
        {
            Title = Lang.T("String.Account.Title"), Icon = "👤", PageKey = "accounts",
            Children =
            {
                new() { Title = Lang.T("String.Account.TabMicrosoft"), Icon = "🪟", PageKey = "accounts", DialogKind = "microsoft" },
                new() { Title = Lang.T("String.Account.TabOffline"), Icon = "🔌", PageKey = "accounts", DialogKind = "offline" },
                new() { Title = Lang.T("String.Account.TabYggdrasil"), Icon = "🌐", PageKey = "accounts", DialogKind = "yggdrasil" },
                new() { Title = Lang.T("String.Account.LittleSkinTitle"), Icon = "🎀", PageKey = "accounts", DialogKind = "littleskin" }
            }
        };
        _currentSection = root;
        BackText.Text = Lang.T("String.Main.Back");
        SubNavList.ItemsSource = root.Children;
        Level1.IsVisible = false;
        Level2.IsVisible = true;
        _suppressNav = true;
        try { SubNavList.SelectedIndex = -1; }
        finally { _suppressNav = false; }
        ShowSubPage("accounts");
    }

    public void RefreshAccount()
    {
        var context = LauncherHost.Context;
        if (context is null) return;
        var account = context.Accounts.Current(context.Settings.SelectedAccountId);
        if (account is null)
        {
            AccountName.Text = Lang.T("String.Main.NoAccount");
            AccountType.Text = Lang.T("String.Main.AccountHint");
            return;
        }
        AccountName.Text = account.DisplayName;
        AccountType.Text = account.TypeName;
    }

    // ── 任务中心 ─────────────────────────────────────────────
    private void HookSession()
    {
        var session = LauncherHost.Session;
        if (session is null) return;
        session.RunningChanged += (_, _) => Dispatcher.UIThread.Post(RefreshSessionList);
    }

    private void HookTasks()
    {
        if (_tasksHooked) return;
        var downloads = LauncherHost.Context?.Downloads;
        if (downloads is null) return;
        _tasksHooked = true;
        downloads.ItemChanged += (_, _) => Dispatcher.UIThread.Post(UpdateTaskButton);
        downloads.ProgressChanged += (_, _) => Dispatcher.UIThread.Post(UpdateTaskButton);
        downloads.Finished += (_, _) => Dispatcher.UIThread.Post(UpdateTaskButton);
    }

    private void UpdateTaskButton()
    {
        try
        {
            var context = LauncherHost.Context;
            var items = context?.Downloads.Items ?? new List<DownloadItem>();
            var active = items.Count(i => i.IsActive);
            var has = (context?.Downloads.Tasks.Count ?? 0) > 0 || items.Count > 0;
            TaskButton.IsVisible = has;
            TaskButtonText.Text = active > 0 ? Lang.F("String.Task.Running", active) : Lang.T("String.Task.Title");
            if (!has) TaskPanel.IsVisible = false;
        }
        catch (Exception ex) { Log.Warn("UI", "更新任务按钮失败：" + ex.Message); }
    }

    /// <summary>任务面板里的关闭按钮：只收起面板，不动下载队列。</summary>
    public void HideTaskPanel() => TaskPanel.IsVisible = false;

    private void TaskButton_OnClick(object? sender, RoutedEventArgs e)
    {
        TaskPanel.IsVisible = !TaskPanel.IsVisible;
        if (TaskPanel.IsVisible && TaskCenterView is TaskCenterPage page) page.Refresh();
    }

    // ── 会话 ────────────────────────────────────────────────
    private void UpdateStartButton()
    {
        StartGameButton.Content = Level2.IsVisible || _currentPageKey != "play"
            ? Lang.T("String.Main.StartGame")
            : Lang.T("String.Main.LaunchGame");
        RefreshSessionList();
    }

    private void RefreshSessionList()
    {
        var sessions = LauncherHost.Session?.Snapshot() ?? new List<GameSessionInfo>();
        SessionList.ItemsSource = sessions;
        CloseGameButton.IsVisible = sessions.Count > 0;
        if (sessions.Count == 0) SessionPanel.IsVisible = false;
        if (SessionList.SelectedIndex < 0 && sessions.Count > 0) SessionList.SelectedIndex = 0;
    }

    private void CloseGameButton_OnClick(object? sender, RoutedEventArgs e)
    {
        RefreshSessionList();
        if ((LauncherHost.Session?.RunningCount ?? 0) > 0)
            SessionPanel.IsVisible = !SessionPanel.IsVisible;
    }

    private void EndGameCancel_OnClick(object? sender, RoutedEventArgs e) => SessionPanel.IsVisible = false;

    private void EndSelectedGame_OnClick(object? sender, RoutedEventArgs e)
    {
        if (SessionList.SelectedItem is not GameSessionInfo picked)
        {
            Notice.Info(Lang.T("String.Msg.Game.SelectSession"));
            return;
        }
        LauncherHost.Session?.Kill(picked.Id);
        SessionPanel.IsVisible = false;
        RefreshSessionList();
    }

    // ── 标题栏 ──────────────────────────────────────────────
    private void TitleBar_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        BeginMoveDrag(e);
    }

    private void Minimize_OnClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_OnClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();

    private void Restart_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            });
            Environment.Exit(0);
        }
        catch (Exception ex) { Log.Warn("App", "重启失败：" + ex.Message); }
    }

    /// <summary>
    /// 把任意内容放进当前层级的显示区（联机创建 / 加入 / 房间、下载详情等都走这里）。
    /// 在二级界面里替换二级内容，否则替换一级页面——与 WPF 版 NavigateToContent 一致。
    /// </summary>
    public void ShowDetail(Control content)
    {
        var inLevel2 = Level2.IsVisible;
        if (inLevel2) SubPageHost.Content = content;
        else PageHost.Content = content;
        _currentPageKey = "detail";
        UpdateStartButton();
    }

    /// <summary>供页面之间协作：按 key 取（或创建）页面，与 WPF 版 FindPage 对应。</summary>
    public Control? FindPage(string key) => GetOrCreatePage(key);

    /// <summary>供页面之间跳转（例如补全文件失败时跳到下载页）。</summary>
    public void NavigateTo(string pageKey)
    {
        ShowLevel1();
        _suppressNav = true;
        try { NavList.SelectedItem = null; }
        finally { _suppressNav = false; }
        Navigate(pageKey);
    }

    /// <summary>实例设置唯一入口：实例页双击和侧栏「实例设置」都走这里。</summary>
    public void ShowInstanceSettings(LPML.Core.Instances.GameInstance? instance = null)
    {
        var section = _sections?.FirstOrDefault(s => s.Children.Any(c => c.PageKey == "instancesettings"));
        var item = section?.Children.FirstOrDefault(c => c.PageKey == "instancesettings");
        if (section is not null && item is not null)
        {
            OpenSectionWithoutSelect(section, item);
        }
        else
        {
            NavigateTo("instancesettings");
        }
        if (instance is not null && FindPage("instancesettings") is InstanceSettingsPage page)
            page.SetInstance(instance);
    }

    /// <summary>打开分区并定位到指定子项（不依赖选中事件，避免重复触发）。</summary>
    private void OpenSectionWithoutSelect(AvaloniaNavItem section, AvaloniaNavItem item)
    {
        _currentSection = section;
        BackText.Text = Lang.T("String.Main.Back");
        SubNavList.ItemsSource = section.Children;
        Level1.IsVisible = false;
        Level2.IsVisible = true;
        _suppressNav = true;
        try { SubNavList.SelectedItem = item; }
        finally { _suppressNav = false; }
        ShowSubPage(item.PageKey ?? "play");
    }

    /// <summary>跳到联机入口（联机在「实例」分区的二级页里）。</summary>
    public void ShowMultiplayer()
    {
        var section = _sections?.FirstOrDefault(s => s.Children.Any(c => c.PageKey == "multiplayer"));
        var item = section?.Children.FirstOrDefault(c => c.PageKey == "multiplayer");
        if (section is not null && item is not null) OpenSectionWithoutSelect(section, item);
        else NavigateTo("multiplayer");
    }

    /// <summary>从模组页跳进下载模组页，并预选那个实例。</summary>
    public void OpenModDownloadFor(LPML.Core.Instances.GameInstance? instance)
    {
        if (instance is not null) ModDownloadPage.PendingInstanceId = instance.Id;
        var section = _sections?.FirstOrDefault(s => s.PageKey == "download");
        var item = section?.Children.FirstOrDefault(c => c.PageKey == "moddownload");
        if (section is not null && item is not null) OpenSectionWithoutSelect(section, item);
    }

    /// <summary>
    /// 切换语言后整窗重建：Avalonia 的文案在构建时解析，没有 WPF 的 DynamicResource，
    /// 所以清空页面缓存、按新语言重建导航与当前页，效果等同「立即生效」。
    /// </summary>
    public void ReloadForLanguage()
    {
        _pages.Clear();
        _factories.Clear();
        _sections = null;
        _currentSection = null;
        _currentPageKey = "play";
        Level2.IsVisible = false;
        Level1.IsVisible = true;
        PageHost.Content = null;
        SubPageHost.Content = null;

        ApplyLauncherTitle();
        BuildNavigation();
        RefreshAccount();
        HookTasks();
        Navigate("play");
        UpdateStartButton();
    }

    /// <summary>补全文件失败时跳到版本安装页（与 WPF 版同名）。</summary>
    public void OpenVersionInstallFor(LPML.Core.Instances.GameInstance? instance)
    {
        var section = _sections?.FirstOrDefault(s => s.PageKey == "download");
        var item = section?.Children.FirstOrDefault(c => c.PageKey == "download");
        if (section is not null && item is not null) OpenSectionWithoutSelect(section, item);
        else NavigateTo("download");
        if (FindPage("download") is DownloadPage page && instance is not null)
            page.PreselectInstance(instance);
    }

    private void MainWindow_OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // 必须更新：弹窗不允许关闭，主窗口也一样，否则能从旁边绕过去
        if (UpdateCoordinator.IsMandatoryPending) { e.Cancel = true; return; }
        LauncherHost.Context?.Save();
    }
}
