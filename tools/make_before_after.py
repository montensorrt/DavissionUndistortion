#!/usr/bin/env python3
"""生成"去畸变前/后"对比图（用于人工核对 + 文档配图）。

左 = raw BMP，右 = undistorted PNG，上 = 整图缩略（2x2 下采样），下 = 1:1 局部裁剪。
用法：
  python Algorithms/undistortion/tools/make_before_after.py \
    --raw  dataset/.../30-1/raw/A1/Davisson[...][...][...][APD2644021_A1_PIC_1_1][...].bmp \
    --undis dataset/.../30-1/undistorted/A1/APD2644021_A1_PIC_1_1.png \
    --out  Algorithms/undistortion/document/assets/undis_ee3_30-1_before_after.jpg
"""
from __future__ import annotations

import argparse
from pathlib import Path

import cv2
import numpy as np


def read_gray(path: Path) -> np.ndarray:
    buf = np.frombuffer(path.read_bytes(), dtype=np.uint8)
    img = cv2.imdecode(buf, cv2.IMREAD_UNCHANGED)
    if img is None:
        raise SystemExit(f"读图失败: {path}")
    return img if img.ndim == 2 else cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)


def label(img: np.ndarray, text: str) -> np.ndarray:
    out = img.copy()
    cv2.rectangle(out, (0, 0), (out.shape[1], 34), 0, -1)
    cv2.putText(out, text, (10, 25), cv2.FONT_HERSHEY_SIMPLEX, 0.8, 255, 2, cv2.LINE_AA)
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--raw", type=Path, required=True)
    ap.add_argument("--undis", type=Path, required=True)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--crop", type=int, nargs=4, default=(1800, 1400, 1200, 900),
                    metavar=("X", "Y", "W", "H"), help="1:1 裁剪框，默认 (1800,1400,1200,900)")
    ap.add_argument("--thumb", type=float, default=0.25, help="整图缩略比例")
    args = ap.parse_args()

    raw = read_gray(args.raw)
    und = read_gray(args.undis)
    if raw.shape != und.shape:
        raise SystemExit(f"尺寸不一致: raw {raw.shape} vs undis {und.shape}")

    def thumb(img: np.ndarray) -> np.ndarray:
        return cv2.resize(img, None, fx=args.thumb, fy=args.thumb, interpolation=cv2.INTER_AREA)

    x, y, w, h = args.crop
    top = np.hstack([label(thumb(raw), "RAW"), label(thumb(und), "UNDISTORTED")])
    bot = np.hstack([label(raw[y:y + h, x:x + w].copy(), "RAW 1:1"),
                     label(und[y:y + h, x:x + w].copy(), "UNDISTORTED 1:1")])
    # 上下两行宽度可能不同（缩略图行 vs 1:1 裁剪行），右侧补黑对齐
    width = max(top.shape[1], bot.shape[1])
    def pad(row: np.ndarray) -> np.ndarray:
        if row.shape[1] == width:
            return row
        return np.hstack([row, np.zeros((row.shape[0], width - row.shape[1]), np.uint8)])
    top, bot = pad(top), pad(bot)
    gap = np.zeros((16, width), np.uint8)
    canvas = np.vstack([top, gap, bot])

    args.out.parent.mkdir(parents=True, exist_ok=True)
    ok, buf = cv2.imencode(".jpg", canvas, [cv2.IMWRITE_JPEG_QUALITY, 92])
    if not ok:
        raise SystemExit("jpeg 编码失败")
    args.out.write_bytes(buf.tobytes())

    diff = np.abs(raw.astype(np.int16) - und.astype(np.int16))
    print(f"[ok] {args.out}  canvas={canvas.shape[1]}x{canvas.shape[0]}")
    print(f"[diff] 完全一致像素 {float((diff == 0).mean()) * 100:.2f}% | "
          f"mean|d|={diff.mean():.2f} max={int(diff.max())} | "
          f"raw mean/std={raw.mean():.1f}/{raw.std():.1f} | undis mean/std={und.mean():.1f}/{und.std():.1f}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
