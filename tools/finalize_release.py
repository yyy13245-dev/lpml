#!/usr/bin/env python3
"""把已经打包好的 0.1.02 发布数据写进网页与 API，并重签 update.json。

前置：release_pack.py build + package，然后 refresh_release.py（补 lpml-package.json）。
本脚本只做数据同步：哈希、大小、清单、静态页数据、README 哈希，最后只签 update.json。

用法（在 main/ 下）：python tools/finalize_release.py
"""
import hashlib
import json
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PUBLISH = ROOT.parent / "Publish"
WEB = ROOT.parent / "webpage" / "main"
API = WEB / "api" / "v1" / "lpml"
VERSION = "0.1.02"
NUM = 4
TAG = "v" + VERSION
REPO = "https://github.com/yyy13245-dev/lpml/releases/download/" + TAG + "/"
PROXIES = ["https://v6.gh-proxy.org/", "https://gh-proxy.org/"]


def hashes(path):
    h = {"sha1": hashlib.sha1(), "sha256": hashlib.sha256(), "md5": hashlib.md5()}
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            for d in h.values():
                d.update(chunk)
    return {k: v.hexdigest() for k, v in h.items()}


def parse_name(name):
    stem = name[:-len(".tar.gz")] if name.endswith(".tar.gz") else name[:-len(".zip")]
    parts = stem.split("-")
    return {
        "version": VERSION,
        "renderer": parts[2],
        "os": parts[3],
        "arch": parts[4],
        "runtime": parts[5] == "Haveruntime",
        "singlefile": len(parts) > 6 and parts[6] == "Singlefile",
    }


def main():
    archives = sorted(p for p in PUBLISH.glob(f"LPML-{VERSION}-*")
                      if p.suffix in (".zip", ".gz") and "README" not in p.name)
    assert len(archives) == 32, f"期望 32 个发布包，实际 {len(archives)}"

    items = []
    for archive in archives:
        digest = hashes(archive)
        direct = REPO + archive.name
        entry = {
            **parse_name(archive.name),
            "package": archive.name,
            "sha256": digest["sha256"],
            "sha1": digest["sha1"],
            "md5": digest["md5"],
            "size": archive.stat().st_size,
            "urls": [p + direct for p in PROXIES] + [direct],
        }
        items.append(entry)
    by_name = {x["package"]: x for x in items}

    # packages.json：网页与更新器共用的清单
    (API / "packages.json").write_text(
        json.dumps({"version": VERSION, "packages": items}, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8")

    # update.json：保留原有字段顺序，只换版本相关的数据
    manifest_path = API / "update.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    with_runtime = by_name["LPML-0.1.02-WPF-win-x64-Haveruntime.zip"]
    no_runtime = by_name["LPML-0.1.02-WPF-win-x64-Noruntime.zip"]
    manifest["id"] = VERSION
    manifest["num"] = NUM
    manifest["have_runtime_down"] = with_runtime["urls"]
    manifest["have_runtime_sha256"] = with_runtime["sha256"]
    manifest["no_runtime_down"] = no_runtime["urls"]
    manifest["no_runtime_sha256"] = no_runtime["sha256"]
    manifest["packages"] = items
    manifest["update_name_zh"] = "版本更新 V" + VERSION
    manifest["update_name_en"] = "Version Update V" + VERSION
    manifest["update_introduce_zh"] = "./readme_zh.md"
    manifest["update_introduce_en"] = "./readme_en.md"
    manifest["readme_zh"] = "./readme_zh.md"
    manifest["readme_en"] = "./readme_en.md"
    manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # 网页静态数据：链接留空，部署后只填 direct，代理线路由 JS 拼
    web_items = [{k: v for k, v in x.items() if k != "urls"} | {"direct": ""} for x in items]
    (WEB / "assets" / "packages-data.js").write_text(
        "window.LPML_PACKAGES = " + json.dumps(web_items, ensure_ascii=False, separators=(",", ":"))
        + ";\n", encoding="utf-8")

    # README.zip 的静态哈希
    ht = (PUBLISH / f"LPML-{VERSION}-Hashes.txt").read_text(encoding="utf-8")
    section = ht.split(f"[LPML-{VERSION}-README.zip]")[-1]
    readme_sha1 = section.split("SHA1: ")[1].splitlines()[0].strip()
    readme_sha256 = section.split("SHA256: ")[1].splitlines()[0].strip()
    page = WEB / "downlpml.html"
    text = page.read_text(encoding="utf-8")
    for old, new in (("5a2b58eb9eeff1b4f2d3f383789bef05b2411e80", readme_sha1),
                     ("ded10d26ae632a43af15176326b3d0b2ebfb8efe93bed59d1c4e792e0e38a330", readme_sha256)):
        text = text.replace(old, new)
    page.write_text(text, encoding="utf-8")

    # 只签 API 的 update.json
    key = WEB.parent / "ed25519" / "private.pem"
    pub = WEB.parent / "ed25519" / "public.pem"
    sig = API / "update.json.sig"
    subprocess.run(["openssl", "pkeyutl", "-sign", "-inkey", str(key), "-rawin",
                    "-in", str(manifest_path), "-out", str(sig)], check=True)
    subprocess.run(["openssl", "pkeyutl", "-verify", "-pubin", "-inkey", str(pub), "-rawin",
                    "-in", str(manifest_path), "-sigfile", str(sig)], check=True)
    print(f"完成：{len(items)} 个包，num={NUM}，id={VERSION}，update.json 已重签并验签通过")
    print(f"README.zip SHA1={readme_sha1} SHA256={readme_sha256}")


if __name__ == "__main__":
    main()
