# Class and weapon stats

The built-in numbers the game ships with. They're defined in
`TF_VR/Assets/TFVR/Shared/Game/GameDefs.cs`, and any server can override them without rebuilding the game
by listing just the numbers they change in `cfg/gamedefs.json` (see [SERVER.md](SERVER.md), section 9). The server sends its
numbers to every player who joins.

To see the numbers a running server actually uses, type `tfvr_stats` in its console (or Server Admin >
Type a console command).

Units: meters, seconds, hit points. Player speed for reference: walking 2.8-6 m/s depending on class.

## Classes

| Class | Health | Speed (m/s) | Jumps | Jump / air jump height (m) | Regen (hp/s) | Weapons | Notes |
|---|---|---|---|---|---|---|---|
| Runner | 125 | 9 | 2 | 2.2 / 4.4 | 0 | Scattergun, Pistol, Bat | accel 120 m/s^2 (0.08 s to full speed); air accel 40 m/s^2 up to run speed (0.23 s) |
| Rocketeer | 200 | 3.4 | 1 | 1.1 | 0 | Rocket Launcher, Shotgun, Shovel | accel 80 m/s^2 (0.04 s to full speed) |
| Bulwark | 300 | 2.8 | 1 | 0.9 | 0 | Minigun, Shotgun, Fists | body size x1.5; accel 80 m/s^2 (0.04 s to full speed); barrier wall 2.5 m out, 0.88 m wide (20 degrees), 2.4 m tall, steered by the off hand: blasts -40% damage and knockback, bullets through it -50%, stops rockets/grenades |
| Mender | 150 | 4 | 1 | 1.1 | 3 | Heal Beam, Syringe Gun, Bonesaw | accel 80 m/s^2 (0.05 s to full speed) |
| Bomber | 175 | 3.6 | 1 | 1.1 | 0 | Grenade Launcher, Sticky Launcher, Mallet | accel 80 m/s^2 (0.05 s to full speed) |
| Marksman | 125 | 3.8 | 1 | 1.1 | 0 | Charge Rifle, SMG, Machete | accel 80 m/s^2 (0.05 s to full speed) |

## Weapons

Damage is per bullet/pellet/projectile at close range. DPS = damage x pellets / fire interval (before falloff).

| Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| Scattergun | hitscan | 6 | 10 | 0.15 | 400 | 6 / 32 | 1.4 s, one at a time | unlimited | 10-40, x0.4 |  |
| Pistol | hitscan | 15 | 1 | 0.17 | 88.24 | 12 / 36 | 1.25 s, magazine | unlimited | 12-40, x0.5 |  |
| Bat | melee | 35 | 1 | 0.5 | 70 | - | - | 1.6 m | - | move x1.5 while held |
| Rocket Launcher | projectile | 90 | 1 | 0.8 | 112.5 | 4 / 20 | 2.4 s, one at a time | 200 m | - | splash 3 m; knockback 8.5; vs airborne: knockback x2.5 sideways, x2 up; no self-damage unless the blast also hits an enemy; VR crosshair |
| Shotgun | hitscan | 6 | 10 | 0.15 | 400 | 6 / 32 | 2 s, one at a time | unlimited | 10-40, x0.4 |  |
| Shovel | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.7 m | - | move x1.5 while held |
| Minigun | hitscan | 9 | 4 | 0.1 | 360 | 200 / 0 | - | unlimited | 8-30, x0.5 | spin-up 0.85 s; move x0.45 while firing |
| Fists | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.5 m | - | move x1.5 while held |
| Heal Beam | beam | 0 | 1 | 0.1 | - | - | - | 12 m | - | heals 30 hp/s (up to x3), overheal x1.5; pulls the healer along when the patient is blasted; healer matches a faster patient's speed |
| Syringe Gun | projectile | 10 | 1 | 0.11 | 95.24 | 40 / 150 | 1.6 s, magazine | 80 m | - |  |
| Bonesaw | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.6 m | - | move x1.5 while held |
| Grenade Launcher | projectile | 100 | 1 | 0.6 | 166.67 | 4 / 16 | 2.4 s, one at a time | 200 m | - | splash 2.8 m; direct hit x1.2; fuse 2.3 s; knockback 7; self-damage x0.6 |
| Sticky Launcher | projectile | 110 | 1 | 0.6 | 183.33 | 8 / 24 | 2.7 s, one at a time | 200 m | - | splash 2.9 m; sticky: max 8, arms in 0.8 s, grip detonates; knockback 9; self-damage x0.5 |
| Mallet | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.7 m | - | move x1.5 while held |
| Charge Rifle | hitscan | 50 | 1 | 1.5 | 33.33 | 25 / 0 | - | unlimited | - | headshot x3; charge x3 over 3.3 s |
| SMG | hitscan | 8 | 1 | 0.11 | 76.19 | 25 / 75 | 1.1 s, magazine | unlimited | 10-35, x0.5 |  |
| Machete | melee | 65 | 1 | 0.8 | 81.25 | - | - | 1.6 m | - | move x1.5 while held |
