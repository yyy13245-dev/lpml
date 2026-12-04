using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LPML.App.Cli;

/// <summary>
/// 控制台的接管与释放。WPF 与 Avalonia 两个入口共用这一份实现。
///
/// 前提（Windows）：要让 -cli 真正独占调用它的 CMD 窗口，可执行文件必须是
/// 控制台子系统（IMAGE_SUBSYSTEM_WINDOWS_CUI）。GUI 子系统程序被交互式 cmd
/// 启动时 cmd 不会等它，提示符立刻回来抢键盘输入，我们的输入行就废了。
/// 代价是图形模式启动时 Windows 会先给一个控制台窗口，所以图形分支第一件事
/// 就是 Detach() 把它丢掉，把闪烁压到最短。
///
/// Linux / macOS 没有「子系统」概念：进程天然继承终端的 stdin/stdout，
/// shell 会等它结束，所以那边不需要分配任何东西，只要按 UTF-8 输出即可。
/// 同一条命令 `LPML -cli` 因此在 CMD 和 bash 里是同一种行为。
/// </summary>
internal static class ConsoleHost
{
    private const int AttachParentProcess = -1;
    private const uint Utf8CodePage = 65001;

    private static bool _ownConsole;
    private static bool _cpChanged;
    private static uint _savedOutputCp;
    private static uint _savedInputCp;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetConsoleTitleW(string title);

    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleOutputCP();

    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleCP();

    [DllImport("kernel32.dll")]
    private static extern bool SetConsoleOutputCP(uint codePage);

    [DllImport("kernel32.dll")]
    private static extern bool SetConsoleCP(uint codePage);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private const uint CreateNewConsole = 0x00000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string? applicationName, string commandLine,
        IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles,
        uint creationFlags, IntPtr environment, string? currentDirectory,
        ref StartupInfo startupInfo, out ProcessInformation processInformation);

    /// <summary>
    /// 图形模式：丢掉操作系统给控制台子系统程序分配的那个窗口。
    /// 双击启动时会闪一下黑框，这里越早调用闪烁越短；
    /// 从已有的 cmd 里启动时只是把我们自己从那个控制台摘出去，不影响用户的窗口。
    /// 非 Windows 平台什么都不做。
    /// </summary>
    public static void Detach()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (GetConsoleWindow() == IntPtr.Zero) return;
            FreeConsole();

            // 控制台已经没了，标准输出句柄随之失效。换成空写入器，
            // 免得图形模式里任何一处 Console.Write 撞上无效句柄抛 IOException。
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
        }
        catch { }
    }

    /// <summary>
    /// -cli：复用调用它的 CMD / 终端，绝不新开窗口。
    /// 完全没有控制台可用时（例如从资源管理器直接带参数启动）才兜底分配一个，
    /// 否则输出无处可去。
    /// </summary>
    public static void UseCurrent()
    {
        if (OperatingSystem.IsWindows())
        {
            // 输出或输入被重定向（`> list.txt`、管道）时绝不分配控制台：
            // 那会把已经接好的重定向抢走，结果全跑到一个没人看的新窗口里。
            var redirected = Console.IsOutputRedirected || Console.IsInputRedirected;
            try
            {
                if (!redirected && GetConsoleWindow() == IntPtr.Zero)
                {
                    if (!AttachConsole(AttachParentProcess)) AllocConsole();
                }
            }
            catch { }
            Configure(own: false);
            return;
        }

        Configure(own: false);
    }

    /// <summary>
    /// -wincli：旧行为，独占一个自己新开的控制台窗口（仅 Windows）。
    /// 先 FreeConsole 再 AllocConsole，拿到的是一个干净的新窗口，
    /// 而不是从父 cmd 继承来的那一个。
    /// </summary>
    public static void Dedicated(string title)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                FreeConsole();
                AllocConsole();
                try { SetConsoleTitleW(title); } catch { }
            }
            catch { }
            Configure(own: true);
            return;
        }

        // 其它平台没有「另开一个终端窗口」这种能力，退回当前终端。
        Configure(own: false);
    }

    /// <summary>
    /// -wincli 的旧行为：另起一份自己，让它带着全新的控制台窗口跑，本进程立刻退出。
    ///
    /// 为什么要多起一份：可执行文件现在是控制台子系统，cmd 会等它退出才回到提示符。
    /// 如果就地 AllocConsole，虽然窗口是新的，但原来那个 CMD 会被挂住直到用户退出 CLI，
    /// 和旧版（GUI 子系统，cmd 不等）不一样。这里用 CREATE_NEW_CONSOLE 拉起子进程后立即返回，
    /// 提示符马上还给用户，子进程则独占它自己的窗口。
    /// </summary>
    /// <param name="args">原样透传的参数（不含 -wincli 之外的额外处理）</param>
    /// <param name="marker">第二次启动的标记，子进程看到它就知道"窗口已经是我的了"</param>
    public static bool SpawnDetached(string[] args, string marker)
    {
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;

            var line = new StringBuilder("\"").Append(exe).Append('"');
            foreach (var arg in args)
                line.Append(' ').Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
            line.Append(' ').Append(marker);

            var si = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
            if (!CreateProcessW(exe, line.ToString(), IntPtr.Zero, IntPtr.Zero, false,
                    CreateNewConsole, IntPtr.Zero, null, ref si, out var pi))
                return false;

            try { CloseHandle(pi.hProcess); } catch { }
            try { CloseHandle(pi.hThread); } catch { }
            return true;
        }
        catch { return false; }
    }

    /// <summary>退出时还原父 cmd 的代码页（自己开的窗口随进程退出自动关闭）。</summary>
    public static void Restore()    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (_cpChanged && !_ownConsole)
            {
                SetConsoleOutputCP(_savedOutputCp);
                SetConsoleCP(_savedInputCp);
            }
        }
        catch { }
    }

    /// <summary>
    /// 统一输出编码。
    /// 乱码的原因：StreamWriter 默认 UTF-8 无 BOM，而 cmd 按系统 OEM 代码页
    /// （简体 936 / 繁体 950 / 英文 437）解读字节，中文就整篇变乱码。
    /// Windows 上把控制台代码页与 StreamWriter 一起改成 65001；
    /// Unix 终端本来就是 UTF-8，只统一一下输出编码即可。
    /// </summary>
    private static void Configure(bool own)
    {
        _ownConsole = own;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (!own)
                {
                    _savedOutputCp = GetConsoleOutputCP();
                    _savedInputCp = GetConsoleCP();
                }
                _cpChanged = SetConsoleOutputCP(Utf8CodePage);
                SetConsoleCP(Utf8CodePage);
            }
            catch { }
        }

        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            if (OperatingSystem.IsWindows())
            {
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
                Console.SetIn(new StreamReader(Console.OpenStandardInput(), utf8));
            }
            else
            {
                Console.OutputEncoding = utf8;
            }
        }
        catch (IOException) { }
        catch (PlatformNotSupportedException) { }
    }
}
