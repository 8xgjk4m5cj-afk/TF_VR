# Platforms: Quest 3 over Steam Link, Mac development, native Quest, and the road to Steam

## The short version

| Where | What works | How |
|---|---|---|
| **Windows PC + Quest 3** | Full VR via **Steam Link** (wireless) or Meta Link (cable/Air Link) | Windows build of TF_VR + SteamVR. This is the main way to play. |
| **Mac** | Develop, edit maps, play **flat-screen (desktop mode)**, build native Quest APKs | Open the project in Unity and press Play. No VR on the Mac itself. |
| **Quest 3 standalone** | Full VR with no PC (native Android build) | Build the APK on the Mac or PC and sideload it. |
| **Steam store** | Later: same Windows build, uploaded through Steamworks | See "Shipping on Steam" below. |

**Why no VR on the Mac:** Steam Link for Quest needs a Windows PC running SteamVR. Valve doesn't make
SteamVR for macOS, and Meta's Link app is Windows-only too. Your Mac is the dev machine. Your Windows PC
(Ryzen 5 5600X / RTX 3060) is where you play PC VR and host the server, and it has headroom for both at once.

## 1. Play on Quest 3 through Steam Link (Windows PC)

One-time setup:
1. Install **Steam** and **SteamVR** on the Windows PC.
2. On the Quest 3, install **Steam Link** from the Meta Horizon Store.
3. Put the PC on Ethernet (best) and the Quest on 5 GHz or 6 GHz Wi-Fi from the same router.
4. In SteamVR: **Settings > OpenXR > Set SteamVR as OpenXR Runtime**. TF_VR uses OpenXR and runs on
   whichever runtime is active. (If you use Meta Link instead, set Meta as the active runtime in the Meta app.)

Get a Windows build of the game. Pick one:
- **Build on the Mac:** in Unity Hub > Installs > 6000.4.10f1 > *Add modules*, tick **Windows Build Support (Mono)**.
  Then in Unity: **TF_VR > Build > Windows PC VR**. Output is `TF_VR/Builds/Windows/TF_VR.exe`; copy the whole
  `Windows` folder to the PC.
- **Build on the PC:** install Unity 6000.4.10f1 on the PC, clone this repo, open `TF_VR`, then **TF_VR > Build > Windows PC VR**.

Play:
1. Start Steam Link on the Quest and connect to your PC. SteamVR starts.
2. Run `TF_VR.exe`. You load into the menu world with the menu screen in front of you.
   - To launch it from inside VR: in Steam on the PC, **Games > Add a Non-Steam Game to My Library** and pick
     `TF_VR.exe`. It then shows up in the SteamVR library.
3. No headset connected? The game starts in desktop mode instead (mouse and keyboard), which is handy for testing.

Controls (right-handed defaults):
left stick move · right stick turn (snap or smooth) · **A** jump · **trigger** fire / click menus · **grip** alt-fire ·
**B** next weapon · **right stick click** reload · hold **Y** scoreboard · **X** (or the left menu button) opens/closes the
menu in a match and recenters the menu screen in the boot world.

Every button can be remapped in **Settings > Controller mapping**, which also has **Mirror controls** (swap sticks and
A/B with X/Y between hands). **Left-handed** in Settings moves the weapon to the left hand.

Movement: walking follows your **head** and stays flat on the floor. **Flying** (the boot world, and future jetpacks)
follows your **left controller** in 3D: point it where you want to go.

## 2. Developing on the Mac

- Open `TF_VR` in Unity 6000.4.10f1 and press **Play**. With no headset, the game runs in **desktop mode**:
  WASD + mouse, click the menu screen, hold right mouse button to look around in menus, **Esc** for the menu.
- The first time the project opens, it configures itself (OpenXR, controller profiles, player settings,
  Boot scene). You can rerun this any time from **TF_VR > Setup > Configure Project**.
- Test multiplayer on the Mac: **Create Server** in the game menu (a listen server with bots), or run the
  dedicated server from a terminal (see [SERVER.md](SERVER.md)) and join it with **Direct Connect** `127.0.0.1`.
- Command-line flags for desktop builds: `-desktop` (never start VR), `-connect host:port`, `-host -map koth_ridgeline -bots 6`,
  `-name Bob`.

## 3. Native Quest 3 build (no PC needed)

The Android module is already installed on your Mac.
1. Enable **Developer Mode** for the headset (Meta Horizon phone app > Devices > Developer Mode).
2. Connect the Quest with USB-C and accept the "Allow USB debugging" prompt in the headset.
3. Unity: **TF_VR > Build > Meta Quest (Android APK)**, which writes `TF_VR/Builds/Quest/TF_VR.apk`.
4. Install it with **Meta Quest Developer Hub** (drag the APK in) or with
   `adb install -r TF_VR/Builds/Quest/TF_VR.apk`.
   It shows up on the Quest under **Library > Unknown Sources**.

A standalone Quest can host a listen server (**Create Server**) or join your Windows dedicated server over Wi-Fi.
Quest builds use the mobile render settings (no realtime shadows, 4x MSAA).

## 4. Shipping on Steam (later)

Checklist when you're ready:
1. **Name and art.** "Team Fortress" and "TF" are Valve trademarks, so a commercial release needs its own name, logo and
   look. The classes, maps and UI in this project are original, but they're stand-ins and the working title is still TF_VR.
2. **Steamworks:** create a Steamworks partner account, pay the Steam Direct fee (US$100 per app), and get an **App ID**.
3. **Integrate Steam:** add [Steamworks.NET](https://steamworks.github.io/) to the Unity client for the overlay, achievements
   and auth tickets. The dedicated server can use the Steam game-server API so servers appear in Steam's own server
   browser, which replaces the custom master server. Steam Datagram Relay can handle NAT traversal so players don't
   need port forwarding.
4. **VR store requirements:** mark the app as VR-supported (SteamVR / OpenXR). Desktop mode can stay as a supported mode.
5. **Upload:** build Windows, then upload with SteamPipe (`steamcmd` + depot scripts). Ship the dedicated server as a
   separate depot or tool (the way TF2's `srcds` is distributed).
