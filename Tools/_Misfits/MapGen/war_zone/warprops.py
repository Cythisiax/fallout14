# #Cythisiax Added - War zone map maker, war props part. Craters, wrecks, barricades, fires, bodies and free for all loot
#
# What this does in plain words
# Runs last, after the city and the buildings are already down. It makes the place look like a war
# happened here, then sprinkles guns, ammo, armor and medical loot around for the end of round fight.
#   1. Craters. Shell holes, medium bomb holes and a few huge ones. They scorch the ground, rubble it
#      up, and the medium and big ones punch holes through nearby walls.
#   2. Wrecks. Burned out cars, vans, tractors and a few crashed vertibirds.
#   3. Barricades. Road checkpoints, sandbag nests, gun emplacements and long frontlines.
#   4. Debris. Rubble, glass, skeletons, blood, trash, burning barrels and graves.
#   5. Loot. Weapon, ammo, armor and medical spawners, more of them inside the buildings.
#
# It reads these shared zones if they exist and copes when they do not
#   zones["roads"] set of road tiles, zones["lots"] and zones["parks"] tile rects,
#   zones["interiors"] set of floor tiles inside buildings.
# Nothing here ever goes on reserved tiles or on top of solid tiles.
# Only the Python standard library is used and every random roll goes through rng.

import math

# ---------------------------------------------------------------- tiles
TILE_RUBBLE = "FloorRubble"                 # broken ground on crater rims
TILE_SCORCH = "FloorAsteroidIronsand"       # dark grit, looks scorched in the crater bowls

# ---------------------------------------------------------------- decals
CRATER_DECALS = ["ForgeCrater1", "ForgeCrater2", "ForgeCrater3"]
BURNT_DECALS = ["burnt1", "burnt2", "burnt3", "burnt4"]
DIRT_DECALS = ["DirtLight", "DirtMedium", "DirtHeavy"]
GRIME_DECALS = ["Remains", "Damaged"]
# faint Wendover style dust layer, crayon brush shapes tinted sandy
DUST_DECALS = ["splatter", "largebrush", "brush", "star", "line", "thinline", "shortline"]
DROUGHT_DECALS = ["Drought%d" % i for i in range(7, 15)]
FLORA_DECALS = ["FloraBranchBrushwood", "FloraTallGrass2", "FloraTallGrass3", "FloraTallGrass4"]
BLOOD_DECALS = ["MisfitsBloodFloor%d" % i for i in range(1, 8)] + \
               ["MisfitsBloodSplatter%d" % i for i in range(1, 7)]
BLOOD_MINOR = ["MisfitsMinorBloodFloor%d" % i for i in range(1, 8)]
BONE_DECALS = ["ForgeBonesSkull"]

# ---------------------------------------------------------------- entities
SANDBAG = "N14BarricadeSandbagSingle"
TANKTRAPS = ["N14BarricadeTanktrap", "N14BarricadeTanktrapRusty"]
RAZORWIRE = "N14BarricadeRazorwire"
WOOD_BARRICADE = "N14BarricadeWoodTall"
HARD_BARRICADES = ["N14BarricadeMetal", "N14BarricadeConcreteBarrier"]
BURNING_BARREL = "N14BurningBarrelLit"

# car wrecks, the second thing says which way the long side faces when rotation is zero
WRECKS = [("N14WreckCoupe", "h", 4), ("N14WreckMusclecar", "h", 4), ("N14WreckSportscar", "h", 3),
          ("N14WreckVan", "h", 4), ("N14WreckTractor", "h", 1), ("N14WreckForklift", "h", 1),
          ("N14VehicleCarWreck", "v", 3)]
VERTIBIRDS = ["N14VehicleVertibirdWreck", "N14VehicleVertibirdNCRWreck", "N14VehicleVertibirdEnclaveWreck",
              "N14VehicleVertibirdBoSWreck", "N14VehicleVertibirdVaultTecWreck", "N14VehicleVertibird509thWreck"]

RUBBLE = "N14DecorFloorBrickrubble"
GLASS = ["N14DecorFloorGlass%d" % i for i in range(1, 7)]
SKELETONS = [("N14DecorFloorSkeleton", 3), ("N14DecorFloorSkeletonOver", 1)]
TRASHBAGS = ["N14DecorFloorTrashbags%d" % i for i in range(1, 7)]
PAPERS = ["N14DecorFloorPaper", "N14DecorFloorPaper1", "N14DecorFloorPaper2", "N14DecorFloorPaper3"]
JUNK = ["N14DecorFloorScrapwood", "N14DecorFloorCardboard", "N14DecorFloorPallet", "N14DecorFloorBrickStack"]
BARRELS = ["N14YellowBarrel", "NCDecorFloorBarrelsFlam", "NCDecorFloorBarrelAlt", "NCDecorFloorBarrelsGrey1",
           "NCDecorFloorBarrelsRedDuo", "NCDecorFloorBarrelToxic"]
GRAVES = ["NCDecorFloorGrave1", "NCDecorFloorGrave2", "NCDecorFloorGrave3"]

# ---------------------------------------------------------------- loot
# Weapon spawner pieces, the tier number goes into the middle of the id
# light stuff only, used near the station so nobody gets a minigun on spawn
LIGHT_CATS = [("GunsBulletPistol", 18), ("GunsBulletRevolver", 12), ("GunsBulletSMG", 12),
              ("GunsBulletShotgun", 14), ("GunsBulletRifleSemi", 10), ("GunsBulletRifleAuto", 4),
              ("ThrowablesExplosive", 4), ("MeleeAll", 16)]
WEAPON_CATS = [("GunsBulletPistol", 14), ("GunsBulletRevolver", 10), ("GunsBulletSMG", 10),
               ("GunsBulletShotgun", 12), ("GunsBulletRifleAuto", 8), ("GunsBulletRifleSemi", 10),
               ("GunsBulletRifle", 6), ("GunsBulletLMG", 3), ("GunsBulletHeavy", 2),
               ("GunsEnergyAll", 6), ("ThrowablesExplosive", 6), ("GunsExplosiveSmallArm", 3),
               ("MeleeAll", 10)]
HEAVY_CATS = [("GunsBulletLMG", 4), ("GunsBulletHeavy", 3), ("GunsExplosiveHeavy", 3), ("GunsBulletRifleAuto", 4)]
# tier mix by ring, near the station is tier 1 and 2 only, the outer ring is where the good stuff sits
TIERS_NEAR = [(1, 60), (2, 40)]
TIERS_MID = [(1, 40), (2, 60)]
TIERS_FAR = [(2, 35), (3, 45), (4, 20)]
TIERS_FAR_INSIDE = [(2, 25), (3, 50), (4, 25)]
NEAR_R = 36          # tiles from the middle, just past the station apron
FAR_R = 45           # outer ring starts here
AMMO_BOXES = [("N14AmmoBox10mm", 10), ("N14AmmoBox9mm", 10), ("N14AmmoBox556", 8), ("N14AmmoBox762", 5),
              ("N14AmmoBox12gauge", 9), ("N14AmmoBox45", 6), ("N14AmmoBox308", 4), ("N14AmmoBox357", 6),
              ("N14AmmoBox44Magnum", 4), ("N14AmmoBox22lr", 5), ("N14AmmoBox5mm", 2), ("N14AmmoBox50", 1)]
MED_SPAWNERS = [("M14MedsTier1Spawner_Single_Common", 35), ("M14MedsTier1Spawner_Single_CommonPlus", 25),
                ("M14MedsTier1Spawner_Single_UncommonAntiRad", 10), ("M14MedsTier1Spawner_Single_DrugsUncommon", 15),
                ("M14MedsTier1Spawner_Single_DrugsRare", 5), ("N14SpawnerRandomMedical", 10)]
ARMOR_ITEMS = [("N14ClothingOuterLeatherArmor", 8), ("N14ClothingOuterMetalArmor", 6), ("N14ClothingOuterPoliceVest", 6),
               ("N14ClothingOuterCombatRusted", 6), ("N14ClothingOuterRaiderCombat1", 5),
               ("N14ClothingOuterRaiderCombat2", 5), ("N14ClothingOuterCombatArmor", 5),
               ("N14ClothingOuterCombatArmorMK2", 2), ("N14ClothingHeadHatCombatHelmetCargo", 8),
               ("N14ClothingHeadHatBaseHelmetmarine", 5), ("N14ClothingHeadHatCombatHelmetMK2Cargo", 2)]


def pick(rng, weighted):
    total = sum(w for _, w in weighted)
    r = rng.random() * total
    for item, w in weighted:
        r -= w
        if r <= 0:
            return item
    return weighted[-1][0]


def build(canvas, rng, args):
    zones = canvas.zones
    roads = sorted(zones.get("roads") or ())
    road_set = set(roads)
    lots = list(zones.get("lots") or ())
    parks = list(zones.get("parks") or ())
    interiors = sorted(zones.get("interiors") or ())
    interior_set = set(interiors)

    MARGIN = 10                                  # stay off the very edge of the map
    xmin, xmax = canvas.X0 + MARGIN, canvas.X0 + canvas.W - 1 - MARGIN
    ymin, ymax = canvas.Y0 + MARGIN, canvas.Y0 + canvas.H - 1 - MARGIN

    # everything scales with the canvas area, the old numbers were tuned for 512 by 512
    area_scale = (canvas.W * canvas.H) / float(512 * 512)

    def sc(n, lo=1):
        return max(lo, int(round(n * area_scale)))

    def dist(x, y):
        return math.hypot(x, y)

    used = set()                                 # tiles that already got one of our entities
    stats = {"craters": 0, "wrecks": 0, "vertibirds": 0, "checkpoints": 0, "pillboxes": 0,
             "emplacements": 0, "frontlines": 0, "loot": {}, "tiers": {}, "decals": {}}

    # ---------------------------------------------------------- small helpers
    def free(x, y):
        return xmin <= x <= xmax and ymin <= y <= ymax and canvas.is_free(x, y) and (x, y) not in used \
            and canvas.tile(x, y) not in (None, "Space")

    def put(proto, x, y, rot=0.0, solid=False):
        if not free(x, y):
            return False
        canvas.add(proto, x, y, rot=rot, solid=solid)
        used.add((x, y))
        return True

    def dgroup(did):
        if did in BURNT_DECALS: return "burnt"
        if did in CRATER_DECALS: return "crater"
        if did in DIRT_DECALS: return "dirt"
        if did in GRIME_DECALS: return "grime"
        if did in DUST_DECALS: return "dust"
        if did in DROUGHT_DECALS: return "drought"
        if did in FLORA_DECALS: return "flora"
        if did in BLOOD_DECALS or did in BLOOD_MINOR: return "blood"
        return "other"

    def decal(did, x, y, color="#FFFFFFFF", angle=0.0, jitter=False):
        if jitter:
            x += rng.random() * 0.5
            y += rng.random() * 0.5
        fx, fy = int(math.floor(x)), int(math.floor(y))
        if canvas.in_bounds(fx, fy) and (fx, fy) not in canvas.reserved:
            canvas.decal(did, x, y, color, angle)
            g = dgroup(did)
            stats["decals"][g] = stats["decals"].get(g, 0) + 1

    def spin():
        return round(rng.uniform(0, 6.28), 3)

    def burnt(x, y, strong=False):
        a = rng.randint(0x50, 0x80) if strong else rng.randint(0x30, 0x70)
        decal(rng.choice(BURNT_DECALS), x, y, "#000000%02X" % a, spin(), jitter=True)

    def blood(x, y):
        if rng.random() < 0.6:
            decal(rng.choice(BLOOD_DECALS), x, y, "#7A0A0AD8", spin(), jitter=True)
        else:
            decal(rng.choice(BLOOD_MINOR), x, y, "#8A1010C8", spin(), jitter=True)

    def skeleton(x, y):
        put(pick(rng, SKELETONS), x, y, rot=spin())
        if rng.random() < 0.5:
            blood(x, y)

    # Weighted pick of open ground tiles in lots and parks, random points inside the rects
    rects = [(r, (r[2] - r[0] + 1) * (r[3] - r[1] + 1)) for r in lots + parks]
    rect_total = sum(a for _, a in rects)

    def open_point():
        if rect_total > 0:
            t = rng.random() * rect_total
            for r, a in rects:
                t -= a
                if t <= 0:
                    return rng.randint(r[0], r[2]), rng.randint(r[1], r[3])
            r = rects[-1][0]
            return rng.randint(r[0], r[2]), rng.randint(r[1], r[3])
        return rng.randint(xmin, xmax), rng.randint(ymin, ymax)

    def outdoor_open():
        for _ in range(40):
            x, y = open_point()
            if free(x, y) and (x, y) not in interior_set:
                return x, y
        return None

    def road_point():
        if not roads:
            return outdoor_open()
        for _ in range(40):
            x, y = rng.choice(roads)
            if free(x, y):
                return x, y
        return None

    def outdoor_any():
        return road_point() if rng.random() < 0.55 else outdoor_open()

    def outer_any():
        """Like outdoor_any but leans on the outer ring, where the strongpoints belong."""
        p = None
        for _ in range(25):
            p = outdoor_any()
            if p and dist(p[0], p[1]) >= FAR_R:
                return p
        return p

    def outer_open():
        p = None
        for _ in range(25):
            p = outdoor_open()
            if p and dist(p[0], p[1]) >= FAR_R:
                return p
        return p

    def inside_point():
        if not interiors:
            return None
        for _ in range(40):
            x, y = rng.choice(interiors)
            if free(x, y):
                return x, y
        return None

    def repeat(count, picker, action):
        done = 0
        tries = 0
        while done < count and tries < count * 6:
            tries += 1
            p = picker()
            if p is None:
                continue
            action(p[0], p[1])
            done += 1

    def road_axis(x, y):
        """h when the road runs sideways along x, v when it runs up and down."""
        hrun = sum((x + d, y) in road_set for d in (-4, -3, -2, -1, 1, 2, 3, 4))
        vrun = sum((x, y + d) in road_set for d in (-4, -3, -2, -1, 1, 2, 3, 4))
        return "h" if hrun >= vrun else "v"

    # ---------------------------------------------------------- loot picking, used by several parts below
    loot_cells = {}

    def too_close(x, y, gap):
        cx, cy = x // 4, y // 4
        for ax in (-1, 0, 1):
            for ay in (-1, 0, 1):
                for (ox, oy) in loot_cells.get((cx + ax, cy + ay), ()):
                    if abs(ox - x) < gap and abs(oy - y) < gap:
                        return True
        return False

    def note(x, y):
        loot_cells.setdefault((x // 4, y // 4), []).append((x, y))

    def ring_of(x, y):
        d = dist(x, y)
        return "near" if d < NEAR_R else ("mid" if d < FAR_R else "far")

    def count_loot(proto, kind, ring, tier=None):
        stats["loot"][proto] = stats["loot"].get(proto, 0) + 1
        key = (ring, "t%d" % tier if tier else kind)
        stats["tiers"][key] = stats["tiers"].get(key, 0) + 1

    def spawn_loot(x, y, inside, forced=None):
        ring = ring_of(x, y)
        r = rng.random()
        # the near ring leans on weapons and meds so everybody can arm up and patch up fast
        if ring == "near":
            cuts = (0.45, 0.65, 0.90)
        else:
            cuts = (0.40, 0.62, 0.85) if inside else (0.42, 0.68, 0.90)
        if forced:
            kind = forced
        elif r < cuts[0]:
            kind = "weapon"
        elif r < cuts[1]:
            kind = "ammo"
        elif r < cuts[2]:
            kind = "medical"
        else:
            kind = "armor"
        tier = None
        if kind == "weapon":
            if ring == "near":
                tier = pick(rng, TIERS_NEAR)
            elif ring == "mid":
                tier = pick(rng, TIERS_MID)
            else:
                tier = pick(rng, TIERS_FAR_INSIDE if inside else TIERS_FAR)
            cats = LIGHT_CATS if ring != "far" else WEAPON_CATS
            proto = "M14Tier%dWeaponSpawner_Single_%s" % (tier, pick(rng, cats))
        elif kind == "ammo":
            proto = pick(rng, AMMO_BOXES)
        elif kind == "medical":
            proto = pick(rng, MED_SPAWNERS)
        else:
            proto = pick(rng, ARMOR_ITEMS if ring != "near" else ARMOR_ITEMS[:5] + ARMOR_ITEMS[8:10])
        if put(proto, x, y):
            count_loot(proto, kind, ring, tier)
            note(x, y)
            return True
        return False

    # ================================================================== 1. craters
    for t in (TILE_RUBBLE,):
        canvas.register_tile(t, 4)
    canvas.register_tile(TILE_SCORCH, 15)
    canvas.preview_colors.setdefault(TILE_SCORCH, (58, 52, 50))
    canvas.preview_colors.setdefault(TILE_RUBBLE, (110, 96, 84))

    def crater(cx, cy, R, strength):
        """strength 1 shell, 2 medium, 3 huge. Scorches tiles, burns decals, throws rubble, breaks walls."""
        reach = int(R * 1.5) + 1
        for dy in range(-reach, reach + 1):
            for dx in range(-reach, reach + 1):
                x, y = cx + dx, cy + dy
                if not (xmin <= x <= xmax and ymin <= y <= ymax) or (x, y) in canvas.reserved:
                    continue
                d = math.hypot(dx, dy) + rng.random() * 0.35 * R
                if d > R * 1.5:
                    continue
                indoors = (x, y) in interior_set
                if (x, y) in canvas.solid:
                    # blast eats walls near the middle, leaving holes in the buildings
                    if strength >= 2 and d < R * 0.95 and rng.random() < 0.8:
                        canvas.remove_at(x, y)
                    elif strength == 1 and d < R * 0.9 and rng.random() < 0.5:
                        canvas.remove_at(x, y)
                    continue
                if canvas.tile(x, y) in (None, "Space"):
                    continue
                if d <= R and not indoors:
                    if d < R * 0.6:
                        canvas.set_tile(x, y, TILE_SCORCH)
                    elif rng.random() < 0.7:
                        canvas.set_tile(x, y, TILE_RUBBLE)
                    else:
                        canvas.set_tile(x, y, TILE_SCORCH)
                if d <= R * 0.75 and rng.random() < (0.45 if strength == 3 else 0.3):
                    decal(rng.choice(CRATER_DECALS), x, y, "#3A2A1A%02X" % rng.randint(0x88, 0x98))
                if d <= R * 1.4 and rng.random() < 0.28:
                    burnt(x, y, strong=d < R * 0.6)
                if R * 0.7 <= d <= R * 1.3 and rng.random() < 0.14 and (x, y) not in used:
                    put(RUBBLE if rng.random() < 0.7 else rng.choice(GLASS), x, y)
                elif d < R * 0.7 and strength >= 2 and rng.random() < 0.02:
                    skeleton(x, y)
                if d <= R * 1.1 and rng.random() < 0.05:
                    decal(rng.choice(DIRT_DECALS), x, y, "#FFFFFF%02X" % rng.randint(0x20, 0x60), spin())

    def crater_spot(R):
        for _ in range(60):
            if rng.random() < 0.6 and roads:
                x, y = rng.choice(roads)
            else:
                x, y = open_point()
            if not (xmin + R <= x <= xmax - R and ymin + R <= y <= ymax - R):
                continue
            # keep the whole bowl off the station
            bad = False
            for ax in (-R, 0, R):
                for ay in (-R, 0, R):
                    if (x + ax, y + ay) in canvas.reserved:
                        bad = True
            if not bad:
                return x, y
        return None

    for count, lo, hi, strength in ((sc(14), 7, 11, 3), (sc(70, 4), 3, 6, 2), (sc(260, 12), 1, 3, 1)):
        for _ in range(count):
            R = rng.randint(lo, hi)
            spot = crater_spot(R)
            if spot:
                crater(spot[0], spot[1], R, strength)
                stats["craters"] += 1

    # ================================================================== 2. wrecks
    def car_cells(x, y, axis):
        if axis == "h":
            return [(x - 1, y), (x, y), (x + 1, y)]
        return [(x, y - 1), (x, y), (x, y + 1)]

    def place_wreck(x, y):
        proto, base_axis, _w = pick(rng, [((p, a, w), w) for p, a, w in WRECKS])
        want = road_axis(x, y) if (x, y) in road_set else rng.choice("hv")
        if rng.random() < 0.18:                          # some sit crooked across the road
            want = "v" if want == "h" else "h"
        cells = car_cells(x, y, want)
        if not all(free(cx, cy) for cx, cy in cells):
            return False
        if want == base_axis:
            rot = rng.choice((0.0, math.pi))
        else:
            rot = rng.choice((math.pi / 2, 3 * math.pi / 2))
        canvas.add(proto, x, y, rot=rot, solid=True)
        for c in cells:
            used.add(c)
            canvas.solid.setdefault(c, proto)
        for _ in range(rng.randint(1, 3)):
            burnt(x + rng.randint(-1, 1), y + rng.randint(-1, 1), strong=True)
        if rng.random() < 0.25:
            blood(x, y)
        if rng.random() < 0.1:
            skeleton(x, y + 1 if want == "h" else y)
        if rng.random() < 0.12:
            put(BURNING_BARREL, x + (2 if want == "h" else 1), y, solid=True)
        return True

    got = 0
    tries = 0
    while got < sc(150, 12) and tries < 900:
        tries += 1
        p = road_point() if rng.random() < 0.8 else outdoor_open()
        if p and place_wreck(p[0], p[1]):
            got += 1
    stats["wrecks"] = got

    # ================================================================== 2b. landmarks
    # The city leaves four big open landmarks on the diagonals. Left bare they are dead flat fields,
    # so give each one its own look and enough cover that a fight there is worth having.
    def spots_in(rect, n):
        x0, y0, x1, y1 = rect
        out = []
        for _ in range(n * 6):
            if len(out) >= n:
                break
            x, y = rng.randint(x0 + 1, x1 - 1), rng.randint(y0 + 1, y1 - 1)
            if free(x, y):
                out.append((x, y))
        return out

    def sandbag_nest(cx, cy):
        # a little ring of sandbags with a gap on one side to get in
        gap = rng.choice([(0, 2), (0, -2), (2, 0), (-2, 0)])
        for dx in range(-2, 3):
            for dy in range(-2, 3):
                if max(abs(dx), abs(dy)) == 2 and (dx, dy) != gap and rng.random() < 0.8:
                    put(SANDBAG, cx + dx, cy + dy, solid=True)

    landmark_props = 0
    for name, rect in canvas.zones.get("landmarks", []):
        x0, y0, x1, y1 = rect
        cx, cy = (x0 + x1) // 2, (y0 + y1) // 2
        area = max(1, (x1 - x0 + 1) * (y1 - y0 + 1))
        if name == "plaza":
            # one big shell hit the middle, sandbag nests and wrecked benches round it
            crater(cx, cy, max(3, min(x1 - x0, y1 - y0) // 6), 2)
            for x, y in spots_in(rect, max(3, area // 260)):
                sandbag_nest(x, y)
            for x, y in spots_in(rect, area // 40):
                landmark_props += put(rng.choice([RUBBLE, RUBBLE, "N14JunkBench"] + JUNK), x, y,
                                      rot=rng.choice((0.0, math.pi / 2, math.pi, 3 * math.pi / 2)))
            for x, y in spots_in(rect, area // 120):
                landmark_props += put(rng.choice(HARD_BARRICADES + TANKTRAPS), x, y, solid=True)
        elif name == "parking":
            # rows of burned out cars with gaps to run through
            for row in range(y0 + 2, y1 - 1, 4):
                for col in range(x0 + 2, x1 - 1, 4):
                    if rng.random() < 0.6:
                        landmark_props += place_wreck(col, row)
            for x, y in spots_in(rect, area // 90):
                landmark_props += put(rng.choice(TRASHBAGS + BARRELS), x, y)
        elif name == "rubble_field":
            # flattened block, broken wall stumps and rebar sticking out of the rubble
            for x, y in spots_in(rect, area // 22):
                landmark_props += put(rng.choice(["N14WallRuins", "N14WallRuins", "N14WallRebar", RUBBLE, RUBBLE]),
                                      x, y, solid=False)
            for x, y in spots_in(rect, max(2, area // 300)):
                landmark_props += put("N14WallConcreteHalf", x, y, solid=True)
        elif name == "crater_park":
            # an old park that got shelled flat, overlapping craters and dead trees
            for _ in range(max(2, area // 350)):
                R = rng.randint(3, 6)
                crater(rng.randint(x0 + R, max(x0 + R, x1 - R)), rng.randint(y0 + R, max(y0 + R, y1 - R)), R, 2)
            for x, y in spots_in(rect, max(4, area // 70)):
                landmark_props += put(rng.choice(["N14FloraTreeDead1", "N14FloraTreeDead2", "N14FloraTreeBald"]),
                                      x, y, solid=True)
    stats["landmark props"] = landmark_props

    # crashed vertibirds out in the open, they drew a long smoky streak with a crater under them
    for _ in range(sc(7, 2)):
        for _try in range(60):
            p = outdoor_open() if _try > 30 else outer_open()
            if not p:
                continue
            x, y = p
            area = [(x + dx, y + dy) for dx in range(-3, 4) for dy in range(-1, 4)]
            if not all(free(ax, ay) and (ax, ay) not in road_set for ax, ay in area):
                continue
            proto = rng.choice(VERTIBIRDS)
            canvas.add(proto, x, y, solid=True)
            for dx in range(-1, 2):
                canvas.solid.setdefault((x + dx, y), proto)
                used.add((x + dx, y))
            for ax, ay in area:
                used.add((ax, ay))
                if rng.random() < 0.55:
                    burnt(ax, ay, strong=True)
            for _k in range(rng.randint(2, 4)):
                bx, by = x + rng.randint(-3, 3), y + rng.randint(-1, 3)
                put(rng.choice([RUBBLE, rng.choice(GLASS)]), bx, by)
            for _k in range(2):
                spot = (x + rng.randint(-3, 3), y + rng.randint(1, 3))
                if ring_of(x, y) == "far":
                    proto = "M14Tier%dWeaponSpawner_Single_" % pick(rng, [(3, 70), (4, 30)]) + pick(rng, HEAVY_CATS)
                else:
                    proto = "M14Tier2WeaponSpawner_Single_" + pick(rng, LIGHT_CATS)
                if put(proto, spot[0], spot[1]):
                    count_loot(proto, "weapon", ring_of(x, y), int(proto[7]))
            skeleton(x + 2, y + 1)
            stats["vertibirds"] += 1
            break

    # ================================================================== 3. barricades
    def loot_here(x, y, inside=False, heavy=False):
        ring = ring_of(x, y)
        if ring == "far":
            # strongpoints in the outer ring hold the best guns
            tier = pick(rng, [(3, 55), (4, 30), (2, 15)] if heavy else [(3, 60), (4, 25), (2, 15)])
            proto = "M14Tier%dWeaponSpawner_Single_" % tier + pick(rng, HEAVY_CATS if heavy else WEAPON_CATS)
            if put(proto, x, y):
                count_loot(proto, "weapon", ring, tier)
                note(x, y)
                return True
            return False
        # closer to the station a strongpoint only holds light stuff
        return spawn_loot(x, y, inside, forced="weapon" if rng.random() < 0.6 else None)

    def checkpoint(x, y):
        axis = road_axis(x, y)
        if axis == "h":
            step, side = (0, 1), (1, 0)       # road runs along x, so the wall of bags runs along y
        else:
            step, side = (1, 0), (0, 1)
        cells = [(x, y)]
        for sgn in (-1, 1):
            for k in range(1, 9):
                c = (x + sgn * k * step[0], y + sgn * k * step[1])
                if c in road_set or not roads:
                    cells.append(c)
                else:
                    break
        cells.sort()
        if len(cells) < 3:
            return False
        rot = 0.0 if axis == "v" else math.pi / 2
        gaps = set(rng.sample(range(len(cells)), min(len(cells) - 1, rng.choice((1, 1, 2)))))
        front = rng.choice((-1, 1))
        placed = 0
        for i, c in enumerate(cells):
            if i in gaps:
                continue
            if i == 0 or i == len(cells) - 1 or rng.random() < 0.15:
                ok = put(rng.choice(TANKTRAPS), c[0], c[1], rot, solid=True)
            else:
                ok = put(SANDBAG, c[0], c[1], rot, solid=True)
            placed += ok
            # a second ragged row of razor wire out in front
            wx, wy = c[0] + front * 2 * side[0], c[1] + front * 2 * side[1]
            if ok and rng.random() < 0.7:
                put(RAZORWIRE, wx, wy, rot, solid=True)
            if ok and rng.random() < 0.3:
                burnt(c[0] + front * side[0], c[1] + front * side[1])
        if placed < 2:
            return False
        mid = cells[len(cells) // 2]
        bx, by = mid[0] - front * 2 * side[0], mid[1] - front * 2 * side[1]
        put(BURNING_BARREL, bx, by, solid=True)
        for k in range(rng.randint(2, 4)):
            lx = mid[0] - front * side[0] * rng.randint(1, 3) + step[0] * rng.randint(-3, 3)
            ly = mid[1] - front * side[1] * rng.randint(1, 3) + step[1] * rng.randint(-3, 3)
            if k < 2:
                loot_here(lx, ly)
            else:
                skeleton(lx, ly)
        for _ in range(rng.randint(2, 5)):
            blood(mid[0] + rng.randint(-4, 4), mid[1] + rng.randint(-4, 4))
        return True

    got = 0
    tries = 0
    while got < sc(45, 4) and tries < 400:
        tries += 1
        p = road_point()
        if p and checkpoint(p[0], p[1]):
            got += 1
    stats["checkpoints"] = got

    def pillbox(x, y):
        ring = [(x + dx, y + dy) for dx in (-1, 0, 1) for dy in (-1, 0, 1) if (dx, dy) != (0, 0)]
        if not all(free(cx, cy) for cx, cy in ring) or not free(x, y):
            return False
        gap = rng.choice([(0, 1), (0, -1), (1, 0), (-1, 0)])
        gap_cell = (x + gap[0], y + gap[1])
        for c in ring:
            if c == gap_cell:
                continue
            put(SANDBAG if rng.random() < 0.85 else rng.choice(HARD_BARRICADES), c[0], c[1],
                0.0 if c[1] != y else math.pi / 2, solid=True)
        loot_here(x, y, heavy=rng.random() < 0.3)
        if rng.random() < 0.6:
            skeleton(gap_cell[0] + gap[0], gap_cell[1] + gap[1])
        burnt(x, y)
        return True

    got = 0
    tries = 0
    while got < sc(70, 6) and tries < 500:
        tries += 1
        p = outer_any() if rng.random() < 0.6 else outdoor_any()
        if p and pillbox(p[0], p[1]):
            got += 1
    stats["pillboxes"] = got

    def emplacement(x, y):
        ring = [(x + dx, y + dy) for dx in range(-2, 3) for dy in range(-2, 3) if max(abs(dx), abs(dy)) == 2]
        inner = [(x + dx, y + dy) for dx in range(-1, 2) for dy in range(-1, 2)]
        if not all(free(cx, cy) for cx, cy in ring + inner):
            return False
        gap_side = rng.choice([(0, 2), (0, -2), (2, 0), (-2, 0)])
        for c in ring:
            rx, ry = c[0] - x, c[1] - y
            in_gap = (abs(rx - gap_side[0]) <= (0 if gap_side[0] else 1) and abs(ry - gap_side[1]) <= (0 if gap_side[1] else 1))
            if in_gap:
                continue
            put(SANDBAG if rng.random() < 0.8 else rng.choice(HARD_BARRICADES), c[0], c[1],
                0.0 if abs(ry) == 2 else math.pi / 2, solid=True)
        # the gun spot, heavy gun loot in the middle with ammo and a dead crew around it
        loot_here(x, y, heavy=True)
        put(pick(rng, AMMO_BOXES), x - 1, y)
        put(pick(rng, AMMO_BOXES), x + 1, y + 1)
        put(rng.choice(BARRELS), x - 1, y + 1, solid=True)
        skeleton(x + 1, y - 1)
        if rng.random() < 0.6:
            skeleton(x, y + 1)
        for c in inner:
            if rng.random() < 0.6:
                burnt(c[0], c[1], strong=True)
        for _ in range(3):
            blood(x + rng.randint(-2, 2), y + rng.randint(-2, 2))
        return True

    got = 0
    tries = 0
    while got < sc(26, 3) and tries < 400:
        tries += 1
        p = outer_any()
        if p and emplacement(p[0], p[1]):
            got += 1
    stats["emplacements"] = got

    def frontline(x, y):
        axis = rng.choice("hv")
        length = rng.randint(max(12, canvas.W // 16), max(20, canvas.W // 8))
        dx, dy = (1, 0) if axis == "h" else (0, 1)
        px, py = -dy, dx
        rot = 0.0 if axis == "h" else math.pi / 2
        placed = 0
        wobble = 0
        for i in range(length):
            if rng.random() < 0.08:
                wobble += rng.choice((-1, 1))
            cx = x + dx * i + px * wobble
            cy = y + dy * i + py * wobble
            if (cx, cy) in interior_set:
                continue
            r = rng.random()
            if r < 0.72:
                placed += put(SANDBAG, cx, cy, rot, solid=True)
            elif r < 0.80:
                placed += put(rng.choice(TANKTRAPS), cx, cy, rot, solid=True)
            elif r < 0.86:
                placed += put(WOOD_BARRICADE, cx, cy, rot, solid=True)
            # r above that leaves a gap so people can still cross
            if rng.random() < 0.55:
                put(RAZORWIRE, cx + 3 * px, cy + 3 * py, rot, solid=True)
            if rng.random() < 0.03:
                loot_here(cx - 2 * px, cy - 2 * py)
            if rng.random() < 0.03:
                skeleton(cx - px, cy - py)
            if rng.random() < 0.015:
                put(BURNING_BARREL, cx - 2 * px, cy - 2 * py, solid=True)
            if rng.random() < 0.1:
                burnt(cx - px, cy - py)
        return placed > 8

    got = 0
    tries = 0
    while got < sc(12, 2) and tries < 80:
        tries += 1
        p = outdoor_any()
        if p and frontline(p[0], p[1]):
            got += 1
    stats["frontlines"] = got

    # loose barricade clutter in the streets, wrecked cover left from running fights
    def clutter(x, y):
        proto = rng.choice([WOOD_BARRICADE, WOOD_BARRICADE] + HARD_BARRICADES)
        for _ in range(rng.randint(1, 3)):
            put(proto, x + rng.randint(-1, 1), y + rng.randint(-1, 1), rng.choice((0.0, math.pi / 2)), solid=True)
    repeat(sc(110, 8), road_point, clutter)

    # ================================================================== 4. debris
    def rubble_pile(x, y):
        put(RUBBLE, x, y)
        if rng.random() < 0.4:
            burnt(x, y)

    def glass_bit(x, y):
        put(rng.choice(GLASS), x, y)

    def trash_bag(x, y):
        put(rng.choice(TRASHBAGS), x, y)

    def junk(x, y):
        put(rng.choice(JUNK + PAPERS), x, y)

    def barrel(x, y):
        if rng.random() < 0.4:
            put(BURNING_BARREL, x, y, solid=True)
        else:
            put(rng.choice(BARRELS), x, y, rot=0.0, solid=True)
        burnt(x, y)

    def body(x, y):
        skeleton(x, y)
        if rng.random() < 0.3:
            decal(rng.choice(BONE_DECALS), x, y, jitter=True)

    # streets
    repeat(sc(750), road_point, rubble_pile)
    repeat(sc(480), road_point, glass_bit)
    repeat(sc(260), road_point, trash_bag)
    repeat(sc(420), road_point, body)
    repeat(sc(260), road_point, barrel)
    repeat(sc(300), road_point, junk)
    # open ground between the buildings
    repeat(sc(400), outdoor_open, rubble_pile)
    repeat(sc(180), outdoor_open, body)
    repeat(sc(120), outdoor_open, barrel)
    repeat(sc(200), outdoor_open, glass_bit)
    # inside the ruins
    repeat(sc(600), inside_point, rubble_pile)
    repeat(sc(520), inside_point, glass_bit)
    repeat(sc(160), inside_point, trash_bag)
    repeat(sc(360), inside_point, body)
    repeat(sc(200), inside_point, junk)

    # graves, a few little rows where the dead got buried between fights
    for _ in range(sc(14, 1)):
        p = outdoor_open()
        if not p:
            continue
        gx, gy = p
        rows = rng.randint(1, 2)
        cols = rng.randint(3, 6)
        for rr in range(rows):
            for cc in range(cols):
                put(rng.choice(GRAVES), gx + cc * 2, gy + rr * 2, solid=True)

    # ground marks. These come in clusters, pick a centre then throw 3 to 8 marks within 3 to 6 tiles
    area_tiles = canvas.W * canvas.H

    def spot_ok(x, y):
        return xmin <= x <= xmax and ymin <= y <= ymax and (x, y) not in canvas.reserved \
            and canvas.tile(x, y) not in (None, "Space")

    def cluster(centre, mark):
        cx, cy = centre
        radius = rng.uniform(3, 6)
        for _ in range(rng.randint(3, 8)):
            a = rng.uniform(0, 6.2832)
            r = radius * math.sqrt(rng.random())
            x, y = int(round(cx + math.cos(a) * r)), int(round(cy + math.sin(a) * r))
            if spot_ok(x, y):
                mark(x, y)

    def any_road(): return rng.choice(roads) if roads else outdoor_open()
    def any_open():
        x, y = open_point()
        return (x, y) if xmin <= x <= xmax and ymin <= y <= ymax else None
    def any_inside(): return rng.choice(interiors) if interiors else None

    def any_ground():
        for _ in range(20):
            x, y = rng.randint(xmin, xmax), rng.randint(ymin, ymax)
            if spot_ok(x, y):
                return x, y
        return None

    def centres_for(per100, picker):
        # per100 is marks per 100 tiles of map, about 5.5 marks land in each cluster
        n = int(area_tiles / 100.0 * per100 / 5.5)
        for _ in range(n):
            p = picker()
            if p:
                yield p

    def dirt_mark(x, y):
        decal(rng.choice(DIRT_DECALS), x, y, "#FFFFFF%02X" % rng.randint(0x20, 0x60), spin(), jitter=True)

    def grime_mark(x, y):
        # these two are station art so they only get a faint brown tint
        decal(rng.choice(GRIME_DECALS), x, y, "#4A3A2540", spin(), jitter=True)

    def pickers():
        # mix of road, open ground and inside floors
        r = rng.random()
        if r < 0.40:
            return any_road
        if r < 0.70:
            return any_open
        return any_inside

    for per100, mark in ((3.0, lambda x, y: burnt(x, y)), (1.4, blood), (2.5, dirt_mark), (0.5, grime_mark)):
        for p in centres_for(per100, any_ground):
            # nudge the centre toward roads, open ground or inside floors so clusters follow the city
            q = pickers()()
            cluster(q if q else p, mark)

    # faint dust layer like Wendover has, about 15 per 100 tiles, sandy tint, barely there
    def dust_mark(x, y):
        a = rng.randint(0x0C, 0x19)
        ang = round(rng.randint(0, 31) * 0.19635, 3)
        decal(rng.choice(DUST_DECALS), x, y, "#836A2F%02X" % a, ang, jitter=True)

    for _ in range(int(area_tiles / 100.0 * 15)):
        p = any_ground()
        if p:
            dust_mark(p[0], p[1])

    # dry cracked ground and scrub out in the open
    def drought_mark(x, y):
        ang = round(rng.randint(0, 31) * 0.19635, 3)
        decal(rng.choice(DROUGHT_DECALS), x, y, "#FFFFFF%02X" % rng.randint(0x30, 0x70), ang, jitter=True)

    def flora_mark(x, y):
        ang = round(rng.randint(0, 31) * 0.19635, 3)
        decal(rng.choice(FLORA_DECALS), x, y, "#FFFFFFFF", ang, jitter=True)

    for per100, mark in ((3.0, drought_mark), (1.2, flora_mark)):
        for _ in range(int(area_tiles / 100.0 * per100)):
            p = outdoor_open()
            if p and p not in road_set and p not in interior_set and spot_ok(p[0], p[1]):
                mark(p[0], p[1])

    # a few streaks of blood that lead to bodies, drag marks
    for _ in range(sc(90, 6)):
        p = any_road() if rng.random() < 0.6 else any_open()
        if not p:
            continue
        x, y = p
        sx, sy = rng.choice([(1, 0), (0, 1), (-1, 0), (0, -1)])
        for k in range(rng.randint(3, 8)):
            blood(x + sx * k, y + sy * k)

    # ================================================================== 5. loot
    # about 1 spawner per 85 walkable tiles over the whole map, strongpoints above already count
    walkable_in = walkable_out = 0
    near_free = 0
    for yy in range(ymin, ymax + 1):
        for xx in range(xmin, xmax + 1):
            if (xx, yy) in canvas.reserved or (xx, yy) in canvas.solid or canvas.tile(xx, yy) in (None, "Space"):
                continue
            if (xx, yy) in interior_set:
                walkable_in += 1
            else:
                walkable_out += 1
            if dist(xx, yy) < NEAR_R:
                near_free += 1
    target = (walkable_in + walkable_out) // 85
    already = sum(stats["loot"].values())

    def fill(count, picker, gap, inside, forced=None, ring=None):
        placed = 0
        tries = 0
        while placed < count and tries < count * 40 + 200:
            tries += 1
            p = picker()
            if p is None:
                continue
            if ring and ring_of(p[0], p[1]) != ring:
                continue
            if too_close(p[0], p[1], gap):
                continue
            if spawn_loot(p[0], p[1], inside, forced):
                placed += 1
        return placed

    # starter ring first, weapons and meds just outside the station so nobody is stuck unarmed
    near_goal = max(10, near_free // 35)
    near_w = fill(int(near_goal * 0.5), outdoor_any, 4, False, "weapon", "near")
    near_m = fill(int(near_goal * 0.3), outdoor_any, 4, False, "medical", "near")
    fill(near_goal - near_w - near_m, outdoor_any, 4, False, None, "near")
    stats["loot_near"] = near_goal

    left = max(0, target - sum(stats["loot"].values()))
    in_share = walkable_in / float(max(1, walkable_in + walkable_out))
    stats["loot_inside"] = fill(int(left * max(0.35, min(0.6, in_share * 1.6))), inside_point, 4, True)
    left = max(0, target - sum(stats["loot"].values()))
    stats["loot_outside"] = fill(left, outdoor_any, 6, False)

    # quick summary so the runner log shows what this part did
    total_loot = sum(stats["loot"].values())
    print("  war props  craters %d, wrecks %d, vertibirds %d, checkpoints %d, pillboxes %d, "
          "emplacements %d, frontlines %d" % (
              stats["craters"], stats["wrecks"], stats["vertibirds"], stats["checkpoints"], stats["pillboxes"],
              stats["emplacements"], stats["frontlines"]))
    print("  war props  loot spots %d (target %d, %d random inside, %d random outside)" % (
        total_loot, target, stats["loot_inside"], stats["loot_outside"]))
    for ring in ("near", "mid", "far"):
        row = ", ".join("%s %d" % (k[1], v) for k, v in sorted(stats["tiers"].items()) if k[0] == ring)
        print("  war props  loot %s ring  %s" % (ring, row))
    print("  war props  decals " + ", ".join("%s %d" % kv for kv in sorted(stats["decals"].items())))
