using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Instances;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 实例页：左侧是当前文件夹的实例列表与复制 / 删除 / 打开目录，
/// 右侧是进入完整实例设置的入口。选中即写入「当前实例」，与 WPF 版一致。
/// </summary>
public partial class InstancesPage : UserControl
{
    private static LauncherContext? Context => LauncherHost.Context;

    public InstancesPage()
    {
        InitializeComponent();
        InstanceList.SelectionChanged += (_, _) =>
        {
            // 选中即写入「当前实例」，开始游戏页与设置页都用这一份
            if (Current is not null && Context is not null)
                Context.Settings.SelectedInstanceId = Current.Id;
        };
        InstanceList.DoubleTapped += (_, _) => OpenInstanceSettings();
        Loaded += (_, _) => Refresh();
    }

    private GameInstance? Current => InstanceList.SelectedItem as InstanceRow is { } row
        ? row.Instance
        : InstanceList.SelectedItem as GameInstance;

    public void Refresh()
    {
        var context = Context;
        if (context is null) return;

        var rows = context.InstancesInCurrentFolder().Select(i => new InstanceRow(i)).ToList();
        InstanceList.ItemsSource = rows;

        if (rows.Count > 0 && InstanceList.SelectedIndex < 0)
            InstanceList.SelectedIndex = 0;
    }

    private void OpenSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Current is null)
        {
            Notice.Info(Lang.T("String.Msg.Instance.SelectFirst"));
            return;
        }
        OpenInstanceSettings();
    }

    private void OpenInstanceSettings()
    {
        var context = Context;
        var instance = Current;
        if (context is null || instance is null) return;
        // 双击与侧栏「实例设置」走同一入口，避免一个显示单实例、一个显示全局
        if (TopLevel.GetTopLevel(this) is MainWindow window) window.ShowInstanceSettings(instance);
    }

    private void Clone_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var instance = Current;
        if (context is null || instance is null) return;
        var copy = context.Instances.Clone(instance);
        Refresh();
        if (InstanceList.ItemsSource is IEnumerable<InstanceRow> rows)
        {
            var target = rows.FirstOrDefault(r => ReferenceEquals(r.Instance, copy));
            if (target is not null) InstanceList.SelectedItem = target;
        }
    }

    private async void Delete_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var instance = Current;
        if (context is null || instance is null) return;
        if (!await Notice.AskAsync(Lang.F("String.Msg.Instance.ConfirmDelete", instance.Name))) return;
        context.Instances.Delete(instance, true);
        Refresh();
    }

    private void OpenDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var context = Context;
        var instance = Current;
        if (context is null || instance is null) return;
        var path = context.Instances.InstanceDirectory(instance);
        try
        {
            LPML.Core.Utils.ShellHelper.OpenDirectory(path);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Warn("UI", Lang.T("String.Msg.Common.OpenDirFailed") + ex.Message);
        }
    }

    /// <summary>列表行：把 WPF 里靠多个 Run 拼的版本行算成一个属性，模板更简单。</summary>
    private sealed class InstanceRow
    {
        public GameInstance Instance { get; }
        public InstanceRow(GameInstance instance) { Instance = instance; }
        public string Name => Instance.Name ?? "";
        public string VersionLine => (Instance.VersionId ?? "") + " · " + (Instance.LoadersText ?? "");
        public string PlayTimeText => Instance.PlayTimeText ?? "";
    }
}
