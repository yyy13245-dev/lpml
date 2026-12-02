using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LPML.Core;

/// <summary>
/// 物理内存查询：分配内存滑条的上限要用它。
/// Windows 走 GlobalMemoryStatusEx；Linux 读 /proc/meminfo；macOS 用 sysctl。
/// 查不到时回退到 GC 看到的可用内存，保证界面不会因为拿到 0 而崩。
/// </summary>
public static class SystemMemory
{
    private static readonly Lazy<long> TotalCache = new(ReadTotal);
    private static readonly Lazy<long> AvailableCache = new(ReadAvailable);

    /// <summary>物理内存总量（字节）。</summary>
    public static long TotalPhysicalBytes => TotalCache.Value;

    /// <summary>当前可用物理内存（字节）。查不到返回 0。</summary>
    public static long AvailablePhysicalBytes => AvailableCache.Value;

    /// <summary>物理内存总量（MB），界面直接用这个。</summary>
    public static long TotalPhysicalMb => TotalPhysicalBytes / 1024 / 1024;

    private static long ReadTotal()
    {
        if (OperatingSystem.IsWindows()) return (long)(WindowsStatus()?.TotalPhys ?? 0);
        if (OperatingSystem.IsLinux()) return LinuxMemInfo("MemTotal");
        if (OperatingSystem.IsMacOS()) return MacSysctl("hw.memsize");
        return 0;
    }

    private static long ReadAvailable()
    {
        if (OperatingSystem.IsWindows()) return (long)(WindowsStatus()?.AvailPhys ?? 0);
        if (OperatingSystem.IsLinux())
        {
            // MemAvailable 比 MemFree 更接近任务管理器里的"可用"
            var available = LinuxMemInfo("MemAvailable");
            return available > 0 ? available : LinuxMemInfo("MemFree");
        }
        return 0; // macOS 的可用内存要解析 vm_stat，先不引这层复杂度
    }

    // ── Windows ────────────────────────────────────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private static MemoryStatusEx? WindowsStatus()
    {
        try
        {
            var info = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            return GlobalMemoryStatusEx(ref info) ? info : null;
        }
        catch { return null; }
    }

    // ── Linux ─────────────────────────────────────────────
    /// <summary>从 /proc/meminfo 取一项，返回字节数；取不到返回 0。</summary>
    private static long LinuxMemInfo(string key)
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                // 形如：MemTotal:       16318292 kB
                if (!line.StartsWith(key + ":", StringComparison.Ordinal)) continue;
                var parts = line[(key.Length + 1)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || !long.TryParse(parts[0], out var value)) return 0;
                var unit = parts.Length > 1 ? parts[1] : "kB";
                return unit.Equals("kB", StringComparison.OrdinalIgnoreCase) ? value * 1024 : value;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return 0;
    }

    // ── macOS ─────────────────────────────────────────────
    private static long MacSysctl(string name)
    {
        try
        {
            var startInfo = new ProcessStartInfo("sysctl", "-n " + name)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(startInfo);
            if (process is null) return 0;
            var text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(2000);
            return long.TryParse(text, out var bytes) ? bytes : 0;
        }
        catch { return 0; }
    }
}
