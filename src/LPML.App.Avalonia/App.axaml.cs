using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LPML.App.Avalonia.Localization;

namespace LPML.App.Avalonia;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Core 是纯逻辑库，翻译由宿主注入；不注入时 L.T 会原样返回键名。
        // 必须在 LauncherContext.Initialize 之前设好，否则 Core 的启动日志会是键名。
        Lang.Initialize();
        LPML.Core.L.Provider = Lang.T;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
