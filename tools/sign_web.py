#!/usr/bin/env python3
"""
本地给下载回来的 update.json 签名（私钥绝不上云、不进 Release）。

从 CI 发布的附件里下载 web-update.json 到工作目录后：
    python tools/sign_web.py ./web-update.json
输出：./web-update.json.sig（Ed25519，64 字节裸签名，格式与现有 update.json.sig 一致）

验签：
    python tools/sign_web.py ./web-update.json --verify-only
"""
import argparse
import subprocess
from pathlib import Path

KEYS = Path(__file__).resolve().parent.parent.parent / "webpage" / "ed25519"
PRIVATE = KEYS / "private.pem"
PUBLIC = KEYS / "public.pem"


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("manifest", type=Path, help="下载回来的 web-update.json 路径")
    parser.add_argument("--verify-only", action="store_true", help="只验签，不生成签名")
    args = parser.parse_args()

    manifest = args.manifest.resolve()
    sig = manifest.with_suffix(".json.sig")
    if not manifest.is_file():
        raise SystemExit(f"找不到清单：{manifest}")

    if not args.verify_only:
        if not PRIVATE.is_file():
            raise SystemExit(f"找不到本地私钥：{PRIVATE}")
        subprocess.run([
            "openssl", "pkeyutl", "-sign", "-inkey", str(PRIVATE), "-rawin",
            "-in", str(manifest), "-out", str(sig),
        ], check=True)
        print(f"已签名：{sig}")

    if not PUBLIC.is_file():
        raise SystemExit(f"找不到公钥：{PUBLIC}")
    subprocess.run([
        "openssl", "pkeyutl", "-verify", "-pubin", "-inkey", str(PUBLIC), "-rawin",
        "-in", str(manifest), "-sigfile", str(sig),
    ], check=True)
    print("验签通过")


if __name__ == "__main__":
    main()
