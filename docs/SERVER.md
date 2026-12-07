# Hosting servers (dedicated server, RCON, master server, plugins)

`TFVR_Server` is TF_VR's equivalent of TF2's `srcds`: a console program that hosts matches. It works the way TF2
hosting does: `server.cfg`, `mapcycle.txt`, `motd.txt`, cvars like `mp_timelimit`, console commands like
`changelevel` and `kick`, Source-protocol **RCON**, Source **A2S server queries**, a **master server** for the
Internet server list, bans, admins, bots, and **plugins** for custom game logic.

The same server code also runs inside the game when you pick **Create Server** (a listen server).

Your PC (Ryzen 5 5600X, 16 GB) can easily run the server and the game at the same time. A 24-player match with
bots uses a small fraction of one CPU core and about 100 MB of RAM.

## 1. Build or get the server

**Option A, self-contained exe (recommended).** On the Windows PC, install the .NET 10 SDK once:
`winget install Microsoft.DotNet.SDK.10`. Then from the repo:

```powershell
cd Server
powershell -ExecutionPolicy Bypass -File .\build-windows.ps1
```

The output goes to `Server\dist\TFVR_Server-win-x64\`. It contains `TFVR_Server.exe`, `start-server.bat`, the content
folder `tfvr\`, and `tools\TFVR_TestClient.exe`. The PC that *runs* it doesn't need .NET installed.

**Option B, portable build.** `Server/dist/TFVR_Server-portable/` (when present) runs on any OS that has the
**.NET runtime** (8 or newer) installed: `winget install Microsoft.DotNet.Runtime.10`, then `start-server.bat`
(or `dotnet TFVR_Server.dll`).

From a Mac with the .NET SDK installed (`brew install --cask dotnet-sdk`): `./Server/build.sh` cross-compiles the Windows build.

## 2. Run it

Double-click `start-server.bat`, or run:

```
TFVR_Server.exe -port 27015 -maxplayers 24 +map koth_ridgeline +hostname "Friday Night VR"
```

The first time, Windows Firewall asks for permission. Allow **both private and public networks**. When the server
starts it prints your LAN address. Players on your network join with **Find a Server > LAN** or
**Direct Connect** using that address.

Command line (Source-style):

| Option | Meaning |
|---|---|
| `-port 27015` | game port, used for both TCP and UDP |
| `-maxplayers 24` | player slots (2-32) |
| `-tickrate 60` | simulation rate |
| `-content <dir>` | content folder (default `./tfvr`) |
| `+map <name>` | first map (default: first entry in mapcycle.txt) |
| `+<cvar> <value>` | any cvar or command, applied after server.cfg (command line wins) |
| `-master` | run a master server instead of a game server (see below) |
| `-nocolor` | plain console output |

## 3. Content folder (like TF2's `tf/` folder)

```
tfvr/
  cfg/server.cfg        runs on startup and on every map change
  cfg/<mapname>.cfg     optional per-map config, runs after server.cfg
  cfg/mapcycle.txt      map rotation, one map per line
  cfg/motd.txt          message shown to players when they join
  cfg/gamedefs.json     overrides for classes and weapons (only what you change; see section 9)
  cfg/admins.cfg        in-game admins (player IDs)
  cfg/banned_user.cfg   cfg/banned_ip.cfg   bans (written by banid/addip)
  maps/*.json           maps. Drop one in and it's playable. Players download it automatically on join.
  addons/*.dll          plugins
  logs/L20261202.log    daily logs
```

## 4. Console variables (cvars)

| Cvar | Default | Meaning |
|---|---|---|
| `hostname` | TF_VR Server | name in the server browser |
| `sv_password` | "" | join password |
| `rcon_password` | "" | remote console password (empty = RCON disabled) |
| `sv_lan` | 0 | 1 = LAN only, no master heartbeats |
| `sv_master_server` | "" | master server(s), `host:27010`, comma separated |
| `sv_tags` | "" | tags shown in the browser |
| `sv_allowdownload` | 1 | let players download missing maps |
| `sv_timeout` | 30 | seconds before an unresponsive client is dropped |
| `mp_timelimit` | 30 | minutes per map (0 = none) |
| `mp_winlimit` / `mp_maxrounds` | 0 | end the map after N round wins / N rounds |
| `mp_respawnwavetime` | 8 | seconds between respawn waves |
| `mp_friendlyfire` | 0 | damage teammates |
| `mp_autoteambalance` / `mp_teams_unbalance_limit` | 1 / 1 | team balancing |
| `mp_waitingforplayers_time` | 20 | warm-up before the first round |
| `mp_bonusroundtime` | 10 | humiliation time after a round |
| `mp_spawnprotection` | 1.5 | seconds of invulnerability after spawning |
| `mp_idle_kick_minutes` | 0 | kick idle players |
| `tfvr_bot_quota` | 0 | fill the server with bots up to N players |
| `tfvr_bot_difficulty` | 1 | 0 easy … 3 expert |
| `tfvr_koth_timer` / `tfvr_koth_unlock` | 180 / 30 | King of the Hill timing |
| `tfvr_ctf_caplimit` | 3 | captures to win CTF |
| `sv_debug` | 0 | verbose logging |
| `sv_cheats` | 0 | 1 = admins may use `god`, `fly` and `infammo` (again to turn off, or with a name for someone else). Only from this console, RCON, a cfg file, or by the host of a listen server |

Type `cvarlist` in the console for everything.

## 5. Console commands

`status` · `maps [filter]` · `changelevel <map>` / `map <map>` · `nextlevel <map>` · `nextmap` · `timeleft` ·
`mp_restartgame [sec]` · `say <text>` · `csay <text>` (center message) · `kick <name|#id> [reason]` · `kickall` ·
`slay <name|#id>` · `changeteam <name|#id> <red|blue|spec>` · `banid <minutes> <id|#id|name>` (0 = permanent) ·
`addip <minutes> <ip>` · `removeid` · `removeip` · `listid` · `listip` · `admin_add <name|#id|id>` · `admin_remove` ·
`bot_add [count] [red|blue] [class]` · `bot_kick [name|all]` · `exec <cfg>` · `echo` · `net_stats` · `plugins` ·
`help [cmd]` · `cmdlist` · `cvarlist` · `quit`

## 6. Admins (in-game)

Each player has a **player ID**, shown in the game under Settings. Add it to `cfg/admins.cfg`, or run
`admin_add <name>` while they're connected. Admins get a **Server Admin** page in the pause menu (change map,
restart, add or kick bots, kick players, type any console command), and can use chat commands like
`!changelevel ctf_drydock`, `!kick bob`, and `!bot_add 4`. Everyone can use `!timeleft`, `!nextmap`, `!motd`,
`!maps`, and `!help`. Commands starting with `/` instead of `!` are silent. On a listen server, the host is admin automatically.

## 7. RCON (remote console)

Set `rcon_password` in server.cfg. TF_VR speaks the **Source RCON protocol** on the game port (TCP 27015), so standard
RCON tools work, for example [mcrcon](https://github.com/Tiiffi/mcrcon) or any Source RCON client. You can also use
the bundled tool: `TFVR_TestClient.exe 1.2.3.4:27015 -rcon <password> "status"`. Five wrong passwords lock that IP
out of RCON for 10 minutes.

## 8. Letting friends join over the internet

1. On your router, forward **TCP and UDP port 27015** to the PC's LAN IP (the server prints it).
2. Give friends your public IP (search "what is my IP"). They join with **Direct Connect** `your.ip.address`.
3. Strict networks: if UDP can't get through, the game falls back to sending everything over TCP automatically.

### Your own server list (master server)

The **Internet** tab of the server browser asks a master server for its list, like Valve's master servers.
- Run one with `TFVR_Server.exe -master` (UDP 27010; forward UDP 27010 if it needs to be public).
- Game servers: `sv_master_server "your.public.ip:27010"` (and `sv_lan 0`). They heartbeat every 60 s, and the master
  verifies each one with a server query before listing it.
- Players: Settings > *Master server(s)* = `your.public.ip:27010`.
- Once the game is on Steam, Steam's own server browser can replace this (see [PLATFORMS.md](PLATFORMS.md)).

## 9. Custom game logic: plugins (like SourceMod)

A plugin is a .NET assembly in `tfvr/addons/` with a class that implements `TFVR.Server.IServerPlugin`. It can hook
events (connect, spawn, kill, damage, chat, round start/end, captures, every tick), register chat and console commands,
add cvars, change damage, and so on. See `Server/Plugins/ExamplePlugin`, an "Announcer" that welcomes players,
announces kill streaks, picks a round MVP, adds `!hp` / `!stats`, and has an optional headshot-bonus cvar.

```bash
cd Server/Plugins/ExamplePlugin && dotnet build -c Release
# copy bin/Release/net10.0/ExamplePlugin.dll to <server>/tfvr/addons/ and restart the server
```

Data-only tuning needs no code. `cfg/gamedefs.json` holds **overrides only**: list just the classes/weapons (by `id`)
and the fields you want to change, and everything else keeps the game's built-in numbers (so game updates still
apply). Example:

```json
{ "format": 2,
  "classes": [ { "id": "runner", "speed": 7 } ],
  "weapons": [ { "id": "rocket_launcher", "damage": 100, "knockback": 10 } ] }
```

New ids add new classes/weapons. `cfg/gamedefs_reference.json` is rewritten on every start with every field and its
built-in value. A full copy left by an older version (no `"format"` line) is moved to `gamedefs.old.json`
automatically. Every player receives the server's definitions when they join, so balance changes don't need a game
update.

## 10. Testing a server

`TFVR_TestClient.exe <ip:port>` connects real protocol clients:
- `-query`: A2S_INFO / A2S_PLAYER / A2S_RULES, the same checks a server browser does
- `-n 8 -duration 60`: eight fake players join, download the map, move, and shoot (a load test)
- `-rcon <password> "status"`: an RCON command
