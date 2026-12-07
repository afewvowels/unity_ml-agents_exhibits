"""
Python twin of FingerspellAgent's world (timeline, joint motion, reward), for checking the reward scale and
the handshapes without Unity. Drives it with the same "perfect signer" heuristic as the agent's Heuristic().
usage: python env.py [Handshapes.json]
"""
import math
import random
import sys
import numpy as np
from hand import JOINTS, LIMITS, forward, load, overlap

LOW = np.array([LIMITS[j][0] for j in JOINTS], float)
HIGH = np.array([LIMITS[j][1] for j in JOINTS], float)
MAXSPD = np.array([LIMITS[j][2] for j in JOINTS], float)
GAIN, SPINUP, DT = 14.0, 0.06, 0.02


def smooth(x): return x * x * (3 - 2 * x)
def inv_lerp(a, b, v): return min(max((v - a) / (b - a), 0.0), 1.0)


class Timeline:
    def __init__(self): self.e = []
    @property
    def end(self): return 0.0 if not self.e else self.e[-1][2] + self.e[-1][3]
    def add(self, shape, letter, dur, motion=None): self.e.append((shape, letter, self.end, dur, motion))

    def index_at(self, t):
        for i in range(len(self.e) - 1, -1, -1):
            if t >= self.e[i][2]: return i
        return 0

    def target_at(self, shapes, t):
        shape, letter, start, dur, motion = self.e[self.index_at(t)]
        q = np.array([shapes[shape][j] for j in JOINTS], float)
        u = min(max((t - start) / max(dur, 1e-3), 0), 1)
        if motion == "J":
            s = smooth(inv_lerp(0.1, 0.75, u))
            q[2] += -90 * s; q[4] += -15 * s; q[1] += 12 * math.sin(math.pi * s)
        elif motion == "Z":
            s = inv_lerp(0.05, 0.85, u) * 3
            if s < 1: x, y = -1 + 2 * smooth(s), 1.0
            elif s < 2: k = smooth(s - 1); x, y = 1 - 2 * k, 1 - 2 * k
            else: x, y = -1 + 2 * smooth(min(s - 2, 1)), -1.0
            q[0] += -9 * x; q[1] += 9 * (1 - y); q[3] += -6 * (1 - y)
        elif motion == "B":
            q[1] += 10 * math.sin(math.pi * inv_lerp(0.15, 0.55, u))
        return np.clip(q, LOW, HIGH)


WORDS = "THE AND YOU THAT WAS FOR WITH HAVE THIS FROM WORD WHAT SOME HELLO THANKS PLEASE FRIEND HAPPY COFFEE PIZZA JAZZ QUIET BOOK".split()


def pick_letter(motion, hard_share=0.35):
    hard = "GHPQX" + ("JZ" if motion else "")
    if random.random() < hard_share: return random.choice(hard)
    while True:
        c = chr(65 + random.randrange(26))
        if motion or c not in "JZ": return c


def random_timeline(shapes, hold, words, motion, rehearse=0.0):
    tl = Timeline()
    while tl.end < 32:
        if words and random.random() < 0.7:
            w = random.choice(WORDS)
            if not motion and ("J" in w or "Z" in w or any(a == b for a, b in zip(w, w[1:]))): continue
            prev = ""
            for c in w:
                m = "J" if c == "J" else "Z" if c == "Z" else "B" if c == prev else None
                tl.add(c, c, hold * random.uniform(0.8, 1.2) * (1.8 if m in ("J", "Z") else 1), m)
                prev = c
            tl.add("Rest", " ", hold * random.uniform(0.5, 1))
        else:
            c = pick_letter(motion)
            m = "J" if c == "J" else "Z" if c == "Z" else None
            h = max(hold * 1.6, 1.4) if words and random.random() < rehearse else hold
            tl.add(c, c, h * random.uniform(0.75, 1.25) * (1.8 if m else 1), m)
    return tl


def episode(shapes, own_overlap, hold, words, motion, steps=1500, lead=0.1, policy="oracle", smooth_cost=0.0003):
    """policy: oracle (asks for the target 0.1 s ahead), random (a new random action every decision), rest (holds Rest)."""
    tl = random_timeline(shapes, hold, words, motion)
    q = np.array([shapes["Rest"][j] for j in JOINTS], float)
    v = np.zeros_like(q)
    clock, total, collisions = 0.0, 0.0, 0
    per_letter = {}
    rest = np.array([shapes["Rest"][j] for j in JOINTS], float)
    last_a = 2 * (q - LOW) / (HIGH - LOW) - 1
    for step in range(steps):
        if policy == "oracle": a = 2 * (tl.target_at(shapes, clock + lead) - LOW) / (HIGH - LOW) - 1
        elif policy == "rest": a = 2 * (rest - LOW) / (HIGH - LOW) - 1
        elif step % 2 == 0: a = np.clip(np.random.normal(0, 1, len(JOINTS)), -1, 1)
        total -= smooth_cost * np.mean((a - last_a) ** 2)
        last_a = a
        target_angles = LOW + (HIGH - LOW) * ((np.clip(a, -1, 1) + 1) / 2)
        want = np.clip((target_angles - q) * GAIN, -MAXSPD, MAXSPD)
        maxc = MAXSPD / SPINUP * DT
        v += np.clip(want - v, -maxc, maxc)
        q += v * DT
        hit = (q < LOW) | (q > HIGH)
        q = np.clip(q, LOW, HIGH); v[hit] = 0
        clock += DT
        segs, kp, n, up, _ = forward(dict(zip(JOINTS, q)))
        tq = tl.target_at(shapes, clock)
        _, tkp, tn, tup, _ = forward(dict(zip(JOINTS, tq)))
        err = np.mean(np.linalg.norm(kp - tkp, axis=1))
        match = 0.2 * math.exp(-err / 0.15) + 0.4 * math.exp(-err / 0.05) + 0.4 * math.exp(-err / 0.01)
        facing = ((n @ tn + 1) / 2) ** 2 * (up @ tup + 1) / 2
        i = tl.index_at(clock)
        settled = min(max((clock - tl.e[i][2]) / 0.3, 0), 1)
        total += 0.02 * settled * match * facing
        allowed = own_overlap[tl.e[i][0]] + 0.003
        if i > 0: allowed = max(allowed, own_overlap[tl.e[i - 1][0]] + 0.003)
        ov = overlap(segs) - allowed
        if ov > 0:
            total -= 0.01 * min(ov / 0.01, 1); collisions += 1
        if settled >= 1:
            per_letter.setdefault(tl.e[i][1], []).append(match * facing)
    return total, collisions, per_letter


if __name__ == "__main__":
    random.seed(1)
    shapes = load(sys.argv[1] if len(sys.argv) > 1 else "../../unity_ml-agents_exhibits/Assets/Exhibits/Fingerspell/Handshapes.json")
    for k, qd in shapes.items():
        for j in JOINTS:
            lo, hi, _ = LIMITS[j]
            if not lo <= qd[j] <= hi: print(f"  ! {k} {j}={qd[j]} outside {lo}..{hi}")
    own = {k: overlap(forward(qd)[0]) for k, qd in shapes.items()}
    lessons = [("lesson 0", 2.0, 0, 0), ("lesson 1", 1.0, 1, 0), ("lesson 2", 0.75, 1, 1)]
    for policy in ("random", "rest"):
        r = np.mean([episode(shapes, own, 2.0, 0, 0, policy=policy)[0] for _ in range(3)])
        print(f"lesson 0, {policy} policy: reward {r:.1f}")
    for name, hold, words, motion in lessons:
        tot, col, letters = [], [], {}
        for _ in range(6):
            r, c, pl = episode(shapes, own, hold, words, motion)
            tot.append(r); col.append(c)
            for k, vs in pl.items(): letters.setdefault(k, []).extend(vs)
        print(f"{name}: reward {np.mean(tot):.1f} (perfect-ish signer), collision steps/ep {np.mean(col):.0f}")
        worst = sorted((np.mean(v), k) for k, v in letters.items())[:5]
        print("   weakest settled letters (match×facing):", ", ".join(f"{k} {m:.2f}" for m, k in worst))
