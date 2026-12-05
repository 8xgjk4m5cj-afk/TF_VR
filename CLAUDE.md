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

## Working agreements
- Commit after each round of changes that works, so we can roll back. Ask before pushing.
- Build outputs (`TF_VR/Builds/`, `Server/dist/`) are gitignored; never commit them.
- If the Unity editor has the project open (check `TF_VR/Temp/UnityLockfile`), build from a copy of the project in
  a scratch folder, never by touching the open project's `ProjectSettings/`.
- Windows game build from the Mac (Mono): `Unity -batchmode -nographics -quit -projectPath <copy> -buildTarget Win64
  -executeMethod TFVR.EditorTools.BuildTools.BatchBuildWindows`, then zip `Builds/Windows` without
  `*_BurstDebugInformation_DoNotShip` as `TF_VR/Builds/TF_VR-Windows-<version>.zip` for the owner to copy to the PC.
- Gameplay numbers (class speed, jumps, health, weapons) live in `TF_VR/Assets/TFVR/Shared/Game/GameDefs.cs`
  (built-in defaults) and can be overridden per server in `tfvr/cfg/gamedefs.json` without a rebuild.
- Shared/ and ServerCore/ are compiled by both Unity and the .NET server: keep them netstandard2.1 / C# 9, no UnityEngine.
- When the game misbehaves on the PC, ask for `C:\Users\<you>\AppData\LocalLow\TF_VR\TF_VR\Player.log`.

## Status (update as things are confirmed)
- 2026-12-04: Windows build confirmed working by the owner on the PC.
- Not yet tried on real hardware: dedicated server .exe on the PC, outside-network players, native Quest APK.
