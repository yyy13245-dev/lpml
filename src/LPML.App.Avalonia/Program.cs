using Avalonia;
using LPML.App;
using LPML.App.Avalonia.Cli;
using LPML.App.Cli;

namespace LPML.App.Avalonia;

internal static class Program
{
    // Avalonia 的入口。桌面生命周期与 WPF 的 Application.Run 等价。
    [STAThread]
    public static int Main(string[] args)
    {
        // 模式判定要在最前面：图形模式得第一时间把控制台子系统带出来的黑窗丢掉，
        // 越早闪烁越短（Linux / macOS 没有这个窗口，Detach 是空操作）。
        var isWinCli = CliEntry.IsWinCli(args);
        var isCli = CliEntry.IsCli(args);
        if (!isCli && !isWinCli) ConsoleHost.Detach();

        // 自更新接力：必须在创建 Avalonia 应用、挂日志之前处理。
        // 暂存程序会返回 true 并自行结束；最终程序带 cleanup 参数时返回 false 继续正常启动。
        if (UpdateStaging.TryHandle(args)) return 0;


        // 更新后的第一次启动：把已应用的 num / id 记下来，上下文初始化时写回配置（旧程序也会写一次，双保险）
        var appliedNum = args.FirstOrDefault(a => a.StartsWith("--lpml-update-num=", StringComparison.OrdinalIgnoreCase));
        if (appliedNum is not null
            && int.TryParse(appliedNum["--lpml-update-num=".Length..], out var updateNum))
            StartupInfo.PendingUpdateNum = updateNum;
        var appliedId = args.FirstOrDefault(a => a.StartsWith("--lpml-update-id=", StringComparison.OrdinalIgnoreCase));
        if (appliedId is not null)
            StartupInfo.PendingUpdateId = appliedId["--lpml-update-id=".Length..];

        // 命令行模式：-cli 接管当前 CMD / bash，-wincli 另开一个控制台窗口（仅 Windows）。
        // 两者都与图形界面互斥，走完就不再创建 Avalonia 应用。
        if (isCli || isWinCli) return CliEntry.Run(args, isWinCli);

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}

/// <summary>命令行带来的启动信息：只在进程启动时写一次，避免和 WPF 版的参数处理分叉。</summary>
internal static class StartupInfo
{
    public static int? PendingUpdateNum { get; set; }
    public static string? PendingUpdateId { get; set; }
}
