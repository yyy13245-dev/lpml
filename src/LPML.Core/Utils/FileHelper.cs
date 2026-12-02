using System.IO.Compression;

namespace LPML.Core.Utils;

public static class FileHelper
{
    public static void EnsureDirectory(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        Directory.CreateDirectory(path);
    }

    public static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// 判断一个已落地的依赖文件是否可用：空文件一律不可用；.jar/.zip 必须是完整 ZIP。
    /// 早期只检查开头 4 字节 PK\x03\x04，截断的归档、只剩一半的 jar、
    /// 以及「前 4 字节碰巧是 PK」的坏文件都会被当成完整文件塞进 classpath，
    /// JVM 读不到 central directory，启动后直接 ClassNotFoundException 退出代码 1。
    /// 这里真正打开一次归档，让 System.IO.Compression 校验目录结构（只读目录，不解压内容）。
    /// </summary>
    public static bool IsUsableLibraryFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0) return false;
            var ext = Path.GetExtension(path);
            if (!string.Equals(ext, ".jar", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase)) return true;
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Count >= 0;
        }
        catch (InvalidDataException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static long GetDirectorySize(string path)
    {
        long size = 0;
        try
        {
            var dir = new DirectoryInfo(path);
            if (!dir.Exists) return 0;
            foreach (var file in dir.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { size += file.Length; } catch (IOException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return size;
    }

    /// <summary>安全文件名：把非法字符替换为下划线，并限制长度。</summary>
    public static string SafeFileName(string name, int maxLength = 80)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var result = new string(chars).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(result)) result = "unnamed";
        if (result.Length > maxLength) result = result[..maxLength];
        return result;
    }

    public static string HumanSize(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.##} {units[unit]}";
    }

    public static string HumanSpeed(double bytesPerSecond)
        => HumanSize((long)bytesPerSecond) + "/s";

    public static string FormatTime(TimeSpan span)
    {
        if (span.TotalSeconds < 0) span = TimeSpan.Zero;
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes:00}:{span.Seconds:00}";
    }

    /// <summary>从 zip 中提取指定条目到目标路径。</summary>
    public static void ExtractEntry(ZipArchive archive, string entryName, string destination)
    {
        var entry = archive.GetEntry(entryName);
        if (entry is null) throw new FileNotFoundException(L.F("String.Core.Err.Zip.EntryMissing", entryName));
        EnsureDirectory(Path.GetDirectoryName(destination));
        entry.ExtractToFile(destination, true);
    }

    public static void ExtractDirectory(ZipArchiveEntry entry, string targetRoot)
    {
        var root = Path.GetFullPath(targetRoot).TrimEnd(Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(targetRoot, entry.FullName));
        // 比较时必须带上目录分隔符：只比 "...\mods" 会让 "...\mods-evil\x" 通过
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        EnsureDirectory(Path.GetDirectoryName(full));
        entry.ExtractToFile(full, true);
    }

    public static async Task<string> ReadAllTextAsync(string path, CancellationToken token = default)
        => await File.ReadAllTextAsync(path, token).ConfigureAwait(false);

    public static async Task WriteAllTextAsync(string path, string content, CancellationToken token = default)
    {
        EnsureDirectory(Path.GetDirectoryName(path));
        await File.WriteAllTextAsync(path, content, token).ConfigureAwait(false);
    }

    public static async Task WriteAllBytesAsync(string path, byte[] content, CancellationToken token = default)
    {
        EnsureDirectory(Path.GetDirectoryName(path));
        await File.WriteAllBytesAsync(path, content, token).ConfigureAwait(false);
    }
}
