using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Download;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 任务中心（主窗口右侧面板）：任务列表 + 选中任务的步骤与逐文件进度，
/// 支持暂停 / 继续 / 取消 / 清理，以及失败项的重试与重新下载。与 WPF 版同一套能力。
/// </summary>
public partial class TaskCenterPage : UserControl
{
    private DownloadManager? _downloads;
    private bool _refreshQueued;
    private string? _selectedTaskId;

    public TaskCenterPage()
    {
        InitializeComponent();

        TaskList.SelectionChanged += (_, _) =>
        {
            if (TaskList.SelectedItem is TaskRow row) _selectedTaskId = row.Task.Id;
            ShowDetail();
        };

        Attach();
        Reload();
        Unloaded += (_, _) => Detach();
    }

    private void Attach()
    {
        _downloads = LauncherHost.Context?.Downloads;
        if (_downloads is null) return;
        _downloads.ProgressChanged += OnDownloadEvent;
        _downloads.ItemChanged += OnItemChanged;
        _downloads.Finished += OnDownloadEvent;
    }

    private void Detach()
    {
        if (_downloads is null) return;
        _downloads.ProgressChanged -= OnDownloadEvent;
        _downloads.ItemChanged -= OnItemChanged;
        _downloads.Finished -= OnDownloadEvent;
        _downloads = null;
    }

    private void OnItemChanged(object? sender, DownloadItem e) => QueueRefresh();

    private void OnDownloadEvent(object? sender, object e) => QueueRefresh();

    /// <summary>下载线程每秒会推很多次事件，合并成一次界面刷新。</summary>
    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            Reload();
        });
    }

    /// <summary>供主窗口任务按钮展开时强制刷新。</summary>
    public void Refresh() => Reload();

    private void Reload()
    {
        var tasks = _downloads?.Tasks?.ToList() ?? new List<DownloadTask>();

        var rows = tasks.Select(t => new TaskRow(t)).ToList();
        TaskList.ItemsSource = rows;

        var keep = rows.FirstOrDefault(r => r.Task.Id == _selectedTaskId)
                   ?? rows.FirstOrDefault(r => !r.Task.Finished)
                   ?? rows.FirstOrDefault();
        if (keep is not null && !ReferenceEquals(TaskList.SelectedItem, keep))
        {
            TaskList.SelectedItem = keep;
        }
        _selectedTaskId = keep?.Task.Id;

        var hasRunning = tasks.Any(t => t.Items.Any(i => i.IsActive));
        PauseButton.IsEnabled = hasRunning;
        ResumeButton.IsEnabled = !hasRunning;
        ShowDetail();
    }

    private TaskRow? Current => TaskList.SelectedItem as TaskRow;

    private void ShowDetail()
    {
        var row = Current;
        if (row is null)
        {
            DetailTitle.Text = Lang.T("String.Task.Title");
            DetailSummary.Text = "—";
            DetailPercent.Text = "";
            DetailBar.Value = 0;
            StepLabel.IsVisible = false;
            FileLabel.IsVisible = false;
            StepHost.ItemsSource = null;
            FileHost.ItemsSource = null;
            return;
        }

        var task = row.Task;
        DetailTitle.Text = task.Title;
        DetailSummary.Text = task.Summary;
        var progress = Math.Clamp(task.Progress, 0, 1);
        DetailBar.Value = progress;
        DetailPercent.Text = (progress * 100).ToString("0") + "%";

        var steps = task.SnapshotSteps();
        StepLabel.IsVisible = steps.Count > 0;
        StepLabel.Text = Lang.F("String.Task.FileCount", steps.Count);
        StepHost.ItemsSource = steps.Select(s => new StepRow(s)).ToList();

        var items = task.SnapshotItems();
        var active = items.Where(i => i.IsActive).Take(6).ToList();
        var shown = active.Count > 0
            ? active
            : items.Where(i => i.Status == DownloadStatus.Failed).Take(6).ToList();
        FileLabel.IsVisible = items.Count > 0;
        FileLabel.Text = active.Count > 0
            ? Lang.F("String.Task.FileCount", items.Count)
            : Lang.F("String.Task.FileCount", items.Count);
        FileHost.ItemsSource = shown.Select(i => new FileRow(i)).ToList();
    }

    // ── 操作 ───────────────────────────────────────────────
    private void Close_OnClick(object? sender, RoutedEventArgs e)
    {
        // 面板由主窗口托管，关闭就是把自己藏起来
        if (TopLevel.GetTopLevel(this) is MainWindow main) main.HideTaskPanel();
    }

    private void Pause_OnClick(object? sender, RoutedEventArgs e)
    {
        _downloads?.Pause();
        ActionText.Text = Lang.T("String.Task.Pause");
        Reload();
    }

    private async void Resume_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_downloads is null) return;
        try
        {
            await _downloads.ResumeIncompleteAsync();
            ActionText.Text = Lang.T("String.Task.Resume");
        }
        catch (Exception ex)
        {
            ActionText.Text = Lang.T("String.Task.ActionFailed") + ex.Message;
        }
        Reload();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        var task = Current?.Task;
        if (task is not null) _downloads?.CancelTask(task);
        else _downloads?.CancelAll();
        Reload();
    }

    private void Clear_OnClick(object? sender, RoutedEventArgs e)
    {
        _downloads?.ClearFinishedTasks();
        Reload();
    }

    /// <summary>重试：保留已有文件，只把失败项重新入队。</summary>
    private async void Retry_OnClick(object? sender, RoutedEventArgs e)
    {
        var task = Current?.Task;
        if (task is null || _downloads is null) return;
        var failed = task.SnapshotItems()
            .Where(i => i.Status == DownloadStatus.Failed)
            .ToList();
        if (failed.Count == 0)
        {
            ActionText.Text = Lang.T("String.Task.RepairNothingToDo");
            return;
        }
        try
        {
            foreach (var item in failed) { item.RetryUsed = 0; item.Error = null; }
            await _downloads.RunItemsAsync(failed, task);
            ActionText.Text = Lang.F("String.Task.FileCount", failed.Count);
        }
        catch (Exception ex)
        {
            ActionText.Text = Lang.T("String.Task.ActionFailed") + ex.Message;
        }
        Reload();
    }

    /// <summary>重新下载：忽略本地已存在的文件，强制重新拉一遍。</summary>
    private async void Redownload_OnClick(object? sender, RoutedEventArgs e)
    {
        var task = Current?.Task;
        if (task is null || _downloads is null) return;
        var failed = task.SnapshotItems()
            .Where(i => i.Status is DownloadStatus.Failed or DownloadStatus.Canceled)
            .ToList();
        if (failed.Count == 0)
        {
            ActionText.Text = Lang.T("String.Task.RepairNothingToDo");
            return;
        }
        try
        {
            await _downloads.RedownloadItemsAsync(failed);
            ActionText.Text = Lang.F("String.Task.FileCount", failed.Count);
        }
        catch (Exception ex)
        {
            ActionText.Text = Lang.T("String.Task.ActionFailed") + ex.Message;
        }
        Reload();
    }

    // ── 行模型 ─────────────────────────────────────────────
    private sealed class TaskRow
    {
        public DownloadTask Task { get; }
        public TaskRow(DownloadTask task) { Task = task; }
        public string Title => Task.Title;
        public string Summary => Task.Summary;
        public double Progress => Math.Clamp(Task.Progress, 0, 1);
        public bool ShowRepairChip => string.Equals(Task.Kind, "repair", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StepRow
    {
        private readonly TaskStep _step;
        public StepRow(TaskStep step) { _step = step; }
        public string Name => _step.Name;
        public string Detail => _step.Detail;
        public bool HasDetail => !string.IsNullOrWhiteSpace(_step.Detail);
        public string StatusText => _step.StatusText;
        public string Icon => _step.Status switch
        {
            TaskStepStatus.Done => "✓",
            TaskStepStatus.Running => "…",
            TaskStepStatus.Failed => "✕",
            _ => "•"
        };
    }

    private sealed class FileRow
    {
        private readonly DownloadItem _item;
        public FileRow(DownloadItem item) { _item = item; }
        public string Name => _item.Name;
        public double Progress => Math.Clamp(_item.Progress, 0, 1);
        public string StatusText => _item.StatusText;
    }
}
