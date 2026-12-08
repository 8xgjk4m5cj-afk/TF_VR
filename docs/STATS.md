# Class and weapon stats

The built-in numbers the game ships with. They're defined in
`TF_VR/Assets/TFVR/Shared/Game/Roster/` (one file per class), and any server can override them without rebuilding the game
by listing just the numbers they change in `cfg/gamedefs.json` (see [SERVER.md](SERVER.md), section 9). The server sends its
numbers to every player who joins.

To see the numbers a running server actually uses, type `tfvr_stats` in its console (or Server Admin >
Type a console command).

Units: meters, seconds, hit points. Player speed for reference: walking 2.8-6 m/s depending on class.
## Classes

| Class | Health | Speed (m/s) | Jumps | Jump / air jump height (m) | Regen (hp/s) | Stock weapons | Notes |
|---|---|---|---|---|---|---|---|
| Runner | 125 | 9 | 2 | 2.2 / 2.2 | 0 | Scattergun, Pistol, Bat | instant ground control (the stick sets your speed); instant air control on ordinary jumps (the stick sets your speed, up to run speed) |
| Rocketeer | 200 | 3.4 | 1 | 1.1 | 0 | Rocket Launcher, Shotgun, Shovel | instant ground control (the stick sets your speed) |
| Bulwark | 300 | 2.8 | 1 | 0.9 | 0 | Minigun, Shotgun, Fists | body size x1.5; instant ground control (the stick sets your speed) |
| Mender | 150 | 4 | 1 | 1.1 | 3 | Guardian Beam, Syringe Gun, Bonesaw | instant ground control (the stick sets your speed) |
| Bomber | 175 | 3.6 | 1 | 1.1 | 0 | Grenade Launcher, Sticky Launcher, Mallet | instant ground control (the stick sets your speed) |
| Marksman | 125 | 3.8 | 1 | 1.1 | 0 | Charge Rifle, SMG, Machete | instant ground control (the stick sets your speed) |

## Weapons

Grouped by class. Each slot lists the stock weapon first, then the alternatives you can pick on the loadout screen.
Damage is per bullet/pellet/projectile at close range. DPS = damage x pellets / fire interval (before falloff).

### Runner

| Slot | Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Primary (stock) | Scattergun | hitscan | 6 | 10 | 0.15 | 400 | 6 / 32 | 1.4 s, one at a time | unlimited | 10-40, x0.4 | *Six quick shells. Devastating up close.*; VR spread-ring crosshair |
| Primary | Twin Burst | hitscan | 6 | 18 | 0.3 | 360 | 2 / 32 | 1.2 s, magazine | unlimited | 8-30, x0.35 | *Two huge blasts, then a fast full reload. Ambush, then run.*; VR spread-ring crosshair |
| Secondary (stock) | Pistol | hitscan | 15 | 1 | 0.17 | 88.24 | 12 / 36 | 1.25 s, magazine | unlimited | 12-40, x0.5 | *Fast, accurate backup.* |
| Secondary | Tack Driver | hitscan | 26 | 1 | 0.4 | 65 | 6 / 24 | 1.5 s, magazine | unlimited | 20-50, x0.6 | *Slow, heavy, pinpoint revolver. Rewards headshots.*; headshot x1.5 |
| Melee (stock) | Bat | melee | 35 | 1 | 0.5 | 70 | - | - | 1.6 m | - | *Quick swings. Run faster while it's out.*; move x1.5 while held |
| Melee | Skip Stick | melee | 25 | 1 | 0.45 | 55.56 | - | - | 1.5 m | - | *Even faster sprinting while held, but a flimsier body.*; move x1.8 while held; -15 max health |

### Rocketeer

| Slot | Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Primary (stock) | Rocket Launcher | projectile | 90 | 1 | 0.8 | 112.5 | 4 / 20 | 2.4 s, one at a time | 200 m | - | *Big splash, big jumps.*; splash 3 m (45 damage at the edge); knockback 8.5; vs airborne: knockback x2.5 sideways, x2 up; no self-damage unless the blast also hits an enemy; VR crosshair |
| Primary | Pinpoint Launcher | projectile | 110 | 1 | 0.8 | 137.5 | 4 / 20 | 2.4 s, one at a time | 200 m | - | *Fast rockets that hit hard but barely splash. Aim for bodies, not feet.*; splash 1.3 m (55 damage at the edge); direct hit x1.2; knockback 9; vs airborne: knockback x2.5 sideways, x2 up; no self-damage unless the blast also hits an enemy; VR crosshair |
| Secondary (stock) | Shotgun | hitscan | 6 | 10 | 0.15 | 400 | 6 / 32 | 2 s, one at a time | unlimited | 10-40, x0.4 | *Reliable close-range backup.* |
| Secondary | Slug Gun | hitscan | 50 | 1 | 0.6 | 83.33 | 4 / 24 | 2 s, one at a time | unlimited | 20-50, x0.6 | *One solid slug instead of pellets: reaches much farther.* |
| Melee (stock) | Shovel | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.7 m | - | *Heavy swing.*; move x1.5 while held |
| Melee | Trench Spade | melee | 50 | 1 | 0.7 | 71.43 | - | - | 1.7 m | - | *Lighter hits that patch you up: half the damage you deal heals you.*; move x1.3 while held; heals you 50% of damage dealt |

### Bulwark

| Slot | Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Primary (stock) | Minigun | hitscan | 9 | 4 | 0.1 | 360 | 200 / 0 | - | unlimited | 8-30, x0.5 | *A wall of bullets once it spins up.*; spin-up 0.85 s; move x0.45 while firing |
| Primary | Quickspin | hitscan | 36 | 1 | 0.2 | 180 | 120 / 0 | - | unlimited | 25-60, x0.7 | *No spin-up: fires at once. Few, hard, accurate bullets for long range. Poor against a crowd.*; move x0.7 while firing |
| Secondary (stock) | Shotgun | hitscan | 6 | 10 | 0.15 | 400 | 6 / 32 | 2 s, one at a time | unlimited | 10-40, x0.4 | *Reliable close-range backup.* |
| Secondary | Riot Scatter | hitscan | 5 | 14 | 0.2 | 350 | 8 / 32 | 2.4 s, one at a time | unlimited | 6-25, x0.3 | *Wide, dense spray with a bigger tube. Clears doorways.* |
| Melee (stock) | Fists | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.5 m | - | *Heavy punches.*; move x1.5 while held |
| Melee | Blast Door | melee | 45 | 1 | 0.8 | 56.25 | - | - | 1.5 m | - | *A door you carry. It stops everything that hits its front, but your head sticks out and it is heavy to move.*; hand-held shield: 0.8 x 1.25 m, stops bullets, projectiles and melee from the front and 100% of blasts, never breaks, your head stays open, heavy to move |

### Mender

| Slot | Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Primary (stock) | Guardian Beam | beam | 10 | 1 | 0.1 | - | - | - | 8.6 m | - | *Hold the trigger on a teammate to heal them. Healing fills a charge: use it with Special (off-hand trigger) and nothing can hurt you or your patient.*; heals 24 hp/s (up to x3), overheal x1.5; charge: 40 s of healing, then Special protects you and your patient from all damage for 8 s; pulls the healer along when the patient is blasted; healer matches a faster patient's speed |
| Primary | Fury Beam | beam | 10 | 1 | 0.1 | - | - | - | 8.6 m | - | *Hold the trigger on a teammate to heal them. Charges faster than the Guardian: use it with Special (off-hand trigger) and every shot of your patient is a crit.*; heals 24 hp/s (up to x3), overheal x1.5; charge: 32 s of healing, then Special makes every shot of your patient a crit for 8 s; pulls the healer along when the patient is blasted; healer matches a faster patient's speed |
| Primary | Triage Beam | beam | 10 | 1 | 0.1 | - | - | - | 12 m | - | *Always on: heals the most injured teammate in range by itself. You walk 1.5x as fast while it is out. Hold the trigger to hold up a barrier shield.*; move x1.5 while held; heals 45 hp/s (up to x3), overheal x1.15; beam always on while held; hold the trigger to keep the shield open; auto-heals the most injured teammate in range; barrier shield (hold Special / off-hand trigger): 100 degrees, curved, 0.8-3.75 m out (1.23-5.75 m wide), 3.2 m tall; 10000 energy, drains 400/s while open, open 25 s untouched and 1 per damage stopped; refills 250-750/s 1.5 s after closing; empty = 6 s cooldown and 50% less damage for 3 s; pulls the healer along when the patient is blasted; healer matches a faster patient's speed |
| Secondary (stock) | Syringe Gun | projectile | 10 | 1 | 0.11 | 95.24 | 40 / 150 | 1.6 s, magazine | 80 m | - | *Stream of arcing needles.* |
| Secondary | Leech Darts | projectile | 22 | 1 | 0.35 | 62.86 | 10 / 60 | 1.6 s, magazine | 80 m | - | *Slower, harder darts that heal you for half the damage they deal.*; heals you 50% of damage dealt |
| Melee (stock) | Bonesaw | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.6 m | - | *Heavy swing.*; move x1.5 while held |
| Melee | Vital Scalpel | melee | 35 | 1 | 0.5 | 70 | - | - | 1.5 m | - | *Quick cuts; every point of damage heals you.*; move x1.4 while held; heals you 100% of damage dealt |

### Bomber

| Slot | Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Primary (stock) | Grenade Launcher | projectile | 120 | 1 | 0.6 | 200 | 4 / 16 | 2.4 s, one at a time | 200 m | - | *Bouncing grenades on a fuse; direct hits hit harder.*; splash 3.2 m (50 damage at the edge); direct hit x1.1; fuse 2.3 s; knockback 7; vs airborne: knockback x2.5 sideways, x2 up; blast jumps x1.25 fling; self-damage x0.5 |
| Primary | Impact Mortar | projectile | 90 | 1 | 0.6 | 150 | 4 / 16 | 2.4 s, one at a time | 200 m | - | *No bounce, no fuse: shells burst the moment they touch anything.*; splash 2.5 m (45 damage at the edge); explodes on contact; knockback 7; vs airborne: knockback x2.5 sideways, x2 up; blast jumps x1.25 fling; self-damage x0.6 |
| Secondary (stock) | Sticky Launcher | projectile | 110 | 1 | 0.6 | 183.33 | 8 / 24 | 2.7 s, one at a time | 200 m | - | *Lay up to eight traps; grip detonates them.*; splash 2.9 m (55 damage at the edge); sticky: max 8, arms in 0.8 s, grip detonates; explodes on contact; knockback 9; vs airborne: knockback x2.5 sideways, x2 up; blast jumps x1.2 fling; self-damage x0.5 |
| Secondary | Siege Mines | projectile | 150 | 1 | 0.9 | 166.67 | 3 / 15 | 2.7 s, one at a time | 200 m | - | *Only three mines, slow to arm, but each one is a room-clearer.*; splash 3.5 m (75 damage at the edge); sticky: max 3, arms in 1.4 s, grip detonates; explodes on contact; knockback 10; vs airborne: knockback x2.5 sideways, x2 up; blast jumps x1.1 fling; self-damage x0.5 |
| Melee (stock) | Mallet | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.7 m | - | *Heavy swing.*; move x1.5 while held |
| Melee | Longcleaver | melee | 75 | 1 | 0.9 | 83.33 | - | - | 2.2 m | - | *Long reach and big hits, but you start with less health.*; move x1.3 while held; -25 max health |

### Marksman

| Slot | Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Primary (stock) | Charge Rifle | hitscan | 50 | 1 | 1.5 | 33.33 | 1 / 24 | 1.4 s, one at a time | unlimited | - | *6x scope, one round at a time. Wait between shots to charge up to triple damage; a charged bullet punches through two bodies and knocks people flying.*; headshot x3; charge x3 over 3.3 s; 6x scope; bullets pierce 2 bodies (collaterals); shoves targets up to 11 m/s |
| Primary | Snap Rifle | hitscan | 45 | 1 | 0.85 | 52.94 | 1 / 24 | 0.75 s, one at a time | unlimited | - | *3x scope, one round at a time, no charge, fast follow-ups. Quickscope: raise, flick and click for the head.*; headshot x2.5; 3x scope; bullets pierce 1 body (collaterals); shoves targets up to 6 m/s |
| Secondary (stock) | SMG | hitscan | 8 | 1 | 0.11 | 76.19 | 25 / 75 | 1.1 s, magazine | unlimited | 10-35, x0.5 | *Spray for when they get close.* |
| Secondary | Sidearm Magnum | hitscan | 30 | 1 | 0.45 | 66.67 | 8 / 32 | 1.4 s, magazine | unlimited | 20-50, x0.6 | *Accurate hand cannon; headshots count.*; headshot x1.5 |
| Melee (stock) | Machete | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.6 m | - | *Heavy swing.*; move x1.5 while held |
| Melee | Survival Knife | melee | 40 | 1 | 0.45 | 88.89 | - | - | 1.4 m | - | *Fast stabs and fast feet for getting back to your perch.*; move x1.7 while held |
