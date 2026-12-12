#!/usr/bin/env python3
# Misfits tool - finds the barrel tip of every gun's in-hand sprite and writes it to
# Resources/Prototypes/_Misfits/Weapons/muzzle_points.yml so muzzle flashes come out the end of the barrel.
# Needs Pillow and PyYAML. Run from anywhere, it finds the repo from its own location.
#
# Output per RSI (prototype kind muzzlePointTable), per in-hand state, 12 numbers.
# For each facing in RSI order S, N, E, W there are three numbers  x y dx
#   x y = barrel tip in tiles from the sprite centre, screen space, +y is up
#   dx  = which way the barrel points on screen, +1 east or -1 west
#
# #Cythisiax Added - it also reads the gun's own item sprite for the aim pose, where the gun is drawn pointing at the mouse
#   iconState = the item sprite state used
#   icon = [angle, tipX, tipY, gripX, gripY]
#     angle is which way the barrel points in the art in degrees (0 right, 45 up right), tip and grip are tiles from the sprite centre, +y up
import math
import json
import os
import sys

import yaml
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
TEXTURES = os.path.join(ROOT, "Resources", "Textures")
OUT = os.path.join(ROOT, "Resources", "Prototypes", "_Misfits", "Weapons", "muzzle_points.yml")
PROTOTYPES = os.path.join(ROOT, "Resources", "Prototypes")
PPT = 32.0  # pixels per tile
ALPHA_MIN = 16


def first_frames(img, meta_size, state):
    """Return the first frame of each direction as cropped images, or None if unusable."""
    dirs = state.get("directions", 1)
    delays = state.get("delays")
    frames = len(delays[0]) if delays else 1
    sx, sy = meta_size
    cols = img.width // sx
    if cols == 0:
        return None
    total = img.width // sx * (img.height // sy)
    if total < dirs * frames:
        return None
    out = []
    for d in range(dirs):
        idx = d * frames
        cx, cy = (idx % cols) * sx, (idx // cols) * sy
        out.append(img.crop((cx, cy, cx + sx, cy + sy)))
    return out


def column_mid(frame, x):
    ys = [y for y in range(frame.height) if frame.getpixel((x, y))[3] >= ALPHA_MIN]
    return (min(ys) + max(ys) + 1) / 2.0 if ys else None


def extremes(frame):
    xs = [x for x in range(frame.width)
          if any(frame.getpixel((x, y))[3] >= ALPHA_MIN for y in range(frame.height))]
    if not xs:
        return None
    return min(xs), max(xs)


def tip_for(frame, facing):
    """facing is 0 S, 1 N, 2 E, 3 W. Returns (px, py, dx) in pixel space (y down) or None."""
    ext = extremes(frame)
    if ext is None:
        return None
    left, right = ext
    cx = frame.width / 2.0
    # facing east or west the barrel is normally on that side, unless the art clearly sticks out the other way
    if facing == 2:
        east = (right + 1 - cx) >= (cx - left) - 3
    elif facing == 3:
        east = (right + 1 - cx) > (cx - left) + 3
    else:
        # gun is drawn across the body, take whichever end sticks out further
        east = (right + 1 - cx) >= (cx - left)
    if east:
        return right + 1, column_mid(frame, right), 1
    return left, column_mid(frame, left), -1


class _AnyTagLoader(yaml.SafeLoader):
    pass


_AnyTagLoader.add_multi_constructor("!", lambda loader, suffix, node: None)


def _norm_rsi(path):
    path = str(path).replace("\\", "/").lstrip("/")
    if path.startswith("Textures/"):
        path = path[len("Textures/"):]
    return path


def gun_rsis():
    """Works out which in hand sprite every entity uses, so the server can find the table without seeing sprites.
    Same pick as the game, the Item sprite from the nearest prototype that sets one, otherwise the Sprite sprite."""
    ents = {}
    for dp, _, files in os.walk(PROTOTYPES):
        for fn in files:
            if not fn.endswith(".yml"):
                continue
            try:
                with open(os.path.join(dp, fn), encoding="utf-8") as f:
                    docs = yaml.load(f, Loader=_AnyTagLoader)
            except Exception:
                continue
            if not isinstance(docs, list):
                continue
            for d in docs:
                if isinstance(d, dict) and d.get("type") == "entity" and d.get("id"):
                    ents[d["id"]] = d

    def own(ent, comp):
        for c in ent.get("components") or []:
            if isinstance(c, dict) and c.get("type") == comp and c.get("sprite"):
                return c["sprite"]
        return None

    def find(eid, comp, seen):
        if eid in seen or eid not in ents:
            return None
        seen.add(eid)
        ent = ents[eid]
        hit = own(ent, comp)
        if hit:
            return hit
        parents = ent.get("parent") or []
        if isinstance(parents, str):
            parents = [parents]
        for par in parents:
            hit = find(par, comp, seen)
            if hit:
                return hit
        return None

    out = {}
    for eid, ent in ents.items():
        if ent.get("abstract"):
            continue
        rsi = find(eid, "Item", set()) or find(eid, "Sprite", set())
        if rsi:
            out.setdefault(_norm_rsi(rsi), []).append(eid)
    return out


def r(v):
    return round(v, 3)


# states that are never the plain item sprite
_NOT_ICON = ("inhand", "equipped", "wielded", "mag", "bolt", "slide", "flash", "unshaded", "suppressor", "light", "ammo", "cylinder", "chamber", "open", "spent", "empty", "attach")


def icon_state_name(meta):
    names = [st["name"] for st in meta.get("states", [])]
    for pick in ("base", "icon"):
        if pick in names:
            return pick
    for n in names:
        if not any(bad in n.lower() for bad in _NOT_ICON):
            return n
    return None


def icon_pose(dp, meta, size):
    """Barrel angle, tip and grip of the plain item sprite, or None."""
    name = icon_state_name(meta)
    if name is None:
        return None
    st = next(s for s in meta["states"] if s["name"] == name)
    png = os.path.join(dp, name + ".png")
    if not os.path.exists(png):
        return None
    frames = first_frames(Image.open(png).convert("RGBA"), size, st)
    if not frames:
        return None
    fr = frames[0]
    pts = [(x + 0.5, fr.height - y - 0.5) for x in range(fr.width) for y in range(fr.height)
           if fr.getpixel((x, y))[3] >= ALPHA_MIN]
    if len(pts) < 6:
        return None
    mx = sum(p[0] for p in pts) / len(pts)
    my = sum(p[1] for p in pts) / len(pts)
    sxx = sum((p[0] - mx) ** 2 for p in pts)
    syy = sum((p[1] - my) ** 2 for p in pts)
    sxy = sum((p[0] - mx) * (p[1] - my) for p in pts)
    ang = 0.5 * math.atan2(2 * sxy, sxx - syy)
    ax, ay = math.cos(ang), math.sin(ang)
    # game gun art points right (or up right), so the barrel is the right hand end, or the top if it's straight up
    if ax < -1e-6 or (abs(ax) <= 1e-6 and ay < 0):
        ax, ay = -ax, -ay
    deg = math.degrees(math.atan2(ay, ax))
    # gun art is nearly always flat or on a 45, snap when it's close so grips and stocks don't skew it
    # flat gets a wide catch since pistol handles hanging down drag the line off
    for snap in (0.0, 180.0, -180.0, 45.0, -45.0, 135.0, -135.0, 90.0, -90.0):
        catch = 33.0 if snap in (0.0, 180.0, -180.0) else 14.0
        if abs(deg - snap) <= catch:
            deg = snap
            break
    if deg == -180.0:
        deg = 180.0
    ax, ay = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    ts = [(p[0] - mx) * ax + (p[1] - my) * ay for p in pts]
    tmin, tmax = min(ts), max(ts)
    length = tmax - tmin
    # hand sits a bit back from the middle, further back on short guns where the grip is near the rear
    grip_t = tmin + length * (0.3 if length < 16 else 0.42)
    cx, cy = size[0] / 2.0, size[1] / 2.0
    # the tip sits on the barrel itself, the middle of the last couple of pixel rows at the front
    nx, ny = -ay, ax
    front = [(p[0] - mx) * nx + (p[1] - my) * ny for p, t in zip(pts, ts) if t >= tmax - 1.5]
    side = (min(front) + max(front)) / 2.0 if front else 0.0
    tip = ((mx + ax * (tmax + 0.5) + nx * side - cx) / PPT, (my + ay * (tmax + 0.5) + ny * side - cy) / PPT)
    grip = ((mx + ax * grip_t - cx) / PPT, (my + ay * grip_t - cy) / PPT)
    return name, [r(deg), r(tip[0]), r(tip[1]), r(grip[0]), r(grip[1])]


def main():
    entries = []
    skipped = []
    for dp, _, files in os.walk(TEXTURES):
        if not dp.endswith(".rsi") or "meta.json" not in files:
            continue
        rel = os.path.relpath(dp, TEXTURES).replace(os.sep, "/")
        if "weapons/guns" not in rel.lower():
            continue
        with open(os.path.join(dp, "meta.json"), encoding="utf-8") as f:
            meta = json.load(f)
        size = (meta["size"]["x"], meta["size"]["y"])
        states = {}
        for st in meta.get("states", []):
            name = st["name"]
            if not (name.endswith("inhand-left") or name.endswith("inhand-right")):
                continue
            png = os.path.join(dp, name + ".png")
            if not os.path.exists(png):
                skipped.append((rel, name, "no png"))
                continue
            img = Image.open(png).convert("RGBA")
            frames = first_frames(img, size, st)
            if not frames:
                skipped.append((rel, name, "bad frame layout"))
                continue
            vals = []
            ok = True
            for facing in range(4):
                fr = frames[facing] if len(frames) == 4 else frames[0]
                t = tip_for(fr, facing)
                if t is None:
                    ok = False
                    break
                px, py, dx = t
                vals += [r((px - size[0] / 2.0) / PPT), r((size[1] / 2.0 - py) / PPT), dx]
            if not ok:
                skipped.append((rel, name, "empty frame"))
                continue
            states[name] = vals
        if states:
            entries.append((rel, states, icon_pose(dp, meta, size)))
    entries.sort()
    users = gun_rsis()
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("# GENERATED by Tools/_Misfits/gen_muzzle_points.py - do not hand edit, rerun the script.\n")
        f.write("# Per state 12 numbers, for facings S N E W in that order  x y dx  (tiles from sprite centre, +y up, dx is barrel direction).\n")
        for rel, states, pose in entries:
            f.write(f"- type: muzzlePointTable\n  id: {rel}\n")
            guns = sorted(users.get(rel, []))
            if guns:
                f.write(f"  guns: [{', '.join(guns)}]\n")
            if pose:
                f.write(f"  iconState: {pose[0]}\n")
                f.write(f"  icon: [{', '.join(('%g' % v) for v in pose[1])}]\n")
            f.write("  points:\n")
            for name, vals in sorted(states.items()):
                f.write(f"    {name}: [{', '.join(('%g' % v) for v in vals)}]\n")
    print(f"covered {len(entries)} rsis, {sum(len(s) for _, s, _ in entries)} states, {sum(1 for e in entries if e[2])} aim poses, skipped {len(skipped)}")
    for s in skipped:
        print("skipped", s)


if __name__ == "__main__":
    sys.exit(main())
