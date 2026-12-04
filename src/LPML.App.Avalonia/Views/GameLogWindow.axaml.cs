using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Input.Platform;
using LPML.App.Avalonia.Localization;
using LPML.Core.Launch;

namespace LPML.App.Avalonia.Views;

/// <summary>日志行视图模型：把解析结果转成界面能直接绑定的形状。</summary>
public sealed class LogLineView
{
    public GameLogLevel Level { get; init; }
    public string TimeText { get; init; } = "";
    public string LevelText { get; init; } = "";
    public string ThreadText { get; init; } = "";
    public string Message { get; init; } = "";
    public string Raw { get; init; } = "";
    public IBrush LevelBrush { get; init; } = Brushes.Transparent;

    public static LogLineView From(GameLogLine line)
    {
        var brush = line.Level switch
        {
            GameLogLevel.Fatal or GameLogLevel.Error => new SolidColorBrush(Color.Parse("#F87171")),
            GameLogLevel.Warn => new SolidColorBrush(Color.Parse("#FB923C")),
            GameLogLevel.Debug or GameLogLevel.Trace => new SolidColorBrush(Color.Parse("#7C7C90")),
            _ => new SolidColorBrush(Color.Parse("#F2F2F8"))
        };

        return new LogLineView
        {
            Level = line.Level,
            TimeText = line.Time.ToString("HH:mm:ss"),
            LevelText = GameLogMonitor.LevelText(line.Level),
            ThreadText = line.Thread,
            Message = line.Message,
            Raw = line.Raw,
            LevelBrush = line.IsCrashMarker ? new SolidColorBrush(Color.Parse("#F87171")) : brush
        };
    }
}

/// <summary>
/// 游戏日志窗口：实时捕获游戏 stdout/stderr，支持按级别筛选、关键字搜索、
/// 自动滚动、导出到文件。行为与 WPF 版一致。
/// </summary>
public partial class GameLogWindow : Window
{
    private readonly ObservableCollection<LogLineView> _all = new();
    private readonly ObservableCollection<LogLineView> _view = new();
    private GameLogLevel _minimum = GameLogLevel.Trace;
    private string _keyword = "";
    private int _total;
    private readonly List<int> _ports = new();

    /// <summary>调试会话窗口：保留从开始到结束的每一行，不做滚动截断。</summary>
    public bool KeepFullHistory { get; set; }

    public GameLogWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _view;
        TitleBar.PointerPressed += TitleBar_OnPointerPressed;
        TitleBar.DoubleTapped += (_, _) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        LevelCombo.SelectionChanged += LevelCombo_OnSelectionChanged;
        LogList.DoubleTapped += LogList_OnDoubleTapped;
        UpdateStatus();
    }

    /// <summary>标记本次调试会话：标题带实例名与开始时间，多个窗口互不覆盖。</summary>
    public void SetSession(string instanceName, DateTime startedAt)
    {
        KeepFullHistory = true;
        Title = Lang.F("String.GameLog.SessionTitle", instanceName, startedAt.ToString("HH:mm:ss"));
        TitleText.Text = Title;
        RunningBadge.IsVisible = true;
    }

    public void AppendHistory(IEnumerable<string> lines)
    {
        foreach (var line in lines) AppendRaw(line);
    }

    public void AppendRaw(string? line)
    {
        if (string.IsNullOrEmpty(line)) return;
        Append(GameLogMonitor.Parse(line));
    }

    public void MarkStopped()
    {
        RunningBadge.IsVisible = false;
        UpdateStatus();
    }

    public void Append(GameLogLine line)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Append(line));
            return;
        }
        _total++;
        var view = LogLineView.From(line);
        _all.Add(view);
        if (Matches(view))
        {
            _view.Add(view);
            Trim();
            if (AutoScrollCheck.IsChecked == true && _view.Count > 0)
                LogList.ScrollIntoView(_view[^1]);
        }
        else Trim();

        UpdateStatus();
    }

    public void AddPort(int port)
    {
        if (_ports.Contains(port)) return;
        _ports.Add(port);
        PortText.Text = Lang.F("String.GameLog.PortsOpened", string.Join(", ", _ports));
    }

    private void Trim()
    {
        if (KeepFullHistory) return;
        const int cap = 5000;
        while (_view.Count > cap) _view.RemoveAt(0);
        while (_all.Count > cap) _all.RemoveAt(0);
    }

    private bool Matches(LogLineView view)
    {
        if (view.Level < _minimum) return false;
        if (string.IsNullOrWhiteSpace(_keyword)) return true;
        return view.Raw.Contains(_keyword, StringComparison.OrdinalIgnoreCase);
    }

    private void Rebuild()
    {
        _view.Clear();
        foreach (var item in _all)
            if (Matches(item)) _view.Add(item);
        UpdateStatus();
    }

    private void UpdateStatus() => StatusText.Text = Lang.F("String.GameLog.Status", _view.Count, _total);

    // ── 交互 ────────────────────────────────────────────────

    private void TitleBar_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void Minimize_OnClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_OnClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Hide();

    private void LevelCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _minimum = LevelCombo.SelectedIndex switch
        {
            1 => GameLogLevel.Info,
            2 => GameLogLevel.Warn,
            3 => GameLogLevel.Error,
            4 => GameLogLevel.Fatal,
            _ => GameLogLevel.Trace
        };
        Rebuild();
    }

    private void SearchBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        _keyword = (SearchBox.Text ?? "").Trim();
        Rebuild();
    }

    private void Clear_OnClick(object? sender, RoutedEventArgs e)
    {
        _all.Clear();
        _view.Clear();
        _total = 0;
        _ports.Clear();
        PortText.Text = "";
        UpdateStatus();
    }

    private async void Export_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Lang.T("String.GameLog.Export"),
                SuggestedFileName = $"game-{DateTime.Now:yyyyMMdd-HHmmss}.log",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Log") { Patterns = new[] { "*.log", "*.txt" } }
                }
            });
            if (file is null) return;
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            foreach (var line in _view) await writer.WriteLineAsync(line.Raw);
            Notice.Info(Lang.T("String.GameLog.Exported"));
        }
        catch (Exception ex)
        {
            Notice.Error(Lang.F("String.GameLog.ExportFailed", ex.Message));
        }
    }

    private void LogList_OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        // 双击一行直接复制原文，方便粘贴到 issue 里
        if (LogList.SelectedItem is LogLineView view) TrySetClipboard(view.Raw);
    }

    private async void TrySetClipboard(string text)
    {
        try
        {
            var clipboard = Clipboard;
            if (clipboard is null) return;
            // Avalonia 12 的剪贴板走 DataTransfer，不再有 SetTextAsync
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(text));
            await clipboard.SetDataAsync(transfer);
        }
        catch { /* 剪贴板被占用时忽略 */ }
    }
}
