#!/usr/bin/env python3
"""把 docs/<语言>/<文档>.md 转成静态网页并同步到 webpage/main。

软件内置文档（EmbeddedDocuments.cs）与网页文档共用这份 Markdown 源，
本脚本保证网页 8 页（4 篇文档 × 中英文）与软件当前文档一致。
产物是纯静态 HTML：不读取安装包、不依赖样本文件、不需要运行时请求。

用法（在仓库根目录 main/ 下）：python tools/gen_web_docs.py
"""
import html
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WEB = ROOT.parent / "webpage" / "main"
DOCS = ROOT / "docs"
SLUGS = ("readme", "guide", "agreement", "markdown")

TITLES = {
    ("zh", "readme"): "LPML 项目说明 — LPML",
    ("zh", "guide"): "LPML 使用说明 — LPML",
    ("zh", "agreement"): "用户协议与免责声明 — LPML",
    ("zh", "markdown"): "Markdown 语法支持 — LPML",
    ("en", "readme"): "LPML README — LPML",
    ("en", "guide"): "LPML User Guide — LPML",
    ("en", "agreement"): "User Agreement and Disclaimer — LPML",
    ("en", "markdown"): "Markdown Syntax — LPML",
}
DESCS = {
    "readme": ("项目说明、特性、目录结构与许可信息", "Project overview, features, layout and licensing"),
    "guide": ("使用说明", "User guide"),
    "agreement": ("用户协议与免责声明", "User agreement and disclaimer"),
    "markdown": ("Markdown 语法支持", "Supported Markdown syntax"),
}
NAV = {
    "zh": ("主页", "下载", "资料", "Github", "夜间模式", "English"),
    "en": ("Home", "Downloads", "Docs", "Github", "Dark mode", "中文"),
}
FOOT = {
    "zh": ("下载", "此网站由", "托管", "此网站由 AI 辅助生成"),
    "en": ("Downloads", "Hosted by", "", "This site was built with AI assistance"),
}


def esc(text, attr=False):
    return html.escape(text, quote=attr)


def rewrite(url, lang):
    if url.startswith("/DISCLAIMER.md"):
        return "doc-" + lang + "-agreement.html"
    if url.startswith("/LICENSE"):
        return "jump.html?to=github.com/yyy13245-dev/lpml/blob/main/LICENSE"
    if url.startswith("/NOTICE"):
        return "jump.html?to=github.com/yyy13245-dev/lpml/blob/main/NOTICE"
    return url


def inline(text, lang):
    out, i = [], 0
    while i < len(text):
        ch = text[i]
        if ch == "`":
            end = text.find("`", i + 1)
            if end > i:
                out.append("<code>" + esc(text[i + 1:end]) + "</code>")
                i = end + 1
                continue
        if text.startswith("**", i):
            end = text.find("**", i + 2)
            if end > i:
                out.append("<strong>" + inline(text[i + 2:end], lang) + "</strong>")
                i = end + 2
                continue
        if ch == "*":
            end = text.find("*", i + 1)
            if end > i:
                out.append("<em>" + inline(text[i + 1:end], lang) + "</em>")
                i = end + 1
                continue
        if ch == "[":
            m = re.match(r"\[([^\]]+)\]\(([^)]+)\)", text[i:])
            if m:
                out.append('<a href="' + esc(rewrite(m.group(2), lang), True) + '">'
                           + inline(m.group(1), lang) + "</a>")
                i += m.end()
                continue
        if text.startswith("<http", i):
            end = text.find(">", i)
            if end > i:
                url = text[i + 1:end]
                out.append('<a href="' + esc(url, True) + '">' + esc(url) + "</a>")
                i = end + 1
                continue
        out.append(esc(ch))
        i += 1
    return "".join(out)


def plain(text):
    text = re.sub(r"`([^`]*)`", r"\1", text)
    text = re.sub(r"\*\*([^*]*)\*\*", r"\1", text)
    text = re.sub(r"\*([^*]*)\*", r"\1", text)
    text = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", text)
    return esc(text)


def convert(md, lang):
    lines = md.replace("\r\n", "\n").lstrip("\ufeff").split("\n")
    body, toc = [], []
    counter = 0
    para, quote, table, code = [], [], [], None
    stacks = []  # [tag, indent, has_open_li]

    def flush_para():
        if para:
            body.append("<p>" + inline(" ".join(para).strip(), lang) + "</p>")
            para.clear()

    def flush_quote():
        if quote:
            body.append("<blockquote>")
            for line in quote:
                body.append("<p>" + inline(line.strip(), lang) + "</p>")
            body.append("</blockquote>")
            quote.clear()

    def flush_list():
        while stacks:
            tag, _indent, has_li = stacks.pop()
            if has_li:
                body.append("</li>")
            body.append("</" + tag + ">")

    def flush_table():
        if not table:
            return
        rows = [[c.strip() for c in line.strip().strip("|").split("|")] for line in table]
        table.clear()
        if len(rows) >= 2 and all(re.fullmatch(r":?-{2,}:?", c) for c in rows[1]):
            head, data = rows[0], rows[2:]
        else:
            head, data = rows[0], rows[1:]
        out = ['<div class="table-wrap"><table><thead><tr>']
        out += ["<th>" + inline(c, lang) + "</th>" for c in head]
        out.append("</tr></thead><tbody>")
        for row in data:
            out.append("<tr>")
            out += ["<td>" + inline(c, lang) + "</td>" for c in row]
            out.append("</tr>")
        out.append("</tbody></table></div>")
        body.append("".join(out))

    def flush_all():
        flush_para()
        flush_quote()
        flush_list()
        flush_table()

    def append_to_li(text):
        for index in range(len(body) - 1, -1, -1):
            if body[index].startswith("<li>"):
                body[index] += " " + text
                return
        body.append("<p>" + text + "</p>")

    for line in lines:
        stripped = line.strip()
        if code is not None:
            if stripped.startswith("```") or stripped.startswith("~~~"):
                body.append("<pre><code>" + esc("\n".join(code)) + "</code></pre>")
                code = None
            else:
                code.append(line)
            continue

        fence = re.match(r"^\s*(`{3,}|~{3,})", line)
        if fence:
            flush_all()
            code = []
            continue

        if not stripped:
            flush_para()
            flush_quote()
            flush_list()
            flush_table()
            continue

        heading = re.match(r"^(#{1,6})\s+(.*)$", stripped)
        if heading:
            flush_all()
            level, text = len(heading.group(1)), heading.group(2)
            if level == 1:
                body.append("<h1>" + inline(text, lang) + "</h1>")
            else:
                counter += 1
                sec = "sec-" + str(counter)
                toc.append((level, sec, plain(text)))
                body.append(f'<h{level} id="{sec}">' + inline(text, lang) + f"</h{level}>")
            continue

        if re.fullmatch(r"(-{3,}|\*{3,}|_{3,})", stripped):
            flush_all()
            body.append("<hr>")
            continue

        if stripped.startswith(">"):
            flush_para()
            flush_list()
            flush_table()
            quote.append(stripped[1:].strip())
            continue

        if stripped.startswith("|"):
            flush_para()
            flush_quote()
            flush_list()
            table.append(stripped)
            continue

        item = re.match(r"^(\s*)([-*+]|\d+\.)\s+(.*)$", line)
        if item:
            flush_para()
            flush_quote()
            flush_table()
            indent = len(item.group(1).replace("\t", "  "))
            tag = "ol" if re.match(r"\d+\.", item.group(2)) else "ul"
            while stacks and stacks[-1][1] > indent:
                _t, _i, has_li = stacks.pop()
                if has_li:
                    body.append("</li>")
                body.append("</" + _t + ">")
            if not stacks or stacks[-1][1] < indent:
                body.append("<" + tag + ">")
                stacks.append([tag, indent, False])
            if stacks[-1][2]:
                body.append("</li>")
            body.append("<li>" + inline(item.group(3), lang))
            stacks[-1][2] = True
            continue

        # 列表项的续行：Markdown 里用两个空格缩进，必须并回同一个 <li>
        if stacks and line.startswith((" ", "\t")) and stripped:
            append_to_li(inline(stripped, lang))
            continue

        flush_list()
        flush_table()
        flush_quote()
        para.append(stripped)

    flush_all()
    toc_html = "".join(
        f'<a class="toc-link toc-l{level}" href="#{sec}">{text}</a>'
        for level, sec, text in toc)
    return toc_html, "\n".join(body)


def render(lang, slug, toc, body):
    zh = lang == "zh"
    home, downloads, docs, github, dark, toggle = NAV[lang]
    foots, hosted, hosted_tail, byai = FOOT[lang]
    langname = "中文" if zh else "English"
    other = ("doc-en-" if zh else "doc-zh-") + slug + ".html"
    other_text = "English version →" if zh else "中文版本 →"
    desc = DESCS[slug][0 if zh else 1]
    return f'''<!doctype html>
<html lang="{'zh-CN' if zh else 'en'}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{esc(TITLES[(lang, slug)])}</title>
<meta name="description" content="{esc(desc, True)}">
<link rel="stylesheet" href="assets/style.css">
<link rel="stylesheet" href="assets/readme.css">
<script src="assets/i18n.js"></script>
<script src="assets/theme.js"></script>
</head>
<body data-page="doc" data-doc-lang="{lang}" data-doc-slug="{slug}">
<header class="topbar">
  <a class="brand" href="index.html" aria-label="LPML">
    <img class="logo" src="assets/lpml-logo.png" alt="LPML">
    <span>LPML</span>
  </a>
  <nav class="nav">
    <a class="nav-link" href="index.html" data-i18n="nav.home">{home}</a>
    <a class="nav-link" href="downlpml.html" data-i18n="nav.download">{downloads}</a>
    <a class="nav-link is-active" href="docs.html" data-i18n="nav.docs">{docs}</a>
    <a class="nav-link" href="togithub.html" data-i18n="nav.github">{github}</a>
    <button type="button" class="theme-toggle" data-theme-toggle>{dark}</button>
    <button type="button" class="lang-toggle" data-lang-toggle>{toggle}</button>
  </nav>
</header>
<main class="wrap doc-layout">
  <aside class="doc-side">
    <a class="doc-back" href="docs.html" data-i18n="doc.back">{'← 返回资料' if zh else '← Back to docs'}</a>
    <div class="doc-meta"><span class="doc-lang">{langname}</span><span data-i18n="doc.reading">{'在线阅读' if zh else 'Read online'}</span></div>
    <a class="doc-otherlang" href="{other}">{other_text}</a>
    <details class="doc-toc" open><summary class="toc-title" data-i18n="doc.toc">{'目录' if zh else 'Contents'}</summary>
{toc}
    </details>
  </aside>
  <article class="md-body">
{body}

  </article>
</main>
<footer class="footer">
  <div class="foot-links">
    <span class="foot-label" data-i18n="foot.download">{foots}</span>
    <a href="docs.html" data-i18n="foot.readme">readme</a>
    <a href="jump.html?to=github.com/yyy13245-dev/lpml" data-i18n="foot.github">github</a>
  </div>
  <div class="foot-brand">
    <img class="logo" src="assets/lpml-logo.png" alt="LPML">
    <span>Let's Play Minecraft Launcher</span>
  </div>
  <div class="foot-meta">
    <span><span data-i18n="foot.hosted">{hosted}</span> <a href="jump.html?to=www.cloudflare.com">Cloudflare →</a> <span data-i18n="foot.hosted.tail">{hosted_tail}</span></span>
    <span data-i18n="foot.byai">{byai}</span>
  </div>
</footer>
<script src="assets/site.js"></script>
<script src="assets/readme.js"></script>
</body>
</html>
'''


def main():
    for lang in ("zh", "en"):
        for slug in SLUGS:
            md = (DOCS / ("zh-CN" if lang == "zh" else "en-US") / (slug + ".md")).read_text(encoding="utf-8-sig")
            toc, body = convert(md, lang)
            target = WEB / f"doc-{lang}-{slug}.html"
            target.write_text(render(lang, slug, toc, body), encoding="utf-8")
            print(f"{target.name}: {body.count(chr(60))} tags, {toc.count('toc-link')} toc entries")


if __name__ == "__main__":
    main()
