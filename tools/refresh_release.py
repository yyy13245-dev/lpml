#!/usr/bin/env python3
"""
给 32 个发布包加 lpml-package.json 记录文件，重打包并重算哈希；
生成网页/更新器共用的 packages.json 与哈希清单，最后重签 update.json。

从 Publish 现有 ZIP/tar.gz 解包 → 加记录文件 → 重打包（覆盖）。
记录文件里的 num 必须与 ReleaseInfo.Num、update.json 的 num 一致。
"""
import hashlib
import json
import os
import re
import shutil
import subprocess
import tarfile
import time
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PUBLISH = ROOT.parent / "Publish"
WEB = ROOT.parent / "webpage" / "main"
WORK = PUBLISH / "_refresh"
VERSION = "0.1.02"
# 更新序号：必须与 src/LPML.Core/Update/ReleaseInfo.cs 的 Num、update.json 的 num 三处一致。
# 启动器只认「API num 严格大于本地记录 num」，数字对不上就会出现漏更新或反复提示。
NUM = 4
RECORD_NAME = "lpml-package.json"
TAG = "v0.1.02"
REPO = "https://github.com/yyy13245-dev/lpml/releases/download/" + TAG + "/"

# ghproxy 拼接风格：与网页 download.js 原风格一致（保留 https:// 前缀在原 URL 内）
PROXIES = [
    "https://v6.gh-proxy.org/",
    "https://gh-proxy.org/",
]


def hashes(path):
    h = {"sha1": hashlib.sha1(), "sha256": hashlib.sha256(), "md5": hashlib.md5()}
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            for d in h.values():
                d.update(chunk)
    return {k: v.hexdigest() for k, v in h.items()}


def parse_name(name):
    """LPML-0.1.02-{UI}-{OS}-{ARCH}-{Haveruntime|Noruntime}[-Singlefile].zip|tar.gz"""
    stem = name
    for ext in (".tar.gz", ".zip"):
        if stem.endswith(ext):
            stem = stem[:-len(ext)]
            break
    parts = stem.split("-")
    # ['LPML','0.1.02','WPF','win','x64','Haveruntime',('Singlefile')]
    ui, os_name, arch, runtime = parts[2], parts[3], parts[4], parts[5]
    singlefile = len(parts) > 6 and parts[6] == "Singlefile"
    return {
        "version": VERSION,
        "renderer": ui,
        "os": os_name,
        "arch": arch,
        "runtime": runtime == "Haveruntime",
        "singlefile": singlefile,
    }


def ghproxy_urls(file_name):
    """按网页原风格拼代理 + 直连三条线路。"""
    direct = REPO + file_name
    return [p + direct for p in PROXIES] + [direct]


def unpack(archive, dest):
    if archive.name.endswith(".tar.gz"):
        with tarfile.open(archive, "r:gz") as tf:
            tf.extractall(dest, filter="data")
    else:
        with zipfile.ZipFile(archive) as zf:
            zf.extractall(dest)


def repack(folder, archive):
    """写到临时文件再替换，绕开杀软对原文件的短暂写锁。"""
    tmp = archive.with_name(archive.name + ".new")
    if tmp.exists():
        try:
            tmp.unlink()
        except OSError:
            pass
    if archive.name.endswith(".tar.gz"):
        with tarfile.open(tmp, "w:gz", compresslevel=6) as tf:
            for item in sorted(folder.rglob("*")):
                if not item.is_file():
                    continue
                arcname = str(item.relative_to(folder)).replace("\\", "/")
                ti = tf.gettarinfo(str(item), arcname=arcname)
                # Windows 上解出来的文件没有执行位，重打包时要把启动器的 0755 写回去
                ti.mode = 0o755 if arcname in ("LPML", "LPML.Avalonia") else 0o644
                ti.uid = ti.gid = 0
                ti.uname = ti.gname = ""
                with item.open("rb") as f:
                    tf.addfile(ti, f)
    else:
        with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
            for item in sorted(folder.rglob("*")):
                if item.is_file():
                    zf.write(item, item.relative_to(folder))

    last = None
    for attempt in range(12):
        try:
            # 原子替换：目标被锁时整体失败，不会丢原包
            os.replace(tmp, archive)
            return
        except OSError as ex:
            last = ex
            time.sleep(1.0)
    raise last


def sign_manifest():
    """只签 update.json 这一个 API JSON；readme、packages.json 都不签。"""
    key = ROOT.parent / "webpage" / "ed25519" / "private.pem"
    pub = ROOT.parent / "webpage" / "ed25519" / "public.pem"
    target = WEB / "api" / "v1" / "lpml" / "update.json"
    sig = target.with_name(target.name + ".sig")
    if not target.exists():
        print("update.json 不存在，跳过签名", flush=True)
        return
    subprocess.run(["openssl", "pkeyutl", "-sign", "-inkey", str(key), "-rawin",
                    "-in", str(target), "-out", str(sig)], check=True)
    subprocess.run(["openssl", "pkeyutl", "-verify", "-pubin", "-inkey", str(pub), "-rawin",
                    "-in", str(target), "-sigfile", str(sig)], check=True)
    print(f"update.json 已重签并验签通过：{sig.name}（{sig.stat().st_size} 字节）", flush=True)


def main():
    WORK.mkdir(parents=True, exist_ok=True)
    archives = [p for p in PUBLISH.glob("LPML-0.1.02-*")
                if p.name.endswith((".zip", ".tar.gz")) and "README" not in p.name]
    archives.sort()
    assert len(archives) == 32, f"期望 32 个包，实际 {len(archives)}"

    packages = []
    locked = []
    for archive in archives:
        info = parse_name(archive.name)

        # 已含记录文件的包直接算哈希，跳过解包/重打包（减少杀软锁冲突、支持断点续跑）
        if archive.name.endswith(".zip"):
            with zipfile.ZipFile(archive) as zf:
                existing = zf.namelist()
        else:
            with tarfile.open(archive, "r:gz") as tf:
                existing = tf.getnames()
        already = any(RECORD_NAME in n for n in existing)

        if not already:
            folder = WORK / archive.name
            if folder.exists():
                shutil.rmtree(folder)
            folder.mkdir(parents=True)
            unpack(archive, folder)

            # 记录文件只描述「我是谁」，不放自身哈希（自引用永远对不上）。
            # 更新器读它拿维度与 num，去服务端清单按维度查 url + sha256。
            record = {"version": VERSION, "num": NUM, **info, "package": archive.name}
            (folder / RECORD_NAME).write_text(
                json.dumps(record, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

            try:
                repack(folder, archive)
            except OSError:
                # 包被锁，跳过加记录文件；仍按当前内容算哈希并进清单，保证 32 包齐全
                locked.append(archive)
                print(f"锁定跳过（未加记录文件）: {archive.name}", flush=True)

        digest = hashes(archive)

        packages.append({
            **info,
            "package": archive.name,
            "sha256": digest["sha256"],
            "sha1": digest["sha1"],
            "md5": digest["md5"],
            "urls": ghproxy_urls(archive.name),
        })
        print(f"{archive.name}: {digest['sha256'][:16]}…", flush=True)

    # 网页/更新器共用清单
    (WEB / "api" / "v1" / "lpml" / "packages.json").write_text(
        json.dumps({"version": VERSION, "packages": packages}, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8")

    # 重算 Hashes.txt
    lines = [f"LPML {VERSION} 发布包哈希校验清单", "=" * 60, ""]
    for p in packages:
        lines += [f"[{p['package']}]", f"SHA1: {p['sha1']}",
                  f"SHA256: {p['sha256']}", f"MD5: {p['md5']}", ""]
    readme = PUBLISH / "README.md"
    readme_zip = PUBLISH / f"LPML-{VERSION}-README.zip"
    for path in (readme, readme_zip):
        d = hashes(path)
        lines += [f"[{path.name}]", f"SHA1: {d['sha1']}",
                  f"SHA256: {d['sha256']}", f"MD5: {d['md5']}", ""]
    (PUBLISH / f"LPML-{VERSION}-Hashes.txt").write_text("\n".join(lines), encoding="utf-8")

    # 清单签名放在最后：update.json 一旦改动就必须重签
    sign_manifest()

    shutil.rmtree(WORK, ignore_errors=True)
    print(f"\n完成：{len(packages)} 包已处理，packages.json 与哈希清单已更新。", flush=True)
    if locked:
        print("以下包被锁定、未加记录文件（清单里用的是旧哈希，需单独重跑）：", flush=True)
        for p in locked:
            print("  " + p.name, flush=True)


if __name__ == "__main__":
    main()
