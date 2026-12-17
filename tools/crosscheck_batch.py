#!/usr/bin/env python3
"""交叉校验：用 Python/C ABI（pinned 零拷贝路径）重算同一张图，与 C# batch 输出的 PNG 逐像素比对。

两条路径（C# 托管 Mat → 库内 pinned 暂存；Python → cudaHostAlloc 零拷贝）在验收口径里
应当是**逐字节一致**的，所以这里要求 exact=100%。任何差异都说明某条路径的搬运/尺寸有 bug。

用法：
  python Algorithms/undistortion/tools/crosscheck_batch.py \
    --raw dataset/.../30-1/raw --out dataset/.../30-1/undistorted \
    --matrix Algorithms/undistortion_standaloneV0/botong25 [--samples 6]
"""
from __future__ import annotations

import argparse
import importlib.util
import re
from pathlib import Path

BRACKET_RE = re.compile(r"\[([^\]]*)\]")
ROOT = Path(__file__).resolve().parents[3]


def load_batch_module():
    path = ROOT / "Algorithms/undistortion/scripts/undist_batch.py"
    spec = importlib.util.spec_from_file_location("undist_batch", path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--raw", type=Path, required=True)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--matrix", type=Path, default=ROOT / "Algorithms/undistortion_standaloneV0/botong25")
    ap.add_argument("--name-bracket", type=int, default=4)
    ap.add_argument("--samples", type=int, default=6)
    args = ap.parse_args()

    ub = load_batch_module()
    dll = ub.load_dll(ub.DLL)

    import ctypes as C
    import numpy as np

    files = sorted(p for p in args.raw.rglob("*.bmp") if p.is_file())
    if not files:
        raise SystemExit(f"{args.raw} 下没有 bmp")
    step = max(1, len(files) // args.samples)
    picks = files[::step][: args.samples]

    width, height = 5120, 4096
    opt = ub.UndistOptions(memory_mode=1, device_id=0, channels=1, log_level=0)
    ctx = C.c_void_p()
    rc = dll.undist_create(str(args.matrix).encode(), width, height, C.byref(opt), None, C.byref(ctx))
    if rc != 0:
        raise SystemExit(f"undist_create rc={rc}: {dll.undist_get_error(ctx)}")

    npx = width * height
    cudart = ub.Cudart()
    src_p = cudart.alloc(npx)
    dst_p = cudart.alloc(npx)
    if src_p is None or dst_p is None:
        raise SystemExit("cudaHostAlloc 失败，无法走零拷贝路径")
    timing = ub.UndistTiming()

    worst = 0
    try:
        print(f"{'image':40s} {'exact%':>8s} {'mean|d|':>8s} {'max':>4s} {'ge2':>5s}")
        for src in picks:
            rel_dir = src.parent.relative_to(args.raw)
            hits = BRACKET_RE.findall(src.stem)
            name = hits[args.name_bracket - 1] if len(hits) >= args.name_bracket else src.stem
            png = args.out / rel_dir / (name + ".png")
            if not png.exists():
                print(f"  !! 缺输出 {png}")
                worst = 999
                continue

            img = ub.imread_gray(src)
            C.memmove(src_p, img.ctypes.data, npx)
            rc2 = dll.undist_process(ctx, src_p, width, dst_p, width, 1, C.byref(timing))
            if rc2 != 0:
                raise SystemExit(f"undist_process rc={rc2}: {dll.undist_get_error(ctx)}")
            ref = np.frombuffer((C.c_ubyte * npx).from_address(dst_p.value),
                                np.uint8).reshape(height, width)

            got = ub.imread_gray(png)
            d = np.abs(got.astype(np.int16) - ref.astype(np.int16))
            exact = float((d == 0).mean()) * 100
            ge2 = int((d >= 2).sum())
            worst = max(worst, int(d.max()))
            print(f"{str(rel_dir / name):40s} {exact:8.2f} {float(d.mean()):8.4f} "
                  f"{int(d.max()):4d} {ge2:5d}")
    finally:
        dll.undist_release(ctx)
        cudart.free(src_p)
        cudart.free(dst_p)

    ok = worst == 0
    print(f"\n[{'PASS' if ok else 'FAIL'}] 最大绝对差 = {worst}（要求 0：两条搬运路径逐字节一致）")
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
