"""Writes the FIRST DRAFT of the handshapes (Handshapes.draft.json here, so it never overwrites your tuned
Assets/Exhibits/Fingerspell/Handshapes.json): the first draft of the 26 ASL fingerspelling handshapes plus a relaxed Rest pose.
After this, tune them in Unity (FingerspellPoseTuner) rather than here; the JSON is the source of truth."""
import json
import sys

FIST = dict(spread=0, mcp=90, pip=100, dip=60)
STRAIGHT = dict(spread=0, mcp=0, pip=0, dip=0)


def F(spread=0, mcp=0, pip=0, dip=0):
    return dict(spread=spread, mcp=mcp, pip=pip, dip=dip)


def shape(letter, thumb, index=FIST, middle=FIST, ring=FIST, pinky=FIST,
          tilt=0, pitch=0, twist=0, flex=0, side=0):
    sweep, lift, mcp, ip = thumb
    return dict(letter=letter, armTilt=tilt, armPitch=pitch, armTwist=twist, wristFlex=flex, wristSide=side,
                thumbSweep=sweep, thumbLift=lift, thumbMcp=mcp, thumbIp=ip,
                index=dict(index), middle=dict(middle), ring=dict(ring), pinky=dict(pinky))


# Thumb (sweep, lift, mcp, ip)
T_ACROSS = (48, 50, 30, 20)      # folded across the front of curled fingers (I, U, V, X ...)
T_SIDE = (22, 0, 0, 0)           # up along the side of the index (A)
T_OUT = (-25, 5, 0, 0)           # straight out to the side (L, Y)

CLOSE = dict(index=-4, middle=0, ring=4, pinky=8)   # spreads that close the fingers together


def straight(f, spread=None):
    return F(spread=CLOSE[f] if spread is None else spread)


shapes = [
    shape("Rest", (15, 20, 10, 10), F(0, 15, 25, 10), F(0, 15, 25, 10), F(0, 18, 28, 12), F(0, 20, 30, 12)),
    shape("A", (15, 5, 0, 0)),
    shape("B", (55, 30, 40, 35), straight("index"), straight("middle"), straight("ring"), straight("pinky")),
    shape("C", (12, 55, 25, 25), F(-4, 35, 55, 30), F(0, 35, 55, 30), F(4, 35, 55, 30), F(8, 35, 55, 30), twist=-70),
    shape("D", (45, 55, 30, 25), straight("index", 0), F(0, 60, 75, 40), F(2, 62, 75, 40), F(4, 65, 75, 40)),
    shape("E", (50, 25, 50, 60), F(-4, 70, 100, 80), F(0, 70, 100, 80), F(4, 70, 100, 80), F(8, 70, 100, 80)),
    shape("F", (35, 45, 20, 20), F(0, 45, 60, 40), F(-3, 0, 0, 0), F(-5, 0, 0, 0), F(-6, 0, 0, 0)),
    shape("G", (20, 15, 0, 0), straight("index", 0), tilt=50, twist=-80, side=25),
    shape("H", (55, 35, 35, 25), straight("index"), straight("middle"), tilt=50, twist=-80, side=25),
    shape("I", T_ACROSS, pinky=straight("pinky", 0)),
    shape("J", T_ACROSS, pinky=straight("pinky", 0)),
    shape("K", (30, 50, 10, 0), F(6, 0, 0, 0), F(-6, 40, 0, 0)),
    shape("L", T_OUT, straight("index", 0)),
    shape("M", (60, 20, 40, 10), F(-4, 80, 95, 50), F(0, 80, 95, 50), F(4, 80, 95, 50)),
    shape("N", (50, 20, 35, 10), F(-4, 80, 95, 50), F(0, 80, 95, 50)),
    shape("O", (30, 60, 20, 20), F(-4, 50, 60, 40), F(0, 50, 60, 40), F(4, 50, 60, 40), F(8, 50, 60, 40), twist=-50),
    shape("P", (30, 50, 10, 0), F(6, 0, 0, 0), F(-6, 40, 0, 0), pitch=55, flex=55),
    shape("Q", (20, 15, 0, 0), straight("index", 0), pitch=55, flex=55),
    shape("R", T_ACROSS, F(-12, 12, 0, 0), F(9, 0, 0, 0)),
    shape("S", (52, 50, 30, 10)),
    shape("T", (40, 40, 20, 0), F(0, 70, 80, 40)),
    shape("U", T_ACROSS, straight("index"), straight("middle")),
    shape("V", T_ACROSS, F(8, 0, 0, 0), F(-8, 0, 0, 0)),
    shape("W", (55, 35, 40, 30), F(8, 0, 0, 0), F(0, 0, 0, 0), F(-8, 0, 0, 0)),
    shape("X", T_ACROSS, F(0, 15, 85, 60)),
    shape("Y", T_OUT, pinky=F(-12, 0, 0, 0)),
    shape("Z", T_ACROSS, straight("index", 0)),
]

out = sys.argv[1] if len(sys.argv) > 1 else "Handshapes.draft.json"
with open(out, "w") as fh:
    json.dump({"shapes": shapes}, fh, indent=1)
print("wrote", out, len(shapes), "shapes")
