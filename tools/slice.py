"""把一整张角色图自动切成一个个独立的姿势。

用法：
    python tools/slice.py <图片> [--out 目录] [--min-gap 10] [--min-size 120]

思路（递归 XY 分割）：
  1. 先求前景掩码。有透明通道就用 alpha；不透明图就用四角颜色当背景色抠。
  2. 横向找"整行都是空"的缝隙切成上下几块，再在每块里纵向找缝隙。
  3. 一直切到切不动，剩下的每块就是一个姿势。
  4. 每块按内容外框裁紧存成单独 PNG，同时输出一张带编号的预览图给人核对。

只在"各姿势互不重叠、背景干净"时可靠。搂在一起的头发、带阴影的地面、
图上的文字标签，都会让切分出错——所以一定要看预览图。
"""

import argparse
import os

import numpy as np
from PIL import Image, ImageDraw


def foreground_mask(im, alpha_thr=25, bg_tol=18):
    """返回 bool 掩码：True 是角色，False 是背景。"""
    a = np.asarray(im.convert("RGBA"))
    alpha = a[:, :, 3]
    if (alpha < 250).any():
        return alpha > alpha_thr

    # 全不透明：拿四角的中位色当背景
    rgb = a[:, :, :3].astype(int)
    corners = np.array([rgb[0, 0], rgb[0, -1], rgb[-1, 0], rgb[-1, -1]])
    bg = np.median(corners, axis=0)
    return np.abs(rgb - bg).sum(axis=2) > bg_tol


def empty_runs(flags, min_gap):
    """在一维 bool 数组里找连续 False 且长度 >= min_gap 的区间。"""
    runs = []
    start = None
    for i, v in enumerate(flags):
        if not v:
            if start is None:
                start = i
        else:
            if start is not None:
                if i - start >= min_gap:
                    runs.append((start, i))
                start = None
    if start is not None and len(flags) - start >= min_gap:
        runs.append((start, len(flags)))
    return runs


def cut(mask, min_gap, min_size, soft=0.06):
    """递归 XY 切分，返回 [(x0, y0, x1, y1), ...]（父坐标）。

    先找"整行/整列全空"的干净缝隙；找不到时（比如头发互相搭着），
    退一步在覆盖密度最低的那一列下刀——密度低于 soft 才算切得动。
    """
    h, w = mask.shape
    if h < min_size or w < min_size:
        return []

    for axis in (0, 1):
        proj = mask.any(axis=1 - axis)
        gaps = empty_runs(proj, min_gap)

        if gaps:
            segs = []
            prev = 0
            for g0, g1 in gaps:
                segs.append((prev, g0))
                prev = g1
            segs.append((prev, len(proj)))
        else:
            segs = soft_segments(mask, axis, min_size, soft)

        if not segs or len(segs) < 2:
            continue

        pieces = []
        for s0, s1 in segs:
            if s1 - s0 < min_size:
                continue
            sub = mask[s0:s1, :] if axis == 0 else mask[:, s0:s1]
            for (x0, y0, x1, y1) in cut(sub, min_gap, min_size, soft):
                if axis == 0:
                    pieces.append((x0, y0 + s0, x1, y1 + s0))
                else:
                    pieces.append((x0 + s0, y0, x1 + s0, y1))
        return pieces

    ys, xs = np.where(mask)
    if len(xs) == 0:
        return []
    return [(int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1)]


def soft_segments(mask, axis, min_size, soft):
    """没有全空缝隙时，按"覆盖最稀"的位置反复下刀。"""
    proj = mask.any(axis=1 - axis)
    n = len(proj)
    # 用前景像素计数（不是 bool），密度更可靠
    counts = mask.sum(axis=1 - axis).astype(float)
    if counts.max() <= 0:
        return []

    span = mask.shape[1 - axis]        # 另一边的长度，用来算密度
    cuts = []
    stack = [(0, n)]
    while stack:
        lo, hi = stack.pop()
        if hi - lo < min_size * 2:
            continue
        a, b = lo + min_size, hi - min_size
        if b <= a:
            continue
        seg = counts[a:b]
        idx = a + int(np.argmin(seg))
        if seg.min() > soft * span:    # 最稀的地方也还是糊的，放弃这一刀
            continue
        cuts.append(idx)
        stack.append((lo, idx))
        stack.append((idx, hi))

    if not cuts:
        return []

    bounds = [0] + sorted(cuts) + [n]
    return [(bounds[i], bounds[i + 1]) for i in range(len(bounds) - 1)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("image")
    ap.add_argument("--out", default="")
    ap.add_argument("--min-gap", type=int, default=10)
    ap.add_argument("--min-size", type=int, default=120)
    ap.add_argument("--soft", type=float, default=0.06)
    ap.add_argument("--regions", default="",
                    help="分区切：x0,y0,x1,y1,soft 用分号隔开；给了就按区域各自切，"
                         "适合疏密差很大的设定表")
    args = ap.parse_args()

    src = Image.open(args.image).convert("RGBA")
    mask = foreground_mask(src)

    boxes = []
    if args.regions:
        for spec in args.regions.split(";"):
            spec = spec.strip()
            if not spec:
                continue
            vals = [float(v) for v in spec.split(",")]
            x0, y0, x1, y1 = int(vals[0]), int(vals[1]), int(vals[2]), int(vals[3])
            soft = vals[4] if len(vals) > 4 else args.soft
            sub = mask[y0:y1, x0:x1]
            for (a0, b0, a1, b1) in cut(sub, args.min_gap, args.min_size, soft):
                boxes.append((a0 + x0, b0 + y0, a1 + x0, b1 + y0))
    else:
        boxes = cut(mask, args.min_gap, args.min_size, args.soft)

    boxes = [b for b in boxes if (b[2] - b[0]) >= args.min_size and (b[3] - b[1]) >= args.min_size]
    boxes.sort(key=lambda b: (b[1] // 100, b[0]))

    outdir = args.out or os.path.splitext(args.image)[0] + "_cut"
    os.makedirs(outdir, exist_ok=True)

    for i, (x0, y0, x1, y1) in enumerate(boxes):
        src.crop((x0, y0, x1, y1)).save(os.path.join(outdir, "part_%02d.png" % (i + 1)))

    preview = src.copy()
    d = ImageDraw.Draw(preview)
    for i, (x0, y0, x1, y1) in enumerate(boxes):
        d.rectangle([x0, y0, x1 - 1, y1 - 1], outline=(255, 60, 60, 255), width=3)
        d.text((x0 + 6, y0 + 6), str(i + 1), fill=(255, 60, 60, 255))
    preview.convert("RGB").save(os.path.join(outdir, "_preview.png"))

    print("切出 %d 块 -> %s" % (len(boxes), outdir))
    for i, b in enumerate(boxes):
        print("  part_%02d  %dx%d  左上(%d,%d)" % (i + 1, b[2] - b[0], b[3] - b[1], b[0], b[1]))


if __name__ == "__main__":
    main()
