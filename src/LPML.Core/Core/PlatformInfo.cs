namespace LPML.Core;

/// <summary>
/// 平台差异的集中出口。Core 里凡是"Windows 什么样、其它平台什么样"的判断，
/// 尽量都收在这里或 OperatingSystem.IsXxx() 上，避免散落在业务代码里。
/// </summary>
public static class PlatformInfo
{
    /// <summary>是否为类 Unix 平台（Linux / macOS / FreeBSD）。</summary>
    public static bool IsUnix => !OperatingSystem.IsWindows();

    /// <summary>
    /// 启动器自身的可执行文件名。Windows 是 LPML.exe，其它平台按惯例不带后缀。
    /// 自更新、守护进程接力都靠它找"自己"。
    /// </summary>
    public static string ExecutableFileName => OperatingSystem.IsWindows() ? "LPML.exe" : "LPML";

    /// <summary>
    /// 目录项是否为「可执行程序」：Windows 看 .exe 后缀，Unix 看可执行位。
    /// 自更新清理旧文件、找新包入口都用这个判断，不能只认 .exe。
    /// </summary>
    public static bool IsProgramFile(string path)
    {
        if (OperatingSystem.IsWindows())
            return string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

        try
        {
            var mode = File.GetUnixFileMode(path);
            return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>解压出来的文件补上可执行位（Unix 生效，Windows 空实现）。</summary>
    public static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
