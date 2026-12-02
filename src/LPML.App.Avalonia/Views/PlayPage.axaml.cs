using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Auth;
using LPML.Core.Instances;
using LPML.Core.Launch;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版开始游戏页：接 Core 的 LaunchService 真启动，
/// 含实例/账户选择、缺文件自动修复、启动结果展示与快捷操作。
/// </summary>
public partial class PlayPage : UserControl
{
    private GameInstance? _instance;
    private Account? _account;
    private bool _launching;

    public PlayPage()
    {
        InitializeComponent();
        LoadFromCore();
    }

    private void LoadFromCore()
    {
        var context = LauncherHost.Context;
        var instances = context?.Instances.Instances ?? new List<GameInstance>();
        var accounts = context?.Accounts.Accounts ?? new List<Account>();

        InstanceCombo.ItemsSource = instances;
        AccountCombo.ItemsSource = accounts;

        var selectedId = context?.Settings.SelectedInstanceId;
        InstanceCombo.SelectedItem = instances.FirstOrDefault(i => i.Id == selectedId) ?? instances.FirstOrDefault();

        var accountId = context?.Settings.SelectedAccountId;
        AccountCombo.SelectedItem = context?.Accounts.Current(accountId) ?? accounts.FirstOrDefault();

        var totalMb = SystemMemory.TotalPhysicalMb;
        MemoryText.Text = totalMb > 0 ? $"{totalMb / 1024} GB" : "—";
        JavaText.Text = context?.Javas.Javas.FirstOrDefault()?.DisplayName ?? Lang.T("String.Msg.Play.NoJava");
        DirText.Text = context?.Paths.GameDirectory ?? "—";
        MirrorText.Text = context?.Settings.Mirror.Default switch
        {
            LPML.Core.Config.MirrorKind.Official => Lang.T("String.Msg.Play.OfficialMirror"),
            LPML.Core.Config.MirrorKind.FastMCMirror => Lang.T("String.Mirror.FastMCMirror"),
            _ => "BMCLAPI"
        };

        if (LauncherHost.Error is not null) LaunchHint.Text = LauncherHost.Error;
    }

    private void InstanceCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // XAML 解析期间可能提前触发选中事件，此时后面的控件尚未创建
        if (InstanceMeta is null) return;
        _instance = InstanceCombo.SelectedItem as GameInstance;
        InstanceMeta.Text = _instance is null
            ? Lang.T("String.Play.NoInstance")
            : _instance.VersionId + " · " + (LauncherHost.Context?.WorkingDirectoryFor(_instance) ?? "");
    }

    private void AccountCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => _account = AccountCombo.SelectedItem as Account;

    private async void OnLaunchClick(object? sender, RoutedEventArgs e)
    {
        if (_launching) return;
        var context = LauncherHost.Context;
        if (context is null)
        {
            LaunchHint.Text = LauncherHost.Error ?? Lang.T("String.Msg.Play.SelectInstanceFirst");
            return;
        }
        if (_instance is null)
        {
            LaunchHint.Text = Lang.T("String.Msg.Play.SelectInstanceFirst");
            return;
        }
        if (_account is null)
        {
            LaunchHint.Text = Lang.T("String.Msg.Play.AddAccountFirst");
            return;
        }

        _launching = true;
        LaunchButton.IsEnabled = false;
        try
        {
            // 缺文件检测 + 自动修复（与 WPF 版同一套 Core 接口）
            var missing = context.Launcher.FindMissingFiles(_instance.VersionId);
            if (missing.Count > 0 && context.Settings.Launch.AutoDownloadMissingFiles)
            {
                LaunchHint.Text = Lang.F("String.Msg.Play.MissingFiles", missing.Count);
                var items = await context.Launcher.BuildRepairItemsAsync(_instance.VersionId);
                if (items.Count > 0)
                {
                    var task = context.Downloads.BeginTask(_instance.Name, "game");
                    context.Downloads.Enqueue(items, task);
                    await context.Downloads.RunAsync();
                    context.Downloads.MarkFinished(task);
                }
            }

            LaunchHint.Text = Lang.T("String.Msg.Play.Launching");
            var options = BuildOptions(context, _instance, _account);
            var result = await context.Launcher.LaunchAsync(_instance.VersionId, _account, options);

            LaunchHint.Text = result.Success
                ? Lang.F("String.Avalonia.LaunchOk", result.ProcessId)
                : Lang.T("String.Msg.Play.LaunchFailedPrefix") + result.ErrorMessage;
        }
        catch (Exception ex)
        {
            LaunchHint.Text = Lang.T("String.Msg.Play.LaunchFailedPrefix") + ex.Message;
            Log.Error("Launch", "Avalonia launch failed", ex);
        }
        finally
        {
            _launching = false;
            LaunchButton.IsEnabled = true;
        }
    }

    /// <summary>构造启动参数：实例的覆盖值优先，其次全局设置。</summary>
    private static LaunchOptions BuildOptions(LauncherContext context, GameInstance instance, Account account)
    {
        var java = context.Settings.Java;
        var launch = context.Settings.Launch;
        var max = instance.MaxMemoryOverrideMb ?? java.MaxMemoryMb;
        var min = instance.MinMemoryOverrideMb ?? java.MinMemoryMb;

        return new LaunchOptions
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
            ServerAddress = NullIfEmpty(launch.QuickJoinServer),
            WorldName = NullIfEmpty(launch.QuickJoinWorld),
            EnableCheats = launch.EnableCheats,
            CustomWindowTitle = launch.UseCustomWindowTitle ? launch.CustomWindowTitle : null,
            ProcessPriority = instance.ProcessPriorityOverride ?? java.ProcessPriority,
            UseIsolatedNativesDirectory = launch.UseIsolatedNativesDirectory,
            EnvironmentVariables = ParseEnvironment(instance.EnvironmentVariablesOverride ?? java.EnvironmentVariables),
            AuthlibInjectorPath = account.RequiresAuthlibInjector ? java.AuthlibInjectorPath : null,
            AuthServerUrl = account.RequiresAuthlibInjector ? account.AuthServer : null
        };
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
        if (_instance is null) return;
        var context = LauncherHost.Context;
        if (context is null) return;
        var missing = context.Launcher.FindMissingFiles(_instance.VersionId);
        LaunchHint.Text = missing.Count == 0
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
