using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Download;
using LPML.Core.Game;
using LPML.Core.Game.Models;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版加载器安装向导：选游戏版本 → 选加载器类型与版本 → 安装 →
/// 补下加载器 profile 的 Maven 库 → 可选创建实例。全程走 Core 的 LoaderInstaller。
/// </summary>
public partial class LoaderInstallPage : UserControl
{
    private string? _mcVersion;
    private LoaderOption? _selected;
    private bool _installing;

    public LoaderInstallPage()
    {
        InitializeComponent();

        var context = LauncherHost.Context;
        var versions = context?.InstalledVersions() ?? new List<string>();
        VersionCombo.ItemsSource = versions;
        if (versions.Count > 0) VersionCombo.SelectedIndex = 0;
        else StatusText.Text = Lang.T("String.Download.NoVersionsHint");
    }

    private void VersionCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _mcVersion = VersionCombo.SelectedItem as string;
        if (_mcVersion is not null) _ = LoadLoaderVersionsAsync();
    }

    private void LoaderCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_mcVersion is not null) _ = LoadLoaderVersionsAsync();
    }

    private async Task LoadLoaderVersionsAsync()
    {
        var context = LauncherHost.Context;
        if (context is null || _mcVersion is null) return;
        if (LoaderCombo is null) return;

        StatusText.Text = Lang.T("String.ModDownload.LoadingVersions");
        try
        {
            var kind = (LoaderCombo.SelectedIndex + 1) switch
            {
                1 => "Fabric", 2 => "Quilt", 3 => "Forge", 4 => "NeoForge", _ => "OptiFine"
            };
            List<LoaderOption> options;
            switch (kind)
            {
                case "Fabric":
                    options = (await context.Loaders.GetFabricLoadersAsync(_mcVersion))
                        .Select(v => new LoaderOption(v.Version, v.Display, kind)).ToList();
                    break;
                case "Quilt":
                    options = (await context.Loaders.GetQuiltLoadersAsync())
                        .Select(v => new LoaderOption(v, v, kind)).ToList();
                    break;
                case "Forge":
                    options = (await context.Loaders.GetForgeVersionsAsync(_mcVersion))
                        .Select(v => new LoaderOption(v.Version, v.Display, kind)).ToList();
                    break;
                case "NeoForge":
                    options = (await context.Loaders.GetNeoForgeVersionsAsync(_mcVersion))
                        .Select(v => new LoaderOption(v.Version, v.Version, kind)).ToList();
                    break;
                default:
                    options = (await context.Loaders.GetOptiFineVersionsAsync(_mcVersion))
                        .Select(v => new LoaderOption(v.Patch, v.Display, kind)).ToList();
                    break;
            }

            LoaderVersionList.ItemsSource = options;
            StatusText.Text = options.Count == 0
                ? Lang.T("String.ModDownload.NoResults")
                : Lang.F("String.ModDownload.VersionCount", options.Count);
        }
        catch (Exception ex)
        {
            StatusText.Text = Lang.T("String.ModDownload.NoResults") + " " + ex.Message;
        }
    }

    private void LoaderVersionList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _selected = LoaderVersionList.SelectedItem as LoaderOption;
    }

    private async void Install_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_installing) return;
        var context = LauncherHost.Context;
        if (context is null || _mcVersion is null || _selected is null)
        {
            HintText.Text = Lang.T("String.ModDownload.NeedSelection");
            return;
        }

        _installing = true;
        HintText.Text = Lang.F("String.ModDownload.Downloading", _selected.Display);
        try
        {
            var progress = new Progress<string>(text => HintText.Text = text);
            string finalVersion;
            switch (_selected.Kind)
            {
                case "Fabric":
                    finalVersion = await context.Loaders.InstallFabricAsync(_mcVersion, _selected.Value);
                    break;
                case "Quilt":
                    finalVersion = await context.Loaders.InstallQuiltAsync(_mcVersion, _selected.Value);
                    break;
                case "Forge":
                case "NeoForge":
                    var java = context.Java.Detect().FirstOrDefault();
                    if (java is null)
                    {
                        HintText.Text = Lang.T("String.Msg.Download.NeedJavaForge");
                        return;
                    }
                    finalVersion = _selected.Kind == "Forge"
                        ? await context.Loaders.InstallForgeAsync(_mcVersion, _selected.Value, java.Path, progress)
                        : await context.Loaders.InstallNeoForgeAsync(_mcVersion, _selected.Value, null, java.Path, progress);
                    break;
                default:
                    var javaOpt = context.Java.Detect().FirstOrDefault();
                    if (javaOpt is null)
                    {
                        HintText.Text = Lang.T("String.Msg.Download.NeedJavaOptiFine");
                        return;
                    }
                    var list = await context.Loaders.GetOptiFineVersionsAsync(_mcVersion);
                    var target = list.FirstOrDefault(v => v.Patch == _selected.Value);
                    if (target is null)
                    {
                        HintText.Text = Lang.F("String.ModDownload.Failed", _selected.Display);
                        return;
                    }
                    await context.Loaders.InstallOptiFineAsync(target, javaOpt.Path, progress);
                    finalVersion = _mcVersion;
                    break;
            }

            // 加载器 profile 的 Maven 库不在原版清单里，必须单独下载，否则 classpath 缺件秒退
            var profile = Json.Load<VersionJson>(context.Paths.VersionJsonPath(finalVersion));
            var vanilla = Json.Load<VersionJson>(context.Paths.VersionJsonPath(_mcVersion));
            if (profile is not null && vanilla is not null)
            {
                var libs = context.Installer.BuildLoaderLibraryItems(profile, vanilla);
                if (libs.Count > 0)
                {
                    var task = context.Downloads.BeginTask(finalVersion, "loader");
                    context.Downloads.MarkTaskReady();
                    context.Downloads.Enqueue(libs, task);
                    await context.Downloads.RunAsync();
                    context.Downloads.MarkFinished(task);
                }
            }

            if (CreateInstanceCheck.IsChecked == true)
            {
                var instance = context.Instances.Create(finalVersion, finalVersion,
                    context.Settings.Paths.InstanceIsolation);
                instance.LoaderName = _selected.Kind;
                context.Settings.SelectedInstanceId = instance.Id;
            }
            context.Save();
            HintText.Text = Lang.F("String.ModDownload.Done", finalVersion);
        }
        catch (Exception ex)
        {
            HintText.Text = Lang.F("String.ModDownload.Failed", ex.Message);
            Log.Error("Loader", "Avalonia loader install failed", ex);
        }
        finally
        {
            _installing = false;
        }
    }

    /// <summary>统一承载各加载器类型的版本项：Value 用于安装，Display 用于显示。</summary>
    private sealed class LoaderOption
    {
        public string Value { get; }
        public string Display { get; }
        public string Kind { get; }
        public LoaderOption(string value, string display, string kind)
        {
            Value = value; Display = display; Kind = kind;
        }
    }
}
