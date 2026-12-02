using LPML.App.Avalonia.Data;

namespace LPML.App.Avalonia.Localization;

/// <summary>
/// 语言包读取器。词条由 tools/embed_docs.py 从 WPF 的 Locales/*.xaml 生成到
/// EmbeddedLocales.cs，运行时只查 C# 字典——输出目录里没有 .xaml 语言包文件，
/// 单文件发布不会因此多带资源。
/// </summary>
public static class Lang
{
    /// <summary>当前语言（zh-CN / en-US）。</summary>
    public static string Current { get; private set; } = "zh-CN";

    public static void Initialize(string? language = null)
        => Current = (language ?? DetectFromSettings()) == "en-US" ? "en-US" : "zh-CN";

    /// <summary>取词条；缺失时原样返回键名，和 Core 的 L 行为一致。</summary>
    public static string T(string key)
        => EmbeddedLocales.Get(Current).TryGetValue(key, out var value) ? value : key;

    /// <summary>带 {0} {1} 占位符的词条。</summary>
    public static string F(string key, params object[] args)
    {
        var text = T(key);
        try { return string.Format(text, args); }
        catch (FormatException) { return text; }
    }

    /// <summary>设置还没加载时按系统语言猜一个，错误只影响文案，不影响功能。</summary>
    private static string DetectFromSettings()
    {
        try
        {
            var culture = System.Globalization.CultureInfo.CurrentUICulture;
            return culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en-US";
        }
        catch { return "zh-CN"; }
    }
}
