"""
Calibrates the Painter curriculum and shows what the stroke budget does.

1. Per lesson, with budgets sampled the way training samples them: how many shapes a scene has, and what a
   greedy painter (tries 300 strokes a turn, keeps the best), random scribbles (with the slot mask) and
   "paint everything sky" (the trap painter-01 fell into) score.
2. A budget sweep on Village scenes: greedy's score at 3, 6, 12, 24, 48 and 96 strokes.
3. A contact sheet (optional): a few Village scenes, the target in the first column, then greedy's painting
   at each budget in the sweep.

    python sim/painter/painter_test.py [scenes per lesson] [sheet.png]
"""
import sys
import numpy as np
import painter_core as P

LESSONS = [("Blocks", 0.0), ("Glow", 0.25), ("Peaks", 0.5), ("Hills", 0.75), ("Village", 1.0)]
SWEEP = [3, 6, 12, 24, 48, 96]


def random_score(tgt, b, rng):
    w = P.weights(tgt)
    cv = np.full_like(tgt, P.UNPAINTED)
    for _ in range(b):
        need = np.nonzero(P.needed(cv, tgt))[0]
        if len(need) == 0:
            break
        u0, v0, u1, v1 = P.box_from_action(rng.integers(P.GX), rng.integers(P.GX), rng.integers(P.GY), rng.integers(P.GY))
        P.paint(cv, (int(rng.integers(3)), int(rng.choice(need)), u0, v0, u1, v1))
    return P.score(cv, tgt, w)


def main():
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 20
    sheet = sys.argv[2] if len(sys.argv) > 2 else None
    rng = np.random.default_rng(7)

    print("Lessons, budgets sampled like training (0.35x-2x the typical budget):")
    print(f"{'lesson':8} {'typical':>7} {'range':>8} {'shapes':>6} {'greedy':>7} {'random':>7} {'sky only':>8}")
    for name, c in LESSONS:
        shapes, gre, rnd, bs, skies = [], [], [], [], []
        for _ in range(n):
            st = P.scene(c, rng)
            tgt = P.render(st)
            b = P.sample_budget(c, rng)
            bs.append(b)
            shapes.append(len(st))
            _, canvas = P.greedy(tgt, b, rng)
            gre.append(P.score(canvas, tgt, P.weights(tgt)))
            rnd.append(random_score(tgt, b, rng))
            sky = np.full_like(tgt, P.SKY)
            skies.append(P.score(sky, tgt, P.weights(tgt)))
        print(f"{name:8} {P.budget(c):7d} {min(bs):3d}-{max(bs):<4d} {np.mean(shapes):6.1f} "
              f"{np.mean(gre):7.3f} {np.mean(rnd):7.3f} {np.mean(skies):8.3f}")

    print("\nVillage, greedy score by budget:")
    m = max(4, n // 3)
    scenes = [P.render(P.scene(1.0, rng)) for _ in range(m)]
    rows = []
    for b in SWEEP:
        sc, paintings = [], []
        for tgt in scenes:
            _, canvas = P.greedy(tgt, b, rng)
            sc.append(P.score(canvas, tgt, P.weights(tgt)))
            paintings.append(canvas)
        rows.append(paintings)
        print(f"  {b:3d} strokes: {np.mean(sc):.3f}")

    if sheet:
        from PIL import Image
        s, gap = 4, 6
        tw, th = P.W * s, P.H * s
        show = min(4, m)
        img = Image.new("RGB", ((len(SWEEP) + 1) * (tw + gap) + gap, show * (th + gap) + gap), (40, 40, 44))
        for r in range(show):
            pal = P.palette(rng)
            pics = [scenes[r]] + [rows[k][r] for k in range(len(SWEEP))]
            for col, a in enumerate(pics):
                im = Image.fromarray((P.to_rgb(a, pal) * 255).astype(np.uint8)).resize((tw, th), Image.NEAREST)
                img.paste(im, (gap + col * (tw + gap), gap + r * (th + gap)))
        img.save(sheet)
        print("wrote", sheet, "(columns: target, then", ", ".join(map(str, SWEEP)), "strokes)")


if __name__ == "__main__":
    main()
