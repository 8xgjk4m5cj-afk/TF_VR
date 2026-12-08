using System.Collections;
using System.Linq;
using TFVR.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;

namespace TFVR.Client
{
    /// <summary>
    /// The game. Boots automatically into the blank menu world (no scene setup needed), places the fixed menu screen in
    /// front of the player, and owns the flow between menu, connecting, and in-game.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class GameApp : MonoBehaviour
    {
        public static GameApp I { get; private set; }
        /// <summary>Set by editor tools (e.g. when previewing maps) to stop the game from booting in Play Mode.</summary>
        public static bool DisableAutoBoot;

        public AppSettings Settings { get; private set; }
        public PlayerRig Rig { get; private set; }
        public MenuScreen Menu { get; private set; }
        public Hud Hud { get; private set; }
        public SoundBank Sounds { get; private set; }
        public Effects Fx { get; private set; }
        public MaterialLibrary Mats { get; private set; }
        public MenuWorld MenuWorld { get; private set; }
        public ServerBrowser Browser { get; } = new ServerBrowser();
        public ListenServerHost Listen { get; private set; }
        public NetClient Net { get; private set; }
        public ClientSession Session { get; private set; }
        public bool IsXR { get; private set; }
        /// <summary>Controller vibration (VR only; null on desktop).</summary>
        public Haptics Haptics { get; private set; }
        /// <summary>Fingers on the menu screen (VR only; null on desktop).</summary>
        public TouchHands Touch { get; private set; }
        /// <summary>Notices lost controllers and headset focus (VR only; null on desktop).</summary>
        public ControllerWatch Controllers { get; private set; }
        public bool Ready { get; private set; }
        public string LastConsoleOutput = "";
        /// <summary>Server console history for the admin page (commands you sent and the server's replies).</summary>
        public string ConsoleLog { get; private set; } = "";
        public int ConsoleVersion { get; private set; }

        public void AppendConsole(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            LastConsoleOutput = text;
            ConsoleLog = ConsoleLog.Length == 0 ? text : ConsoleLog + "\n" + text;
            if (ConsoleLog.Length > 12000) ConsoleLog = ConsoleLog.Substring(ConsoleLog.Length - 12000);
            ConsoleVersion++;
        }

        private string pendingPassword = "";
        private bool helloSent;
        private bool scoreboardHeld;

        public bool InGame => Session != null && Session.State == ClientSession.Phase.InGame;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBoot()
        {
            if (I != null || DisableAutoBoot || FindAnyObjectByType<GameApp>() != null) return;
            var go = new GameObject("TF_VR");
            DontDestroyOnLoad(go);
            go.AddComponent<GameApp>();
        }

        private void Awake()
        {
            if (I != null && I != this) { Destroy(gameObject); return; }
            I = this;
            DontDestroyOnLoad(gameObject);
        }

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            // Automatic test runs start from fresh settings and leave the player's own alone.
            var pretend = PretendHeadset.Requested;
            AppSettings.Temporary = pretend || CommandLine.Has("-autotest");
            Settings = AppSettings.Load();
            var cmdName = CommandLine.Get("-name");
            if (!string.IsNullOrWhiteSpace(cmdName)) Settings.PlayerName = cmdName;

            var forceDesktop = Settings.ForceDesktop || CommandLine.Has("-desktop") || Application.isBatchMode;
            var xr = false;
            if (pretend) { PretendHeadset.Create(); xr = true; }
            else yield return XRBoot.TryStart(forceDesktop, ok => xr = ok);
            IsXR = xr;
            if (!IsXR) QualitySettings.vSyncCount = 1;
            if (IsXR) { Haptics = new Haptics(); StartCoroutine(StopHapticsAfterBoot()); }

            // Scene cameras (e.g. in an editor scene) would fight with the rig camera.
            foreach (var cam in FindObjectsByType<Camera>()) cam.gameObject.SetActive(false);
            foreach (var listener in FindObjectsByType<AudioListener>()) listener.enabled = false;

            Mats = new MaterialLibrary();
            Sounds = SoundBank.Create(transform);
            Sounds.Volume = Settings.Volume;
            Sounds.StartCoroutine(Sounds.LoadCallouts(MultiKill.VoiceNames())); // optional recorded sound bites
            Fx = Effects.Create(transform, Mats);
            Rig = PlayerRig.Create(IsXR, Settings, Mats.Unlit(new Color(1f, 0.85f, 0.5f, 0.9f)), Mats.Lit(new Color(0.85f, 0.8f, 0.72f), 0.3f), Mats);
            UIFactory.EnsureEventSystem();
            Menu = MenuScreen.Create(Rig.Camera, IsXR, Mats);
            Hud = Hud.Create(Rig, Settings);
            MenuWorld = MenuWorld.Create(Mats);
            GraphicsQuality.Apply(Settings.GraphicsQuality);
            if (IsXR)
            {
                Touch = new TouchHands(Rig);
                Touch.Panels.Add(Menu.Keyboard.Panel);
                Touch.Panels.Add(Menu.Panel);
                Controllers = new ControllerWatch(Rig);
                Controllers.FocusChanged += f => Haptics?.OnFocus(f);
                Controllers.LostChanged += OnControllersLost;
            }
            Ready = true;
            Debug.Log($"TF_VR {Protocol.GameVersion} ready ({XRBoot.RuntimeDescription}).");
            EnterMenu();
            if (IsXR)
            {
                // Wait for real head tracking (Steam Link / Link can take a moment) so you start centered on the
                // platform with the screen at your actual eye height, instead of wherever the head was at frame 1.
                var waited = 0f;
                while (waited < 3f && (Rig.Head.localPosition.y < 0.3f || waited < 0.25f)) { waited += Time.unscaledDeltaTime; yield return null; }
                if (Session == null)
                {
                    Rig.Teleport(Vector3.zero, 0f);
                    PlaceMenu();
                }
            }
            if (pretend) PretendHeadset.Begin();
            else HandleCommandLine();
        }

        // ------------------------------------------------------------------ flow

        public void EnterMenu(string message = null, string title = "Disconnected")
        {
            Session?.Dispose();
            Session = null;
            Haptics?.StopAll(); // nothing carries over from a match
            MenuWorld.SetVisible(true);
            Hud.SetVisible(false);
            Hud.ClearTransient();
            Hud.ShowScoreboard(false, null);
            Rig.Body.enabled = true;
            Rig.Teleport(Vector3.zero, 0f);
            Rig.Motor.MovementEnabled = true;
            Rig.Motor.Flying = false; // boot world: walk with gravity (flight is kept for jetpacks/flight items)
            Rig.Motor.AirSteerOnly = false;
            Rig.Motor.GroundAccel = 80f;
            Rig.Motor.ClassAirAccel = 0f;
            Rig.Motor.Speed = 2.5f;
            Rig.Motor.SpeedScale = 1f;
            Rig.Motor.MaxJumps = 1;
            Rig.SetGloveColor(new Color(0.85f, 0.8f, 0.72f));
            PlaceMenu(); // back on the platform, screen in front; it stays put from here on
            OpenMenu(new MainMenuPage(), true);
            if (!string.IsNullOrEmpty(message)) Menu.ShowModal(title, message);
        }

        /// <summary>Called by the session once the map is built.</summary>
        public void EnterWorld(ClientSession s)
        {
            Rig.Motor.Flying = false;
            MenuWorld.SetVisible(false);
            Hud.SetVisible(true);
            Hud.ClearTransient();
            Hud.ShowScoreboard(false, null); // the last map's results
        }

        /// <summary>
        /// Puts the screen in front of the player. In the boot world it then stays locked to that spot in the world
        /// (walk/fly around it, lean in); only the recenter button (X / Menu) or the Recenter button moves it.
        /// </summary>
        public void PlaceMenu()
        {
            var distance = IsXR ? MenuScreen.Touch.Distance : 1.25f;
            if (InGame)
            {
                Menu.PlaceInFront(Rig.Head, distance, Rig.FeetPosition.y, false);
                return;
            }
            // Boot world: the lectern stands on the real floor (y = 0), and only when you're near it.
            var nearFloor = Rig.Head.position.y < 2.6f;
            Menu.PlaceInFront(Rig.Head, distance, 0f, nearFloor);
        }

        private const float LeftBehind = 1.5f; // m

        public void OpenMenu(MenuPage page, bool reset)
        {
            // A screen you are touching must not jump when a button opens another page: only if it was closed or left behind.
            if (!Menu.Visible || InGame && (!IsXR || Vector3.Distance(Menu.transform.position, Rig.Head.position) > LeftBehind)) PlaceMenu();
            Menu.SetVisible(true);
            if (reset) Menu.ResetTo(page);
            else Menu.Show(page);
            SetGameplayInput(false);
        }

        public void CloseMenus()
        {
            if (!InGame) return;
            Menu.CloseModal();
            Menu.SetVisible(false);
            SetGameplayInput(true);
        }

        public void ShowTeamSelect() => OpenMenu(new TeamSelectPage(), true);
        public void ShowClassSelect() => OpenMenu(new ClassSelectPage(), true);

        /// <summary>Gameplay = rays hidden, cursor locked (desktop). Menu = rays visible, cursor free.</summary>
        public void SetGameplayInput(bool gameplay)
        {
            Rig.SetPointersEnabled(!gameplay || !InGame);
            if (!IsXR)
            {
                var lockCursor = gameplay && InGame && !Application.isBatchMode;
                Cursor.lockState = lockCursor ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !lockCursor;
                Rig.Motor.MouseLookRequiresButton = !lockCursor;
            }
            Hud.SetCrosshair(gameplay && InGame);
        }

        // ------------------------------------------------------------------ connect / host

        public void Connect(string host, int port, string password = "")
        {
            ShutdownConnection(false);
            pendingPassword = password ?? "";
            helloSent = false;
            Net = new NetClient();
            Net.OnClosed += OnNetClosed;
            Session = new ClientSession(this, Net, $"{host}:{port}");
            Net.Connect(host, port);
            OpenMenu(new ConnectingPage($"{host}:{port}"), true);
        }

        public void HostGame(HostConfig cfg)
        {
            ShutdownConnection(true);
            Listen = new ListenServerHost();
            if (!Listen.Start(cfg, out var error))
            {
                Listen = null;
                Menu.ShowModal("Could not start the server", error);
                return;
            }
            Connect("127.0.0.1", cfg.Port, cfg.Password);
        }

        public void Disconnect(string reason = "You left the game.")
        {
            ShutdownConnection(true);
            EnterMenu(reason, "Disconnected");
        }

        private void ShutdownConnection(bool stopListenServer)
        {
            if (Net != null)
            {
                Net.OnClosed -= OnNetClosed;
                Net.Disconnect();
                Net = null;
            }
            Session?.Dispose();
            Session = null;
            if (stopListenServer && Listen != null)
            {
                Listen.Stop();
                Listen = null;
            }
        }

        private void OnNetClosed(string reason)
        {
            ShutdownConnection(true);
            EnterMenu(reason, "Disconnected");
        }

        // ------------------------------------------------------------------ per frame

        private void Update()
        {
            if (!Ready) return;
            Controllers?.Update();
            Net?.Poll();
            if (Net != null && Net.State == NetClient.Status.Connected && !helloSent)
            {
                helloSent = true;
                var hello = new HelloMsg
                {
                    Name = Settings.PlayerName, PlayerGuid = Settings.PlayerGuid, Password = pendingPassword,
                    Platform = IsXR ? (Application.platform == RuntimePlatform.Android ? ClientPlatform.QuestStandalone : ClientPlatform.PcVr) : ClientPlatform.Desktop,
                };
                Net.Send(C2S.Hello, w => hello.Write(w));
            }
            Session?.Update(Time.deltaTime);
            Browser.Update();
            HandleGlobalInput();
            Touch?.Update(Menu.Visible);
            Menu.SetFooter($"{Protocol.GameName} {Protocol.GameVersion}  ·  {XRBoot.RuntimeDescription}  ·  {Settings.PlayerName}" + (Net != null && Net.RttMs > 0 ? $"  ·  ping {Mathf.RoundToInt(Net.RttMs)} ms" : ""));
        }

        /// <summary>VR menus: push a thumbstick up/down to scroll whatever list that hand's laser is pointing at.</summary>
        private void ScrollMenusWithSticks()
        {
            if (!IsXR || !Menu.Visible) return;
            ScrollWithStick(Rig.LeftRay, Rig.Input.LeftStick.ReadValue<Vector2>().y);
            ScrollWithStick(Rig.RightRay, Rig.Input.RightStick.ReadValue<Vector2>().y);
        }

        private const float StickScrollSpeed = 1400f; // UI pixels per second at full tilt

        private static void ScrollWithStick(UnityEngine.XR.Interaction.Toolkit.Interactors.XRRayInteractor ray, float y)
        {
            if (ray == null || !ray.enabled || Mathf.Abs(y) < 0.2f) return;
            if (!ray.TryGetCurrentUIRaycastResult(out var hit) || hit.gameObject == null) return;
            var sr = hit.gameObject.GetComponentInParent<UnityEngine.UI.ScrollRect>();
            if (sr == null || !sr.vertical || sr.content == null || sr.viewport == null) return;
            var overflow = sr.content.rect.height - sr.viewport.rect.height;
            if (overflow <= 1f) return;
            sr.verticalNormalizedPosition = Mathf.Clamp01(sr.verticalNormalizedPosition + y * StickScrollSpeed * Time.unscaledDeltaTime / overflow);
        }

        private void HandleGlobalInput()
        {
            ScrollMenusWithSticks();
            var input = Rig.Input;
            if (input.Menu.WasPressedThisFrame())
            {
                if (ScreenKeyboard.IsOpen) Menu.CloseModal();
                else if (InGame)
                {
                    if (Menu.Visible && Session.Alive) CloseMenus();
                    else if (!Menu.Visible) OpenMenu(new PausePage(), true);
                }
                else if (Session == null)
                {
                    PlaceMenu();
                    Menu.SetVisible(true);
                }
            }
            if (InGame)
            {
                var held = input.Scoreboard.IsPressed();
                if (held != scoreboardHeld) { scoreboardHeld = held; Hud.ShowScoreboard(held, Session); }
                else if (held && Time.frameCount % 15 == 0) Hud.ShowScoreboard(true, Session);
                if (!IsXR && !Menu.Visible && input.Chat.WasPressedThisFrame() && !ScreenKeyboard.JustClosed) OpenChat(false);
                if (!IsXR && !Menu.Visible && Cursor.lockState != CursorLockMode.Locked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                    SetGameplayInput(true);
            }
        }

        public void OpenChat(bool team)
        {
            if (Session == null) return;
            OpenMenu(new PausePage(), true);
            ScreenKeyboard.Open(team ? "Team chat" : "Chat", "", false, text =>
            {
                Session?.SendChat(text, team);
                CloseMenus();
            });
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Vibrates the weapon hand (and the off hand too with <paramref name="both"/>). See <see cref="Haptics"/>.</summary>
        public void Haptic(float amplitude, float duration, bool both = false)
        {
            if (!IsXR || Haptics == null) return;
            var weaponLeft = Rig.LeftHanded; // the hand actually holding the gun right now
            Haptics.Request(weaponLeft, amplitude, duration);
            if (both) Haptics.Request(!weaponLeft, amplitude, duration);
        }

        /// <summary>A menu button was pressed: buzzes the hand that touched it, or the weapon hand for the laser.</summary>
        public void HapticMenu(float amplitude, float duration)
        {
            if (Touch?.ClickingLeft is bool left) Haptics?.Request(left, amplitude, duration);
            else Haptic(amplitude, duration);
        }

        /// <summary>Vibrates only the off hand (the one without the gun).</summary>
        public void HapticOffHand(float amplitude, float duration)
        {
            if (!IsXR || Haptics == null) return;
            Haptics.Request(!Rig.LeftHanded, amplitude, duration);
        }

        private void OnControllersLost(bool lost)
        {
            if (!lost) Haptics?.Restart("controllers back");
            if (InGame) Hud.Hint(lost ? "Controller lost: asleep, or hand tracking took over" : "Controllers back", lost ? 4f : 1.5f);
        }

        private void LateUpdate() => Haptics?.Flush();

        private void OnApplicationFocus(bool focused) => Haptics?.OnFocus(focused);

        private void OnApplicationPause(bool paused) { if (paused) Haptics?.StopAll("paused"); }

        private IEnumerator StopHapticsAfterBoot()
        {
            Haptics.StopAll("boot");
            yield return new WaitForSecondsRealtime(Haptics.Tuning.StopAfterBootDelay);
            Haptics?.StopAll("boot, second pass");
        }

        public void SaveSettings()
        {
            Settings.Save();
            Rig.RebuildInput(Settings); // controller mapping / mirror changes apply immediately
            Sounds.Volume = Settings.Volume;
        }

        public void Quit()
        {
            ShutdownConnection(true);
            Settings.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnApplicationQuit()
        {
            ShutdownConnection(true);
            Settings?.Save();
            Browser.Dispose();
            Haptics?.StopAll("quit");
            Haptics?.Dispose();
            Haptics = null;
            XRBoot.Stop();
        }

        // ------------------------------------------------------------------ command line, play-testing, self-test

        private void HandleCommandLine()
        {
#if UNITY_EDITOR
            var playtest = UnityEditor.SessionState.GetString("TFVR.PlaytestMap", "");
            if (!string.IsNullOrEmpty(playtest))
            {
                UnityEditor.SessionState.EraseString("TFVR.PlaytestMap");
                HostGame(new HostConfig { Name = "Play-test", Map = playtest, Bots = UnityEditor.SessionState.GetInt("TFVR.PlaytestBots", 4), MaxPlayers = 12, LanOnly = true });
                return;
            }
#endif
            var connect = CommandLine.Get("-connect");
            if (CommandLine.Has("-host"))
            {
                HostGame(new HostConfig
                {
                    Name = Settings.HostName, Map = CommandLine.Get("-map") ?? Settings.HostMap, Bots = CommandLine.GetInt("-bots", Settings.HostBots),
                    MaxPlayers = CommandLine.GetInt("-maxplayers", 12), Port = CommandLine.GetInt("-port", Protocol.DefaultPort), LanOnly = true,
                });
            }
            else if (!string.IsNullOrEmpty(connect) && ClientPaths.TryParseAddress(connect, out var host, out var port))
                Connect(host, port, CommandLine.Get("-password") ?? "");
            if (CommandLine.Has("-autotest")) StartCoroutine(AutoTest(CommandLine.GetInt("-autotest", 20)));
        }

        /// <summary>
        /// Headless end-to-end check used in CI / by Claude: run a build with
        ///   -batchmode -nographics -desktop -connect 127.0.0.1:27015 -autotest 20
        /// It joins a team, picks a class, spawns, fires, and exits with code 0 on success.
        /// </summary>
        private IEnumerator AutoTest(int seconds)
        {
            Debug.Log("AUTOTEST: started");
            var deadline = Time.realtimeSinceStartup + 25f;
            while (!InGame && Time.realtimeSinceStartup < deadline) yield return null;
            if (!InGame) { Debug.LogError("AUTOTEST: FAIL - never got in game: " + (Net?.CloseReason ?? "no connection")); Exit(2); yield break; }
            Debug.Log($"AUTOTEST: in game on {Session.MapName} ({Session.World.Data.Brushes.Count} brushes) as player {Session.LocalId}");
            Session.JoinTeam(Team.Unassigned, true);
            yield return new WaitForSecondsRealtime(0.5f);
            Session.JoinClass(1);
            deadline = Time.realtimeSinceStartup + 15f;
            while (!Session.Alive && Time.realtimeSinceStartup < deadline) yield return null;
            if (!Session.Alive) { Debug.LogError("AUTOTEST: FAIL - never spawned"); Exit(3); yield break; }
            Debug.Log($"AUTOTEST: spawned at {Rig.FeetPosition} team {Session.LocalTeam} class {Session.Defs.Class(Session.LocalClass)?.Name}");
            var end = Time.realtimeSinceStartup + seconds;
            var shots = 0;
            while (Time.realtimeSinceStartup < end && Session != null)
            {
                if (Session.Alive && Time.frameCount % 60 == 0)
                {
                    var head = Rig.Head;
                    Session.SendFire(new FireMsg { Slot = 0, Origin = head.position.ToVec3(), Direction = head.forward.ToVec3(), RenderTime = Session.RenderTime });
                    shots++;
                }
                yield return null;
            }
            if (Session == null) { Debug.LogError("AUTOTEST: FAIL - disconnected: " + (Net?.CloseReason ?? "")); Exit(4); yield break; }
            var avatars = Session.Avatars.Values.Count(a => a.gameObject.activeSelf);
            Debug.Log($"AUTOTEST: PASS players={Session.Players.Count} visibleAvatars={avatars} shots={shots} health={Session.Local.Health} state={Session.Game?.State} rtt={Net?.RttMs:0}ms udp={Net?.UdpActive}");
            Exit(0);
        }

        private static void Exit(int code)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(code);
#endif
        }
    }
}
