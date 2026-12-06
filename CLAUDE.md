# TF_VR - notes for Claude

TF2-inspired multiplayer VR class shooter (Unity 6000.4.10f1, URP, OpenXR) plus a TF2-style dedicated server.
Read README.md and docs/ (ARCHITECTURE, SERVER, PLATFORMS, LEVEL_CREATION) for how things fit together.

## The owner
- Not a programmer: plays, describes what feels wrong, and Claude finds and changes the code. Explain in plain words,
  give exact steps, and do the build/packaging work for them.
- Machines: **Mac** (development, desktop-mode testing) and **Windows PC** (Ryzen 5 5600X, RTX 3060 12 GB, 16 GB RAM)
  for **Quest 3 over Steam Link** and for hosting the dedicated server. Steam Link VR is Windows-only.
- Goal: release on the **Steam store** eventually, so names/art must become original (no Valve trademarks).

## Design rules the owner has set
- **Flight** (boot world, future jetpacks/flight items) is **controller-directed in 3D** (off-hand pointer);
  **walking** is **head-directed and flat**. Use `PlayerMotor.Flying` for any new flight.
- The boot-world **menu screen stays locked in the world**; only X / Recenter moves it.
- All weapons (minigun included) mount on the aim ray (`PlayerRig.WeaponMount`) so the barrel points where shots go.
- Build things **modular and data-driven**: new weapon/class behavior as `WeaponDef`/`ClassDef` fields (tunable in
  gamedefs.json), tuning constants grouped in one place (e.g. `HandReload.Tuning`). The owner revises often.
- Stats reference for the owner: `docs/STATS.md` (regenerate from `GameDefs.ToMarkdown()` when numbers change).
- Weapons should feel clean, open and responsive; the owner likes the current feel and the menu look.
- Air control: blast jumps (and every Runner jump, `ClassDef.AirSteerOnly`) only turn momentum, never add it;
  back-stick brakes gently then harder, full stop in 1.5 s (`PlayerMotor.Tuning`).
  **Playtest pending (2026-12-05):** commit 8fe8bb2 added `ClassDef.Accel` (ground, all 40 -> 80, Runner 120) and
  `ClassDef.AirAccel` (Runner 40: ordinary jumps accelerate up to run speed; blast jumps stay steer-only). If the owner
  rejects it, `git revert 8fe8bb2`; if he keeps parts, tune the numbers in GameDefs.cs instead.

- In-game HUD (2026-12-05): **Helmet** look is the default (pale-cyan clusters angled toward the eye, `Hud.HelmetTuning`);
  the original look stays as **Classic** (Settings → "Helmet HUD" off). In VR the HUD draws over everything (shield,
  walls). Playtest pending: if the owner rejects the helmet look, default `AppSettings.HelmetHud` to false.
- Internet play (port forwarding, master server) is **parked until Steam's networking tools** are integrated; the code
  stays but don't spend effort on it. LAN and same-PC testing only for now.

## Class roles (the owner's vision, 2026-12-05)
Internal names: Runner = scout, Rocketeer = soldier, Bulwark = heavy, Mender = medic, Bomber = demo,
Marksman = sniper. Engineer is wanted but not designed yet; the owner wants to design his buildings.
- Heavy: meat shield (1.5x body) that forces enemies out of his path. No shield any more (it moved to the Mender).
- Mender barrier (2026-12-05, playtest pending), his stand-in for an uber charge: a flat translucent wall, 60 degrees
  wide, steered by the off hand around his body (`Shared/Game/ShieldWall.cs`, same geometry on client and server).
  Pointing the hand level puts it 2.5 m out; pointing up or down pulls it in to 0.8 m. Alt-fire raises it, and
  **once up it stays up until it breaks** (the owner wants it used until broken, not toggled; it also wears down
  slowly, `ShieldDrain`). It has its own HP instead of a timer; when it breaks the Mender alone gets brief damage
  resistance to retreat, then it recharges (slow when empty, faster as it fills) and can be raised again when full. Server logic: `UpdateShield`/`DamageShield` in `ServerCore/GameServer.Combat.cs`;
  numbers are the `Shield*` fields in `Roster/Mender.cs`.
- Demo: lays walls of damage behind the heavy, or lands high-damage direct hits.
- Scout: flanks, dodges, surgically removes enemies.
- Soldier: "goes apeshit". Free rocket jumps: no self-damage unless the blast also hits an enemy.
- Sniper: CoD-style quickscoping / pure gunplay, not designed yet.
- Medic: the owner isn't sure he's fun. They rejected a big shield because it isolates him. He has the beam chain and speed match.
Open questions: demo health vs soldier, medic rework, sniper rework, engineer. Ask before building these.

## Working agreements
- Commit after each round of changes that works, so we can roll back. Ask before pushing.
- Build outputs (`TF_VR/Builds/`, `Server/dist/`) are gitignored; never commit them.
- Development is moving to the **Windows PC** (setup: `docs/DEV_SETUP_WINDOWS.md`). GitHub is the bridge between
  machines: work on one at a time, commit and push (after asking) before switching, `git pull` after.
- On the PC: the .NET 10 SDK can be installed (winget), so `Server/build-windows.ps1` builds the dedicated server.
  Build the game from the editor menu **TF_VR → Build → Windows PC VR**, or batchmode with the editor closed.
- If the Unity editor has the project open (check `TF_VR/Temp/UnityLockfile`), build from a copy of the project in
  a scratch folder, never by touching the open project's `ProjectSettings/`.
- Windows game build from the Mac (Mono): `Unity -batchmode -nographics -quit -projectPath <copy> -buildTarget Win64
  -executeMethod TFVR.EditorTools.BuildTools.BatchBuildWindows`, then zip `Builds/Windows` without
  `*_BurstDebugInformation_DoNotShip` as `TF_VR/Builds/TF_VR-Windows-<version>.zip` for the owner to copy to the PC.
  Put `docs/STATS.md` next to `TF_VR.exe` in the zip.
- On the Mac there is no .NET SDK. Compile `Shared` + `ServerCore` + `Server/TFVR.Server` with Unity's bundled
  `NetCoreRuntime/dotnet` + `DotNetSdkRoslyn/csc.dll` for quick server tests.
- Gameplay numbers (class speed, jumps, health, weapons) live in `TF_VR/Assets/TFVR/Shared/Game/Roster/<Class>.cs`,
  one file per class holding its stats and every weapon it can equip (stock + alternates). The field meanings are in
  `WeaponDef.cs` / `ClassDef.cs`; `GameDefs.cs` is the container. Loadouts (2026-12-05, playtest pending): players
  pick one weapon per slot on the class screen ("Loadout"); a weapon belongs to a class/slot through
  `WeaponDef.ClassId`/`Slot`; the server validates picks at spawn (`GameDefs.LoadoutWeaponIndex`). `tfvr/cfg/gamedefs.json` holds per-server **overrides only** (format 2). Older full-copy
  files are moved to `gamedefs.old.json` automatically, because they used to freeze servers on stale numbers.
- Graphics presets (GPU load / fan noise) live in `Runtime/Core/GraphicsQuality.cs`, chosen in Settings.
- Shared/ and ServerCore/ are compiled by both Unity and the .NET server: keep them netstandard2.1 / C# 9, no UnityEngine.
- When the game misbehaves on the PC, ask for `C:\Users\<you>\AppData\LocalLow\TF_VR\TF_VR\Player.log`.

## Status (update as things are confirmed)
- 2026-12-04: Windows build confirmed working by the owner on the PC.
- Not yet tried on real hardware: dedicated server .exe on the PC, outside-network players, native Quest APK.
