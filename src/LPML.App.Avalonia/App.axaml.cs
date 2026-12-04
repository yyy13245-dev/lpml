using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.App.Avalonia.Views;
using LPML.Core;

namespace LPML.App.Avalonia;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Core 是纯逻辑库，翻译由宿主注入；不注入时 L.T 会原样返回键名。
        Lang.Initialize();
        LPML.Core.L.Provider = Lang.T;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var context = LauncherHost.Context;

            // 退出时收尾：关文件句柄、停后台任务，和 WPF 的 OnExit 对应
            desktop.ShutdownRequested += (_, _) =>
            {
                try { context?.Save(); } catch { }
                try { context?.Shutdown(); } catch { }
            };

            // 首次启动（或协议版本更新后）与 WPF 版一样先显示协议；
            // 拒绝时直接结束进程，不创建主窗口，避免空转占着文件锁。
            if (context is not null && context.Settings.AcceptedAgreementVersion < AgreementWindow.CurrentVersion)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var agreement = new AgreementWindow(AgreementWindow.ReadAgreement(context));
                desktop.MainWindow = agreement;
                agreement.Closed += (_, _) =>
                {
                    if (!agreement.Accepted)
                    {
                        try { context.Shutdown(); } catch { }
                        desktop.Shutdown();
                        return;
                    }

                    context.Settings.AcceptedAgreementVersion = AgreementWindow.CurrentVersion;
                    context.Save();
                    Log.Info("App", L.F("String.Agreement.AcceptedLog", AgreementWindow.CurrentVersion));

                    desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
                    var main = new MainWindow();
                    desktop.MainWindow = main;
                    main.Show();
                };
                agreement.Show();
            }
            else
            {
                desktop.MainWindow = new MainWindow();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
