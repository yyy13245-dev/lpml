using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 一张悬浮提示卡：进行中转圈，结束时换成 ✓ / ! 并自动消失。
/// 与 WPF 版同一套行为，只是定位改用 Avalonia 的屏幕接口。
/// </summary>
public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _autoClose;

    public ToastWindow(string text)
    {
        InitializeComponent();
        Text.Text = text;
        _autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
        _autoClose.Tick += (_, _) => { _autoClose.Stop(); Close(); };
        Opened += (_, _) => ToastService.Reposition();
        Closed += (_, _) => { _autoClose.Stop(); ToastService.Remove(this); };
    }

    public void Dismiss()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(Close); return; }
        Close();
    }

    /// <summary>操作结束：转圈换成结果图标，短暂停留后自己关掉。</summary>
    public void MarkDone(bool success)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => MarkDone(success)); return; }
        Ring.IsVisible = false;
        Glyph.IsVisible = true;
        Glyph.Text = success ? "✓" : "!";
        _autoClose.Start();
    }
}

/// <summary>
/// 悬浮提示：操作超过 0.8 秒才显示，避免一闪而过；多张按顺序往下堆。
/// </summary>
public static class ToastService
{
    private static readonly List<ToastWindow> _open = new();
    private static readonly TimeSpan Threshold = TimeSpan.FromMilliseconds(800);

    /// <summary>包住一个耗时操作：只有真的慢才显示。</summary>
    public static async Task<T> RunAsync<T>(string text, Func<Task<T>> work)
    {
        ToastWindow? toast = null;
        var job = work();
        var delay = Task.Delay(Threshold);
        if (await Task.WhenAny(job, delay).ConfigureAwait(true) == delay && !job.IsCompleted)
            toast = Show(text);
        try { return await job.ConfigureAwait(true); }
        finally { toast?.Dismiss(); }
    }

    public static ToastWindow? Show(string text)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            ToastWindow? created = null;
            Dispatcher.UIThread.InvokeAsync(() => created = Show(text)).GetAwaiter().GetResult();
            return created;
        }
        var window = new ToastWindow(text);
        window.Show();
        _open.Add(window);
        Reposition();
        return window;
    }

    public static void Success(string text) => Show(text)?.MarkDone(true);
    public static void Failure(string text) => Show(text)?.MarkDone(false);

    internal static void Remove(ToastWindow window)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Remove(window)); return; }
        if (_open.Remove(window)) Reposition();
    }

    /// <summary>右上角起排，一张压一张往下堆。</summary>
    internal static void Reposition()
    {
        var anchor = _open.FirstOrDefault();
        var screens = anchor?.Screens ?? TopLevel.GetTopLevel(anchor)?.Screens;
        if (screens is null) return;
        var screen = (anchor is not null ? screens.ScreenFromWindow(anchor) : null) ?? screens.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        for (var i = 0; i < _open.Count; i++)
        {
            var window = _open[i];
            var width = window.Width > 0 ? window.Width : 260;
            var x = area.Right - (int)((24 + width) * scale);
            var y = area.Y + (int)((28 + i * 48) * scale);
            window.Position = new PixelPoint(x, y);
        }
    }
}
