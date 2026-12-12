# #Cythisiax Added - War zone map maker, the shared bits every part of the generator uses
#
# What this is in plain words
# One Canvas object holds the whole map while it is being made. Every part of the generator
# (city streets, ruined buildings, war props, the train station) paints onto the same Canvas.
# When everything is done the Canvas writes itself out as a normal SS14 map yml and a preview png.
#
# Rules every part follows
#   Tiles are set with canvas.set_tile(x, y, name). The tile name must be registered first with
#   canvas.register_tile(name, variant_count, weights). Use real tile prototype ids only.
#   Entities are added with canvas.add(proto, x, y). x and y are whole tile numbers, the entity
#   lands on the tile centre. Pass solid=True for anything that blocks walking, like walls.
#   canvas.reserved holds tiles nobody may touch except the part that reserved them (the station).
#   canvas.is_free(x, y) says if a tile is in bounds, not reserved and has nothing solid on it.
#   canvas.zones is a shared notice board. The city part puts its building lots in zones["lots"]
#   as (x0, y0, x1, y1) inclusive tile rects, and its road tiles in zones["roads"] as a set.
#
# Only the Python standard library is used.

import base64
import math
import os
import random
import struct
import zlib


def fmt(v):
    s = ("%.4f" % v).rstrip("0").rstrip(".")
    return s if s not in ("-0", "") else "0"



# The war zone runs the normal day and night cycle but in plain greys, like an old black and white
# war photo. Same times and brightness as the default cycle, just with the colour taken out.
GREY_DAY_NIGHT = [
    ("0.0", "#8D8D8D"), ("0.03", "#BEBEBE"), ("0.06", "#C2C2C2"), ("0.1", "#CECECE"),
    ("0.15", "#DBDBDB"), ("0.25", "#EAEAEA"), ("0.375", "#F2F2F2"), ("0.5", "#F6F6F6"),
    ("0.56", "#F0F0F0"), ("0.6", "#DFDFDF"), ("0.63", "#D0D0D0"), ("0.66", "#9D9D9D"),
    ("0.68", "#6D6D6D"), ("0.7", "#515151"), ("0.73", "#3C3C3C"), ("0.75", "#303030"),
    ("0.82", "#222222"), ("0.89", "#141414"), ("0.93", "#2A2A2A"), ("0.95", "#444444"),
    ("0.97", "#656565"), ("0.985", "#757575"), ("1.0", "#8D8D8D"),
]

class Canvas:
    def __init__(self, width, height, seed):
        if width % 16 or height % 16:
            raise ValueError("width and height need to be multiples of 16")
        self.W = width
        self.H = height
        self.X0 = -width // 2
        self.Y0 = -height // 2
        self.seed = seed
        self.tile_names = []        # tile id -> name, id 0 is Space
        self.tile_info = {}         # name -> (variant count, weights or None)
        self.register_tile("Space", 1)
        self.tiles = [[0] * width for _ in range(height)]
        self.variants = [[0] * width for _ in range(height)]
        self.solid = {}             # (x, y) -> proto of the solid thing on that tile
        self.reserved = set()       # (x, y) tiles owned by the station
        self.ents = []              # [proto, x, y, rot radians, extra component yaml lines]
        self.decals = {}            # (id, color, angle) -> [(x, y)]
        self.decal_tiles = {}       # (tile x, tile y) -> how many decals sit on that tile, capped at 2
        self.zones = {"lots": [], "roads": set()}
        self.preview_colors = {}    # tile name -> (r, g, b), parts can add their own
        self._variant_rng = random.Random(seed * 7 + 1)

    # ------------------------------------------------------------------ tiles
    def register_tile(self, name, variants=1, weights=None):
        if name in self.tile_info:
            return
        self.tile_info[name] = (variants, weights)
        self.tile_names.append(name)

    def in_bounds(self, x, y):
        return self.X0 <= x < self.X0 + self.W and self.Y0 <= y < self.Y0 + self.H

    def set_tile(self, x, y, name, variant=None):
        if not self.in_bounds(x, y):
            return
        if name not in self.tile_info:
            raise KeyError("tile %s is not registered" % name)
        count, weights = self.tile_info[name]
        if variant is None:
            if weights:
                variant = self._variant_rng.choice(weights)
            else:
                variant = self._variant_rng.randrange(count)
        ix, iy = x - self.X0, y - self.Y0
        self.tiles[iy][ix] = self.tile_names.index(name)
        self.variants[iy][ix] = variant

    def tile(self, x, y):
        if not self.in_bounds(x, y):
            return None
        return self.tile_names[self.tiles[y - self.Y0][x - self.X0]]

    def fill_rect(self, x0, y0, x1, y1, name):
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                self.set_tile(x, y, name)

    # --------------------------------------------------------------- entities
    def is_free(self, x, y):
        return self.in_bounds(x, y) and (x, y) not in self.reserved and (x, y) not in self.solid

    def add(self, proto, x, y, rot=0.0, solid=False, extra=None, offset=(0.5, 0.5)):
        """Put an entity on tile x, y. Returns False and does nothing if the tile is out of bounds."""
        if not self.in_bounds(x, y):
            return False
        self.ents.append([proto, x + offset[0], y + offset[1], rot, extra])
        if solid:
            self.solid[(x, y)] = proto
        return True

    def remove_at(self, x, y, keep=None):
        """Wipe every entity on tile x, y, except protos listed in keep. Used by the station to clear its area."""
        keep = keep or ()
        self.ents = [e for e in self.ents
                     if not (math.floor(e[1]) == x and math.floor(e[2]) == y) or e[0] in keep]
        self.solid.pop((x, y), None)

    def clear_rect(self, x0, y0, x1, y1, keep=None):
        keep = keep or ()
        self.ents = [e for e in self.ents
                     if not (x0 <= math.floor(e[1]) <= x1 and y0 <= math.floor(e[2]) <= y1) or e[0] in keep]
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                self.solid.pop((x, y), None)
        for key in list(self.decals):
            kept = []
            for (dx, dy) in self.decals[key]:
                if x0 <= math.floor(dx) <= x1 and y0 <= math.floor(dy) <= y1:
                    t = (int(math.floor(dx)), int(math.floor(dy)))
                    self.decal_tiles[t] = max(0, self.decal_tiles.get(t, 1) - 1)
                else:
                    kept.append((dx, dy))
            self.decals[key] = kept

    def reserve_rect(self, x0, y0, x1, y1):
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                self.reserved.add((x, y))

    # ----------------------------------------------------------------- decals
    def decal(self, did, x, y, color="#FFFFFFFF", angle=0.0):
        """Decals sit at their bottom left corner, so x, y is usually the tile number itself.
        Solid tiles are skipped and each tile takes at most 2 decals."""
        tx, ty = int(math.floor(x)), int(math.floor(y))
        if not self.in_bounds(tx, ty):
            return
        # nothing goes on top of solid stuff like walls, and no more than 2 decals share a tile
        if (tx, ty) in self.solid or self.decal_tiles.get((tx, ty), 0) >= 2:
            return
        self.decal_tiles[(tx, ty)] = self.decal_tiles.get((tx, ty), 0) + 1
        key = (did, color, round(angle, 4) if angle else 0.0)
        self.decals.setdefault(key, []).append((x, y))

    # ------------------------------------------------------------------ write
    def write_map(self, path, name, ambient="#B9A98AFF", header=""):
        out = []
        ent_count = 1 + len(self.ents)
        if header:
            out.append(header)
        out += [
            "meta:",
            "  format: 7",
            "  category: Map",
            "  engineVersion: 295.0.1",
            '  forkId: ""',
            '  forkVersion: ""',
            "  time: 12/11/2026 00:00:00",
            "  entityCount: %d" % ent_count,
            "maps:", "- 1",
            "grids:", "- 1",
            "orphans: []",
            "nullspace: []",
            "tilemap:",
        ]
        for i, tname in enumerate(self.tile_names):
            out.append("  %d: %s" % (i, tname))
        out += [
            "entities:",
            '- proto: ""',
            "  entities:",
            "  - uid: 1",
            "    components:",
            "    - type: MetaData",
            "      name: %s" % name,
            "    - type: Transform",
            "    - type: Map",
            "      mapPaused: True",
            "    - type: GridTree",
            "    - type: Broadphase",
            "    - type: OccluderTree",
            "    - type: MapGrid",
            "      chunks:",
        ]
        for cy in range(self.Y0 // 16, (self.Y0 + self.H) // 16):
            for cx in range(self.X0 // 16, (self.X0 + self.W) // 16):
                buf = bytearray()
                for ly in range(16):
                    iy = cy * 16 + ly - self.Y0
                    trow, vrow = self.tiles[iy], self.variants[iy]
                    for lx in range(16):
                        ix = cx * 16 + lx - self.X0
                        buf += struct.pack("<iBBB", trow[ix], 0, vrow[ix], 0)
                out.append("        %d,%d:" % (cx, cy))
                out.append("          ind: %d,%d" % (cx, cy))
                out.append("          tiles: " + base64.b64encode(bytes(buf)).decode("ascii"))
                out.append("          version: 7")
        out += [
            "    - type: SpreaderGrid",
            "    - type: GridPathfinding",
            "    - type: Gravity",
            "      inherent: True",
            "      gravityShakeSound: !type:SoundPathSpecifier",
            "        path: /Audio/Effects/alert.ogg",
            "      enabled: True",
            "    - type: DecalGrid",
            "      chunkCollection:",
            "        version: 2",
            "        nodes:",
        ]
        duid = 0
        for (did, color, angle) in sorted(self.decals, key=lambda k: (k[0], k[1], k[2])):
            spots = self.decals[(did, color, angle)]
            if not spots:
                continue
            out.append("        - node:")
            out.append("            id: %s" % did)
            out.append("            color: '%s'" % color)
            if angle:
                out.append("            angle: %s rad" % fmt(angle))
            out.append("          decals:")
            for (x, y) in spots:
                out.append("            %d: %s,%s" % (duid, fmt(x), fmt(y)))
                duid += 1
        out += [
            "    - type: MapLight",
            "      ambientLightColor: '%s'" % ambient,
            "    - type: MapAtmosphere",
            "      space: False",
            "      mixture:",
            "        temperature: 293.15",
            "        volume: 2500",
            "        moles:",
        ]
        for m in ("21.82478", "82.10312") + ("0",) * 10:
            out.append("        - %s" % m)
        out += [
            "        immutable: True",
            "    - type: NavMap",
            "    - type: RadiationGridResistance",
            "    - type: DayNightCycle",
            "      timeEntries:",
        ] + ["      - time: %s\n        colorHex: '%s'" % (t, c) for t, c in GREY_DAY_NIGHT] + [
        ]
        by_proto = {}
        for e in self.ents:
            by_proto.setdefault(e[0], []).append(e)
        uid = 2
        for proto in sorted(by_proto):
            out.append("- proto: %s" % proto)
            out.append("  entities:")
            for (_, x, y, rot, extra) in by_proto[proto]:
                out.append("  - uid: %d" % uid)
                out.append("    components:")
                out.append("    - type: Transform")
                if rot:
                    out.append("      rot: %s rad" % fmt(rot))
                out.append("      parent: 1")
                out.append("      pos: %s,%s" % (fmt(x), fmt(y)))
                for line in extra or ():
                    out.append("    " + line)
                uid += 1
        out.append("...")
        os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(out))
            f.write("\n")
        return ent_count, duid

    # ---------------------------------------------------------------- preview
    def write_preview(self, path):
        def color_for(tname):
            if tname in self.preview_colors:
                return self.preview_colors[tname]
            h = zlib.crc32(tname.encode())
            return (60 + (h & 0x7F), 60 + ((h >> 8) & 0x7F), 60 + ((h >> 16) & 0x7F))
        palette = [color_for(n) for n in self.tile_names]
        img = [[palette[t] for t in row] for row in self.tiles]
        for (x, y) in self.solid:
            img[y - self.Y0][x - self.X0] = (25, 22, 20)
        for (x, y) in self.reserved:
            r, g, b = img[y - self.Y0][x - self.X0]
            img[y - self.Y0][x - self.X0] = (min(255, r + 40), g, min(255, b + 60))
        raw = bytearray()
        for iy in range(self.H - 1, -1, -1):   # north at the top
            raw.append(0)
            for c in img[iy]:
                raw += bytes(c)

        def chunk(tag, data):
            return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
        png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", self.W, self.H, 8, 2, 0, 0, 0)) \
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")
        with open(path, "wb") as f:
            f.write(png)
