# Making levels

There are three ways to make TF_VR maps, and they all produce the same file: a `tfvr-map` JSON file.

1. **Level Creator in Unity** (`TF_VR > Level Creator`): place and shape geometry visually, then play-test with one click.
2. **Ask Claude in chat**: describe the map you want. The format is plain JSON, so complete, playable maps can be
   written directly. The four built-in maps were made this way (see `tools/mapgen/maps.py`).
3. **Code or hand-edit**: `tools/mapgen/mapkit.py` is a small Python helper for symmetric maps.
   Or open the JSON in any editor; comments and trailing commas are allowed.

## Can you create fully polished levels from a chat session?

**Playable and well-designed, yes. Fully art-polished, not yet.** Here's what's realistic:

- **Yes, from chat:** complete layouts with good flow and sightlines: spawn rooms with resupply lockers and
  team-only force-field doors, routes and flanks, high ground, cover, chokepoints, health and ammo placement, objectives
  (KOTH, control points, CTF), lighting, sky, sun and fog, plus a consistent stylized material palette
  (concrete, brick, planks, metal, rock, hazard stripes, team trims…). Iterating is fast: "make the mid point higher",
  "add a flank route on the left", "the Blue spawn is too far from the point".
- **Not from chat alone:** custom 3D models (detailed props, characters, weapons), hand-painted textures, and baked
  lighting. That needs art tools (Blender, ProBuilder, Substance) or asset packs. The map format is ready for that
  next step: brushes give you the playable blockout, and decorative art can be layered on top later.

In practice: **we can make the maps playable and fun from chat, then you polish the art over time.**

## The Level Creator (Unity editor)

Open `TF_VR > Level Creator`.

- **New map** starts a scene with ground, a control point and spawns. **Open map...** loads any `.json`.
- **Brushes:** Box, Ramp, Stairs, Cylinder, Wall, Floor, Crate. Pick a material first. A brush's **scale is its size
  in meters**, so move, rotate and scale it with Unity's normal tools. Ramps and stairs rise toward their blue (+Z) arrow.
- **Entities:** spawns, control points, flags, capture zones, health and ammo (S/M/L), resupply lockers, spawn rooms,
  lights, hurt zones (pits). Select one to set its team, trigger size and props in the Inspector.
- **Mirror selection to other team:** build Red's half, select it all, click, and Blue's half appears. Teams, team
  materials, door blockers and spawn facing are all swapped for you.
- **Snap selection to grid**, **Validate** (spawns per team, objectives for the mode, spawns stuck in walls…).
- **Save (built into game)** writes `Assets/TFVR/Resources/Maps/<name>.json`, so the map ships with the game.
  It also copies the map to your player maps folder, so **Create Server** can host it.
- **▶ Play-test** saves, enters Play Mode, and hosts a listen server on the map with bots so you're in it right away.
- To put a map on a dedicated server, copy the `.json` into the server's `tfvr/maps/`. Players who don't have it
  download it automatically when they join.

## Map format reference (`tfvr-map` v1)

Units are meters, +Y is up, and +Z is "forward" (Unity coordinates). Players are 1.75 m tall. Doors should be about
2.5 m tall and 2-3 m wide, and steps can be at most 0.45 m.

```jsonc
{
  "format": "tfvr-map", "version": 1,
  "name": "koth_example",            // file name; prefix sets the default mode: koth_, cp_, ctf_, tdm_
  "title": "Example", "author": "you", "description": "One line about the map",
  "mode": "koth",                    // koth | cp | ctf | tdm
  "settings": { "koth_timer": "180", "koth_unlock": "30" },
  "environment": {
    "skyTop": "#3f7fcf", "skyHorizon": "#f1d9b0", "ground": "#6e5c45",
    "sunColor": "#fff0d4", "sunIntensity": 1.3, "sunPitch": 47, "sunYaw": 215,
    "ambient": "#8b98a8", "fogColor": "#e3d6bf", "fogDensity": 0.004
  },
  "materials": [ { "id": "my_teal", "color": "#2a9d8f", "pattern": "metal", "scale": 0.5, "smoothness": 0.5 } ],
  "brushes": [
    { "shape": "box",   "pos": [0, -0.5, 0], "size": [60, 1, 120], "mat": "grass" },
    { "shape": "wedge", "pos": [0, 0.5, -6.5], "size": [4, 1, 3], "mat": "concrete" },          // ramp rising toward +Z
    { "shape": "stairs","pos": [16, 1.5, -6], "size": [3, 3, 6], "rot": [0, 0, 0], "steps": 12, "mat": "wood" },
    { "shape": "cylinder", "pos": [7, 2.25, 7], "size": [1, 4.5, 1], "sides": 10, "mat": "concrete_dark" },
    { "shape": "box", "pos": [-4.5, 1.5, -47.25], "size": [2.6, 3, 0.5], "mat": "forcefield_red", "blocks": "blue" }
  ],
  "entities": [
    { "type": "spawn", "team": "red", "pos": [-6, 0.05, -54], "yaw": 0 },
    { "type": "control_point", "pos": [0, 1, 0], "size": [8, 3, 8], "props": { "name": "the Ridge", "index": "0" } },
    { "type": "health", "pos": [12, 0, -8.5], "props": { "size": "small" } }
  ]
}
```

### Brushes

| Field | Meaning |
|---|---|
| `shape` | `box`, `wedge` (ramp, highest at local +Z), `cylinder`, `stairs` (rises toward local +Z) |
| `pos` | center of the brush |
| `size` | full size in meters (x, y, z) |
| `rot` | Euler degrees (Unity order). Usually only yaw: `[0, 90, 0]` |
| `mat` | material id (below) or a custom id from `materials` |
| `solid` | `false` = decoration only (no collision), e.g. painted floor lines |
| `blocks` | `"red"` / `"blue"`: only that team collides (spawn-room doors that keep enemies out) |
| `steps`, `sides` | stair step count and cylinder side count |
| `tint` | optional color override, `"#rrggbb"` |

**Built-in materials:** `concrete` `concrete_dark` `plaster` `brick` `wood` `wood_dark` `metal` `metal_dark` `rust`
`grass` `dirt` `sand` `rock` `roof` `hazard` `water` (transparent) `glow` `black` `white` `grid`
`red` `red_dark` `red_trim` `red_wall` `blue` `blue_dark` `blue_trim` `blue_wall` `forcefield_red` `forcefield_blue`
`container_rust` `container_blue` `container_green`.
**Patterns for custom materials:** `plain concrete plaster brick planks siding metal rust grass dirt sand rock roof hazard stripes grid container water`.

### Entities

| Type | Team | Size (trigger) | Props |
|---|---|---|---|
| `spawn` | red/blue | – | facing = `yaw` |
| `control_point` | – | capture zone, default 6×3×6 | `name`, `index` (capture order), `owner` (red/blue/none), `captime` (s) |
| `flag` | red/blue | – | the flag's home |
| `capture_zone` | red/blue | default 4×3×4 | where *that* team scores with the enemy flag |
| `health`, `ammo` | – | – | `size`: small (20%) / medium (50%) / large (100%); respawn after 10 s |
| `resupply` | red/blue | default 2.2×2.5×1.6 | full health and ammo, team only |
| `spawn_room` | red/blue | default 8×4×8 | changing class inside respawns you instantly |
| `light` | – | – | `color`, `range`, `intensity` |
| `hurt` | – | default 4×2×4 | `damage` per second (1000 = instant death, for pits) |

Trigger volumes are axis-aligned boxes. `pos` is the center of the volume's floor.

### Game modes and settings

- **koth** (King of the Hill): exactly one `control_point`. Settings: `koth_timer` (s), `koth_unlock` (s).
- **cp** (Control Points): points ordered by `index`.
  - *Symmetric* (e.g. 3CP/5CP): each team owns the points on its side (`owner`). You can capture the next point
    toward the enemy, and owning every point wins.
  - *Attack/defend*: set `"cp_mode": "attack_defend"` and `"defenders": "red"`. Attackers capture in order.
    Settings: `setup_time`, `round_time`, `capture_add_time`.
- **ctf**: one `flag` per team plus one `capture_zone` per team. Settings: `ctf_caplimit`, `flag_return_time`, `round_time`.
- **tdm**: spawns only. Settings: `frag_limit`, `round_time`.

## Design tips for VR

- Keep routes readable and avoid long drops or forced vertical movement, since motion comfort matters.
  Use ramps more than ladders. Stairs work well.
- Typical sizes: corridors 3-4 m wide, doors 2.6 m, cover 1.2 m (crouch-height in VR is "real" crouching).
- A KOTH map about 70 m spawn-to-spawn takes roughly 12 s to cross at medium class speed.
- Give each spawn room 2+ exits, and put a force field (`blocks`) in every doorway.
- Always run **Validate**. It catches spawns inside walls and missing team spawns or objectives.
