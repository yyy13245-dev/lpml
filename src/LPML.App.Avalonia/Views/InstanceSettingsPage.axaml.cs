using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Instances;
using LPML.Core.Launch;
using LPML.Core.Mods;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 侧边栏风格的实例设置，与 WPF 版同一套七个分区：
/// 概览 / 游戏设置 / 快捷操作 / 模组管理 / 版本隔离 / 高级参数 / 诊断与文件。
/// 侧边栏底部提供打开目录与普通 / 调试启动。
/// </summary>
public partial class InstanceSettingsPage : UserControl
{
    private bool _ready;
    private bool _loaded;
    private GameInstance? _instance;
    private readonly List<ModInfo> _mods = new();

    private LauncherContext? Context => LauncherHost.Context;

    public InstanceSettingsPage()
    {
        InitializeComponent();
        _ready = true;

        SectionList.SelectionChanged += (_, _) => { if (_ready) ShowSelectedPane(); };
        UseCustomTitleCheck.Click += (_, _) => UseCustomTitle_OnChanged();
        OverrideJavaCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        AutoMemoryCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        FullscreenCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        IsolationCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        ShareModsCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        ShareSavesCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        ShareConfigCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        ShareResourcePacksCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        ShareShaderPacksCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        IsolatedNativesCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        InstanceLogMonitorCheck.Click += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        PriorityCombo.SelectionChanged += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        AfterLaunchCombo.SelectionChanged += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());
        IsolationModeCombo.SelectionChanged += (_, _) => Setting_OnChanged(null, new RoutedEventArgs());

        ShowSelectedPane();
        Loaded += (_, _) => Refresh();
    }

    public void SetInstance(GameInstance instance)
    {
        _instance = instance;
        Context?.Settings.SelectedInstanceId = instance.Id;
        if (_ready) Load();
    }

    /// <summary>页面 key 带 ?id=xxx&amp;tab=game 时可以指定实例与分区。</summary>
    public void ApplyArguments(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return;
        foreach (var pair in arguments.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length != 2) continue;
            if (parts[0] == "id")
            {
                var found = Context?.Instances.Find(parts[1]);
                if (found is not null) SetInstance(found);
            }
            else if (parts[0] == "tab")
            {
                SelectSection(parts[1]);
            }
        }
    }

    public void Refresh()
    {
        var context = Context;
        if (context is null) return;

        if (_instance is not null && !context.IsInCurrentFolder(_instance)) _instance = null;
        var selected = context.Instances.Find(context.Settings.SelectedInstanceId);
        if (selected is null || !context.IsInCurrentFolder(selected))
            selected = context.InstancesInCurrentFolder().FirstOrDefault();

        ApplyNoInstanceState(selected is null);
        if (selected is null)
        {
            SidebarInstanceName.Text = Lang.T("String.Msg.InstanceSettings.NoInstance");
            return;
        }

        _instance = selected;
        context.Settings.SelectedInstanceId = selected.Id;
        Load();
    }

    // ── 载入 / 保存 ─────────────────────────────────────────

    private void Load()
    {
        _loaded = false;
        var context = Context;
        var instance = _instance;
        if (context is null || instance is null)
        {
            _loaded = true;
            return;
        }

        SidebarInstanceName.Text = instance.Name;

        NameBox.Text = instance.Name;
        VersionBox.Text = instance.VersionId;
        LoaderBox.Text = instance.LoadersText;
        NotesBox.Text = instance.Notes ?? "";
        PlayCountText.Text = instance.PlayCount.ToString();
        PlayTimeText.Text = instance.PlayTimeText;
        LastPlayedText.Text = instance.LastPlayed.ToString("yyyy-MM-dd HH:mm");

        OverrideJavaCheck.IsChecked = !string.IsNullOrWhiteSpace(instance.JavaPathOverride);
        JavaBox.Text = instance.JavaPathOverride ?? context.Settings.Java.JavaPath ?? "";
        AutoMemoryCheck.IsChecked = instance.AutoMemoryOverride ?? context.Settings.Java.AutoMemory;
        MinMemoryBox.Text = (instance.MinMemoryOverrideMb ?? context.Settings.Java.MinMemoryMb).ToString();
        MaxMemoryBox.Text = (instance.MaxMemoryOverrideMb ?? context.Settings.Java.MaxMemoryMb).ToString();
        WidthBox.Text = (instance.WindowWidthOverride ?? context.Settings.Launch.WindowWidth).ToString();
        HeightBox.Text = (instance.WindowHeightOverride ?? context.Settings.Launch.WindowHeight).ToString();
        FullscreenCheck.IsChecked = instance.FullscreenOverride ?? context.Settings.Launch.Fullscreen;
        UseCustomTitleCheck.IsChecked = instance.UseCustomWindowTitleOverride ?? context.Settings.Launch.UseCustomWindowTitle;
        TitleBox.Text = instance.WindowTitleOverride ?? context.Settings.Launch.CustomWindowTitle;
        TitleBox.IsEnabled = UseCustomTitleCheck.IsChecked == true;
        ServerBox.Text = instance.ServerOverride ?? context.Settings.Launch.QuickJoinServer;
        PriorityCombo.SelectedIndex = PriorityIndex(instance.ProcessPriorityOverride ?? context.Settings.Java.ProcessPriority);
        AfterLaunchCombo.SelectedIndex = instance.AfterLaunchOverride.HasValue
            ? Math.Clamp(instance.AfterLaunchOverride.Value + 1, 0, 3)
            : 0;

        IsolationCheck.IsChecked = instance.Isolated;
        IsolationModeCombo.SelectedIndex = instance.IsolationModeOverride switch
        {
            IsolationMode.UserData => 1,
            IsolationMode.Full => 2,
            _ => 0
        };
        ShareModsCheck.IsChecked = instance.ShareMods;
        ShareSavesCheck.IsChecked = instance.ShareSaves;
        ShareConfigCheck.IsChecked = instance.ShareConfig;
        ShareResourcePacksCheck.IsChecked = instance.ShareResourcePacks;
        ShareShaderPacksCheck.IsChecked = instance.ShareShaderPacks;
        WorkingDirText.Text = context.WorkingDirectoryFor(instance);

        JvmArgsBox.Text = instance.JvmArgumentOverride ?? context.Settings.Java.JvmArguments;
        GameArgsBox.Text = instance.GameArgumentOverride ?? context.Settings.Launch.GameArguments;
        EnvBox.Text = instance.EnvironmentVariablesOverride ?? context.Settings.Java.EnvironmentVariables;
        PreLaunchBox.Text = instance.PreLaunchCommand ?? "";
        IsolatedNativesCheck.IsChecked = context.Settings.Launch.UseIsolatedNativesDirectory;

        InstanceLogMonitorCheck.IsChecked = instance.MonitorLog;
        VerifyStatusText.Text = "";

        var launchSummary = !string.IsNullOrWhiteSpace(instance.LastLaunchSummary)
            ? instance.LastLaunchSummary!
              + (instance.LastLaunchAt.HasValue ? " · " + instance.LastLaunchAt!.Value.ToString("MM-dd HH:mm") : "")
            : Lang.T("String.Msg.InstanceSettings.NoJavaRecord");
        LastLaunchText.Text = Lang.F("String.Msg.InstanceSettings.LastLaunch",
            instance.LastPlayed.ToString("yyyy-MM-dd HH:mm")) + "\n" + launchSummary;

        UpdatePrivacyHint();
        LoadMods();
        ShowSelectedPane();
        _loaded = true;
    }

    private void ApplyNoInstanceState(bool noInstance)
    {
        NoInstanceNotice.IsVisible = noInstance;
        foreach (var pane in AllPanes()) pane.IsEnabled = !noInstance;
        SectionList.IsEnabled = !noInstance;
    }

    private void Save()
    {
        var context = Context;
        var instance = _instance;
        if (context is null || instance is null) return;

        instance.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? instance.Name : NameBox.Text.Trim();
        instance.Notes = NotesBox.Text?.Trim() ?? "";

        instance.JavaPathOverride = OverrideJavaCheck.IsChecked == true
            ? (string.IsNullOrWhiteSpace(JavaBox.Text) ? null : JavaBox.Text.Trim())
            : null;
        if (OverrideJavaCheck.IsChecked == true) context.Settings.Java.JavaPath = JavaBox.Text?.Trim() ?? "";

        instance.AutoMemoryOverride = AutoMemoryCheck.IsChecked;
        instance.MinMemoryOverrideMb = int.TryParse(MinMemoryBox.Text?.Trim(), out var min) ? min : null;
        instance.MaxMemoryOverrideMb = int.TryParse(MaxMemoryBox.Text?.Trim(), out var max) ? max : null;

        instance.WindowWidthOverride = int.TryParse(WidthBox.Text?.Trim(), out var width) ? width : null;
        instance.WindowHeightOverride = int.TryParse(HeightBox.Text?.Trim(), out var height) ? height : null;
        instance.FullscreenOverride = FullscreenCheck.IsChecked;

        instance.ServerOverride = string.IsNullOrWhiteSpace(ServerBox.Text) ? null : ServerBox.Text.Trim();

        instance.UseCustomWindowTitleOverride = UseCustomTitleCheck.IsChecked;
        instance.WindowTitleOverride = UseCustomTitleCheck.IsChecked == true
            ? (string.IsNullOrWhiteSpace(TitleBox.Text) ? null : TitleBox.Text.Trim())
            : null;

        instance.AfterLaunchOverride = AfterLaunchCombo.SelectedIndex <= 0
            ? null
            : AfterLaunchCombo.SelectedIndex - 1;

        instance.ProcessPriorityOverride = PriorityName(PriorityCombo.SelectedIndex);

        instance.Isolated = IsolationCheck.IsChecked == true;
        instance.IsolationModeOverride = (IsolationModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() switch
        {
            "UserData" => IsolationMode.UserData,
            "Full" => IsolationMode.Full,
            _ => null
        };
        instance.ShareMods = ShareModsCheck.IsChecked == true;
        instance.ShareSaves = ShareSavesCheck.IsChecked == true;
        instance.ShareConfig = ShareConfigCheck.IsChecked == true;
        instance.ShareResourcePacks = ShareResourcePacksCheck.IsChecked == true;
        instance.ShareShaderPacks = ShareShaderPacksCheck.IsChecked == true;

        instance.JvmArgumentOverride = string.IsNullOrWhiteSpace(JvmArgsBox.Text) ? null : JvmArgsBox.Text.Trim();
        instance.GameArgumentOverride = string.IsNullOrWhiteSpace(GameArgsBox.Text) ? null : GameArgsBox.Text.Trim();
        instance.EnvironmentVariablesOverride = string.IsNullOrWhiteSpace(EnvBox.Text) ? null : EnvBox.Text.Trim();
        instance.PreLaunchCommand = string.IsNullOrWhiteSpace(PreLaunchBox.Text) ? null : PreLaunchBox.Text.Trim();
        context.Settings.Launch.UseIsolatedNativesDirectory = IsolatedNativesCheck.IsChecked == true;

        instance.MonitorLog = InstanceLogMonitorCheck.IsChecked == true;

        context.Instances.Save();
        context.Save();
        WorkingDirText.Text = context.WorkingDirectoryFor(instance);
        SidebarInstanceName.Text = instance.Name;
    }

    private void UseCustomTitle_OnChanged()
    {
        TitleBox.IsEnabled = UseCustomTitleCheck.IsChecked == true;
        Setting_OnChanged(null, new RoutedEventArgs());
    }

    private static string PriorityName(int index) => index switch
    {
        0 => "Idle",
        1 => "BelowNormal",
        3 => "AboveNormal",
        4 => "High",
        _ => "Normal"
    };

    private static int PriorityIndex(string priority) => priority switch
    {
        "Idle" => 0,
        "BelowNormal" => 1,
        "AboveNormal" => 3,
        "High" => 4,
        _ => 2
    };

    private void Setting_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        Save();
    }

    private void UpdatePrivacyHint()
    {
        var context = Context;
        if (context is null) return;
        var enabled = context.Settings.Privacy.EnableLogMonitoring;
        PrivacyHint.Text = enabled
            ? Lang.T("String.Msg.InstanceSettings.MonitorOn")
            : Lang.T("String.Msg.InstanceSettings.MonitorOff");
        DebugLaunchButton.Classes.Set("primary", enabled);
        DebugLaunchButton.Classes.Set("base", !enabled);
    }

    // ── 分区切换 ────────────────────────────────────────────

    private void ShowSelectedPane()
    {
        var tag = (SectionList.SelectedItem as ListBoxItem)?.Tag as string ?? "overview";
        foreach (var pane in AllPanes()) pane.IsVisible = false;

        var target = tag switch
        {
            "game" => PaneGame,
            "quick" => PaneQuick,
            "mods" => PaneMods,
            "isolation" => PaneIsolation,
            "advanced" => PaneAdvanced,
            "diagnostics" => PaneDiagnostics,
            _ => PaneOverview
        };
        target.IsVisible = true;
        if (tag == "mods") LoadMods();
    }

    private void SelectSection(string tag)
    {
        foreach (var item in SectionList.Items.OfType<ListBoxItem>())
        {
            if ((item.Tag as string) == tag)
            {
                SectionList.SelectedItem = item;
                return;
            }
        }
    }

    private Border[] AllPanes() =>
        new[] { PaneOverview, PaneGame, PaneQuick, PaneMods, PaneIsolation, PaneAdvanced, PaneDiagnostics };

    // ── 模组管理 ────────────────────────────────────────────

    private void LoadMods()
    {
        var context = Context;
        if (context is null || _instance is null) return;
        var directory = context.ModsDirectoryFor(_instance);
        _mods.Clear();
        _mods.AddRange(ModManager.Scan(directory));
        ModList.ItemsSource = null;
        ModList.ItemsSource = _mods;
        ModSummaryText.Text = Lang.F("String.Msg.InstanceSettings.ModSummary",
            _mods.Count, _mods.Count(m => m.Enabled), _mods.Count(m => !m.Enabled));
    }

    private void RefreshMods_OnClick(object? sender, RoutedEventArgs e) => LoadMods();

    private void ToggleMod_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: ModInfo mod } box) return;
        ModManager.SetEnabled(mod, box.IsChecked == true);
        LoadMods();
    }

    private async void AddMods_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || _instance is null) return;
        var storage = Storage;
        if (storage is null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Lang.T("String.Msg.InstanceSettings.AddModsTitle"),
            AllowMultiple = true,
            FileTypeFilter = new[] { new FilePickerFileType("Mod") { Patterns = new[] { "*.jar", "*.zip" } } }
        });
        if (files.Count == 0) return;

        var directory = context.ModsDirectoryFor(_instance);
        FileHelper.EnsureDirectory(directory);
        foreach (var file in files)
        {
            var source = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(source)) continue;
            try { File.Copy(source, Path.Combine(directory, Path.GetFileName(source)), true); }
            catch (IOException ex) { Log.Warn("Instance", "Failed to copy mod: " + ex.Message); }
        }
        LoadMods();
    }

    private async void DeleteMod_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ModList.SelectedItem is not ModInfo mod) return;
        if (!await Notice.AskAsync(Lang.F("String.Msg.InstanceSettings.ConfirmDeleteMod", mod.DisplayName))) return;
        ModManager.Delete(mod);
        LoadMods();
    }

    private void DownloadMods_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is MainWindow window) window.OpenModDownloadFor(_instance);
    }

    // ── 目录 ────────────────────────────────────────────────

    private void OpenGameDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;
        var directory = _instance is null
            ? context.Paths.GameDirectory
            : context.WorkingDirectoryFor(_instance);
        OpenFolder(directory);
    }

    private void OpenInstanceDir_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        OpenFolder(Context?.Instances.InstanceDirectory(_instance));
    }

    private void OpenModsDir_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        OpenFolder(Context?.ModsDirectoryFor(_instance));
    }

    private void OpenSavesDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || _instance is null) return;
        var directory = Path.Combine(context.WorkingDirectoryFor(_instance), "saves");
        OpenFolder(Directory.Exists(directory) ? directory : context.WorkingDirectoryFor(_instance));
    }

    private void OpenLogDir_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        OpenFolder(Context?.Instances.InstanceLogDirectory(_instance));
    }

    private void OpenCrashDir_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        OpenFolder(Context?.Instances.InstanceCrashDirectory(_instance));
    }

    private void OpenLauncherLog_OnClick(object? sender, RoutedEventArgs e)
        => OpenFolder(Context?.Paths.LogDirectory);

    private static void OpenFolder(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return;
        try
        {
            FileHelper.EnsureDirectory(directory);
            ShellHelper.OpenDirectory(directory);
        }
        catch (Exception ex) { Log.Warn("Instance", "打开目录失败：" + ex.Message); }
    }

    private void GoDownload_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is MainWindow window) window.NavigateTo("download");
    }

    // ── 启动 ────────────────────────────────────────────────

    private async void LaunchDebug_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null)
        {
            Notice.Info(Lang.T("String.Msg.InstanceSettings.NoInstanceSelected"));
            return;
        }
        // 调试模式先开一个本次会话专用的日志窗口，再启动
        LauncherHost.Launcher?.OpenDebugWindow(_instance);
        await LaunchAsync(true);
    }

    private async void LaunchNormal_OnClick(object? sender, RoutedEventArgs e) => await LaunchAsync(false);

    private async Task LaunchAsync(bool debugMode)
    {
        if (_instance is null)
        {
            Notice.Info(Lang.T("String.Msg.InstanceSettings.NoInstanceSelected"));
            return;
        }
        Save();
        var launcher = LauncherHost.Launcher;
        if (launcher is null)
        {
            Notice.Error(LauncherHost.Error ?? Lang.T("String.Msg.Common.Failed"));
            return;
        }
        try
        {
            var result = await launcher.LaunchAsync(_instance, debugMode);
            if (!result.Success)
                Notice.Error(Lang.F("String.Msg.InstanceSettings.LaunchFailed", result.ErrorMessage));
        }
        catch (Exception ex)
        {
            Log.Error("Instance", "Launch failed", ex);
            Notice.Error(ex.Message);
        }
    }

    private void CopyCommand_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || _instance is null) return;
        try
        {
            var account = context.Accounts.Current(context.Settings.SelectedAccountId);
            var preview = context.Launcher.BuildPreview(_instance.VersionId, account, new LaunchOptions());
            _ = CopyTextAsync(preview);
            QuickLaunchStatus.Text = Lang.T("String.Msg.InstanceSettings.CommandCopied");
        }
        catch (Exception ex)
        {
            Log.Warn("Instance", "Copy command failed: " + ex.Message);
        }
    }

    private async Task CopyTextAsync(string text)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null) return;
            var transfer = new global::Avalonia.Input.DataTransfer();
            transfer.Add(global::Avalonia.Input.DataTransferItem.CreateText(text));
            await clipboard.SetDataAsync(transfer);
        }
        catch { }
    }

    private async void QuickLaunchNormal_OnClick(object? sender, RoutedEventArgs e)
    {
        QuickLaunchStatus.Text = Lang.T("String.Msg.InstanceSettings.Launching");
        await LaunchAsync(false);
        QuickLaunchStatus.Text = Lang.T("String.Msg.InstanceSettings.LaunchDone");
    }

    private async void QuickLaunchDebug_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null)
        {
            Notice.Info(Lang.T("String.Msg.InstanceSettings.NoInstanceSelected"));
            return;
        }
        LauncherHost.Launcher?.OpenDebugWindow(_instance);
        QuickLaunchStatus.Text = Lang.T("String.Msg.InstanceSettings.LaunchingDebug");
        await LaunchAsync(true);
        QuickLaunchStatus.Text = Lang.T("String.Msg.InstanceSettings.LaunchDone");
    }

    // ── 文件完整性 ──────────────────────────────────────────

    private async void CompleteFiles_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        var launcher = LauncherHost.Launcher;
        var context = Context;
        if (launcher is null || context is null) return;

        var button = sender as Button;
        if (button is not null) button.IsEnabled = false;
        try
        {
            VerifyStatusText.Text = Lang.T("String.Msg.InstanceSettings.Completing");
            var progress = new Progress<DownloadAggregate>(agg =>
                VerifyStatusText.Text = Lang.F("String.Msg.InstanceSettings.CompletingProgress",
                    agg.Completed, agg.Total));

            var result = await launcher.CompleteFilesAsync(
                _instance, progress, CancellationToken.None, context.WorkingDirectoryFor(_instance));
            if (!result.Success)
                VerifyStatusText.Text = result.Message ?? Lang.T("String.Msg.Common.Failed");
            else if (result.Count == 0)
                VerifyStatusText.Text = Lang.T("String.Msg.InstanceSettings.AllComplete");
            else
                VerifyStatusText.Text = Lang.F("String.Msg.InstanceSettings.CompleteDone", result.Count);
        }
        catch (Exception ex)
        {
            VerifyStatusText.Text = Lang.F("String.Msg.InstanceSettings.CompleteFailed", ex.Message);
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }

    private void CheckIntegrity_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        var missing = LauncherHost.Launcher?.FindMissing(_instance) ?? new List<string>();
        VerifyStatusText.Text = missing.Count == 0
            ? Lang.T("String.Msg.InstanceSettings.AllComplete")
            : Lang.F("String.Msg.InstanceSettings.MissingCount", missing.Count);
    }

    private async void ApplyIsolation_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || _instance is null) return;
        Save();
        context.Instances.ApplyIsolationLayout(_instance, context.Paths.GameDirectory);
        WorkingDirText.Text = context.WorkingDirectoryFor(_instance);
        Notice.Info(Lang.T("String.Msg.InstanceSettings.IsolationApplied"));
        await Task.CompletedTask;
    }

    private async void MigrateIsolation_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || _instance is null) return;
        var button = sender as Button;
        if (button is not null) button.IsEnabled = false;
        try
        {
            var mode = context.IsolationModeFor(_instance);
            var shared = context.Paths.GameDirectory;
            var moved = await Task.Run(() => context.Instances.MigrateIsolation(_instance, shared, mode));
            context.Instances.Save();
            Notice.Info(Lang.F("String.Msg.Settings.MigrateDone", moved));
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }

    private void ViewCommand_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || _instance is null) return;
        try
        {
            var account = context.Accounts.Current(context.Settings.SelectedAccountId);
            var options = LauncherHost.Launcher?.BuildOptions(_instance, account) ?? new LaunchOptions();
            var preview = context.Launcher.BuildPreview(_instance.VersionId, account, options);
            TextDocumentWindow.Show(Lang.T("String.Play.ViewCommand"),
                string.IsNullOrWhiteSpace(preview) ? Lang.T("String.Msg.InstanceSettings.NoPreview") : preview, this);
        }
        catch (Exception ex)
        {
            Log.Warn("Instance", "Show command failed: " + ex.Message);
        }
    }

    private async void PickJava_OnClick(object? sender, RoutedEventArgs e)
    {
        var storage = Storage;
        if (storage is null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Lang.T("String.Msg.Common.PickJava"),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Java") { Patterns = new[] { "java", "java.exe", "javaw.exe" } }
            }
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;
        JavaBox.Text = path;
        OverrideJavaCheck.IsChecked = true;
        Setting_OnChanged(null, new RoutedEventArgs());
    }

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;
}
