# Generates Resources/Maps/Misfits/Train/wendover_train.yml (20 by 4 train car grid)
import base64, struct, sys, collections, math

OUT = sys.argv[1]
W, H = 20, 4
FLOOR = 1  # yaml tile id for FloorMS13MetalSolid
WALL = "N14TrainWall"
WINDOW = "N14TrainWindow"
DOOR = "N14TrainDoor"
INNER_DOOR = "N14TrainDoorInner"
LIGHT = "N14LightSmallAlwayson"
BENCH = "N14ChairDinerBench"
DOOR_X = (5, 14)
WINDOW_X = (2, 3, 7, 8, 12, 13, 16, 17)
DIVIDER_X = 10
SOUTH = math.pi  # rotation that faces a seat north

def chunk(cx):
    b = bytearray()
    for y in range(16):          # y outer
        for x in range(16):      # x inner
            gx, gy = cx * 16 + x, y
            t = FLOOR if (0 <= gx < W and 0 <= gy < H) else 0
            b += struct.pack("<iBBB", t, 0, 0, 0)
    return base64.b64encode(bytes(b)).decode()

ents = collections.OrderedDict()  # proto -> list of (pos, rot)
def add(proto, x, y, rot=0.0):
    ents.setdefault(proto, []).append((x + 0.5, y + 0.5, rot))

# Shell. Long walls with windows and one platform door per compartment on each side.
for x in range(W):
    for y in (0, H - 1):
        if x in DOOR_X: add(DOOR, x, y)
        elif x in WINDOW_X: add(WINDOW, x, y)
        else: add(WALL, x, y)
for y in (1, 2):
    add(WALL, 0, y); add(WALL, W - 1, y)

# Divider across the middle. Wall on the seat row, door on the aisle row.
add(WALL, DIVIDER_X, 2)
add(INNER_DOOR, DIVIDER_X, 1)

# West half, passenger compartment. Booth benches along the north wall, a booth pair at the far end.
for x in (1, 2, 3, 7, 8):
    add(BENCH, x, 2)
for x in (1, 2):
    add(BENCH, x, 1, SOUTH)
add("N14Trashbin", 9, 2)
add(LIGHT, 3, 2)
add(LIGHT, 7, 1, SOUTH)
add("N14PosterAdvertNukaCola1", 1, 3)
add("N14PosterSafety1", 4, 3)
add("N14WallDecorExitsign", 6, 3)
add("N14PosterCautionSign1", 4, 0)
add("N14WallDecorClock", 6, 0)
add("N14PosterFallout", 9, 0)

# East half, conductor and cargo. Desk and radio up front, crates and a footlocker at the back.
add("N14ClosetRusty", 11, 2)
add("N14TableDeskMetalSmall", 12, 2)
add("N14RadioTable", 13, 2)
add("N14ChairOfficeRed", 12, 1)
add("N14CrateMilitary", 17, 2)
add("N14CrateMilitary", 18, 2)
add("N14CrateFootlocker", 18, 1)
add(LIGHT, 15, 2)
add(LIGHT, 16, 1, SOUTH)
add("N14FireExtinguisherCabinetFilled", 11, 3)
add("N14NoticeBoard", 15, 3)
add("N14SignWorkersOnly", 15, 0)
add("N14PosterWanted", 18, 0)

# Floor cover on every tile so the ground under the train never shows through its floor.
for x in range(W):
    for y in range(H):
        add("N14TrainFloorCover", x, y)

total = sum(len(v) for v in ents.values()) + 1
o = []
o.append("# #Cythisiax Added - Wendover train car grid, 20 by 4")
o.append(f"""meta:
  format: 7
  category: Grid
  engineVersion: 295.0.1
  forkId: ""
  forkVersion: ""
  time: 12/11/2026 00:00:00
  entityCount: {total}
maps: []
grids:
- 1
orphans:
- 1
nullspace: []
tilemap:
  0: Space
  1: FloorMS13MetalSolid
entities:
- proto: ""
  entities:
  - uid: 1
    components:
    - type: MetaData
      name: Wendover train car
    - type: Transform
      parent: invalid
    - type: MapGrid
      chunks:
        0,0:
          ind: 0,0
          tiles: {chunk(0)}
          version: 7
        1,0:
          ind: 1,0
          tiles: {chunk(1)}
          version: 7
    - type: Broadphase
    - type: Physics
      bodyStatus: InAir
      angularDamping: 0.05
      linearDamping: 0.05
      fixedRotation: False
      bodyType: Dynamic
    - type: Fixtures
      fixtures: {{}}
    - type: OccluderTree
    - type: SpreaderGrid
    - type: GridPathfinding
    - type: Gravity
      inherent: True
      enabled: True
    - type: DecalGrid
      chunkCollection:
        version: 2
        nodes: []""")
uid = 2
for proto, lst in ents.items():
    o.append(f"- proto: {proto}\n  entities:")
    for x, y, r in lst:
        o.append(f"  - uid: {uid}\n    components:\n    - type: Transform")
        if r: o.append(f"      rot: {r!r} rad")
        o.append(f"      pos: {x},{y}\n      parent: 1")
        uid += 1
assert uid - 1 == total
o.append("...")
open(OUT, "w", newline="\n").write("\n".join(o) + "\n")
print("entities", total)
