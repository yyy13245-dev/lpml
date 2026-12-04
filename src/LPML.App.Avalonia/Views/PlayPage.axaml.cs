using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Auth;
using LPML.Core.Config;
using LPML.Core.Download;
using LPML.Core.Instances;
using LPML.Core.Launch;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版开始游戏页。布局与交互按 WPF 版对齐：
/// 实例信息头（图标 / 名称 / 摘要）→ 实例与账户选择 → 一键静音 → 状态 / 进度 / 启动，
/// 右侧是运行环境（游戏目录 / Java / 下载源），底部保留快捷操作。
/// 真正的启动编排在 GameLaunchService 里，页面只负责状态回显。
/// </summary>
public partial class PlayPage : UserControl
{
    private GameInstance? _instance;
    private Account? _account;
    private bool _launching;
    private bool _ready;
    private bool _sessionHooked;
    private bool _contextHooked;
    private bool _launcherHooked;

    public PlayPage()
    {
        InitializeComponent();
        _ready = true;
        LoadFromCore();

        // 页面是缓存复用的：每次挂到窗口上重新订阅，卸下时全部退订，避免重复触发或泄漏
        AttachedToVisualTree += (_, _) =>
        {
            HookContext();
            HookSession();
            HookLauncher();
            Reload();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            UnhookContext();
            UnhookSession();
            UnhookLauncher();
        };
    }

    private void HookContext()
    {
        if (_contextHooked) return;
        var context = LauncherHost.Context;
        if (context is null) return;
        context.Instances.InstancesChanged += OnInstancesChanged;
        _contextHooked = true;
    }

    private void UnhookContext()
    {
        if (!_contextHooked) return;
        var context = LauncherHost.Context;
        if (context is not null) context.Instances.InstancesChanged -= OnInstancesChanged;
        _contextHooked = false;
    }

    private void HookLauncher()
    {
        if (_launcherHooked) return;
        var launcher = LauncherHost.Launcher;
        if (launcher is null) return;
        launcher.StatusChanged += OnLaunchStatus;
        _launcherHooked = true;
    }

    private void UnhookLauncher()
    {
        if (!_launcherHooked) return;
        var launcher = LauncherHost.Launcher;
        if (launcher is not null) launcher.StatusChanged -= OnLaunchStatus;
        _launcherHooked = false;
    }

    private void OnInstancesChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => OnInstancesChanged(sender, e)); return; }
        if (_ready) Reload();
    }

    private void HookSession()
    {
        if (_sessionHooked || LauncherHost.Session is null) return;
        LauncherHost.Session.RunningChanged += OnGameRunningChanged;
        _sessionHooked = true;
    }

    private void UnhookSession()
    {
        if (!_sessionHooked || LauncherHost.Session is null) return;
        LauncherHost.Session.RunningChanged -= OnGameRunningChanged;
        _sessionHooked = false;
    }

    private void OnGameRunningChanged(object? sender, bool running)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => OnGameRunningChanged(sender, running)); return; }
        ApplyLaunchButtonState();
    }

    /// <summary>允许多个实例同时运行，这个按钮始终用来启动，不切成「关闭游戏」。</summary>
    private void ApplyLaunchButtonState()
    {
        if (LaunchButton is null) return;
        if (_launching)
        {
            LaunchButton.Content = Lang.T("String.Msg.Game.Launching");
            LaunchButton.IsEnabled = false;
            return;
        }
        LaunchButton.Content = Lang.T("String.Play.Launch");
        LaunchButton.IsEnabled = true;
    }

    private void LoadFromCore()
    {
        var context = LauncherHost.Context;
        var instances = context?.InstancesInCurrentFolder() ?? new List<GameInstance>();
        var accounts = context?.Accounts.Accounts ?? new List<Account>();

        InstanceCombo.ItemsSource = instances;
        AccountCombo.ItemsSource = accounts;

        var selected = context?.Instances.Find(context.Settings.SelectedInstanceId) ?? instances.FirstOrDefault();
        if (selected is not null && context is not null && !context.IsInCurrentFolder(selected))
            selected = instances.FirstOrDefault();
        InstanceCombo.SelectedItem = selected;

        var accountId = context?.Settings.SelectedAccountId;
        AccountCombo.SelectedItem = context?.Accounts.Current(accountId) ?? accounts.FirstOrDefault();

        UpdateInstanceInfo();
        UpdateRuntimeInfo();
        UpdateMuteButtonState(selected);
        _ = DetectJavaAsync();

        if (LauncherHost.Error is not null) LaunchHint.Text = LauncherHost.Error;
    }

    /// <summary>刷新下拉项。ItemsSource 指向同一个 List 引用时不会重建，先清空再给新列表。</summary>
    private void Reload()
    {
        var context = LauncherHost.Context;
        if (context is null) return;

        var keep = _instance?.Id ?? context.Settings.SelectedInstanceId;
        var instances = context.InstancesInCurrentFolder();
        InstanceCombo.ItemsSource = null;
        InstanceCombo.ItemsSource = instances;
        var selected = instances.FirstOrDefault(i => i.Id == keep) ?? instances.FirstOrDefault();
        InstanceCombo.SelectedItem = selected;

        UpdateInstanceInfo();
        UpdateRuntimeInfo();
        UpdateMuteButtonState(selected);
    }

    private void UpdateRuntimeInfo()
    {
        var context = LauncherHost.Context;
        var totalMb = SystemMemory.TotalPhysicalMb;
        MemoryText.Text = totalMb > 0 ? $"{totalMb / 1024} GB" : "—";
        DirText.Text = context?.Paths.GameDirectory ?? "—";
        MirrorText.Text = context?.Settings.Mirror.Default switch
        {
            MirrorKind.Official => Lang.T("String.Msg.Play.OfficialMirror"),
            MirrorKind.BMCLAPI or MirrorKind.MCBBS => "BMCLAPI",
            MirrorKind.FastMCMirror => Lang.T("String.Mirror.FastMCMirror"),
            _ => Lang.T("String.Msg.Common.Unknown")
        };
    }

    private async Task DetectJavaAsync()
    {
        JavaText.Text = Lang.T("String.Msg.Play.Detecting");
        try
        {
            var text = await Task.Run(() =>
            {
                var pool = LauncherHost.Context?.Javas.Javas;
                var recommended = pool?.FirstOrDefault();
                return recommended is null ? Lang.T("String.Msg.Play.NoJava") : recommended.DisplayName;
            });
            JavaText.Text = text;
        }
        catch (Exception ex)
        {
            JavaText.Text = Lang.T("String.Msg.Play.NoJava");
            Log.Warn("Play", "检测 Java 失败：" + ex.Message);
        }
    }

    private void UpdateInstanceInfo()
    {
        if (_instance is not null)
        {
            InstanceNameText.Text = _instance.Name;
            InstanceDetailText.Text = Lang.F("String.Msg.Play.InstanceSummary",
                _instance.VersionId, _instance.LoadersText, _instance.PlayCount);
        }
        else
        {
            InstanceNameText.Text = Lang.T("String.Msg.Play.NoInstance");
            InstanceDetailText.Text = Lang.T("String.Msg.Play.CreateInstanceHint");
        }
    }

    private void InstanceCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // XAML 解析期间可能提前触发选中事件，此时后面的控件尚未创建
        if (!_ready || MuteButton is null) return;
        _instance = InstanceCombo.SelectedItem as GameInstance;
        if (_instance is not null && LauncherHost.Context is { } context)
        {
            context.Settings.SelectedInstanceId = _instance.Id;
            context.Save();
        }
        UpdateInstanceInfo();
        UpdateMuteButtonState(_instance);
    }

    private void AccountCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _account = AccountCombo.SelectedItem as Account;
        if (_account is not null && LauncherHost.Context is { } context)
        {
            context.Settings.SelectedAccountId = _account.Id;
            context.Save();
        }
    }

    /// <summary>一键静音：把该实例 options.txt 里的音量写成 0。</summary>
    private void MuteButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (LauncherHost.Context is not { } context) return;
        if (_instance is null)
        {
            Notice.Info(Lang.T("String.Msg.Play.SelectInstanceFirst"));
            return;
        }

        try
        {
            var changed = MuteModeService.MuteNow(_instance, context.Instances);
            UpdateMuteButtonState(_instance);
            StatusText.Text = changed > 0
                ? Lang.T("String.Play.Muted")
                : Lang.T("String.Play.AlreadyMuted");
        }
        catch (Exception ex)
        {
            Log.Error("Mute", Lang.T("String.Play.MuteFailed"), ex);
            Notice.Warn(Lang.T("String.Play.MuteFailed") + ex.Message);
        }
    }

    /// <summary>按当前是否已静音更新按钮文案。</summary>
    private void UpdateMuteButtonState(GameInstance? instance)
    {
        if (MuteButton is null) return;
        if (instance is null || LauncherHost.Context is not { } context)
        {
            MuteButton.Content = Lang.T("String.Play.MuteAction");
            MuteButton.IsEnabled = false;
            return;
        }
        var muted = MuteModeService.IsMuted(instance, context.Instances);
        MuteButton.Content = muted ? Lang.T("String.Play.Muted") : Lang.T("String.Play.MuteAction");
        MuteButton.IsEnabled = !muted && !_launching;
    }

    private void OnLaunchStatus(object? sender, string text)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => OnLaunchStatus(sender, text)); return; }
        if (StatusText is not null) StatusText.Text = text;
    }

    private void LaunchButton_OnClick(object? sender, RoutedEventArgs e)
        => _ = LaunchAsync();

    /// <summary>
    /// 启动当前选中的实例。主窗口右下角的「开始游戏」也走这里：
    /// 补全文件 → 登录 → 启动 → 进度窗与独立日志窗口都交给 GameLaunchService。
    /// </summary>
    public async Task<bool> LaunchAsync()
    {
        if (_launching) return false;
        var context = LauncherHost.Context;
        if (context is null)
        {
            StatusText.Text = LauncherHost.Error ?? Lang.T("String.Msg.Play.SelectInstanceFirst");
            return false;
        }
        if (_instance is null)
        {
            Notice.Info(Lang.T("String.Msg.Play.SelectInstanceFirst"));
            return false;
        }
        if (_account is null)
        {
            Notice.Info(Lang.T("String.Msg.Play.AddAccountFirst"));
            return false;
        }

        var launcher = LauncherHost.Launcher;
        if (launcher is null)
        {
            StatusText.Text = Lang.T("String.Msg.Play.LaunchFailedPrefix") + (LauncherHost.Error ?? "");
            return false;
        }

        _launching = true;
        SetLaunching(true);
        LaunchProgress.IsVisible = true;
        LaunchProgress.Value = 0;
        StatusText.Text = Lang.T("String.Msg.Play.CheckingFiles");

        // 下载进度同步到页内进度条（补全文件阶段才有意义）
        void OnProgress(object? s, DownloadAggregate agg)
            => Dispatcher.UIThread.Post(() =>
            {
                LaunchProgress.Value = agg.Progress;
                StatusText.Text = Lang.F("String.Msg.Play.RepairProgress",
                    agg.Completed, agg.Total, FileHelper.HumanSpeed(agg.BytesPerSecond));
            });
        context.Downloads.ProgressChanged += OnProgress;

        try
        {
            context.Settings.SelectedInstanceId = _instance.Id;
            context.Settings.SelectedAccountId = _account.Id;

            var result = await launcher.LaunchAsync(_instance, false);
            if (result.Success)
            {
                StatusText.Text = Lang.F("String.Msg.Play.Running", result.ProcessId);
                LaunchHint.Text = Lang.F("String.Avalonia.LaunchOk", result.ProcessId);
            }
            else
            {
                StatusText.Text = Lang.T("String.Msg.Play.LaunchFailedPrefix") + result.ErrorMessage;
                LaunchHint.Text = result.ErrorMessage;
            }
            return result.Success;
        }
        catch (Exception ex)
        {
            StatusText.Text = Lang.T("String.Msg.Play.LaunchFailedPrefix") + ex.Message;
            LaunchHint.Text = ex.Message;
            Log.Error("Launch", "Avalonia launch failed", ex);
            return false;
        }
        finally
        {
            context.Downloads.ProgressChanged -= OnProgress;
            _launching = false;
            SetLaunching(false);
            LaunchProgress.IsVisible = false;
            UpdateMuteButtonState(_instance);
        }
    }

    /// <summary>启动期间锁住会写文件的操作：改实例 / 改静音都会打架。</summary>
    private void SetLaunching(bool launching)
    {
        if (LaunchButton is not null) LaunchButton.IsEnabled = !launching;
        if (InstanceCombo is not null) InstanceCombo.IsEnabled = !launching;
        if (AccountCombo is not null) AccountCombo.IsEnabled = !launching;
        if (MuteButton is not null) MuteButton.IsEnabled = !launching;
        if (launching) ApplyLaunchButtonState();
        else ApplyLaunchButtonState();
    }

    /// <summary>构造启动参数：实例的覆盖值优先，其次全局设置。与 WPF 版逐字段对应。</summary>
    private static LaunchOptions BuildOptions(LauncherContext context, GameInstance instance, Account account)
    {
        var java = context.Settings.Java;
        var launch = context.Settings.Launch;
        var max = instance.MaxMemoryOverrideMb ?? java.MaxMemoryMb;
        var min = instance.MinMemoryOverrideMb ?? java.MinMemoryMb;

        var options = new LaunchOptions
        {
            VersionId = instance.VersionId,
            WorkingDirectory = context.WorkingDirectoryFor(instance),
            JavaPath = instance.JavaPathOverride ?? NullIfEmpty(java.JavaPath),
            MinMemoryMb = Math.Min(min, max),
            MaxMemoryMb = max,
            ExtraJvmArguments = instance.JvmArgumentOverride ?? java.JvmArguments,
            ExtraGameArguments = instance.GameArgumentOverride ?? launch.GameArguments,
            WindowWidth = instance.WindowWidthOverride ?? launch.WindowWidth,
            WindowHeight = instance.WindowHeightOverride ?? launch.WindowHeight,
            Fullscreen = instance.FullscreenOverride ?? launch.Fullscreen,
            ServerAddress = string.IsNullOrWhiteSpace(instance.ServerOverride)
                ? NullIfEmpty(launch.QuickJoinServer)
                : instance.ServerOverride,
            WorldName = NullIfEmpty(launch.QuickJoinWorld),
            EnableCheats = launch.EnableCheats,
            CustomWindowTitle = (instance.UseCustomWindowTitleOverride ?? launch.UseCustomWindowTitle)
                ? (instance.WindowTitleOverride ?? launch.CustomWindowTitle)
                : null,
            ProcessPriority = instance.ProcessPriorityOverride ?? java.ProcessPriority,
            UseIsolatedNativesDirectory = launch.UseIsolatedNativesDirectory,
            EnvironmentVariables = ParseEnvironment(instance.EnvironmentVariablesOverride ?? java.EnvironmentVariables)
        };

        if (account.RequiresAuthlibInjector && !string.IsNullOrEmpty(account.AuthServer))
        {
            options.AuthServerUrl = account.AuthServer;
            options.AuthlibInjectorPath = java.AuthlibInjectorPath;
        }

        return options;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static Dictionary<string, string> ParseEnvironment(string text)
    {
        var result = new Dictionary<string, string>();
        foreach (var line in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf('=');
            if (idx > 0) result[line[..idx].Trim()] = line[(idx + 1)..].Trim();
        }
        return result;
    }

    // ── 快捷操作 ────────────────────────────────────────────

    private void OnOpenGameDir(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null) return;
        var dir = _instance is null ? context.Paths.GameDirectory : context.WorkingDirectoryFor(_instance);
        FileHelper.EnsureDirectory(dir);
        ShellHelper.OpenDirectory(dir);
    }

    private void OnOpenModsDir(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null || _instance is null) return;
        var dir = context.ModsDirectoryFor(_instance);
        FileHelper.EnsureDirectory(dir);
        ShellHelper.OpenDirectory(dir);
    }

    private void OnCheckIntegrity(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null) return;
        if (_instance is null)
        {
            StatusText.Text = Lang.T("String.Msg.Play.SelectInstanceFirst");
            return;
        }
        var missing = context.Launcher.FindMissingFiles(_instance.VersionId);
        StatusText.Text = missing.Count == 0
            ? Lang.T("String.Avalonia.IntegrityOk")
            : Lang.F("String.Msg.Play.MissingFiles", missing.Count);
    }

    private void OnViewCommand(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null || _instance is null || _account is null) return;
        var options = BuildOptions(context, _instance, _account);
        TextDocumentWindow.Show(Lang.T("String.Play.ViewCommand"),
            context.Launcher.BuildPreview(_instance.VersionId, _account, options), this);
    }

    // 卡片的按下态：Avalonia 的 Border 只有 :pointerover，没有 :pressed
    private void OnCardPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control control) control.Classes.Add("pressed");
    }

    private void OnCardReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is Control control) control.Classes.Remove("pressed");
    }

    private void OnCardPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Control control) control.Classes.Remove("pressed");
    }
}
