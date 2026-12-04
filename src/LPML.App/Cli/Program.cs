using System.IO;
using LPML.App.Guard;
using LPML.App.Services;
using LPML.Core;
using LPML.Core.Config;
using System.Windows;
using LPML.App.Cli;

namespace LPML.App;

/// <summary>
/// 统一入口。
///   --guard            守护进程模式（由主进程启动，不创建任何界面）
///   -cli               命令行模式：直接接管调用它的 CMD / 终端，不另开窗口
///   -wincli            旧版命令行模式：独占一个新开的控制台窗口（仅 Windows）
///   其它                正常 WPF 界面
/// 三种模式都会在最早处先挂上本地日志文件，再由守护进程接管落盘。
/// </summary>
public static class Program
{
    /// <summary>新版命令行模式：用调用者自己的控制台，不新开窗口。</summary>
    private static readonly string[] CliSwitches = { "-cli", "--cli", "--console", "-c", "--nogui" };

    /// <summary>旧版命令行模式：独占一个新控制台窗口，依赖 Win32 的 AllocConsole。</summary>
    private static readonly string[] WinCliSwitches = { "-wincli", "--wincli" };

    /// <summary>-wincli 拉起第二份自己时加的标记，用来区分"父进程"与"真正跑 REPL 的那个窗口"。</summary>
    private const string WinCliWindowSwitch = "--lpml-wincli-window";

    /// <summary>流畅模式：本次与后续启动都生效（写进配置）。</summary>
    private static readonly string[] SmoothSwitches = { "--smooth", "--perf-smooth" };

    /// <summary>标准模式：本次与后续启动都生效（写进配置）。</summary>
    private static readonly string[] StandardSwitches = { "--standard", "--perf-standard" };

    /// <summary>只给守护进程 / 入口用的参数，不要透传给命令行解析器。</summary>
    private static readonly string[] GuardPrefixes =
    {
        "--session=", "--pid=", "--log=", "--timeout=", "--autokill=",
        "--guard-lang=", "--guard-timeout="
    };

    /// <summary>一次性查询：输出留在父 cmd 里，方便复制和重定向。</summary>
    private static readonly string[] OneShotSwitches =
    {
        "--help", "-h", "/?", "--list", "--list-instances", "ls",
        "--list-versions", "--list-accounts", "--list-java"
    };

    private static bool IsOneShot(string[] args) =>
        args.Any(a => OneShotSwitches.Contains(a, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// 程序版本号，取自 csproj 的 &lt;Version&gt;（程序集信息版本），不硬编码。
    /// 唯一来源为 Core 的 BuildInfo，日志、启动参数与游戏配置文件都从那里读取。
    /// </summary>
    private static string AppVersion() => BuildInfo.Version;

    [STAThread]
    public static int Main(string[] args)
    {
        // 必须放在创建 WPF Application 之前：守护进程不能依赖任何界面资源，
        // 否则界面崩了（如样式解析失败）它也起不来。
        if (args.Any(a => a.Equals("--guard", StringComparison.OrdinalIgnoreCase)))
            return GuardProcess.Run(args);

        // 模式判定放在最前面：图形模式要第一时间把控制台子系统带出来的黑窗丢掉，
        // 越早闪烁越短（Linux / macOS 没有这个窗口，Detach 是空操作）。
        var isCli = args.Any(a => CliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase));
        var isWinCli = args.Any(a => WinCliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase));
        if (!isCli && !isWinCli) ConsoleHost.Detach();

        // 自更新接力：必须在创建 WPF Application、挂日志、启动守护进程之前处理。
        // 暂存程序会返回 true 并自行结束；最终程序带 cleanup 参数时返回 false 继续正常启动。
        if (UpdateStaging.TryHandle(args)) return 0;

        // 更新后的第一次启动：把已应用的 num / id 写回配置（旧程序也会写一次，双保险）
        var appliedNum = args.FirstOrDefault(a => a.StartsWith("--lpml-update-num=", StringComparison.OrdinalIgnoreCase));
        if (appliedNum is not null
            && int.TryParse(appliedNum["--lpml-update-num=".Length..], out var updateNum))
            App.PendingUpdateNum = updateNum;
        var appliedId = args.FirstOrDefault(a => a.StartsWith("--lpml-update-id=", StringComparison.OrdinalIgnoreCase));
        if (appliedId is not null)
            App.PendingUpdateId = appliedId["--lpml-update-id=".Length..];

        // 先挂本地日志并打印版本号，再尽早启动守护进程。
        // 守护进程还没起来的这段日志由主进程自己记录，一条不丢；
        // --no-guard 时也不会只留在内存缓冲里而没落盘。
        var paths = new AppPaths();
        Log.Service.AttachFile(paths.LauncherLogFile);
        Log.Info("App", $"LPML {AppVersion()} 启动");
        var options = GuardOptions.Load(paths.SettingsFile, args);
        var exe = ExecutablePath();
        if (!string.IsNullOrEmpty(exe))
            GuardClient.Start(paths.LauncherLogFile, options, exe);

        // 性能模式参数：两种模式下都认，且会持久化
        if (args.Any(a => SmoothSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)))
            App.PendingPerformanceMode = PerformanceMode.Smooth;
        else if (args.Any(a => StandardSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)))
            App.PendingPerformanceMode = PerformanceMode.Standard;

        if (!isCli && !isWinCli) return RunGui(args);

        // 旧版依赖 Win32 的控制台窗口分配，只有 Windows 能跑；其它平台直接给出提示。
        // 此时资源字典还没挂上，Lang 不可用，退回一句内置英文提示。
        if (isWinCli && !OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine(System.Windows.Application.Current is not null
                ? Lang.T("String.Cli.WinCliWindowsOnly")
                : "-wincli is only available on Windows; use -cli instead.");
            return 2;
        }

        // 交互模式才需要清屏；一次性查询（--list / --help 等）输出留在当前窗口，
        // 不清屏，结果可以直接复制或重定向。
        var interactive = !IsOneShot(args);

        if (isWinCli)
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
                // 直接就地 AllocConsole 会让原来的 CMD 一直挂到 CLI 退出，和旧版不一样。
                if (ConsoleHost.SpawnDetached(args, WinCliWindowSwitch)) return 0;
                ConsoleHost.Dedicated("LPML 命令行");   // 兜底：拉不起来就就地开一个
            }
        }
        else
        {
            // 新版：直接接管调用它的 CMD / PowerShell / bash，绝不新开窗口。
            ConsoleHost.UseCurrent();
        }

        // 接管当前 CMD 后先清屏，让转义码画的分区界面从第一行开始铺，输入行落在最底部。
        if (interactive) CliScreen.Clear();

        // 控制台模式下也会走 WPF 类型（语言包是 ResourceDictionary），
        // 需要一个 Application 实例来承载资源，但不创建任何窗口。
        var app = new App();
        app.InitializeComponent();
        App.Initialize(withUi: false);

        // 仅日志模式下 Ctrl+C 用于结束转发（REPL 自己接管了 Ctrl+C，不会走到这里）
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Console.WriteLine();
            Console.WriteLine(Lang.T("String.Cli.Interrupted"));
            GuardClient.Current?.Stop(GuardExitReason.CliInterrupted);
            // Environment.Exit 不会走 finally，这里必须自己收尾，别把守护进程留在后台
            try { App.Context.Shutdown(); } catch { }
            ConsoleHost.Restore();
            Environment.Exit(130);
        };

        try
        {
            // 命令行模式第一次使用同样要先同意用户协议。
            // 拒绝时仍走下面的 finally：收尾守护进程、还原控制台代码页，不留后台进程。
            if (!CliAgreement.EnsureAccepted(App.Context)) return CliAgreement.DeclinedExitCode;

            var runner = new CliRunner(App.Context);
            return runner.RunAsync(FilterCliSwitch(args), CancellationToken.None).GetAwaiter().GetResult();
        }
        finally
        {
            // ShutdownCli 里已经带原因调过 Stop，这里不再重复（第二次会被 _stopped 挡掉）
            App.ShutdownCli();
            ConsoleHost.Restore();
        }
    }

    private static int RunGui(string[] args)
    {
        var app = new App();
        app.InitializeComponent();
        app.Run();
        return 0;
    }

    /// <summary>进程自身的可执行文件路径。用于以子进程方式再启动一份 --guard。</summary>
    private static string ExecutablePath()
    {
        try
        {
            var p = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;

            // 单文件发布里 Assembly.Location 恒为空（IL3000），
            // 直接从程序目录拼平台对应的可执行文件名。
            var fallback = Path.Combine(AppContext.BaseDirectory, PlatformInfo.ExecutableFileName);
            return File.Exists(fallback) ? fallback : "";
        }
        catch { return ""; }
    }

    /// <summary>去掉模式开关本身，剩下的是真正的功能参数。</summary>
    private static string[] FilterCliSwitch(string[] args) =>
        args.Where(a => !CliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !WinCliSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !SmoothSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !StandardSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !GuardOptions.DisableSwitches.Contains(a, StringComparer.OrdinalIgnoreCase)
                        && !a.Equals("--guard-auto-kill", StringComparison.OrdinalIgnoreCase)
                        && !a.Equals(WinCliWindowSwitch, StringComparison.OrdinalIgnoreCase)
                        && !a.StartsWith("--lpml-update-", StringComparison.OrdinalIgnoreCase)
                        && !GuardPrefixes.Any(p => a.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToArray();
}
