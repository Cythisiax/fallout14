#!/usr/bin/env python3
# #Cythisiax Added - Glowing Sea map maker, builds a giant radioactive crater wasteland map file
#
# What this does in plain words
# It paints one huge planet grid tile by tile using home made Perlin noise, then sprinkles
# rocks, dead trees, bones, glowing fungus, toxic barrels and decals on top, and writes it all
# out as a normal SS14 map yml that the game can load like any other map.
#
# The look follows the Fallout 4 Glowing Sea. Grey brown ash flats and dunes, long winding rock
# ridges with dry gullies beside them, a few small sickly green puddles down in the low spots,
# one big dry glassed blast crater with a broken rubble rim, sparse clumps of dead trees and bones,
# and a dusty orange haze for the light.
#
# Needs Python 3.8 or newer and only uses the standard library, so anyone can run it.
#
# How to run it from the repo root
#   python Tools/_Misfits/MapGen/glowing_sea.py
#   python Tools/_Misfits/MapGen/glowing_sea.py --seed 1234 --preview glowing_sea.png
#
# The map lands in Resources/Maps/Misfits/GlowingSea.yml unless you pass --out.
# Same seed always gives the exact same map.
#
# The train idea
# A flat dry strip runs the whole width of the map from west to east, centred on --corridor-y.
# No rocks, water, trees or walls get put on it, so a rail line can be laid down it later.
# In the middle of the map sits the train station, the stop for the Wendover train.
# Two track rows with rails, concrete platforms either side laid out like the Wendover station,
# and a small rusty station house on the north platform. The 20 by 4 train car lines its upper
# inside row up on the corridor row and its tile 10 on --station-x.
# The station is stamped on after everything else is made, so moving it never reshuffles the
# rest of the map.

import argparse
import base64
import math
import os
import random
import struct
import sys
import time
import zlib

# ---------------------------------------------------------------------------
# Tiles we use. Every name here is a real tile prototype in the repo.
# First number is how many art variants the tile has.
# Second is the placementVariants weights from the tile prototype, or None for an even pick,
# so random variants come out the same way the game picks them when a mapper places a tile.
# ---------------------------------------------------------------------------
TILES = {
    "Space": (1, None),
    # #Cythisiax Changed - ground picked by its real measured colour so neighbours sit close and blend,
    # the old olive wasteland, yellow sand and orange grit clashed hard with the dark ash
    "ForgeFloorGroundDesert": (1, None),          # Corvax dark brown ash, the main ground
    "FloorDirt": (4, None),                       # darker brown dirt, gully floors and dune stripes
    "FloorCave": (7, None),                       # neutral grey grit, scorched flats and crater bowls
    "ForgeFloorCaveDesert": (1, None),            # Corvax grey brown, the wasteland flats
    "ForgeFloorWastelandDesert": (1, None),       # Corvax lighter grey brown, wasteland patches
    "FloorRubble": (4, None),                     # _Nuclear14 rubble, broken crater rims
    "FloorDirtNew": (1, None),                    # _Nuclear14 dark dirt, gully floors and the rail bed
    "FloorBasalt": (1, None),                     # black glassy rock, the blast crater floor
    "FloorBedrock": (4, None),                    # bare rock under cliffs and on ridge shoulders
    "FloorSwampland": (11, list(range(11))),      # _Nuclear14 toxic mud ring around the puddles
    "WaterShallow": (1, None),                    # _Nuclear14 shallow water, puddle edges
    "WaterMedium": (1, None),                     # _Nuclear14 deeper water, puddle middles
    "N14FloorConcrete": (6, [0, 1, 2, 3, 4, 5]),  # _Nuclear14 concrete, the old train pad spot
    # #Cythisiax Added - station floors, the same tiles the Wendover station uses
    "N14FloorConcreteRoad": (6, [0, 1, 2, 3, 4, 5]),   # concrete road under the track
    "FloorMS13Concrete": (1, None),                    # platforms and door aprons
    "FloorMS13ConcreteIndustrialAlt": (1, None),       # hall concourse
    "FloorMS13TileConcreteSmall": (3, [0, 1, 2]),      # crossing aisle
    "FloorMetalTunnel": (1, None),                     # under the hall walls
}
TILE_IDS = {name: i for i, name in enumerate(TILES)}

# Rock walls for cliffs and ridges. All real entity prototypes, none of them drop ore.
WALL_PLAIN = "N14WallRock"
WALL_BASALT = "N14WallRockBasalt"
WALL_DROUGHT = "N14WallRockDroughtSlanted"
WALL_ANDESITE = "N14WallRockAndesite"
WALL_BORDER = "N14WallRockDroughtSlantedIndestructible"  # same edge wall Wendover uses

DEAD_TREES = [
    ("N14FloraTreeDead1", 4), ("N14FloraTreeDead2", 4), ("N14FloraTreeBald", 2),
    ("ForgeDeadTree1", 3), ("ForgeDeadTree2", 3),
    ("FloraTreeStump", 3), ("N14FloraLog1", 1), ("N14FloraLog3", 1),
]
BOULDERS = [("FloraRockSolid01", 1), ("FloraRockSolid02", 1), ("FloraRockSolid03", 1)]
TOXIC_BARRELS = [
    ("NCDecorFloorBarrelToxic", 3), ("NCDecorFloorBarrelToxic1", 2), ("NCDecorFloorBarrelToxic2", 2),
    ("NCDecorFloorBarrelToxic3", 2), ("NCDecorFloorBarrelsToxicDuo", 1), ("NCDecorFloorBarrelWaste", 1),
]
# glowing green fungus, the only glowing plant in the repo. Players can pick it, so it stays rare
GLOW_FUNGUS = "N14WastelandFloraWildCaveFungusRad"
SKELETONS = [("N14DecorFloorSkeleton", 3), ("N14DecorFloorSkeletonOver", 1)]
BRICK_RUBBLE = "N14DecorFloorBrickrubble"
GLASS_SHARDS = ["DecorFloorGlass%d" % i for i in range(1, 7)]
# #Cythisiax Changed - radiation uses a few hundred strong wide sources instead of about 900 small ones,
# each server tick checks every source against every player so fewer is cheaper for the same feel.
# They are the stock invisible MarkerRadiation1 with the strength and falloff set per spot in the map file.
# A source gives strength minus falloff times distance in tiles, they add up, a human crits at 100 damage.
RAD_BASE = "MarkerRadiation1"
RAD_CORE = (8.0, 0.35)       # blast core, about 16 to 18 rads a second, crit in about 6 seconds
RAD_RING = (2.0, 0.1)        # outer blast ring, about 3 to 4 rads a second
RAD_DEEP = (3.4, 0.3)        # deep puddles, about 3 to 4 rads a second, crit in about 30 seconds
RAD_SHALLOW = (1.4, 0.18)    # shallow edges, about 2 rads a second
RAD_BLAST_STEP = 16          # blast sources sit on a 16 tile grid
RAD_WATER_GAP = 12           # puddle sources keep at least this far apart

# extra per entity map data, keyed by proto and position, like a turn or a custom radiation strength
EXTRA = {}

# The first version had a train pad at the west end. Its spot still feeds the terrain pass
# so the map keeps the exact look it was signed off with. build_station paints it back to rail bed.
LEGACY_PAD_X = -460

# Train station parts, all copied from what the Wendover station uses
ST_WALL = "N14WallMetalRustSlantedIndestructible"   # #Cythisiax Changed - same look, cannot be broken
ST_RAILS = "N14Rails"
ST_BENCH_L = "BenchSteelLeft"
ST_BENCH_R = "BenchSteelRight"
ST_FIRE = "N14BurningBarrelLit"
ST_TABLE = "N14TableWoodRound"
ST_CHAIR = "N14ChairWoodSettler"
ST_ROOF = "MarkerWeatherblocker"   # counts as a roof so rad storms stay outside
ST_WARP = "WarpPoint"

DROUGHT_DECALS = ["Drought%d" % i for i in range(1, 33)]
BURNT_DECALS = ["burnt1", "burnt2", "burnt3", "burnt4"]
DIRT_DECALS = ["DirtLight", "DirtMedium", "DirtHeavy"]
PEBBLE_DECALS = ["Rock01", "Rock02", "Rock03", "Rock04", "Rock05", "Rock06", "Rock07"]
DEAD_FLORA_DECALS = ["FloraDeadBroc", "FloraDeadXander", "FloraDeadMutfruit", "FloraDeadFerocactus",
                     "FloraDeadAgave", "FloraBranch1", "FloraBranchBroken", "FloraBranchBrushwood",
                     "FloraBranchBrushwoodAlt"]
CRATER_DECALS = ["ForgeCrater1", "ForgeCrater2", "ForgeCrater3"]
GRIME_DECALS = ["Remains", "Damaged"]


def pick(rng, weighted):
    total = sum(w for _, w in weighted)
    r = rng.random() * total
    for name, w in weighted:
        r -= w
        if r <= 0:
            return name
    return weighted[-1][0]


def pick_variant(rng, name):
    count, weights = TILES[name]
    if count <= 1:
        return 0
    if not weights:
        return rng.randrange(count)
    r = rng.random() * sum(weights)
    for i, w in enumerate(weights):
        r -= w
        if r < 0:
            return i
    return count - 1


# ---------------------------------------------------------------------------
# Home made Perlin noise. Smooth random hills that never repeat in a way you can see.
# ---------------------------------------------------------------------------
_GRAD = [(math.cos(a), math.sin(a)) for a in (i * math.pi / 4 + 0.3927 for i in range(8))]


class Perlin:
    def __init__(self, seed):
        r = random.Random(seed)
        p = list(range(256))
        r.shuffle(p)
        self.p = p + p
        self.ox = r.uniform(-5000, 5000)
        self.oy = r.uniform(-5000, 5000)

    def noise(self, x, y):
        p = self.p
        x += self.ox
        y += self.oy
        xf = math.floor(x)
        yf = math.floor(y)
        X = int(xf) & 255
        Y = int(yf) & 255
        x -= xf
        y -= yf
        u = x * x * x * (x * (x * 6 - 15) + 10)
        v = y * y * y * (y * (y * 6 - 15) + 10)
        a = p[X] + Y
        b = p[X + 1] + Y
        g = _GRAD[p[a] & 7]
        n00 = g[0] * x + g[1] * y
        g = _GRAD[p[b] & 7]
        n10 = g[0] * (x - 1) + g[1] * y
        g = _GRAD[p[a + 1] & 7]
        n01 = g[0] * x + g[1] * (y - 1)
        g = _GRAD[p[b + 1] & 7]
        n11 = g[0] * (x - 1) + g[1] * (y - 1)
        nx0 = n00 + u * (n10 - n00)
        nx1 = n01 + u * (n11 - n01)
        return (nx0 + v * (nx1 - nx0)) * 1.41

    def fbm(self, x, y, octaves, lac=2.03, gain=0.5):
        # stack a few layers of noise, big soft ones plus small rough ones, ends up roughly -1 to 1
        amp = 1.0
        total = 0.0
        norm = 0.0
        for o in range(octaves):
            total += amp * self.noise(x + o * 19.7, y - o * 31.3)
            norm += amp
            amp *= gain
            x *= lac
            y *= lac
        return total / norm

    def ridged(self, x, y, octaves, lac=2.1, gain=0.5):
        # sharp ridge lines, 0 is flat ground and 1 is right on top of a ridge
        amp = 1.0
        total = 0.0
        norm = 0.0
        for o in range(octaves):
            n = 1.0 - abs(self.noise(x + o * 23.1, y + o * 11.9))
            total += amp * n * n
            norm += amp
            amp *= gain
            x *= lac
            y *= lac
        return total / norm


# ---------------------------------------------------------------------------
# Craters. Each one is a squashed bowl with a broken raised rim, the big one is the old blast site.
# ---------------------------------------------------------------------------
class Crater:
    __slots__ = ("x", "y", "r", "depth", "rim", "blast", "cos", "sin", "sx", "sy")

    def __init__(self, rng, x, y, r, depth, rim, blast=False):
        self.x, self.y, self.r, self.depth, self.rim, self.blast = x, y, r, depth, rim, blast
        a = rng.uniform(0, math.pi)
        self.cos, self.sin = math.cos(a), math.sin(a)
        stretch = rng.uniform(1.0, 1.35)
        self.sx, self.sy = stretch, 1.0 / stretch

    def dist(self, px, py):
        # how far out we are, 1 means right on the rim, squashed into an oval and turned a bit
        dx = px - self.x
        dy = py - self.y
        u = (dx * self.cos + dy * self.sin) / self.sx
        v = (-dx * self.sin + dy * self.cos) / self.sy
        return math.sqrt(u * u + v * v) / self.r


def make_craters(rng, x0, y0, w, h, corr_y, corr_keep, blast_pos, blast_r):
    craters = [Crater(rng, blast_pos[0], blast_pos[1], blast_r, 0.9, 0.5, blast=True)]

    def fits(cx, cy, r):
        # keep crater middles off the rail strip so they do not swallow it
        if abs(cy - corr_y) < r * 0.8 + corr_keep:
            return False
        # and do not stack a crater on the blast site
        if math.hypot(cx - blast_pos[0], cy - blast_pos[1]) < blast_r * 1.1 + r:
            return False
        return True

    # more map means more craters, tuned for the full 1024 by 576 size
    scale = (w * h) / float(1024 * 576)
    for count, rmin, rmax, dmin, dmax, rim in ((int(10 * scale), 18, 46, 0.45, 0.8, 0.32),
                                               (int(45 * scale), 4, 12, 0.2, 0.4, 0.24)):
        made = 0
        tries = 0
        while made < count and tries < count * 60:
            tries += 1
            r = rng.uniform(rmin, rmax)
            cx = rng.uniform(x0 + r, x0 + w - r)
            cy = rng.uniform(y0 + r, y0 + h - r)
            if not fits(cx, cy, r):
                continue
            craters.append(Crater(rng, cx, cy, r, rng.uniform(dmin, dmax), rim))
            made += 1
    return craters


def bucket_craters(craters, x0, y0, size=32):
    buckets = {}
    for c in craters:
        reach = c.r * 1.5 * max(c.sx, c.sy)
        for bx in range(int((c.x - reach - x0) // size), int((c.x + reach - x0) // size) + 1):
            for by in range(int((c.y - reach - y0) // size), int((c.y + reach - y0) // size) + 1):
                buckets.setdefault((bx, by), []).append(c)
    return buckets


# ---------------------------------------------------------------------------
# #Cythisiax Added - border softening. Smooth noise cut into tile types gives long hard staircases,
# so this pass breaks each border into a ragged scattered band and drops small patches of a close
# tone inside big flat areas, so a player's view shows a few tones instead of one flat tile.
# It has its own dice and leaves the ground kinds alone, so props, decals, water, gullies, walls,
# the rail strip and the station all stay exactly where they were.
# ---------------------------------------------------------------------------
SOFT_KINDS = {"waste", "ash", "dirt", "bowl", "scorch", "rim", "rubble", "rocky", "blast"}
# tiles that sit close in colour, first is used for light blotches and second for dark ones
TONE_PARTNERS = {
    "ForgeFloorGroundDesert": ("FloorDirtNew", "FloorDirt"),
    "FloorDirtNew": ("ForgeFloorGroundDesert", "FloorDirt"),
    "FloorDirt": ("FloorDirtNew", "ForgeFloorGroundDesert"),
    "ForgeFloorCaveDesert": ("ForgeFloorWastelandDesert", "ForgeFloorGroundDesert"),
    "ForgeFloorWastelandDesert": ("ForgeFloorCaveDesert",),
    "FloorCave": ("ForgeFloorGroundDesert", "FloorBasalt"),
    "FloorRubble": ("FloorCave", "ForgeFloorCaveDesert"),
    "FloorBedrock": ("FloorCave", "FloorBasalt"),
    "FloorBasalt": ("FloorCave",),
}


def soften_ground(args, W, H, X0, Y0, tiles, variants, kind, walls):
    rng = random.Random(args.seed * 13 + 3)
    n_tone = Perlin(args.seed + 31)
    names = list(TILE_IDS)
    old = [row[:] for row in tiles]
    ok = [[(kind[iy][ix] in SOFT_KINDS and (ix, iy) not in walls) for ix in range(W)] for iy in range(H)]
    for iy in range(2, H - 2):
        y = Y0 + iy
        okrow = ok[iy]
        for ix in range(2, W - 2):
            if not okrow[ix]:
                continue
            x = X0 + ix
            # copy a tile from a random spot close by, inside a patch nothing changes,
            # on a border the straight steps turn into a ragged band with little islands
            sx = ix + int(round(rng.gauss(0, 1.2)))
            sy = iy + int(round(rng.gauss(0, 1.2)))
            if 0 <= sx < W and 0 <= sy < H and ok[sy][sx]:
                new = old[sy][sx]
            else:
                new = old[iy][ix]
            # blotches about 8 tiles across plus a light speckle
            v = n_tone.noise(x * 0.11, y * 0.11) + 0.5 * n_tone.noise(x * 0.33, y * 0.33)
            partners = TONE_PARTNERS.get(names[new])
            if partners:
                if v > 0.55:
                    new = TILE_IDS[partners[0]]
                elif v < -0.65 and len(partners) > 1:
                    new = TILE_IDS[partners[1]]
                elif rng.random() < 0.006:
                    new = TILE_IDS[rng.choice(partners)]
            if new != old[iy][ix]:
                tiles[iy][ix] = new
                variants[iy][ix] = pick_variant(rng, names[new])


# ---------------------------------------------------------------------------
# The main paint job
# ---------------------------------------------------------------------------
def generate(args):
    t_start = time.time()
    rng = random.Random(args.seed)
    W, H = args.width, args.height
    X0, Y0 = -W // 2, -H // 2
    corr_y = args.corridor_y
    corr_half = args.corridor_half
    corr_keep = corr_half + 4   # extra clear ground either side of the rail bed

    n_warp_x = Perlin(args.seed + 1)
    n_warp_y = Perlin(args.seed + 2)
    n_height = Perlin(args.seed + 3)
    n_ridge = Perlin(args.seed + 4)
    n_moist = Perlin(args.seed + 5)
    n_detail = Perlin(args.seed + 6)
    n_wall = Perlin(args.seed + 7)
    n_dune = Perlin(args.seed + 8)
    n_scorch = Perlin(args.seed + 9)
    n_rim = Perlin(args.seed + 10)

    blast_pos = (X0 + W * 0.70, Y0 + H * 0.26)
    blast_r = min(W, H) * 0.16
    craters = make_craters(rng, X0, Y0, W, H, corr_y, corr_keep, blast_pos, blast_r)
    buckets = bucket_craters(craters, X0, Y0)
    blast = craters[0]

    tiles = [[0] * W for _ in range(H)]
    variants = [[0] * W for _ in range(H)]
    walls = {}           # (ix, iy) to wall proto
    kind = [[""] * W for _ in range(H)]   # what sort of ground each tile is, for the scatter pass
    blast_t = [[9.0] * W for _ in range(H)]

    def put(row_t, row_v, ix, name):
        row_t[ix] = TILE_IDS[name]
        row_v[ix] = pick_variant(rng, name)

    # old west end pad spot, kept only so the random rolls and so the whole map stay exactly the same
    pad_x0, pad_x1 = LEGACY_PAD_X - 30, LEGACY_PAD_X + 30

    for iy in range(H):
        y = Y0 + iy
        cdist = abs(y - corr_y)
        row_t = tiles[iy]
        row_v = variants[iy]
        row_k = kind[iy]
        row_b = blast_t[iy]
        for ix in range(W):
            x = X0 + ix
            border = ix < 2 or iy < 2 or ix >= W - 2 or iy >= H - 2

            # the rail strip, flat and bare
            if cdist <= corr_half and not border:
                dy = y - corr_y
                if pad_x0 <= x <= pad_x1 and (dy >= 2 or dy <= -3):
                    put(row_t, row_v, ix, "N14FloorConcrete")    # train platforms
                    row_k[ix] = "pad"
                elif cdist == corr_half:
                    put(row_t, row_v, ix, "FloorRubble")
                    row_k[ix] = "rail"
                else:
                    put(row_t, row_v, ix, "FloorDirtNew")
                    row_k[ix] = "rail"
                continue

            wx = n_warp_x.fbm(x * 0.006, y * 0.006, 3) * 38.0
            wy = n_warp_y.fbm(x * 0.006, y * 0.006, 3) * 38.0
            hb = n_height.fbm((x + wx) * 0.0045, (y + wy) * 0.0045, 5)
            moist = n_moist.fbm(x * 0.007, y * 0.007, 3)
            detail = n_detail.fbm(x * 0.06, y * 0.06, 2)
            ridge = n_ridge.ridged((x + wx) * 0.004, (y + wy) * 0.004, 3)

            # craters, bowl dips down, rim bumps up but comes and goes so rims look broken
            bowl = 0.0
            rim = 0.0
            bt = 9.0
            px = x + wx * 0.3
            py = y + wy * 0.3
            rim_break = 0.35 + 0.65 * max(0.0, min(1.0, 0.5 + n_rim.fbm(x * 0.045, y * 0.045, 2)))
            for c in buckets.get((ix // 32, iy // 32), ()):
                t = c.dist(px, py)
                if c.blast:
                    # extra ragged edge for the big one
                    t += detail * 0.08
                    bt = t
                if t > 1.5:
                    continue
                if t < 1.0:
                    bowl -= c.depth * (1.0 - t * t)
                rim += c.rim * rim_break * math.exp(-((t - 1.0) / 0.16) ** 2)
            row_b[ix] = bt

            # gullies, a dry low band either side of each ridge line where puddles can collect
            gully = 0.0
            if 0.69 < ridge < 0.79:
                gully = 1.0 - abs(ridge - 0.74) / 0.05
            h = hb * 0.55 + bowl + rim - gully * 0.85 * (0.35 + 0.65 * max(0.0, moist + 0.4))

            near_rail = cdist <= corr_keep
            if near_rail:
                # ease the ground back to normal as we move away from the rail bed
                k = (cdist - corr_half) / float(corr_keep - corr_half)
                h = h * k
                if h < -0.3:
                    h = -0.3
            near_pad = pad_x0 - 12 <= x <= pad_x1 + 12 and cdist <= corr_keep + 6

            name = None
            ground = "waste"
            if border:
                walls[(ix, iy)] = WALL_BORDER
                name, ground = "FloorBedrock", "wall"
            elif bt < 1.0:
                # the blast site, dry glassed rock with grit and rubble, never water
                spoke = abs(math.sin(math.atan2(y - blast.y, x - blast.x) * 9 + detail * 2.5))
                if bt > 0.82 and rim_break > 0.6 and detail > 0.1 and not near_rail:
                    walls[(ix, iy)] = WALL_BASALT
                    name, ground = "FloorBedrock", "wall"
                elif detail > 0.42:
                    name, ground = "FloorRubble", "blast"
                elif detail > 0.12 or spoke > 0.97:
                    name, ground = "FloorCave", "blast"
                else:
                    name, ground = "FloorBasalt", "blast"
            elif h < -0.76:
                name, ground = "WaterMedium", "deep"
            elif h < -0.64:
                name, ground = "WaterShallow", "shallow"
            elif h < -0.55:
                name, ground = "FloorSwampland", "mud"
            else:
                cliff = (ridge > 0.88 and h > -0.3) or (hb > 0.56 and detail > -0.1) \
                    or (rim > 0.30 and detail > 0.25)
                if cliff and not near_rail and not near_pad:
                    wt = n_wall.fbm(x * 0.003, y * 0.003, 2)
                    if bt < 1.6:
                        proto = WALL_BASALT
                    elif wt < -0.18:
                        proto = WALL_DROUGHT
                    elif wt > 0.28:
                        proto = WALL_ANDESITE
                    else:
                        proto = WALL_PLAIN
                    walls[(ix, iy)] = proto
                    name, ground = "FloorBedrock", "wall"
                elif bt < 1.45 and abs(math.sin(math.atan2(y - blast.y, x - blast.x) * 9 + detail * 2.5)) > 0.99:
                    # glassed streaks thrown out from the blast
                    name, ground = "FloorBasalt", "scorch"
                elif bt < 1.35 and detail > 0.05:
                    name, ground = "FloorRubble", "rim"
                elif rim > 0.2:
                    name, ground = "FloorRubble", "rim"
                elif bowl < -0.1:
                    name, ground = "FloorCave", "bowl"
                elif gully > 0.45:
                    name, ground = "FloorDirt", "gully"
                elif ridge > 0.8:
                    name, ground = "FloorBedrock", "rocky"
                elif n_scorch.fbm(x * 0.008, y * 0.008, 3) > 0.42:
                    name, ground = "FloorCave", "scorch"
                elif detail > 0.52:
                    name, ground = "FloorRubble", "rubble"
                elif moist < 0.08:
                    # ash dunes, the noise is stretched sideways so it makes long stripes
                    dune = n_dune.fbm((x + wx) * 0.012, (y + wy) * 0.035, 3)
                    name = "ForgeFloorGroundDesert" if dune > -0.12 else "FloorDirtNew"
                    ground = "ash"
                elif moist < 0.42:
                    name = "ForgeFloorCaveDesert" if detail < 0.12 else "ForgeFloorWastelandDesert"
                    ground = "waste"
                else:
                    name, ground = "FloorDirtNew", "dirt"
                if near_pad and ground == "wall":
                    name, ground = "ForgeFloorCaveDesert", "waste"
            put(row_t, row_v, ix, name)
            row_k[ix] = ground
        if iy % 96 == 0:
            print("  terrain row %d of %d  (%.0fs)" % (iy, H, time.time() - t_start), flush=True)

    soften_ground(args, W, H, X0, Y0, tiles, variants, kind, walls)

    # clean up lonely wall tiles, they look like noise instead of cliffs
    for (ix, iy), proto in list(walls.items()):
        if proto == WALL_BORDER:
            continue
        n = sum(1 for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)) if (ix + dx, iy + dy) in walls)
        if n <= 1:
            del walls[(ix, iy)]
            kind[iy][ix] = "rocky"

    return W, H, X0, Y0, tiles, variants, walls, kind, blast_t


def scatter(args, W, H, X0, Y0, tiles, walls, kind, blast_t):
    rng = random.Random(args.seed * 7 + 11)
    n_dense = Perlin(args.seed + 21)
    ents = {}       # proto to list of (x, y)
    decals = {}     # (decal id, colour, angle) to list of (x, y)

    def ent(proto, x, y):
        ents.setdefault(proto, []).append((x, y))

    def dec(did, color, x, y, angle=None):
        decals.setdefault((did, color, angle), []).append((x, y))

    def spin():
        return round(rng.uniform(0, 6.28), 4)

    rad_spots = []      # (x, y, (strength, falloff))
    deep_tiles = []
    shallow_tiles = []

    def jit(v):
        return v + rng.uniform(-0.3, 0.3)

    for iy in range(H):
        y = Y0 + iy
        krow = kind[iy]
        brow = blast_t[iy]
        for ix in range(W):
            k = krow[ix]
            bt = brow[ix]
            x = X0 + ix
            cx, cy = x + 0.5, y + 0.5
            # radiation, the blast gets a fixed grid that also runs under walls so it has no gaps
            if bt < 1.0 and ix % RAD_BLAST_STEP == 8 and iy % RAD_BLAST_STEP == 8:
                rad_spots.append((cx, cy, RAD_CORE if bt < 0.6 else RAD_RING))
            elif k == "deep":
                deep_tiles.append((cx, cy))
            elif k == "shallow":
                shallow_tiles.append((cx, cy))

            if k in ("wall", "rail", "pad"):
                continue
            near_rail = abs(y - args.corridor_y) <= args.corridor_half + 4
            dense = 0.5 + 0.5 * n_dense.fbm(x * 0.02, y * 0.02, 2)   # clumps things together
            r = rng.random()
            d = rng.random()

            if k in ("deep", "shallow"):
                # sickly yellow green tint on the water itself
                dec("N14FullTile", "#8CC83038" if k == "deep" else "#A8D04028", x, y)
                continue

            if k == "mud":
                # #Cythisiax Changed - the faint mud tint was nearly invisible, dropped to cut decal count
                if r < 0.03:
                    ent(GLOW_FUNGUS, cx, cy)
                elif r < 0.036 and not near_rail:
                    ent(pick(rng, TOXIC_BARRELS), cx, cy)
                elif d < 0.08:
                    dec("splatter", "#9ADC3048", x + rng.random() * 0.5, y + rng.random() * 0.5, spin())
                continue

            if k == "blast":
                if r < 0.006 and not near_rail:
                    ent(rng.choice(GLASS_SHARDS), cx, cy)
                elif r < 0.016 and not near_rail:
                    ent(pick(rng, BOULDERS), cx, cy)
                elif r < 0.0175:
                    ent(pick(rng, SKELETONS), jit(cx), jit(cy))
                if d < 0.09:
                    dec(rng.choice(BURNT_DECALS), "#000000%02X" % rng.randint(0x40, 0x90),
                        x + rng.random() * 0.4, y + rng.random() * 0.4, spin())
                elif d < 0.096:
                    dec(rng.choice(CRATER_DECALS), "#FFFFFFFF", x, y)
                elif d < 0.11:
                    dec(rng.choice(GRIME_DECALS), "#FFFFFF80", x, y)
                continue

            # everything else is open wasteland of some sort
            if near_rail:
                if d < 0.01:
                    dec(rng.choice(DIRT_DECALS), "#FFFFFF50", x, y)
                continue

            gully_bonus = 2.5 if k in ("gully", "dirt") else 1.0
            tree_p = 0.008 * dense * dense * gully_bonus
            if k == "ash":
                tree_p *= 0.35
            rock_p = 0.0025 * (1.8 if k in ("rocky", "rim", "rubble") else 1.0)
            if r < tree_p:
                ent(pick(rng, DEAD_TREES), jit(cx), jit(cy))
            elif r < tree_p + rock_p:
                ent(pick(rng, BOULDERS), cx, cy)
            elif k in ("rim", "rubble") and r < tree_p + rock_p + 0.008:
                ent(BRICK_RUBBLE, cx, cy)
            elif tree_p + rock_p + 0.008 <= r < tree_p + rock_p + 0.0084:
                ent(pick(rng, SKELETONS), jit(cx), jit(cy))

            # decals, separate roll so they can sit next to props
            if k in ("waste", "ash", "bowl") and d < 0.03:
                dec(rng.choice(DROUGHT_DECALS), "#EFB34194", x, y)
            elif k == "scorch" and d < 0.07:
                dec(rng.choice(BURNT_DECALS), "#000000%02X" % rng.randint(0x30, 0x70), x, y, spin())
            elif k == "bowl" and d < 0.04:
                dec(rng.choice(CRATER_DECALS), "#FFFFFFC0", x, y)
            elif k in ("rim", "rubble") and d < 0.045:
                dec(rng.choice(GRIME_DECALS), "#FFFFFF80", x, y)
            elif d < 0.05:
                # #Cythisiax Changed - half as many pebbles, dice still rolled so nothing else moves
                peb = (rng.choice(PEBBLE_DECALS), x + rng.random() * 0.5, y + rng.random() * 0.5)
                if d < 0.04:
                    dec(peb[0], "#FFFFFFFF", peb[1], peb[2])
            elif d < 0.06 * (1 if k != "gully" else 1.6):
                dec(rng.choice(DEAD_FLORA_DECALS), "#FFFFFFFF", x + rng.random() * 0.4, y + rng.random() * 0.4)
            elif d < 0.072:
                # #Cythisiax Changed - half as many dirt smudges, dice still rolled so nothing else moves
                smudge = rng.choice(DIRT_DECALS)
                if d < 0.066:
                    dec(smudge, "#FFFFFF60", x, y)
            elif d < 0.0728:
                dec("ForgeBonesSkull", "#FFFFFFFF", x + rng.random() * 0.4, y + rng.random() * 0.4)
            elif d < 0.073:
                dec("ForgeBonesSkullDeathclaw", "#FFFFFFFF", x + rng.random() * 0.3, y + rng.random() * 0.3)

    for (ix, iy), proto in walls.items():
        ent(proto, X0 + ix + 0.5, Y0 + iy + 0.5)

    # puddle radiation, walk the water and drop a source wherever none is close yet,
    # this follows thin gully streams that a fixed grid would miss
    for tiles_list, strength in ((deep_tiles, RAD_DEEP), (shallow_tiles, RAD_SHALLOW)):
        taken = {}
        gap = RAD_WATER_GAP
        for (px, py) in tiles_list:
            gx, gy = int(px // gap), int(py // gap)
            near = False
            for ox in (-1, 0, 1):
                for oy in (-1, 0, 1):
                    for (qx, qy) in taken.get((gx + ox, gy + oy), ()):
                        if (qx - px) ** 2 + (qy - py) ** 2 < gap * gap:
                            near = True
            if not near:
                taken.setdefault((gx, gy), []).append((px, py))
                rad_spots.append((px, py, strength))

    for (px, py, (power, slope)) in rad_spots:
        ent(RAD_BASE, px, py)
        EXTRA[(RAD_BASE, px, py)] = [
            "    - type: RadiationSource",
            "      intensity: %s" % power,
            "      slope: %s" % slope,
        ]
    return ents, decals


# ---------------------------------------------------------------------------
# The train station in the middle of the map. Laid out like the Wendover one, track rows on the
# corridor row and the row under it, platforms hugging the track so the car walls sit on them.
# ---------------------------------------------------------------------------
def build_station(args, W, H, X0, Y0, tiles, variants, walls, ents, decals):
    rng = random.Random(args.seed * 31 + 5)   # own dice so the rest of the map is untouched
    c = args.corridor_y
    sx = args.station_x
    half = args.corridor_half

    def set_tile(x, y, name):
        ix, iy = x - X0, y - Y0
        if 0 <= ix < W and 0 <= iy < H:
            tiles[iy][ix] = TILE_IDS[name]
            variants[iy][ix] = pick_variant(rng, name)

    # paint the old west end pad back into plain rail bed
    for x in range(LEGACY_PAD_X - 30, LEGACY_PAD_X + 31):
        for dy in range(-half, half + 1):
            set_tile(x, c + dy, "FloorRubble" if abs(dy) == half else "FloorDirtNew")

    # clear a box around the station so it is not jammed into cliffs and props
    bx0, bx1 = sx - 34, sx + 34
    by0, by1 = c - 12, c + 14

    def inside(x, y):
        return bx0 <= x <= bx1 and by0 <= y <= by1

    for key in [k for k in walls if inside(X0 + k[0], Y0 + k[1])]:
        del walls[key]
    for proto in list(ents):
        ents[proto] = [(x, y) for (x, y) in ents[proto] if not inside(math.floor(x), math.floor(y))]
        if not ents[proto]:
            del ents[proto]
    for key in list(decals):
        decals[key] = [(x, y) for (x, y) in decals[key] if not inside(math.floor(x), math.floor(y))]
        if not decals[key]:
            del decals[key]

    def add(proto, x, y, rot=None):
        ents.setdefault(proto, []).append((x, y))
        if rot:
            EXTRA[("rot", proto, x, y)] = rot

    # rails along the whole strip, 2 by 2 pieces every 2 tiles on the upper track row like Wendover
    for x in range(X0 + 3, X0 + W - 3, 2):
        if sx + 2 <= x <= sx + 6:
            continue                  # gap for the crossing aisle, like Wendover
        add(ST_RAILS, x + 0.5, c + 0.5)

    # #Cythisiax Changed - the station is now a half height copy of the Wendover station hall.
    # Same idea, one long slanted metal hall with the two track rows running through it like a tunnel,
    # a platform on each side with yellow railings and a white edge line, and a 3 wide crossing aisle.
    # Wendover is 31 by 19, this one is 28 by 14, it can't get shorter because the train car is 20 long.
    # Changed from Wendover so it suits a 30 minute stop. The crossing lines up with the car's east door
    # and has no railings across the track, so riders can walk the length of the car. There's no loot,
    # no closets or crates, no mob spawners, no slowdown tiles and no bunker manholes.
    PI = "3.141592653589793"
    HPI = "1.5707963267948966"
    NHPI = "-1.5707963267948966"
    hx0, hx1 = sx - 14, sx + 13       # end wall columns, the car sits on x minus 10 to 9
    hy0, hy1 = c - 7, c + 6           # south and north wall rows
    edge_n, edge_s = c + 1, c - 2     # rows under the car walls, railings and the edge line go here
    door_xs = (sx - 5, sx + 4)        # car door columns, the railings leave a gap at each one
    aisle = range(sx + 3, sx + 6)     # crossing aisle, centred on the east car door

    def anchor(proto, x, y, rot=None):
        add(proto, x, y, rot)
        EXTRA[(proto, x, y)] = ["      anchored: True"]

    walls_here = set()

    def wall(x, y):
        walls_here.add((x, y))
        walls[(x - X0, y - Y0)] = ST_WALL
        add(ST_WALL, x + 0.5, y + 0.5)

    # floors, metal tunnel under walls, concrete road on the track, plain concrete platforms,
    # industrial concrete concourse and small tiles on the crossing aisle
    for x in range(hx0, hx1 + 1):
        for y in range(hy0, hy1 + 1):
            if x in (hx0, hx1) or y in (hy0, hy1):
                name = "FloorMetalTunnel"
            elif y in (c, c - 1):
                name = "N14FloorConcreteRoad"
            elif x in aisle:
                name = "FloorMS13TileConcreteSmall"
            elif edge_s - 1 <= y <= edge_n + 1:
                name = "FloorMS13Concrete"
            else:
                name = "FloorMS13ConcreteIndustrialAlt"
            set_tile(x, y, name)
    for x in aisle:
        for y in (c, c - 1):
            set_tile(x, y, "FloorMS13TileConcreteSmall")
    # short concrete aprons outside the two hall doors
    for x in aisle:
        for y in (hy1 + 1, hy1 + 2, hy0 - 1, hy0 - 2):
            set_tile(x, y, "FloorMS13Concrete")

    # hall walls, the end walls stay open on the 4 car rows so the train rolls in and out like a tunnel
    door_n, door_s = (sx + 4, hy1), (sx + 4, hy0)
    shutters = [(x, hy0) for x in (sx - 4, sx - 3, sx, sx + 1)]
    grilles = [(sx + 9, hy0), (sx + 11, hy0), (sx - 6, hy1)]
    office_door = (sx - 11, c + 3)
    for x in range(hx0, hx1 + 1):
        for y in range(hy0, hy1 + 1):
            if not (x in (hx0, hx1) or y in (hy0, hy1)):
                continue
            if x in (hx0, hx1) and edge_s <= y <= edge_n:
                continue
            if (x, y) in (door_n, door_s) or (x, y) in shutters or (x, y) in grilles:
                continue
            wall(x, y)
    add("N14DoorMetalIron", door_n[0] + 0.5, door_n[1] + 0.5)
    add("N14DoorMetalIron", door_s[0] + 0.5, door_s[1] + 0.5)
    for (x, y) in shutters:
        add("N14DoorShutterRoller", x + 0.5, y + 0.5)
    for (x, y) in grilles:
        add("GrilleBroken", x + 0.5, y + 0.5)

    # small ticket office in the north west corner, like Wendover's little side room
    for x in range(hx0 + 1, sx - 8):
        if (x, c + 3) != office_door:
            wall(x, c + 3)
    for y in range(c + 3, hy1):
        wall(sx - 9, y)
    add("N14DoorMetalRedSlanted", office_door[0] + 0.5, office_door[1] + 0.5)

    # roof, a roofed weather blocker over every hall tile, the no roof kind over the track like Wendover
    for x in range(hx0, hx1 + 1):
        for y in range(hy0, hy1 + 1):
            if (x, y) in walls_here:
                continue
            add("MarkerWeatherblockerNoRoof" if y in (c, c - 1) else ST_ROOF, x + 0.5, y + 0.5)

    # platform edge, yellow railings on the rows under the car walls with gaps at the car doors
    # and the crossing, rotations copied from Wendover, plus the white trim line Wendover uses
    for x in range(hx0 + 1, hx1):
        if x in door_xs or x in aisle:
            continue
        add("RailingYellow", x + 0.5, edge_n + 0.5, PI)
        add("RailingYellow", x + 0.5, edge_s + 0.5)
    for x in range(hx0 + 1, hx1):
        decals.setdefault(("GrayConcreteTrimLineS", "#FFFFFFFF", None), []).append((x, edge_n))
        decals.setdefault(("GrayConcreteTrimLineN", "#FFFFFFFF", None), []).append((x, edge_s))

    # dark stairs down to the track on the crossing, Wendover puts 2 rows on each side
    for x in aisle:
        for y in (edge_n + 1, edge_n + 2):
            add("StairDark", x + 0.5, y + 0.5, PI)
        for y in (edge_s - 1, edge_s - 2):
            add("StairDark", x + 0.5, y + 0.5)

    # benches facing the track, north ones at rotation 0 face south and south ones turned round
    for bx in (sx - 6, sx - 1, sx + 9):
        add(ST_BENCH_R, bx - 0.5, c + 4.5)
        add(ST_BENCH_L, bx + 0.5, c + 4.5)
    for bx in (sx - 11, sx - 1, sx + 9):
        add(ST_BENCH_L, bx - 0.5, c - 4.5, PI)
        add(ST_BENCH_R, bx + 0.5, c - 4.5, PI)

    # inside the office, a table, a chair facing it and a poster
    add(ST_TABLE, sx - 11.5, c + 4.5)
    anchor(ST_CHAIR, sx - 12.5, c + 4.5, HPI)   # west of the table, turned to face east
    add("N14PosterAdvertNukaCola2", sx - 11.5, hy1 + 0.5)

    # cable drum table with 4 chairs facing it, in the south west corner like Wendover's north camp
    tx, ty = sx - 6.5, c - 5.5
    add("N14TableWoodCabledrum", tx, ty)
    anchor(ST_CHAIR, tx, ty + 1, None)       # north chair, rotation 0 faces south
    anchor(ST_CHAIR, tx - 1, ty, HPI)        # west chair turned to face east
    anchor(ST_CHAIR, tx + 1, ty, NHPI)       # east chair turned to face west

    # storage corner on the south east, catwalk floor, two empty tanks and wooden props
    for x in range(sx + 7, sx + 13):
        for y in (c - 5, c - 6):
            add("Catwalk", x + 0.5, y + 0.5, NHPI)
    add("N14StorageTank", sx + 8.5, c - 5.5)
    add("N14StorageTank", sx + 11.5, c - 5.5)
    add("WoodenSupport", sx + 7.5, c - 3.5, PI)
    add("WoodenSupport", sx + 12.5, c - 3.5, HPI)

    # lights that need no power, caged bulbs on the walls and fire barrels in two corners.
    # A bulb sits on the floor tile next to its wall and draws on the wall, rotation points it at the wall.
    for lx in (sx - 7, sx - 3, sx + 1, sx + 8):
        add("N14LightSmallAlwayson", lx + 0.5, hy1 - 0.5)
    add("N14LightSmallAlwayson", sx - 11.5, hy1 - 0.5)
    for lx in (sx - 10, sx - 2, sx + 6):
        add("N14LightSmallAlwayson", lx + 0.5, hy0 + 1.5, PI)
    anchor(ST_FIRE, hx1 - 0.5, hy1 - 0.5)
    anchor(ST_FIRE, hx0 + 1.5, hy0 + 1.5)
    # lamp posts outside the doors and rail crossing signs at both tunnel mouths
    add("N14LightStreetLampPostAlwaysPoweredRight", sx + 6.5, hy1 + 1.5)
    add("N14LightStreetLampPostAlwaysPoweredRight", sx + 2.5, hy0 - 1.5)
    add("N14SignStreetRailcrossing", hx0 - 1.5, edge_n + 1.5)
    add("N14SignStreetRailcrossing", hx1 + 1.5, edge_s - 1.5)
    add("N14WallDecorClock", sx + 0.5, hy1 + 0.5)

    # sandbags and striped barriers outside the end walls, a used look without blocking the track
    for (x, y) in ((hx0 - 1, edge_s - 2), (hx0 - 2, edge_s - 2), (hx1 + 1, edge_n + 2), (hx1 + 2, edge_n + 2)):
        add("N14BarricadeSandbagSingle", x + 0.5, y + 0.5)
    add("N14DecorConcreteBarrierStriped", hx0 - 1.5, edge_n + 3.5)
    add("N14DecorConcreteBarrierStriped", hx1 + 1.5, edge_s - 3.5)

    # a little litter so it looks used, kept off the doors, aisle and track
    for (x, y) in ((sx - 9, c + 2), (sx + 1, c + 3), (sx + 10, c - 3), (sx - 12, c - 3)):
        add("N14DecorFloorPaper3", x + 0.5, y + 0.5)
    add("N14DecorFloorBrickrubble", sx - 5.5, hy1 - 0.5)
    add("N14DecorFloorBrickrubble", sx + 10.5, hy0 + 1.5)
    add("N14DecorFloorPallet", sx + 12.5, c - 4.5)

    add(ST_WARP, sx + 0.5, c + 3.5)
    EXTRA[(ST_WARP, sx + 0.5, c + 3.5)] = [
        "    - type: WarpPoint",
        "      location: '[Waste] Glowing Sea Station'",
    ]

    # #Cythisiax Added - train markers, all on the upper track row where the car's tile 10 sits.
    # The train comes in at the west edge, rolls east to wait at this station, then leaves at the east edge.
    # The prototypes live with the train system, so the train code has to be in the game for this map to load.
    add("N14TrainSeaEntry", args.sea_entry_x + 0.5, c + 0.5)
    add("N14TrainArrival", sx + 0.5, c + 0.5)
    add("N14TrainSeaExit", args.sea_exit_x + 0.5, c + 0.5)


# ---------------------------------------------------------------------------
# Writing the map file. Format copied from Wendover, meta format 7, tile chunks version 7.
# Each tile in a chunk is 7 bytes, a 4 byte tile id then flags, variant and rotation bytes,
# rows go bottom to top and each row left to right, same as RobustToolbox MapChunkSerializer.
# ---------------------------------------------------------------------------
def fmt(v):
    s = ("%.4f" % v).rstrip("0").rstrip(".")
    return s if s not in ("-0", "") else "0"


def write_map(args, W, H, X0, Y0, tiles, variants, ents, decals):
    out = []
    ent_count = 1 + sum(len(v) for v in ents.values())
    out.append("# #Cythisiax Added - Glowing Sea map, made by Tools/_Misfits/MapGen/glowing_sea.py seed %d, edit the script and rerun instead of hand editing" % args.seed)
    out.append("meta:")
    out.append("  format: 7")
    out.append("  category: Map")
    out.append("  engineVersion: 295.0.1")
    out.append('  forkId: ""')
    out.append('  forkVersion: ""')
    out.append("  time: 12/11/2026 00:00:00")
    out.append("  entityCount: %d" % ent_count)
    out.append("maps:")
    out.append("- 1")
    out.append("grids:")
    out.append("- 1")
    out.append("orphans: []")
    out.append("nullspace: []")
    out.append("tilemap:")
    for name, i in sorted(TILE_IDS.items(), key=lambda kv: kv[1]):
        out.append("  %d: %s" % (i, name))
    out.append("entities:")
    out.append('- proto: ""')
    out.append("  entities:")
    out.append("  - uid: 1")
    out.append("    components:")
    out.append("    - type: MetaData")
    out.append("      name: %s" % args.name)
    out.append("    - type: Transform")
    out.append("    - type: Map")
    out.append("      mapPaused: True")
    out.append("    - type: GridTree")
    out.append("    - type: Broadphase")
    out.append("    - type: OccluderTree")
    out.append("    - type: MapGrid")
    out.append("      chunks:")
    for cy in range(Y0 // 16, (Y0 + H) // 16):
        for cx in range(X0 // 16, (X0 + W) // 16):
            buf = bytearray()
            for ly in range(16):
                iy = cy * 16 + ly - Y0
                trow = tiles[iy]
                vrow = variants[iy]
                for lx in range(16):
                    ix = cx * 16 + lx - X0
                    buf += struct.pack("<iBBB", trow[ix], 0, vrow[ix], 0)
            out.append("        %d,%d:" % (cx, cy))
            out.append("          ind: %d,%d" % (cx, cy))
            out.append("          tiles: " + base64.b64encode(bytes(buf)).decode("ascii"))
            out.append("          version: 7")
    out.append("    - type: SpreaderGrid")
    out.append("    - type: GridPathfinding")
    out.append("    - type: Gravity")
    out.append("      inherent: True")
    out.append("      gravityShakeSound: !type:SoundPathSpecifier")
    out.append("        path: /Audio/Effects/alert.ogg")
    out.append("      enabled: True")
    out.append("    - type: DecalGrid")
    out.append("      chunkCollection:")
    out.append("        version: 2")
    out.append("        nodes:")
    duid = 0
    for (did, color, angle) in sorted(decals, key=lambda k: (k[0], k[1], k[2] or 0.0)):
        out.append("        - node:")
        out.append("            id: %s" % did)
        out.append("            color: '%s'" % color)
        if angle:
            out.append("            angle: %s rad" % angle)
        out.append("          decals:")
        for (x, y) in decals[(did, color, angle)]:
            out.append("            %d: %s,%s" % (duid, fmt(x), fmt(y)))
            duid += 1
    out.append("    - type: MapLight")
    out.append("      ambientLightColor: '%s'" % args.ambient)
    out.append("    - type: MapAtmosphere")
    out.append("      space: False")
    out.append("      mixture:")
    out.append("        temperature: 293.15")
    out.append("        volume: 2500")
    out.append("        moles:")
    for m in ("21.82478", "82.10312") + ("0",) * 10:
        out.append("        - %s" % m)
    out.append("        immutable: True")
    out.append("    - type: NavMap")
    out.append("    - type: RadiationGridResistance")
    out.append("    - type: DayNightCycle")
    out.append("      tint: '%s'" % args.day_tint)   # #Cythisiax Added - green glow over the whole day and night
    uid = 2
    for proto in sorted(ents):
        out.append("- proto: %s" % proto)
        out.append("  entities:")
        for (x, y) in ents[proto]:
            out.append("  - uid: %d" % uid)
            out.append("    components:")
            out.append("    - type: Transform")
            rot = EXTRA.get(("rot", proto, x, y))
            if rot:
                out.append("      rot: %s rad" % rot)
            out.append("      parent: 1")
            out.append("      pos: %s,%s" % (fmt(x), fmt(y)))
            out.extend(EXTRA.get((proto, x, y), ()))
            uid += 1
    out.append("...")
    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out))
        f.write("\n")
    return ent_count, duid


# ---------------------------------------------------------------------------
# Little top down picture so you can eyeball the map without loading the game
# ---------------------------------------------------------------------------
PREVIEW_COLORS = {
    "Space": (0, 0, 0),
    # real average colours measured from each tile texture
    "ForgeFloorGroundDesert": (64, 55, 41),
    "FloorDirt": (55, 38, 23),
    "FloorCave": (59, 58, 57),
    "ForgeFloorCaveDesert": (97, 80, 66),
    "ForgeFloorWastelandDesert": (121, 93, 71),
    "FloorRubble": (92, 91, 87),
    "FloorDirtNew": (68, 47, 31),
    "FloorBasalt": (34, 34, 34),
    "FloorBedrock": (33, 34, 46),
    "FloorSwampland": (28, 31, 15),
    "WaterShallow": (150, 200, 60),
    "WaterMedium": (110, 170, 40),
    "N14FloorConcrete": (170, 170, 170),
    "N14FloorConcreteRoad": (120, 120, 120),
    "FloorMS13Concrete": (150, 148, 140),
    "FloorMS13ConcreteIndustrialAlt": (130, 126, 118),
    "FloorMS13TileConcreteSmall": (160, 160, 160),
    "FloorMetalTunnel": (80, 80, 80),
}


def write_preview(path, W, H, X0, Y0, tiles, walls, ents):
    names = list(TILE_IDS)
    img = [[PREVIEW_COLORS[names[t]] for t in row] for row in tiles]
    for (ix, iy), proto in walls.items():
        img[iy][ix] = (22, 20, 18) if proto != WALL_BORDER else (120, 0, 0)
    for proto, lst in ents.items():
        if "Tree" in proto or proto.startswith("N14FloraLog"):
            col = (230, 230, 230)
        elif proto == GLOW_FUNGUS:
            col = (180, 255, 120)
        elif proto.startswith("NCDecorFloorBarrel"):
            col = (255, 220, 0)
        else:
            continue
        for (x, y) in lst:
            img[int(math.floor(y)) - Y0][int(math.floor(x)) - X0] = col
    raw = bytearray()
    for iy in range(H - 1, -1, -1):   # north at the top
        raw.append(0)
        for c in img[iy]:
            raw += bytes(c)

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 2, 0, 0, 0)) \
        + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.abspath(os.path.join(here, "..", "..", ".."))
    ap = argparse.ArgumentParser(description="Make the Glowing Sea map file")
    ap.add_argument("--seed", type=int, default=1414)
    # #Cythisiax Changed - smaller default size, 1024 by 576 felt too big and empty to explore
    ap.add_argument("--width", type=int, default=768, help="tiles wide, must be a multiple of 32")
    ap.add_argument("--height", type=int, default=448, help="tiles tall, must be a multiple of 32")
    ap.add_argument("--corridor-y", type=int, default=0, help="tile row the rail strip is centred on")
    ap.add_argument("--corridor-half", type=int, default=3, help="half width of the rail strip in tiles")
    ap.add_argument("--station-x", type=int, default=0, help="tile column where the train car tile 10 stops")
    ap.add_argument("--sea-entry-x", type=int, default=None,
                    help="tile column where the train arrives, default is 16 tiles in from the west edge")
    ap.add_argument("--sea-exit-x", type=int, default=None,
                    help="tile column where the train leaves, default is 16 tiles in from the east edge")
    ap.add_argument("--name", default="Glowing Sea")
    ap.add_argument("--ambient", default="#C29A6CFF", help="map light colour, a dusty orange haze")
    # #Cythisiax Added - the day night cycle repaints the map light every frame, so the tint is
    # what actually colours the sea. Every cycle colour is multiplied by it, white means no change.
    ap.add_argument("--day-tint", default="#D2F0C0", help="light green tint over the day night cycle")
    ap.add_argument("--out", default=os.path.join(repo, "Resources", "Maps", "Misfits", "GlowingSea.yml"))
    ap.add_argument("--preview", default=None, help="optional png path for a top down picture")
    args = ap.parse_args()
    if args.width % 32 or args.height % 32:
        sys.exit("width and height need to be multiples of 32")
    # the end stops sit far enough in that the 20 tile train car clears the border wall
    if args.sea_entry_x is None:
        args.sea_entry_x = -args.width // 2 + 16
    if args.sea_exit_x is None:
        args.sea_exit_x = args.width // 2 - 17

    t = time.time()
    print("Painting terrain...", flush=True)
    W, H, X0, Y0, tiles, variants, walls, kind, blast_t = generate(args)
    print("Scattering props and decals...", flush=True)
    ents, decals = scatter(args, W, H, X0, Y0, tiles, walls, kind, blast_t)
    print("Building the train station...", flush=True)
    build_station(args, W, H, X0, Y0, tiles, variants, walls, ents, decals)
    print("Writing map...", flush=True)
    ent_count, dec_count = write_map(args, W, H, X0, Y0, tiles, variants, ents, decals)
    if args.preview:
        write_preview(args.preview, W, H, X0, Y0, tiles, walls, ents)

    counts = {}
    for row in tiles:
        for tid in row:
            counts[tid] = counts.get(tid, 0) + 1
    names = list(TILE_IDS)
    print("Done in %.0fs  ->  %s" % (time.time() - t, args.out))
    print("Size %d x %d tiles, x %d to %d, y %d to %d" % (W, H, X0, X0 + W - 1, Y0, Y0 + H - 1))
    print("Entities %d, decals %d" % (ent_count, dec_count))
    for tid, n in sorted(counts.items(), key=lambda kv: -kv[1]):
        print("  %-24s %6.2f%%" % (names[tid], 100.0 * n / (W * H)))
    for proto, lst in sorted(ents.items(), key=lambda kv: -len(kv[1])):
        print("  %-40s %d" % (proto, len(lst)))


if __name__ == "__main__":
    main()
