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
- **Menus are a touch display in VR** (owner 2026-12-06, playtest pending): while a menu is open the hands become **Quest 3
  controllers of the real size** (owner 2026-12-08, `ControllerModel.cs`, our own shape; the front edge touches) and the weapon is put away; tap buttons, swipe lists, drag sliders; text is typed on a **physical touch keyboard**
  with both hands. The laser + trigger works **at the same time, at any distance** (owner 2026-12-08). The screen and its stand
  are **solid** (owner 2026-12-08): keep them over 0.3 m from the body or they push the player. `TouchHands.cs` (`Tuning`), `TouchKeyboard.cs`,
  size and place: `MenuScreen.Touch`. Only the HUD layout page lies down like a desk, so the example HUD shows above it. The example
  HUD follows the head like the real one (2026-12-08: holding it level while you look down felt like a bug to the owner).
- **Checking VR things without a headset**: `Runtime/Dev/PretendHeadset.cs` plays a script of head, hand, button and finger
  moves in a real build, takes pictures and checks what is on screen.
- All weapons (minigun included) mount on the aim ray (`PlayerRig.WeaponMount`) so the barrel points where shots go.
- Build things **modular and data-driven**: new weapon/class behavior as `WeaponDef`/`ClassDef` fields (tunable in
  gamedefs.json), tuning constants grouped in one place (e.g. `HandReload.Tuning`). The owner revises often.
- Stats reference for the owner: `docs/STATS.md` (regenerate from `GameDefs.ToMarkdown()` when numbers change).
- Weapons should feel clean, open and responsive; the owner likes the current feel and the menu look.
- Air control: blast jumps (and every Runner jump, `ClassDef.AirSteerOnly`) only turn momentum, never add it;
  back-stick brakes gently then harder, full stop in 1.5 s (`PlayerMotor.Tuning`).
  **The stick overrides momentum completely** (owner, 2026-12-05): `ClassDef.Accel` defaults to
  `ClassDef.InstantAccel` (ground speed = stick, no acceleration curve), and the Runner's `AirAccel` is instant too
  (ordinary jumps: a pushed stick sets air speed, up to run speed; blast jumps stay steer-only). Lower numbers bring
  back gradual acceleration.

- In-game HUD: **Helmet** look is the default (pale cyan, corner brackets); the original look stays as **Classic**
  (Settings, "Helmet HUD" off). The owner loves the close-up elements.
- VR HUD rules (owner, 2026-12-06, playtest pending; replaces the old "20 m away, one eye per side"): **bars and symbols
  sit close** (0.7 m), **anything you read sits far away** (20 m), **everything shows to both eyes**, and **nothing in the
  middle of the view**. Kill feed at the top, timer at the bottom. All of it is adjustable in Settings > HUD layout
  (direction, distance, size, which eye), with a live example HUD while you adjust. Defaults: `HudLayout.Parts`; only
  what a player changed is saved. A new HUD element = a new `HudPart` there. Parts are drawn over everything by the
  `TFVR/HudEye` shader in `Resources/TFVR/`.
  Why not one eye: near the middle both eyes look at the same spot, so a part only one eye gets competes with the other
  eye's picture and flickers, text most of all.
- Bars (owner, 2026-12-06): one colour code for health, shield and ammo (`Hud.BarLook`): **blue** = fine, yellow, pulsing
  red, **green = overhealed**. Ammo is **symbols** (one per round, ten blocks for big clips, no numbers) and a thin amber
  bar for the spare ammo. The "Charge" part above it shows the barrier shield's energy or a heal beam's charge (gold
  shield = protects, green star = crits).- Multi-kill callouts (2026-12-05, playtest pending): kills within **1 s** of each other (owner's choice) chain into
  DOUBLE KILL / TRIPLE KILL / RAMPAGE / ANNIHILATION / UNSTOPPABLE, spoken by a deep announcer (WARLORD pack by
  VoiceBosch, CC-BY-SA 4.0, `Resources/TFVR/Callouts/`) over a synthesized stinger, plus HUD callout (VR: right
  column, below the announcements), visor flash, world text and haptic rhythm (`MultiKill.Tuning`, `Hud.CalloutLook`).
  Kills from one blast are grouped and celebrated once (owner liked this). `Callouts/<name>.wav` next to the exe
  overrides a clip. The owner wants these to be maximally rewarding ("maximize the dopamine").
- **Third-party assets** (anything not made in code) must be listed with author, source and license in
  `docs/CREDITS.md`; prefer CC0 / CC-BY, and note share-alike terms. Needed for the Steam release credits.
- This is **beta development**: the owner may later restart from a clean codebase built from the features proven here,
  so keep each feature's behaviour, tuning and the owner's decisions written down (here and in docs/).
- Haptics all go through `Runtime/Core/Haptics.cs` (merged per hand, OpenXR haptic actions, stopped on boot/focus).
- Internet play (port forwarding, master server) is **parked until Steam's networking tools** are integrated; the code
  stays but don't spend effort on it. LAN and same-PC testing only for now.

## Class roles (the owner's vision, 2026-12-05)
Internal names: Runner = scout, Rocketeer = soldier, Bulwark = heavy, Mender = medic, Bomber = demo,
Marksman = sniper. Engineer is wanted but not designed yet; the owner wants to design his buildings. Design sheet with the open
questions: `docs/ENGINEER.md`. The game has room for up to 16 classes (2026-12-08, `ClassTests.cs`); buildings don't exist yet.
- Heavy: meat shield (1.5x body) that forces enemies out of his path. The barrier shield moved to the Mender. His second
  melee is the **Blast Door** (owner 2026-12-06, replaces Iron Mitts, playtest pending): a solid hand-held shield that covers
  the body up to the chin, no speed bonus, and the controller has **heavy inertia** (`HeldShield`: limited arm strength, so it
  trails the hand; walking and stick turning carry it along). It stops bullets, projectiles, blasts and melee from the front,
  never breaks, and still hits (45). Our choices, the owner only set size, speed and inertia: never breaks, blocks blasts fully.
  Size and weight: the `HandShield` block in `Roster/Bulwark.cs`; shape: `Shared/Game/HandShield.cs`. The client sends the
  place of the shield, not of the controller, and for others and the server it is 1.5x like his body.
- Mender. The **Special** button (default: off-hand / left trigger) does the medi gun's special (2026-12-06, playtest
  pending):
  - **Guardian Beam** (stock) and **Fury Beam** are replicas of TF2's stock medi gun and Kritzkrieg, built from scratch at
    the owner's request (the old Heal Beam is gone); names, look and sounds are our own because of the Steam release.
    Healing fills a charge (40 s / 32 s), Special uses it for 8 s. Guardian: nothing hurts medic and patient, blasts still
    shove, no capturing or flag carrying (but they block), wears off 1 s after the beam lets go. Fury: every shot of the
    patient crits (not the medic's), ends the moment the beam lets go. Numbers: `BeamCharge*` in `Roster/Mender.cs`; rules:
    `ChargeTuning` / `UpdateBeamCharge` in `ServerCore/GameServer.Combat.cs`; glow: `ProtectGlow`. Kept from before,
    TF2 doesn't have it: the beam chain (the medic is flung along with a blasted patient).
  - **Triage Beam** is **always on** (`WeaponDef.BeamAlwaysOn`, heals with no trigger held), auto-targets the most injured
    teammate in range, gives **1.5x walk speed** while out (owner 2026-12-06, was 2x), and **holding its main trigger holds
    the shield open** (`WeaponDef.ShieldOnFire`; Special does too, and is the button with other weapons out). It was a
    toggle before; the owner wants **hold**. It carries the
    **barrier shield** (`WeaponDef.Shield`, a `ShieldSpec`): a curved 100-degree wall (owner 2026-12-08, was 60) around the body steered by the
    off hand (0.8 m when pointing up/down, 3.75 m level, 3.2 m tall, raised 0.2 m), trailing the hand with
    turret-like smoothing (`ShieldAim`, same on client and server). A 10,000 energy bar drains
    while open and from every hit it stops; hitting zero forces a cooldown and gives a brief retreat resist, and then it
    takes a new press.
    Shape: `Shared/Game/ShieldWall.cs`; numbers: the `Shield = new ShieldSpec {...}` block in `Roster/Mender.cs`;
    server: `UpdateShield`/`DamageShield` in `ServerCore/GameServer.Combat.cs`.- Crits (2026-12-05): x3 damage, no distance falloff (`GameConstants.CritMultiplier`). Random chance per weapon
  (`WeaponDef.CritChance`, default 2% guns / 15% melee), cvar `tf_weapon_criticals 0` turns random crits off; the
  Fury Beam's crits always work. They must look and sound **flashy** (`Effects.CritLook`).
- Heavy's second minigun, the **Quickspin** (owner 2026-12-08, playtest pending): like TF2's Tomislav taken further. No spin-up, few hard
  bullets, tight spread, half the minigun's DPS up close, about 3x its damage at 30 m, poor against crowds.
- Also 2026-12-08: Twin Burst 18 pellets (was 14, 25 for a day), Pinpoint rockets 50 m/s (was 34), stock grenades 120 splash in the middle and 50 at
  the edge (`WeaponDef.SplashEdge`, was 100 and 50), 3.2 m (was 2.8).
- **Holding jump** jumps again on every landing (owner 2026-12-08, **on trial, may be reverted**: `PlayerMotor.Tuning.HoldToJump = false`);
  mid-air jumps always take a new press.
- **Landing slide** (owner 2026-12-08: "let nicely timed jumps slide you", playtest pending): pressing jump just as you land (0.2 s before
  to 0.1 s after) slides you on instead of jumping: 1.4x the landing speed up to 1.4x run speed, a blast jump keeps its speed, slowing
  to run speed over 0.9 s. Sideways stick bends it, back-stick ends it, jumping out keeps the speed. `PlayerMotor.Tuning.Slide*`; off: `LandingSlide = false`.
- Demo: lays walls of damage behind the heavy, or lands high-damage direct hits. Grenade/sticky jumps fling like
  rocket jumps (2026-12-05: `WeaponDef.SelfKnockback` 1.1-1.25 plus the soldier's airborne multipliers); demo jumps
  still cost health (only the soldier's are free).
- Scout: flanks, dodges, surgically removes enemies. Second jump = first jump (2.2 m, owner 2026-12-05).
- Shotguns: 2026-12-05 every shotgun's spread widened about 20% (3.2 to 3.8, Riot Scatter 4.5 to 5.3); the scout's
  Scattergun and Twin Burst and the single-slug Slug Gun unchanged.
- Rocket launcher (owner 2026-12-08, **on trial, may be reverted**): held at the front of the tube, which reaches back over the
  shoulder, so the muzzle is at the hand, where rockets start. `WeaponModels.LauncherBack` (0 = the old one).
- Soldier: "goes apeshit". Free rocket jumps: no self-damage unless the blast also hits an enemy.
- Sniper: CoD-style quickscoping / pure gunplay. Rifles (owner: "as realistic, as fun, as crazy as possible", playtest
  pending): a real magnifying VR scope (`WeaponDef.ScopeZoom`, Charge Rifle 6x, Snap Rifle 3x;
  picture only when your eye is behind the eyepiece; desktop: hold right mouse), **one round in the gun** that you load by
  hand (owner 2026-12-06; the bolt stays open while it is empty), recoil kick and a racking bolt, a
  charge bar and ping in the scope, bullets that pierce bodies (`Pierce`, collaterals) and shove targets
  (`HitKnockback`, scaled by charge), heavy lingering vapour trails, and style kill callouts (HEADSHOT, NO SCOPE,
  QUICKSCOPE, COLLATERAL, MIDAIR, LONG SHOT + distance; `MultiKill.Tuning.Styles`). Scope/feel numbers:
  `SniperRifle.Tuning`. Voice lines (2026-12-07, WARLORD pack): headshot, plus the closest stand-ins for no scope, quickscope, midair and long shot; any can be
  replaced with `Callouts/headshot.wav` etc. next to the exe.
  Class stats (health, speed, secondary) still open.
- **See-through materials**: `MaterialLibrary.Unlit` / `NewUnlitInstance` are only see-through below alpha 0.99. A 0.99
  crosshair layer was a solid black plate that hid the whole scope picture (2026-12-06).- Medic: the owner isn't sure the class is fun yet. A big bubble shield was rejected because it isolates him; the
  barrier wall and the two charge beams (above) are the current answer. He also has the beam chain and speed match.
Open questions: demo health vs soldier, medic rework, sniper class stats, engineer. Ask before building these.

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
- **Admin cheats** (owner 2026-12-06, for testing): `god`, `fly`, `infammo`, also as buttons on the Server Admin page. Off until
  the host or the server console sets `sv_cheats 1`; admins only; announced in chat. `ServerCore/GameServer.Cheats.cs`.
  Must be left out of a public release: **`docs/RELEASE_CHECKLIST.md`**, which also lists the known anti-cheat gaps.
- The owner worries about unnecessary changes causing new bugs: keep bug fixes small and in their own commit, separate from
  features, each with a test that failed before the fix where a server test can show it.
- **Server tests** (2026-12-06): `powershell -ExecutionPolicy Bypass -File Server\run-tests.ps1 [name filter]` plays the
  real server with pretend players in a few seconds. For a bug: first write a test that shows it, then fix it, and run
  all tests before every build. `Server/TFVR.Tests/` (`[Test("what the player would notice")]`).
- The server clock (`GameServer.Now`) restarts at 0 on every map. Any stored time must restart too: put new time fields
  in `ServerPlayer.RestartClock` (a missed one broke reloading and chat after a map change; a test guards it).
- "Hands move like honey", no stick, no vibration (2026-12-06): SteamVR had swapped the controllers for hand tracking
  (Steam Link's "Enable Hand Tracking Passthrough", 25 times in one session). Not a game bug; `ControllerWatch` logs
  "Controllers: ... lost" and shows a hint. Look for that line first when the owner reports tracking trouble.
  The owner switched that setting off on 2026-12-07; not yet known whether the trouble is gone.
- When the game misbehaves on the PC, ask for `C:\Users\<you>\AppData\LocalLow\TF_VR\TF_VR\Player.log`.

## Status (update as things are confirmed)
- 2026-12-04: Windows build confirmed working by the owner on the PC.
- Not yet tried on real hardware: dedicated server .exe on the PC, outside-network players, native Quest APK.
