"""Draws every handshape in Handshapes.json from the front (as the camera sees it) and from the side.
usage: python render_shapes.py [Handshapes.json] [out.png]"""
import sys
import numpy as np
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from hand import forward, load, overlap

COL = {"arm": "#b9a27f", "thumb": "#d9822b", "index": "#c0392b", "middle": "#27ae60", "ring": "#2e6fd1", "pinky": "#8e44ad"}

shapes = load(sys.argv[1] if len(sys.argv) > 1 else "../../unity_ml-agents_exhibits/Assets/Exhibits/Fingerspell/Handshapes.json")
names = list(shapes)
cols = 7
rows = (len(names) + cols - 1) // cols
fig, axes = plt.subplots(rows * 2, cols, figsize=(cols * 2.2, rows * 4.4))
for ax in axes.flat:
    ax.set_axis_off()

for i, name in enumerate(names):
    segs, kp, n, up, (wrist, R) = forward(shapes[name])
    r, c = (i // cols) * 2, i % cols
    for view, ax in ((0, axes[r][c]), (1, axes[r + 1][c])):
        # front: screen (x, y), depth z (nearer camera = smaller z, drawn last)
        # side:  seen from the viewer's right: screen (-z, y)... camera on the left, depth -x
        def proj(p):
            return (p[0], p[1]) if view == 0 else (p[2], p[1])
        depth = (lambda p: -p[2]) if view == 0 else (lambda p: p[0])
        palm = [wrist + R @ np.array(v) for v in [(0.03, 0, 0), (0.027, 0.093, 0), (0.008, 0.097, 0),
                                                 (-0.011, 0.093, 0), (-0.028, 0.083, 0), (-0.03, 0, 0)]]
        items = [(depth(np.mean(palm, axis=0)), "palm", palm)]
        for s in segs:
            items.append((depth((s[1] + s[2]) / 2), "seg", s))
        items.sort(key=lambda t: t[0])
        for _, kind, it in items:
            if kind == "palm":
                xy = np.array([proj(p) for p in it])
                ax.fill(xy[:, 0], xy[:, 1], color="#e8d3b0", ec="#8a6d45", lw=0.8, zorder=1)
            else:
                f, a, b, rad = it
                pa, pb = proj(a), proj(b)
                ax.plot([pa[0], pb[0]], [pa[1], pb[1]], color=COL[f], lw=rad * 900, solid_capstyle="round",
                        alpha=0.9, zorder=2)
        ax.set_aspect("equal")
        cx, cy = proj(wrist)
        ax.set_xlim(cx - 0.13, cx + 0.13)
        ax.set_ylim(cy - 0.10, cy + 0.17)
        if view == 0:
            ax.set_title(f"{name}  ov {overlap(segs)*1000:.0f}mm", fontsize=9)
        else:
            ax.set_title("side", fontsize=7, color="#777")
plt.tight_layout()
out = sys.argv[2] if len(sys.argv) > 2 else "handshapes.png"
plt.savefig(out, dpi=70)
print("saved", out)
