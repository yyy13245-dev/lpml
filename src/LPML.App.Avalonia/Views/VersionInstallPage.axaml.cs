using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Game;
using LPML.Core.Game.Models;
using LPML.Core.Instances;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 版本安装页：在版本列表双击某个版本后进入，
/// 在这里定保存名称、加载器、装到哪个实例文件夹，再开始安装。
/// 流程与 WPF 版一致：建任务组 → 拉 JSON → 原版文件 → 加载器 → 加载器库 → 建实例。
/// </summary>
public partial class VersionInstallPage : UserControl
{
    private readonly ManifestVersion _entry;
    private readonly MainWindow? _host;

    private bool _ready;
    private Task? _loaderLoadTask;
    private int _loaderLoadSeq;

    /// <summary>用户手动改过保存名称后，就不再自动追加加载器后缀。</summary>
    private bool _nameEdited;
    private bool _settingName;

    private LauncherContext? Context => LauncherHost.Context;

    public VersionInstallPage(MainWindow? host, ManifestVersion entry)
    {
        _host = host;
        _entry = entry;
        InitializeComponent();

        var context = Context;
        VersionTitle.Text = entry.Id ?? "—";
        if (context is not null)
        {
            var channel = VersionClassifier.Classify(entry);
            VersionMeta.Text = $"{Lang.T(VersionClassifier.ChannelKey(channel))} · {entry.ReleaseTime}";
            if (channel is VersionChannel.Snapshot or VersionChannel.AprilFools)
                UnstableHintText.IsVisible = true;
        }
        else
        {
            VersionMeta.Text = entry.ReleaseTime ?? "";
        }

        // 默认值是程序填的，不能让 TextChanged 把 _nameEdited 置成 true，
        // 否则之后选加载器时 ApplyNameSuffix 会一直当成「用户改过名字」而跳过。
        _settingName = true;
        try { NameBox.Text = entry.Id; }
        finally { _settingName = false; }

        LoadFolders();
        NameBox.TextChanged += (_, _) => { if (!_settingName) _nameEdited = true; };
        LoaderKindCombo.SelectionChanged += async (_, _) =>
        {
            if (!_ready) return;
            // 保存这次加载任务：点「安装」时先等它完成，避免版本列表还没拉回来
            // 就静默降级成原版安装。
            _loaderLoadTask = LoadLoaderVersionsAsync();
            await _loaderLoadTask;
            ApplyNameSuffix();
        };

        // 初始化期间的 SelectionChanged 不算用户操作；_ready 放到最后再置位。
        _ready = true;
        _loaderLoadTask = LoadLoaderVersionsAsync();
    }

    private void LoadFolders()
    {
        var context = Context;
        if (context is null) return;
        var folders = new List<InstanceFolder>
        {
            new() { Id = "", Name = Lang.T("String.InstanceSettings.FolderDefault") }
        };
        folders.AddRange(context.Folders.Folders);
        FolderCombo.ItemsSource = folders;
        // 默认跟随「文件夹」页里选中的当前文件夹，不用每次都手动切回去
        var current = context.CurrentFolderId;
        FolderCombo.SelectedItem = folders.FirstOrDefault(f => string.Equals(f.Id, current, StringComparison.Ordinal))
                                   ?? folders[0];
    }

    /// <summary>从丢失的实例预选加载器类型；找不到对应项就保持原版。</summary>
    public void PreselectLoader(string kind)
    {
        if (string.IsNullOrWhiteSpace(kind) || LoaderKindCombo is null) return;
        for (var i = 0; i < LoaderKindCombo.Items.Count; i++)
        {
            var text = (LoaderKindCombo.Items[i] as ComboBoxItem)?.Content?.ToString() ?? "";
            if (!string.Equals(text, kind, StringComparison.OrdinalIgnoreCase)) continue;
            LoaderKindCombo.SelectedIndex = i;
            return;
        }
    }

    private void Back_OnClick(object? sender, RoutedEventArgs e) => _host?.NavigateTo("download");

    private string SelectedLoaderKind()
    {
        var index = LoaderKindCombo?.SelectedIndex ?? 0;
        return index switch
        {
            1 => "Fabric",
            2 => "Quilt",
            3 => "Forge",
            4 => "NeoForge",
            5 => "OptiFine",
            _ => ""
        };
    }

    private bool IsVanilla() => string.IsNullOrEmpty(SelectedLoaderKind());

    /// <summary>选了加载器就在名称后补后缀；用户已手动改过就不动。</summary>
    private void ApplyNameSuffix()
    {
        if (!_ready || _nameEdited || NameBox is null) return;
        var kind = SelectedLoaderKind();
        var suffix = IsVanilla() ? "" : "-" + kind.ToLowerInvariant();

        _settingName = true;
        try { NameBox.Text = _entry.Id + suffix; }
        finally { _settingName = false; }
    }

    private async Task LoadLoaderVersionsAsync()
    {
        if (!_ready) return;
        var context = Context;
        if (context is null) return;

        // 连续切换加载器时，只让最后一次请求的结果写回界面。
        var seq = ++_loaderLoadSeq;
        var mc = _entry.Id;
        var kind = SelectedLoaderKind();
        LoaderVersionCombo.ItemsSource = null;

        if (IsVanilla())
        {
            LoaderStatusText.Text = Lang.T("String.Install.VanillaHint");
            return;
        }

        try
        {
            LoaderStatusText.Text = Lang.T("String.Install.LoadingLoader");
            var versions = new List<string>();
            switch (kind)
            {
                case "Fabric":
                    foreach (var v in await context.Loaders.GetFabricLoadersAsync(mc)) versions.Add(v.Version ?? "");
                    break;
                case "Quilt":
                    foreach (var v in await context.Loaders.GetQuiltLoadersAsync()) versions.Add(v ?? "");
                    break;
                case "Forge":
                    foreach (var v in await context.Loaders.GetForgeVersionsAsync(mc)) versions.Add(v.Version ?? "");
                    break;
                case "NeoForge":
                    foreach (var v in await context.Loaders.GetNeoForgeVersionsAsync(mc)) versions.Add(v.Version ?? "");
                    break;
                case "OptiFine":
                    foreach (var v in await context.Loaders.GetOptiFineVersionsAsync(mc)) versions.Add(v.Patch ?? "");
                    break;
            }
            if (seq != _loaderLoadSeq) return;
            LoaderVersionCombo.ItemsSource = versions;
            if (versions.Count > 0)
            {
                LoaderVersionCombo.SelectedIndex = 0;
                LoaderStatusText.Text = "";
            }
            else
            {
                LoaderStatusText.Text = Lang.T("String.Install.NoLoaderVersion");
            }
        }
        catch (Exception ex)
        {
            if (seq != _loaderLoadSeq) return;
            Log.Warn("Install", "Load loader versions failed: " + ex.Message);
            LoaderStatusText.Text = Lang.T("String.Msg.Download.LoaderListFailed") + ex.Message;
        }
    }

    private static void StepBegin(TaskStep step) { step.Detail = ""; step.Status = TaskStepStatus.Running; }
    private static void StepDone(TaskStep step, string detail) { step.Detail = detail; step.Status = TaskStepStatus.Done; }
    private static void StepFail(TaskStep step, string detail) { step.Detail = detail; step.Status = TaskStepStatus.Failed; }

    private async void Install_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;

        var name = string.IsNullOrWhiteSpace(NameBox.Text) ? _entry.Id : NameBox.Text!.Trim();
        var kind = SelectedLoaderKind();
        var isVanilla = IsVanilla();
        var targetFolder = FolderCombo.SelectedItem as InstanceFolder;

        DownloadTask? installTask = null;
        TaskStep? activeStep = null;
        try
        {
            InstallButton.IsEnabled = false;
            // 先建任务组再准备文件：任务会立刻出现在任务列表里，
            // 否则准备阶段（拉 JSON + 列文件）会有几秒空窗，像是没点上。
            StatusText.Text = Lang.T("String.Task.Creating");
            installTask = context.Downloads.BeginTask(name, "game");
            context.Downloads.MarkTaskReady();

            var stepPrepare = context.Downloads.AddStep(Lang.T("String.Install.Step.Prepare"), installTask);
            activeStep = stepPrepare;
            StepBegin(stepPrepare);

            // 选了实例文件夹就整套装进去：版本 JSON、库、资源都落到那个文件夹。
            var folderPath = targetFolder is not null && !string.IsNullOrEmpty(targetFolder.Id)
                ? context.Folders.Resolve(targetFolder)
                : null;
            var previousDirectory = context.Paths.BeginGameDirectory(folderPath);
            try
            {
                var json = await context.ManifestService.FetchVersionJsonAsync(_entry);
                if (json is null)
                    throw new InvalidOperationException(Lang.T("String.Msg.Download.JsonFailed"));
                StepDone(stepPrepare, json.Id ?? _entry.Id);

                var stepVanilla = context.Downloads.AddStep(Lang.T("String.Install.Step.Vanilla"), installTask);
                activeStep = stepVanilla;
                StepBegin(stepVanilla);
                var items = await context.Installer.BuildInstallItemsAsync(json, IncludeAssetsCheck.IsChecked == true);
                if (items.Count > 0) await RunDownloadsAsync(items, installTask);
                StepDone(stepVanilla, Lang.F("String.Install.Step.FileCount", items.Count));

                var finalVersionId = _entry.Id;
                if (!isVanilla)
                {
                    // 版本列表还没拉回来时不能静默当成原版装：等它完成，仍为空就报错。
                    if (_loaderLoadTask is not null) await _loaderLoadTask;
                    if (LoaderVersionCombo.SelectedItem is null)
                        throw new InvalidOperationException(Lang.T("String.Install.NoLoaderVersion"));

                    var stepLoader = context.Downloads.AddStep(Lang.T("String.Install.Step.Loader"), installTask);
                    activeStep = stepLoader;
                    StepBegin(stepLoader);
                    StatusText.Text = Lang.F("String.Msg.Download.InstallingLoader", kind);
                    var installed = await InstallLoaderAsync(context, _entry.Id, kind);
                    if (installed is null)
                        throw new InvalidOperationException(Lang.T("String.Install.Step.LoaderFailed"));
                    finalVersionId = installed;
                    StepDone(stepLoader, installed);

                    // 加载器 profile 自带的 Maven 库（fabric-loader / sponge-mixin / asm）
                    // 不在原版清单里。只保存 profile JSON 而不下这些库，classpath 上
                    // 有路径、磁盘上却没有文件，JVM 会以 ClassNotFoundException 秒退。
                    var stepLibs = context.Downloads.AddStep(Lang.T("String.Install.Step.LoaderLibs"), installTask);
                    activeStep = stepLibs;
                    StepBegin(stepLibs);
                    var profile = Json.Load<VersionJson>(context.Paths.VersionJsonPath(finalVersionId));
                    var loaderItems = profile is null
                        ? new List<DownloadItem>()
                        : context.Installer.BuildLoaderLibraryItems(profile, json);
                    if (profile is null)
                        Log.Warn("Install", "Loader profile json missing: " + finalVersionId);
                    if (loaderItems.Count > 0)
                    {
                        StatusText.Text = Lang.T("String.Msg.Download.LoaderLibraries");
                        await RunDownloadsAsync(loaderItems, installTask);
                    }
                    StepDone(stepLibs, loaderItems.Count > 0
                        ? Lang.F("String.Install.Step.FileCount", loaderItems.Count)
                        : Lang.T("String.Install.Step.LibsSkipped"));
                }

                if (CreateInstanceCheck.IsChecked == true)
                {
                    var stepInstance = context.Downloads.AddStep(Lang.T("String.Install.Step.Instance"), installTask);
                    activeStep = stepInstance;
                    StepBegin(stepInstance);
                    // 查重只在同一文件夹内做：新文件夹里没有这个名字就不该被旧文件夹挡住。
                    var instance = context.Instances.Create(name, finalVersionId,
                        context.Settings.Paths.InstanceIsolation, targetFolder?.Id ?? "");
                    if (!isVanilla) instance.LoaderName = kind;
                    if (targetFolder is not null && !string.IsNullOrEmpty(targetFolder.Id))
                    {
                        instance.FolderId = targetFolder.Id;
                        context.Folders.EnsureLayout(targetFolder);
                    }
                    context.Settings.SelectedInstanceId = instance.Id;
                    context.Save();
                    StepDone(stepInstance, name);
                }

                var stepFinish = context.Downloads.AddStep(Lang.T("String.Install.Step.Finish"), installTask);
                activeStep = stepFinish;
                StepBegin(stepFinish);
                StatusText.Text = Lang.T("String.Install.Done");
                StepDone(stepFinish, "");
                context.Downloads.MarkFinished(installTask);
            }
            finally
            {
                context.Paths.EndGameDirectory(previousDirectory);
            }
        }
        catch (InvalidOperationException ex)
        {
            // 同一个文件夹里重名属于用户输入冲突，不是安装故障：
            // 不再往日志里丢一条 "Install failed" 加整段堆栈。
            Log.Warn("Install", "Install stopped: " + ex.Message);
            if (activeStep is not null) StepFail(activeStep, ex.Message);
            StatusText.Text = ex.Message;
            if (installTask is not null) context.Downloads.MarkFinished(installTask);
        }
        catch (Exception ex)
        {
            Log.Error("Install", "Install failed", ex);
            if (activeStep is not null) StepFail(activeStep, ex.Message);
            StatusText.Text = Lang.T("String.Msg.Download.InstallFailedTitle") + ex.Message;
            if (installTask is not null) context.Downloads.MarkFinished(installTask);
        }
        finally
        {
            InstallButton.IsEnabled = true;
        }
    }

    private static async Task RunDownloadsAsync(List<DownloadItem> items, DownloadTask task)
    {
        var context = LauncherHost.Context;
        if (context is null) return;
        // 不清空全局队列：并发装整合包时，清空会把对方正在下载的文件一起抹掉。
        context.Downloads.Enqueue(items, task);
        await context.Downloads.RunAsync();
    }

    private async Task<string?> InstallLoaderAsync(LauncherContext context, string mc, string kind)
    {
        var version = LoaderVersionCombo.SelectedItem?.ToString();
        if (string.IsNullOrEmpty(version)) return null;

        void Report(string text) => Dispatcher.UIThread.Post(() => StatusText.Text = text);

        switch (kind)
        {
            case "Fabric": return await context.Loaders.InstallFabricAsync(mc, version);
            case "Quilt": return await context.Loaders.InstallQuiltAsync(mc, version);
            case "Forge":
            case "NeoForge":
            {
                var java = context.Java.Detect().FirstOrDefault();
                if (java is null)
                {
                    StatusText.Text = Lang.T("String.Msg.Download.NeedJavaForge");
                    return null;
                }
                var progress = new Progress<string>(Report);
                return kind == "Forge"
                    ? await context.Loaders.InstallForgeAsync(mc, version, java.Path, progress)
                    : await context.Loaders.InstallNeoForgeAsync(mc, version, null, java.Path, progress);
            }
            case "OptiFine":
            {
                var java = context.Java.Detect().FirstOrDefault();
                if (java is null)
                {
                    StatusText.Text = Lang.T("String.Msg.Download.NeedJavaOptiFine");
                    return null;
                }
                var list = await context.Loaders.GetOptiFineVersionsAsync(mc);
                var target = list.FirstOrDefault(x => x.Patch == version);
                if (target is null) return null;
                var progress = new Progress<string>(Report);
                await context.Loaders.InstallOptiFineAsync(target, java.Path, progress);
                return mc;
            }
        }
        return null;
    }
}
