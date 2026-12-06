import math, sys, statistics
from park_sim import Env, Car, World, lerp, clamp
import scripted  # run from this folder: python maneuver.py

def trial(env, d, R, lead=4.0):
    env.reset(d)
    w = env.w; cx, cz, ix, iz, ta = w.spots[w.target]; A = w.A; zt = w.aisle_z(ta)
    zf = zt - iz * (A * 0.5 - 2.0)
    # pick the side with room
    along = 1 if cx - (R + lead) > A * 0.3 else -1
    if cx + R + lead > w.width - A * 0.3 and along == -1: along = 1
    x0 = cx - along * R
    env.x, env.z, env.h = x0 - along * lead, zf, 90.0 * along
    env.speed = 0; env.steer = 0
    if w.blocked(Car.box_at(env.x, env.z, env.h)): return "badstart"
    env.d0 = max(5.0, w.route(*env.centre())[0]); env.phi = env.potential(); env.best_phi = env.phi; env.best_step = 0
    pts = [(lerp(env.x, x0, k / 20), zf) for k in range(21)]
    ocx, ocz = x0, zf + iz * R
    a0 = math.atan2(zf - ocz, 0.0); a1 = math.atan2(0.0, along * R)
    da = (a1 - a0 + math.pi) % (2 * math.pi) - math.pi
    pts += [(ocx + R * math.cos(a0 + da * k / 30), ocz + R * math.sin(a0 + da * k / 30)) for k in range(1, 31)]
    ex, ez = cx, cz - iz * Car.axle_to_centre
    lx, lz = pts[-1]
    pts += [(lerp(lx, ex, k / 15), lerp(lz, ez, k / 15)) for k in range(1, 16)]
    pts += [(ex + ix * 0.2 * k, ez + iz * 0.2 * k) for k in range(1, 15)]
    pi = 0
    for _ in range(1500):
        pi = min(range(pi, min(pi + 40, len(pts))), key=lambda j: math.dist(pts[j], (env.x, env.z)))
        j = pi
        while j < len(pts) - 1 and math.dist(pts[j], (env.x, env.z)) < 1.2: j += 1
        remaining = (ez - env.z) * iz
        a = scripted.pursue(env, *pts[j], 1.0 if remaining > 0.4 else 0.0)
        if remaining <= 0.4: a = (a[0], -1 if env.speed > 0.05 else 0)
        r, done, res = env.step(a)
        if done: return res
    return "timeout"

env = Env(seed=7)
for d in (0.0, 0.5, 1.0):
    for R in (3.8, 4.2):
        out = {}
        for i in range(300):
            res = trial(env, d, R); out[res] = out.get(res, 0) + 1
        print(d, R, out)
