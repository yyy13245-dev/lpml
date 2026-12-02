using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.Core;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// Avalonia 版日志页：接 Log.Service 的真实快照与实时事件，
/// 操作与 WPF 版一一对应（刷新 / 清空 / 导出 / 打开目录）。
/// </summary>
public partial class LogPage : UserControl
{
    public LogPage()
    {
        InitializeComponent();
        Refresh();
        Log.Service.EntryAdded += OnEntryAdded;
        Unloaded += (_, _) => Log.Service.EntryAdded -= OnEntryAdded;
    }

    private void OnEntryAdded(object? sender, LogEntry entry)
    {
        // 日志事件可能来自后台线程，切回 UI 线程再改控件
        Dispatcher.UIThread.Post(() =>
        {
            if (LogBox is null) return;
            LogBox.Text += entry + Environment.NewLine;
            LogBox.CaretIndex = LogBox.Text?.Length ?? 0;
            UpdateCount();
        });
    }

    public void Refresh()
    {
        if (LogBox is null) return;
        var entries = Log.Service.Snapshot();
        LogBox.Text = string.Join(Environment.NewLine, entries.Select(e => e.ToString()));
        LogBox.CaretIndex = LogBox.Text?.Length ?? 0;
        UpdateCount();
    }

    private void UpdateCount()
        => CountText.Text = Lang.F("String.Msg.Log.EntryCount", Log.Service.Snapshot().Count);

    private void Reload_OnClick(object? sender, RoutedEventArgs e) => Refresh();

    private void Clear_OnClick(object? sender, RoutedEventArgs e)
    {
        Log.Service.Clear();
        Refresh();
    }

    private async void Export_OnClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = "lpml-export.log",
            DefaultExtension = "log"
        });
        if (file is null) return;

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream, FileLogSink.LogEncoding);
            await writer.WriteAsync(Log.Service.ExportText());
        }
        catch (Exception ex)
        {
            Log.Warn("Logs", Lang.T("String.Log.Export") + ": " + ex.Message);
        }
    }

    private void OpenDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var root = AppContext.BaseDirectory;
        try
        {
            var context = Services.LauncherHost.Context;
            if (!string.IsNullOrWhiteSpace(context?.Paths.LogDirectory))
                root = context.Paths.LogDirectory;
        }
        catch (Exception) { /* 上下文没好就用程序目录 */ }
        ShellHelper.OpenDirectory(root);
    }
}
