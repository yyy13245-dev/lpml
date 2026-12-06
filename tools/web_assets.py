#!/usr/bin/env python3
"""
从 Release 目录下的 32 个发布包生成网页 / 更新器用的 JSON 数据。

不签名：私钥只在本地，签名由 tools/sign_web.py 在下载回文件后完成。
输出文件名统一 web- 前缀，作为 Release 附件上传：
    web-packages.json      网页下载页用的清单
    web-update.json        更新器清单（待本地签名）
    web-update_i_zh.json   中文更新说明
    web-update_i_en.json   英文更新说明
    web-packages-data.js   下载页静态数据（链接直达）
"""
import hashlib
import json
import re
from pathlib import Path

REPO = "https://github.com/yyy13245-dev/lpml/releases/download/"
PROXIES = ["https://v6.gh-proxy.org/", "https://gh-proxy.org/"]
NAME_RE = re.compile(
    r"^LPML-(?P<version>.+)-(?P<renderer>WPF|Avalonia)-(?P<os>win|linux)-"
    r"(?P<arch>x64|x86|arm64)-(?P<runtime>Haveruntime|Noruntime)"
    r"(?:-(?P<single>Singlefile))?\.(?P<ext>zip|tar\.gz)$"
)


def hashes(path: Path) -> dict:
    h = {"sha1": hashlib.sha1(), "sha256": hashlib.sha256(), "md5": hashlib.md5()}
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            for d in h.values():
                d.update(chunk)
    return {k: v.hexdigest() for k, v in h.items()}


def read_num() -> int:
    text = (Path(__file__).resolve().parent.parent /
            "src/LPML.Core/Update/ReleaseInfo.cs").read_text(encoding="utf-8")
    match = re.search(r"const\s+int\s+Num\s*=\s*(\d+)", text)
    return int(match.group(1)) if match else 0


def collect(dist: Path, version: str) -> list[dict]:
    items = []
    base = REPO + version + "/"
    for path in sorted(dist.iterdir()):
        if not path.is_file():
            continue
        m = NAME_RE.match(path.name)
        if not m:
            continue
        digest = hashes(path)
        direct = base + path.name
        items.append({
            "version": version,
            "renderer": m.group("renderer"),
            "os": m.group("os"),
            "arch": m.group("arch"),
            "runtime": m.group("runtime") == "Haveruntime",
            "singlefile": bool(m.group("single")),
            "package": path.name,
            "sha256": digest["sha256"],
            "sha1": digest["sha1"],
            "md5": digest["md5"],
            "size": path.stat().st_size,
            "urls": [p + direct for p in PROXIES] + [direct],
        })
    if len(items) != 32:
        raise SystemExit(f"期望 32 个发布包，实际 {len(items)} 个（目录：{dist}）")
    return items


def generate(dist: Path, version: str, body: str) -> list[Path]:
    """生成网页数据文件，返回生成的文件列表。"""
    items = collect(dist, version)
    by_name = {item["package"]: item for item in items}
    num = read_num()
    with_runtime = by_name.get(f"LPML-{version}-WPF-win-x64-Haveruntime.zip")
    no_runtime = by_name.get(f"LPML-{version}-WPF-win-x64-Noruntime.zip")
    if not with_runtime or not no_runtime:
        raise SystemExit("缺少 WPF-win-x64 基准包，无法生成 update.json 的整包下载地址")

    write_json(dist / "web-packages.json", {"version": version, "packages": items})

    update = {
        "name": "LPML",
        "id": version,
        "num": num,
        "have_runtime_down": with_runtime["urls"],
        "have_runtime_sha256": with_runtime["sha256"],
        "no_runtime_down": no_runtime["urls"],
        "no_runtime_sha256": no_runtime["sha256"],
        "packages": items,
        "update_name_zh": "版本更新 V" + version,
        "update_name_en": "Version Update V" + version,
        "update_introduce_zh": "./update_i_zh.json",
        "update_introduce_en": "./update_i_en.json",
        "readme_zh": "./update_i_zh.json",
        "readme_en": "./update_i_en.json",
        "github": "https://github.com/yyy13245-dev/lpml",
        "have": True,
        "important": 3,
    }
    write_json(dist / "web-update.json", update)

    intro = {"update_mean": "./update.json", "main": body}
    write_json(dist / "web-update_i_zh.json", intro)
    write_json(dist / "web-update_i_en.json", intro)

    # 下载页静态数据：只留直达链接，ghproxy 由 download.js 统一拼前缀
    web_items = [
        {k: v for k, v in item.items() if k != "urls"} | {"direct": item["urls"][-1]}
        for item in items
    ]
    (dist / "web-packages-data.js").write_text(
        "window.LPML_PACKAGES = " +
        json.dumps(web_items, ensure_ascii=False, separators=(",", ":")) + ";\n",
        encoding="utf-8")

    return [dist / name for name in (
        "web-packages.json", "web-update.json", "web-update_i_zh.json",
        "web-update_i_en.json", "web-packages-data.js")]


def write_json(path: Path, data) -> None:
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    import sys
    dist = Path(sys.argv[1])
    version = sys.argv[2]
    body = Path(sys.argv[3]).read_text(encoding="utf-8") if len(sys.argv) > 3 else ""
    for p in generate(dist, version, body):
        print(p)
