#!/usr/bin/env python3
"""修复 0.1.02 Linux 包在 refresh_release.py 重打包时丢失的执行位。

补回 0755 后同步哈希到哈希清单、update.json、packages.json 与网页静态数据，并重签 update.json。
前置：包内已经有 lpml-package.json。
"""
import hashlib
import json
import os
import shutil
import subprocess
import tarfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PUBLISH = ROOT.parent / "Publish"
WEB = ROOT.parent / "webpage" / "main"
API = WEB / "api" / "v1" / "lpml"
WORK = PUBLISH / "_modes"
VERSION = "0.1.02"
EXES = {"LPML", "LPML.Avalonia"}


def hashes(path):
    h = {"sha1": hashlib.sha1(), "sha256": hashlib.sha256(), "md5": hashlib.md5()}
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            for d in h.values():
                d.update(chunk)
    return {k: v.hexdigest() for k, v in h.items()}


def atomic_replace(src, dst):
    for _ in range(12):
        try:
            os.replace(src, dst)
            return
        except OSError:
            time.sleep(0.4)
    raise OSError("文件被锁定：" + str(dst))


def repack(archive):
    folder = WORK / archive.name[:-len(".tar.gz")]
    if folder.exists():
        shutil.rmtree(folder)
    folder.mkdir(parents=True)
    with tarfile.open(archive, "r:gz") as tf:
        tf.extractall(folder, filter="data")

    tmp = WORK / (archive.name + ".new")
    with tarfile.open(tmp, "w:gz", compresslevel=6) as tf:
        for item in sorted(folder.rglob("*")):
            if not item.is_file():
                continue
            arc = item.relative_to(folder).as_posix()
            ti = tf.gettarinfo(str(item), arcname=arc)
            ti.mode = 0o755 if arc in EXES else 0o644
            ti.uid = ti.gid = 0
            ti.uname = ti.gname = ""
            with item.open("rb") as f:
                tf.addfile(ti, f)
    atomic_replace(tmp, archive)
    return hashes(archive)


def main():
    targets = sorted(PUBLISH.glob(f"LPML-{VERSION}-Avalonia-linux-*.tar.gz"))
    assert len(targets) == 8, f"期望 8 个 Linux 包，实际 {len(targets)}"
    changed = {}
    for archive in targets:
        changed[archive.name] = repack(archive)
        print(f"{archive.name}: {changed[archive.name]['sha256'][:16]}…", flush=True)

    ht = PUBLISH / f"LPML-{VERSION}-Hashes.txt"
    lines = ht.read_text(encoding="utf-8").splitlines()
    for i, line in enumerate(lines):
        if line.startswith("[") and line.endswith("]") and line[1:-1] in changed:
            d = changed[line[1:-1]]
            for j, key in enumerate(("SHA1", "SHA256", "MD5"), 1):
                lines[i + j] = f"{key}: {d[key.lower()]}"
    ht.write_text("\n".join(lines) + "\n", encoding="utf-8")

    for filename in ("update.json", "packages.json"):
        path = API / filename
        doc = json.loads(path.read_text(encoding="utf-8"))
        for item in doc["packages"]:
            if item["package"] in changed:
                d = changed[item["package"]]
                item["sha256"], item["sha1"], item["md5"] = d["sha256"], d["sha1"], d["md5"]
                item["size"] = (PUBLISH / item["package"]).stat().st_size
        path.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    js = WEB / "assets" / "packages-data.js"
    text = js.read_text(encoding="utf-8").strip()
    data = json.loads(text[text.index("=") + 1:-1])
    for item in data:
        if item["package"] in changed:
            d = changed[item["package"]]
            item["sha256"], item["sha1"], item["md5"] = d["sha256"], d["sha1"], d["md5"]
            item["size"] = (PUBLISH / item["package"]).stat().st_size
    js.write_text("window.LPML_PACKAGES = " + json.dumps(data, ensure_ascii=False,
                  separators=(",", ":")) + ";\n", encoding="utf-8")

    key = WEB.parent / "ed25519" / "private.pem"
    pub = WEB.parent / "ed25519" / "public.pem"
    manifest = API / "update.json"
    sig = API / "update.json.sig"
    subprocess.run(["openssl", "pkeyutl", "-sign", "-inkey", str(key), "-rawin",
                    "-in", str(manifest), "-out", str(sig)], check=True)
    subprocess.run(["openssl", "pkeyutl", "-verify", "-pubin", "-inkey", str(pub), "-rawin",
                    "-in", str(manifest), "-sigfile", str(sig)], check=True)
    shutil.rmtree(WORK, ignore_errors=True)
    print("Linux 执行位已修复，哈希已同步，update.json 已重签并验签通过。")


if __name__ == "__main__":
    main()
