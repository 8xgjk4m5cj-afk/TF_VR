# Moving development to the Windows PC

The goal: work with Claude Code on the PC, where the game, headset (Steam Link) and dedicated server all run, so
changes can be built and tested without copying zips from the Mac.

## 1. Install the tools (once)

Open **PowerShell** and run these one at a time (each may ask to confirm):

```powershell
winget install Git.Git
winget install Unity.UnityHub
winget install Microsoft.DotNet.SDK.10
winget install Microsoft.VisualStudioCode
```

Then:

1. **Unity Hub** → sign in → *Installs* → *Install Editor* → *Archive* tab (or "download archive" link) →
   install **Unity 6000.4.10f1** (the exact version the project uses). Tick the modules
   **Windows Build Support (Mono)** and **Android Build Support** (with OpenJDK and Android SDK & NDK, for the
   Quest APK later). On a Windows PC the Windows Mono module is part of the editor.
2. **VS Code** → Extensions → install **Claude Code** and sign in with the same account you use on the Mac.

## 2. Get the project onto the PC

Two ways. Either one gives you the full history, so you can always roll back.

**A. From the bundle file (no internet account needed).** Copy `TF_VR-source.bundle` (made on the Mac, next to the
game zip) to the PC, e.g. into `C:\Dev\`. In PowerShell:

```powershell
cd C:\Dev
git clone TF_VR-source.bundle TF_VR
cd TF_VR
git remote set-url origin https://github.com/8xgjk4m5cj-afk/TF_VR.git
```

**B. From GitHub** (after the Mac has pushed the latest commits):

```powershell
cd C:\Dev
git clone https://github.com/8xgjk4m5cj-afk/TF_VR.git TF_VR
```

Use a short path without spaces or brackets, such as `C:\Dev\TF_VR`. Long paths can break Android builds.

Set your git name once: `git config --global user.name "Mentalelmo"` and
`git config --global user.email "<your email>"`.

## 3. Open it

1. Unity Hub → *Projects* → *Add* → choose `C:\Dev\TF_VR\TF_VR` (the inner folder with `Assets`). The first open
   takes several minutes while Unity imports everything.
2. If Unity asks about XR or the input system, choose **Yes**. Then run **TF_VR → Setup → Configure Project** once.
3. VS Code → *File → Open Folder* → `C:\Dev\TF_VR`. Open Claude Code there. It reads `CLAUDE.md`
   automatically, which carries the project rules and your preferences over from the Mac.

## 4. Everyday loop on the PC

- **Play in the editor:** press Play in Unity with the headset connected through Steam Link. This is the fastest way to try a change.
- **Make a standalone build:** in Unity, use **TF_VR → Build → Windows PC VR**. The output is in `TF_VR\Builds\Windows\TF_VR.exe`.
- **Build the dedicated server:** `cd C:\Dev\TF_VR\Server; powershell -ExecutionPolicy Bypass -File .\build-windows.ps1`.
  It creates `Server\dist\TFVR_Server-win-x64\`. Run `start-server.bat` and allow it through the firewall.
- **Logs** for Claude when something misbehaves:
  - The game writes `%USERPROFILE%\AppData\LocalLow\TF_VR\TF_VR\Player.log`.
  - In the editor, check the Unity Console.
  - The server writes `Server\dist\...\tfvr\logs\`.

## 5. Keeping the Mac and PC in step

Pick one machine to work on at a time. Before switching machines, ask Claude to commit and push. On the other
machine, run `git pull` first. GitHub is the bridge, so pushing becomes part of the routine. Builds, `Library\`
and `Temp\` are never committed, and each machine makes its own.
