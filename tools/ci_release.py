#!/usr/bin/env python3
"""
LPML 合并自动发版脚本（CI 用，也可本地跑）。

版本号 = v<语义版本>-<commit 短哈希>，例如 v0.1.04-f261304。
语义版本取自 src/LPML.Core/Update/ReleaseInfo.cs 的 Version，
要升语义版本就改那个常量；哈希每次自动取当前 commit。

做的事：
    1. 算版本号
    2. 发布说明 = 最新一条 commit 的完整说明 + 固定的下载提示
    3. 调 release_pack.py 打包 32 个变体 + 本地哈希清单
    4. 生成网页数据（packages.json / update.json / 更新说明 / packages-data.js），
       作为 Release 附件上传；签名不在 CI 做，私钥留在本地。

用法：
    python tools/ci_release.py                 # 打包 + 生成网页数据
    python tools/ci_release.py --body-only     # 只预览发布说明
    python tools/ci_release.py --print-version # 只打印版本号
"""
import os
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent            # .../main
DIST = Path(os.environ.get("LPML_OUT") or (ROOT / "dist")).resolve()
RELEASE_INFO = ROOT / "src" / "LPML.Core" / "Update" / "ReleaseInfo.cs"

# 发布说明里的固定提示，{软件版本} 会替换成实际版本号（含 v 前缀）
FOOTER = """请按照自己的电脑选择文件下载，名称：
LPML-{软件版本}-{{渲染器}}-{{适用系统}}-{{适用架构}}-{{自包含}}-{{单文件(非单文件打包无此参数）}}
自包含打包无需下载 .NET 10 runtime，非单文件请到 .NET 10 下载页下载"""


def run(cmd: list[str], check: bool = True) -> str:
    result = subprocess.run(
        cmd, cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace"
    )
    if check and result.returncode != 0:
        sys.stderr.write(f"命令失败：{' '.join(cmd)}\n{result.stderr}\n")
        sys.exit(result.returncode)
    return result.stdout


def detect_version() -> str:
    """LPML_VERSION 优先；否则用 ReleaseInfo 的语义版本 + commit 短哈希。"""
    env = os.environ.get("LPML_VERSION", "").strip()
    if env:
        return env
    text = RELEASE_INFO.read_text(encoding="utf-8")
    # ReleaseInfo 只存语义版本，哈希一律取本次运行时的最新 HEAD
    match = re.search(r"const\s+string\s+Version\s*=\s*\"v?(\d+\.\d+\.\d+)", text)
    if not match:
        sys.stderr.write("ReleaseInfo.cs 里找不到语义版本，请设置 LPML_VERSION\n")
        sys.exit(2)
    sha = run(["git", "rev-parse", "--short=7", "HEAD"], check=False).strip()
    if not sha:
        sys.stderr.write("取不到 commit 哈希，请设置 LPML_VERSION\n")
        sys.exit(2)
    return f"v{match.group(1)}-{sha}"


def latest_commit_body() -> str:
    """最新一条 commit 的完整说明（多次 commit 合并推送时取最新的那条）。"""
    body = run(["git", "log", "-1", "--pretty=%B"], check=False).strip()
    return body or "（无 commit 说明）"


def build_body(version: str) -> str:
    return f"{latest_commit_body()}\n\n---\n\n{FOOTER.format(软件版本=version)}\n"


def export_github_env(version: str) -> None:
    env_file = os.environ.get("GITHUB_ENV")
    if env_file:
        with open(env_file, "a", encoding="utf-8") as f:
            f.write(f"LPML_VERSION={version}\n")


def main() -> None:
    version = detect_version()
    if "--print-version" in sys.argv:
        print(version)
        return

    body = build_body(version)
    DIST.mkdir(parents=True, exist_ok=True)
    (DIST / "release_body.md").write_text(body, encoding="utf-8")

    print(f"版本号：{version}")
    if "--body-only" in sys.argv:
        print("-" * 60)
        print(body)
        return

    export_github_env(version)

    env = os.environ.copy()
    env.update({"LPML_VERSION": version, "LPML_OUT": str(DIST)})
    pack = ROOT / "tools" / "release_pack.py"
    print(f"开始打包，输出到 {DIST} …", flush=True)
    code = subprocess.run([sys.executable, str(pack), "all"], cwd=ROOT, env=env).returncode
    if code != 0:
        sys.exit(code)

    # 网页数据不在这里签名，私钥留在本地
    sys.path.insert(0, str(ROOT / "tools"))
    import web_assets
    extra = web_assets.generate(DIST, version, body)
    print(f"网页数据已生成：{', '.join(p.name for p in extra)}")

    assets = sorted(p for p in DIST.iterdir() if p.is_file())
    total = sum(p.stat().st_size for p in assets)
    print(f"\n完成：{len(assets)} 个附件，合计 {total / (1 << 20):.1f} MB")


if __name__ == "__main__":
    main()
