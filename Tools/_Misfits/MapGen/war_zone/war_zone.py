#!/usr/bin/env python3
# #Cythisiax Added - War zone map maker, the end of round free for all city the Wendover train docks at
#
# What this does in plain words
# Builds a random 512 by 512 tile bombed out city. A street grid with ruined blocks, burned out
# buildings, craters, wrecked cars, barricades and loot for a free for all fight. In the middle sits
# a train station where the Wendover train parks when the round ends.
#
# Each part lives in its own file and paints onto one shared Canvas (see core.py).
#   city.py       streets, sidewalks, lots, parks, the map edge
#   station.py    the train station and track in the middle, reserves its own area
#   buildings.py  ruined buildings on the city lots
#   warprops.py   craters, wrecks, barricades, fires, bodies, loot and weapon spawners
#
# How to run it from the repo root
#   python -I Tools/_Misfits/MapGen/war_zone/war_zone.py
#   python -I Tools/_Misfits/MapGen/war_zone/war_zone.py --seed 99 --preview war_zone.png
#
# The map lands in Resources/Maps/Misfits/WarZone.yml unless you pass --out.
# Same seed always gives the exact same map. Only the Python standard library is used.

import argparse
import os
import random
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import core        # noqa: E402
import city        # noqa: E402
import station     # noqa: E402
import buildings   # noqa: E402
import warprops    # noqa: E402

# Same unbreakable wall the city part rings the map with.
EDGE_WALL = "N14WallConcreteSlantedIndestructible"


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.abspath(os.path.join(here, "..", "..", "..", ".."))
    ap = argparse.ArgumentParser(description="Make the war zone map file")
    ap.add_argument("--seed", type=int, default=1945)
    ap.add_argument("--size", type=int, default=192, help="tiles wide and tall, multiple of 16")
    ap.add_argument("--name", default="War Zone")
    ap.add_argument("--ambient", default="#AAAAAAFF", help="map light colour, plain grey to match the grey day and night")
    ap.add_argument("--out", default=os.path.join(repo, "Resources", "Maps", "Misfits", "WarZone.yml"))
    ap.add_argument("--preview", default=None, help="optional png path for a top down picture")
    args = ap.parse_args()

    t = time.time()
    canvas = core.Canvas(args.size, args.size, args.seed)

    # Each part gets its own random stream so changing one part never reshuffles the others.
    steps = [
        ("Laying out the streets", city),
        ("Building the train station", station),
        ("Wrecking the buildings", buildings),
        ("Scattering the war", warprops),
    ]
    for i, (label, part) in enumerate(steps):
        print(label + "...", flush=True)
        part.build(canvas, random.Random(args.seed * 1000 + i), args)

    # Last pass. The station clears its track strip out to the west edge and big craters knock walls
    # down, so put back any missing bit of the 2 tile indestructible border so nobody walks off the map.
    print("Sealing the map edge...", flush=True)
    resealed = 0
    for y in range(canvas.Y0, canvas.Y0 + canvas.H):
        for x in range(canvas.X0, canvas.X0 + canvas.W):
            edge = (x < canvas.X0 + 2 or x >= canvas.X0 + canvas.W - 2
                    or y < canvas.Y0 + 2 or y >= canvas.Y0 + canvas.H - 2)
            if not edge or canvas.solid.get((x, y)) == EDGE_WALL:
                continue
            canvas.remove_at(x, y)
            canvas.add(EDGE_WALL, x, y, solid=True)
            resealed += 1
    print("  put back %d edge wall tiles" % resealed)

    print("Writing map...", flush=True)
    header = ("# #Cythisiax Added - War zone map, made by Tools/_Misfits/MapGen/war_zone/war_zone.py "
              "seed %d, edit the script and rerun instead of hand editing" % args.seed)
    ent_count, dec_count = canvas.write_map(args.out, args.name, args.ambient, header)
    if args.preview:
        canvas.write_preview(args.preview)

    print("Done in %.0fs  ->  %s" % (time.time() - t, args.out))
    print("Size %d x %d tiles, x %d to %d, y %d to %d" % (
        canvas.W, canvas.H, canvas.X0, canvas.X0 + canvas.W - 1, canvas.Y0, canvas.Y0 + canvas.H - 1))
    print("Entities %d, decals %d" % (ent_count, dec_count))
    counts = {}
    for e in canvas.ents:
        counts[e[0]] = counts.get(e[0], 0) + 1
    for proto, n in sorted(counts.items(), key=lambda kv: -kv[1])[:40]:
        print("  %-44s %d" % (proto, n))


if __name__ == "__main__":
    main()
