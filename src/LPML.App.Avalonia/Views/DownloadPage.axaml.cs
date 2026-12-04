using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Game;
using LPML.Core.Game.Models;
using LPML.Core.Integration;
using LPML.Core.Modrinth;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 下载页：与 WPF 版同一套两块面板——
/// 「安装游戏」按类型筛选 / 搜索版本，双击进版本安装页；
/// 「整合包」支持导入本地整合包，也能从 Modrinth 在线搜整合包装成新实例。
/// </summary>
public partial class DownloadPage : UserControl, IAvaloniaParameterizedPage
{
    private List<ManifestVersion> _all = new();
    private List<ModrinthProject> _packResults = new();
    private string _currentType = "release";
    private string _search = "";
    private string? _preselectVersion;
    private bool _ready;

    private static LauncherContext? Context => LauncherHost.Context;

    public DownloadPage()
    {
        InitializeComponent();

        VersionTypeCombo.SelectionChanged += (_, _) =>
        {
            // 初始化瞬间 SelectedIndex 可能是 -1，别把默认筛选从「正式版」冲成「全部」
            if (VersionTypeCombo.SelectedIndex < 0) return;
            _currentType = VersionTypeCombo.SelectedIndex switch
            {
                0 => "release",
                1 => "snapshot",
                2 => "aprilfools",
                3 => "legacy",
                _ => "all"
            };
            ApplyFilter();
        };
        SearchBox.TextChanged += (_, _) =>
        {
            _search = SearchBox.Text?.Trim() ?? "";
            ApplyFilter();
        };
        // Avalonia 没有 MouseDoubleClick，用 DoubleTapped
        VersionList.DoubleTapped += VersionList_OnDoubleTapped;
        PackList.DoubleTapped += (_, _) => OpenPackDetail();

        _ready = true;
        Loaded += async (_, _) => await InitializeAsync();
    }

    // ── 参数：tab=install / tab=pack ─────────────────────────
    public void ApplyArguments(string arguments)
    {
        var tab = "";
        if (!string.IsNullOrWhiteSpace(arguments))
        {
            var parts = arguments.Split('=', 2);
            if (parts.Length == 2 && parts[0] == "tab") tab = parts[1];
        }
        ShowPane(tab == "pack" ? "pack" : "install");
    }

    private void ShowPane(string pane)
    {
        if (PaneInstall is null || PaneModpack is null) return;
        var isPack = pane == "pack";
        PaneInstall.IsVisible = !isPack;
        PaneModpack.IsVisible = isPack;
        if (isPack) _ = LoadOnlinePacksAsync();
    }

    /// <summary>从实例设置跳过来时预选该实例的版本号。</summary>
    public void PreselectInstance(LPML.Core.Instances.GameInstance instance)
    {
        if (instance is null) return;
        _preselectVersion = instance.VersionId;
        ShowPane("install");
        SelectVersion(_preselectVersion);
    }

    /// <summary>按版本 ID 选中一行（切成「全部」再按 ID 搜，快照/愚人节也能命中）。</summary>
    public ManifestVersion? SelectVersion(string? versionId)
    {
        if (string.IsNullOrWhiteSpace(versionId)) return null;
        if (_all.Count == 0) { _preselectVersion = versionId; return null; }

        VersionTypeCombo.SelectedIndex = 4;
        SearchBox.Text = versionId;
        _currentType = "all";
        _search = versionId;
        ApplyFilter();

        var row = (VersionList.ItemsSource as IEnumerable<VersionRow>)?.FirstOrDefault(r =>
            string.Equals(r.Entry.Id, versionId, StringComparison.OrdinalIgnoreCase));
        if (row is null) return null;
        VersionList.SelectedItem = row;
        return row.Entry;
    }

    // ── 版本列表 ────────────────────────────────────────────
    private async Task InitializeAsync()
    {
        if (!_ready) return;
        if (_all.Count > 0) { ApplyFilter(); return; }

        var context = Context;
        if (context is null)
        {
            VersionStatusText.Text = LauncherHost.Error ?? Lang.T("String.Download.NoVersionsHint");
            return;
        }

        VersionStatusText.Text = Lang.T("String.Download.LoadingVersions");
        try
        {
            var manifest = await context.ManifestService.GetManifestAsync();
            _all = manifest?.Versions ?? new List<ManifestVersion>();
        }
        catch (Exception ex)
        {
            Log.Error("Download", "Fetch manifest failed", ex);
        }

        ApplyFilter();

        // 拿不到列表要说明原因，否则用户只看到一片空白
        if (_all.Count == 0)
        {
            VersionStatusText.Text = Lang.F("String.Download.NoVersions",
                context.Settings.Mirror.Default.ToString()) + " " + Lang.T("String.Download.NoVersionsHint");
            return;
        }

        if (!string.IsNullOrWhiteSpace(_preselectVersion)) SelectVersion(_preselectVersion);
    }

    private void ApplyFilter()
    {
        if (VersionList is null || VersionTypeCombo is null || SearchBox is null) return;

        IEnumerable<ManifestVersion> query = _all;
        query = _currentType switch
        {
            "release" => query.Where(v => VersionClassifier.Classify(v) == VersionChannel.Release),
            "snapshot" => query.Where(v => VersionClassifier.Classify(v) == VersionChannel.Snapshot),
            "aprilfools" => query.Where(v => VersionClassifier.Classify(v) == VersionChannel.AprilFools),
            "legacy" => query.Where(v => VersionClassifier.Classify(v) == VersionChannel.Legacy),
            _ => query
        };
        if (!string.IsNullOrWhiteSpace(_search))
            query = query.Where(v => v.Id.Contains(_search, StringComparison.OrdinalIgnoreCase));

        // 官方清单已有 900 多条，早期快照与愚人节构建排在很后面；
        // 交给 ListBox 虚拟化，搜索也才能命中全部条目。
        var rows = query.Select(v => new VersionRow(v)).ToList();
        VersionList.ItemsSource = rows;
        if (_all.Count > 0)
            VersionStatusText.Text = Lang.F("String.Download.FilteredVersionCount", _all.Count, rows.Count);
    }

    private void VersionList_OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (VersionList.SelectedItem is not VersionRow row) return;
        var host = TopLevel.GetTopLevel(this) as MainWindow;
        host?.ShowDetail(new VersionInstallPage(host, row.Entry));
    }

    /// <summary>列表行：类型列显示本地化分类名，同时保留原始清单条目用于安装。</summary>
    private sealed class VersionRow
    {
        public ManifestVersion Entry { get; }
        public VersionRow(ManifestVersion entry) { Entry = entry; }
        public string Id => Entry.Id;
        public string ReleaseTime => Entry.ReleaseTime ?? "";
        public string TypeText => Lang.T(VersionClassifier.ChannelKey(VersionClassifier.Classify(Entry)));
    }

    // ── 本地整合包导入 ──────────────────────────────────────
    private async void PickPack_OnClick(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Lang.T("String.Msg.Download.PickModpack"),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(Lang.T("String.Msg.Download.ModpackFilter"))
                {
                    Patterns = new[] { "*.zip", "*.mrpack" }
                }
            }
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (!string.IsNullOrWhiteSpace(path)) PackPathBox.Text = path;
    }

    /// <summary>导入前确认包内容与限制（尤其 CurseForge 的模组无法自动下载）。</summary>
    private static async Task<bool> ConfirmModpackAsync(ModpackInfo probe)
    {
        var lines = new List<string>
        {
            Lang.F("String.Msg.Download.ModpackFormat", probe.FormatText),
            probe.Summary
        };

        if (probe.ManualMods.Count > 0)
        {
            lines.Add("");
            lines.Add(Lang.F("String.Msg.Download.ModpackCfWarning", probe.ManualMods.Count));
        }

        return await Notice.AskAsync(Lang.T("String.Msg.Download.ModpackConfirmTitle"),
            string.Join(Environment.NewLine, lines));
    }

    /// <summary>列出需要手动下载的 CurseForge 模组，并提供打开项目页。</summary>
    private static async Task ShowManualModsAsync(LauncherContext context,
        LPML.Core.Instances.GameInstance instance, List<ManualModEntry> mods)
    {
        var modsDirectory = context.Instances.InstanceModsDirectory(instance);
        var listText = string.Join(Environment.NewLine,
            mods.Take(20).Select(m => "  " + m.Display));
        var more = mods.Count > 20 ? Environment.NewLine + "  …" : "";

        var text = Lang.F("String.Msg.Download.ModpackCfManual", mods.Count, modsDirectory)
                   + Environment.NewLine + Environment.NewLine + listText + more
                   + Environment.NewLine + Environment.NewLine
                   + Lang.T("String.Msg.Download.ModpackCfOpenWeb");

        if (await Notice.AskAsync(text) && mods.Count > 0)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = mods[0].WebUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex) { Log.Warn("Modpack", ex.Message); }
        }
    }

    private async void ImportPack_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;
        var path = PackPathBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        var importTask = context.Downloads.BeginTask(Path.GetFileNameWithoutExtension(path), "modpack");
        context.Downloads.MarkTaskReady();
        try
        {
            // 导入前先看清楚是什么包，别让用户导入一个不知道内容的 zip
            ModpackInfo probe;
            try { probe = ModpackProbe.Inspect(path); }
            catch (Exception ex)
            {
                Notice.Error(Lang.T("String.Msg.Download.ModpackBadZip") + " " + ex.Message);
                return;
            }

            if (!await ConfirmModpackAsync(probe)) return;

            var instanceName = string.IsNullOrWhiteSpace(probe.Name)
                ? Path.GetFileNameWithoutExtension(path)
                : probe.Name;
            var instance = context.Instances.Create(instanceName, "",
                context.Settings.Paths.InstanceIsolation, context.CurrentFolderId);
            if (!string.IsNullOrEmpty(context.CurrentFolderId))
            {
                instance.FolderId = context.CurrentFolderId;
                context.Instances.Save();
            }
            var target = context.Instances.InstanceDirectory(instance);

            var (downloads, extractions, gameVersion, manualMods) =
                await context.Modpacks.PrepareAsync(path, target);
            context.Modpacks.Extract(path, extractions, target);

            // CurseForge 包：模组拿不到下载地址，把清单告诉用户
            if (manualMods.Count > 0) await ShowManualModsAsync(context, instance, manualMods);

            if (!string.IsNullOrEmpty(gameVersion))
            {
                instance.VersionId = gameVersion!;
                var manifest = await context.ManifestService.GetManifestAsync();
                var entry = manifest?.Versions.FirstOrDefault(v => v.Id == gameVersion);
                if (entry is not null)
                {
                    var json = await context.ManifestService.FetchVersionJsonAsync(entry);
                    if (json is not null)
                    {
                        // 原版文件也落到当前文件夹，不装回默认 .minecraft
                        var previousDirectory = context.Paths.BeginGameDirectory(context.CurrentFolderDirectory());
                        try
                        {
                            var gameItems = await context.Installer.BuildInstallItemsAsync(json, true);
                            // gameItems 已由 BuildInstallItemsAsync 标成「原版内容」；
                            // 这里先把整合包自带的模组标成「整合包内容」，两批才不会混成一组。
                            foreach (var mod in downloads) mod.Section = DownloadSections.PackContent;
                            downloads.AddRange(gameItems);
                        }
                        finally { context.Paths.EndGameDirectory(previousDirectory); }
                    }
                }
            }

            context.Instances.Save();
            if (downloads.Count > 0)
            {
                context.Downloads.Enqueue(downloads, importTask);
                await context.Downloads.RunAsync();
            }
            context.Downloads.MarkFinished(importTask);
            Notice.Info(Lang.T("String.Msg.Download.ModpackImported"));
        }
        catch (Exception ex)
        {
            Log.Error("Download", Lang.T("String.Msg.Download.ModpackFailedTitle"), ex);
            Notice.Error(Lang.T("String.Msg.Common.ImportFailedTitle"), ex.Message);
        }
    }

    // ── 在线整合包（Modrinth）────────────────────────────────
    /// <summary>切到整合包面板时自动拉一批热门整合包。</summary>
    private async Task LoadOnlinePacksAsync()
    {
        if (!_ready || _packResults.Count > 0) return;
        await SearchPacksAsync("");
    }

    private async void SearchPack_OnClick(object? sender, RoutedEventArgs e)
        => await SearchPacksAsync(PackSearchBox?.Text?.Trim() ?? "");

    private async Task SearchPacksAsync(string query)
    {
        var context = Context;
        if (context is null) return;
        try
        {
            PackStatusText.Text = Lang.T("String.Download.SearchingPack");
            var response = await context.Modrinth.SearchAsync(
                query, ModrinthProjectType.Modpack, null, null, 0, 30, "downloads");

            _packResults = response?.Hits ?? new List<ModrinthProject>();
            PackList.ItemsSource = _packResults.Select(x => new PackRow(x)).ToList();
            PackStatusText.Text = _packResults.Count == 0
                ? Lang.T("String.Download.NoPackFound")
                : Lang.F("String.Download.PackFound", _packResults.Count);
        }
        catch (Exception ex)
        {
            Log.Warn("Modrinth", "Search modpack failed: " + ex.Message);
            PackStatusText.Text = Lang.T("String.Download.PackSearchFailed") + ex.Message;
        }
    }

    /// <summary>列表只负责选中；安装一律进详情页完成（与 WPF 版一致）。</summary>
    private void OpenPackDetail()
    {
        // 没选中时先在列表里选一个，别让用户点了没反应
        if (PackList.SelectedItem is not PackRow row)
        {
            if (PackList.ItemCount == 0)
            {
                PackStatusText.Text = Lang.T("String.Download.NoPackFound");
                return;
            }
            PackList.SelectedIndex = 0;
            row = PackList.SelectedItem as PackRow;
            if (row is null) return;
        }

        var host = TopLevel.GetTopLevel(this) as MainWindow;
        if (host is null) return;
        host.ShowDetail(new ModpackInstallPage(host, row.Project));
    }

    /// <summary>在线整合包列表行。</summary>
    private sealed class PackRow
    {
        public ModrinthProject Project { get; }
        public PackRow(ModrinthProject project) { Project = project; }
        public string Title => Project.Title ?? Project.Slug ?? "";
        public string SummaryText
        {
            get
            {
                var description = Project.Description ?? "";
                var brief = description.Length > 60 ? description[..60] + "…" : description;
                return $"{Lang.F("String.Content.Downloads", Project.DownloadsText)} · {brief}";
            }
        }
    }
}
