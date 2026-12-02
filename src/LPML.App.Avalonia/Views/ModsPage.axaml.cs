using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Instances;
using LPML.Core.Mods;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版模组页：接 ModManager 的真实扫描 / 启停 / 删除，
/// 布局与操作与 WPF 版对应（选实例 → 列出 mods → 切换 / 删除 / 打开目录）。
/// </summary>
public partial class ModsPage : UserControl
{
    private GameInstance? _instance;

    public ModsPage()
    {
        InitializeComponent();
        LoadInstances();
    }

    private void LoadInstances()
    {
        var context = LauncherHost.Context;
        var instances = context?.InstancesInCurrentFolder() ?? new List<GameInstance>();

        InstanceCombo.ItemsSource = instances;
        var selected = context?.Settings.SelectedInstanceId is { } id
            ? instances.FirstOrDefault(i => i.Id == id)
            : null;
        InstanceCombo.SelectedItem = selected ?? instances.FirstOrDefault();
        if (instances.Count == 0)
        {
            ModsDirText.Text = Lang.T("String.Msg.Mod.NeedInstance");
            SummaryText.Text = "";
        }
    }

    private void InstanceCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _instance = InstanceCombo.SelectedItem as GameInstance;
        Reload();
    }

    private void Reload_OnClick(object? sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        if (_instance is null)
        {
            ModList.ItemsSource = null;
            ModsDirText.Text = Lang.T("String.Msg.Mod.NeedInstance");
            SummaryText.Text = "";
            return;
        }

        var context = LauncherHost.Context;
        if (context is null) return;

        var directory = context.ModsDirectoryFor(_instance);
        ModsDirText.Text = directory;
        var mods = ModManager.Scan(directory);
        ModList.ItemsSource = mods.Select(m => new ModRow(m)).ToList();
        SummaryText.Text = Lang.F("String.Msg.Mod.Summary", mods.Count,
            mods.Count(m => m.Enabled), mods.Count(m => !m.Enabled));
    }

    private void ModToggle_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: ModInfo mod }) return;
        var enabled = mod.Enabled;
        if (ModManager.SetEnabled(mod, !enabled)) Reload();
    }

    private async void DeleteMod_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModInfo mod }) return;

        var confirmed = await ConfirmWindow.Ask(
            Lang.T("String.Mod.Delete"),
            Lang.F("String.Msg.Mod.ConfirmDelete", mod.DisplayName),
            this);
        if (!confirmed) return;

        if (ModManager.Delete(mod)) Reload();
    }

    private void OpenDir_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        var context = LauncherHost.Context;
        if (context is null) return;
        var directory = context.ModsDirectoryFor(_instance);
        FileHelper.EnsureDirectory(directory);
        ShellHelper.OpenDirectory(directory);
    }

    /// <summary>列表行：包一层给 XAML 提供拼好的摘要文本，条目本身仍是 ModInfo。</summary>
    private sealed class ModRow
    {
        public ModInfo Entry { get; }
        public ModRow(ModInfo entry) { Entry = entry; }

        public bool Enabled => Entry.Enabled;
        public string DisplayName => Entry.DisplayName;
        public string Description => Entry.Description;
        public string SummaryText => $"{Entry.Loader} · {Entry.Version} · {Entry.SizeText}";
    }
}
