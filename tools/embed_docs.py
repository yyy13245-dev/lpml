#!/usr/bin/env python3
"""把 Markdown / 法律文本生成到 src/LPML.App/Data/EmbeddedDocuments.cs。

目的：这些文件不再以独立文件形式拷进输出目录，单文件打包时就没有
「非代码文件」的麻烦。文档仍然是纯 Markdown 源文件，改完跑一次本脚本即可。

用法（在仓库根目录 main/ 下）：
    python tools/embed_docs.py
"""
import io
import json
import os
import re
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TARGET = os.path.join(ROOT, "src", "LPML.App", "Data", "EmbeddedDocuments.cs")
LOCALE_TARGET = os.path.join(ROOT, "src", "LPML.App.Avalonia", "Data", "EmbeddedLocales.cs")
XAML_KEY = "{http://schemas.microsoft.com/winfx/2006/xaml}Key"


def read(relative):
    with io.open(os.path.join(ROOT, relative), "r", encoding="utf-8-sig", newline="") as handle:
        return handle.read().replace("\r\n", "\n")


def raw(text):
    """C# 原始字符串字面量：引号长度取内容里最长连续引号 + 1，且至少 3 个。"""
    longest = max((len(match.group(0)) for match in re.finditer(r'"+', text)), default=0)
    quotes = '"' * max(3, longest + 1)
    return quotes + "\n" + text + "\n" + quotes


def build():
    lines = [
        "using System.Collections.Generic;",
        "",
        "namespace LPML.App.Data;",
        "",
        "/// <summary>",
        "/// 内置文档的唯一数据源。所有 Markdown 与法律文本在这里以 C# 字符串字面量保存，",
        "/// 编译时直接进程序集，输出目录里不再有 .md / LICENSE / NOTICE 这些独立文件，",
        "/// 单文件发布不会因为「非代码文件」失败。",
        "/// </summary>",
        "/// <remarks>",
        "/// 本文件由 tools/embed_docs.py 从 docs/&lt;语言&gt;/*.md、DISCLAIMER.md、LICENSE、NOTICE 生成。",
        "/// 改文档后重新生成一次，不要手改这里的字符串。",
        "/// </remarks>",
        "public static class EmbeddedDocuments",
        "{",
        "    private static readonly Dictionary<string, string> Texts = new(StringComparer.OrdinalIgnoreCase)",
        "    {",
    ]

    for language in ("zh-CN", "en-US"):
        for name in ("agreement.md", "guide.md", "markdown.md", "readme.md"):
            lines.append('        ["%s/%s"] = %s,' % (language, name, raw(read("docs/%s/%s" % (language, name)))))
            lines.append("")

    lines += [
        "    };",
        "",
        "    /// <summary>返回指定语言的文档正文；不存在返回 null。</summary>",
        "    public static string? Get(string language, string fileName)",
        "        => Texts.TryGetValue(language + \"/\" + fileName, out var text) ? text : null;",
        "",
        "    /// <summary>先取指定语言，缺失时回退另一种语言。</summary>",
        "    public static string? GetWithFallback(string language, string fileName)",
        "    {",
        "        var primary = Get(language, fileName);",
        "        if (primary is not null) return primary;",
        "        return Get(language == \"en-US\" ? \"zh-CN\" : \"en-US\", fileName);",
        "    }",
        "",
        "    /// <summary>该语言下可用的文档文件名。</summary>",
        "    public static IEnumerable<string> Names(string language)",
        "    {",
        "        foreach (var key in Texts.Keys)",
        "        {",
        "            var parts = key.Split('/');",
        "            if (parts.Length == 2 && string.Equals(parts[0], language, StringComparison.OrdinalIgnoreCase))",
        "                yield return parts[1];",
        "        }",
        "    }",
        "",
        "    /// <summary>完整免责声明（原 DISCLAIMER.md）。</summary>",
        "    public const string Disclaimer = %s;" % raw(read("DISCLAIMER.md")),
        "",
        "    /// <summary>GPL-3.0 完整许可文本（原 LICENSE）。</summary>",
        "    public const string License = %s;" % raw(read("LICENSE")),
        "",
        "    /// <summary>版权与署名（原 NOTICE）。</summary>",
        "    public const string Notice = %s;" % raw(read("NOTICE")),
        "}",
        "",
    ]
    return "\n".join(lines)


def build_locales():
    """Avalonia 版语言包也做成 C#，运行时不再依赖输出目录的 .xaml 文件。"""
    dictionaries = []
    for language, source in (("zh-CN", "zh-CN"), ("en-US", "en-US")):
        tree = ET.parse(os.path.join(ROOT, "src", "LPML.App", "Locales", source + ".xaml"))
        entries = []
        for element in tree.getroot().iter():
            key = element.get(XAML_KEY)
            if key:
                entries.append((key, element.text or ""))
        field = "Zh" if language == "zh-CN" else "En"
        dictionaries.append("    private static readonly Dictionary<string, string> %s = new(StringComparer.Ordinal)" % field)
        dictionaries.append("    {")
        for key, value in entries:
            dictionaries.append("        [%s] = %s," % (
                json.dumps(key, ensure_ascii=False), json.dumps(value, ensure_ascii=False)))
        dictionaries.append("    };")
        dictionaries.append("")

    return "\n".join([
        "using System.Collections.Generic;",
        "",
        "namespace LPML.App.Avalonia.Data;",
        "",
        "/// <summary>",
        "/// Avalonia 版语言包：由 tools/embed_docs.py 从 WPF 的 Locales/*.xaml 生成。",
        "/// 两个 UI 共用同一份文案源文件，且运行时都不依赖磁盘上的 .xaml / .md。",
        "/// </summary>",
        "public static class EmbeddedLocales",
        "{",
    ] + dictionaries + [
        "    /// <summary>按语言取词条表；未知语言回退中文。</summary>",
        "    public static IReadOnlyDictionary<string, string> Get(string language)",
        "        => language == \"en-US\" ? En : Zh;",
        "}",
        "",
    ])


if __name__ == "__main__":
    os.makedirs(os.path.dirname(TARGET), exist_ok=True)
    with io.open(TARGET, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(build())
    print("已生成：" + TARGET)

    os.makedirs(os.path.dirname(LOCALE_TARGET), exist_ok=True)
    with io.open(LOCALE_TARGET, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(build_locales())
    print("已生成：" + LOCALE_TARGET)
