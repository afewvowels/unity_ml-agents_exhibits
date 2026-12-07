"""
Reference kinematics for the Fingerspell mannequin hand.

This is the same math as FingerspellHand.cs (Unity) and the web page's JavaScript copy. If you change one,
change the others, or the brain will be signing with a slightly different hand from the one it learned.

Frame: metres and degrees. The elbow is fixed at the origin and the forearm points up +Y.
+X is the viewer's right, the camera sits at -Z looking +Z, and the hand is a RIGHT hand with its palm
facing the camera (palm normal -Z), so the thumb is on +X and the pinky on -X.

25 joints, in this order everywhere (observations, actions, the JSON):
  arm    tilt, pitch, twist          tilt + leans the forearm toward +X; pitch + tips it toward the camera;
                                     twist + turns the palm toward -X (the pinky side)
  wrist  flex, side                  flex + bends the hand toward the palm; side + toward the thumb
  thumb  sweep, lift, mcp, ip        sweep + swings it across the palm; lift + raises it off the palm
                                     toward the camera; mcp, ip + curl it
  index, middle, ring, pinky  spread, mcp, pip, dip
                                     spread + leans the finger toward the thumb; mcp, pip, dip + curl it
"""
import json
import math
import numpy as np

JOINTS = [
    "armTilt", "armPitch", "armTwist", "wristFlex", "wristSide",
    "thumbSweep", "thumbLift", "thumbMcp", "thumbIp",
]
FINGERS = ["index", "middle", "ring", "pinky"]
for f in FINGERS:
    JOINTS += [f + "Spread", f + "Mcp", f + "Pip", f + "Dip"]

# (low, high, max speed deg/s)
LIMITS = {
    "armTilt": (-30, 90, 160), "armPitch": (-20, 90, 160), "armTwist": (-100, 100, 240),
    "wristFlex": (-60, 70, 300), "wristSide": (-25, 30, 240),
    "thumbSweep": (-30, 70, 400), "thumbLift": (-10, 90, 400), "thumbMcp": (-10, 70, 500), "thumbIp": (-20, 90, 500),
}
for f in FINGERS:
    LIMITS[f + "Spread"] = (-20, 25, 300)
    LIMITS[f + "Mcp"] = (-20, 100, 500)
    LIMITS[f + "Pip"] = (0, 115, 600)
    LIMITS[f + "Dip"] = (0, 85, 600)

FOREARM = 0.26
# Palm frame (origin at the wrist): knuckle positions, natural splay (deg) and segment lengths
KNUCKLE = {"index": (0.027, 0.093, 0.0), "middle": (0.008, 0.097, 0.0),
           "ring": (-0.011, 0.093, 0.0), "pinky": (-0.028, 0.083, 0.0)}
SPLAY = {"index": 4.0, "middle": 0.0, "ring": -4.0, "pinky": -9.0}
LENGTHS = {"index": (0.042, 0.025, 0.019), "middle": (0.046, 0.029, 0.020),
           "ring": (0.043, 0.027, 0.019), "pinky": (0.034, 0.020, 0.018)}
RADII = (0.0095, 0.0088, 0.0080)
THUMB_BASE = (0.022, 0.020, -0.008)
THUMB_LENGTHS = (0.042, 0.031, 0.026)
THUMB_RADII = (0.0125, 0.0105, 0.0095)
THUMB_SPLAY = 40.0   # at rest the thumb leans this far out toward +X
THUMB_ROLL = 60.0    # the thumb's curl axis is turned this far, minus a little as it lifts


def rx(a):
    a = math.radians(a); c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])


def ry(a):
    a = math.radians(a); c, s = math.cos(a), math.sin(a)
    return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])


def rz(a):
    a = math.radians(a); c, s = math.cos(a), math.sin(a)
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])


UP = np.array([0.0, 1.0, 0.0])


def forward(q):
    """q: dict of joint angles. Returns (segments, keypoints, palm normal, palm up, wrist frame).
    segments: list of (finger, a, b, radius). keypoints: 10 points (5 tips, then the 4 finger middle
    joints and the thumb's middle joint)."""
    R_arm = rz(-q["armTilt"]) @ rx(-q["armPitch"]) @ ry(q["armTwist"])
    wrist = R_arm @ (UP * FOREARM)
    R = R_arm @ rx(-q["wristFlex"]) @ rz(-q["wristSide"])
    segs, tips, mids = [], [], []
    segs.append(("arm", np.zeros(3), wrist, 0.024))

    lift = q["thumbLift"]
    Rt = R @ rz(-THUMB_SPLAY) @ rz(q["thumbSweep"]) @ rx(-lift) @ ry(THUMB_ROLL - 0.3 * lift)
    p0 = wrist + R @ np.array(THUMB_BASE)
    p1 = p0 + Rt @ (UP * THUMB_LENGTHS[0])
    Rt = Rt @ rx(-q["thumbMcp"])
    p2 = p1 + Rt @ (UP * THUMB_LENGTHS[1])
    Rt = Rt @ rx(-q["thumbIp"])
    p3 = p2 + Rt @ (UP * THUMB_LENGTHS[2])
    segs += [("thumb", p0, p1, THUMB_RADII[0]), ("thumb", p1, p2, THUMB_RADII[1]), ("thumb", p2, p3, THUMB_RADII[2])]
    tips.append(p3); mids.append(p2)

    for f in FINGERS:
        Rf = R @ rz(-(SPLAY[f] + q[f + "Spread"])) @ rx(-q[f + "Mcp"])
        a = wrist + R @ np.array(KNUCKLE[f])
        L = LENGTHS[f]
        b = a + Rf @ (UP * L[0])
        Rf = Rf @ rx(-q[f + "Pip"])
        c = b + Rf @ (UP * L[1])
        Rf = Rf @ rx(-q[f + "Dip"])
        d = c + Rf @ (UP * L[2])
        segs += [(f, a, b, RADII[0]), (f, b, c, RADII[1]), (f, c, d, RADII[2])]
        tips.append(d); mids.append(b)
    normal = R @ np.array([0.0, 0.0, -1.0])
    up = R @ UP
    return segs, np.array(tips + mids), normal, up, (wrist, R)


def seg_dist(p1, q1, p2, q2):
    """Closest distance between segments p1q1 and p2q2."""
    d1, d2, r = q1 - p1, q2 - p2, p1 - p2
    a, e, f = d1 @ d1, d2 @ d2, d2 @ r
    c, b = d1 @ r, d1 @ d2
    denom = a * e - b * b
    s = np.clip((b * f - c * e) / denom, 0, 1) if denom > 1e-12 else 0.0
    t = (b * s + f) / e
    if t < 0: t, s = 0.0, np.clip(-c / a, 0, 1)
    elif t > 1: t, s = 1.0, np.clip((b - c) / a, 0, 1)
    return np.linalg.norm((p1 + d1 * s) - (p2 + d2 * t))


def overlap(segs):
    """Deepest overlap (metres) between capsules of different digits, ignoring the knuckle segments of
    neighbouring fingers (they sit side by side at the knuckles by design)."""
    worst = 0.0
    digits = [s for s in segs if s[0] != "arm"]
    for i in range(len(digits)):
        for j in range(i + 1, len(digits)):
            fi, a1, b1, r1 = digits[i]
            fj, a2, b2, r2 = digits[j]
            if fi == fj: continue
            d = seg_dist(a1, b1, a2, b2)
            worst = max(worst, r1 + r2 - d)
    return worst


def load(path):
    data = json.load(open(path))
    shapes = {}
    for s in data["shapes"]:
        q = {k: s[k] for k in JOINTS[:9]}
        for f in FINGERS:
            for part in ("Spread", "Mcp", "Pip", "Dip"):
                q[f + part] = s[f][part[0].lower() + part[1:]]
        shapes[s["letter"]] = q
    return shapes
