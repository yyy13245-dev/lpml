using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Instances;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>Avalonia 版实例设置：接 GameInstance 的名称 / 备注 / 内存 / 隔离开关并保存。</summary>
public partial class InstanceSettingsPage : UserControl
{
    private GameInstance? _instance;

    public InstanceSettingsPage()
    {
        InitializeComponent();
        var instances = LauncherHost.Context?.Instances.Instances ?? new List<GameInstance>();
        InstanceCombo.ItemsSource = instances;
        if (instances.Count > 0) InstanceCombo.SelectedIndex = 0;
        else HintText.Text = Lang.T("String.Avalonia.NoInstanceHint");
    }

    private void InstanceCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _instance = InstanceCombo.SelectedItem as GameInstance;
        if (_instance is null) return;

        NameBox.Text = _instance.Name;
        NotesBox.Text = _instance.Notes ?? "";
        VersionText.Text = _instance.VersionId;
        AutoMemoryCheck.IsChecked = _instance.AutoMemoryOverride ?? true;
        MaxMemoryBox.Text = (_instance.MaxMemoryOverrideMb ?? 4096).ToString();
        MinMemoryBox.Text = (_instance.MinMemoryOverrideMb ?? 1024).ToString();
        IsolatedCheck.IsChecked = _instance.Isolated;
        HintText.Text = "";
    }

    private void Save_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        var context = LauncherHost.Context;
        if (context is null) return;

        _instance.Name = NameBox.Text?.Trim() is { Length: > 0 } n ? n : _instance.Name;
        _instance.Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim();
        _instance.AutoMemoryOverride = AutoMemoryCheck.IsChecked == true;
        if (int.TryParse(MaxMemoryBox.Text, out var max)) _instance.MaxMemoryOverrideMb = max;
        if (int.TryParse(MinMemoryBox.Text, out var min)) _instance.MinMemoryOverrideMb = min;
        _instance.Isolated = IsolatedCheck.IsChecked == true;

        context.Instances.Save();
        HintText.Text = Lang.T("String.Msg.InstanceSettings.IsolationApplied");
    }

    private void OpenDir_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        var context = LauncherHost.Context;
        if (context is null) return;
        var dir = context.Instances.InstanceDirectory(_instance);
        FileHelper.EnsureDirectory(dir);
        ShellHelper.OpenDirectory(dir);
    }
}
