using System.IO;

namespace LPML.App.Cli;

/// <summary>
/// 命令行模式的整屏操作。
/// 新版 -cli 直接复用调用它的 CMD / 终端，启动时先清屏，
/// 让转义码画出来的固定分区从左上角铺开，而不是压在原来的提示符下面。
/// </summary>
internal static class CliScreen
{
    /// <summary>
    /// 清屏并把光标归位。优先走 ANSI（同时顺便开启虚拟终端支持），
    /// 没有 ANSI 时退回 Console.Clear()；输出被重定向时什么都不做，
    /// 免得把用户要保存的文件内容清掉。
    /// </summary>
    public static void Clear()
    {
        if (Console.IsOutputRedirected) return;

        try
        {
            if (ReplConsole.TryEnableAnsi())
            {
                Console.Write("\u001b[2J\u001b[H");
                Console.Out.Flush();
                return;
            }
        }
        catch (IOException)
        {
            return;
        }

        try { Console.Clear(); } catch (IOException) { }
    }
}
