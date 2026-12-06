"""A hand-written parker for the Python copy of the world: drives the route, then follows a
far-side -> quarter-circle -> straight-in path into the target spot with pure pursuit.
It only exists to prove the lots are parkable and to measure the reward scale."""
import math, sys, statistics
sys.path.insert(0, __import__("os").path.dirname(__file__))
from park_sim import Env, Car, World, lerp, clamp, heading_of

def pursue(env, px, pz, speed_want, reverse=False):
    hr = math.radians(env.h)
    dx, dz = px - env.x, pz - env.z
    lx = dx * math.cos(hr) - dz * math.sin(hr)
    lz = dx * math.sin(hr) + dz * math.cos(hr)
    if reverse: lz = -lz
    ld = max(0.5, math.hypot(lx, lz))
    delta = math.atan2(2 * Car.wheel_base * lx / ld, ld)
    steer = clamp(math.degrees(delta) / Car.max_steer, -1, 1)
    if reverse: steer = -steer if False else steer
    v = env.speed if not reverse else -env.speed
    thr = clamp((speed_want - v) * 1.5, -1, 1)
    return (steer, -thr if reverse else thr)

def run(env, d, seed_info=False):
    env.reset(d)
    w = env.w
    s = w.spots[w.target]
    cx, cz, ix, iz, ta = s
    A = w.A
    zt = w.aisle_z(ta)
    R = 4.0
    zf = zt - iz * (A * 0.5 - 2.0)
    path = None; pi = 0; mode = "nav"; along = 0; backing = False
    res = None
    for step in range(env.max_step):
        if mode == "nav":
            ccx, ccz = env.centre()
            dist, w1, w2 = w.route(ccx, ccz)
            if abs(env.z - zt) < A * 0.5 + 0.3:
                mode = "line"
                fx = math.sin(math.radians(env.h))
                along = 1 if fx >= 0 else -1
            else:
                a = pursue(env, w1[0], w1[1], 3.0)
        if mode == "line":
            if backing or (cx - env.x) * along < R + 4.0:
                # too close: back straight up the aisle until there's room to swing over
                rear = env.x - along * 1.2
                backing = (cx - env.x) * along < R + 8.0 and 1.0 < rear < w.width - 1.0
                hd = 90.0 * along
                err = ((env.h - hd + 180) % 360) - 180
                zerr = (env.z - zt) * along
                a = (clamp(err / 20 + zerr * 0.5, -1, 1), clamp(-1.5 - env.speed, -1, 1) if backing else 0)
            else:
                x0 = cx - along * R
                pts = []
                sx, sz = env.x, env.z
                xa = x0 - along * min(3.0, max(0.5, (x0 - sx) * along - 1.0))  # be on the far side, lined up, 5 m before the turn
                n = max(2, int(math.dist((sx, sz), (xa, zf)) / 0.2))
                for k in range(n + 1):
                    t = k / n; pts.append((lerp(sx, xa, t), lerp(sz, zf, t)))
                for k in range(1, 26):
                    pts.append((lerp(xa, x0, k / 25), zf))
                ocx, ocz = x0, zf + iz * R
                a0 = math.atan2(zf - ocz, x0 - ocx)
                a1 = math.atan2(0, (x0 + along * R) - ocx)
                da = a1 - a0
                while da > math.pi: da -= 2 * math.pi
                while da < -math.pi: da += 2 * math.pi
                for k in range(1, 31):
                    ang = a0 + da * k / 30
                    pts.append((ocx + R * math.cos(ang), ocz + R * math.sin(ang)))
                ex, ez = cx, cz - iz * Car.axle_to_centre
                lx, lz = pts[-1]
                n = max(2, int(math.dist((lx, lz), (ex, ez)) / 0.2))
                for k in range(1, n + 1):
                    t = k / n; pts.append((lerp(lx, ex, t), lerp(lz, ez, t)))
                for k in range(1, 15):  # a little past the end so pursuit keeps aiming straight in
                    pts.append((ex + ix * 0.2 * k, ez + iz * 0.2 * k))
                path, pi, mode = pts, 0, "park"
        if mode == "park":
            best = pi
            for j in range(pi, min(pi + 40, len(path))):
                if math.dist(path[j], (env.x, env.z)) < math.dist(path[best], (env.x, env.z)): best = j
            pi = best
            look = 1.6
            j = pi
            while j < len(path) - 1 and math.dist(path[j], (env.x, env.z)) < look: j += 1
            fx, fz = path[j]
            remaining = (cz - iz * Car.axle_to_centre - env.z) * iz
            want = 1.4 if remaining > 0.6 else 0.0
            a = pursue(env, fx, fz, want)
            if remaining <= 0.6: a = (a[0], -1 if env.speed > 0.05 else 0)
        r, done, res = env.step(a)
        if done: break
    return res, env.ret, env.bumps, env.steps

if __name__ == "__main__":
    env = Env(seed=1)
    for d in (0.0, 0.25, 0.5, 0.75, 1.0):
        out = {}
        rets = []; parked_rets = []; steps = []; bumps = 0
        N = int(sys.argv[1]) if len(sys.argv) > 1 else 200
        for i in range(N):
            res, ret, b, st = run(env, d)
            out[res] = out.get(res, 0) + 1
            rets.append(ret); bumps += b
            if res == "park": parked_rets.append(ret); steps.append(st)
        print(f"d={d:.2f} {out} mean return {statistics.mean(rets):.2f} parked return {statistics.mean(parked_rets) if parked_rets else 0:.2f}"
              f" bumps/ep {bumps / N:.2f} park time {statistics.mean(steps) * 0.02 if steps else 0:.1f}s")
