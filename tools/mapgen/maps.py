#!/usr/bin/env python3
"""
Generates the built-in TF_VR maps. Run from anywhere:  python3 tools/mapgen/maps.py

Output goes to the Unity project (built into the game) and to the dedicated server's default content.
After generating, you can keep editing the JSON by hand or in Unity (TF_VR > Level Creator) - but note
that re-running this script overwrites those files, so move a map out of this script once you hand-edit it.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mapkit import MapBuilder  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_UNITY = os.path.join(ROOT, "TF_VR", "Assets", "TFVR", "Resources", "Maps")
OUT_SERVER = os.path.join(ROOT, "Server", "content", "maps")


# ---------------------------------------------------------------------------------------------- shared pieces

def spawn_building(m, side, x0, x1, z_back, z_front, doors_x, height=4.5, spawn_rows=((-6, -2, 2, 6), (-54, -50.5))):
    """Team spawn room: walls, roof, team-coloured trim, door force fields (block the enemy), spawns,
    resupply locker against the back wall, and the spawn_room volume (instant class change)."""
    zb, zf = side.zr(z_back, z_front)
    front = "n" if side.team == "red" else "s"
    m.slab(x0 + 0.5, x1 - 0.5, 0, 0.05, zb + 0.5, zf - 0.5, "concrete")
    m.walls(x0, x1, zb, zf, 0, height, 0.5, side.mat("{team}_wall"), doors=[(front, dx, 2.6, 3.0) for dx in doors_x])
    m.slab(x0, x1, height, height + 0.5, zb, zf, side.mat("{team}_dark"))
    # Trim band above the doors on the outside.
    fz0, fz1 = side.zr(z_front, z_front + 0.12)
    m.slab(x0, x1, height - 0.9, height - 0.3, fz0, fz1, side.mat("{team}_trim"), solid=False)
    for dx in doors_x:
        dz0, dz1 = side.zr(z_front - 0.5, z_front)
        m.slab(dx - 1.3, dx + 1.3, 0, 3.0, dz0, dz1, side.mat("forcefield_{team}"), blocks=side.enemy)
    xs, zs = spawn_rows
    for x in xs:
        for z in zs:
            m.spawn(side, x, 0.05, z, yaw=0)
    # Resupply locker on the back wall.
    cx = (x0 + x1) / 2
    lz0, lz1 = side.zr(z_back + 0.5, z_back + 1.1)
    m.slab(cx - 1.4, cx + 1.4, 0, 2.3, lz0, lz1, "metal_dark")
    m.slab(cx - 1.4, cx + 1.4, 2.3, 2.45, lz0, lz1, side.mat("{team}_trim"))
    m.entity("resupply", cx, 0.05, side.z(z_back + 1.8), team=side.team, yaw=side.yaw(0), volume=(3.0, 2.6, 2.2))
    m.entity("spawn_room", (x0 + x1) / 2, 0, side.z((z_back + z_front) / 2), team=side.team,
             volume=(x1 - x0 - 1, height, abs(z_front - z_back) - 1))
    m.light((x0 + x1) / 2, height - 0.6, side.z((z_back + z_front) / 2), color="#ffe2b8", range=12, intensity=1.2)


def crate(m, x, z, y=0.0, s=1.2, yaw=0, mat="wood"):
    m.box(x, y + s / 2, z, s, s, s, mat, yaw=yaw)


def lamp(m, x, z, height=4.0):
    m.cylinder(x, 0, z, 0.22, height, "metal_dark", sides=8)
    m.box(x, height + 0.1, z, 0.6, 0.2, 0.6, "glow", solid=False)
    m.light(x, height - 0.2, z, color="#ffd49a", range=11, intensity=1.4)


# ---------------------------------------------------------------------------------------------- koth_ridgeline

def koth_ridgeline():
    m = MapBuilder("koth_ridgeline", "Ridgeline", mode="koth",
                   description="Symmetric King of the Hill. Take the raised point in the middle and hold it for 3 minutes. "
                               "Watchtowers give the high ground; sheds on the left flank hide health and ammo.")
    m.settings = {"koth_timer": 180, "koth_unlock": 30}
    m.environment = {"skyTop": "#3f7fcf", "skyHorizon": "#f1d9b0", "ground": "#6e5c45", "sunColor": "#fff0d4",
                     "sunIntensity": 1.3, "sunPitch": 47, "sunYaw": 215, "ambient": "#8b98a8",
                     "fogColor": "#e3d6bf", "fogDensity": 0.004}

    # Ground, central dirt road, cliffs around the play space.
    m.slab(-34, 34, -1, 0, -66, 66, "grass")
    m.slab(-3, 3, 0, 0.02, -46, 46, "dirt", solid=False)
    m.slab(-38, -30, 0, 10, -66, 66, "rock")
    m.slab(30, 38, 0, 10, -66, 66, "rock")

    # Centre: raised point platform with ramps on all four sides.
    m.slab(-5, 5, 0, 1, -5, 5, "concrete")
    m.slab(-5, 5, 1, 1.03, -5, 5, "hazard", solid=False)
    m.ramp(-8, -5, 0, 1, -2.2, 2.2, "concrete", rise="+x")
    m.ramp(5, 8, 0, 1, -2.2, 2.2, "concrete", rise="-x")
    m.control_point(0, 1, 0, name="the Ridge", volume=(8, 3, 8))
    for x in (-7.5, 7.5):
        for z in (-7.5, 7.5):
            m.cylinder(x, 0, z, 1.0, 4.5, "concrete_dark", sides=10)

    # Watchtowers on both flanks (high ground over the point).
    for tx in (-16, 16):
        m.slab(tx - 3, tx + 3, 3.0, 3.4, -3, 3, "wood")
        for px in (tx - 2.6, tx + 2.6):
            for pz in (-2.6, 2.6):
                m.cylinder(px, 0, pz, 0.45, 3.0, "wood_dark", sides=8)
        rail_x = (tx + 2.8, tx + 3.0) if tx > 0 else (tx - 3.0, tx - 2.8)
        m.slab(rail_x[0], rail_x[1], 3.4, 4.4, -3, 3, "wood_dark")
        m.box(tx, 3.4 + 2.6, 0, 6.6, 0.25, 6.6, "roof")
        for px in (tx - 3.1, tx + 3.1):
            for pz in (-3.1, 3.1):
                m.cylinder(px, 3.4, pz, 0.2, 2.5, "wood_dark", sides=6)

    for side in m.sides():
        # Back cliff and spawn.
        m.slab(-38, 38, 0, 10, *side.zr(-70, -64), "rock")
        spawn_building(m, side, -9, 9, -60, -47, doors_x=(-4.5, 4.5))
        lamp(m, -7.5, side.z(-44))
        lamp(m, 7.5, side.z(-44))

        # Ramps from each team's side up to the point.
        m.ramp(-2.2, 2.2, 0, 1, *side.zr(-8, -5), "concrete", rise=side.rise("in"))

        # Watchtower stairs (one per tower per team).
        for tx in (-16, 16):
            m.stairs(tx - 1.5, tx + 1.5, 0, 3.0, *side.zr(-9, -3), "wood", rise=side.rise("in"), steps=12)

        # Left flank shed with health + ammo.
        sz0, sz1 = side.zr(-34, -25)
        m.walls(-25, -14, sz0, sz1, 0, 3.2, 0.4, "plaster", open_sides=("e",))
        m.slab(-25.3, -13.7, 3.2, 3.5, sz0 - 0.3, sz1 + 0.3, "roof")
        m.pickup("health", -21.5, 0, side.z(-29.5), "medium")
        m.pickup("ammo", -17.5, 0, side.z(-29.5), "medium")
        m.light(-19.5, 2.8, side.z(-29.5), color="#ffdcae", range=8, intensity=1.0)

        # Right flank raised walkway with stairs from the base side and a ramp down toward the point.
        wz0, wz1 = side.zr(-36, -22)
        m.slab(12, 22, 2.2, 2.6, wz0, wz1, "wood")
        m.slab(21.8, 22, 2.6, 3.6, wz0, wz1, "wood_dark")
        for px in (12.4, 21.6):
            for pz in (-35.6, -29, -22.4):
                m.cylinder(px, 0, side.z(pz), 0.4, 2.2, "wood_dark", sides=8)
        m.stairs(14, 17, 0, 2.6, *side.zr(-42, -36), "wood", rise=side.rise("in"), steps=10)
        m.ramp(12, 16, 0, 2.6, *side.zr(-22, -15.5), "wood", rise=side.rise("out"))
        m.pickup("health", 20, 2.6, side.z(-24), "small")

        # Cover between spawn and mid.
        m.slab(-8, -2.5, 0, 1.2, *side.zr(-15, -14.4), "concrete_dark")
        m.slab(2.5, 8, 0, 1.2, *side.zr(-15, -14.4), "concrete_dark")
        crate(m, -6, side.z(-24))
        crate(m, -4.7, side.z(-24.4), yaw=side.yaw(15))
        crate(m, -5.4, side.z(-24.1), y=1.2)
        m.box(6, 0.75, side.z(-30), 2.5, 1.5, 1.5, "metal")
        m.box(6, 1.6, side.z(-30), 1.6, 0.2, 1.0, "hazard", solid=False)
        crate(m, -11, side.z(-12), s=1.4)
        crate(m, 10.5, side.z(-11.5), s=1.2, yaw=side.yaw(30))
        crate(m, 25, side.z(-40), s=1.6)
        crate(m, -26.5, side.z(-44), s=1.6, yaw=side.yaw(10))

        # Small packs on the flanks of the point.
        m.pickup("ammo", -12, 0, side.z(-8.5), "small")
        m.pickup("health", 12, 0, side.z(-8.5), "small")

    m.save(OUT_UNITY, OUT_SERVER)


# ---------------------------------------------------------------------------------------------- ctf_drydock

def ctf_drydock():
    m = MapBuilder("ctf_drydock", "Drydock", mode="ctf",
                   description="Capture the Flag across a dry canal. Steal the enemy flag from the back of their warehouse "
                               "and bring it to your own flag room. Covered bridge in the middle, stairs into the canal on the flanks.")
    m.settings = {"ctf_caplimit": 3, "flag_return_time": 45, "round_time": 900}
    m.environment = {"skyTop": "#6f8fb3", "skyHorizon": "#d6dde2", "ground": "#5d5a55", "sunColor": "#f4f1e8",
                     "sunIntensity": 1.05, "sunPitch": 38, "sunYaw": 150, "ambient": "#8f9aa6",
                     "fogColor": "#c9d2d8", "fogDensity": 0.007}

    # Canal floor + shallow water decal, bridge and its roof.
    m.slab(-40, 40, -4, -3, -8, 8, "concrete_dark")
    m.slab(-40, 40, -3, -2.75, -8, 8, "water", solid=False)
    m.slab(-4, 4, -0.5, 0, -8, 8, "wood")
    for x in (-4, 3.8):
        m.slab(x, x + 0.2, 0, 1.0, -8, 8, "wood_dark")
    m.slab(-4.6, 4.6, 3.6, 4.0, -8.5, 8.5, "roof")
    for x in (-4.2, 4.2):
        for z in (-8.2, 0, 8.2):
            m.cylinder(x, -3, z, 0.5, 6.6, "wood_dark", sides=8)
    m.slab(-44, -40, -4, 10, -74, 74, "rock")
    m.slab(40, 44, -4, 10, -74, 74, "rock")

    for side in m.sides():
        # Dock ground with cut-outs for the flank stairs into the canal.
        m.slab(-40, 40, -4, 0, *side.zr(-74, -12), "concrete")
        m.slab(-26, 26, -4, 0, *side.zr(-12, -8), "concrete")
        m.slab(-40, -30, -4, 0, *side.zr(-12, -8), "concrete")
        m.slab(30, 40, -4, 0, *side.zr(-12, -8), "concrete")
        for sx in (-28, 28):
            m.slab(sx - 2, sx + 2, -4, -3, *side.zr(-12, -8), "concrete_dark")
            m.stairs(sx - 2, sx + 2, -3, 0, *side.zr(-12, -8), "concrete", rise=side.rise("out"), steps=12)
        m.slab(-44, 44, -4, 10, *side.zr(-78, -74), "rock")
        # Canal edge bollards (cover for snipers).
        for bx in (-18, -10, 10, 18):
            m.cylinder(bx, 0, side.z(-9), 0.6, 0.9, "metal_dark", sides=10)

        # Warehouse (the flag fort): two floors, front doors, upper balcony.
        fz0, fz1 = side.zr(-64, -38)
        front = "n" if side.team == "red" else "s"
        m.walls(-15, 15, fz0, fz1, 0, 8.5, 0.6, side.mat("{team}_wall"),
                doors=[(front, -7, 3.2, 3.4), (front, 7, 3.2, 3.4), (front, 0, 4.0, 3.8), (front, -12.2, 2.4, 2.8, 4.6), (front, 12.2, 2.4, 2.8, 4.6)])
        m.slab(-15, 15, 8.5, 9.0, fz0, fz1, side.mat("{team}_dark"))
        uz0, uz1 = side.zr(-63.4, -51)
        m.slab(-14.4, 14.4, 4.1, 4.6, uz0, uz1, "concrete")
        for wx0, wx1 in ((-14.4, -10.6), (10.6, 14.4)):
            m.slab(wx0, wx1, 4.1, 4.6, *side.zr(-51, -38.6), "concrete")
        m.stairs(-9.8, -6.8, 0, 4.6, *side.zr(-51, -44), "concrete", rise=side.rise("out"), steps=16)
        m.stairs(6.8, 9.8, 0, 4.6, *side.zr(-51, -44), "concrete", rise=side.rise("out"), steps=16)
        m.slab(-15, 15, 4.1, 4.6, *side.zr(-38, -35), "concrete")
        m.slab(-15, 15, 4.6, 5.6, *side.zr(-35.2, -35), "metal_dark")
        # Flag room at the back of the ground floor (team colour floor, flag, capture zone).
        m.slab(-6, 6, 0, 0.04, *side.zr(-63.4, -55), side.mat("{team}"), solid=False)
        m.entity("flag", 0, 0.04, side.z(-60), team=side.team)
        m.entity("capture_zone", 0, 0.04, side.z(-59), team=side.team, volume=(9, 3, 7))
        m.light(0, 3.6, side.z(-58), color="#fff2d0", range=12, intensity=1.3)
        m.light(0, 7.8, side.z(-45), color="#fff2d0", range=14, intensity=1.0)
        m.pickup("health", 13, 0, side.z(-62), "medium")
        m.pickup("ammo", -13, 0, side.z(-62), "medium")
        m.pickup("health", 0, 4.6, side.z(-62), "small")
        m.pickup("ammo", -12.5, 4.6, side.z(-40), "small")
        # Crates inside for cover.
        crate(m, -4, side.z(-48), s=1.4)
        crate(m, 4.5, side.z(-46.5), s=1.4, yaw=side.yaw(20))

        # Spawn room beside the warehouse, doors toward the canal.
        spawn_building(m, side, -32, -18, -66, -54, doors_x=(-27.5, -22.5), spawn_rows=((-30, -27, -23, -20), (-63, -59.5)))

        # Shipping containers in the yard.
        m.box(-22, 1.3, side.z(-28), 2.5, 2.6, 6.2, "container_rust")
        m.box(-22, 3.9, side.z(-27.5), 2.5, 2.6, 6.2, "container_blue", yaw=side.yaw(8))
        m.ramp(-24, -20, 0, 2.6, *side.zr(-37, -31.1), "metal", rise=side.rise("in"))
        m.box(21, 1.3, side.z(-24), 6.2, 2.6, 2.5, "container_green")
        m.box(25, 1.3, side.z(-31), 2.5, 2.6, 6.2, "container_rust", yaw=side.yaw(-6))
        crate(m, 12, side.z(-18), s=1.3)
        crate(m, -12, side.z(-17), s=1.3, yaw=side.yaw(25))
        m.pickup("health", 30, 0, side.z(-20), "small")
        m.pickup("ammo", -30, 0, side.z(-20), "small")
        lamp(m, -8, side.z(-33))
        lamp(m, 8, side.z(-33))

    m.save(OUT_UNITY, OUT_SERVER)


# ---------------------------------------------------------------------------------------------- cp_mesa

def cp_mesa():
    m = MapBuilder("cp_mesa", "Mesa", mode="cp",
                   description="Symmetric three-point Control Points. Each team starts owning the point in front of its base; "
                               "fight for the central mesa, then push into the enemy's last point to win.")
    m.settings = {"cp_mode": "symmetric", "round_time": 0}
    m.environment = {"skyTop": "#3d86d4", "skyHorizon": "#f6d7a8", "ground": "#8a6a48", "sunColor": "#ffe8c4",
                     "sunIntensity": 1.4, "sunPitch": 55, "sunYaw": 240, "ambient": "#9a8f86",
                     "fogColor": "#ecd4b0", "fogDensity": 0.005}

    m.slab(-34, 34, -1, 0, -70, 70, "sand")
    m.slab(-38, -30, 0, 12, -70, 70, "rock")
    m.slab(30, 38, 0, 12, -70, 70, "rock")

    # Central mesa: wide rock platform, ramps from both bases, stairs on the flanks.
    m.slab(-7, 7, 0, 1.6, -7, 7, "rock")
    m.slab(-6, 6, 1.6, 1.63, -6, 6, "hazard", solid=False)
    m.control_point(0, 1.6, 0, name="the Mesa", index=1, captime=12, volume=(10, 3, 10))
    m.stairs(-11, -7, 0, 1.6, -2, 2, "rock", rise="+x", steps=7)
    m.stairs(7, 11, 0, 1.6, -2, 2, "rock", rise="-x", steps=7)
    for x in (-5.5, 5.5):
        m.box(x, 2.35, 0, 1.0, 1.5, 3.0, "concrete_dark")

    for side in m.sides():
        m.slab(-38, 38, 0, 12, *side.zr(-74, -70), "rock")
        m.ramp(-3, 3, 0, 1.6, *side.zr(-13, -7), "rock", rise=side.rise("in"))
        spawn_building(m, side, -9, 9, -66, -53, doors_x=(-4.5, 4.5), spawn_rows=((-6, -2, 2, 6), (-60, -56.5)))

        # Last point: walled courtyard in front of spawn.
        cz = -38
        m.slab(-5, 5, 0, 0.4, *side.zr(cz - 5, cz + 5), "wood")
        m.ramp(-2, 2, 0, 0.4, *side.zr(cz + 5, cz + 7), "wood", rise=side.rise("out"))
        m.control_point(0, 0.4, side.z(cz), name=("Red Base" if side.team == "red" else "Blue Base"),
                        index=0 if side.team == "red" else 2, owner=side.team, captime=14, volume=(9, 3, 9))
        m.walls(-14, 14, *side.zr(cz - 9, cz + 9), 0, 3.2, 0.6, "plaster",
                doors=[("n" if side.team == "red" else "s", 0, 4.0, 3.2), ("n" if side.team == "red" else "s", -9, 2.6, 2.8),
                       ("n" if side.team == "red" else "s", 9, 2.6, 2.8), ("s" if side.team == "red" else "n", -7, 2.6, 2.8),
                       ("s" if side.team == "red" else "n", 7, 2.6, 2.8)])
        m.pickup("health", 12, 0, side.z(cz - 6), "medium")
        m.pickup("ammo", -12, 0, side.z(cz - 6), "medium")
        m.light(0, 3, side.z(cz), color="#ffe0b0", range=12, intensity=1.0)

        # Rock outcrops and cover in the approach.
        m.box(-18, 1.6, side.z(-22), 6, 3.2, 4, "rock", yaw=side.yaw(20))
        m.box(17, 1.2, side.z(-18), 5, 2.4, 5, "rock", yaw=side.yaw(-15))
        m.box(-9, 0.6, side.z(-17), 3, 1.2, 1.0, "concrete_dark")
        m.box(9, 0.6, side.z(-26), 3, 1.2, 1.0, "concrete_dark")
        crate(m, -24, side.z(-48), s=1.5)
        crate(m, 23, side.z(-50), s=1.5, yaw=side.yaw(30))
        m.pickup("health", -22, 0, side.z(-12), "small")
        m.pickup("ammo", 22, 0, side.z(-12), "small")
        lamp(m, -6, side.z(-48))
        lamp(m, 6, side.z(-48))

    m.save(OUT_UNITY, OUT_SERVER)


# ---------------------------------------------------------------------------------------------- tdm_proving

def tdm_proving():
    m = MapBuilder("tdm_proving", "Proving Grounds", mode="tdm",
                   description="Small team deathmatch arena for warm-ups and testing weapons. First team to 25 kills wins.")
    m.settings = {"frag_limit": 25, "round_time": 600}
    m.environment = {"skyTop": "#5a7fb0", "skyHorizon": "#dfe6ea", "ground": "#55595e", "sunColor": "#ffffff",
                     "sunIntensity": 1.15, "sunPitch": 60, "sunYaw": 30, "ambient": "#9aa3ad",
                     "fogColor": "#d3dbe0", "fogDensity": 0.003}
    m.slab(-22, 22, -1, 0, -30, 30, "concrete")
    m.slab(-24, -22, 0, 5, -30, 30, "concrete_dark")
    m.slab(22, 24, 0, 5, -30, 30, "concrete_dark")
    for x in range(-20, 21, 4):
        m.slab(x - 0.02, x + 0.02, 0, 0.01, -30, 30, "black", solid=False)
    # Centre tower with two ramps.
    m.slab(-3, 3, 0, 2.5, -3, 3, "metal")
    m.ramp(-3, 3, 0, 2.5, -9, -3, "metal", rise="+z")
    m.ramp(-3, 3, 0, 2.5, 3, 9, "metal", rise="-z")
    m.pickup("health", 0, 2.5, 0, "large")
    for side in m.sides():
        m.slab(-24, 24, 0, 5, *side.zr(-32, -30), "concrete_dark")
        for x in (-12, -4, 4, 12):
            m.spawn(side, x, 0, -26, yaw=0)
            m.spawn(side, x + 2, 0, -24, yaw=0)
        m.entity("resupply", 0, 0, side.z(-28.5), team=side.team, yaw=side.yaw(0), volume=(4, 2.5, 2))
        m.slab(-2, 2, 0, 2.2, *side.zr(-30, -29.4), "metal_dark")
        m.slab(-2, 2, 2.2, 2.35, *side.zr(-30, -29.4), side.mat("{team}_trim"))
        for x in (-14, 14):
            m.box(x, 1.25, side.z(-12), 1.2, 2.5, 6, "concrete_dark")
        crate(m, -7, side.z(-16), s=1.4)
        crate(m, 7.5, side.z(-15), s=1.4, yaw=side.yaw(35))
        crate(m, 18, side.z(-4), s=1.6)
        m.pickup("ammo", -18, 0, side.z(-6), "medium")
        m.pickup("health", 18, 0, side.z(-10), "medium")
        m.light(0, 4, side.z(-24), color="#e8f0ff", range=14, intensity=1.2)
    m.save(OUT_UNITY, OUT_SERVER)


if __name__ == "__main__":
    koth_ridgeline()
    ctf_drydock()
    cp_mesa()
    tdm_proving()
