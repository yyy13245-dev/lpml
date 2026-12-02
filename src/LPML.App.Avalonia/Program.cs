using Avalonia;

namespace LPML.App.Avalonia;

internal static class Program
{
    // Avalonia 的入口。桌面生命周期与 WPF 的 Application.Run 等价。
    [STAThread]
    public static void Main(string[] args)
        => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
