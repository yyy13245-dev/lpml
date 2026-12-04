using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Modrinth;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 整合包安装：选 MC 版本 → 选整合包版本 → 选加载器 → 下载本体、
/// 解包 overrides、补装原版 JSON / 库、下载模组，全部归到同一个任务卡。
/// 与 WPF 版同一套流程。
/// </summary>
public partial class ModpackInstallPage : UserControl
{
    private readonly MainWindow? _host;
    private readonly ModrinthProject _project;
    private List<ModrinthVersion> _versions = new();
    private List<string> _gameVersions = new();
    private bool _ready;

    private LauncherContext? Context => LauncherHost.Context;

    public ModpackInstallPage(MainWindow? host, ModrinthProject project)
    {
        _host = host;
        _project = project;
        InitializeComponent();
        _ready = true;

        PackTitle.Text = project.Title ?? project.Slug ?? "";
        PackMeta.Text = project.Description ?? "";
        NameBox.Text = project.Title ?? project.Slug ?? "";

        NameBox.TextChanged += (_, _) =>
        {
            if (!_ready) return;
            var context = Context;
            if (context is null) return;
            NameWarning.Text = context.Instances.NameExists(NameBox.Text ?? "", context.CurrentFolderId)
                ? Lang.T("String.Modpack.NameDuplicate")
                : "";
        };
        GameVersionCombo.SelectionChanged += (_, _) => FilterByGameVersion();
        VersionList.SelectionChanged += (_, _) => RefreshLoaders();

        _ = LoadVersionsAsync();
    }

    private async Task LoadVersionsAsync()
    {
        var context = Context;
        if (context is null) return;
        try
        {
            StatusText.Text = Lang.T("String.Download.SearchingPack");
            _versions = await context.Modrinth.GetVersionsAsync(_project.Slug ?? _project.Title ?? "");
            if (_versions.Count == 0)
            {
                StatusText.Text = Lang.T("String.Download.NoPackVersion");
                return;
            }

            _gameVersions = _versions
                .SelectMany(v => v.GameVersions ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(x => x, StringComparer.Ordinal)
                .ToList();

            GameVersionCombo.ItemsSource = _gameVersions;
            if (_gameVersions.Count > 0)
            {
                GameVersionCombo.SelectedIndex = 0;
                StatusText.Text = "";
            }
            else
            {
                VersionList.ItemsSource = _versions;
                VersionList.SelectedIndex = 0;
                StatusText.Text = "";
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Modrinth", "Load modpack versions failed: " + ex.Message);
            StatusText.Text = Lang.T("String.Download.PackSearchFailed") + ex.Message;
        }
    }

    private void FilterByGameVersion()
    {
        if (!_ready) return;
        if (GameVersionCombo.SelectedItem is not string gameVersion) return;

        var matched = _versions
            .Where(v => v.GameVersions?.Any(g => string.Equals(g, gameVersion, StringComparison.Ordinal)) == true)
            .ToList();
        VersionList.ItemsSource = matched;
        if (matched.Count > 0) VersionList.SelectedIndex = 0;
    }

    /// <summary>选版本后刷新该版本作者声明支持的加载器。</summary>
    private void RefreshLoaders()
    {
        if (!_ready || LoaderCombo is null) return;
        var loaders = (VersionList.SelectedItem as ModrinthVersion)?.Loaders ?? new List<string>();
        LoaderCombo.ItemsSource = loaders;
        if (loaders.Count > 0)
        {
            LoaderCombo.SelectedIndex = 0;
            LoaderHintText.Text = Lang.F("String.Modpack.LoaderFromAuthor", loaders.Count);
        }
        else
        {
            LoaderHintText.Text = Lang.T("String.Modpack.NoLoader");
        }
    }

    private void Back_OnClick(object? sender, RoutedEventArgs e) => _host?.NavigateTo("download");

    private async void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null) return;
        var name = (NameBox.Text ?? "").Trim();

        if (context.Instances.NameExists(name, context.CurrentFolderId))
        {
            Notice.Warn(Lang.T("String.Modpack.NameDuplicate"));
            return;
        }

        if (VersionList.SelectedItem is not ModrinthVersion version)
        {
            Notice.Info(Lang.T("String.Modpack.NeedVersion"));
            return;
        }

        try
        {
            ConfirmButton.IsEnabled = false;
            StatusText.Text = Lang.F("String.Download.PackPreparing", _project.Title);

            var created = context.Instances.Create(name, "", isolated: true,
                duplicateScopeFolderId: context.CurrentFolderId);
            var targetDirectory = context.Instances.InstanceDirectory(created);

            var packTask = context.Downloads.BeginTask(name, "modpack");
            context.Downloads.MarkTaskReady();
            var item = context.Modrinth.ToDownloadItem(version, ModrinthProjectType.Modpack, targetDirectory, name);
            item.Section = DownloadSections.PackContent;

            var packStep = context.Downloads.AddStep(Lang.T("String.Task.StepDownloadPack"), packTask);
            if (packStep is not null) { packStep.Status = TaskStepStatus.Running; packStep.Detail = item.Name; }
            StatusText.Text = Lang.F("String.Download.PackDownloading", _project.Title);
            await context.Downloads.RunWithAsync(new[] { item }, packTask);
            if (packStep is not null)
            {
                packStep.Status = TaskStepStatus.Done;
                packStep.Detail = Lang.F("String.Task.StepFileCount", 1);
            }

            var filePath = item.Destination;
            if (!File.Exists(filePath))
            {
                StatusText.Text = Lang.T("String.Download.PackDownloadFailed");
                return;
            }

            var prepared = await context.Modpacks.PrepareAsync(filePath, targetDirectory);

            var gameVersion = GameVersionCombo.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(gameVersion)) gameVersion = prepared.GameVersion;
            if (string.IsNullOrWhiteSpace(gameVersion) && version.GameVersions is { Count: > 0 })
                gameVersion = version.GameVersions.FirstOrDefault(g => !string.IsNullOrWhiteSpace(g));
            if (!string.IsNullOrWhiteSpace(gameVersion))
                created.VersionId = gameVersion!;

            if (!string.IsNullOrWhiteSpace(gameVersion))
                await InstallVanillaBaseAsync(context, created, gameVersion!, packTask);

            if (LoaderCombo.SelectedItem is string loader && !string.IsNullOrWhiteSpace(loader))
                created.LoaderName = loader;

            var extractStep = context.Downloads.AddStep(Lang.T("String.Task.StepExtract"), packTask);
            if (extractStep is not null)
            {
                extractStep.Status = TaskStepStatus.Running;
                extractStep.Detail = Lang.F("String.Task.StepFileCount", prepared.Extractions.Count);
            }
            context.Modpacks.Extract(filePath, prepared.Extractions, targetDirectory);
            if (extractStep is not null) extractStep.Status = TaskStepStatus.Done;

            if (prepared.Downloads.Count > 0)
            {
                foreach (var mod in prepared.Downloads) mod.Section = DownloadSections.PackContent;
                var modsStep = context.Downloads.AddStep(Lang.T("String.Task.StepDownloadMods"), packTask);
                if (modsStep is not null)
                {
                    modsStep.Status = TaskStepStatus.Running;
                    modsStep.Detail = Lang.F("String.Task.StepFileCount", prepared.Downloads.Count);
                }
                StatusText.Text = Lang.F("String.Download.PackFetchingFiles", prepared.Downloads.Count);
                await context.Downloads.RunWithAsync(prepared.Downloads, packTask);
                if (modsStep is not null) modsStep.Status = TaskStepStatus.Done;
            }

            context.Instances.Save();
            context.Downloads.MarkFinished(packTask);
            StatusText.Text = Lang.F("String.Download.PackDone", _project.Title, created.Name);
        }
        catch (InvalidOperationException ex)
        {
            Log.Warn("Modpack", "Create instance failed: " + ex.Message);
            Notice.Warn(ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error("Modpack", "Install modpack failed", ex);
            StatusText.Text = Lang.T("String.Download.PackInstallFailed") + ex.Message;
        }
        finally
        {
            ConfirmButton.IsEnabled = true;
        }
    }

    /// <summary>装整合包所需的原版 MC：版本 JSON、客户端 jar、依赖库都从版本清单单独装。</summary>
    private async Task InstallVanillaBaseAsync(LauncherContext context, LPML.Core.Instances.GameInstance instance,
        string gameVersion, DownloadTask packTask)
    {
        var step = context.Downloads.AddStep(Lang.T("String.Task.StepVanilla"), packTask);
        try
        {
            if (step is not null) step.Status = TaskStepStatus.Running;

            var manifest = await context.ManifestService.GetManifestAsync();
            var entry = manifest?.Versions.FirstOrDefault(
                v => string.Equals(v.Id, gameVersion, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                Log.Warn("Modpack", "版本清单里找不到 " + gameVersion + "，跳过原版安装");
                if (step is not null)
                {
                    step.Status = TaskStepStatus.Done;
                    step.Detail = Lang.T("String.Task.StepSkipped");
                }
                return;
            }

            var previous = context.Paths.BeginGameDirectory(context.SharedGameDirectoryFor(instance));
            try
            {
                var json = await context.ManifestService.FetchVersionJsonAsync(entry);
                if (json is null)
                {
                    Log.Warn("Modpack", "获取 " + gameVersion + " 版本 JSON 失败");
                    if (step is not null) step.Status = TaskStepStatus.Failed;
                    return;
                }

                if (step is not null) step.Detail = Lang.F("String.Task.StepPreparing", gameVersion);

                var items = await context.Installer.BuildInstallItemsAsync(json, true);
                if (items.Count > 0)
                {
                    EventHandler<DownloadAggregate>? onProgress = null;
                    if (step is not null)
                    {
                        onProgress = (_, agg) => step.Detail =
                            Lang.F("String.Task.StepVanillaProgress", gameVersion, agg.Completed, agg.Total);
                        context.Downloads.ProgressChanged += onProgress;
                    }

                    try
                    {
                        StatusText.Text = Lang.F("String.Download.VanillaForPack", gameVersion, items.Count);
                        await context.Downloads.RunItemsAsync(items, packTask);
                    }
                    finally
                    {
                        if (onProgress is not null) context.Downloads.ProgressChanged -= onProgress;
                    }
                }

                if (step is not null)
                {
                    step.Status = TaskStepStatus.Done;
                    step.Detail = Lang.F("String.Task.StepVanillaDone", gameVersion, items.Count);
                }
            }
            finally
            {
                context.Paths.EndGameDirectory(previous);
            }
        }
        catch (OperationCanceledException)
        {
            Log.Info("Modpack", "原版安装已取消");
            if (step is not null)
            {
                step.Status = TaskStepStatus.Pending;
                step.Detail = Lang.T("String.Task.StepCancelled");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Modpack", "Install vanilla base failed", ex);
            if (step is not null)
            {
                step.Status = TaskStepStatus.Failed;
                step.Detail = ex.Message;
            }
        }
    }
}
