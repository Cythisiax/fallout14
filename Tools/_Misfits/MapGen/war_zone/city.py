# #Cythisiax Added - War zone map maker, city part. Streets, shoulders, lots, landmarks and the map edge
#
# What this does in plain words
# First a fixed frame of streets is cut around the station so a street touches every side of it,
# with a wide boulevard going south and another going east. Then the rest of the map is split again
# and again into blocks. Blocks near the station are small and dense, the outer ring gets bigger
# lots, and four big open landmarks sit on the diagonals (a plaza, a crater park, a rubble field
# and a parking lot).
# Roads are not a clean grid. Some side streets die out and fade into the wasteland over 20 to 40
# tiles, chunks get wiped out, and rubble, concrete patches, dirt and potholes eat into the asphalt.
# Most roads get a ragged one tile shoulder instead of a sidewalk, and only some stretches get a curb.
# Lane lines are faint, and a thin layer of grime decals, wrecks, razorwire and barriers goes on top.
#
# What it leaves on the shared notice board (canvas.zones)
#   lots            (x0, y0, x1, y1) inclusive rects for the buildings part, one tile clear of the shoulder
#   lot_rings       same order as lots, 1 for the dense ring near the station and 2 for the outer ring or beyond
#   roads           set of (x, y) tiles that are road or shoulder
#   parks           list of park rects
#   plazas          list of plaza rects
#   parking         list of parking lot rects, handy for wrecked cars
#   rubble_fields   list of flattened block rects
#   landmarks       list of (name, rect) for the 4 open diagonal landmarks, names are plaza, crater_park, rubble_field, parking
#   avenues         list of (x0, y0, x1, y1) wide strips, handy for barricades
#   road_ends       list of (x, y) tiles where a fading street runs out
#   edge_wall_tiles set of (x, y) tiles that hold the border wall
#
# The station box and the west rail strip are kept plain ground with no lots on them and no road
# tiles. The streets run right up against them though.

import math

WALL = "N14WallConcreteSlantedIndestructible"
TREES = ("N14FloraTreeDead1", "N14FloraTreeDead2")
LAMPS_RIGHT = ("N14LightStreetLampPostAlwaysPoweredRight", "N14LightStreetLampPostAlwaysPoweredRight2")
LAMPS_LEFT = ("N14LightStreetLampPostAlwaysPoweredLeft", "N14LightStreetLampPostAlwaysPoweredLeft2")

AVENUE_LINE = "RoadMiddleSolidSplit1"
STREET_LINE = "RoadMiddleBrokenSplit1"
EDGE_LINES = ("RoadEdgeSingle2", "RoadEdgeSingleBroken2")
GRIME_IDS = ("line", "thinline", "splatter", "star", "brush")
GRIME_TINTS = ("#6D644B", "#191715", "#191714")

ROAD_TILES = ("FloorAsphalt", "N14FloorRoadInnerMiddle", "N14FloorRoadOuterMiddlePath")
CURB_TOP, CURB_BOTTOM, CURB_LEFT, CURB_RIGHT = (
    "N14FloorRoadTop", "N14FloorRoadBottom", "N14FloorRoadLeft", "N14FloorRoadRight")

WRECK_PROTOS = ("N14WreckCoupe", "N14WreckMusclecar", "N14WreckSportscar", "N14WreckVan")
RAZORWIRE = "N14BarricadeRazorwire"
BARRIERS = ("N14BarricadeConcreteBarrier", "N14BarricadeMetal")

MIN_BLOCK = 16

# station area as the station part reserves it, plus the street frame hugging it
STATION_RESERVE = (-40, -6, 40, 14)      # x0, y0, x1, y1
TRACK_ROWS = (-2, 1)                     # rows of the track strip running out to the west edge
# full length streets cut first as (axis, start, width, only when this test says yes)
FRAME_CUTS = (
    ("h", -13, 7, None),                 # south boulevard
    ("h", 15, 5, None),                  # north street
    ("v", -48, 5, None),                 # west street
    ("v", 43, 7, None),                  # east boulevard
    ("h", 6, 3, lambda r: r[2] <= -49 and r[1] == -6 and r[3] == 14),   # street above the west rail strip
)


def hexa(v):
    return "%02X" % v


def build(canvas, rng, args):
    X0, Y0 = canvas.X0, canvas.Y0
    W, H = canvas.W, canvas.H
    X1, Y1 = X0 + W - 1, Y0 + H - 1
    EDGE = 2
    S = max(0.75, W / 192.0)      # everything outside the fixed station frame scales with this
    rnd = rng.random

    # ------------------------------------------------------------- tiles
    for name, count in (
        ("FloorAsphalt", 10), ("N14FloorRoadInnerMiddle", 1), ("N14FloorRoadOuterMiddlePath", 1),
        ("N14FloorConcreteRoad", 6), ("FloorRubble", 4), ("FloorDirtNew", 1), ("FloorWasteland", 4),
        ("N14FloorConcrete", 6), ("N14FloorConcreteDark", 6), ("N14FloorConcreteGreyBay", 1),
        ("N14FloorConcreteTileGoon", 1), ("N14FloorConcreteHexacrete", 1), ("N14FloorConcreteHexacreteDark", 1),
        ("FloorGrayConcreteSmooth", 4), (CURB_TOP, 1), (CURB_BOTTOM, 1), (CURB_LEFT, 1), (CURB_RIGHT, 1),
    ):
        canvas.register_tile(name, count)
    canvas.preview_colors.update({
        "FloorAsphalt": (58, 58, 62), "N14FloorRoadInnerMiddle": (64, 64, 68),
        "N14FloorRoadOuterMiddlePath": (70, 70, 74), "N14FloorConcreteRoad": (112, 108, 104),
        "FloorRubble": (130, 100, 70), "FloorDirtNew": (120, 88, 52), "FloorWasteland": (150, 124, 84),
        "N14FloorConcrete": (170, 168, 160), "N14FloorConcreteDark": (118, 116, 112),
        "N14FloorConcreteGreyBay": (150, 150, 150), "N14FloorConcreteTileGoon": (190, 186, 176),
        "N14FloorConcreteHexacrete": (200, 196, 184), "N14FloorConcreteHexacreteDark": (150, 146, 138),
        "FloorGrayConcreteSmooth": (140, 140, 138), CURB_TOP: (84, 84, 88), CURB_BOTTOM: (84, 84, 88),
        CURB_LEFT: (84, 84, 88), CURB_RIGHT: (84, 84, 88),
    })

    # ------------------------------------------------ split the map into blocks
    blocks = []     # dicts with rect, sides and the block type later on
    strips = []     # road strips, used later for lane lines, lamps and fading

    # landmark centres on the four diagonals, they get left big and open
    lm_pts = [(sx * int(56 * S), sy * int(56 * S)) for sx in (-1, 1) for sy in (-1, 1)]

    def ring_of(cx, cy):
        r = max(abs(cx), abs(cy)) / S
        return 1 if r < 45 else (2 if r < 80 else 3)

    def leaf_target(x0, y0, x1, y1):
        for (px, py) in lm_pts:
            if x0 <= px <= x1 and y0 <= py <= y1:
                return 44 * S
        ring = ring_of((x0 + x1) // 2, (y0 + y1) // 2)
        return (20, 30, 38)[ring - 1] * S

    def split(x0, y0, x1, y1, sides):
        l, r, b, t = sides
        # the fixed street frame goes in first
        for (axis, pos, rw, test) in FRAME_CUTS:
            if test is not None and not test((x0, y0, x1, y1)):
                continue
            if axis == "h" and y0 < pos and pos + rw - 1 < y1:
                strips.append({"horiz": True, "a": pos, "w": rw, "lo": x0, "hi": x1,
                               "avenue": rw >= 5, "frame": test is None})
                split(x0, y0, x1, pos - 1, (l, r, b, rw))
                split(x0, pos + rw, x1, y1, (l, r, rw, t))
                return
            if axis == "v" and x0 < pos and pos + rw - 1 < x1:
                strips.append({"horiz": False, "a": pos, "w": rw, "lo": y0, "hi": y1,
                               "avenue": rw >= 5, "frame": True})
                split(x0, y0, pos - 1, y1, (l, rw, b, t))
                split(pos + rw, y0, x1, y1, (rw, r, b, t))
                return
        w, h = x1 - x0 + 1, y1 - y0 + 1
        target = leaf_target(x0, y0, x1, y1)
        # sometimes a block that could stay whole gets cut anyway so sizes vary
        want_split = max(w, h) > target * 1.35 or (max(w, h) > target * 0.95 and rnd() < 0.3)
        options = []
        for horiz_axis, d in ((False, w), (True, h)):
            rw = 5 if d > 70 * S else rng.randint(3, 4)
            if d < 2 * MIN_BLOCK + rw:
                continue
            options.append((horiz_axis, d, rw))
        if not want_split or not options:
            blocks.append({"rect": (x0, y0, x1, y1), "sides": sides})
            return
        options.sort(key=lambda o: -o[1])
        horiz_axis, d, rw = options[0] if (len(options) == 1 or rnd() < 0.8) else options[1]
        lo, hi = MIN_BLOCK, d - rw - MIN_BLOCK
        a = max(lo, min(hi, int(round(rng.triangular(lo, hi)))))
        if not horiz_axis:
            rx0 = x0 + a
            strips.append({"horiz": False, "a": rx0, "w": rw, "lo": y0, "hi": y1,
                           "avenue": rw >= 5, "frame": False})
            split(x0, y0, rx0 - 1, y1, (l, rw, b, t))
            split(rx0 + rw, y0, x1, y1, (rw, r, b, t))
        else:
            ry0 = y0 + a
            strips.append({"horiz": True, "a": ry0, "w": rw, "lo": x0, "hi": x1,
                           "avenue": rw >= 5, "frame": False})
            split(x0, y0, x1, ry0 - 1, (l, r, b, rw))
            split(x0, ry0 + rw, x1, y1, (l, r, rw, t))

    split(X0 + EDGE, Y0 + EDGE, X1 - EDGE, Y1 - EDGE, (0, 0, 0, 0))

    # ----------------------------------------------------------- kind grid
    # R road, W sidewalk strip, S ragged shoulder, G ground where a road faded out, L lot ground,
    # P park, T park path, Z plaza, K parking, F rubble field, X station ground, E map edge
    kind = [["R"] * W for _ in range(H)]

    def kset(x, y, k):
        if X0 <= x <= X1 and Y0 <= y <= Y1:
            kind[y - Y0][x - X0] = k

    def kget(x, y):
        if X0 <= x <= X1 and Y0 <= y <= Y1:
            return kind[y - Y0][x - X0]
        return "E"

    keep_out = [
        (STATION_RESERVE[0] - 3, STATION_RESERVE[1] - 1, STATION_RESERVE[2] + 2, STATION_RESERVE[3] + 1),
        (X0, TRACK_ROWS[0] - 4, STATION_RESERVE[0] - 1, TRACK_ROWS[1] + 4),
    ]

    def hits_keep_out(r):
        for (a0, b0, a1, b1) in keep_out:
            if r[0] <= a1 and r[2] >= a0 and r[1] <= b1 and r[3] >= b0:
                return True
        return False

    def sublots(r, max_lot):
        x0, y0, x1, y1 = r
        w, h = x1 - x0 + 1, y1 - y0 + 1
        if w >= h and (w > max_lot or (w >= 26 and rnd() < 0.3)) and w >= 28:
            a = rng.randint(12, w - 14)
            return sublots((x0, y0, x0 + a - 1, y1), max_lot) + sublots((x0 + a + 2, y0, x1, y1), max_lot)
        if h > w and (h > max_lot or (h >= 26 and rnd() < 0.3)) and h >= 28:
            a = rng.randint(12, h - 14)
            return sublots((x0, y0, x1, y0 + a - 1), max_lot) + sublots((x0, y0 + a + 2, x1, y1), max_lot)
        if w > max_lot and w >= 28:
            a = rng.randint(12, w - 14)
            return sublots((x0, y0, x0 + a - 1, y1), max_lot) + sublots((x0 + a + 2, y0, x1, y1), max_lot)
        if h > max_lot and h >= 28:
            a = rng.randint(12, h - 14)
            return sublots((x0, y0, x1, y0 + a - 1), max_lot) + sublots((x0, y0 + a + 2, x1, y1), max_lot)
        return [r]

    # pick which block holds each landmark
    lm_types = ["plaza", "crater_park", "rubble_field", "parking"]
    rng.shuffle(lm_types)
    landmark_of = {}      # block index -> name
    for i, (px, py) in enumerate(lm_pts):
        best, bd = None, None
        for bi, blk in enumerate(blocks):
            if bi in landmark_of or hits_keep_out(blk["rect"]):
                continue
            x0, y0, x1, y1 = blk["rect"]
            d = abs((x0 + x1) / 2.0 - px) + abs((y0 + y1) / 2.0 - py)
            if bd is None or d < bd:
                best, bd = bi, d
        landmark_of[best] = lm_types[i]

    lots, lot_rings, parks, plazas, parking, fields, landmarks = [], [], [], [], [], [], []
    for bi, blk in enumerate(blocks):
        x0, y0, x1, y1 = blk["rect"]
        l, r_, b, t = blk["sides"]
        ring = ring_of((x0 + x1) // 2, (y0 + y1) // 2)
        forced_x = hits_keep_out(blk["rect"])
        # the shoulder ring is 1 tile on every side that faces a street
        rl, rr, rb, rt = (1 if l else 0), (1 if r_ else 0), (1 if b else 0), (1 if t else 0)
        if forced_x:
            rl = rr = rb = rt = 0
        side_kind = {s: ("W" if rnd() < 0.22 else "S") for s in "lrbt"}
        blk["curb"] = {s: rnd() < 0.40 for s in "lrbt"}
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                k = None
                if x == x0 and rl:
                    k = side_kind["l"]
                elif x == x1 and rr:
                    k = side_kind["r"]
                elif y == y0 and rb:
                    k = side_kind["b"]
                elif y == y1 and rt:
                    k = side_kind["t"]
                kset(x, y, k or "L")
        ix0, ix1, iy0, iy1 = x0 + rl, x1 - rr, y0 + rb, y1 - rt
        inner = (ix0, iy0, ix1, iy1)
        iw, ih = ix1 - ix0 + 1, iy1 - iy0 + 1
        roll = rnd()
        name = landmark_of.get(bi)
        if forced_x:
            btype = "X"
        elif name == "plaza":
            btype = "Z"
        elif name == "crater_park":
            btype = "P"
        elif name == "rubble_field":
            btype = "F"
        elif name == "parking":
            btype = "K"
        elif min(iw, ih) < 14:
            btype = "P" if roll < 0.4 else "F"
        else:
            pk, pr, zz, fl = {1: (0.04, 0.04, 0.0, 0.06), 2: (0.08, 0.07, 0.01, 0.10),
                              3: (0.10, 0.08, 0.02, 0.14)}[ring]
            btype = ("P" if roll < pk else "K" if roll < pk + pr else "Z" if roll < pk + pr + zz
                     else "F" if roll < pk + pr + zz + fl else "L")
        blk["type"] = btype
        for y in range(iy0, iy1 + 1):
            for x in range(ix0, ix1 + 1):
                kset(x, y, btype)
        if name:
            landmarks.append((name, inner))
        if btype == "L":
            lot = (ix0 + 1, iy0 + 1, ix1 - 1, iy1 - 1)
            for sl in sublots(lot, 26 if ring == 1 else 44):
                lots.append(sl)
                lot_rings.append(1 if ring == 1 else 2)
        elif btype == "P":
            parks.append(inner)
            if not name:
                pcx, pcy = (ix0 + ix1) // 2, (iy0 + iy1) // 2
                if rnd() < 0.7:
                    for x in range(ix0, ix1 + 1):
                        kset(x, pcy, "T")
                if rnd() < 0.7:
                    for y in range(iy0, iy1 + 1):
                        kset(pcx, y, "T")
        elif btype == "Z":
            plazas.append(inner)
        elif btype == "K":
            parking.append(inner)
        elif btype == "F":
            fields.append(inner)

    # station ground and the west rail strip
    def in_station_ground(x, y):
        a0, b0, a1, b1 = STATION_RESERVE
        if a0 <= x <= a1 and b0 <= y <= b1:
            return True
        return TRACK_ROWS[0] <= y <= TRACK_ROWS[1] and x < a0

    for y in range(STATION_RESERVE[1], STATION_RESERVE[3] + 1):
        for x in range(STATION_RESERVE[0], STATION_RESERVE[2] + 1):
            kset(x, y, "X")
    for y in range(TRACK_ROWS[0], TRACK_ROWS[1] + 1):
        for x in range(X0, STATION_RESERVE[0]):
            kset(x, y, "X")

    # --------------------------------------------------------------- noise
    def field(scale):
        nx, ny = W // scale + 3, H // scale + 3
        lat = [[rng.random() for _ in range(nx)] for _ in range(ny)]
        xs = []
        for x in range(W):
            fx = x / scale
            i = int(fx)
            t = fx - i
            xs.append((i, t * t * (3 - 2 * t)))
        out = []
        for y in range(H):
            fy = y / scale
            j = int(fy)
            u = fy - j
            u = u * u * (3 - 2 * u)
            r0, r1 = lat[j], lat[j + 1]
            row = []
            for (i, t) in xs:
                a = r0[i] + (r0[i + 1] - r0[i]) * t
                bb = r1[i] + (r1[i + 1] - r1[i]) * t
                row.append(a + (bb - a) * u)
            out.append(row)
        return out

    f_big, f_mid, f_small, f_area, f_low = field(20), field(7), field(3), field(56), field(12)

    # ------------------------------------------- which road tiles survive
    # each street strip decides its own tiles and a tile lives if any strip over it keeps it
    alive = [[False] * W for _ in range(H)]
    axis_at = [[0] * W for _ in range(H)]          # 1 runs east west, 2 runs north south, 3 both
    end_weight = [[0.0] * W for _ in range(H)]     # 0 in the open and up to 0.75 right at a dead end
    road_ends = []

    def protected(x, y):
        # keep the street frame whole near the station so it always touches the station area
        return -52 <= x <= 56 and -20 <= y <= 25

    for s in strips:
        horiz, a, w, lo, hi = s["horiz"], s["a"], s["w"], s["lo"], s["hi"]
        length = hi - lo + 1
        # fading end, only side streets and some of the outer boulevard stretches
        fade_end, fade_len, trim = None, 0, 0
        if not s["frame"] and rnd() < (0.30 if not s["avenue"] else 0.2) and length > 28:
            fade_end = rng.choice((lo, hi))
            fade_len = min(rng.randint(20, 40), int(length * 0.6))
            trim = rng.randint(0, 10)
        # wiped chunks along long roads
        wipes = []
        if length >= 40:
            p = lo + rng.randint(25, 60)
            while p < hi - 6:
                wl = rng.randint(3, 10)
                wipes.append((p, p + wl - 1))
                p += wl + rng.randint(25, 60)
        for p in range(lo, hi + 1):
            if fade_end is not None:
                d = (p - lo) if fade_end == lo else (hi - p)
                if d < trim:
                    continue
                d -= trim
                cov = 1.0 if d >= fade_len else 0.25 + 0.75 * (d / float(fade_len))
            else:
                cov = 1.0
            wiped = any(wa <= p <= wb for (wa, wb) in wipes)
            for q in range(w):
                x, y = (p, a + q) if horiz else (a + q, p)
                if not (X0 + EDGE <= x <= X1 - EDGE and Y0 + EDGE <= y <= Y1 - EDGE):
                    continue
                if in_station_ground(x, y) or kget(x, y) == "X":
                    continue
                iy, ix = y - Y0, x - X0
                if not protected(x, y):
                    if wiped:
                        continue
                    # low frequency missing chunks going back to wasteland
                    if f_mid[iy][ix] > 0.76 and f_big[iy][ix] > 0.55 and not s["frame"]:
                        continue
                    if f_mid[iy][ix] > 0.80 and f_low[iy][ix] > 0.55:
                        continue
                    # ragged outer rows where dirt creeps in from the sides
                    if w >= 4 and (q == 0 or q == w - 1) and rnd() < 0.12 + 0.35 * max(0.0, f_low[iy][ix] - 0.5):
                        continue
                if cov < 1.0 and rnd() > cov:
                    continue
                alive[iy][ix] = True
                end_weight[iy][ix] = max(end_weight[iy][ix], 1.0 - cov)
                axis_at[iy][ix] |= 1 if horiz else 2
        if fade_end is not None:
            ex = lo + trim if fade_end == lo else hi - trim
            for q in range(w):
                road_ends.append((ex, a + q) if horiz else (a + q, ex))

    # gone road tiles become ground, and shoulder tiles with no road beside them do too
    for iy in range(H):
        for ix in range(W):
            if kind[iy][ix] == "R" and not alive[iy][ix]:
                kind[iy][ix] = "G"

    def alive_near(x, y, rad):
        for yy in range(y - rad, y + rad + 1):
            for xx in range(x - rad, x + rad + 1):
                if X0 <= xx <= X1 and Y0 <= yy <= Y1 and alive[yy - Y0][xx - X0]:
                    return True
        return False

    for iy in range(H):
        for ix in range(W):
            if kind[iy][ix] in ("W", "S") and not alive_near(ix + X0, iy + Y0, 1):
                kind[iy][ix] = "G"

    # curbs on about 40 percent of stretches, they sit on the road row touching the shoulder
    curbs = {}
    for blk in blocks:
        if blk["type"] == "X":
            continue
        x0, y0, x1, y1 = blk["rect"]
        l, r_, b, t = blk["sides"]
        sc = blk["curb"]
        if sc["l"] and l:
            for y in range(y0, y1 + 1):
                curbs[(x0 - 1, y)] = CURB_RIGHT
        if sc["r"] and r_:
            for y in range(y0, y1 + 1):
                curbs[(x1 + 1, y)] = CURB_LEFT
        if sc["b"] and b:
            for x in range(x0, x1 + 1):
                curbs[(x, y0 - 1)] = CURB_TOP
        if sc["t"] and t:
            for x in range(x0, x1 + 1):
                curbs[(x, y1 + 1)] = CURB_BOTTOM

    # --------------------------------------------------------------- paint
    pothole_marks = []
    road_tiles = []
    for iy in range(H):
        y = iy + Y0
        krow = kind[iy]
        for ix in range(W):
            x = ix + X0
            k = krow[ix]
            wear = 0.5 * f_big[iy][ix] + 0.3 * f_mid[iy][ix] + 0.2 * f_small[iy][ix] + 0.5 * (f_area[iy][ix] - 0.5)
            if k == "R":
                road_tiles.append((x, y))
                near_edge = (kget(x - 1, y) != "R" or kget(x + 1, y) != "R"
                             or kget(x, y - 1) != "R" or kget(x, y + 1) != "R")
                ew = end_weight[iy][ix]
                if wear > 0.74 - ew * 0.12:
                    t = "FloorDirtNew" if rnd() < 0.5 else "FloorRubble"
                elif wear > 0.66 - ew * 0.12:
                    t = "FloorRubble"
                elif f_mid[iy][ix] > 0.68 and f_small[iy][ix] > 0.45:
                    t = "FloorGrayConcreteSmooth"
                elif wear > 0.58:
                    t = "N14FloorConcreteRoad"
                elif near_edge and f_low[iy][ix] > 0.62 and rnd() < 0.5:
                    t = "FloorDirtNew"
                elif (x, y) in curbs:
                    t = curbs[(x, y)]
                else:
                    q = rnd()
                    t = ("N14FloorRoadInnerMiddle" if q < 0.62 else
                         "FloorAsphalt" if q < 0.85 else "N14FloorRoadOuterMiddlePath")
                    if rnd() < 0.0025:
                        t = "FloorRubble"
                        pothole_marks.append((x, y))
                    elif rnd() < 0.01 + ew * 0.08:
                        t = "FloorRubble"
            elif k == "W":
                if wear > 0.72:
                    t = "FloorDirtNew" if rnd() < 0.4 else "FloorRubble"
                elif wear > 0.60:
                    t = "N14FloorConcreteDark"
                else:
                    t = "N14FloorConcrete" if rnd() < 0.94 else "N14FloorConcreteGreyBay"
            elif k == "S":
                q = rnd() + (wear - 0.5) * 0.6
                t = ("N14FloorConcreteDark" if q < 0.45 else "FloorRubble" if q < 0.75
                     else "FloorWasteland")
            elif k == "G":
                q = rnd()
                if alive_near(x, y, 2):
                    t = "FloorDirtNew" if q < 0.4 else ("FloorRubble" if q < 0.55 else "FloorWasteland")
                else:
                    t = "FloorWasteland" if q < 0.85 else "FloorDirtNew"
            elif k == "L":
                if wear > 0.64:
                    t = "FloorRubble"
                elif wear > 0.54:
                    t = "FloorDirtNew"
                elif wear > 0.45:
                    t = "N14FloorConcreteDark"
                else:
                    t = "N14FloorConcrete"
                if rnd() < 0.03:
                    t = "FloorWasteland"
            elif k == "F":
                q = wear + (rnd() - 0.5) * 0.2
                t = "FloorRubble" if q > 0.45 else ("FloorDirtNew" if q > 0.35 else "FloorWasteland")
            elif k == "P":
                t = "FloorDirtNew" if (f_mid[iy][ix] + (rnd() - 0.5) * 0.2) > 0.42 else "FloorWasteland"
                if wear > 0.68 and rnd() < 0.5:
                    t = "FloorRubble"
            elif k == "T":
                t = "N14FloorConcreteDark" if wear > 0.55 else "N14FloorConcrete"
                if rnd() < 0.12:
                    t = "FloorDirtNew"
            elif k == "Z":
                chk = ((x // 3) + (y // 3)) % 2
                t = "N14FloorConcreteHexacrete" if chk else "N14FloorConcreteTileGoon"
                if wear > 0.62:
                    t = "N14FloorConcreteHexacreteDark"
                if wear > 0.70 and rnd() < 0.6:
                    t = "FloorRubble"
            elif k == "K":
                if wear > 0.68:
                    t = "FloorRubble"
                elif wear > 0.58:
                    t = "N14FloorConcreteRoad"
                else:
                    t = "FloorAsphalt"
            else:   # X, the station ground and rail strip
                t = "FloorWasteland" if rnd() < 0.8 else "FloorDirtNew"
            canvas.set_tile(x, y, t)

    # the map edge ring
    edge_tiles = set()
    for y in range(Y0, Y1 + 1):
        for x in range(X0, X1 + 1):
            if x < X0 + EDGE or x > X1 - EDGE or y < Y0 + EDGE or y > Y1 - EDGE:
                canvas.set_tile(x, y, "FloorWasteland")
                kset(x, y, "E")
                edge_tiles.add((x, y))
                canvas.add(WALL, x, y, solid=True)

    # --------------------------------------------------------- decals on the roads
    def is_road_tile(x, y):
        return canvas.tile(x, y) in ROAD_TILES and kget(x, y) == "R"

    alphas = (0x19, 0x1F, 0x27, 0x2F, 0x37, 0x3F)
    grime_alphas = (0x0C, 0x10, 0x14, 0x18, 0x1C)
    steps = 12

    def qangle():
        return rng.randrange(steps) * (2 * math.pi / steps)

    # lane lines, faint, with about 30 percent of them skipped in short runs
    for s in strips:
        base = "#D8B63C" if s["avenue"] else "#E4E0D0"
        did = AVENUE_LINE if s["avenue"] else STREET_LINE
        c = s["a"] + s["w"] / 2.0 - 0.5
        skip = 0
        for p in range(s["lo"] + 1, s["hi"]):
            if skip > 0:
                skip -= 1
                continue
            if rnd() < 0.105:
                skip = rng.randint(2, 4)
                continue
            if s["horiz"]:
                x, y, px, py, ang = p, int(math.floor(c + 0.5)), p, c, 0.0
            else:
                x, y, px, py, ang = int(math.floor(c + 0.5)), p, c, p, math.pi / 2
            if not is_road_tile(x, y):
                continue
            canvas.decal(did, px, py, base + hexa(rng.choice(alphas)), ang)

    # faint edge lines where the road meets the shoulder
    for (x, y) in road_tiles:
        if not is_road_tile(x, y) or rnd() > 0.22:
            continue
        ns = kget(x, y - 1) != "R" or kget(x, y + 1) != "R"
        ew = kget(x - 1, y) != "R" or kget(x + 1, y) != "R"
        if not (ns or ew):
            continue
        canvas.decal(rng.choice(EDGE_LINES), x, y, "#E4E0D0" + hexa(rng.choice(alphas)),
                     0.0 if ns else math.pi / 2)

    # grime, about half a decal per road tile
    for (x, y) in road_tiles:
        n = (1 if rnd() < 0.5 else 0) + (1 if rnd() < 0.04 else 0)
        for _ in range(n):
            canvas.decal(rng.choice(GRIME_IDS), x + rnd() * 0.8, y + rnd() * 0.8,
                         rng.choice(GRIME_TINTS) + hexa(rng.choice(grime_alphas)), qangle())

    # potholes get a dark smear around them
    for (x, y) in pothole_marks:
        canvas.decal("splatter", x, y, "#191715" + hexa(0x30), qangle())

    # ------------------------------------------ wrecks, razorwire and barriers on the roads
    def guarded(x, y):
        a0, b0, a1, b1 = STATION_RESERVE
        if a0 - 2 <= x <= a1 + 2 and b0 - 2 <= y <= b1 + 2:
            return True
        return TRACK_ROWS[0] - 2 <= y <= TRACK_ROWS[1] + 2 and x <= a0 + 1

    taken = set()

    def near_taken(x, y, rad):
        for yy in range(y - rad, y + rad + 1):
            for xx in range(x - rad, x + rad + 1):
                if (xx, yy) in taken:
                    return True
        return False

    def road_ok(x, y):
        return (X0 <= x <= X1 and Y0 <= y <= Y1 and kind[y - Y0][x - X0] == "R"
                and canvas.is_free(x, y) and not guarded(x, y))

    wrecks = wire = barriers = 0
    for (x, y) in road_tiles:
        ew = end_weight[y - Y0][x - X0]
        if rnd() > 0.115 * (1.0 + ew * 4.0):
            continue
        if not road_ok(x, y) or near_taken(x, y, 3):
            continue
        axis = axis_at[y - Y0][x - X0]
        roll = rnd()
        if roll < 0.40 and axis in (1, 2):
            dx, dy = (1, 0) if axis == 1 else (0, 1)
            if not road_ok(x + dx, y + dy):
                continue
            rot = rng.choice((0.0, math.pi)) if axis == 1 else rng.choice((math.pi / 2, 3 * math.pi / 2))
            proto = rng.choice(WRECK_PROTOS)
            canvas.add(proto, x, y, rot=rot, solid=True)
            canvas.solid.setdefault((x + dx, y + dy), proto)
            taken.add((x + dx, y + dy))
            wrecks += 1
        elif roll < 0.75:
            canvas.add(RAZORWIRE, x, y, rot=(math.pi / 2 if axis == 2 else 0.0), solid=True)
            wire += 1
        else:
            canvas.add(rng.choice(BARRIERS), x, y, rot=(math.pi / 2 if axis == 2 else 0.0), solid=True)
            barriers += 1
        taken.add((x, y))

    # ---------------------------------------------------------- street lamps
    lamp_budget = 560
    lamp_count = 0
    avenue_zones = []
    for s in strips:
        if not s["avenue"]:
            continue
        a, w = s["a"], s["w"]
        if s["horiz"]:
            avenue_zones.append((s["lo"], a, s["hi"], a + w - 1))
        else:
            avenue_zones.append((a, s["lo"], a + w - 1, s["hi"]))
        p = s["lo"] + rng.randint(3, 10)
        while p < s["hi"] - 2:
            for side in (0, 1):
                if lamp_count >= lamp_budget or rnd() < 0.3:
                    continue
                if s["horiz"]:
                    x, y = p, (a - 1 if side == 0 else a + w)
                else:
                    x, y = (a - 1 if side == 0 else a + w), p
                pool = LAMPS_RIGHT if side == 0 else LAMPS_LEFT
                if kget(x, y) in ("W", "S") and canvas.is_free(x, y) and not guarded(x, y):
                    canvas.add(pool[rng.randrange(2)], x, y, solid=True)
                    lamp_count += 1
            p += rng.randint(14, 22)

    # ------------------------------------------------------------- dead trees
    for (px0, py0, px1, py1) in parks:
        for y in range(py0, py1 + 1):
            for x in range(px0, px1 + 1):
                if kget(x, y) == "P" and rnd() < 0.022 and canvas.is_free(x, y):
                    canvas.add(TREES[rng.randrange(2)], x, y, solid=True)

    # ---------------------------------------------------------- publish zones
    roads = set()
    for iy in range(H):
        krow = kind[iy]
        y = iy + Y0
        for ix in range(W):
            if krow[ix] in ("R", "W", "S"):
                roads.add((ix + X0, y))
    canvas.zones["lots"] = lots
    canvas.zones["lot_rings"] = lot_rings
    canvas.zones["roads"] = roads
    canvas.zones["parks"] = parks
    canvas.zones["plazas"] = plazas
    canvas.zones["parking"] = parking
    canvas.zones["rubble_fields"] = fields
    canvas.zones["landmarks"] = landmarks
    canvas.zones["avenues"] = avenue_zones
    canvas.zones["road_ends"] = road_ends
    canvas.zones["edge_wall_tiles"] = edge_tiles
    print("  city: %d blocks, %d lots, %d parks, %d plazas, %d parking, %d rubble fields, %d lamps" % (
        len(blocks), len(lots), len(parks), len(plazas), len(parking), len(fields), lamp_count))
    print("  city roads: %d road tiles, %d wrecks, %d razorwire, %d barriers, %d potholes, %d fading ends" % (
        len(road_tiles), wrecks, wire, barriers, len(pothole_marks), len(road_ends)))
