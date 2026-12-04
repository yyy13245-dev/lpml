using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Instances;
using LPML.Core.Mods;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 模组页：接 ModManager 的真实扫描 / 启停 / 删除，
/// 与 WPF 版一致还有添加本地模组、跳转下载模组页、右键删除和多选批量操作。
/// </summary>
public partial class ModsPage : UserControl
{
    private List<ModRow> _rows = new();
    private bool _multiSelect;
    private bool _suppressSelectEvents;
    private bool _loading;

    private static LauncherContext? Context => LauncherHost.Context;

    public ModsPage()
    {
        InitializeComponent();
        InstanceCombo.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            ExitMultiSelect();
            Reload();
        };

        // 右键先选中当前行，右键菜单才有意义（Avalonia 不会自动选中）
        ModList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(ModList).Properties.IsRightButtonPressed) return;
            if (e.Source is not Control source) return;
            if (source.FindAncestorOfType<ListBoxItem>() is { } item) ModList.SelectedItem = item.DataContext;
        }, RoutingStrategies.Tunnel);

        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        var context = Context;
        if (context is null) return;

        _loading = true;
        try
        {
            // 同一个 List 引用不会触发 ComboBox 刷新，新实例就一直看不到
            var instances = context.InstancesInCurrentFolder();
            InstanceCombo.ItemsSource = null;
            InstanceCombo.ItemsSource = instances;
            var selected = context.Instances.Find(context.Settings.SelectedInstanceId)
                           ?? instances.FirstOrDefault();
            InstanceCombo.SelectedItem = selected;
        }
        finally { _loading = false; }

        Reload();
    }

    private void Reload()
    {
        var context = Context;
        if (context is null) return;
        if (InstanceCombo.SelectedItem is not GameInstance instance)
        {
            ModList.ItemsSource = null;
            _rows = new List<ModRow>();
            ModsDirText.Text = "";
            SummaryText.Text = Lang.T("String.Msg.Mod.NeedInstance");
            return;
        }

        var directory = context.ModsDirectoryFor(instance);
        FileHelper.EnsureDirectory(directory);
        ModsDirText.Text = directory;

        _loading = true;
        try
        {
            var mods = ModManager.Scan(directory);
            _rows = mods.Select(m => new ModRow(m)).ToList();
            ModList.ItemsSource = _rows;
            SummaryText.Text = Lang.F("String.Msg.Mod.Summary", _rows.Count,
                _rows.Count(m => m.Entry.Enabled), _rows.Count(m => !m.Entry.Enabled));
        }
        finally { _loading = false; }

        UpdateMultiBar();
    }

    /// <summary>跳到下载模组页，并预选当前这个实例（进页面后仍可改选别的实例）。</summary>
    private void DownloadMods_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not MainWindow window) return;
        window.OpenModDownloadFor(InstanceCombo.SelectedItem as GameInstance);
    }

    private void Refresh_OnClick(object? sender, RoutedEventArgs e)
    {
        ExitMultiSelect();
        Reload();
    }

    private void ModToggle_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is not CheckBox { Tag: ModInfo mod }) return;
        if (ModManager.SetEnabled(mod, !mod.Enabled)) Reload();
    }

    private async void AddMod_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || InstanceCombo.SelectedItem is not GameInstance instance) return;

        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Lang.T("String.Msg.Mod.Pick"),
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(Lang.T("String.Msg.Mod.Filter"))
                {
                    Patterns = new[] { "*.jar", "*.jar.disabled", "*.zip" }
                }
            }
        });
        if (files.Count == 0) return;

        var directory = context.ModsDirectoryFor(instance);
        FileHelper.EnsureDirectory(directory);
        foreach (var file in files)
        {
            var path = file.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) continue;
            try { File.Copy(path, Path.Combine(directory, Path.GetFileName(path)), true); }
            catch (IOException ex) { Log.Warn("Mods", Lang.T("String.Msg.Mod.CopyFailed") + ex.Message); }
        }
        Reload();
    }

    private async void DeleteMod_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModInfo mod }) return;
        await DeleteOneAsync(mod);
    }

    private async Task DeleteOneAsync(ModInfo mod)
    {
        if (!await Notice.AskAsync(Lang.F("String.Msg.Mod.ConfirmDelete", mod.DisplayName))) return;
        ModManager.Delete(mod);
        ExitMultiSelect();
        Reload();
    }

    private void OpenDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        if (context is null || InstanceCombo.SelectedItem is not GameInstance instance) return;
        var directory = context.ModsDirectoryFor(instance);
        FileHelper.EnsureDirectory(directory);
        ShellHelper.OpenDirectory(directory);
    }

    // ── 多选 ───────────────────────────────────────────────
    private void ModSelect_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressSelectEvents || _loading) return;
        _multiSelect = true;
        MultiBar.IsVisible = true;
        UpdateMultiBar();
    }

    private void EnterMultiSelectSilently()
    {
        _multiSelect = true;
        MultiBar.IsVisible = true;
    }

    private void ExitMultiSelect()
    {
        _suppressSelectEvents = true;
        foreach (var row in _rows) row.IsSelected = false;
        _suppressSelectEvents = false;
        _multiSelect = false;
        MultiBar.IsVisible = false;
        UpdateSelectAllButton();
    }

    private void UpdateMultiBar()
    {
        if (!_multiSelect) return;
        MultiCountText.Text = Lang.F("String.Mod.SelectedCount", _rows.Count(m => m.IsSelected));
        UpdateSelectAllButton();
    }

    private void UpdateSelectAllButton()
    {
        var all = _rows.Count > 0 && _rows.All(m => m.IsSelected);
        SelectAllButton.Content = Lang.T(all ? "String.Mod.UnselectAll" : "String.Mod.SelectAll");
    }

    private void SelectAll_OnClick(object? sender, RoutedEventArgs e)
    {
        var all = _rows.Count > 0 && _rows.All(m => m.IsSelected);
        _suppressSelectEvents = true;
        foreach (var row in _rows) row.IsSelected = !all;
        _suppressSelectEvents = false;
        EnterMultiSelectSilently();
        UpdateMultiBar();
    }

    private void CancelMulti_OnClick(object? sender, RoutedEventArgs e) => ExitMultiSelect();

    private void BatchEnable_OnClick(object? sender, RoutedEventArgs e) => SetEnabledForSelected(true);

    private void BatchDisable_OnClick(object? sender, RoutedEventArgs e) => SetEnabledForSelected(false);

    private void SetEnabledForSelected(bool enabled)
    {
        var picked = _rows.Where(m => m.IsSelected).ToList();
        if (picked.Count == 0) { Notice.Info(Lang.T("String.Mod.NothingSelected")); return; }
        foreach (var row in picked) ModManager.SetEnabled(row.Entry, enabled);
        ExitMultiSelect();
        Reload();
    }

    private async void BatchDelete_OnClick(object? sender, RoutedEventArgs e)
    {
        var picked = _rows.Where(m => m.IsSelected).ToList();
        if (picked.Count == 0) { Notice.Info(Lang.T("String.Mod.NothingSelected")); return; }
        if (!await Notice.AskAsync(Lang.F("String.Mod.ConfirmBatchDelete", picked.Count))) return;
        foreach (var row in picked) ModManager.Delete(row.Entry);
        ExitMultiSelect();
        Reload();
    }

    // ── 右键菜单 ───────────────────────────────────────────
    private async void ContextDelete_OnClick(object? sender, RoutedEventArgs e)
    {
        ContextDeleteItem.Header = Lang.T("String.Mod.ContextDelete");
        if (ModList.SelectedItem is not ModRow row) return;
        await DeleteOneAsync(row.Entry);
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

        /// <summary>批量勾选状态直接代理到 ModInfo，避免两处各存一份。</summary>
        public bool IsSelected
        {
            get => Entry.IsSelected;
            set => Entry.IsSelected = value;
        }
    }
}
