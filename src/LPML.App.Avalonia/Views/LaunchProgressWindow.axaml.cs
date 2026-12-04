using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LPML.Core.Download;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 启动进度窗口：补全文件 → 登录 → 准备 → 启动，直到游戏真正开起来才关闭。
/// 与 WPF 版同一套四阶段显示，取消按钮会中止本次启动。
/// </summary>
public partial class LaunchProgressWindow : Window
{
    private readonly CancellationTokenSource _cts = new();
    private bool _closed;

    public LaunchProgressWindow(string versionText)
    {
        InitializeComponent();
        VersionText.Text = versionText;
        Opened += (_, _) => Root.PointerPressed += Root_OnPointerPressed;
    }

    public CancellationToken Token => _cts.Token;

    /// <summary>用户想看完整日志时触发：由启动编排打开独立的游戏日志窗口。</summary>
    public event EventHandler? OpenFullLogRequested;

    private void OpenFullLog_OnClick(object? sender, RoutedEventArgs e)
        => OpenFullLogRequested?.Invoke(this, EventArgs.Empty);

    public void SetStage(int stage)
    {
        Dispatcher.UIThread.Post(() =>
        {
            SetIcon(Icon1, stage, 1);
            SetIcon(Icon2, stage, 2);
            SetIcon(Icon3, stage, 3);
            SetIcon(Icon4, stage, 4);
        });
    }

    private static void SetIcon(TextBlock icon, int current, int mine)
    {
        icon.Text = current > mine ? "✔" : (current == mine ? "◉" : "○");
        icon.Foreground = new SolidColorBrush(current > mine
            ? Color.Parse("#3CB371")
            : current == mine
                ? Color.Parse("#7C6BFF")
                : Color.Parse("#7C7C90"));
    }

    public void SetDetail(int stage, string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var target = stage switch { 1 => Detail1, 2 => Detail2, 3 => Detail3, _ => Detail4 };
            target.Text = text;
        });
    }

    /// <summary>第 1 阶段：显示依赖下载进度与速度。</summary>
    public void SetDownloadProgress(DownloadAggregate aggregate)
    {
        Dispatcher.UIThread.Post(() =>
        {
            DepBar.IsVisible = true;
            DepSpeed.IsVisible = true;
            DepBar.Value = aggregate.Progress * 100;
            DepSpeed.Text = aggregate.Summary;
        });
    }

    /// <summary>启动中：显示游戏日志尾部，让用户知道游戏在动。</summary>
    public void AppendLog(string line)
    {
        Dispatcher.UIThread.Post(() =>
        {
            LogBox.IsVisible = true;
            var lines = ((LogTail.Text ?? "") + "\n" + line).Trim().Split('\n');
            LogTail.Text = string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 6)));
        });
    }

    public void RequestClose() => Dispatcher.UIThread.Post(() =>
    {
        if (_closed) return;
        _closed = true;
        Close();
    });

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        try { _cts.Cancel(); } catch { /* 已释放 */ }
        RequestClose();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _closed = true;
        base.OnClosing(e);
    }

    private void Root_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }
}
