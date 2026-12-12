# #Cythisiax Added - War zone map maker, train station part
#
# What this does in plain words
# Builds the bombed out train station the Wendover train docks at when the round ends.
# It wipes whatever the city painted in the middle (about 64 by 24 tiles), lays a short rail bed
# that only runs about 40 tiles out west of the station and ends in a buffer, puts concrete
# platforms either side of the track, and builds a half ruined station house with windows on the
# north side. The edge of the station is feathered with rubble, broken ground and sandbags so it
# does not look like a hard rectangle. Low cover sits a few tiles off each train door and every
# side keeps a clear way out. Then it reserves the area so the buildings and war props parts
# never touch it.
#
# Train facts this part must keep true
#   The marker N14TrainRoundEndStation sits at tile 0, 0 (pos 0.5,0.5).
#   The train car covers x -10..9 and y -2..1, nothing solid may ever stand there.
#   Car doors land at x -5 and 4, so rows 2 and -3 in front of them stay clear.

import math

MARKER = "N14TrainRoundEndStation"
RAILS = "N14Rails"
WALL = "N14WallMetalRustSlantedSlanted"
BENCH_L = "BenchSteelLeft"
BENCH_R = "BenchSteelRight"
FIRE = "N14BurningBarrelLit"
LAMP = "LightPostSmall"            # always powered, needs no wires
SANDBAG = "N14BarricadeSandbagSingle"
RUBBLE = "N14DecorFloorBrickrubble"
WARP = "WarpPoint"
WINDOW = "N14WindowSlanted"
WINDOW_BROKEN = "N14WindowSlantedBroken"
WALL_STUMP = "N14WallRuins"
GLASS = ["N14DecorFloorGlass%d" % i for i in range(1, 7)]
CRATE = "N14CrateWooden"
LOCKER = "LockerSteel"
CONCRETE_BARRIER = "N14BarricadeConcreteBarrier"
TANKTRAP = "N14BarricadeTanktrap"

CONCRETE = "N14FloorConcrete"
DIRT = "FloorDirtNew"
RUBBLE_TILE = "FloorRubble"

PI = 3.141592653589793

# the train car footprint, kept free of anything solid
CAR = (-10, -2, 9, 1)


def in_car(x, y):
    return CAR[0] <= x <= CAR[2] and CAR[1] <= y <= CAR[3]


def build(canvas, rng, args):
    canvas.register_tile(CONCRETE, 6, [0, 1, 2, 3, 4, 5])
    canvas.register_tile(DIRT, 1)
    canvas.register_tile(RUBBLE_TILE, 4)
    canvas.preview_colors[CONCRETE] = (150, 150, 145)
    canvas.preview_colors[DIRT] = (96, 72, 50)
    canvas.preview_colors[RUBBLE_TILE] = (120, 105, 90)

    # area this part owns, about 64 by 24
    ax0, ax1, ay0, ay1 = -32, 31, -8, 15
    # the track only runs about 40 tiles out past the apron, the train jumps in so it needs no more
    tx0 = max(canvas.X0 + 6, ax0 - 40)

    # wipe the city out of the station box and the track strip, then reserve both
    canvas.clear_rect(ax0, ay0, ax1, ay1)
    canvas.clear_rect(tx0, -2, ax0 - 1, 1)
    canvas.reserve_rect(ax0, ay0, ax1, ay1)
    canvas.reserve_rect(tx0, -2, ax0 - 1, 1)

    # ground in the station box. The outer few tiles get more rubble and sometimes keep what the city had
    # so the edge fades out instead of sitting like a clean rectangle
    for y in range(ay0, ay1 + 1):
        for x in range(ax0, ax1 + 1):
            e = min(x - ax0, ax1 - x, y - ay0, ay1 - y)
            if e < 4 and rng.random() < (4 - e) * 0.14 and canvas.tile(x, y) not in (None, "Space"):
                continue
            rub = 0.16 + max(0, 5 - e) * 0.09
            canvas.set_tile(x, y, RUBBLE_TILE if rng.random() < rub else DIRT)

    # broken ground bleeding out past the apron, tiles only so nothing blocks the city parts
    for y in range(ay0 - 5, ay1 + 6):
        for x in range(ax0 - 5, ax1 + 6):
            if ax0 <= x <= ax1 and ay0 <= y <= ay1:
                continue
            e = max(ax0 - x, x - ax1, ay0 - y, y - ay1)
            if e <= 5 and rng.random() < (6 - e) * 0.07 and canvas.tile(x, y) not in (None, "Space"):
                canvas.set_tile(x, y, RUBBLE_TILE)

    # rail bed rows -1 and 0 out to the west buffer, gravel shoulders on rows 1 and -2 away from the platforms
    for x in range(tx0, 34):
        for y in (0, -1):
            canvas.set_tile(x, y, DIRT)
        for y in (1, -2):
            if x < ax0 or x > 30:
                canvas.set_tile(x, y, RUBBLE_TILE if rng.random() < 0.5 else DIRT)

    # rails every 2 tiles on the upper track row, same spacing the Wendover rails use
    for x in range(tx0 + 3, 32, 2):
        canvas.add(RAILS, x, 0)

    # platforms, north rows 1 to 3 and south rows -2 and -3
    for x in range(-30, 31):
        for y in (1, 2, 3, -2, -3):
            canvas.set_tile(x, y, CONCRETE)

    # end of the line at the east, a heap of rubble with a few sandbags piled up behind it
    for y in (0, -1):
        canvas.add(RUBBLE, 33, y)
        canvas.set_tile(33, y, RUBBLE_TILE)
        canvas.add(SANDBAG, 34, y, solid=True)
    canvas.add(RUBBLE, 32, 0)
    canvas.add(RUBBLE, 35, 0)

    # buffer stop at the far west end of the track, concrete blocks and a rubble pile
    for y in (0, -1):
        canvas.add(CONCRETE_BARRIER, tx0, y, solid=True)
        canvas.add(RUBBLE, tx0 + 1, y)
    canvas.add(SANDBAG, tx0, 1, solid=True)
    canvas.add(SANDBAG, tx0, -2, solid=True)
    canvas.add(RUBBLE, tx0 + 2, 0)

    # the marker the train car lines up on
    canvas.add(MARKER, 0, 0)

    def lane_blocked(x, y):
        # the car, the rows its doors open onto, and the lanes straight out of the station
        if in_car(x, y):
            return True
        if y in (2, -3) and -10 <= x <= 9:
            return True
        return False

    def clear_spot(x, y):
        # never drop anything on the car, or on the tiles in front of the car doors
        if lane_blocked(x, y):
            return False
        return canvas.in_bounds(x, y) and (x, y) not in canvas.solid

    def put_solid(proto, x, y, rot=0.0):
        if clear_spot(x, y):
            canvas.add(proto, x, y, rot=rot, solid=True)
            return True
        return False

    # station house on the north side
    hx0, hx1, hy0, hy1 = -14, 14, 4, 12
    doors = {(-7, hy0), (-6, hy0), (6, hy0), (7, hy0), (-1, hy1), (0, hy1), (-1, hy1 - 0), (hx0, 8), (hx1, 8)}
    for x in range(hx0, hx1 + 1):
        for y in range(hy0, hy1 + 1):
            canvas.set_tile(x, y, CONCRETE)

    # a collapsed stretch or two along the top edge, gives the roof line a chewed up feel
    collapsed = set()
    for _ in range(3):
        cx = rng.randint(hx0 + 2, hx1 - 4)
        for x in range(cx, cx + rng.randint(2, 4)):
            collapsed.add((x, hy1))
    for x in range(hx0, hx1 + 1):
        for y in range(hy0, hy1 + 1):
            edge = x in (hx0, hx1) or y in (hy0, hy1)
            corner = x in (hx0, hx1) and y in (hy0, hy1)
            if not edge or (x, y) in doors:
                continue
            if (x, y) in collapsed and not corner:
                # fallen section, a stump and rubble left behind
                if rng.random() < 0.35:
                    canvas.add(WALL_STUMP, x, y, solid=True)
                else:
                    canvas.add(RUBBLE, x, y)
                continue
            # bombed out gaps in the walls, never at the corners
            if not corner and rng.random() < 0.14:
                canvas.add(RUBBLE, x, y)
                continue
            # windows, a bit under half of them smashed
            window_spot = (not corner) and (
                (y in (hy0, hy1) and x % 3 == 0) or (x in (hx0, hx1) and y % 3 == 1))
            if window_spot:
                broken = rng.random() < 0.5
                canvas.add(WINDOW_BROKEN if broken else WINDOW, x, y, solid=True)
                if broken:
                    gx, gy = x, y
                    if y in (hy0, hy1):
                        gy = y + (1 if y == hy0 else -1)
                    else:
                        gx = x + (1 if x == hx0 else -1)
                    canvas.add(rng.choice(GLASS), gx, gy)
                continue
            canvas.add(WALL, x, y, solid=True)

    # a broken divider wall inside with two wide gaps
    for x in range(hx0 + 1, hx1):
        if abs(x) <= 2 or (abs(x) >= 8 and abs(x) <= 9):
            continue
        r = rng.random()
        if r < 0.25:
            canvas.add(RUBBLE, x, 8)
        elif r < 0.33:
            canvas.add(WALL_STUMP, x, 8, solid=True)
        else:
            canvas.add(WALL, x, 8, solid=True)

    # inside the house, benches along the front, a warm fire and some lamps
    for bx in (-11, 11):
        canvas.add(BENCH_L, bx, 6, solid=True)
        canvas.add(BENCH_R, bx - 1, 6, solid=True)
    for bx in (-4, 4):
        canvas.add(BENCH_L, bx, 6, solid=True)
        canvas.add(BENCH_R, bx - 1, 6, solid=True)
    canvas.add(FIRE, -12, 11, solid=True)
    canvas.add(FIRE, 12, 11, solid=True)
    canvas.add(LAMP, -9, 11, solid=True)
    canvas.add(LAMP, 9, 11, solid=True)

    # lockers along the back wall and crates in the corners, kept off the doorway at the back
    for lx in (-6, -5, -4, 4, 5, 6):
        put_solid(LOCKER, lx, hy1 - 1)
    for (cx, cy) in ((-13, 5), (13, 5), (-13, 9), (13, 9), (-8, 10), (8, 10), (-13, 10), (13, 10)):
        put_solid(CRATE, cx, cy)

    # the admin and ghost warp sits tucked in the east side of the house, behind walls and out of the line of fire
    canvas.add(WARP, 12, 7, extra=["- type: WarpPoint", "  location: '[EORG] War Zone Station'"])

    for _ in range(18):
        x, y = rng.randint(hx0 + 1, hx1 - 1), rng.randint(hy0 + 1, hy1 - 1)
        if (x, y) not in canvas.solid and (x, y) != (12, 7) and not (abs(x) <= 1 and y <= 5):
            canvas.add(rng.choice([RUBBLE, RUBBLE, rng.choice(GLASS)]), x, y)

    # platform benches facing the track and fire barrels at the platform ends for light
    for bx in (-26, -20, 19, 25):
        canvas.add(BENCH_L, bx, 3, solid=True)
        canvas.add(BENCH_R, bx - 1, 3, solid=True)
        canvas.add(BENCH_L, bx - 1, -3, rot=PI, solid=True)
        canvas.add(BENCH_R, bx, -3, rot=PI, solid=True)
    for fx in (-29, 29):
        canvas.add(FIRE, fx, 3, solid=True)
        canvas.add(FIRE, fx, -3, solid=True)
    for lx in (-16, 16):
        canvas.add(LAMP, lx, 3, solid=True)
        canvas.add(LAMP, lx, -3, solid=True)

    # low cover a few tiles off each train door (doors at x -5 and 4). The lanes straight out of the doors
    # stay open and the cover sits either side of them so people can duck behind it.
    # north side, on the platform so the house wall does not get in the way
    for cx in (-9, -8, -3, -2, 1, 2, 7, 8):
        put_solid(SANDBAG, cx, 3)
    # south side, a few tiles out on the ground
    for cx in (-8, -7, -3, -2, 1, 2, 7, 8):
        put_solid(SANDBAG, cx, -6)
    # crates and barriers a bit further out as a second line
    for cx in (-5, 4):
        put_solid(CRATE, cx, -8)
    for cx in (-11, 10):
        put_solid(CONCRETE_BARRIER, cx, -7)
    for cx in (-12, -11, 11, 12):
        put_solid(SANDBAG, cx, -5)
    # sandbag clusters further along the ground south of the platform
    for cx in (-26, -18, 18, 26):
        for dx in range(rng.randint(2, 3)):
            put_solid(SANDBAG, cx + dx, -5)
    # sandbag clusters north beside the house
    for cx in (-26, -20, 20, 26):
        for dx in range(rng.randint(2, 3)):
            put_solid(SANDBAG, cx + dx, 6)
    # little sandbag nests at the west and east platform ends
    for (sx, sy) in ((-31, 3), (-31, -3), (31, 3), (31, -3)):
        canvas.add(SANDBAG, sx, sy, solid=True)

    # feathered edge, short runs of sandbags, barricades and rubble along the apron border with wide gaps between
    # them. The four lanes straight out (west and east along the track, north and south through the middle) stay open.
    def lane_out(x, y):
        return abs(x) <= 3 or -3 <= y <= 4

    def edge_piece(x, y, rot):
        if lane_out(x, y) or (x, y) in canvas.solid:
            return
        r = rng.random()
        if r < 0.5:
            canvas.add(SANDBAG, x, y, rot=rot, solid=True)
        elif r < 0.65:
            canvas.add(TANKTRAP, x, y, solid=True)
        elif r < 0.75:
            canvas.add(CRATE, x, y, solid=True)
        else:
            canvas.add(RUBBLE, x, y)

    for x in range(ax0 + 1, ax1, 1):
        for y, inset in ((ay0 + 1, 1), (ay1 - 1, 1)):
            if rng.random() < 0.10:
                edge_piece(x, y, 0.0)
    for y in range(ay0 + 1, ay1, 1):
        for x in (ax0 + 1, ax1 - 1):
            if rng.random() < 0.10:
                edge_piece(x, y, PI / 2)
    # a few rubble heaps just outside the apron as well, off the reserved area
    for _ in range(40):
        x = rng.randint(ax0 - 4, ax1 + 4)
        y = rng.randint(ay0 - 4, ay1 + 4)
        if ax0 <= x <= ax1 and ay0 <= y <= ay1:
            continue
        if canvas.is_free(x, y) and canvas.tile(x, y) not in (None, "Space") and not lane_out(x, y):
            canvas.add(RUBBLE, x, y)

    # loose rubble across the platforms and ground, kept off the car and the door fronts
    for _ in range(110):
        x, y = rng.randint(ax0, ax1), rng.randint(ay0, ay1)
        if y in (0, -1) or not clear_spot(x, y) or (hx0 <= x <= hx1 and hy0 <= y <= hy1):
            continue
        if y in (1, -2, 2, -3) and abs(x) < 12:
            continue
        canvas.add(RUBBLE, x, y)

    # starter loot so nobody spawns unarmed. tier 1 and 2 guns, meds and a bit of ammo and armour,
    # in the house and tucked beside the cover
    gun_cats = ["GunsBulletPistol", "GunsBulletRevolver", "GunsBulletSMG", "GunsBulletShotgun",
                "GunsBulletRifleSemi", "MeleeAll"]
    spots = []
    for x in range(hx0 + 1, hx1):
        for y in range(hy0 + 1, hy1):
            if (x, y) not in canvas.solid and (x, y) != (12, 7) and not (abs(x) <= 2 and y > 4):
                spots.append((x, y))
    for x in range(-24, 25):
        for y in (-4, -5, -7, 5, 4):
            if y in (4, 5) and hx0 <= x <= hx1:
                continue
            if clear_spot(x, y) and (x, y) not in canvas.solid and not (abs(x - 0) <= 12 and y in (-4,)):
                spots.append((x, y))
    rng.shuffle(spots)
    wanted = ([("M14Tier%dWeaponSpawner_Single_%s" % (1 if rng.random() < 0.65 else 2, rng.choice(gun_cats))) for _ in range(14)]
              + ["M14MedsTier1Spawner_Single_Common"] * 5 + ["M14MedsTier1Spawner_Single_CommonPlus"] * 3
              + ["N14AmmoBox9mm", "N14AmmoBox10mm", "N14AmmoBox12gauge", "N14AmmoBox45", "N14AmmoBox22lr", "N14AmmoBox357"]
              + ["N14ClothingOuterLeatherArmor", "N14ClothingOuterPoliceVest", "N14ClothingOuterLeatherArmor"])
    used_spots = []
    for proto in wanted:
        for (x, y) in spots:
            if all(abs(x - ux) + abs(y - uy) > 3 for ux, uy in used_spots):
                canvas.add(proto, x, y)
                used_spots.append((x, y))
                break
