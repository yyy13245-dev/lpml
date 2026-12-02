using System.Diagnostics;

namespace LPML.Core.Utils;

/// <summary>
/// 调系统默认程序打开目录 / 链接。以前各处直接写 explorer.exe，
/// 换成 Avalonia 跑在 Linux 上就没有这个 exe 了，统一收口到这里。
/// </summary>
public static class ShellHelper
{
    /// <summary>在文件管理器里打开目录（不存在则先建）。</summary>
    public static void OpenDirectory(string path)
    {
        FileHelper.EnsureDirectory(path);

        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
            return;
        }

        // macOS 用 open，Linux 用 xdg-open；两者都支持目录参数
        var opener = OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        Process.Start(new ProcessStartInfo(opener, path) { UseShellExecute = true });
    }

    /// <summary>用默认浏览器打开链接。</summary>
    public static void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
