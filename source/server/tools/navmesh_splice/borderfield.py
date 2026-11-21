"""The big borders of the frontier zones, as a distance field (for the server's route margin).

Owner 2026-11-21. A route of an RvR party in a frontier zone keeps at least 1,000 units from the big borders of
the walkable ground: the outer sides of the zone and the long contours inside it (the mountain ridges and cliff
lines of the map). Small holes (trees, rocks) and the keeps are not borders, the stretches where the zone joins
another one are not borders (a crossing happens there), and the walls the owner marked (EXEMPT: an ellipse each,
with a forced passage in the middle that the bots already handle) are left alone.

How it is made, for each zone: a grid of 256 x 256 cells over the zone, each cell centre snapped to the mesh; from
it 12 rays along the ground (Detour raycast) up to 1,500 units give the distance to the nearest place where the
mesh ends (the clearance); the cells with less than 300 units form chains of neighbouring cells; the chains of at
least BIG_CHAIN cells are the big borders (on Emain Macha one chain of 6,290 cells against 119 for the next); the
distance of every cell to the nearest big-border cell is written as one byte (units / 8, 255 = off the mesh).

The file lists, for each zone, its region, the corner (x, y), the cell size, the bytes (base64, rows from north to
south, columns from west to east) and the EXEMPT ellipses [centre x, centre y, half width, half height].

python borderfield.py <db> <navdir> <seams.json> <Detour.dll> <out.json>
"""
import base64, ctypes, heapq, json, math, sqlite3, sys
from ctypes import POINTER, byref, c_bool, c_char_p, c_float, c_uint, c_ushort, c_void_p

GRID = 256
CAP = 1500          # longest ray, units
THIN = 300          # a cell with less clearance than this is on a border
BIG_CHAIN = 400     # cells in a chain to count as a big border
BYTE_UNIT = 8       # units per byte of the field
OFF_MESH = 255

FRONTIER = {1: [11, 12, 14, 15], 100: [111, 112, 113, 115], 200: [210, 211, 212, 214]}

# The walls with a forced passage in the middle (owner 2026-11-21, drawn on the maps of this tool): [x, y, half width, half height].
EXEMPT = {
    11: [[585516, 476953, 4017, 4017]],
    12: [[528562, 359344, 4017, 4565], [523632, 365735, 10591, 3469]],
    14: [],
    15: [[609767, 319386, 3661, 3482], [651950, 321024, 3482, 3123]],
    111: [[766771, 668649, 4551, 4551]],
    112: [[704694, 734367, 4369, 4369]],
    113: [],
    115: [[623949, 584090, 2381, 3661], [622310, 626300, 2944, 3840]],
    210: [[420622, 482415, 3468, 2373]],
    211: [[333544, 418157, 2738, 1826]],
    212: [],
    214: [[448614, 298291, 3482, 4045], [448614, 340480, 2560, 3123]],
}

DIRS = [(math.cos(a * math.pi / 6), math.sin(a * math.pi / 6)) for a in range(12)]
SCALE = 1 / 32.0    # game units to Detour units (x, z, y order)


class Mesh:
    def __init__(self, dll, path):
        self.dll = dll
        dll.LoadNavMesh.argtypes = [c_char_p, POINTER(c_void_p)]
        dll.LoadNavMesh.restype = c_bool
        dll.CreateNavMeshQuery.argtypes = [c_void_p, POINTER(c_void_p)]
        dll.CreateNavMeshQuery.restype = c_bool
        dll.FindClosestPoint.argtypes = [c_void_p, POINTER(c_float), POINTER(c_float), POINTER(c_ushort), POINTER(c_float)]
        dll.FindClosestPoint.restype = c_uint
        dll.HasLineOfSight.argtypes = [c_void_p, POINTER(c_float), POINTER(c_float), POINTER(c_float), POINTER(c_ushort),
                                       POINTER(c_bool), POINTER(c_float)]
        dll.HasLineOfSight.restype = c_uint
        self.mesh, self.query = c_void_p(), c_void_p()
        if not dll.LoadNavMesh(path.encode(), byref(self.mesh)) or not dll.CreateNavMeshQuery(self.mesh, byref(self.query)):
            raise IOError(f"cannot load {path}")
        self.filter = (c_ushort * 2)(0xFFFF ^ 0x10, 0)   # everything but Disabled, like the server's default filters
        self.extents = self.vec(32, 32, 12000)

    @staticmethod
    def vec(x, y, z):
        return (c_float * 3)(x * SCALE, z * SCALE, y * SCALE)

    def snap(self, x, y):
        out = (c_float * 3)()
        status = self.dll.FindClosestPoint(self.query, self.vec(x, y, 5000), self.extents, self.filter, out)
        if not status & (1 << 30):
            return None
        gx, gy, gz = out[0] / SCALE, out[2] / SCALE, out[1] / SCALE
        return (gx, gy, gz) if abs(gx - x) <= 40 and abs(gy - y) <= 40 else None

    def ray(self, p, dx, dy, length):
        out, los = (c_float * 3)(), c_bool(False)
        status = self.dll.HasLineOfSight(self.query, self.vec(*p), self.vec(p[0] + dx * length, p[1] + dy * length, p[2]),
                                         self.extents, self.filter, byref(los), out)
        if not status & (1 << 30):
            return None
        return los.value, (out[0] / SCALE, out[2] / SCALE)


def clearance(mesh, p, joins):
    """Distance from the point to the nearest end of the mesh, up to CAP; a ray that ends at a zone join does not count."""
    nearest = CAP
    for dx, dy in DIRS:
        result = mesh.ray(p, dx, dy, CAP)
        if result is None:
            continue
        reaches, hit = result
        if reaches or at_join(hit, joins):
            continue
        nearest = min(nearest, math.hypot(hit[0] - p[0], hit[1] - p[1]))
    return nearest


def at_join(hit, joins):
    for vertical, border, lo, hi in joins:
        along, across = (hit[1], hit[0]) if vertical else (hit[0], hit[1])
        if abs(across - border) <= 96 and lo - 64 <= along <= hi + 64:
            return True
    return False


def chains(cells):
    seen, found = set(), []
    for start in cells:
        if start in seen:
            continue
        stack, members = [start], [start]
        seen.add(start)
        while stack:
            i, j = stack.pop()
            for di in (-1, 0, 1):
                for dj in (-1, 0, 1):
                    n = (i + di, j + dj)
                    if n in cells and n not in seen:
                        seen.add(n)
                        stack.append(n)
                        members.append(n)
        found.append(members)
    return found


def distance_field(sources):
    d = [[1e9] * GRID for _ in range(GRID)]
    heap = []
    for i, j in sources:
        d[j][i] = 0
        heap.append((0, i, j))
    heapq.heapify(heap)
    while heap:
        dist, i, j = heapq.heappop(heap)
        if dist > d[j][i]:
            continue
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                if not di and not dj:
                    continue
                a, b = i + di, j + dj
                if 0 <= a < GRID and 0 <= b < GRID:
                    nd = dist + (1.4142 if di and dj else 1)
                    if nd < d[b][a]:
                        d[b][a] = nd
                        heapq.heappush(heap, (nd, a, b))
    return d


def zone_field(dll, navdir, zone, rect, joins):
    x0, y0, x1, y1 = rect
    cell = (x1 - x0) // GRID
    mesh = Mesh(dll, f"{navdir}/zone{zone:03d}.nav")
    clear = [[-1.0] * GRID for _ in range(GRID)]
    for j in range(GRID):
        for i in range(GRID):
            p = mesh.snap(x0 + i * cell + cell // 2, y0 + j * cell + cell // 2)
            if p:
                clear[j][i] = clearance(mesh, p, joins)
    thin = {(i, j) for j in range(GRID) for i in range(GRID) if 0 <= clear[j][i] < THIN}
    big = set()
    for chain in chains(thin):
        if len(chain) >= BIG_CHAIN:
            big.update(chain)
    d = distance_field(big)
    data = bytearray()
    for j in range(GRID):
        for i in range(GRID):
            data.append(OFF_MESH if clear[j][i] < 0 else min(OFF_MESH - 1, int(d[j][i] * cell / BYTE_UNIT)))
    return cell, bytes(data), len(big)


def build(db, navdir, seams, dllpath):
    dll = ctypes.CDLL(dllpath)
    con = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
    seamdata = json.load(open(seams))["regions"]
    out = {}
    for region, zones in FRONTIER.items():
        for zone in zones:
            row = con.execute("select OffsetY, OffsetX, Width, Height from zones where ZoneID=? and RegionID=?", (zone, region)).fetchone()
            oy, ox, w, h = row
            rect = (ox * 8192, oy * 8192, (ox + w) * 8192, (oy + h) * 8192)
            joins = [(s["vertical"], s["border"], min(p[0] for p in s["points"]), max(p[0] for p in s["points"]))
                     for s in seamdata.get(str(region), []) if s["from"] == zone and s["points"]]
            cell, data, bigcells = zone_field(dll, navdir, zone, rect, joins)
            out[str(zone)] = {"region": region, "x": rect[0], "y": rect[1], "cell": cell,
                              "data": base64.b64encode(data).decode(), "exempt": EXEMPT.get(zone, [])}
            print(f"zone {zone}: {bigcells} cells of big borders, {len(EXEMPT.get(zone, []))} exempt")
    return {"version": 1, "grid": GRID, "unit": BYTE_UNIT, "zones": out}


if __name__ == "__main__":
    data = build(*sys.argv[1:5])
    with open(sys.argv[5], "w") as f:
        json.dump(data, f, separators=(",", ":"))
