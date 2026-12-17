#!/usr/bin/env python3
"""校验 `Undistortion.Tools batch` 的输出：结构 1:1、改名规则、尺寸一致、无多余/缺失文件。

只读文件头（BMP / PNG 的 IHDR），不解码像素，几百张也是秒级。

用法：
  python Algorithms/undistortion/tools/check_batch_output.py \
    --raw dataset/.../30-1/raw --out dataset/.../30-1/undistorted \
    [--pattern *.bmp] [--ext .png] [--name-bracket 4] [--json 报告.json]

退出码：0 全部通过；1 有缺失/多余/尺寸不符/改名不符。
"""
from __future__ import annotations

import argparse
import json
import re
import struct
import sys
from pathlib import Path

BRACKET_RE = re.compile(r"\[([^\]]*)\]")


def png_size(path: Path) -> tuple[int, int, int, int]:
    """返回 (width, height, bit_depth, color_type)。color_type 0 = 灰度。"""
    head = path.read_bytes()[:33]
    if head[:8] != b"\x89PNG\r\n\x1a\n" or head[12:16] != b"IHDR":
        raise ValueError(f"不是合法 PNG: {path}")
    width, height = struct.unpack(">II", head[16:24])
    bit_depth, color_type = head[24], head[25]
    return width, height, bit_depth, color_type


def bmp_size(path: Path) -> tuple[int, int, int]:
    """返回 (width, height, bit_count)。"""
    with path.open("rb") as f:
        head = f.read(30)
    if head[:2] != b"BM":
        raise ValueError(f"不是合法 BMP: {path}")
    width, height = struct.unpack("<ii", head[18:26])
    bit_count = struct.unpack("<H", head[28:30])[0]
    return width, abs(height), bit_count


def expected_name(stem: str, bracket: int) -> tuple[str, bool]:
    hits = BRACKET_RE.findall(stem)
    if len(hits) >= bracket:
        value = hits[bracket - 1].strip()
        if value:
            return value, True
    return stem, False


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--raw", type=Path, required=True)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--pattern", default="*.bmp")
    ap.add_argument("--ext", default=".png")
    ap.add_argument("--name-bracket", type=int, default=4)
    ap.add_argument("--json", type=Path, default=None)
    args = ap.parse_args()

    if not args.out.is_dir():
        raise SystemExit(f"输出目录不存在: {args.out}")

    ins = sorted(p for p in args.raw.rglob(args.pattern) if p.is_file())
    if not ins:
        raise SystemExit(f"{args.raw} 下没有 {args.pattern}")

    missing: list[str] = []
    dim_bad: list[str] = []
    name_bad: list[str] = []
    expected: set[Path] = set()
    enum_case: dict[str, int] = {}
    fallback = 0

    for src in ins:
        rel_dir = src.parent.relative_to(args.raw)
        name, ok = expected_name(src.stem, args.name_bracket)
        if not ok:
            fallback += 1
        dst = args.out / rel_dir / (name + args.ext)
        expected.add(dst.resolve())
        enum_case[str(rel_dir)] = enum_case.get(str(rel_dir), 0) + 1

        if not dst.exists():
            missing.append(str(dst))
            continue
        if dst.name != name + args.ext:
            name_bad.append(str(dst))
        sw, sh, sbits = bmp_size(src)
        dw, dh, dbits, ctype = png_size(dst)
        if args.ext.lower() == ".png":
            if (sw, sh) != (dw, dh) or dbits != 8 or ctype != 0:
                dim_bad.append(f"{dst} raw={sw}x{sh}/{sbits}bit out={dw}x{dh}/{dbits}bit/type{ctype}")
        elif (sw, sh) != (dw, dh):
            dim_bad.append(f"{dst} raw={sw}x{sh} out={dw}x{dh}")

    actual = {p.resolve() for p in args.out.rglob("*") if p.is_file()}
    extra = sorted(str(p) for p in actual - expected)

    ok = not (missing or dim_bad or name_bad or extra)
    print(f"[in ] {len(ins)} 个 {args.pattern} | {len(enum_case)} 个子目录")
    for d, n in sorted(enum_case.items()):
        print(f"       {d or '.':16s} {n:4d}")
    print(f"[out] {len(actual)} 个文件 | 期望 {len(expected)} | 缺失 {len(missing)} | "
          f"多余 {len(extra)} | 尺寸/位深不符 {len(dim_bad)} | 改名不符 {len(name_bad)} | "
          f"中括号回退 {fallback}")
    for tag, rows in (("缺失", missing), ("多余", extra), ("尺寸", dim_bad), ("改名", name_bad)):
        for r in rows[:10]:
            print(f"  [{tag}] {r}")
    print(f"[{'PASS' if ok else 'FAIL'}]")

    if args.json:
        args.json.parent.mkdir(parents=True, exist_ok=True)
        args.json.write_text(json.dumps({
            "raw": str(args.raw), "out": str(args.out), "pattern": args.pattern,
            "ext": args.ext, "name_bracket": args.name_bracket,
            "inputs": len(ins), "outputs": len(actual), "expected": len(expected),
            "per_dir": enum_case, "missing": missing, "extra": extra,
            "dim_mismatch": dim_bad, "name_mismatch": name_bad,
            "bracket_fallback": fallback, "passed": ok,
        }, indent=2, ensure_ascii=False), encoding="utf-8")
        print(f"[json] {args.json}")

    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
