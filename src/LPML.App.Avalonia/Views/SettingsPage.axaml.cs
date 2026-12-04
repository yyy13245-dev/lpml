using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Config;
using LPML.Core.Instances;
using LPML.Core.Java;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 设置页。分组、顺序、字段与提示文案都按 WPF 版对齐；保存方式也一样：
/// 改一项就写回 launcher.json（没有「保存后才生效」的割裂感），底部按钮只是补救。
/// 字段用代码构建而不是几百行 XAML，是为了避免两套布局文件各自漂移。
/// </summary>
public partial class SettingsPage : UserControl, IAvaloniaParameterizedPage
{
    /// <summary>下拉项：显示本地化文案，值仍是原来的枚举 / 字符串。</summary>
    private sealed record Choice(string Text, object? Value)
    {
        public override string ToString() => Text;
    }

    private enum FieldKind { Bool, Text, Number, Enum }

    private sealed class FieldBinding
    {
        public required object Target { get; init; }
        public required PropertyInfo Property { get; init; }
        public required Control Control { get; init; }
        public required FieldKind Kind { get; init; }
    }

    private readonly List<FieldBinding> _bindings = new();
    private readonly Dictionary<string, Expander> _groups = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action> _refreshers = new();
    private bool _building;
    private ListBox? _importedDirList;
    private ComboBox? _accountStorageCombo;
    private TextBox? _accountCustomDirBox;
    private TextBlock? _accountStorageText;
    private TextBlock? _tempStatusText;
    private TextBlock? _rootDirText;
    private ListBox? _javaList;
    private TextBlock? _javaSelectionLabel;
    private TextBox? _javaNicknameBox;
    private ComboBox? _javaModeCombo;
    private ComboBox? _javaComponentCombo;
    private TextBlock? _javaRuntimeStatus;

    private static LauncherContext? Context => LauncherHost.Context;

    public SettingsPage()
    {
        InitializeComponent();
        Build();
    }

    // ── 文案工具 ────────────────────────────────────────────

    /// <summary>取词条；缺失返回 null，交给调用方兜底（避免界面上出现 String.Xxx）。</summary>
    private static string? L(string key)
    {
        var text = Lang.T(key);
        return text == key ? null : text;
    }

    private static string Label(string key, string? fallback)
        => L(key) ?? Humanize(fallback ?? key);

    private static string Humanize(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1])) sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }

    // ── 构建 ────────────────────────────────────────────────

    private void Build()
    {
        var settings = Context?.Settings;
        if (settings is null)
        {
            SettingsHint.Text = LauncherHost.Error ?? "配置不可用";
            return;
        }

        _building = true;
        try
        {
            AddGroup("mirror", "String.Settings.GroupMirror", BuildMirror);
            AddGroup("download", "String.Settings.GroupDownload", BuildDownload);
            AddGroup("temp", "String.Settings.GroupTemp", BuildTemp);
            AddGroup("paths", "String.Settings.GroupPaths", BuildPaths);
            AddGroup("account", "String.Settings.GroupAccount", BuildAccount);
            AddGroup("java", "String.Settings.GroupJava", BuildJava);
            AddGroup("launch", "String.Settings.GroupLaunch", BuildLaunch);
            AddGroup("appearance", "String.Settings.GroupAppearance", BuildAppearance);
            AddGroup("privacy", "String.Settings.GroupPrivacy", BuildPrivacy);
            AddGroup("update", "String.Settings.GroupUpdate", BuildUpdate);
            AddGroup("advanced", "String.Settings.GroupAdvanced", BuildAdvanced);
        }
        finally
        {
            _building = false;
        }

        RefreshDynamicTexts();
    }

    private void AddGroup(string tag, string titleKey, Action<StackPanel> build)
    {
        var rows = new StackPanel { Spacing = 0 };
        build(rows);
        var expander = new Expander
        {
            Header = Lang.T(titleKey),
            Content = rows,
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _groups[tag] = expander;
        Groups.Children.Add(expander);
    }

    // ── 镜像 ────────────────────────────────────────────────

    private void BuildMirror(StackPanel rows)
    {
        var mirror = Context!.Settings.Mirror;

        EnumRow(rows, mirror, nameof(mirror.Default), "String.Settings.GlobalDefault",
            new Choice[]
            {
                new(Label("String.Settings.MirrorOfficial", "Official"), MirrorKind.Official),
                new("BMCLAPI", MirrorKind.BMCLAPI),
                new(Label("String.Mirror.FastMCMirror", "FastMC"), MirrorKind.FastMCMirror)
            }, 0);

        Hint(rows, "String.Settings.PerCategoryHint", 14);

        var overrides = new ListBox { MaxHeight = 120 };
        foreach (var category in Enum.GetValues<ResourceCategory>())
        {
            overrides.Items.Add(new TextBlock
            {
                Text = $"{category} · {(mirror.Overrides.TryGetValue(category, out var kind) ? kind : mirror.Default)}"
            });
        }
        rows.Children.Add(overrides);

        Switch(rows, mirror, nameof(mirror.AutoSelectFastest), "String.Settings.AutoFastest", 10);

        Hint(rows, "String.Settings.CustomBaseHint", 14);
        DictionaryRow(rows, mirror.CustomBaseUrls, MirrorKind.BMCLAPI, "BMCLAPI");
        DictionaryRow(rows, mirror.CustomBaseUrls, MirrorKind.FastMCMirror,
            Label("String.Mirror.FastMCMirror", "FastMC"), 8);

        Hint(rows, "String.Settings.FastMCMirrorHint", 8);
        Hint(rows, "String.Settings.BmclapiCredit", 10);
    }

    /// <summary>自定义镜像基址：字典里的一格，清空就删键（回到内置地址）。</summary>
    private void DictionaryRow(StackPanel rows, Dictionary<MirrorKind, string> map, MirrorKind key,
        string label, double topMargin = 0)
    {
        var box = new TextBox
        {
            Text = map.TryGetValue(key, out var value) ? value : "",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        box.LostFocus += (_, _) =>
        {
            var text = (box.Text ?? "").Trim();
            if (text.Length == 0) map.Remove(key);
            else map[key] = text;
            SaveNow();
        };

        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, topMargin, 0, 0) };
        stack.Children.Add(new TextBlock { Text = label, Classes = { "caption" } });
        stack.Children.Add(box);
        rows.Children.Add(stack);
    }

    // ── 下载 ────────────────────────────────────────────────

    private void BuildDownload(StackPanel rows)
    {
        var download = Context!.Settings.Download;

        Pair(rows, download, nameof(download.MaxConcurrentTasks), "String.Settings.MaxConcurrent",
            nameof(download.MaxChunksPerFile), "String.Settings.MaxChunks", 0);
        Pair(rows, download, nameof(download.ChunkThresholdMb), "String.Settings.ChunkThreshold",
            nameof(download.RetryCount), "String.Settings.RetryCount", 12);

        Switch(rows, download, nameof(download.EnableAutoRetryRound), "String.Settings.AutoRetryBatch", 14);
        Hint(rows, "String.Settings.AutoRetryBatchHint", 4);
        Pair(rows, download, nameof(download.AutoRetryRounds), "String.Settings.AutoRetryRounds",
            nameof(download.AutoRetryDelaySeconds), "String.Settings.AutoRetryDelay", 10);

        Switch(rows, download, nameof(download.EnableRampUp), "String.Settings.RampUp", 12);
        Hint(rows, "String.Settings.RampUpHint", 4);
        Pair(rows, download, nameof(download.RampUpStartCount), "String.Settings.RampUpStart",
            nameof(download.RampUpIntervalMs), "String.Settings.RampUpInterval", 10);

        Switch(rows, download, nameof(download.EnableSizeAwareConcurrency), "String.Settings.SizeAware", 14);
        Hint(rows, "String.Settings.SizeAwareHint", 4);
        Pair(rows, download, nameof(download.SmallFileConcurrency), "String.Settings.SmallFileConcurrency",
            nameof(download.LargeFileConcurrency), "String.Settings.LargeFileConcurrency", 10);
        Field(rows, download, nameof(download.LargeFileThresholdMb), "String.Settings.LargeFileThreshold", 10);

        // 旧配置可能还是保守值，一键套用推荐参数
        ActionButton(rows, Lang.T("String.Settings.ApplyFast"), ApplyFastDownload, 14);
        Hint(rows, "String.Settings.ApplyFastHint", 8);

        Pair(rows, download, nameof(download.SpeedLimitKb), "String.Settings.SpeedLimit",
            nameof(download.TimeoutSeconds), "String.Settings.Timeout", 12);

        Switch(rows, download, nameof(download.VerifySha1), "String.Settings.VerifySha1", 14);
        Switch(rows, download, nameof(download.SkipExistingFiles), "String.Settings.SkipExisting", 10);
        Switch(rows, download, nameof(download.FallbackWhenRangeUnsupported), "String.Settings.RangeFallback", 10);
        Switch(rows, download, nameof(download.UseProxy), "String.Settings.UseProxy", 14);
        Field(rows, download, nameof(download.ProxyAddress), "String.Settings.ProxyAddress", 8);
        Switch(rows, download, nameof(download.IgnoreCertificateErrors), "String.Settings.IgnoreCertErrors", 12);
        Hint(rows, "String.Settings.IgnoreCertErrorsHint", 4);
    }

    /// <summary>一键应用「装得更快」的下载参数，数值与 WPF 版一致。</summary>
    private void ApplyFastDownload()
    {
        var d = Context!.Settings.Download;
        d.MaxConcurrentTasks = 32;
        d.MaxChunksPerFile = 8;
        d.ChunkThresholdMb = 2;
        d.SpeedLimitKb = 0;
        // 并发开高但平滑放行，兼顾速度和不被限流
        d.EnableRampUp = true;
        d.RampUpStartCount = 4;
        d.RampUpIntervalMs = 60;
        // 小文件多开、大文件收窄
        d.EnableSizeAwareConcurrency = true;
        d.SmallFileConcurrency = 48;
        d.LargeFileConcurrency = 8;
        d.LargeFileThresholdMb = 5;
        Context.Save();
        ReloadAllFields();
        Notice.Info(Lang.T("String.Msg.Settings.FastApplied"));
    }

    // ── 临时文件 ────────────────────────────────────────────

    private void BuildTemp(StackPanel rows)
    {
        var temp = Context!.Settings.Temp;

        EnumRow(rows, temp, nameof(temp.Mode), "String.Settings.TempMode",
            new Choice[]
            {
                new(Label("String.Settings.TempNever", "Never"), TempWriteMode.Never),
                new(Label("String.Settings.TempSmallOnly", "Small files only"), TempWriteMode.SmallFilesOnly),
                new(Label("String.Settings.TempAlways", "Always"), TempWriteMode.Always)
            }, 0);

        Pair(rows, temp, nameof(temp.MaxTempSizeMb), "String.Settings.TempTotalLimit",
            nameof(temp.SingleFileTempLimitMb), "String.Settings.TempFileLimit", 14);
        Switch(rows, temp, nameof(temp.ClearOnExit), "String.Settings.ClearTempOnExit", 14);
        Switch(rows, temp, nameof(temp.ClearLocalTempOnExit), "String.Settings.ClearLocalTempOnExit", 10);

        var clear = MakeButton(Lang.T("String.Settings.ClearCacheNow"), ClearCache);
        clear.VerticalAlignment = VerticalAlignment.Bottom;
        clear.Margin = new Thickness(12, 0, 0, 0);

        var limitRow = Field(rows, temp, nameof(temp.MaxCacheSizeMb), "String.Settings.CacheLimit", 14);
        limitRow.ColumnDefinitions = new ColumnDefinitions("*,Auto");
        Grid.SetColumn(clear, 1);
        limitRow.Children.Add(clear);

        _tempStatusText = new TextBlock
        {
            Classes = { "caption" },
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        };
        rows.Children.Add(_tempStatusText);
        _refreshers.Add(UpdateTempStatus);
    }

    private void UpdateTempStatus()
    {
        if (_tempStatusText is null) return;
        var path = Context?.Paths.TempDirectory ?? "";
        _tempStatusText.Text = path.Length == 0 ? "" : Lang.F("String.Msg.Settings.TempStatus", path);
    }

    private void ClearCache()
    {
        var context = Context;
        if (context is null) return;
        try
        {
            FileHelper.DeleteDirectory(context.Paths.TempDirectory);
            FileHelper.DeleteDirectory(context.Temp.SystemTempRoot);
            UpdateTempStatus();
            Notice.Info(Lang.T("String.Msg.Settings.Cleaned"));
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", "清理缓存失败：" + ex.Message);
            Notice.Error(Lang.T("String.Msg.Settings.CleanFailedTitle"), ex.Message);
        }
    }

    // ── 路径 ────────────────────────────────────────────────

    private void BuildPaths(StackPanel rows)
    {
        var paths = Context!.Settings.Paths;

        Hint(rows, "String.Settings.GameDirHint", 0);
        PathRow(rows, paths, nameof(paths.GameDirectory), Lang.T("String.Settings.BrowseGame"),
            () => Context?.Paths.GameDirectory ?? "", 0, "String.Settings.GameDirectory");

        Hint(rows, "String.Settings.CacheDirHint", 12);
        PathRow(rows, paths, nameof(paths.CacheDirectory), Lang.T("String.Settings.BrowseCache"),
            () => Context?.Paths.CacheDirectory ?? "", 0, "String.Settings.CacheDirectory");

        Switch(rows, paths, nameof(paths.InstanceIsolation), "String.Settings.InstanceIsolation", 14);

        EnumRow(rows, paths, nameof(paths.IsolationMode), "String.Settings.IsolationMode",
            new Choice[]
            {
                new(Label("String.Settings.IsolationUserData", "User data only"), IsolationMode.UserData),
                new(Label("String.Settings.IsolationFull", "Full isolation"), IsolationMode.Full)
            }, 14);
        Hint(rows, "String.Settings.IsolationModeHint", 4);
        ActionButton(rows, Lang.T("String.Settings.MigrateIsolation"), MigrateIsolation, 10);
        Hint(rows, "String.Settings.MigrateIsolationHint", 4);

        Switch(rows, paths, nameof(paths.WriteOfficialProfiles), "String.Settings.WriteOfficialProfiles", 10);

        _rootDirText = new TextBlock
        {
            Classes = { "caption" },
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        };
        rows.Children.Add(_rootDirText);
        _refreshers.Add(() =>
        {
            if (_rootDirText is not null) _rootDirText.Text = Context?.Paths.RootDirectory ?? "";
        });
    }

    /// <summary>在所有实例之间按当前模式迁移隔离数据。</summary>
    private async void MigrateIsolation()
    {
        var context = Context;
        if (context is null) return;
        try
        {
            var total = 0;
            foreach (var instance in context.Instances.Instances)
            {
                var mode = context.IsolationModeFor(instance);
                var shared = context.Paths.GameDirectory;
                total += await Task.Run(() => context.Instances.MigrateIsolation(instance, shared, mode));
            }
            Notice.Info(Lang.F("String.Msg.Settings.MigrateDone", total));
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", "迁移隔离数据失败：" + ex.Message);
            Notice.Error(Lang.T("String.Msg.Common.Failed"), ex.Message);
        }
    }

    // ── 账户 ────────────────────────────────────────────────

    private void BuildAccount(StackPanel rows)
    {
        var account = Context!.Settings.Account;

        Hint(rows, "String.Settings.AccountDefaultHint", 0);
        _accountStorageCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 420,
            ItemsSource = new Choice[]
            {
                new(Label("String.Settings.AccountPortable", "Portable"), AccountStorageLocation.Portable),
                new(Label("String.Settings.AccountUserProfile", "User profile"), AccountStorageLocation.UserProfile),
                new(Label("String.Settings.AccountCustom", "Custom directory"), AccountStorageLocation.Custom)
            },
            SelectedIndex = (int)account.StorageLocation
        };
        _accountStorageCombo.SelectionChanged += (_, _) =>
        {
            if (_building || _accountStorageCombo?.SelectedItem is not Choice choice) return;
            account.StorageLocation = (AccountStorageLocation)choice.Value!;
            SaveNow();
            UpdateAccountStorageText();
        };
        rows.Children.Add(_accountStorageCombo);

        Hint(rows, "String.Settings.AccountCustomHint", 14);
        _accountCustomDirBox = new TextBox
        {
            Text = account.StorageCustomDirectory,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _accountCustomDirBox.LostFocus += (_, _) => CommitAccountCustomDir();

        var browse = MakeButton(Lang.T("String.Settings.BrowseAccount"), async () =>
        {
            var picked = await PickFolderAsync(Lang.T("String.Msg.Settings.PickAccountDir"),
                () => Context?.Paths.AccountDirectory ?? "");
            if (picked is null || _accountCustomDirBox is null) return;
            _accountCustomDirBox.Text = picked;
            CommitAccountCustomDir();
        });
        browse.Margin = new Thickness(10, 0, 0, 0);

        var customRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        customRow.Children.Add(_accountCustomDirBox);
        Grid.SetColumn(browse, 1);
        customRow.Children.Add(browse);
        rows.Children.Add(customRow);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 12, 0, 0)
        };
        buttons.Children.Add(MakeButton(Lang.T("String.Settings.ImportDir"), ImportAccountDir));
        buttons.Children.Add(MakeButton(Lang.T("String.Settings.UnimportDir"), UnimportAccountDir));
        rows.Children.Add(buttons);

        Hint(rows, "String.Settings.ImportedDirs", 14);
        _importedDirList = new ListBox { MaxHeight = 110 };
        _importedDirList.SelectionChanged += (_, _) =>
        {
            if (_importedDirList?.SelectedItem is string dir && _accountCustomDirBox is not null)
                _accountCustomDirBox.Text = dir;
        };
        rows.Children.Add(_importedDirList);
        _refreshers.Add(RefreshImportedDirs);

        Switch(rows, account, nameof(account.AutoOpenBrowser), "String.Settings.AutoOpenBrowser", 14);

        var buttons2 = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 14, 0, 0)
        };
        buttons2.Children.Add(MakeButton(Lang.T("String.Settings.OpenPortableAccount"), OpenAccountDir));
        buttons2.Children.Add(MakeButton(Lang.T("String.Settings.MoveAllAccounts"), MoveAllAccounts));
        rows.Children.Add(buttons2);

        _accountStorageText = new TextBlock
        {
            Classes = { "caption" },
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        };
        rows.Children.Add(_accountStorageText);
        _refreshers.Add(UpdateAccountStorageText);

        Field(rows, account, nameof(account.MicrosoftClientId), "String.Settings.MicrosoftClientId", 14);
        Field(rows, account, nameof(account.LittleSkinServer), "String.Settings.LittleSkinServer", 10);
        Switch(rows, account, nameof(account.AutoRefresh), "String.Settings.AutoRefreshAccount", 12);
        PathRow(rows, account, nameof(account.AuthlibInjectorPath), Lang.T("String.Settings.BrowseJava"),
            () => Context?.Settings.Java.AuthlibInjectorPath ?? "", 12, "String.Settings.AuthlibInjectorPath");
    }

    private void CommitAccountCustomDir()
    {
        if (_accountCustomDirBox is null) return;
        Context!.Settings.Account.StorageCustomDirectory = (_accountCustomDirBox.Text ?? "").Trim();
        SaveNow();
        UpdateAccountStorageText();
    }

    private void UpdateAccountStorageText()
    {
        if (_accountStorageText is null) return;
        var context = Context;
        if (context is null) return;
        var location = context.Settings.Account.StorageLocation;
        var custom = (context.Settings.Account.StorageCustomDirectory ?? "").Trim();
        var resolved = location switch
        {
            AccountStorageLocation.UserProfile => context.Accounts.UserProfileDirectory,
            AccountStorageLocation.Custom when custom.Length > 0 => context.Paths.Expand(custom),
            _ => context.Accounts.PortableDirectory
        };
        _accountStorageText.Text =
            Lang.F("String.Msg.Settings.NewAccountTarget", resolved)
            + Lang.F("String.Msg.Settings.PortableLine", context.Accounts.PortableDirectory)
            + Lang.F("String.Msg.Settings.UserProfileDir", context.Accounts.UserProfileDirectory);
    }

    private void RefreshImportedDirs()
    {
        if (_importedDirList is null) return;
        _importedDirList.ItemsSource = null;
        _importedDirList.ItemsSource = Context?.Accounts.ImportedDirectories;
    }

    private void ImportAccountDir()
    {
        var context = Context;
        if (context is null) return;
        var directory = (_accountCustomDirBox?.Text ?? "").Trim();
        if (directory.Length == 0)
        {
            Notice.Info(Lang.T("String.Msg.Settings.NeedImportPath"));
            return;
        }
        var count = context.Accounts.ImportCustomDirectory(directory);
        SaveNow();
        RefreshImportedDirs();
        Notice.Info(Lang.F("String.Msg.Settings.Imported", directory, count));
    }

    private void UnimportAccountDir()
    {
        if (_importedDirList?.SelectedItem is not string directory) return;
        Context!.Accounts.RemoveImportedDirectory(directory);
        SaveNow();
        RefreshImportedDirs();
        UpdateAccountStorageText();
    }

    private void OpenAccountDir()
    {
        try
        {
            var dir = Context!.Paths.AccountDirectory;
            FileHelper.EnsureDirectory(dir);
            ShellHelper.OpenDirectory(dir);
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", Lang.T("String.Msg.Common.OpenDirFailed") + ex.Message);
        }
    }

    private async void MoveAllAccounts()
    {
        var context = Context;
        if (context is null) return;
        var location = context.Settings.Account.StorageLocation;
        var custom = (context.Settings.Account.StorageCustomDirectory ?? "").Trim();
        if (location == AccountStorageLocation.Custom && custom.Length == 0)
        {
            Notice.Info(Lang.T("String.Msg.Settings.NeedCustomDir"));
            return;
        }
        if (context.Accounts.Accounts.Count == 0) return;

        var label = _accountStorageCombo?.SelectedItem?.ToString() ?? location.ToString();
        if (!await Notice.AskAsync(Lang.F("String.Msg.Settings.ConfirmMoveAll",
                context.Accounts.Accounts.Count, label))) return;

        var count = context.Accounts.MoveAll(location, custom);
        SaveNow();
        RefreshImportedDirs();
        UpdateAccountStorageText();
        Notice.Info(Lang.F("String.Msg.Settings.MovedAll", count));
    }

    // ── Java 列表 ───────────────────────────────────────────

    /// <summary>已检测到的 Java：列表 + 添加 / 扫描 / 同步 / 校验 / 移除 + 别名与固定。</summary>
    private void BuildJavaList(StackPanel rows)
    {
        var title = L("String.Java.ListTitle");
        if (title is not null)
            rows.Children.Add(new TextBlock
            {
                Text = title,
                FontWeight = FontWeight.SemiBold,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 4)
            });
        Hint(rows, "String.Java.ListHint", 0);

        _javaList = new ListBox { MaxHeight = 230, Margin = new Thickness(0, 8, 0, 0) };
        _javaList.ItemTemplate = new FuncDataTemplate<JavaInfo>((info, _) => JavaRow(info), true);
        _javaList.SelectionChanged += (_, _) => UpdateJavaSelection();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 10, 0, 0)
        };
        buttons.Children.Add(MakeButton(Lang.T("String.Java.Add"), AddJava));
        buttons.Children.Add(MakeButton(Lang.T("String.Java.ScanSystem"), ScanJava));
        buttons.Children.Add(MakeButton(Lang.T("String.Java.SyncPath"), SyncJava));
        buttons.Children.Add(MakeButton(Lang.T("String.Java.Validate"), ValidateJava));
        buttons.Children.Add(MakeButton(Lang.T("String.Java.Remove"), RemoveJava));

        var card = new Border
        {
            Classes = { "card" },
            Padding = new Thickness(10),
            Margin = new Thickness(0, 10, 0, 0),
            Child = new StackPanel { Children = { _javaList, buttons } }
        };
        rows.Children.Add(card);

        _javaSelectionLabel = new TextBlock
        {
            Text = Lang.T("String.Java.NoneSelected"),
            Classes = { "caption" },
            Margin = new Thickness(0, 10, 0, 6)
        };
        rows.Children.Add(_javaSelectionLabel);

        _javaNicknameBox = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        _javaNicknameBox.LostFocus += (_, _) =>
        {
            if (_javaList?.SelectedItem is not JavaInfo java) return;
            Context?.Javas.SetNickname(java, _javaNicknameBox.Text);
            RefreshJavaList();
        };
        var pin = MakeButton(Lang.T("String.Java.Pin"), PinJava);
        pin.Margin = new Thickness(10, 0, 0, 0);

        var nickRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        nickRow.Children.Add(_javaNicknameBox);
        Grid.SetColumn(pin, 1);
        nickRow.Children.Add(pin);
        rows.Children.Add(nickRow);

        _refreshers.Add(RefreshJavaList);
    }

    private static Control JavaRow(JavaInfo info)
    {
        var icon = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.Parse("#20202020")),
            Margin = new Thickness(0, 0, 10, 0),
            Child = new TextBlock
            {
                Text = "☕",
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var head = new TextBlock { FontWeight = FontWeight.SemiBold, FontSize = 12.5 };
        head.Inlines?.Add(new global::Avalonia.Controls.Documents.Run(info.TypeText));
        head.Inlines?.Add(new global::Avalonia.Controls.Documents.Run(" " + info.ListName));
        head.Inlines?.Add(new global::Avalonia.Controls.Documents.Run("  " + info.SourceText));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(head);
        text.Children.Add(new TextBlock
        {
            Text = info.Detail,
            FontSize = 10.5,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var status = new TextBlock
        {
            Text = info.StatusText,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };

        var grid = new Grid
        {
            Margin = new Thickness(0, 3),
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
        };
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(status, 2);
        grid.Children.Add(status);
        return grid;
    }

    private void RefreshJavaList()
    {
        if (_javaList is null) return;
        var selectedId = (_javaList.SelectedItem as JavaInfo)?.Id;
        _javaList.ItemsSource = null;
        _javaList.ItemsSource = Context?.Javas.Javas;
        if (selectedId is not null)
            _javaList.SelectedItem = Context?.Javas.Javas.FirstOrDefault(j => j.Id == selectedId);
        UpdateJavaSelection();
    }

    private void UpdateJavaSelection()
    {
        if (_javaSelectionLabel is null) return;
        if (_javaList?.SelectedItem is not JavaInfo java)
        {
            _javaSelectionLabel.Text = Lang.T("String.Java.NoneSelected");
            if (_javaNicknameBox is not null) _javaNicknameBox.Text = "";
            return;
        }
        _javaSelectionLabel.Text = java.Detail;
        if (_javaNicknameBox is not null) _javaNicknameBox.Text = java.Nickname ?? "";
    }

    private async void AddJava()
    {
        var context = Context;
        if (context is null) return;
        var path = await PickFileAsync(OperatingSystem.IsWindows() ? new[] { "*.exe" } : new[] { "java" });
        if (path is null) return;
        var added = context.Javas.Add(path);
        RefreshJavaList();
        if (added.Count > 0)
        {
            if (_javaList is not null) _javaList.SelectedItem = added[0];
            Notice.Info(Lang.F("String.Java.AddedCount", added.Count));
        }
        else Notice.Warn(Lang.T("String.Java.AddFailed"));
    }

    private async void ScanJava()
    {
        var context = Context;
        if (context is null) return;
        try
        {
            var found = await Task.Run(() => context.Javas.ScanSystem());
            RefreshJavaList();
            Notice.Info(found.Count > 0
                ? Lang.F("String.Java.ScannedCount", found.Count)
                : Lang.T("String.Java.NoNewJava"));
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", "扫描 Java 失败：" + ex.Message);
            Notice.Error(Lang.T("String.Msg.Common.Failed"), ex.Message);
        }
    }

    private void SyncJava()
    {
        var context = Context;
        if (context is null) return;
        var found = context.Javas.SyncFromEnvironment();
        RefreshJavaList();
        Notice.Info(found.Count > 0
            ? Lang.F("String.Java.SyncedCount", found.Count)
            : Lang.T("String.Java.NoNewJava"));
    }

    private void ValidateJava()
    {
        var context = Context;
        if (context is null) return;
        var broken = context.Javas.Validate();
        RefreshJavaList();
        Notice.Info(broken > 0
            ? Lang.F("String.Java.InvalidCount", broken)
            : Lang.T("String.Java.AllValid"));
    }

    private async void RemoveJava()
    {
        if (_javaList?.SelectedItem is not JavaInfo java) return;
        if (!await Notice.AskAsync(Lang.F("String.Java.ConfirmRemove", java.Name))) return;
        Context?.Javas.Remove(java);
        RefreshJavaList();
    }

    private void PinJava()
    {
        var context = Context;
        if (context is null || _javaList?.SelectedItem is not JavaInfo java) return;
        context.Settings.Java.PreferredJavaId = java.Id;
        context.Settings.Java.SelectionMode = JavaSelectionMode.Manual;
        context.Save();
        if (_javaModeCombo is not null) _javaModeCombo.SelectedIndex = (int)JavaSelectionMode.Manual;
        Notice.Info(Lang.F("String.Java.Pinned", java.Name));
    }

    private void BuildJava(StackPanel rows)
    {
        var java = Context!.Settings.Java;

        // Java 列表管理：与 WPF 同一套动作（添加 / 扫描 / 同步 PATH / 校验 / 移除 / 固定）
        BuildJavaList(rows);

        Hint(rows, "String.Settings.JavaPathHint", 14);
        PathRow(rows, java, nameof(java.JavaPath), Lang.T("String.Settings.BrowseJava"),
            () => Context?.Javas.Javas.FirstOrDefault()?.Path ?? "", 0, "String.Settings.JavaPath",
            OperatingSystem.IsWindows() ? new[] { "*.exe" } : new[] { "java" });

        Switch(rows, java, nameof(java.AutoDetectJava), "String.Settings.AutoDetectJava", 12);
        Switch(rows, java, nameof(java.AutoDownloadJavaRuntime), "String.Settings.AutoRuntime", 10);

        _javaModeCombo = EnumRow(rows, java, nameof(java.SelectionMode), "String.Java.Mode",
            new Choice[]
            {
                new(Label("String.Java.ModeAuto", "Auto"), JavaSelectionMode.Auto),
                new(Label("String.Java.ModeManual", "Manual"), JavaSelectionMode.Manual)
            }, 14);

        EnumRow(rows, java, nameof(java.RuntimePreference), "String.Java.Preference",
            new Choice[]
            {
                new(Label("String.Java.PreferJdk", "Prefer JDK"), JavaRuntimePreference.PreferJdk),
                new(Label("String.Java.PreferJre", "Prefer JRE"), JavaRuntimePreference.PreferJre)
            }, 16);
        Hint(rows, "String.Java.PreferenceHint", 6);

        EnumRow(rows, java, nameof(java.OnFailure), "String.Java.OnFailure",
            new Choice[]
            {
                new(Label("String.Java.FailureRetry", "Retry with another"), JavaFailureAction.RetryWithAnother),
                new(Label("String.Java.FailureThrow", "Fail fast"), JavaFailureAction.Throw)
            }, 16);
        Hint(rows, "String.Java.FailureHint", 6);
        Field(rows, java, nameof(java.MaxJavaRetries), "String.Java.MaxRetries", 10);

        Divider(rows);

        Switch(rows, java, nameof(java.AutoMemory), "String.Settings.AutoMemory", 0);
        Pair(rows, java, nameof(java.MinMemoryMb), "String.Settings.MinMemory",
            nameof(java.MaxMemoryMb), "String.Settings.MaxMemory2", 12);
        RatioRow(rows, java, nameof(java.AutoMemoryRatio), "String.Settings.MemoryRatio", 12);

        Field(rows, java, nameof(java.JvmArguments), "String.Settings.JvmArgs", 12, multiline: true);
        Field(rows, java, nameof(java.EnvironmentVariables), "String.Settings.EnvVars", 12, multiline: true);

        EnumRow(rows, java, nameof(java.ProcessPriority), "String.Settings.ProcessPriority",
            new[]
            {
                new Choice("Idle", "Idle"), new Choice("BelowNormal", "BelowNormal"),
                new Choice("Normal", "Normal"), new Choice("AboveNormal", "AboveNormal"),
                new Choice("High", "High")
            }, 12);

        Divider(rows);
        BuildJavaRuntime(rows);
    }

    /// <summary>Java 运行时下载：组件 + 架构确认 + 进度提示，与 WPF 设置页同一套流程。</summary>
    private void BuildJavaRuntime(StackPanel rows)
    {
        var hint = L("String.Download.JavaHint");
        if (!string.IsNullOrEmpty(hint))
            rows.Children.Add(new TextBlock
            {
                Text = hint,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 0)
            });

        _javaComponentCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 10, 0, 0)
        };
        _javaComponentCombo.Items.Add(new ComboBoxItem { Content = "java-runtime-gamma (Java 21)", IsSelected = true });
        _javaComponentCombo.Items.Add(new ComboBoxItem { Content = "java-runtime-alpha (Java 17)" });
        _javaComponentCombo.Items.Add(new ComboBoxItem { Content = "jre-legacy (Java 8)" });

        var button = new Button
        {
            Content = L("String.Download.DownloadRuntime"),
            Padding = new Thickness(22, 8, 22, 8),
            Margin = new Thickness(12, 10, 0, 0)
        };
        button.Classes.Add("primary");
        button.Click += (_, _) => DownloadJavaRuntime();

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_javaComponentCombo, 0);
        Grid.SetColumn(button, 1);
        grid.Children.Add(_javaComponentCombo);
        grid.Children.Add(button);
        rows.Children.Add(grid);

        _javaRuntimeStatus = new TextBlock
        {
            Classes = { "caption" },
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };
        rows.Children.Add(_javaRuntimeStatus);
    }

    private async void DownloadJavaRuntime()
    {
        var context = Context;
        if (context is null || _javaComponentCombo?.SelectedItem is not ComboBoxItem item) return;
        var component = (item.Content?.ToString() ?? "java-runtime-gamma").Split(' ')[0];
        if (_javaRuntimeStatus is not null)
            _javaRuntimeStatus.Text = Lang.T("String.Msg.Download.FetchingRuntime");

        try
        {
            // 跨芯片架构不能假设本机架构，必须让用户确认
            var options = await context.Java.RuntimeArchOptionsAsync();
            if (options.Count == 0)
            {
                Notice.Info(Lang.T("String.Cli.NoArchAvailable"));
                return;
            }

            var arch = options.Count == 1
                ? options[0]
                : await JavaArchWindow.AskAsync(TopLevel.GetTopLevel(this) as Window, options);
            if (arch is null)
            {
                if (_javaRuntimeStatus is not null)
                    _javaRuntimeStatus.Text = Lang.T("String.Java.Arch.Cancelled");
                return;
            }

            var items = await context.Java.BuildRuntimeDownloadItemsAsync(component, arch.Arch);
            if (items.Count == 0)
            {
                if (_javaRuntimeStatus is not null)
                    _javaRuntimeStatus.Text = Lang.T("String.Msg.Download.Failed")
                                             + Lang.T("String.Cli.NoArchAvailable");
                return;
            }

            if (_javaRuntimeStatus is not null)
                _javaRuntimeStatus.Text = Lang.F("String.Msg.Download.Downloading", component);
            var runtimeTask = context.Downloads.BeginTask(component, "game");
            context.Downloads.Enqueue(items, runtimeTask);
            await context.Downloads.RunAsync();
            context.Downloads.MarkFinished(runtimeTask);

            var exe = context.Java.FindRuntimeJava(component, arch.Arch);
            if (exe is not null) context.Javas.Add(exe);

            if (_javaRuntimeStatus is not null)
                _javaRuntimeStatus.Text = Lang.T("String.Msg.Download.Done") + context.Java.RuntimeRoot;
            RefreshJavaList();
        }
        catch (Exception ex)
        {
            if (_javaRuntimeStatus is not null)
                _javaRuntimeStatus.Text = Lang.T("String.Msg.Download.Failed") + ex.Message;
            Log.Error("Settings", Lang.T("String.Msg.Download.RuntimeFailedTitle"), ex);
        }
    }

    // ── 启动 ────────────────────────────────────────────────

    private void BuildLaunch(StackPanel rows)
    {
        var launch = Context!.Settings.Launch;

        Pair(rows, launch, nameof(launch.WindowWidth), "String.Settings.WindowWidth",
            nameof(launch.WindowHeight), "String.Settings.WindowHeight", 0);
        Switch(rows, launch, nameof(launch.Fullscreen), "String.Settings.Fullscreen", 12);

        EnumRow(rows, launch, nameof(launch.AfterLaunch), "String.Settings.AfterLaunch",
            new Choice[]
            {
                new(Label("String.Settings.AfterKeepOpen", "Keep open"), AfterLaunchAction.KeepOpen),
                new(Label("String.Settings.AfterHide", "Hide launcher"), AfterLaunchAction.Hide),
                new(Label("String.Settings.AfterExit", "Exit launcher"), AfterLaunchAction.Exit)
            }, 14);

        Switch(rows, launch, nameof(launch.CheckGameCompleteBeforeLaunch), "String.Settings.CheckBeforeLaunch", 14);
        Switch(rows, launch, nameof(launch.AutoDownloadMissingFiles), "String.Settings.AutoDownloadMissing", 10);
        Switch(rows, launch, nameof(launch.EnableCheats), "String.Settings.EnableCheats", 10);
        Switch(rows, launch, nameof(launch.UseCustomWindowTitle), "String.Settings.CustomTitle", 10);

        Field(rows, launch, nameof(launch.GameArguments), "String.Settings.GameArgs", 12);
        Field(rows, launch, nameof(launch.QuickJoinServer), "String.Settings.QuickJoinServer", 12);
        Field(rows, launch, nameof(launch.QuickJoinWorld), "String.Settings.QuickJoinWorld", 12);
    }

    // ── 外观 ────────────────────────────────────────────────

    private void BuildAppearance(StackPanel rows)
    {
        var appearance = Context!.Settings.Appearance;

        EnumRow(rows, appearance, nameof(appearance.PerformanceMode), "String.Settings.PerformanceMode",
            new Choice[]
            {
                new(Label("String.Settings.PerformanceStandard", "Standard"), PerformanceMode.Standard),
                new(Label("String.Settings.PerformanceSmooth", "Smooth"), PerformanceMode.Smooth)
            }, 0);
        Hint(rows, "String.Settings.PerformanceHint", 4);

        Field(rows, appearance, nameof(appearance.LauncherTitle), "String.Settings.LauncherTitle", 12);
        Hint(rows, "String.Settings.LauncherTitleHint", 4);

        EnumRow(rows, appearance, nameof(appearance.Theme), "String.Settings.Theme",
            new Choice[]
            {
                new(Label("String.Settings.ThemeSystem", "Follow system"), ThemeMode.System),
                new(Label("String.Settings.ThemeLight", "Light"), ThemeMode.Light),
                new(Label("String.Settings.ThemeDark", "Dark"), ThemeMode.Dark)
            }, 12);

        EnumRow(rows, appearance, nameof(appearance.Backdrop), "String.Settings.Backdrop",
            new Choice[]
            {
                new(Label("String.Settings.BackdropNone", "None"), BackdropMode.None),
                new(Label("String.Settings.BackdropAcrylic", "Acrylic"), BackdropMode.Acrylic),
                new(Label("String.Settings.BackdropBlur", "Blur"), BackdropMode.BlurBehind)
            }, 12);

        Field(rows, appearance, nameof(appearance.BackdropOpacity), "String.Settings.BackdropOpacity", 12);
        PathRow(rows, appearance, nameof(appearance.BackgroundImage), Lang.T("String.Settings.Choose"),
            () => "", 12, "String.Settings.BackgroundImage",
            new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif" });
        Field(rows, appearance, nameof(appearance.BackgroundOpacity), "String.Settings.BackgroundOpacity", 12);
        Hint(rows, "String.Settings.BackgroundOpacityHint", 4);

        EnumRow(rows, appearance, nameof(appearance.BackgroundStretch), "String.Settings.BackgroundStretch",
            new[]
            {
                new Choice(Label("String.Settings.BackgroundStretchFill", "Fill"), "UniformToFill"),
                new Choice(Label("String.Settings.BackgroundStretchFit", "Fit"), "Uniform"),
                new Choice(Label("String.Settings.BackgroundStretchNone", "None"), "None")
            }, 12);

        Field(rows, appearance, nameof(appearance.BackgroundBlurRadius), "String.Settings.BackgroundBlur", 12);
        Field(rows, appearance, nameof(appearance.AccentColor), "String.Settings.AccentColor", 12);
        Field(rows, appearance, nameof(appearance.AnimationDurationMs), "String.Settings.AnimationDuration", 12);
        Field(rows, appearance, nameof(appearance.CornerRadius), "String.Settings.CornerRadius", 12);
        Switch(rows, appearance, nameof(appearance.EnableAnimations), "String.Settings.EnableAnimations", 12);
        Switch(rows, appearance, nameof(appearance.EnableStretchAnimation), "String.Settings.EnableStretch", 10);
    }

    // ── 隐私 ────────────────────────────────────────────────

    private void BuildPrivacy(StackPanel rows)
    {
        var privacy = Context!.Settings.Privacy;

        Switch(rows, privacy, nameof(privacy.EnableLogMonitoring), "String.Settings.EnableMonitor", 0);
        Switch(rows, privacy, nameof(privacy.LaunchWithLogWindow), "String.Settings.DebugLogWindow", 10);
        Switch(rows, privacy, nameof(privacy.NotifyServerPort), "String.Settings.NotifyPort", 10);
        Switch(rows, privacy, nameof(privacy.NotifyOnCrash), "String.Settings.NotifyCrash", 10);
        Switch(rows, privacy, nameof(privacy.SaveGameLogToFile), "String.Settings.SaveGameLog", 10);
        Switch(rows, privacy, nameof(privacy.ShowLogWindowOnCrash), "String.Settings.ShowLogOnCrash", 10);
        Hint(rows, "String.Settings.MonitorOffHint", 12);
    }

    // ── 更新 ────────────────────────────────────────────────

    private void BuildUpdate(StackPanel rows)
    {
        var update = Context!.Settings.Update;

        Switch(rows, update, nameof(update.Enabled), "String.Settings.UpdateEnable", 0);
        Switch(rows, update, nameof(update.MuteOptional), "String.Settings.UpdateMuteOptional", 10);
        Hint(rows, "String.Settings.UpdateMuteOptionalHint", 4);

        EnumRow(rows, update, nameof(update.DownloadLine), "String.Update.LineLabel",
            new[]
            {
                new Choice(Label("String.Update.LineAuto", "Auto"), 0),
                new Choice(Label("String.Update.LineDirect", "Direct"), 1),
                new Choice(Label("String.Update.LineProxy", "Proxy"), 2)
            }, 16);
        Hint(rows, "String.Settings.UpdateLineHint", 4);

        EnumRow(rows, update, nameof(update.PackageKind), "String.Settings.UpdatePackage",
            new[]
            {
                new Choice(Label("String.Settings.UpdatePackageAuto", "Auto"), 0),
                new Choice(Label("String.Settings.UpdatePackageRuntime", "With runtime"), 1),
                new Choice(Label("String.Settings.UpdatePackageNoRuntime", "Without runtime"), 2)
            }, 14);
        AddRuntimeHint(rows);

        Field(rows, update, nameof(update.SignatureFileName), "String.Settings.UpdateSignature", 14);
        Hint(rows, "String.Settings.UpdateSignatureHint", 4);
        Hint(rows, "String.Settings.UpdateHint", 14);

        var check = MakeButton(Lang.T("String.Settings.CheckUpdateNow"), async () =>
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            if (owner is not null) await Services.UpdateCoordinator.CheckManuallyAsync(owner);
        });
        check.HorizontalAlignment = HorizontalAlignment.Left;
        check.Margin = new Thickness(0, 14, 0, 0);
        rows.Children.Add(check);
    }

    /// <summary>显示当前这份安装是否自带 .NET 运行时——决定自动选择哪种包。</summary>
    private static void AddRuntimeHint(StackPanel rows)
    {
        try
        {
            var bundled = LPML.Core.Update.UpdateRuntimeDetector.HasBundledRuntime();
            var evidence = LPML.Core.Update.UpdateRuntimeDetector.DetectionEvidence();
            rows.Children.Add(new TextBlock
            {
                Text = Lang.F("String.Settings.UpdateRuntimeDetected",
                    bundled ? Lang.T("String.Settings.UpdatePackageRuntime")
                            : Lang.T("String.Settings.UpdatePackageNoRuntime"))
                    + " · " + evidence,
                Classes = { "caption" },
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", "读取运行时信息失败：" + ex.Message);
        }
    }

    // ── 高级 ────────────────────────────────────────────────

    private void BuildAdvanced(StackPanel rows)
    {
        var advanced = Context!.Settings.Advanced;

        // 语言：Avalonia 的文案在构建时解析，切换后整窗重建一次，效果等同 WPF 的即时刷新
        EnumRow(rows, Context.Settings, "Language", "String.Settings.Language",
            new Choice[]
            {
                new(Label("String.Settings.LanguageZhHans", "简体中文"), LauncherLanguage.ZhHans),
                new(Label("String.Settings.LanguageEnglish", "English"), LauncherLanguage.English)
            }, 0, afterChange: ApplyLanguage);

        EnumRow(rows, advanced, nameof(advanced.LogLevel), "String.Settings.LogLevel",
            new[]
            {
                new Choice("Debug", LogLevel.Debug), new Choice("Info", LogLevel.Info),
                new Choice("Warn", LogLevel.Warn), new Choice("Error", LogLevel.Error)
            }, 12);

        Switch(rows, advanced, nameof(advanced.CheckUpdateOnStartup), "String.Settings.CheckUpdate", 14);
        Switch(rows, advanced, nameof(advanced.EnableNotification), "String.Settings.EnableNotification", 10);
        Switch(rows, advanced, nameof(advanced.DisableTelemetry), "String.Settings.DisableTelemetry", 10);
        Switch(rows, advanced, nameof(advanced.DeveloperMode), "String.Settings.DevMode", 10);
        Switch(rows, advanced, nameof(advanced.ShowAdvancedOptions), "String.Settings.ShowAdvanced", 10);

        Switch(rows, advanced, nameof(advanced.EnableGuardProcess), "String.Settings.GuardEnable", 14);
        Field(rows, advanced, nameof(advanced.GuardTimeoutSeconds), "String.Settings.GuardTimeout", 10);
        Switch(rows, advanced, nameof(advanced.GuardAutoKill), "String.Settings.GuardAutoKill", 10);
        Hint(rows, "String.Settings.GuardHint", 4);

        Divider(rows);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        buttons.Children.Add(MakeButton(Lang.T("String.Settings.ExportSettings"), ExportSettings));
        buttons.Children.Add(MakeButton(Lang.T("String.Settings.ImportSettings"), ImportSettings));
        buttons.Children.Add(MakeButton(Lang.T("String.Settings.ResetDefault"), ResetSettings));
        rows.Children.Add(buttons);
    }

    private void ApplyLanguage()
    {
        var context = Context;
        if (context is null) return;
        Lang.Initialize(context.Settings.Language == LauncherLanguage.ZhHans ? "zh-CN" : "en-US");
        if (TopLevel.GetTopLevel(this) is MainWindow main) main.ReloadForLanguage();
    }

    private void ExportSettings()
    {
        var context = Context;
        if (context is null) return;
        _ = ExportAsync(Json.Serialize(context.Settings));
    }

    private async Task ExportAsync(string json)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = "lpml-settings.json",
            FileTypeChoices = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } }
        });
        var path = file?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;
        await FileHelper.WriteAllTextAsync(path, json);
        Notice.Info(Lang.T("String.Msg.Settings.ExportDone"));
    }

    private async void ImportSettings()
    {
        var context = Context;
        if (context is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } }
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrEmpty(path)) return;
        var loaded = Json.Load<LauncherSettings>(path);
        if (loaded is null)
        {
            Notice.Warn(Lang.T("String.Msg.Settings.ParseFailed"));
            return;
        }
        context.SettingsService.Settings = loaded;
        context.ApplySettings();
        context.Save();
        Rebuild();
    }

    private async void ResetSettings()
    {
        var context = Context;
        if (context is null) return;
        if (!await Notice.AskAsync(Lang.T("String.Msg.Settings.ConfirmReset"))) return;
        context.SettingsService.Settings = new LauncherSettings();
        context.ApplySettings();
        context.Save();
        Rebuild();
    }

    /// <summary>导入 / 重置后整页重画：字段太多，逐项刷新容易漏。</summary>
    private void Rebuild()
    {
        _bindings.Clear();
        _refreshers.Clear();
        _groups.Clear();
        Groups.Children.Clear();
        Build();
        Notice.Info(Lang.T("String.Avalonia.SettingsSaved"));
    }

    // ── 控件工厂 ────────────────────────────────────────────

    private static TextBlock Caption(string text, double topMargin = 0) => new()
    {
        Text = text,
        Classes = { "caption" },
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, topMargin, 0, 6)
    };

    /// <summary>一整行：标签在上、输入框在下（宽度拉满）。返回外层 Grid 方便再挂按钮。</summary>
    private Grid Field(StackPanel rows, object target, string prop, string labelKey, double topMargin = 0,
        bool multiline = false)
    {
        var box = new TextBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        if (multiline) box.Height = 60;

        var property = target.GetType().GetProperty(prop);
        if (property is not null)
            box.Text = Convert.ToString(property.GetValue(target), CultureInfo.InvariantCulture) ?? "";

        var grid = new Grid
        {
            Margin = new Thickness(0, topMargin, 0, 0),
            ColumnDefinitions = new ColumnDefinitions("*")
        };
        var stack = new StackPanel { Spacing = 0 };
        stack.Children.Add(Caption(Label(labelKey, prop)));
        stack.Children.Add(box);
        grid.Children.Add(stack);

        box.LostFocus += (_, _) => CommitText(target, property, box);
        Bind(target, property, box, property?.PropertyType == typeof(string) ? FieldKind.Text : FieldKind.Number);
        rows.Children.Add(grid);
        return grid;
    }

    /// <summary>两列并排的短字段，和 WPF 里成对出现的数值框一致。</summary>
    private void Pair(StackPanel rows, object target, string propA, string keyA, string propB, string keyB,
        double topMargin)
    {
        var grid = new Grid
        {
            Margin = new Thickness(0, topMargin, 0, 0),
            ColumnDefinitions = new ColumnDefinitions("*,16,*")
        };
        grid.Children.Add(Cell(target, propA, keyA));
        var right = Cell(target, propB, keyB);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        rows.Children.Add(grid);
    }

    private StackPanel Cell(object target, string prop, string labelKey)
    {
        var box = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var property = target.GetType().GetProperty(prop);
        if (property is not null)
            box.Text = Convert.ToString(property.GetValue(target), CultureInfo.InvariantCulture) ?? "";

        var stack = new StackPanel { Spacing = 0 };
        stack.Children.Add(Caption(Label(labelKey, prop)));
        stack.Children.Add(box);

        box.LostFocus += (_, _) => CommitText(target, property, box);
        Bind(target, property, box, property?.PropertyType == typeof(string) ? FieldKind.Text : FieldKind.Number);
        return stack;
    }

    /// <summary>带「浏览」按钮的路径行。</summary>
    private void PathRow(StackPanel rows, object target, string prop, string browseText,
        Func<string> initialDirectory, double topMargin = 0, string? labelKey = null, string[]? filePatterns = null)
    {
        var box = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var property = target.GetType().GetProperty(prop);
        if (property is not null)
            box.Text = Convert.ToString(property.GetValue(target), CultureInfo.InvariantCulture) ?? "";

        var browse = MakeButton(browseText, async () =>
        {
            var picked = filePatterns is not null
                ? await PickFileAsync(filePatterns)
                : await PickFolderAsync(browseText, initialDirectory);
            if (picked is null) return;
            box.Text = picked;
            CommitText(target, property, box);
        });
        browse.Margin = new Thickness(10, 0, 0, 0);

        var stack = new StackPanel { Spacing = 0, Margin = new Thickness(0, topMargin, 0, 0) };
        var caption = L(labelKey ?? ("String.Settings." + prop));
        if (!string.IsNullOrEmpty(caption)) stack.Children.Add(Caption(caption));

        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        line.Children.Add(box);
        Grid.SetColumn(browse, 1);
        line.Children.Add(browse);
        stack.Children.Add(line);
        rows.Children.Add(stack);

        box.LostFocus += (_, _) => CommitText(target, property, box);
        Bind(target, property, box, FieldKind.Text);
    }

    private void Switch(StackPanel rows, object target, string prop, string labelKey, double topMargin)
    {
        var property = target.GetType().GetProperty(prop);
        var check = new CheckBox
        {
            Content = Label(labelKey, prop),
            IsChecked = property?.GetValue(target) is true,
            Margin = new Thickness(0, topMargin, 0, 0)
        };
        check.IsCheckedChanged += (_, _) =>
        {
            if (_building || property is null) return;
            property.SetValue(target, check.IsChecked == true);
            SaveNow();
        };
        rows.Children.Add(check);
        Bind(target, property, check, FieldKind.Bool);
    }

    /// <summary>枚举下拉：显示本地化文案，值写回原属性；可选 afterChange 回调。</summary>
    private ComboBox EnumRow(StackPanel rows, object target, string prop, string labelKey, Choice[] items,
        double topMargin = 0, Action? afterChange = null)
    {
        var property = target.GetType().GetProperty(prop);
        var current = property?.GetValue(target);
        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 260,
            ItemsSource = items,
            SelectedItem = items.FirstOrDefault(c => Equals(c.Value, current)) ?? items.FirstOrDefault()
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (_building || property is null || combo.SelectedItem is not Choice choice) return;
            property.SetValue(target, choice.Value);
            SaveNow();
            afterChange?.Invoke();
        };

        var stack = new StackPanel { Spacing = 0, Margin = new Thickness(0, topMargin, 0, 0) };
        stack.Children.Add(Caption(Label(labelKey, prop)));
        stack.Children.Add(combo);
        rows.Children.Add(stack);

        Bind(target, property, combo, FieldKind.Enum);
        return combo;
    }

    /// <summary>比例滑块（0.05–0.90），右侧跟随百分比。</summary>
    private void RatioRow(StackPanel rows, object target, string prop, string labelKey, double topMargin)
    {
        var property = target.GetType().GetProperty(prop);
        var value = property?.GetValue(target) is double d ? d : 0.35;
        var slider = new Slider
        {
            Minimum = 0.05,
            Maximum = 0.9,
            TickFrequency = 0.05,
            IsSnapToTickEnabled = true,
            Value = value
        };
        var text = new TextBlock
        {
            Text = $"{Math.Round(value * 100)}%",
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            FontSize = 12
        };
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty || _building) return;
            text.Text = $"{Math.Round(slider.Value * 100)}%";
            if (property is null) return;
            property.SetValue(target, slider.Value);
            SaveNow();
        };

        var grid = new Grid
        {
            Margin = new Thickness(0, topMargin, 0, 0),
            ColumnDefinitions = new ColumnDefinitions("*,52"),
            RowDefinitions = new RowDefinitions("Auto,Auto")
        };
        var caption = Caption(Label(labelKey, prop));
        Grid.SetColumnSpan(caption, 2);
        grid.Children.Add(caption);
        Grid.SetRow(slider, 1);
        grid.Children.Add(slider);
        Grid.SetRow(text, 1);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        rows.Children.Add(grid);

        Bind(target, property, slider, FieldKind.Number);
    }

    private void Hint(StackPanel rows, string key, double topMargin)
    {
        var text = L(key);
        if (string.IsNullOrEmpty(text)) return;
        rows.Children.Add(new TextBlock
        {
            Text = text,
            Classes = { "caption" },
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, topMargin, 0, 0)
        });
    }

    private static void Divider(StackPanel rows)
        => rows.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.Parse("#22808080")),
            Margin = new Thickness(0, 16, 0, 12)
        });

    private static Button MakeButton(string text, Action onClick)
    {
        var button = new Button { Content = text };
        button.Classes.Add("base");
        button.Click += (_, _) => onClick();
        return button;
    }

    private static void ActionButton(StackPanel rows, string text, Action onClick, double topMargin)
    {
        var button = MakeButton(text, onClick);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, topMargin, 0, 0);
        rows.Children.Add(button);
    }

    private void Bind(object target, PropertyInfo? property, Control control, FieldKind kind)
    {
        if (property is null) return;
        _bindings.Add(new FieldBinding { Target = target, Property = property, Control = control, Kind = kind });
    }

    // ── 读写 ────────────────────────────────────────────────

    private void CommitText(object target, PropertyInfo? property, TextBox box)
    {
        if (_building || property is null) return;
        var text = box.Text ?? "";
        try
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            object? value;
            if (type == typeof(string)) value = text;
            else if (type == typeof(int)) value = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
            else if (type == typeof(long)) value = long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0L;
            else if (type == typeof(double)) value = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0d;
            else if (type == typeof(float)) value = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;
            else value = text;
            property.SetValue(target, value);
            SaveNow();
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", $"写入 {property.Name} 失败：{ex.Message}");
        }
    }

    /// <summary>改一项就落盘，和 WPF 版的即时保存保持一致。</summary>
    private void SaveNow()
    {
        if (_building) return;
        try
        {
            Context?.Save();
            SettingsHint.Text = Lang.T("String.Avalonia.SettingsSaved");
            RefreshDynamicTexts();
        }
        catch (Exception ex)
        {
            SettingsHint.Text = Lang.F("String.Msg.Settings.SaveFailed", ex.Message);
            Log.Warn("Settings", "保存设置失败：" + ex.Message);
        }
    }

    /// <summary>非字段类文本（账户存储位置、临时目录、根目录）跟着刷新。</summary>
    private void RefreshDynamicTexts()
    {
        foreach (var refresh in _refreshers)
        {
            try { refresh(); }
            catch { /* 刷新失败不影响保存 */ }
        }
    }

    /// <summary>整页字段重新填一次（套用推荐参数后用）。</summary>
    private void ReloadAllFields()
    {
        _building = true;
        try
        {
            foreach (var binding in _bindings)
            {
                var value = binding.Property.GetValue(binding.Target);
                switch (binding.Control)
                {
                    case TextBox box:
                        box.Text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                        break;
                    case CheckBox check:
                        check.IsChecked = value is true;
                        break;
                    case Slider slider when value is double d:
                        slider.Value = d;
                        break;
                    case ComboBox combo when combo.ItemsSource is IEnumerable<Choice> choices:
                        combo.SelectedItem = choices.FirstOrDefault(c => Equals(c.Value, value));
                        break;
                }
            }
        }
        finally
        {
            _building = false;
        }
        RefreshDynamicTexts();
    }

    private async Task<string?> PickFolderAsync(string title, Func<string> initial)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return null;

        IStorageFolder? start = null;
        try
        {
            var path = initial();
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                start = await top.StorageProvider.TryGetFolderFromPathAsync(path);
        }
        catch { /* 起始目录拿不到就退回默认位置 */ }

        var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start
        });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickFileAsync(string[] patterns)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Files") { Patterns = patterns } }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    // ── 参数化与手动保存 ────────────────────────────────────

    public void ApplyArguments(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return;
        var tab = arguments.StartsWith("tab=", StringComparison.OrdinalIgnoreCase) ? arguments[4..] : arguments;
        if (!_groups.TryGetValue(tab, out var group)) return;
        group.IsExpanded = true;
        group.BringIntoView();
    }

    private void SaveSettings_OnClick(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var context = Context;
        if (context is null)
        {
            SettingsHint.Text = LauncherHost.Error ?? "配置不可用";
            return;
        }
        try
        {
            context.ApplySettings();
            context.Save();
            SettingsHint.Text = Lang.T("String.Avalonia.SettingsSaved");
        }
        catch (Exception ex)
        {
            SettingsHint.Text = Lang.F("String.Msg.Settings.SaveFailed", ex.Message);
            Log.Warn("Settings", "保存设置失败：" + ex.Message);
        }
    }
}
