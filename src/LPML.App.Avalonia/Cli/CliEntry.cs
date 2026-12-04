using System.IO;
using LPML.App.Cli;
using LPML.Core;
using LPML.Core.Config;

namespace LPML.App.Avalonia.Cli;

/// <summary>
/// Avalonia 版的命令行入口。命令解析、命令实现、REPL 全部复用 WPF 侧那份代码
/// （见 LPML.App.Avalonia.csproj 里的 Compile 链接），这里只负责三件与 UI 框架相关的事：
///   1. 判定模式（-cli / -wincli / 图形）；
///   2. 接管控制台（Windows 复用当前 CMD、Linux 直接继承终端）；
///   3. 建 Core 上下文、挂语言与日志转发。
///
/// 因为两边共用同一套 CliRunner，`LPML -cli` 在 CMD 和 bash 里的输出、命令、提示语完全一致。
/// </summary>
internal static class CliEntry
{
    /// <summary>新版命令行模式：用调用者自己的终端，不新开窗口。</summary>
    private static readonly string[] CliSwitches = { "-cli", "--cli", "--console", "-c", "--nogui" };

    /// <summary>旧版命令行模式：独占一个新控制台窗口（仅 Windows 能真正另开窗口）。</summary>
    private static readonly string[] WinCliSwitches = { "-wincli", "--wincli" };

    /// <summary>-wincli 拉起第二份自己时加的标记，用来区分"父进程"与"真正跑 REPL 的那个窗口"。</summary>
    private const string WinCliWindowSwitch = "--lpml-wincli-window";

    /// <summary>流畅模式 / 标准模式开关，会写进配置。</summary>
    private static readonly string[] SmoothSwitches = { "--smooth", "--perf-smooth" };
    private static readonly string[] StandardSwitches = { "--standard", "--perf-standard" };

    /// <summary>一次性查询：输出留在当前终端，不清屏，方便复制与重定向。</summary>
    private static readonly string[] OneShotSwitches =
    {
        "--help", "-h", "/?", "--list", "--list-instances", "ls",
        "--list-versions", "--list-accounts", "--list-java"
    };

    public static bool IsCli(string[] args) =>
        args.Any(a => CliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase));

    public static bool IsWinCli(string[] args) =>
        args.Any(a => WinCliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase));

    public static bool IsOneShot(string[] args) =>
        args.Any(a => OneShotSwitches.Contains(a, StringComparer.OrdinalIgnoreCase));

    /// <summary>跑命令行模式，返回进程退出码。</summary>
    public static int Run(string[] args, bool winCli)
    {
        // 旧版另开窗口依赖 Win32 的 AllocConsole，只有 Windows 真能做到。
        if (winCli && !OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("-wincli is only available on Windows; use -cli instead.");
            return 2;
        }

        var interactive = !IsOneShot(args);

        if (winCli)
        {
            if (!interactive)
            {
                // 一次性查询：输出留在当前窗口，方便复制和重定向。
                ConsoleHost.UseCurrent();
            }
            else if (args.Contains(WinCliWindowSwitch, StringComparer.OrdinalIgnoreCase))
            {
                // 已经是被拉起来的那一份：当前这个全新窗口就是我自己的。
                ConsoleHost.UseCurrent();
            }
            else
            {
                // 旧版行为：另起一份独占新窗口，本进程立刻退出，把 CMD 提示符还给用户。
                if (ConsoleHost.SpawnDetached(args, WinCliWindowSwitch)) return 0;
                ConsoleHost.Dedicated("LPML 命令行");   // 兜底：拉不起来就就地开一个
            }
        }
        else
        {
            // 新版：直接接管调用它的 CMD / PowerShell / bash，绝不新开窗口。
            ConsoleHost.UseCurrent();
        }

        // 接管终端后先清屏，让转义码画的分区从第一行开始铺，输入行落到最底部。
        if (interactive) CliScreen.Clear();

        LauncherContext? context = null;
        try
        {
            context = new LauncherContext();
            context.Initialize();


            // 命令行也要按设置里的语言出词条，而不是跟系统语言走
            Localization.Lang.Initialize(
                context.Settings.Language == LauncherLanguage.English ? "en-US" : "zh-CN");

            // 更新后的第一次启动：写回已生效的版本号（和图形模式走同一段逻辑）
            Services.LauncherHost.ApplyPendingUpdate(context);

            ApplyPerformanceSwitch(context, args);

            // 启动器自身日志直接打到终端；REPL 运行时会改投它的日志区，不破坏分区。
            Log.Service.AttachConsole(entry =>
            {
                var hook = LPML.App.App.CliLogHook;
                if (hook is not null) hook(entry);
                else Console.WriteLine($"[{entry.Time:HH:mm:ss}] [{entry.Level,-5}] [{entry.Source}] {entry.Message}");
            });

            Log.Info("App", $"LPML {BuildInfo.Version} 启动（命令行）");


            if (!CliAgreement.EnsureAccepted(context)) return CliAgreement.DeclinedExitCode;

            var runner = new CliRunner(context);
            return runner.RunAsync(FilterModes(args), CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            Log.Error("App", "命令行模式异常退出", ex);
            return 1;
        }
        finally
        {
            try { context?.Shutdown(); } catch { }
            ConsoleHost.Restore();
        }
    }

    /// <summary>--smooth / --standard 与 WPF 版一致：只写配置，不额外提示。</summary>
    private static void ApplyPerformanceSwitch(LauncherContext context, string[] args)
    {
        try
        {
            PerformanceMode? forced = null;
            if (args.Any(a => SmoothSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)))
                forced = PerformanceMode.Smooth;
            else if (args.Any(a => StandardSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)))
                forced = PerformanceMode.Standard;

            if (forced is not { } mode) return;
            if (context.Settings.Appearance.PerformanceMode == mode) return;
            context.Settings.Appearance.PerformanceMode = mode;
            context.Save();
        }
        catch (Exception ex)
        {
            Log.Warn("App", $"写性能模式失败：{ex.Message}");
        }
    }

    /// <summary>去掉模式开关本身与自更新参数，剩下的是真正的功能参数。</summary>
    private static string[] FilterModes(string[] args) =>
        args.Where(a => !CliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !WinCliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !SmoothSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !StandardSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !a.Equals(WinCliWindowSwitch, StringComparison.OrdinalIgnoreCase)
                        && !a.StartsWith("--lpml-update-", StringComparison.OrdinalIgnoreCase)).ToArray();
}
