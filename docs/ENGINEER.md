# The engineer: design sheet

The engineer isn't built yet. The owner designs the buildings; this page lists what is ready, what has to be decided, and
what each decision means for the work.

## Ready (2026-12-08)

- A seventh class, and up to 16, fits everywhere: joining, the class screen, loadouts, bots, scoreboard.
  `Server/TFVR.Tests/ClassTests.cs` plays with ten extra classes.
- A new class is one file in `TF_VR/Assets/TFVR/Shared/Game/Roster/` (copy an existing one) and one line in `Roster.cs`.
  His guns and melee weapon can be made from the weapon types that exist.

## Not built

Buildings. Nothing in the game today is an object with its own health that a player owns, so these are new:

1. **The building itself**, on the server: owner, team, health, level, place. Bullets, blasts, melee and the beams must be
   able to hit it, players must bump into it, and bots must notice it and walk around it.
2. **Placing it**: choosing a spot, checking that it fits, and building up over time.
3. **What it does**: a turret aims and shoots, a dispenser heals and gives ammo, a teleporter moves players.
4. **What players see**: model, health bar, sounds, damage, and the owner's own display of his buildings.

Best order: 1 and 2 with a plain box, then one building at a time, each playtested before the next.

## To decide

Suggestions are Claude's, not the owner's. Change anything.

| Question | Suggestion to start from | Owner's decision |
|---|---|---|
| Name (Steam release: not Valve's) | Mechanic | |
| What is he for, in one sentence? | Holds ground the team has taken | |
| Which buildings, and which first? | Turret first, then a dispenser, then a teleporter | |
| How do you place one in VR? | Hold it in your off hand as a small model, point at the floor, pull the trigger | |
| What does building cost? | Scrap that comes back over time and from ammo boxes | |
| How does it go up? | By itself, faster when you hit it with the wrench | |
| Does the turret aim by itself? | Yes, with a slow turn so scouts can dodge it | |
| Can he also aim it by hand? | Later, as a second turret type | |
| Can he pick buildings up and carry them? | Yes, slowly, and unarmed meanwhile | |
| Upgrades? | None at first | |
| How many at once? | One of each | |
| What beats a turret? | Rockets and stickies from out of its range, the sniper, a charged medic pair | |
| What happens when he dies? | Buildings stay; they go when he changes class or leaves | |
| Health, speed, guns | 125 health, 3.8 m/s, shotgun, pistol, wrench | |
