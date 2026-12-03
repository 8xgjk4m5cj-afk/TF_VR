# Architecture

```
                 ┌──────────────────────── TF_VR/Assets/TFVR ────────────────────────┐
                 │  Shared/       protocol, map format + geometry, math, JSON,        │
                 │                classes & weapons  (netstandard2.1, no Unity refs)   │
                 │  ServerCore/   the authoritative game server (rules, combat, bots,  │
                 │                networking, RCON, queries, plugins API)              │
                 │  Runtime/      the Unity game client (VR/desktop rig, menus, HUD,   │
                 │                map builder, netcode, effects)                       │
                 │  Editor/       project setup, build menu, Level Creator             │
                 └────────────────────────────────────────────────────────────────────┘
        Unity game (Windows / Quest / Mac)                       Server/ (.NET 10)
   ┌───────────────────────────────────────┐          ┌────────────────────────────────┐
   │ Runtime + Shared + ServerCore         │          │ TFVR_Server.exe = Program.cs + │
   │ "Create Server" runs ServerCore on a  │  TCP+UDP │ ServerCore + Shared (compiled  │
   │ background thread (listen server)     │◄────────►│ from the same source files)    │
   └───────────────────────────────────────┘  27015   │ + plugin loader, console, -master
                                                       └────────────────────────────────┘
```

**One source of truth.** The server project (`Server/TFVR.Server.Core.csproj`) compiles the *same* C# files that
live in the Unity project, so the client and server can never disagree about the protocol, map geometry or weapon
stats. Shared and ServerCore are limited to C# 9 / .NET Standard 2.1 so Unity can compile them too.

## Networking

- **TCP** (reliable): handshake, map download, events (damage, deaths, objectives, chat), fire commands, RCON.
- **UDP** (unreliable, ~45 Hz up / 30 Hz down): player pose and state up, world snapshots down. Snapshots are split
  into parts under the MTU, and each part stands alone. If UDP is blocked, the server switches that client to TCP
  snapshots automatically.
- **Movement is client-authoritative** (it has to be in VR: your real head and hands *are* the input). The server
  checks it: speed limits, no walking into walls, no warping, with rubber-banding via `SetPosition`. Teleports
  carry a `TeleportId` so stale packets are ignored.
- **Combat is server-authoritative.** Hitscan uses **lag compensation**: hitboxes are rewound to the time the shooter
  was seeing. Projectiles are simulated on the server against the same convex brushes the client renders. Splash damage
  checks line of sight and pushes players (rocket and grenade jumps). Melee in VR is a real swing, validated by hand
  speed, reach and line of sight.
- Server browser: Source **A2S** queries (with challenge) on the game port, LAN broadcast, and a master-server list.

## Game flow (server)

`GameRules`: waiting for players → pre-game countdown → (setup) → round → win and humiliation → next round, or
map end (time/win/round limits) → `changelevel` to the next map in `mapcycle.txt`. Modes (`KothMode`, `CpMode`,
`CtfMode`, `TdmMode`) plug into that. Respawns are **wave based** (`mp_respawnwavetime`), like TF2.

Bots navigate with a nav grid generated from the map automatically (multi-level, spawn-door aware, A*), so any map
made in the Level Creator gets working bots without extra setup.

## Client

`GameApp` boots automatically (the Boot scene only holds it). It starts OpenXR manually and falls back to desktop
mode, builds the `PlayerRig`, the fixed `MenuScreen`, the `Hud`, and the blank `MenuWorld`. `ClientSession` handles
everything while connected (map download and cache, interpolation, local player, events). `MapWorld` turns map JSON into
merged meshes and convex colliders. Everything visual is generated in code (materials, textures, sounds, weapon
models), so there are no binary assets to manage yet. Swap in real art whenever you're ready.

## Extending

| You want to… | Do this |
|---|---|
| tune a class or weapon | edit `tfvr/cfg/gamedefs.json` on the server (clients receive it on join) |
| add a new weapon or class (existing kinds) | add entries to `gamedefs.json`, and optionally a model case in `WeaponModels.cs` |
| add server-side rules (announcer, stats, game twists) | write a plugin (`IServerPlugin`), see `Server/Plugins/ExamplePlugin` |
| add a new game mode | subclass `GameModeBase` in `ServerCore/Rules/GameRules.cs` and add it to `GameModeKind` |
| add a map | Level Creator, chat, or `tools/mapgen`, then drop the JSON in `tfvr/maps` |
| change the protocol | edit `Shared/Net/Protocol.cs` and bump `Protocol.Version` (old clients get a clear "update" message) |
