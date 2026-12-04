using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using LPML.App.Avalonia.Localization;

namespace LPML.App.Avalonia.Views;

public enum NoticeKind
{
    Info,
    Warning,
    Error
}

/// <summary>
/// 与 WPF 版一致的提示窗：自绘图标、无系统提示音、Esc/Enter 可关。
/// 取代 MessageBox，Watcher 与各页面共用。
/// </summary>
public partial class NoticeWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Accepted { get; private set; }

    public NoticeWindow()
    {
        InitializeComponent();
        Closing += (_, _) => _result.TrySetResult(Accepted);
    }

    public static async Task<bool> ShowAsync(string? title, string message, NoticeKind kind, bool ask)
    {
        var window = new NoticeWindow();
        var owner = FindActiveWindow();
        if (owner is not null) window.Owner = owner;

        window.TitleText.Text = string.IsNullOrWhiteSpace(title) ? "LPML" : title!;
        window.MessageText.Text = message ?? "";
        window.IconText.Text = kind switch
        {
            NoticeKind.Error => "⛔",
            NoticeKind.Warning => "⚠",
            _ => "ℹ"
        };
        window.IconText.Foreground = new SolidColorBrush(kind switch
        {
            NoticeKind.Error => Color.Parse("#F87171"),
            NoticeKind.Warning => Color.Parse("#FB923C"),
            _ => Color.Parse("#7C6BFF")
        });
        window.NoButton.Content = Lang.T("String.Common.No");
        window.NoButton.IsVisible = ask;
        window.OkButton.Content = ask ? Lang.T("String.Common.Yes") : Lang.T("String.Common.Ok");

        window.Show();
        await window._result.Task;
        window.Close();
        return window.Accepted;
    }

    private static Window? FindActiveWindow()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                return desktop.Windows.FirstOrDefault(w => w.IsActive) ?? desktop.MainWindow;
            }
        }
        catch { /* 取不到就不设 Owner */ }
        return null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Accepted = false; Close(); e.Handled = true; }
        else if (e.Key == Key.Enter) { Accepted = true; Close(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        // 无边框窗口：标题区域可拖动
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.GetPosition(this).Y < 56)
            BeginMoveDrag(e);
        base.OnPointerPressed(e);
    }

    private void Ok_OnClick(object? sender, RoutedEventArgs e)
    {
        Accepted = true;
        Close();
    }

    private void No_OnClick(object? sender, RoutedEventArgs e)
    {
        Accepted = false;
        Close();
    }
}

/// <summary>统一提示入口，行为与 WPF 版 Notice 相同（无声音、模态）。</summary>
public static class Notice
{
    public static void Info(string message) => _ = NoticeWindow.ShowAsync(TitleFor(NoticeKind.Info), message, NoticeKind.Info, false);
    public static void Info(string title, string message) => _ = NoticeWindow.ShowAsync(title, message, NoticeKind.Info, false);
    public static void Warn(string message) => _ = NoticeWindow.ShowAsync(TitleFor(NoticeKind.Warning), message, NoticeKind.Warning, false);
    public static void Warn(string title, string message) => _ = NoticeWindow.ShowAsync(title, message, NoticeKind.Warning, false);
    public static void Error(string message) => _ = NoticeWindow.ShowAsync(TitleFor(NoticeKind.Error), message, NoticeKind.Error, false);
    public static void Error(string title, string message) => _ = NoticeWindow.ShowAsync(title, message, NoticeKind.Error, false);

    /// <summary>是 / 否询问。Avalonia 的模态窗口只能异步等待，调用方用 await。</summary>
    public static Task<bool> AskAsync(string message) => AskAsync(null, message);

    public static Task<bool> AskAsync(string? title, string message)
        => NoticeWindow.ShowAsync(title ?? TitleFor(NoticeKind.Warning), message, NoticeKind.Warning, true);

    private static string TitleFor(NoticeKind kind) => Lang.T(kind switch
    {
        NoticeKind.Error => "String.Common.ErrorTitle",
        NoticeKind.Warning => "String.Common.WarnTitle",
        _ => "String.Common.InfoTitle"
    });

    /// <summary>把提示投递到 UI 线程（后台任务里也能安全调用）。</summary>
    public static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}
