# Before TF_VR is published

Things that are fine while only friends play and not fine on the open internet. Nothing here is needed for testing.

## Must do

- [ ] **Leave the cheats out**: set `CheatsInThisBuild = false` in `TF_VR/Assets/TFVR/Shared/Game/GameDefs.cs`. That removes
      `sv_cheats`, `god`, `fly` and `infammo` and their buttons from the game and the dedicated server.
      (The tests in `CheatTests.cs` need it to be true.) If they stay in, stats and achievements must not count on a
      server where `sv_cheats` has been on.
- [ ] **Log in with Steam instead of the player ID.** The player ID in the settings file works like a password: whoever knows
      an admin's ID is that admin. Every server you join gets to see yours. Until then, don't put anyone in `admins.cfg` on
      a server strangers can reach.
- [ ] **"Host" means "connects from this PC"** (`HandleHello` in `GameServer.Network.cs`). If Steam's networking passes other
      players through a local connection, they would all count as the host. Check this when it is built in.
- [ ] **Take out the pretend headset** (`Runtime/Dev/PretendHeadset.cs`) and the gold build cube.
- [ ] **Original names and art**, no Valve trademarks; credits from `docs/CREDITS.md` in the game and on the store page.

## Cheating without any cheat command

The server already decides health, damage, ammo, reloading, fire rate and who was hit. A modified game can still lie about
where its player is and where they aim:

- [ ] **Speed**: the limit in `ApplyState` (`GameServer.Network.cs`) gives every message 0.75 m of slack plus at least 0.1 s of
      running, so many small messages add up. Tried on 2026-12-07: a heavy moved at 12.8 m/s and was never put back. It
      needs a budget over time instead of one per message.
- [ ] **Flying**: height isn't checked at all. Tried on 2026-12-07: 20 m straight up, never put back.
- [ ] Both need care: blast jumps, the medic's pull, falling and bad connections are all legitimate fast movement, and a limit
      that is too strict throws honest players back. Write tests for those first, and log for a while before correcting.
- [ ] **Aiming help (aimbots)** can't be prevented on the server. Steam's anti-cheat, reports and replays are the usual answer.
- [ ] **Seeing through walls**: every player is told where everyone is. Only sending those who could be visible fixes it.

## Servers on the internet

- [ ] The remote console (RCON) sends its password unencrypted. Leave `rcon_password` empty, or use it only on the LAN.
- [ ] Limit how many connections and messages one address may send.