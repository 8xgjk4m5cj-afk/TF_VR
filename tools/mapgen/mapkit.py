"""
mapkit - tiny helper library for writing TF_VR maps (tfvr-map v1 JSON) in code.

Maps are made of brushes (box / wedge / cylinder / stairs) and entities (spawn, control_point, flag, ...).
Coordinates are Unity's: meters, +Y up, +Z forward. A brush "pos" is its center.

Most competitive maps are mirror-symmetric, so you build one team's half with a function that takes a
Side, and call it twice. Side.z() / Side.zr() / Side.rise() handle the mirroring for you.

Example:
    m = MapBuilder("koth_example", "Example", mode="koth")
    m.slab(-30, 30, -1, 0, -60, 60, "grass")                # ground, top surface at y = 0
    for side in m.sides():                                  # red half (z < 0) then blue half (z > 0)
        m.slab(-8, 8, 0, 4, *side.zr(-56, -46), side.mat("{team}_dark"))
        m.spawn(side, 0, 0, -52, yaw_in=True)
    m.control_point(0, 1, 0, name="Center")
    m.save("../../TF_VR/Assets/TFVR/Resources/Maps")
"""
import json
import math
import os

TEAMS = ("red", "blue")


def _r(v):
    """Round for tidy JSON."""
    v = round(float(v), 3)
    return 0.0 if v == 0 else v


class Side:
    """One team's half of a z-mirrored map. Build in red coordinates (negative z); blue is mirrored."""

    def __init__(self, team):
        self.team = team
        self.enemy = "blue" if team == "red" else "red"
        self.f = 1 if team == "red" else -1

    def z(self, z):
        return z * self.f

    def zr(self, z0, z1):
        a, b = z0 * self.f, z1 * self.f
        return (min(a, b), max(a, b))

    def rise(self, direction):
        """direction: '+x', '-x', 'in' (toward map center) or 'out' (toward this team's base)."""
        if direction == "in":
            return "+z" if self.f == 1 else "-z"
        if direction == "out":
            return "-z" if self.f == 1 else "+z"
        return direction

    def yaw(self, yaw_red):
        """Mirror a facing angle: yaw' = 180 - yaw for the blue side."""
        return yaw_red if self.f == 1 else (180.0 - yaw_red) % 360.0

    def mat(self, name):
        return name.replace("{team}", self.team).replace("{enemy}", self.enemy)


class MapBuilder:
    def __init__(self, name, title, mode="tdm", author="TF_VR", description=""):
        self.name = name
        self.title = title
        self.mode = mode
        self.author = author
        self.description = description
        self.settings = {}
        self.environment = {}
        self.materials = []
        self.brushes = []
        self.entities = []

    # ------------------------------------------------------------------ brushes

    def sides(self):
        return [Side("red"), Side("blue")]

    def box(self, cx, cy, cz, sx, sy, sz, mat="concrete", yaw=0, **kw):
        b = {"shape": "box", "pos": [_r(cx), _r(cy), _r(cz)], "size": [_r(sx), _r(sy), _r(sz)]}
        if yaw:
            b["rot"] = [0, _r(yaw), 0]
        b["mat"] = mat
        b.update(kw)
        self.brushes.append(b)
        return b

    def slab(self, x0, x1, y0, y1, z0, z1, mat="concrete", **kw):
        """Axis-aligned box from bounds."""
        x0, x1 = sorted((x0, x1))
        y0, y1 = sorted((y0, y1))
        z0, z1 = sorted((z0, z1))
        return self.box((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2, x1 - x0, y1 - y0, z1 - z0, mat, **kw)

    def _directional(self, shape, x0, x1, y0, y1, z0, z1, mat, rise, extra):
        x0, x1 = sorted((x0, x1))
        y0, y1 = sorted((y0, y1))
        z0, z1 = sorted((z0, z1))
        ex, ey, ez = x1 - x0, y1 - y0, z1 - z0
        yaw = {"+z": 0, "-z": 180, "+x": 90, "-x": 270}[rise]
        # The brush's local Z is its rise direction; for X-rising shapes local Z spans the world X extent.
        size = [ex, ey, ez] if rise in ("+z", "-z") else [ez, ey, ex]
        b = {"shape": shape, "pos": [_r((x0 + x1) / 2), _r((y0 + y1) / 2), _r((z0 + z1) / 2)],
             "size": [_r(s) for s in size]}
        if yaw:
            b["rot"] = [0, yaw, 0]
        b["mat"] = mat
        b.update(extra)
        self.brushes.append(b)
        return b

    def ramp(self, x0, x1, y0, y1, z0, z1, mat="concrete", rise="+z", **kw):
        """Wedge filling the bounds, highest at the side it rises toward."""
        return self._directional("wedge", x0, x1, y0, y1, z0, z1, mat, rise, kw)

    def stairs(self, x0, x1, y0, y1, z0, z1, mat="concrete", rise="+z", steps=None, **kw):
        height = abs(y1 - y0)
        steps = steps or max(2, int(round(height / 0.25)))
        kw["steps"] = steps
        return self._directional("stairs", x0, x1, y0, y1, z0, z1, mat, rise, kw)

    def cylinder(self, cx, y0, cz, diameter, height, mat="concrete", sides=12, **kw):
        b = {"shape": "cylinder", "pos": [_r(cx), _r(y0 + height / 2), _r(cz)], "size": [_r(diameter), _r(height), _r(diameter)],
             "mat": mat, "sides": sides}
        b.update(kw)
        self.brushes.append(b)
        return b

    def walls(self, x0, x1, z0, z1, y0, height, thickness, mat, open_sides=(), doors=()):
        """Four walls around a rectangle. open_sides: subset of 'n','s','e','w' (n = +z, e = +x).
        doors: list of (side, center_along_wall, width, height[, sill]) - sill lifts the opening (windows,
        upper-floor doors)."""
        t = thickness
        y1 = y0 + height
        spans = {
            "s": ("x", x0, x1, z0, z0 + t),
            "n": ("x", x0, x1, z1 - t, z1),
            "w": ("z", z0 + t, z1 - t, x0, x0 + t),
            "e": ("z", z0 + t, z1 - t, x1 - t, x1),
        }
        for side, (axis, a0, a1, b0, b1) in spans.items():
            if side in open_sides:
                continue
            cuts = sorted([(d[1] - d[2] / 2, d[1] + d[2] / 2, d[3], d[4] if len(d) > 4 else 0.0) for d in doors if d[0] == side])
            cursor = a0
            for c0, c1, h, sill in cuts:
                if c0 > cursor:
                    self._wall_piece(axis, cursor, c0, b0, b1, y0, y1, mat)
                if sill > 0:
                    self._wall_piece(axis, c0, c1, b0, b1, y0, y0 + sill, mat)
                if sill + h < height:
                    self._wall_piece(axis, c0, c1, b0, b1, y0 + sill + h, y1, mat)
                cursor = max(cursor, c1)
            if cursor < a1:
                self._wall_piece(axis, cursor, a1, b0, b1, y0, y1, mat)

    def _wall_piece(self, axis, a0, a1, b0, b1, y0, y1, mat):
        if a1 - a0 < 0.01:
            return
        if axis == "x":
            self.slab(a0, a1, y0, y1, b0, b1, mat)
        else:
            self.slab(b0, b1, y0, y1, a0, a1, mat)

    # ------------------------------------------------------------------ entities

    def entity(self, etype, x, y, z, team=None, yaw=0, volume=None, props=None):
        """volume: [sx, sy, sz] trigger size for zone entities. props: dict of string properties."""
        e = {"type": etype}
        if team:
            e["team"] = team
        e["pos"] = [_r(x), _r(y), _r(z)]
        if yaw:
            e["yaw"] = _r(yaw)
        if volume:
            e["size"] = [_r(s) for s in volume]
        if props:
            e["props"] = {k: str(v) for k, v in props.items()}
        self.entities.append(e)
        return e

    def spawn(self, side, x, y, z, yaw=0):
        return self.entity("spawn", x, y, side.z(z), team=side.team, yaw=side.yaw(yaw))

    def control_point(self, x, y, z, name="Point", index=0, owner=None, captime=None, volume=(6, 3, 6)):
        props = {"name": name, "index": index}
        if owner:
            props["owner"] = owner
        if captime:
            props["captime"] = captime
        return self.entity("control_point", x, y, z, volume=volume, props=props)

    def pickup(self, kind, x, y, z, size="medium"):
        """kind: 'health' or 'ammo'; size: small / medium / large."""
        return self.entity(kind, x, y, z, props={"size": size})

    def light(self, x, y, z, color="#ffd9a0", range=10, intensity=1.5):
        return self.entity("light", x, y, z, props={"color": color, "range": range, "intensity": intensity})

    # ------------------------------------------------------------------ output

    def to_dict(self):
        return {
            "format": "tfvr-map",
            "version": 1,
            "name": self.name,
            "title": self.title,
            "author": self.author,
            "description": self.description,
            "mode": self.mode,
            "settings": {k: str(v) for k, v in self.settings.items()},
            "environment": self.environment,
            "materials": self.materials,
            "brushes": self.brushes,
            "entities": self.entities,
        }

    def save(self, *directories):
        text = json.dumps(self.to_dict(), indent=1)
        for d in directories:
            os.makedirs(d, exist_ok=True)
            path = os.path.join(d, self.name + ".json")
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
                fh.write("\n")
        print("wrote %-18s %4d brushes %3d entities" % (self.name, len(self.brushes), len(self.entities)))
