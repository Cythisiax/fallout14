# #Cythisiax Added - War zone map maker, buildings part. Fills the city lots with bombed out buildings.
#
# What this does in plain words
# Takes every lot the city part published in canvas.zones["lots"] and builds ruined buildings in it.
# Big lots get split into two or three smaller buildings with an alley between them. Each building is
# planned as a clean layout first (rooms, doors, windows) and then the war is applied on top of it.
# Roughly 10 percent get flattened to a foundation, 40 percent get heavy damage, 35 percent partial and 15 percent light.
# Damage only ever removes or shrinks walls so a room can never get sealed shut by the war.
#
# What it publishes on the shared board
#   canvas.zones["buildings"]   list of (x0, y0, x1, y1) building rects
#   canvas.zones["interiors"]   set of (x, y) floor tiles inside buildings that are walkable and free
#   canvas.zones["building_info"]  list of (x0, y0, x1, y1, kind, damage) in the same order as buildings
# Every wall, window, door and big furniture piece is added with solid=True so other parts keep off it.

import math

# ---------------------------------------------------------------------------- tiles
# name -> (variant count, placementVariants list) taken from the tile prototypes
TILES = {
    "FloorMS13WoodCommon": (4, [0, 1, 2, 3]),
    "FloorMS13WoodCommonDamaged": (4, [0, 1, 2, 3]),
    "FloorMS13WoodWideDamaged": (4, [0, 1, 2, 3]),
    "FloorMS13CarpetRed": (1, None),
    "FloorMS13CarpetBlue": (1, None),
    "FloorMS13Concrete": (1, None),
    "FloorMS13ConcreteIndustrial": (1, None),
    "FloorMS13ConcreteIndustrialAlt": (1, None),
    "FloorMS13TileConcreteSmall": (3, [0, 1, 2]),
    "FloorMS13TileSierraBroken": (3, [0, 1, 2]),
    "FloorMS13TileCeramicBroken": (7, [0, 1, 2, 3, 4, 5, 6]),
    "FloorMS13TileBrown": (8, [0, 1, 2, 3, 4, 5, 6, 7]),
    "FloorMS13TileCheck": (8, [0, 1, 2, 3, 4, 5, 6, 7]),
    "FloorMS13TileGrey": (8, [0, 1, 2, 3, 4, 5, 6, 7]),
    "FloorMS13TileWhiteFull": (8, [0, 1, 2, 3, 4, 5, 6, 7]),
    "FloorMS13TileBlack": (8, [0, 1, 2, 3, 4, 5, 6, 7]),
}
PREVIEW = {
    "FloorMS13WoodCommon": (150, 110, 70), "FloorMS13WoodCommonDamaged": (125, 95, 62),
    "FloorMS13WoodWideDamaged": (130, 100, 66), "FloorMS13CarpetRed": (150, 60, 60),
    "FloorMS13CarpetBlue": (70, 85, 140), "FloorMS13Concrete": (125, 125, 120),
    "FloorMS13ConcreteIndustrial": (110, 110, 105), "FloorMS13ConcreteIndustrialAlt": (95, 92, 85),
    "FloorMS13TileConcreteSmall": (135, 135, 128), "FloorMS13TileSierraBroken": (160, 140, 110),
    "FloorMS13TileCeramicBroken": (165, 155, 140), "FloorMS13TileBrown": (140, 105, 80),
    "FloorMS13TileCheck": (190, 190, 180), "FloorMS13TileGrey": (160, 160, 158),
    "FloorMS13TileWhiteFull": (225, 225, 220), "FloorMS13TileBlack": (45, 42, 40),
}

# floor sets per room label, (fresh floors, worn floors)
FLOORS = {
    "house": (["FloorMS13WoodCommon", "FloorMS13CarpetRed", "FloorMS13TileBrown"], "FloorMS13WoodCommonDamaged"),
    "apartment": (["FloorMS13WoodCommon", "FloorMS13CarpetRed", "FloorMS13CarpetBlue"], "FloorMS13WoodCommonDamaged"),
    "office": (["FloorMS13CarpetBlue", "FloorMS13CarpetRed", "FloorMS13TileBrown"], "FloorMS13TileSierraBroken"),
    "classroom": (["FloorMS13WoodCommon", "FloorMS13TileCheck"], "FloorMS13WoodCommonDamaged"),
    "ward": (["FloorMS13TileWhiteFull", "FloorMS13TileGrey"], "FloorMS13TileCeramicBroken"),
    "shop": (["FloorMS13TileCheck", "FloorMS13TileGrey", "FloorMS13TileWhiteFull"], "FloorMS13TileCeramicBroken"),
    "storeroom": (["FloorMS13ConcreteIndustrial", "FloorMS13Concrete"], "FloorMS13ConcreteIndustrialAlt"),
    "corridor": (["FloorMS13TileGrey", "FloorMS13TileConcreteSmall", "FloorMS13TileBrown"], "FloorMS13TileCeramicBroken"),
    "hall": (["FloorMS13ConcreteIndustrial", "FloorMS13Concrete"], "FloorMS13ConcreteIndustrialAlt"),
    "nave": (["FloorMS13WoodWideDamaged", "FloorMS13TileGrey"], "FloorMS13TileCeramicBroken"),
    "vestry": (["FloorMS13CarpetRed", "FloorMS13WoodCommon"], "FloorMS13WoodCommonDamaged"),
}
WALL_BASE_FLOOR = "FloorMS13ConcreteIndustrial"
BURNED_FLOORS = ["FloorMS13ConcreteIndustrialAlt", "FloorMS13ConcreteIndustrialAlt",
                 "FloorMS13TileBlack", "FloorMS13TileCeramicBroken"]

# ---------------------------------------------------------------------------- walls
WALL_SETS = {
    "brick": (["N14WallBrickSlanted", "N14WallBrickAltSlanted", "N14WallBrickGraySlanted"], "N14WallBrickHalf"),
    "concrete": (["N14WallConcreteSlanted", "N14WallConcreteAltSlanted"], "N14WallConcreteHalf"),
    "rust": (["N14WallMetalRustSlantedSlanted", "N14WallIndustrialRustSlanted"], "N14WallMetalRustHalf"),
    "wood": (["N14WallWoodSlanted", "N14WallWoodAltSlanted"], "N14WallWoodHalf"),
    "ruins": (["N14WallRuins"], "N14WallConcreteHalf"),
}
RUINS_WALL = "N14WallRuins"
REBAR = "N14WallRebar"
WINDOWS = ["N14WindowSlanted", "N14WindowSlanted", "N14WindowBars"]
DOORS_IN = ["N14DoorWoodRoomDamaged", "N14DoorWoodSlanted"]
DOORS_OUT = ["N14DoorWoodSlanted", "N14DoorWoodRoomDamaged"]
DOORS_METAL = ["N14DoorMetalBarSlanted"]
RUBBLE = "N14DecorFloorBrickrubble"
BOOKS = ["N14DecorFloorBookPile1", "N14DecorFloorBookPile2"]
PALLET = "N14DecorFloorPallet"
CARDBOARD = "N14DecorFloorCardboard"
BURN_DECALS = ["burnt1", "burnt2", "burnt3", "burnt4"]
BURN_ALPHAS = [0x30, 0x40, 0x50, 0x60, 0x70, 0x80]
BROKEN_WINDOW = "N14WindowSlantedBroken"
GLASS = ["N14DecorFloorGlass1", "N14DecorFloorGlass2", "N14DecorFloorGlass3",
         "N14DecorFloorGlass4", "N14DecorFloorGlass5", "N14DecorFloorGlass6"]
TILE_RUBBLE = "FloorRubble"
TILE_SCORCH = "FloorAsteroidIronsand"
CRATER_DECALS = ["ForgeCrater1", "ForgeCrater2", "ForgeCrater3"]

# furniture per room label, (proto, solid, weight)
FURNITURE = {
    "house": [("N14BedDirty", True, 3), ("N14BedMattressDirty1", True, 2), ("N14TableWoodSquare", True, 3),
              ("N14ChairWood", False, 3), ("N14ChairArmchair", False, 2), ("N14BookshelfDestroyed", True, 2),
              ("N14TableDeskWoodSmall", True, 2)],
    "apartment": [("N14BedDirty", True, 4), ("N14BedMattressDirty2", True, 2), ("N14TableWoodSquare", True, 2),
                  ("N14ChairWood", False, 3), ("N14ChairArmchair", False, 2), ("N14BookshelfDirty", True, 2)],
    "office": [("N14TableDeskMetalDirty", True, 4), ("N14ChairOfficeRedBroken", False, 3),
               ("N14ChairOfficeBlueBroken", False, 3), ("N14ChairOfficeGreenBroken", False, 2),
               ("N14BookshelfDestroyed", True, 2)],
    "classroom": [("N14TableDeskSchoolDamaged", True, 4), ("N14ChairSchool", False, 5),
                  ("N14BookshelfDirty", True, 1)],
    "ward": [("N14BedDirty", True, 5), ("N14BedMattressDirty3", True, 3), ("N14ChairMetalGreenBroken", False, 2)],
    "shop": [("N14TableCounter", True, 3), ("N14BookshelfDirty", True, 3), ("N14ChairStoolBarRed", False, 2),
             ("N14TableMetalWide", True, 1)],
    "storeroom": [("N14BookshelfDestroyed", True, 2), ("N14ChairMetalFolding", False, 1)],
    "vestry": [("N14TableWoodSquare", True, 2), ("N14ChairWood", False, 3), ("N14BookshelfDirty", True, 2)],
}
FURN_DENSITY = {"house": 0.09, "apartment": 0.09, "office": 0.08, "classroom": 0.12, "ward": 0.1,
                "shop": 0.06, "storeroom": 0.05, "vestry": 0.08}

ENT_HARD_CAP = 28500
ENT_SOFT_CAP = 24500


# ---------------------------------------------------------------------------- plan (local coordinates)
class Plan:
    """A clean building layout before any war damage. u runs the long way, v the short way."""

    def __init__(self, L, D, label):
        self.L, self.D = L, D
        self.k = {}        # (u, v) -> W wall, F floor, N window, D inner door, X outer door, P pillar
        self.rid = {}      # (u, v) -> room id for floor tiles
        self.labels = {}   # room id -> label
        self.n = 0
        self.fixed = {}    # (u, v) -> proto, for pews and other laid out furniture
        self.wide = set()  # outer door tiles that are always bare gaps
        base = self.new_room(label)
        for u in range(L):
            for v in range(D):
                if u in (0, L - 1) or v in (0, D - 1):
                    self.k[(u, v)] = "W"
                else:
                    self.k[(u, v)] = "F"
                    self.rid[(u, v)] = base

    def new_room(self, label):
        self.n += 1
        self.labels[self.n] = label
        return self.n

    def paint(self, u0, v0, u1, v1, label):
        r = self.new_room(label)
        for u in range(u0, u1 + 1):
            for v in range(v0, v1 + 1):
                self.k[(u, v)] = "F"
                self.rid[(u, v)] = r
        return r

    def wall(self, u, v):
        self.k[(u, v)] = "W"
        self.rid.pop((u, v), None)


def gen_bsp(plan, rng, label, a0=None, b0=None, a1=None, b1=None, bad_u=frozenset(), bad_v=frozenset()):
    """Cut the inside into rooms with walls that always keep a doorway."""
    if a0 is None:
        a0, b0, a1, b1 = 1, 1, plan.L - 2, plan.D - 2
    w, h = a1 - a0 + 1, b1 - b0 + 1
    can_u = w >= 7
    can_v = h >= 7
    chance = 0.95 if max(w, h) >= 10 else 0.4
    if not (can_u or can_v) or rng.random() > chance:
        plan.paint(a0, b0, a1, b1, label)
        return
    axis = "u" if (can_u and (not can_v or w >= h)) else "v"
    if can_u and can_v and abs(w - h) <= 2 and rng.random() < 0.5:
        axis = "v" if axis == "u" else "u"
    if axis == "u":
        opts = [c for c in range(a0 + 3, a1 - 2) if c not in bad_u]
        if not opts:
            plan.paint(a0, b0, a1, b1, label)
            return
        c = rng.choice(opts)
        for v in range(b0, b1 + 1):
            plan.wall(c, v)
        p = rng.randint(b0, b1)
        plan.k[(c, p)] = "D"
        gen_bsp(plan, rng, label, a0, b0, c - 1, b1, bad_u, bad_v | {p})
        gen_bsp(plan, rng, label, c + 1, b0, a1, b1, bad_u, bad_v | {p})
    else:
        opts = [c for c in range(b0 + 3, b1 - 2) if c not in bad_v]
        if not opts:
            plan.paint(a0, b0, a1, b1, label)
            return
        c = rng.choice(opts)
        for u in range(a0, a1 + 1):
            plan.wall(u, c)
        p = rng.randint(a0, a1)
        plan.k[(p, c)] = "D"
        gen_bsp(plan, rng, label, a0, b0, a1, c - 1, bad_u | {p}, bad_v)
        gen_bsp(plan, rng, label, a0, c + 1, a1, b1, bad_u | {p}, bad_v)


def gen_corridor(plan, rng, cw, room_label, wmin=4, wmax=6):
    """A hallway down the middle with rooms off it, each room has its own door onto the hallway."""
    L, D = plan.L, plan.D
    if D >= cw + 10:
        dn = (D - 4 - cw) // 2
        ds = D - 4 - cw - dn
        cor = (dn + 2, dn + 1 + cw)
        sides = [((1, dn), dn + 1), ((dn + 3 + cw, D - 2), dn + 2 + cw)]
    else:
        cor = (1, cw)
        sides = [((cw + 2, D - 2), cw + 1)]
    plan.paint(1, cor[0], L - 2, cor[1], "corridor")
    for v in range(cor[0], cor[1] + 1):
        plan.k[(0, v)] = "X"
        if rng.random() < 0.8:
            plan.k[(L - 1, v)] = "X"
    for (r0, r1), wallrow in sides:
        for u in range(1, L - 1):
            plan.wall(u, wallrow)
        u = 1
        while u <= L - 2:
            rest = L - 2 - u + 1
            w = rng.randint(wmin, wmax)
            if rest - w < wmin - 1:
                w = rest
            plan.paint(u, r0, u + w - 1, r1, room_label)
            plan.k[(rng.randint(u, u + w - 1), wallrow)] = "D"
            if u + w <= L - 2:
                for v in range(r0, r1 + 1):
                    plan.wall(u + w, v)
            u += w + 1


def gen_shop(plan, rng):
    """One open shop floor with a back room, the front is the v = 0 side."""
    L, D = plan.L, plan.D
    if D >= 8:
        row = D - 4
        for u in range(1, L - 1):
            plan.wall(u, row)
        plan.paint(1, 1, L - 2, row - 1, "shop")
        plan.paint(1, row + 1, L - 2, D - 2, "storeroom")
        gap = rng.randint(1, L - 3)
        plan.k[(gap, row)] = "D"
        if L >= 12 and rng.random() < 0.7:
            cut = rng.randint(4, L - 5)
            for v in range(row + 1, D - 1):
                plan.wall(cut, v)
            plan.k[(cut, D - 2)] = "F"
            plan.rid[(cut, D - 2)] = plan.rid[(cut - 1, D - 2)]
            plan.k[(rng.randint(2, L - 3), row)] = "D"
    else:
        plan.paint(1, 1, L - 2, D - 2, "shop")


def gen_warehouse(plan, rng):
    L, D = plan.L, plan.D
    plan.paint(1, 1, L - 2, D - 2, "hall")
    if L >= 18 and rng.random() < 0.65:
        cu = rng.choice([rng.randint(5, 7), L - 1 - rng.randint(5, 7)])
        for v in range(1, D - 1):
            plan.wall(cu, v)
        left = cu < L // 2
        a0, a1 = (1, cu - 1) if left else (cu + 1, L - 2)
        plan.paint(a0, 1, a1, D - 2, "storeroom")
        plan.k[(cu, rng.randint(2, D - 3))] = "D"
        if D >= 12:
            plan.k[(cu, rng.randint(2, D - 3))] = "D"
    # loading doors, wide bare gaps on the short ends
    mid = D // 2
    for v in range(mid - 1, mid + 2):
        if (0, v) in plan.k and plan.k.get((1, v)) == "F":
            plan.k[(0, v)] = "X"
            plan.wide.add((0, v))
        if rng.random() < 0.7 and plan.k.get((L - 2, v)) == "F":
            plan.k[(L - 1, v)] = "X"
            plan.wide.add((L - 1, v))
    # pillars give cover on the open floor
    for u in range(5, L - 4, 4):
        for v in (D // 3, (2 * D) // 3):
            if plan.k.get((u, v)) == "F" and 1 < v < D - 2:
                plan.k[(u, v)] = "P"


def gen_church(plan, rng):
    L, D = plan.L, plan.D
    cu = L - 6
    plan.paint(1, 1, cu - 1, D - 2, "nave")
    plan.paint(cu + 1, 1, L - 2, D - 2, "vestry")
    for v in range(1, D - 1):
        plan.wall(cu, v)
    plan.k[(cu, max(2, D // 3))] = "D"
    plan.k[(cu, min(D - 3, (2 * D) // 3))] = "D"
    mid = D // 2
    for v in (mid - 1, mid):
        plan.k[(0, v)] = "X"
        plan.wide.add((0, v))
    # pews, rows of chairs with an aisle down the middle
    for u in range(4, cu - 2, 2):
        for v in range(2, D - 2):
            if v in (mid - 1, mid):
                continue
            if rng.random() < 0.9:
                plan.fixed[(u, v)] = "N14ChairWood"


# ---------------------------------------------------------------------------- ring (outer wall) finishing
def finish_ring(plan, rng, doors, window_p, front_doors=False, front_window_p=None):
    L, D = plan.L, plan.D
    ring = []
    for u in range(1, L - 1):
        ring.append((u, 0))
    for v in range(1, D - 1):
        ring.append((L - 1, v))
    for u in range(L - 2, 0, -1):
        ring.append((u, D - 1))
    for v in range(D - 2, 0, -1):
        ring.append((0, v))

    def inner(c):
        u, v = c
        if v == 0:
            return (u, 1)
        if v == D - 1:
            return (u, D - 2)
        if u == 0:
            return (1, v)
        return (L - 2, v)

    cand = [c for c in ring if plan.k.get(c) == "W" and plan.k.get(inner(c)) == "F"]
    if front_doors:
        door_cand = [c for c in cand if c[1] == 0]
    else:
        door_cand = list(cand)
    rng.shuffle(door_cand)
    have = sum(1 for c in ring if plan.k.get(c) == "X")
    placed = []
    for c in door_cand:
        if have >= doors:
            break
        if any(abs(c[0] - p[0]) + abs(c[1] - p[1]) < 3 for p in placed):
            continue
        plan.k[c] = "X"
        placed.append(c)
        have += 1
    last_window = False
    for c in ring:
        if plan.k.get(c) != "W" or c not in cand:
            last_window = False
            continue
        p = window_p
        if front_window_p is not None and c[1] == 0:
            p = front_window_p
        near_open = False
        i = ring.index(c)
        for j in (i - 1, (i + 1) % len(ring)):
            if plan.k.get(ring[j]) in ("X", "D"):
                near_open = True
        if not near_open and not last_window and rng.random() < p:
            plan.k[c] = "N"
            last_window = True
        else:
            last_window = False


# ---------------------------------------------------------------------------- lot carving
def carve(rect, rng, depth=0):
    x0, y0, x1, y1 = rect
    w, h = x1 - x0 + 1, y1 - y0 + 1
    big = max(w, h)
    if big >= 52:
        p = 1.0
    elif big >= 34:
        p = 0.65
    elif big >= 24:
        p = 0.4
    elif big >= 18:
        p = 0.2
    else:
        p = 0.0
    if depth >= 2 or rng.random() >= p:
        return [rect]
    horizontal = w >= h
    if abs(w - h) <= 4 and rng.random() < 0.5:
        horizontal = not horizontal
    gap = rng.choice([1, 1, 2, 3])
    span = w if horizontal else h
    lo = int(span * 0.35)
    hi = int(span * 0.65)
    if hi - lo < 1:
        return [rect]
    cut = rng.randint(lo, hi)
    if cut < 7 or span - cut - gap < 7:
        return [rect]
    if horizontal:
        a, b = (x0, y0, x0 + cut - 1, y1), (x0 + cut + gap, y0, x1, y1)
    else:
        a, b = (x0, y0, x1, y0 + cut - 1), (x0, y0 + cut + gap, x1, y1)
    return carve(a, rng, depth + 1) + carve(b, rng, depth + 1)


def inset(rect, rng):
    x0, y0, x1, y1 = rect
    return (x0 + rng.choice([0, 0, 1]), y0 + rng.choice([0, 0, 1]),
            x1 - rng.choice([0, 0, 1]), y1 - rng.choice([0, 0, 1]))


# ---------------------------------------------------------------------------- pick a building kind
def pick_kind(w, h, rng):
    a, b = min(w, h), max(w, h)
    opts = []
    if a >= 7:
        opts += [("house", 3), ("shop", 3)]
    if a >= 9:
        opts += [("office_small", 2), ("shop", 2)]
    if a >= 11 and b >= 13:
        opts += [("apartment", 5), ("office", 3)]
    if a >= 12 and b >= 16:
        opts += [("warehouse", 2), ("church", 1)]
    if a >= 14 and b >= 20:
        opts += [("school", 2), ("hospital", 2), ("warehouse", 2)]
    if not opts:
        return "house"
    total = sum(wt for _, wt in opts)
    r = rng.random() * total
    for k, wt in opts:
        r -= wt
        if r <= 0:
            return k
    return opts[-1][0]


# ---------------------------------------------------------------------------- the main building routine
class Ctx:
    def __init__(self, canvas, rng, base_ents):
        self.c = canvas
        self.rng = rng
        self.base = base_ents
        self.interiors = set()

    def used(self):
        return len(self.c.ents) - self.base


def make_plan(kind, L, D, rng):
    """Returns the plan and the outer wall material set name."""
    mat = rng.choice(["brick", "brick", "concrete", "concrete", "ruins"])
    if kind == "house":
        plan = Plan(L, D, "house")
        gen_bsp(plan, rng, "house")
        finish_ring(plan, rng, 2 + (L * D > 90), 0.35)
        if rng.random() < 0.35:
            mat = "wood"
    elif kind == "office_small":
        plan = Plan(L, D, "office")
        gen_bsp(plan, rng, "office")
        finish_ring(plan, rng, 3, 0.4)
    elif kind == "shop":
        plan = Plan(L, D, "shop")
        gen_shop(plan, rng)
        finish_ring(plan, rng, 3 if L >= 12 else 2, 0.1, front_doors=True, front_window_p=0.7)
    elif kind == "apartment":
        plan = Plan(L, D, "apartment")
        gen_corridor(plan, rng, 2, "apartment")
        finish_ring(plan, rng, 2, 0.4)
    elif kind == "office":
        plan = Plan(L, D, "office")
        gen_corridor(plan, rng, rng.choice([2, 3]), "office")
        finish_ring(plan, rng, 2, 0.45)
    elif kind == "school":
        plan = Plan(L, D, "classroom")
        gen_corridor(plan, rng, 3, "classroom", 6, 8)
        finish_ring(plan, rng, 2, 0.5)
        mat = rng.choice(["brick", "brick", "concrete"])
    elif kind == "hospital":
        plan = Plan(L, D, "ward")
        gen_corridor(plan, rng, 3, "ward", 5, 7)
        finish_ring(plan, rng, 3, 0.35)
        mat = rng.choice(["concrete", "concrete", "brick"])
    elif kind == "warehouse":
        plan = Plan(L, D, "hall")
        gen_warehouse(plan, rng)
        finish_ring(plan, rng, 2, 0.12)
        mat = rng.choice(["rust", "rust", "concrete"])
    else:
        plan = Plan(L, D, "nave")
        gen_church(plan, rng)
        finish_ring(plan, rng, 1, 0.55)
        mat = rng.choice(["brick", "concrete"])
    return plan, mat


def build_one(ctx, rect, rng):
    canvas = ctx.c
    x0, y0, x1, y1 = rect
    w, h = x1 - x0 + 1, y1 - y0 + 1
    if w < 7 or h < 7:
        return None
    for yy in range(y0, y1 + 1):
        for xx in range(x0, x1 + 1):
            if (xx, yy) in canvas.reserved or (xx, yy) in canvas.solid:
                return None
    kind = pick_kind(w, h, rng)
    swap = h > w
    L, D = (h, w) if swap else (w, h)
    plan, mat = make_plan(kind, L, D, rng)
    flip_u = rng.random() < 0.5
    flip_v = rng.random() < 0.5

    def world(u, v):
        if flip_u:
            u = L - 1 - u
        if flip_v:
            v = D - 1 - v
        return (x0 + v, y0 + u) if swap else (x0 + u, y0 + v)

    cells = {}      # (x, y) -> [kind, room id]
    for (u, v), k in plan.k.items():
        cells[world(u, v)] = [k, plan.rid.get((u, v), 0)]
    labels = plan.labels
    fixed = {world(u, v): p for (u, v), p in plan.fixed.items()}
    wide = {world(u, v) for (u, v) in plan.wide}

    # ---- how wrecked is this one
    r = rng.random()
    if r < 0.10:
        tier = "foundation"
    elif r < 0.50:
        tier = "heavy"
    elif r < 0.85:
        tier = "partial"
    else:
        tier = "light"
    area = w * h
    blasts = []
    if tier in ("heavy", "foundation"):
        n = 2 + area // 150 + rng.randint(0, 2)
        rad = (3.5, 7.5)
        chip = 0.30
        edge_p = 0.4
    elif tier == "partial":
        n = 1 + area // 260 + rng.randint(0, 1)
        rad = (2.8, 5.5)
        chip = 0.18
        edge_p = 0.55
    else:
        n = rng.choice([1, 1, 2])
        rad = (2.2, 3.5)
        chip = 0.10
        edge_p = 0.6
    for _ in range(n):
        cx = rng.randint(x0, x1)
        cy = rng.randint(y0, y1)
        if rng.random() < edge_p:
            # shells land on the outside so the outer walls actually get breached
            if rng.random() < 0.5:
                cx = rng.choice([x0, x1])
            else:
                cy = rng.choice([y0, y1])
        blasts.append((cx, cy, rng.uniform(*rad)))
    collapse = None
    if tier == "foundation":
        collapse = (x0, y0, x1, y1)
    elif tier == "heavy" and rng.random() < 0.85:
        cw = int(w * rng.uniform(0.45, 0.85))
        ch = int(h * rng.uniform(0.45, 0.85))
        cx0 = x0 if rng.random() < 0.5 else x1 - cw + 1
        cy0 = y0 if rng.random() < 0.5 else y1 - ch + 1
        collapse = (cx0, cy0, cx0 + cw - 1, cy0 + ch - 1)
    elif tier == "partial" and rng.random() < 0.55:
        # one corner caved in
        cw = max(2, int(w * rng.uniform(0.25, 0.45)))
        ch = max(2, int(h * rng.uniform(0.25, 0.45)))
        cx0 = x0 if rng.random() < 0.5 else x1 - cw + 1
        cy0 = y0 if rng.random() < 0.5 else y1 - ch + 1
        collapse = (cx0, cy0, cx0 + cw - 1, cy0 + ch - 1)
    stump_p = 0.4 if tier == "foundation" else 0.3

    # whole stretches of outer wall that fell down
    run_cells = set()
    n_runs = {"foundation": 0, "heavy": rng.randint(1, 3), "partial": rng.randint(0, 2), "light": 0}[tier]
    if tier == "light" and rng.random() < 0.3:
        n_runs = 1
    for _ in range(n_runs):
        ln = rng.randint(2, 5)
        side = rng.randint(0, 3)
        if side < 2:
            yy = y0 if side == 0 else y1
            sx = rng.randint(x0, max(x0, x1 - ln + 1))
            run_cells.update((sx + i, yy) for i in range(ln))
        else:
            xx = x0 if side == 2 else x1
            sy = rng.randint(y0, max(y0, y1 - ln + 1))
            run_cells.update((xx, sy + i) for i in range(ln))

    def burn(x, y):
        a = rng.choice(BURN_ALPHAS)
        canvas.decal(rng.choice(BURN_DECALS), x + rng.uniform(-0.3, 0.3), y + rng.uniform(-0.3, 0.3),
                     "#000000%02X" % a, rng.randrange(16) * math.pi / 8)

    burn_scale = {"foundation": 1.0, "heavy": 1.0, "partial": 0.5, "light": 0.2}[tier]

    def blast_f(x, y):
        best = 9.0
        for (bx, by, br) in blasts:
            d = math.hypot(x - bx, y - by) / (br * rng.uniform(0.75, 1.25))
            if d < best:
                best = d
        return best

    def in_collapse(x, y):
        if collapse is None:
            return False
        j = rng.choice([0, 0, 1])
        return collapse[0] - j <= x <= collapse[2] + j and collapse[1] - j <= y <= collapse[3] + j

    full_list, half_proto = WALL_SETS[mat]
    prime = full_list[0]

    def normal_wall():
        if len(full_list) > 1 and rng.random() < 0.15:
            return rng.choice(full_list)
        return prime

    def wrecked_piece(near):
        """What is left of a wall that got hit. near is 1 for the middle of a blast."""
        t = rng.random()
        if near:
            if t < 0.5:
                return None
            if t < 0.62:
                return REBAR
            if t < 0.8:
                return half_proto
            return RUINS_WALL
        if t < 0.2:
            return None
        if t < 0.45:
            return half_proto
        if t < 0.8:
            return RUINS_WALL
        return normal_wall()

    # ---- decide every wall cell
    wall_out = {}     # (x, y) -> proto or None for a bare gap, plus kind tags in door_out
    door_out = {}
    broken_out = {}   # (x, y) -> broken window, walkable
    for (x, y), (k, rid) in cells.items():
        if k == "F":
            continue
        f = 0.3 if (x, y) in run_cells else blast_f(x, y)
        col = in_collapse(x, y)
        if col:
            if rng.random() < stump_p:
                t = rng.random()
                wall_out[(x, y)] = half_proto if t < 0.6 else (REBAR if t < 0.8 else RUINS_WALL)
            else:
                wall_out[(x, y)] = None
            continue
        if k == "X":
            if (x, y) in wide or f < 0.9 or rng.random() < 0.75:
                wall_out[(x, y)] = None
            else:
                door_out[(x, y)] = rng.choice(DOORS_METAL if mat == "rust" else DOORS_OUT)
            continue
        if k == "D":
            if f < 0.7 or rng.random() < 0.7:
                wall_out[(x, y)] = None
            else:
                door_out[(x, y)] = rng.choice(DOORS_IN)
            continue
        if k == "P":
            wall_out[(x, y)] = None if f < 0.5 else half_proto
            continue
        if k == "N":
            if f < 1.0 or rng.random() < chip * 2.2:
                if rng.random() < 0.4:
                    wall_out[(x, y)] = None
                else:
                    broken_out[(x, y)] = BROKEN_WINDOW
            elif rng.random() < 0.4:
                broken_out[(x, y)] = BROKEN_WINDOW
            else:
                wall_out[(x, y)] = rng.choice(WINDOWS)
            continue
        # plain wall
        if f < 0.55:
            wall_out[(x, y)] = wrecked_piece(1)
        elif f < 1.0:
            wall_out[(x, y)] = wrecked_piece(0)
        elif rng.random() < chip:
            wall_out[(x, y)] = wrecked_piece(rng.random() < 0.4)
        else:
            wall_out[(x, y)] = normal_wall()

    # ---- place floors
    room_floor = {}
    for rid, lab in labels.items():
        fresh, worn = FLOORS.get(lab, FLOORS["hall"])
        room_floor[rid] = (rng.choice(fresh), worn)
    door_adjacent = set()
    for (x, y), (k, rid) in cells.items():
        if k in ("D", "X", "N"):
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    door_adjacent.add((x + dx, y + dy))

    floor_cells = []
    gap_cells = []
    for (x, y), (k, rid) in cells.items():
        if k == "F":
            fresh, worn = room_floor[rid]
            f = blast_f(x, y)
            col = in_collapse(x, y)
            if col:
                tile = rng.choice(BURNED_FLOORS)
            elif f < 0.8:
                tile = rng.choice(BURNED_FLOORS) if rng.random() < 0.75 else worn
            elif rng.random() < 0.1:
                tile = worn
            else:
                tile = fresh
            canvas.set_tile(x, y, tile)
            # scorch marks clump around the blasts and fade out with distance
            p_burn = 0.008 * burn_scale
            if col:
                p_burn = 0.10 * burn_scale
            elif f < 1.5:
                p_burn = 0.35 * burn_scale * (1.0 - f / 1.5) + p_burn
            if rng.random() < p_burn:
                burn(x, y)
                if col and rng.random() < 0.2:
                    burn(x, y)
            floor_cells.append((x, y, rid, f < 0.7 or col))
        else:
            canvas.set_tile(x, y, WALL_BASE_FLOOR)

    # ---- place walls
    for (x, y), proto in wall_out.items():
        if not canvas.is_free(x, y):
            continue
        if proto is None:
            gap_cells.append((x, y))
            continue
        canvas.add(proto, x, y, solid=True)
    for (x, y), proto in door_out.items():
        if canvas.is_free(x, y):
            canvas.add(proto, x, y, solid=True)

    # ---- broken windows, walkable, with glass spilled on the floor beside them
    glass_hits = set(broken_out) | {c for c in gap_cells if cells[c][0] == "N"}
    for (x, y), proto in broken_out.items():
        if canvas.is_free(x, y):
            canvas.add(proto, x, y)
    for (x, y) in glass_hits:
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            n = (x + dx, y + dy)
            if cells.get(n, ["", 0])[0] == "F" and canvas.is_free(*n) and rng.random() < 0.55 \
                    and ctx.used() < ENT_SOFT_CAP:
                canvas.add(rng.choice(GLASS), n[0], n[1])

    # ---- rubble where walls fell and where the floor got hit
    for (x, y) in gap_cells:
        k = cells[(x, y)][0]
        if k in ("D", "X") and (x, y) in wide:
            continue
        if ctx.used() < ENT_SOFT_CAP and rng.random() < 0.2 and canvas.is_free(x, y):
            canvas.add(RUBBLE, x, y)
    for (x, y, rid, hit) in floor_cells:
        if hit and ctx.used() < ENT_SOFT_CAP and rng.random() < (0.16 if collapse and in_collapse(x, y) else 0.09):
            if canvas.is_free(x, y):
                canvas.add(RUBBLE, x, y)

    # ---- piles of fallen ceiling and wall inside
    if tier != "light" and floor_cells:
        piles = (1 + area // 90) if tier in ("heavy", "foundation") else (1 + area // 180)
        for _ in range(piles):
            px, py = rng.choice(floor_cells)[:2]
            pr = rng.choice([1, 1, 2])
            for (x, y, rid, hit) in floor_cells:
                if abs(x - px) <= pr and abs(y - py) <= pr and rng.random() < 0.6 \
                        and ctx.used() < ENT_SOFT_CAP and canvas.is_free(x, y):
                    canvas.add(RUBBLE, x, y)

    # ---- spill some rubble out onto the street side of heavy buildings
    if tier in ("heavy", "foundation") and ctx.used() < ENT_SOFT_CAP:
        for (x, y), proto in wall_out.items():
            if proto is None and cells[(x, y)][0] in ("W", "N") and rng.random() < 0.5:
                for _ in range(2):
                    sx, sy = x + rng.randint(-2, 2), y + rng.randint(-2, 2)
                    if (sx, sy) not in cells and canvas.is_free(sx, sy) and rng.random() < 0.5:
                        canvas.add(RUBBLE, sx, sy)

    # ---- furniture, kept light, only along walls and never next to a doorway
    def hit_by_war(x, y):
        return in_collapse(x, y) or blast_f(x, y) < 0.6

    def wall_touch(x, y):
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            c = cells.get((x + dx, y + dy))
            if c and c[0] in ("W", "N", "P"):
                return True
        return False

    by_room = {}
    for (x, y, rid, hit) in floor_cells:
        by_room.setdefault(rid, []).append((x, y))
    taken = set()
    for (x, y), proto in fixed.items():
        if cells.get((x, y), ["", 0])[0] == "F" and not hit_by_war(x, y) and rng.random() < 0.85 \
                and ctx.used() < ENT_SOFT_CAP and canvas.is_free(x, y):
            canvas.add(proto, x, y)
            taken.add((x, y))
    for rid, pos in by_room.items():
        lab = labels[rid]
        pal = FURNITURE.get(lab)
        if not pal:
            if lab == "hall" and rng.random() < 0.8:
                for _ in range(max(1, len(pos) // 40)):
                    x, y = rng.choice(pos)
                    if canvas.is_free(x, y) and (x, y) not in door_adjacent and ctx.used() < ENT_SOFT_CAP:
                        canvas.add(rng.choice([PALLET, CARDBOARD]), x, y)
            continue
        if tier == "foundation":
            continue
        spots = [(x, y) for (x, y) in pos if wall_touch(x, y) and (x, y) not in door_adjacent
                 and (x, y) not in taken and not hit_by_war(x, y)]
        rng.shuffle(spots)
        count = int(round(len(pos) * FURN_DENSITY[lab] * (1.4 if tier == "light" else 1.0)))
        if rng.random() < 0.5:
            count += 1
        total_w = sum(p[2] for p in pal)
        if lab == "classroom":
            # desks in rows with a chair behind each, only on the open floor
            for (x, y) in pos:
                if (x % 2 == 0 and y % 2 == 0 and (x, y) not in door_adjacent and not wall_touch(x, y)
                        and not hit_by_war(x, y) and rng.random() < 0.55
                        and ctx.used() < ENT_SOFT_CAP and canvas.is_free(x, y)):
                    canvas.add("N14TableDeskSchoolDamaged", x, y, solid=True)
                    if canvas.is_free(x, y - 1) and (x, y - 1) in cells and cells[(x, y - 1)][0] == "F" \
                            and not wall_touch(x, y - 1) and rng.random() < 0.7:
                        canvas.add("N14ChairSchool", x, y - 1)
            count = max(0, count - 1)
        for (x, y) in spots[:count]:
            if ctx.used() >= ENT_SOFT_CAP or not canvas.is_free(x, y):
                break
            t = rng.random() * total_w
            for proto, solid, wt in pal:
                t -= wt
                if t <= 0:
                    break
            if any(abs(x - tx) + abs(y - ty) < 2 for (tx, ty) in taken):
                continue
            canvas.add(proto, x, y, solid=solid)
            taken.add((x, y))
        if lab in ("house", "apartment", "office", "classroom") and rng.random() < 0.2 and pos:
            x, y = rng.choice(pos)
            if canvas.is_free(x, y) and ctx.used() < ENT_SOFT_CAP and (x, y) not in door_adjacent:
                canvas.add(rng.choice(BOOKS), x, y)

    for (x, y, rid, hit) in floor_cells:
        ctx.interiors.add((x, y))
    for (x, y) in gap_cells:
        if cells[(x, y)][0] in ("D", "X", "P"):
            ctx.interiors.add((x, y))
    return (x0, y0, x1, y1, kind, tier)


def flatten_lot(canvas, rng, rect, ctx):
    """A lot with no building gets a flattened foundation or a crater so it never stays blank."""
    x0, y0, x1, y1 = rect
    w, h = x1 - x0 + 1, y1 - y0 + 1
    if w < 3 or h < 3:
        return
    free = lambda x, y: canvas.is_free(x, y) and (x, y) not in canvas.zones.get("roads", ())
    cx, cy = (x0 + x1) / 2.0, (y0 + y1) / 2.0
    if rng.random() < 0.4:
        R = max(2.0, min(w, h) * rng.uniform(0.28, 0.42))
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                if not free(x, y):
                    continue
                d = math.hypot(x - cx, y - cy) + rng.random() * 0.4 * R
                if d < R * 0.65:
                    canvas.set_tile(x, y, TILE_SCORCH)
                elif d < R * 1.1:
                    canvas.set_tile(x, y, TILE_RUBBLE)
                    if rng.random() < 0.2:
                        canvas.add(RUBBLE, x, y)
                if d < R * 0.8 and rng.random() < 0.35:
                    canvas.decal(rng.choice(CRATER_DECALS), x, y, "#4A3A25%02X" % rng.choice([0x70, 0x80, 0x90]))
                if d < R * 1.5 and rng.random() < 0.15:
                    canvas.decal(rng.choice(BURN_DECALS), x + rng.uniform(-0.3, 0.3), y + rng.uniform(-0.3, 0.3),
                                 "#000000%02X" % rng.choice(BURN_ALPHAS), rng.randrange(16) * math.pi / 8)
        return
    # foundation, a ragged patch of old floor with rubble and a few wall stumps on the old outline
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            if not free(x, y):
                continue
            edge = x in (x0, x1) or y in (y0, y1)
            if rng.random() < (0.5 if edge else 0.8):
                canvas.set_tile(x, y, rng.choice([WALL_BASE_FLOOR, "FloorMS13ConcreteIndustrialAlt",
                                                  "FloorMS13TileCeramicBroken", TILE_RUBBLE]))
                if rng.random() < 0.15 and ctx.used() < ENT_SOFT_CAP:
                    canvas.add(RUBBLE, x, y)
                elif edge and rng.random() < 0.12 and ctx.used() < ENT_SOFT_CAP:
                    canvas.add(rng.choice(["N14WallConcreteHalf", RUINS_WALL, REBAR]), x, y, solid=True)
                elif rng.random() < 0.18:
                    canvas.decal(rng.choice(BURN_DECALS), x + rng.uniform(-0.3, 0.3), y + rng.uniform(-0.3, 0.3),
                                 "#000000%02X" % rng.choice(BURN_ALPHAS), rng.randrange(16) * math.pi / 8)


DOOR_PROTOS = set(DOORS_IN + DOORS_OUT + DOORS_METAL)


def open_up_pockets(canvas, ctx, rect):
    """Flood in from outside the building. Any floor the flood misses is a sealed pocket, so knock out
    the wall bit or furniture touching it until it joins up. The war only chewed walls so this is rare."""
    x0, y0, x1, y1 = rect
    for _ in range(6):
        seen = set()
        todo = []
        for x in range(x0 - 1, x1 + 2):
            todo += [(x, y0 - 1), (x, y1 + 1)]
        for y in range(y0, y1 + 1):
            todo += [(x0 - 1, y), (x1 + 1, y)]
        seen.update(todo)
        while todo:
            x, y = todo.pop()
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                n = (x + dx, y + dy)
                if n in seen or not (x0 <= n[0] <= x1 and y0 <= n[1] <= y1):
                    continue
                if n in canvas.solid and canvas.solid[n] not in DOOR_PROTOS:
                    continue
                seen.add(n)
                todo.append(n)
        lost = [(x, y) for x in range(x0, x1 + 1) for y in range(y0, y1 + 1)
                if (x, y) in ctx.interiors and (x, y) not in seen]
        if not lost:
            return
        for (x, y) in lost:
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                n = (x + dx, y + dy)
                if n in canvas.solid and canvas.solid[n] not in DOOR_PROTOS:
                    # only open it if the far side is a tile the flood already reached
                    far = (n[0] + dx, n[1] + dy)
                    if far in seen:
                        canvas.remove_at(n[0], n[1])
                        break
            else:
                for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    n = (x + dx, y + dy)
                    if n in canvas.solid and canvas.solid[n] not in DOOR_PROTOS:
                        canvas.remove_at(n[0], n[1])
                        break


def build(canvas, rng, args):
    for name, (count, weights) in TILES.items():
        canvas.register_tile(name, count, weights)
        canvas.preview_colors[name] = PREVIEW[name]
    canvas.register_tile(TILE_RUBBLE, 4)
    canvas.register_tile(TILE_SCORCH, 15)
    canvas.preview_colors.setdefault(TILE_RUBBLE, (110, 96, 84))
    canvas.preview_colors.setdefault(TILE_SCORCH, (58, 52, 50))

    ctx = Ctx(canvas, rng, len(canvas.ents))
    lots = list(canvas.zones.get("lots", []))
    rng.shuffle(lots)
    rects = []
    info = []
    for lot in lots:
        if ctx.used() >= ENT_HARD_CAP:
            break
        for part in carve(tuple(lot), rng):
            if ctx.used() >= ENT_HARD_CAP:
                break
            if rng.random() < 0.06:
                flatten_lot(canvas, rng, part, ctx)   # an empty plot becomes a flattened foundation or a crater
                continue
            rect = inset(part, rng)
            res = build_one(ctx, rect, rng)
            if res:
                rects.append(res[:4])
                info.append(res)
            else:
                flatten_lot(canvas, rng, part, ctx)

    for rect in rects:
        open_up_pockets(canvas, ctx, rect)

    # keep only interior tiles that are still free so loot never lands inside a wall or table
    canvas.zones["interiors"] = {p for p in ctx.interiors if canvas.is_free(*p)}
    canvas.zones["buildings"] = rects
    canvas.zones["building_info"] = info
    tiers = {}
    for res in info:
        tiers[res[5]] = tiers.get(res[5], 0) + 1
    burns = sum(len(v) for k, v in canvas.decals.items() if k[0] in BURN_DECALS)
    print("  buildings %d, interior tiles %d, entities added %d, tiers %s, burn decals %d" % (
        len(rects), len(canvas.zones["interiors"]), ctx.used(), tiers, burns), flush=True)
