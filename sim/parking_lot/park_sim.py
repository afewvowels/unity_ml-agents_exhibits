"""Python copy of the Parking Lot exhibit world (ParkingWorld.cs + ParkingAgent.cs).
Used to check that the lots are parkable and that the reward scale makes sense.
Coordinates: x along the aisles, z across them (Unity's x/z). Heading degrees, 0 = +z, + = right.
"""
import math, random

def lerp(a, b, t): return a + (b - a) * t
def clamp(v, a, b): return max(a, min(b, v))
def clamp01(v): return clamp(v, 0.0, 1.0)

class Box:
    __slots__ = ("cx", "cz", "hx", "hz", "a", "rx", "rz", "fx", "fz", "rad")
    def __init__(self, cx, cz, hx, hz, deg):
        self.cx, self.cz, self.hx, self.hz = cx, cz, hx, hz
        self.a = deg
        r = math.radians(deg)
        self.fx, self.fz = math.sin(r), math.cos(r)      # forward
        self.rx, self.rz = math.cos(r), -math.sin(r)     # right
        self.rad = math.hypot(hx, hz)
    def corners(self):
        out = []
        for sx in (-1, 1):
            for sz in (-1, 1):
                out.append((self.cx + self.rx * self.hx * sx + self.fx * self.hz * sz,
                            self.cz + self.rz * self.hx * sx + self.fz * self.hz * sz))
        return out
    def contains(self, px, pz):
        dx, dz = px - self.cx, pz - self.cz
        return abs(dx * self.rx + dz * self.rz) <= self.hx and abs(dx * self.fx + dz * self.fz) <= self.hz

def proj(b, ax, az):
    c = b.cx * ax + b.cz * az
    e = b.hx * abs(b.rx * ax + b.rz * az) + b.hz * abs(b.fx * ax + b.fz * az)
    return c, e

def overlap(a, b):
    if (a.cx - b.cx) ** 2 + (a.cz - b.cz) ** 2 > (a.rad + b.rad) ** 2: return False
    for ax, az in ((a.rx, a.rz), (a.fx, a.fz), (b.rx, b.rz), (b.fx, b.fz)):
        c1, e1 = proj(a, ax, az); c2, e2 = proj(b, ax, az)
        if abs(c1 - c2) > e1 + e2: return False
    return True

def ray_box(ox, oz, dx, dz, rng, b):
    if (ox - b.cx) ** 2 + (oz - b.cz) ** 2 > (rng + b.rad) ** 2: return rng
    px, pz = ox - b.cx, oz - b.cz
    lo, hi = 0.0, rng
    for (o, d, h) in ((px * b.rx + pz * b.rz, dx * b.rx + dz * b.rz, b.hx),
                      (px * b.fx + pz * b.fz, dx * b.fx + dz * b.fz, b.hz)):
        if abs(d) < 1e-6:
            if abs(o) > h: return rng
        else:
            t1, t2 = (-h - o) / d, (h - o) / d
            if t1 > t2: t1, t2 = t2, t1
            lo, hi = max(lo, t1), min(hi, t2)
            if lo > hi: return rng
    return lo

def clip_area(subject, box):
    """Area of the convex polygon `subject` (list of points) inside `box` (Sutherland-Hodgman)."""
    poly = subject
    for ax, az, h in ((box.rx, box.rz, box.hx), (-box.rx, -box.rz, box.hx), (box.fx, box.fz, box.hz), (-box.fx, -box.fz, box.hz)):
        if not poly: return 0.0
        out = []
        dist = lambda p: (p[0] - box.cx) * ax + (p[1] - box.cz) * az - h  # <= 0 inside
        for i in range(len(poly)):
            a, b = poly[i], poly[(i + 1) % len(poly)]
            da, db = dist(a), dist(b)
            if da <= 0: out.append(a)
            if (da <= 0) != (db <= 0):
                t = da / (da - db)
                out.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
        poly = out
    area = 0.0
    for i in range(len(poly)):
        a, b = poly[i], poly[(i + 1) % len(poly)]
        area += a[0] * b[1] - b[0] * a[1]
    return abs(area) * 0.5

def heading_of(x, z): return math.degrees(math.atan2(x, z))

class World:
    car_length, car_width = 4.0, 1.8
    spot_depth = 6.0
    spot_width = (3.4, 2.7)
    aisle_width = (9.0, 8.0)
    cols_easy, cols_hard = (4, 6), (6, 12)
    max_bays = 3
    fill_hard = 0.85
    tight_chance = 0.3
    turnaround_m = 12.0
    reverse_in_chance = 0.4
    wall = 0.5

    def __init__(self, rng=random):
        self.r = rng

    def aisle_z(self, i): return i * (self.A + 2 * self.spot_depth) + self.A * 0.5

    def nearest_aisle(self, z):
        return int(clamp(round((z - self.A * 0.5) / (self.A + 2 * self.spot_depth)), 0, self.bays))

    def generate(self, d):
        r = self.r
        d = clamp01(d)
        L = self.spot_depth
        self.A = lerp(*self.aisle_width, d)
        self.W_spot = lerp(*self.spot_width, d)
        self.bays = 1 if d < 0.25 else r.randint(1, round(lerp(1, self.max_bays, d)))
        cmin = round(lerp(self.cols_easy[0], self.cols_hard[0], d)); cmax = round(lerp(self.cols_easy[1], self.cols_hard[1], d))
        self.cols = r.randint(cmin, cmax)
        A, w = self.A, self.W_spot
        self.width = 2 * A + self.cols * w
        self.height = (self.bays + 1) * A + 2 * L * self.bays
        self.spots = []  # (cx, cz, intox, intoz, aisle)
        for b in range(self.bays):
            base = A + b * (A + 2 * L)
            for row in (0, 1):
                for c in range(self.cols):
                    cx = A + (c + 0.5) * w
                    if row == 0: self.spots.append((cx, base + L * 0.5, 0.0, 1.0, b))
                    else: self.spots.append((cx, base + L * 1.5, 0.0, -1.0, b + 1))
        self.target = r.randrange(len(self.spots))
        fill = self.fill_hard * d
        self.parked = []
        for i, s in enumerate(self.spots):
            if i == self.target or r.random() >= fill: continue
            ang = r.uniform(-1, 1) * lerp(1.0, 5.0, d)
            rot_extra = self.car_length * 0.5 * math.sin(math.radians(abs(ang))) + self.car_width * 0.5 * (1 - math.cos(math.radians(ang)))
            lat_max = max(0.0, (w - self.car_width) * 0.5 - 0.08 - rot_extra) * lerp(0.3, 1.0, d)
            lat = r.uniform(-lat_max, lat_max)
            dep = r.uniform(-0.4, 0.4)
            base_h = heading_of(s[2], s[3]) + (180.0 if r.random() < 0.5 else 0.0)
            self.parked.append(Box(s[0] + lat, s[1] + s[3] * dep, self.car_width * 0.5, self.car_length * 0.5, base_h + ang))
        t, W, H = self.wall, self.width, self.height
        self.walls = [Box(-t * 0.5, H * 0.5, t * 0.5, H * 0.5 + t, 0), Box(W + t * 0.5, H * 0.5, t * 0.5, H * 0.5 + t, 0),
                      Box(W * 0.5, -t * 0.5, W * 0.5 + t, t * 0.5, 0), Box(W * 0.5, H + t * 0.5, W * 0.5 + t, t * 0.5, 0)]
        self.obstacles = self.parked + self.walls
        self.gone = [False] * len(self.parked)   # parked cars launched by the maniac's wedge

    def blocked(self, box):
        for i, o in enumerate(self.obstacles):
            if i < len(self.gone) and self.gone[i]: continue
            if overlap(box, o): return True
        return False

    def hits_wall(self, box):
        return any(overlap(box, w) for w in self.walls)

    def overlapping_parked(self, box):
        return [i for i, b in enumerate(self.parked) if not self.gone[i] and overlap(box, b)]

    def ray(self, ox, oz, dx, dz, rng):
        best = rng
        for i, o in enumerate(self.obstacles):
            if i < len(self.gone) and self.gone[i]: continue
            t = ray_box(ox, oz, dx, dz, best, o)
            if t < best: best = t
        return best

    def spot_box(self, margin):
        s = self.spots[self.target]
        return Box(s[0], s[1], self.W_spot * 0.5 + margin, self.spot_depth * 0.5 + margin, heading_of(s[2], s[3]))

    def route(self, x, z, heading=None):
        """Returns (distance, w1, w2). Direct (Manhattan) inside the target aisle's band, else via an end lane."""
        s = self.spots[self.target]
        cx, cz, ix, iz, ta = s
        zt = self.aisle_z(ta)
        te = (cx, zt)
        A, L = self.A, self.spot_depth
        if abs(z - zt) < A * 0.5 + L:
            lat = abs(x - cx)
            dep = abs((cx - x) * ix + (cz - z) * iz)
            w1 = te if ((x - te[0]) * ix + (z - te[1]) * iz) <= 0 else (cx, cz)
            return lat + dep, w1, (cx, cz)
        tail = A * 0.5 + L * 0.5
        ca = self.nearest_aisle(z)
        best = None
        for lx, in_lane in ((A * 0.5, x < A), (self.width - A * 0.5, x > self.width - A)):
            a = (x, z) if in_lane else (lx, self.aisle_z(ca))
            b = (lx, zt)
            dist = math.dist((x, z), a) + math.dist(a, b) + math.dist(b, te) + tail
            w1, w2 = (b, te) if in_lane else (a, b)
            if heading is not None:
                # turning round costs: if this way starts behind the car, charge a three-point turn
                fx, fz = math.sin(math.radians(heading)), math.cos(math.radians(heading))
                lx_, lz_ = w1[0] - x, w1[1] - z
                ll = math.hypot(lx_, lz_)
                if ll > 3.0 and (lx_ * fx + lz_ * fz) / ll < -0.3: dist += self.turnaround_m
            if best is None or dist < best[0]: best = (dist, w1, w2)
        return best

    def spawn(self, d):
        r = self.r
        s = self.spots[self.target]
        A = self.A
        if r.random() < 1 - d / 0.3:  # the on-ramp: lined up in front of the spot, pointing in
            t = clamp01(d / 0.3)
            for _ in range(50):
                back = r.uniform(1.0, lerp(3.0, 6.0, t)) + self.spot_depth * 0.5
                lat = r.uniform(-1, 1) * lerp(0.4, 1.5, t)
                h = heading_of(s[2], s[3]) + r.uniform(-1, 1) * lerp(10, 45, t)
                if r.random() < self.reverse_in_chance: h += 180.0   # facing away: back straight in
                cx, cz = s[0] + lat - s[2] * back, s[1] - s[3] * back
                hr = math.radians(h)
                px, pz = cx - math.sin(hr) * Car.axle_to_centre, cz - math.cos(hr) * Car.axle_to_centre
                if not self.blocked(Car.box_at(px, pz, h)): return px, pz, h
        if d >= 0.35 and r.random() < self.tight_chance * lerp(0.25, 1.0, clamp01((d - 0.35) / 0.65)):
            # tight start: near side of the target's aisle, beside or just past the spot, facing along
            # the aisle; too close to swing straight in, so it has to back up or pull past and reverse in
            for _ in range(50):
                h = (90.0 if r.random() < 0.5 else -90.0) + r.uniform(-5, 5)
                along = 1.0 if h > 0 else -1.0
                tt = clamp01((d - 0.35) / 0.65)
                x = s[0] + along * r.uniform(lerp(2.0, -1.0, tt), lerp(7.0, 4.0, tt))
                z = self.aisle_z(s[4]) + s[3] * (A * 0.5 - 1.3)
                hr = math.radians(h)
                px, pz = x - math.sin(hr) * Car.axle_to_centre, z - math.cos(hr) * Car.axle_to_centre
                if 0.5 * A < x < self.width - 0.5 * A and not self.blocked(Car.box_at(px, pz, h)):
                    return px, pz, h
        for _ in range(50):
            far = d >= 0.35 and r.random() < (d - 0.35) / 0.65
            if not far:
                win = lerp(6.0, 18.0, clamp01(d / 0.35))
                x = clamp(s[0] + r.uniform(-win, win), A * 0.5, self.width - A * 0.5)
                z = self.aisle_z(s[4]) + r.uniform(-0.15, 0.15) * A
                h = (90.0 if r.random() < 0.5 else -90.0) + r.uniform(-15, 15)
            elif r.random() < 0.7:
                x = r.uniform(A * 0.5, self.width - A * 0.5)
                z = self.aisle_z(r.randint(0, self.bays)) + r.uniform(-0.15, 0.15) * A
                h = (90.0 if r.random() < 0.5 else -90.0) + r.uniform(-15, 15)
            else:
                x = A * 0.5 if r.random() < 0.5 else self.width - A * 0.5
                x += r.uniform(-0.15, 0.15) * A
                z = r.uniform(A * 0.5 + 1.0, self.height - A * 0.5 - 1.0)
                h = (0.0 if r.random() < 0.5 else 180.0) + r.uniform(-15, 15)
            # x/z above are where the car's CENTRE goes; the agent state is the rear axle
            if far:
                # mostly face a way the route can be driven forwards; wrong-way starts (which need a
                # turnaround) come in gradually
                _, w1, _ = self.route(x, z, h)
                fx, fz = math.sin(math.radians(h)), math.cos(math.radians(h))
                vx, vz = w1[0] - x, w1[1] - z
                ll = math.hypot(vx, vz)
                if ll > 3.0 and (vx * fx + vz * fz) / ll < -0.3 and r.random() >= lerp(0.1, 0.3, clamp01((d - 0.35) / 0.65)):
                    h += 180.0
            hr = math.radians(h)
            px, pz = x - math.sin(hr) * Car.axle_to_centre, z - math.cos(hr) * Car.axle_to_centre
            if not self.blocked(Car.box_at(px, pz, h)) and self.ray(x, z, math.sin(hr), math.cos(hr), 30) - 2.0 >= 6.0:
                return px, pz, h
        return px, pz, h


class Car:
    max_speed = 10.0
    accel = 6.0
    brake = 14.0
    reverse_max = 5.0
    drag = 0.3
    max_steer = 35.0
    steer_rate = 2.5
    wheel_base = 2.6
    max_lat = 7.0
    axle_to_centre = 1.3  # rear axle sits 1.3 m behind the middle of a 4 m car

    @staticmethod
    def box_at(x, z, h):
        hr = math.radians(h)
        return Box(x + math.sin(hr) * Car.axle_to_centre, z + math.cos(hr) * Car.axle_to_centre,
                   World.car_width * 0.5, World.car_length * 0.5, h)


class Env:
    dt = 0.02
    period = 5
    max_step = 3000
    rays = 16
    ray_range = 12.0
    max_bumps = 3
    step_penalty = -0.0002
    contact_penalty = -0.002
    stuck_steps = 1000

    def __init__(self, seed=0):
        self.rng = random.Random(seed)
        self.w = World(self.rng)

    route_per_m = 0.015     # shaping per metre of driving distance (fixed, so backing up a few metres is cheap)
    route_cap = 60.0
    align_w = 0.2
    partial_until = 0.35    # partial parks only end episodes below this difficulty (the on-ramp)
    stop_speed = 0.3
    stop_hold = 25          # steps (0.5 s) stopped on the spot before it counts
    moved_speed = 1.0
    reckless = False
    reckless_quick = 2.0

    def reset(self, d):
        self.d = d
        self.w.generate(d)
        self.x, self.z, self.h = self.w.spawn(d)
        self.speed = 0.0; self.steer = 0.0
        self.contact = False; self.bumps = 0; self.steps = 0
        self.margin = lerp(0.5, 0.25, d)
        self.angle_tol = lerp(25.0, 12.0, d)
        self.d0 = max(5.0, self.w.route(self.x, self.z)[0])
        self.phi = self.potential()
        self.best_phi = self.phi; self.best_step = 0
        self.ret = 0.0
        self.moved = False; self.stopped = 0
        return self.obs()

    def centre(self):
        hr = math.radians(self.h)
        return self.x + math.sin(hr) * Car.axle_to_centre, self.z + math.cos(hr) * Car.axle_to_centre

    def align(self):
        s = self.w.spots[self.w.target]
        return abs(math.cos(math.radians(self.h - heading_of(s[2], s[3]))))

    def inside(self):
        sb = self.w.spot_box(self.margin)
        return sum(1 for (px, pz) in Car.box_at(self.x, self.z, self.h).corners() if sb.contains(px, pz))

    def coverage(self):
        """Fraction of the car's footprint inside the target spot (no margin)."""
        car = Car.box_at(self.x, self.z, self.h)
        c = car.corners(); poly = [c[0], c[1], c[3], c[2]]
        return clip_area(poly, self.w.spot_box(0.0)) / (World.car_length * World.car_width)

    def potential(self):
        cx, cz = self.centre()
        dist = self.w.route(cx, cz, self.h)[0]
        s = self.w.spots[self.w.target]
        prox = clamp01(1.0 - math.hypot(cx - s[0], cz - s[1]) / 8.0)
        return -self.route_per_m * min(dist, self.route_cap)   # distance only: no squareness/corner terms to get trapped by

    def to_car(self, px, pz):
        cx, cz = self.centre()
        hr = math.radians(self.h)
        dx, dz = px - cx, pz - cz
        return dx * math.cos(hr) - dz * math.sin(hr), dx * math.sin(hr) + dz * math.cos(hr)

    def obs(self):
        cx, cz = self.centre()
        dist, w1, w2 = self.w.route(cx, cz, self.h)
        s = self.w.spots[self.w.target]
        o = [self.speed / Car.max_speed, self.steer]
        for p in (w1, w2, (s[0], s[1])):
            lx, lz = self.to_car(*p)
            o += [clamp(lx / 25, -2, 2), clamp(lz / 25, -2, 2)]
        hr = math.radians(self.h)
        o += [s[2] * math.cos(hr) - s[3] * math.sin(hr), s[2] * math.sin(hr) + s[3] * math.cos(hr)]
        o += [min(dist / 50, 2), self.inside() / 4, self.align(), min(self.bumps / self.max_bumps, 1.0), 1.0 if self.contact else 0.0]
        hw, hl = World.car_width * 0.5, World.car_length * 0.5
        for i in range(self.rays):
            a = 2 * math.pi * i / self.rays
            lx, lz = math.sin(a), math.cos(a)
            edge = min(hw / abs(lx) if abs(lx) > 1e-6 else 1e9, hl / abs(lz) if abs(lz) > 1e-6 else 1e9)
            wx, wz = lx * math.cos(hr) + lz * math.sin(hr), -lx * math.sin(hr) + lz * math.cos(hr)
            t = self.w.ray(cx, cz, wx, wz, self.ray_range + edge) - edge
            o.append(clamp(t, 0, self.ray_range) / self.ray_range)
        return o

    def drive(self, steer_in, thr):
        dt = self.dt
        self.steer += clamp(steer_in - self.steer, -Car.steer_rate * dt, Car.steer_rate * dt)
        if thr >= 0: self.speed += thr * (Car.brake if self.speed < 0 else Car.accel) * dt
        else: self.speed += thr * (Car.brake if self.speed > 0 else Car.accel) * dt
        self.speed -= self.speed * Car.drag * dt
        self.speed = clamp(self.speed, -Car.reverse_max, Car.max_speed)
        yaw = self.speed * math.tan(math.radians(self.steer * Car.max_steer)) / Car.wheel_base
        grip = Car.max_lat / max(abs(self.speed), 1.0)
        yaw = clamp(yaw, -grip, grip)
        nh = self.h + math.degrees(yaw) * dt
        hr = math.radians(nh)
        nx, nz = self.x + math.sin(hr) * self.speed * dt, self.z + math.cos(hr) * self.speed * dt
        moved = Car.box_at(nx, nz, nh)
        if self.w.blocked(moved):
            if self.reckless and not self.w.hits_wall(moved):
                hits = self.w.overlapping_parked(moved)
                if hits:
                    # the wedge: launch them (they stop being obstacles) and plow on
                    impact = abs(self.speed)
                    for i in hits: self.w.gone[i] = True
                    self.launched = getattr(self, 'launched', 0) + len(hits)
                    self.speed *= 0.8 ** len(hits)
                    self.x, self.z, self.h = nx, nz, nh
                    self.contact = False
                    return True, impact
            impact = abs(self.speed)
            self.speed = 0.0
            was = self.contact; self.contact = True
            return (not was), impact
        self.x, self.z, self.h = nx, nz, nh
        self.contact = False
        return False, 0.0

    def step(self, a):
        """One physics step (50 Hz). Returns (reward, done, result)."""
        self.steps += 1
        bumped, impact = self.drive(clamp(a[0], -1, 1), clamp(a[1], -1, 1))
        r = self.step_penalty
        if self.contact and not self.reckless: r += self.contact_penalty
        phi = self.potential(); r += phi - self.phi; self.phi = phi
        done, res = False, None
        if bumped:
            self.bumps += 1
            if not self.reckless: r -= 0.1 + 0.3 * impact / Car.max_speed
            if not self.reckless and self.bumps >= self.max_bumps:
                r -= 0.5; done, res = True, "crash"
        if abs(self.speed) > self.moved_speed: self.moved = True
        full = self.inside() == 4 and abs(self.speed) < 0.4 and self.align() >= math.cos(math.radians(self.angle_tol))
        cov = 0.0
        if not done and not full and self.d < self.partial_until and self.moved and abs(self.speed) < self.stop_speed:
            cov = self.coverage()
            self.stopped = self.stopped + 1 if cov > 0 else 0
        else:
            self.stopped = 0
        if not done and (full or self.stopped >= self.stop_hold):
            q = 1.0 if full else cov * cov
            if full: r += 1.0 + (self.reckless_quick if self.reckless else 0.5) * (1 - self.steps / self.max_step)
            else: r += q * lerp(0.5, 0.1, self.d)   # consolation prize: no quick bonus, shrinks with difficulty
            done, res = True, ("park" if full else "partial")
            self.quality = q
        if not done:
            if phi > self.best_phi + 0.01: self.best_phi, self.best_step = phi, self.steps
            elif self.steps - self.best_step > self.stuck_steps:
                r -= 1.0; done, res = True, "stuck"
        if not done and self.steps >= self.max_step: done, res = True, "timeout"
        self.ret += r
        return r, done, res
