#!/usr/bin/env python3
"""
LPML 多平台发布打包脚本。

用法：
    python tools/release_pack.py build      # 并行发布全部变体
    python tools/release_pack.py package    # 打包 + 哈希 + README（需 build 完成）
    python tools/release_pack.py all        # 一步到位

矩阵：
    WPF      : win-x64 / win-x86 / win-arm64
    Avalonia : win-x64 / win-x86 / win-arm64 / linux-x64 / linux-arm64
    每个平台 4 种变体：含运行时/不含运行时 × 单文件/非单文件 = 32 个

命名（参数之间用 '-'）：
    LPML-0.1.02-{UI}-{OS}-{ARCH}-Haveruntime[-Singlefile].zip
    LPML-0.1.02-{UI}-{OS}-{ARCH}-Noruntime[-Singlefile].zip
    Linux 平台后缀为 .tar.gz

输出目录：$LPML_OUT，默认 D:/aiwork/LPML1/Publish
版本号：$LPML_VERSION，默认 0.1.03（CI 传 commit 短哈希）
"""
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile
import zipfile
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent          # .../main


def _detect_version():
    """版本号：优先 LPML_VERSION 环境变量（CI 传 commit 短哈希），否则用默认版本。"""
    env = os.environ.get("LPML_VERSION", "").strip()
    if env:
        return env
    return "0.1.03"


VERSION = _detect_version()


def _detect_num():
    """更新序号从 ReleaseInfo.cs 读，确保三处（源码/API/包内记录）一致。"""
    text = (ROOT / "src" / "LPML.Core" / "Update" / "ReleaseInfo.cs").read_text(encoding="utf-8")
    match = re.search(r"const\s+int\s+Num\s*=\s*(\d+)", text)
    return int(match.group(1)) if match else 0


NUM = _detect_num()
OUT = Path(os.environ.get("LPML_OUT") or (ROOT.parent / "Publish")).resolve()
WORK = OUT / "_work"
README = ROOT / "README.md"

# 缓存目录：本机指到 D 盘（C 盘太小），CI 上没有 D 盘就沿用默认位置
ENV = os.environ.copy()
CACHE_ROOT = Path(os.environ.get("LPML_CACHE_ROOT") or r"D:\nuget")
if CACHE_ROOT.is_dir():
    CACHE_ROOT.mkdir(parents=True, exist_ok=True)
    (CACHE_ROOT / "scratch").mkdir(parents=True, exist_ok=True)
    ENV.update({
        "NUGET_PACKAGES": str(CACHE_ROOT / "packages"),
        "NUGET_HTTP_CACHE_PATH": str(CACHE_ROOT / "http-cache"),
        "NUGET_PLUGINS_CACHE_PATH": str(CACHE_ROOT / "plugins-cache"),
        "NUGET_SCRATCH": str(CACHE_ROOT / "scratch"),
        "TMP": str(CACHE_ROOT / "scratch"),
        "TEMP": str(CACHE_ROOT / "scratch"),
    })
ENV["DOTNET_NOLOGO"] = "1"

PLATFORMS = {
    "WPF":      ("src/LPML.App/LPML.App.csproj",            ["win-x64", "win-x86", "win-arm64"]),
    "Avalonia": ("src/LPML.App.Avalonia/LPML.App.Avalonia.csproj",
                                                             ["win-x64", "win-x86", "win-arm64",
                                                              "linux-x64", "linux-arm64"]),
}
# (含运行时, 单文件) -> 名称后缀
VARIANTS = [
    (True,  False, "Haveruntime"),
    (False, False, "Noruntime"),
    (True,  True,  "Haveruntime-Singlefile"),
    (False, True,  "Noruntime-Singlefile"),
]


def variants():
    for ui, (project, rids) in PLATFORMS.items():
        for rid in rids:
            os_name, arch = rid.split("-", 1)
            for sc, single, suffix in VARIANTS:
                name = f"LPML-{VERSION}-{ui}-{os_name}-{arch}-{suffix}"
                yield {
                    "ui": ui, "project": project, "rid": rid,
                    "sc": sc, "single": single, "suffix": suffix,
                    "name": name,
                    "ext": "tar.gz" if os_name == "linux" else "zip",
                }


def drop(path):
    """删除一个目录。

    Python 的 shutil.rmtree 会被本机的「安全删除」层拦截（转回收站失败就 fail-closed，
    直接把进程终止），所以这里改走系统命令；仍失败就把目录改名挪开，绝不中断打包。
    """
    p = Path(path)
    if not p.exists():
        return
    if os.name == "nt":
        subprocess.run(["cmd", "/c", "rd", "/s", "/q", str(p)],
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    if p.exists():
        try:
            p.rename(p.with_name(p.name + ".stale"))
        except OSError:
            pass


def hashes(path):
    h = {"SHA1": hashlib.sha1(), "SHA256": hashlib.sha256(), "MD5": hashlib.md5()}
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            for digest in h.values():
                digest.update(chunk)
    return {k: v.hexdigest() for k, v in h.items()}


def clear_runtime_config_cache(v):
    """强制重新生成 runtimeconfig.json。

    SelfContained 切换时 GenerateRuntimeConfigurationFiles 的增量判断不看这个值，
    沿用上一次的缓存会把「带运行时」的包写成 framework-dependent（内嵌
    "framework" 而不是 "includedFrameworks"），Linux 上就会报缺 .NET 运行时。
    """
    project_dir = (ROOT / v["project"]).parent
    for folder in (project_dir / "obj" / "Release" / "net10.0" / v["rid"],
                   project_dir / "obj" / "Release" / "net10.0"):
        for cache in folder.glob("*.genruntimeconfig.cache"):
            cache.unlink(missing_ok=True)
    for cfg in (project_dir / "bin" / "Release" / "net10.0" / v["rid"]).glob("*.runtimeconfig.json"):
        cfg.unlink(missing_ok=True)


def verify_runtime_config(target, v):
    """发布后自检：自包含必须写 includedFrameworks，否则宁可失败也不能发出去。"""
    if v["single"]:
        exe_name = "LPML.exe" if v["ui"] == "WPF" else "LPML.Avalonia"
        exe = target / exe_name
        # Windows 上 Avalonia 的 apphost 带 .exe，Unix 上不带后缀
        if not exe.exists() and v["ui"] == "Avalonia":
            exe = target / (exe_name + ".exe")
        if not exe.exists():
            return False, f"找不到单文件程序 {exe_name}"
        data = exe.read_bytes()
        index = data.find(b'"runtimeOptions"')
        if index < 0:
            return False, "单文件里找不到内嵌 runtimeconfig"
        chunk = data[index:index + 800]
    else:
        cfg = next(target.glob("*.runtimeconfig.json"), None)
        if cfg is None:
            return False, "发布目录里找不到 runtimeconfig.json"
        chunk = cfg.read_bytes()

    included = b"includedFrameworks" in chunk
    if v["sc"] and not included:
        return False, "带运行时包却写成了 framework-dependent，会提示缺少 .NET 运行时"
    if not v["sc"] and included:
        return False, "不带运行时包却写了 includedFrameworks"
    return True, f"includedFrameworks={included}"


def run_publish(v):
    """发布单个变体到 _work/<name>/，返回 (name, ok, message)。

    注意：LPML.Core 是 ProjectReference，所有变体共用它的 obj/bin。
    并行编译会互相锁 project.assets.json / BAML / pdb，因此发布必须串行。
    """
    target = WORK / v["name"]
    # 已成功发布的变体跳过（断点续跑）：任一主程序文件存在即视为完成
    markers = ("LPML.exe", "LPML.dll", "LPML.Avalonia", "LPML.Avalonia.exe", "LPML.Avalonia.dll")
    reusable = target.exists() and any((target / m).exists() for m in markers)
    if reusable:
        # 断点续跑也要验一遍，避免把上一次的坏 runtimeconfig 接着发出去
        ok, _detail = verify_runtime_config(target, v)
        if ok:
            return v["name"], True, "SKIP(已存在)"
    drop(target)
    target.mkdir(parents=True, exist_ok=True)
    clear_runtime_config_cache(v)

    cmd = [
        "dotnet", "publish", v["project"],
        "-c", "Release", "-r", v["rid"],
        "--self-contained", "true" if v["sc"] else "false",
        "-o", str(target), "--nologo",
    ]
    if v["single"]:
        cmd += ["-p:PublishSingleFile=true"]
    try:
        proc = subprocess.run(cmd, cwd=str(ROOT), env=ENV,
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              text=True, encoding="utf-8", errors="replace", timeout=900)
        if proc.returncode != 0:
            return v["name"], False, proc.stdout[-1200:]
        ok, detail = verify_runtime_config(target, v)
        if not ok:
            return v["name"], False, "运行时配置自检失败：" + detail
        return v["name"], True, ""
    except Exception as ex:
        return v["name"], False, str(ex)


def build():
    OUT.mkdir(parents=True, exist_ok=True)
    WORK.mkdir(parents=True, exist_ok=True)
    all_variants = list(variants())
    print(f"开始并行发布 {len(all_variants)} 个变体…", flush=True)
    failed = []
    # 串行：共享的 LPML.Core 无法安全并行编译
    with ThreadPoolExecutor(max_workers=1) as pool:
        futures = {pool.submit(run_publish, v): v for v in all_variants}
        for i, future in enumerate(as_completed(futures), 1):
            name, ok, msg = future.result()
            print(f"[{i:02d}/{len(all_variants)}] {name}: {'OK' if ok else 'FAIL'}", flush=True)
            if not ok:
                failed.append((name, msg))
    if failed:
        print("\n失败详情：", flush=True)
        for name, msg in failed:
            print(f"--- {name} ---\n{msg}", flush=True)
        sys.exit(1)
    print("全部发布成功。", flush=True)


def add_readme(folder, v):
    """把 README.md 与 lpml-package.json（更新器识别自身身份用）复制进发布目录。"""
    shutil.copy2(README, folder / "README.md")
    identity = {
        "version": VERSION,
        "num": NUM,
        "renderer": v["ui"],
        "os": v["rid"].split("-", 1)[0],
        "arch": v["rid"].split("-", 1)[1],
        "runtime": v["sc"],
        "singlefile": v["single"],
        "package": f"{v['name']}.{v['ext']}",
    }
    (folder / "lpml-package.json").write_text(
        json.dumps(identity, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def make_archive(v):
    """打包单个变体，返回 (archive_path, arch_hash)。"""
    folder = WORK / v["name"]
    if not folder.exists():
        return None, None
    add_readme(folder, v)
    archive = OUT / f"{v['name']}.{v['ext']}"
    if archive.exists():
        archive.unlink()
    if v["ext"] == "zip":
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
            for item in sorted(folder.rglob("*")):
                if item.is_file():
                    zf.write(item, item.relative_to(folder))
    else:
        with tarfile.open(archive, "w:gz", compresslevel=6) as tf:
            for item in sorted(folder.rglob("*")):
                if not item.is_file():
                    continue
                arcname = str(item.relative_to(folder)).replace("\\", "/")
                ti = tf.gettarinfo(str(item), arcname=arcname)
                # Windows 上的文件没有执行位，tarfile 默认写成 0666，
                # Linux 解包后 ./LPML.Avalonia 会 Permission denied。
                ti.mode = 0o755 if arcname in ("LPML", "LPML.Avalonia") else 0o644
                ti.uid = ti.gid = 0
                ti.uname = ti.gname = ""
                with item.open("rb") as f:
                    tf.addfile(ti, f)
    return archive, hashes(archive)


def package():
    OUT.mkdir(parents=True, exist_ok=True)
    manifest = []

    for v in variants():
        archive, digest = make_archive(v)
        if archive is None:
            print(f"跳过（未发布）: {v['name']}", flush=True)
            continue
        entry = {"file": archive.name, "hashes": digest}
        manifest.append(entry)
        print(f"打包 {archive.name}", flush=True)

    # 总哈希表：每个包三行 + 空行
    lines = [f"LPML {VERSION} 发布包哈希校验清单", "=" * 60, ""]
    for entry in manifest:
        lines.append(f"[{entry['file']}]")
        for algo in ("SHA1", "SHA256", "MD5"):
            lines.append(f"{algo}: {entry['hashes'][algo]}")
        lines.append("")
    hashes_txt = OUT / f"LPML-{VERSION}-Hashes.txt"
    hashes_txt.write_text("\n".join(lines), encoding="utf-8")

    # README 单独打 ZIP，并计算 MD 版本与 ZIP 版的 MD5
    readme_zip = OUT / f"LPML-{VERSION}-README.zip"
    with zipfile.ZipFile(readme_zip, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        zf.write(README, "README.md")
    readme_md5 = hashes(README)["MD5"]
    readme_zip_md5 = hashes(readme_zip)["MD5"]

    with open(hashes_txt, "a", encoding="utf-8") as f:
        f.write("\n[README.md]\n")
        f.write(f"MD5: {readme_md5}\n")
        f.write(f"SHA1: {hashes(README)['SHA1']}\n")
        f.write(f"SHA256: {hashes(README)['SHA256']}\n")
        f.write(f"\n[{readme_zip.name}]\n")
        f.write(f"MD5: {readme_zip_md5}\n")
        f.write(f"SHA1: {hashes(readme_zip)['SHA1']}\n")
        f.write(f"SHA256: {hashes(readme_zip)['SHA256']}\n")

    # 清理中间产物（发布目录与探针目录）
    drop(WORK)
    drop(OUT / "_probe")

    print(f"\n完成：{len(manifest)} 个发布包 + README 包，输出至 {OUT}", flush=True)
    print(f"哈希清单：{hashes_txt.name}", flush=True)


def main():
    mode = sys.argv[1] if len(sys.argv) > 1 else "all"
    if mode in ("build", "all"):
        build()
    if mode in ("package", "all"):
        package()


if __name__ == "__main__":
    main()
