using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.App.Avalonia.Utils;
using LPML.Core;
using LPML.Core.Config;
using LPML.Core.Update;
using LPML.Core.Utils;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 更新提示窗。important=1 时没有「稍后」、关闭按钮与 Esc/Alt+F4 都拦住，
/// 只能点「立即更新」；important=2/3 可以稍后或关闭。
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateCheckResult _result;
    private readonly bool _chinese;
    private readonly bool _mandatory;
    private bool _allowClose;
    private bool _busy;
    private bool _started;

    public UpdateWindow()
    {
        InitializeComponent();
        _result = new UpdateCheckResult();
    }

    public UpdateWindow(UpdateCheckResult result, LauncherContext context)
    {
        InitializeComponent();
        _result = result;
        _mandatory = result.Manifest.Important == 1;

        var chinese = context.Settings.Language == LauncherLanguage.ZhHans;
        _chinese = chinese;
        TitleText.Text = result.DisplayName(chinese);
        MetaText.Text = Lang.F("String.Update.Meta", result.Manifest.Id, result.Manifest.Num);
        LevelText.Text = result.Manifest.Important switch
        {
            1 => Lang.T("String.Update.LevelRequired"),
            2 => Lang.T("String.Update.LevelImportant"),
            _ => Lang.T("String.Update.LevelOptional")
        };

        var markdown = string.IsNullOrWhiteSpace(result.Introduce)
            ? Lang.T("String.Update.IntroEmpty")
            : result.Introduce;
        DocHost.Children.Add(MarkdownView.Render(markdown));

        LineCombo.SelectedIndex = Math.Clamp(context.Settings.Update.DownloadLine, 0, 2);
        PackageCombo.SelectedIndex = Math.Clamp(context.Settings.Update.PackageKind, 0, 2);
        LaterButton.IsVisible = !_mandatory;
        MandatoryHint.IsVisible = _mandatory;
        ReleaseButton.IsVisible = IsHttps(result.Manifest.Github);

        StatusText.Text = Lang.T("String.Update.Hint");
        UpdateRuntimeInfo();

        // 标题区域可拖动（无系统边框）
        TitleText.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_mandatory || _busy) return;
            _allowClose = true;
            Close();
        };
        PackageCombo.SelectionChanged += (_, _) => UpdateRuntimeInfo();
        Opened += (_, _) => UpdateButton.Focus();
        Closing += Window_OnClosing;
    }

    /// <summary>下拉切换时实时说明本次会下哪一类包；自动模式跟随当前安装。</summary>
    private void UpdateRuntimeInfo()
    {
        var bundled = UpdateRuntimeDetector.HasBundledRuntime();
        var current = Lang.T(bundled ? "String.Update.RuntimeWith" : "String.Update.RuntimeWithout");
        var selected = new UpdateSettings { PackageKind = Math.Clamp(PackageCombo.SelectedIndex, 0, 2) };
        var withRuntime = UpdateService.ResolvePackageKind(selected, bundled);
        var target = Lang.T(withRuntime ? "String.Update.RuntimeWith" : "String.Update.RuntimeWithout");
        RuntimeInfoText.Text = Lang.F("String.Update.RuntimeInfo", current, target);
    }

    private static bool IsHttps(string? url)
        => !string.IsNullOrWhiteSpace(url)
           && Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>已经拉起暂存程序：允许窗口随启动器一起关闭。</summary>
    public void MarkUpdateStarted()
    {
        _started = true;
        _allowClose = true;
    }

    private void Later_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _allowClose = true;
        Close();
    }

    /// <summary>打开详情窗：同屏展示 API 自带的中英文两份 Readme，可切换。</summary>
    private async void Details_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var window = new UpdateDetailsWindow(_result, _chinese);
            await window.ShowDialog(this);
        }
        catch (Exception ex) { Log.Warn("Update", "打开更新详情失败：" + ex.Message); }
    }

    private void Release_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!IsHttps(_result.Manifest.Github)) return;
        try { ShellHelper.OpenUrl(_result.Manifest.Github!); }
        catch (Exception ex) { Log.Warn("Update", "打开发布页失败：" + ex.Message); }
    }

    private async void Update_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        UpdateButton.IsEnabled = false;
        LaterButton.IsEnabled = false;
        LineCombo.IsEnabled = false;
        PackageCombo.IsEnabled = false;
        ProgressBar.IsVisible = true;

        var progress = new Progress<(long Received, long Total)>(p => SetProgress(p.Received, p.Total));
        try
        {
            await UpdateCoordinator.ApplyAsync(this, _result, LineCombo.SelectedIndex,
                PackageCombo.SelectedIndex, text => StatusText.Text = text, progress);
            StatusText.Text = Lang.T("String.Update.Ready");
        }
        catch (Exception ex)
        {
            Log.Warn("Update", "应用更新失败：" + ex.Message);
            StatusText.Text = Lang.F("String.Update.ApplyFailed", ex.Message);
            _busy = false;
            UpdateButton.IsEnabled = true;
            LaterButton.IsEnabled = true;
            LineCombo.IsEnabled = true;
            PackageCombo.IsEnabled = true;
            ProgressBar.IsVisible = false;
        }
    }

    private void SetProgress(long received, long total)
    {
        StatusText.Text = Lang.F("String.Update.Progress",
            FileHelper.HumanSize(received),
            total > 0 ? FileHelper.HumanSize(total) : "?");
        ProgressBar.Value = total > 0 ? Math.Clamp(received / (double)total, 0, 1) : 0;
    }

    private void Window_OnClosing(object? sender, CancelEventArgs e)
    {
        if (_started || _allowClose) return;
        // 强制更新或下载进行中：没有关闭按钮，Esc / Alt+F4 也不放行
        if (_mandatory || _busy) e.Cancel = true;
    }
}
