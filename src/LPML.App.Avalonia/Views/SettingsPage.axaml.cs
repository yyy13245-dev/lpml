using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Config;

namespace LPML.App.Avalonia.Views;

public partial class SettingsPage : UserControl
{
    private bool _initializing = true;

    public SettingsPage()
    {
        InitializeComponent();
        LoadValues();

        var variant = Application.Current?.RequestedThemeVariant;
        ThemeSystem.IsChecked = variant is null || variant == ThemeVariant.Default;
        ThemeLight.IsChecked = variant == ThemeVariant.Light;
        ThemeDark.IsChecked = variant == ThemeVariant.Dark;
        _initializing = false;
    }

    private void LoadValues()
    {
        VersionText.Text = LPML.Core.BuildInfo.Version;
        RootText.Text = LauncherHost.Context?.Paths.RootDirectory
                        ?? LauncherHost.Error
                        ?? "—";

        var totalMb = LPML.Core.SystemMemory.TotalPhysicalMb;
        MemoryText.Text = totalMb > 0
            ? $"{totalMb} MB ({totalMb / 1024} GB)"
            : "—";

        var settings = LauncherHost.Context?.Settings;
        if (settings is null) return;
        MirrorCombo.SelectedIndex = settings.Mirror.Default switch
        {
            MirrorKind.Official => 0,
            MirrorKind.FastMCMirror => 2,
            _ => 1
        };
        ConcurrentBox.Text = settings.Download.MaxConcurrentTasks.ToString();
        AutoFastestCheck.IsChecked = settings.Mirror.AutoSelectFastest;
    }

    /// <summary>保存下载相关设置：镜像源 / 并发数 / 自动测速，写入与 WPF 版同一份配置。</summary>
    private void SaveSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = LauncherHost.Context;
        if (context is null)
        {
            SettingsHint.Text = LauncherHost.Error ?? "—";
            return;
        }

        context.Settings.Mirror.Default = MirrorCombo.SelectedIndex switch
        {
            0 => MirrorKind.Official,
            2 => MirrorKind.FastMCMirror,
            _ => MirrorKind.BMCLAPI
        };
        if (int.TryParse(ConcurrentBox.Text, out var concurrent))
            context.Settings.Download.MaxConcurrentTasks = Math.Clamp(concurrent, 1, 128);
        context.Settings.Mirror.AutoSelectFastest = AutoFastestCheck.IsChecked == true;
        context.Save();
        SettingsHint.Text = Lang.T("String.Avalonia.SettingsSaved");
    }

    /// <summary>
    /// 切主题。三套色板都在 Styles/Theme.axaml 的 ThemeDictionaries 里，
    /// 这里只改 Application.RequestedThemeVariant，所有 DynamicResource 会跟着换。
    /// </summary>
    private void OnThemeChanged(object? sender, RoutedEventArgs e)
    {
        if (_initializing || Application.Current is null) return;

        Application.Current.RequestedThemeVariant =
            ReferenceEquals(sender, ThemeDark) ? ThemeVariant.Dark :
            ReferenceEquals(sender, ThemeLight) ? ThemeVariant.Light :
            ThemeVariant.Default;
    }
}
