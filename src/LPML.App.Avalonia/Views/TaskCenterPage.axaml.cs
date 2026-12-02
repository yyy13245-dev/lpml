using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Download;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>Avalonia 版任务中心：接 DownloadManager 的任务列表与进度事件。</summary>
public partial class TaskCenterPage : UserControl
{
    private DownloadManager? _downloads;

    public TaskCenterPage()
    {
        InitializeComponent();
        _downloads = LauncherHost.Context?.Downloads;
        Reload();

        if (_downloads is not null)
        {
            _downloads.ProgressChanged += OnProgress;
            _downloads.ItemChanged += OnItem;
            _downloads.Finished += OnProgress;
        }
        Unloaded += (_, _) => Detach();
    }

    private void Detach()
    {
        if (_downloads is null) return;
        _downloads.ProgressChanged -= OnProgress;
        _downloads.ItemChanged -= OnItem;
        _downloads.Finished -= OnProgress;
        _downloads = null;
    }

    private void Reload()
    {
        var tasks = _downloads?.Tasks ?? new List<DownloadTask>();
        TaskList.ItemsSource = tasks.Select(t => new TaskRow(t)).ToList();
        if (_downloads is not null)
            UpdateStatus(new DownloadAggregate
            {
                Total = _downloads.Items.Count,
                Completed = _downloads.Items.Count(i => i.Status == DownloadStatus.Completed),
                Failed = _downloads.Items.Count(i => i.Status == DownloadStatus.Failed)
            });
    }

    private void OnProgress(object? sender, DownloadAggregate e)
        => Dispatcher.UIThread.Post(() => UpdateStatus(e));

    private void OnItem(object? sender, DownloadItem e)
        => Dispatcher.UIThread.Post(Reload);

    private void UpdateStatus(DownloadAggregate e)
    {
        var pct = e.Total > 0 ? (e.Completed + e.ActiveProgress) / e.Total : 0;
        Progress.Value = Math.Clamp(pct, 0, 1);
        StatusText.Text = Lang.F("String.Download.FilteredVersionCount", e.Total, e.Completed);
        SpeedText.Text = e.BytesPerSecond > 0
            ? FileHelper.HumanSize((long)e.BytesPerSecond) + "/s"
            : "";
    }

    private void Pause_OnClick(object? sender, RoutedEventArgs e) => _downloads?.Pause();

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        _downloads?.CancelAll();
        Reload();
    }

    private void Clear_OnClick(object? sender, RoutedEventArgs e)
    {
        _downloads?.ClearFinishedTasks();
        Reload();
    }

    private sealed class TaskRow
    {
        public DownloadTask Entry { get; }
        public TaskRow(DownloadTask entry) { Entry = entry; }
        public string Title => Entry.Title;
        public string Kind => Entry.Kind;
        public string StartedText => Entry.StartedAt.ToString("HH:mm:ss");
    }
}
