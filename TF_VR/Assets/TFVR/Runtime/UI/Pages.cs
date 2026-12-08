using System;
using System.Collections.Generic;
using System.Linq;
using TFVR.Shared.Game;
using TFVR.Shared.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TFVR.Client
{
    // ============================================================================ main menu

    public sealed class MainMenuPage : MenuPage
    {
        public override string Title => "TF_VR";
        public override string Subtitle => "class-based team combat in VR";

        public override void Build(RectTransform root)
        {
            var row = UIFactory.HStack(root, 40, new RectOffset(0, 0, 10, 10), TextAnchor.UpperLeft);
            UIFactory.Stretch(row);
            var left = UIFactory.VStack(row, 16, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(left, 620, null, 0, 1);
            UIFactory.Button(left, "Find a Server", () => App.Menu.Show(new ServerBrowserPage()), ButtonStyle.Primary, 40, 104);
            UIFactory.Button(left, "Create Server", () => App.Menu.Show(new CreateServerPage()), ButtonStyle.Secondary, 36, 92);
            UIFactory.Button(left, "Direct Connect", () => App.Menu.Show(new DirectConnectPage()), ButtonStyle.Secondary, 36, 92);
            UIFactory.Button(left, "Level Creator", () => App.Menu.Show(new LevelCreatorPage()), ButtonStyle.Secondary, 36, 92);
            UIFactory.Button(left, "Settings", () => App.Menu.Show(new SettingsPage()), ButtonStyle.Secondary, 36, 92);
            UIFactory.Spacer(left);
            UIFactory.Button(left, "Quit", () => App.Quit(), ButtonStyle.Danger, 32, 80);

            var right = UIFactory.VStack(row, 14, new RectOffset(30, 30, 24, 24));
            UIFactory.Size(right, null, null, 1, 1);
            right.gameObject.AddComponent<Image>().color = new Color(1, 1, 1, 0.04f);
            UIFactory.Size(UIFactory.Label(right, $"Welcome, {App.Settings.PlayerName}", 40, TextAnchor.MiddleLeft, UIFactory.AccentLight, FontStyle.Bold), null, 56);
            var mode = App.IsXR ? "You're in VR. Touch this screen with the front of your controller: tap buttons, swipe lists. Or point at it and pull the trigger."
                                : "Desktop mode (no headset found). Click with the mouse; hold right-click to look around.";
            UIFactory.Size(UIFactory.Label(right, mode, 28, TextAnchor.UpperLeft, UIFactory.TextDim), null, 80);
            var controls = App.IsXR
                ? "Move: left stick   Turn: right stick   Jump: A\nFire: trigger   Alt-fire: grip   Next weapon: B\nScores: hold Y   Menu: left menu button"
                : "Move: WASD   Look: mouse   Jump: Space\nFire: left click   Alt-fire: right click   Weapons: 1-3 / wheel\nScores: Tab   Chat: T   Menu: Esc";
            UIFactory.Size(UIFactory.Label(right, controls, 26, TextAnchor.UpperLeft), null, 120);
            UIFactory.Size(UIFactory.Label(right, "Quick start: Create Server picks a map and fills it with bots so you can play right away. " +
                                                  "To host for friends, run TFVR_Server on your PC and use Find a Server or Direct Connect.", 26, TextAnchor.UpperLeft, UIFactory.TextDim), null, 140);
            UIFactory.Spacer(right);
            UIFactory.Size(UIFactory.Button(right, "Recenter screen (X button)", () => App.PlaceMenu(), ButtonStyle.Ghost, 26, 60), 380, 60);
        }
    }

    // ============================================================================ server browser

    public sealed class ServerBrowserPage : MenuPage
    {
        public override string Title => "Find a Server";
        private RectTransform list;
        private Text status;
        private ServerInfo selected;
        private ServerBrowser.Source source = ServerBrowser.Source.Lan;
        private int lastCount = -1;
        private Button connect, favorite;

        public override void Build(RectTransform root)
        {
            var col = UIFactory.VStack(root, 14, new RectOffset(0, 0, 0, 0));
            UIFactory.Stretch(col);
            var tabs = UIFactory.HStack(col, 12, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(tabs, null, 70);
            foreach (ServerBrowser.Source s in Enum.GetValues(typeof(ServerBrowser.Source)))
            {
                var src = s;
                var b = UIFactory.Button(tabs, s.ToString(), () => { source = src; App.Menu.Rebuild(); }, src == source ? ButtonStyle.Primary : ButtonStyle.Secondary, 28, 70);
                UIFactory.Size(b, 220, 70);
            }
            UIFactory.Size(UIFactory.Rect("Spacer", tabs), null, null, 1, -1);
            UIFactory.Size(UIFactory.Button(tabs, "Refresh", Refresh, ButtonStyle.Secondary, 28, 70), 200, 70);

            var header = UIFactory.Label(col, "  Server name                                              Map                     Players     Ping", 24, TextAnchor.MiddleLeft, UIFactory.TextDim);
            UIFactory.Size(header, null, 30);
            list = UIFactory.ScrollList(col);
            status = UIFactory.Label(col, "", 26, TextAnchor.MiddleLeft, UIFactory.TextDim);
            UIFactory.Size(status, null, 36);

            var bottom = UIFactory.HStack(col, 16, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(bottom, null, 84);
            UIFactory.Size(UIFactory.Button(bottom, "Back", () => App.Menu.Back(), ButtonStyle.Secondary), 200, 84);
            UIFactory.Size(UIFactory.Rect("Spacer", bottom), null, null, 1, -1);
            favorite = UIFactory.Button(bottom, "Add Favorite", ToggleFavorite, ButtonStyle.Secondary, 30);
            UIFactory.Size(favorite, 280, 84);
            connect = UIFactory.Button(bottom, "Connect", Connect, ButtonStyle.Primary, 34);
            UIFactory.Size(connect, 300, 84);
            Refresh();
        }

        private void Refresh()
        {
            selected = null;
            lastCount = -1;
            App.Browser.Refresh(source, App.Settings);
        }

        private string Addr(ServerInfo s) => $"{s.EndPoint.Address}:{s.EndPoint.Port}";

        private void Connect()
        {
            if (selected == null) { App.Menu.Toast("Select a server first"); return; }
            if (selected.Password)
                ScreenKeyboard.Open("Server password", "", true, pw => App.Connect(selected.EndPoint.Address.ToString(), selected.EndPoint.Port, pw));
            else App.Connect(selected.EndPoint.Address.ToString(), selected.EndPoint.Port);
        }

        private void ToggleFavorite()
        {
            if (selected == null) return;
            App.Settings.ToggleFavorite(Addr(selected));
            App.Menu.Toast(App.Settings.Favorites.Contains(Addr(selected)) ? "Added to favorites" : "Removed from favorites");
        }

        public override void Tick()
        {
            status.text = App.Browser.Status;
            if (App.Browser.Results.Count == lastCount) return;
            lastCount = App.Browser.Results.Count;
            UIFactory.Clear(list);
            foreach (var s in App.Browser.Results.OrderBy(r => r.PingMs))
            {
                var info = s;
                var compatible = info.ProtocolVersion == 0 || info.ProtocolVersion == Protocol.Version;
                var name = (info.Password ? "[locked] " : "") + info.Name + (compatible ? "" : "  (different version)");
                var text = $"{Pad(name, 52)} {Pad(info.Map, 22)} {info.Players - info.Bots}/{info.MaxPlayers}{(info.Bots > 0 ? $" +{info.Bots}" : ""),-8} {info.PingMs} ms";
                var b = UIFactory.Button(list, text, () => { selected = info; App.Menu.Toast(info.Name + " selected"); }, ButtonStyle.Ghost, 26, 58);
                var t = b.GetComponentInChildren<Text>();
                t.alignment = TextAnchor.MiddleLeft;
                t.fontStyle = FontStyle.Normal;
                if (!compatible) b.interactable = false;
            }
        }

        private static string Pad(string s, int n) => s.Length > n ? s.Substring(0, n - 1) + "~" : s.PadRight(n);
    }

    public sealed class DirectConnectPage : MenuPage
    {
        public override string Title => "Direct Connect";
        private string address = "";
        private string password = "";

        public override void Build(RectTransform root)
        {
            if (address.Length == 0 && App.Settings.History.Count > 0) address = App.Settings.History[0];
            var col = UIFactory.VStack(root, 18, new RectOffset(0, 600, 0, 0));
            UIFactory.Stretch(col);
            UIFactory.Size(UIFactory.Label(col, "Enter the server's IP address (and port if it isn't 27015). On your own network that's the LAN address the server prints when it starts, e.g. 192.168.1.20.", 28, TextAnchor.UpperLeft, UIFactory.TextDim), null, 90);
            UIFactory.TextField(col, "Address", () => address, v => address = v.Trim(), false, "192.168.1.20:27015");
            UIFactory.TextField(col, "Password (if the server has one)", () => password, v => password = v, true, "(none)");
            var row = UIFactory.HStack(col, 16, new RectOffset(0, 0, 10, 0));
            UIFactory.Size(row, null, 94);
            UIFactory.Size(UIFactory.Button(row, "Back", () => App.Menu.Back(), ButtonStyle.Secondary), 200, 84);
            UIFactory.Size(UIFactory.Button(row, "Connect", () =>
            {
                if (!ClientPaths.TryParseAddress(address, out var host, out var port)) { App.Menu.Toast("That address doesn't look right"); return; }
                App.Connect(host, port, password);
            }), 320, 84);
            if (App.Settings.History.Count > 0)
            {
                UIFactory.Size(UIFactory.Label(col, "Recent:", 26, TextAnchor.MiddleLeft, UIFactory.TextDim), null, 36);
                foreach (var h in App.Settings.History.Take(4))
                {
                    var addr = h;
                    UIFactory.Button(col, addr, () => { address = addr; App.Menu.Rebuild(); }, ButtonStyle.Ghost, 26, 52);
                }
            }
        }
    }

    // ============================================================================ create server

    public sealed class CreateServerPage : MenuPage
    {
        public override string Title => "Create Server";
        public override string Subtitle => "runs a server inside the game (a listen server)";
        private List<string> maps;
        private int mapIndex;

        public override void Build(RectTransform root)
        {
            var s = App.Settings;
            maps = MapCatalog.AllLocalMaps();
            mapIndex = Mathf.Max(0, maps.IndexOf(s.HostMap));
            var row = UIFactory.HStack(root, 40, new RectOffset(0, 0, 0, 0), TextAnchor.UpperLeft);
            UIFactory.Stretch(row);

            var left = UIFactory.VStack(row, 10, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(left, 680, null, 0, 1);
            UIFactory.Size(UIFactory.Label(left, "Map", 28, TextAnchor.MiddleLeft, UIFactory.TextDim), null, 34);
            var list = UIFactory.ScrollList(left);
            for (var i = 0; i < maps.Count; i++)
            {
                var idx = i;
                var name = maps[i];
                var b = UIFactory.Button(list, $"{name}   <size=22>({GameModes.Title(GameModes.FromMapName(name))})</size>", () => { mapIndex = idx; s.HostMap = name; App.Menu.Rebuild(); },
                    i == mapIndex ? ButtonStyle.Primary : ButtonStyle.Ghost, 28, 64);
                b.GetComponentInChildren<Text>().alignment = TextAnchor.MiddleLeft;
            }

            var right = UIFactory.VStack(row, 8, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(right, null, null, 1, 1);
            UIFactory.TextField(right, "Server name", () => s.HostName, v => s.HostName = v);
            UIFactory.Slider(right, "Max players", 2, 24, s.HostMaxPlayers, true, v => ((int)v).ToString(), v => s.HostMaxPlayers = (int)v);
            UIFactory.Slider(right, "Bots", 0, 16, s.HostBots, true, v => v == 0 ? "none" : ((int)v).ToString(), v => s.HostBots = (int)v);
            UIFactory.TextField(right, "Password (optional)", () => s.HostPassword, v => s.HostPassword = v, true, "(none)");
            UIFactory.Toggle(right, "LAN only (don't announce to the master server)", s.HostLanOnly, v => s.HostLanOnly = v, 26);
            UIFactory.Spacer(right);
            var buttons = UIFactory.HStack(right, 16, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(buttons, null, 90);
            UIFactory.Size(UIFactory.Button(buttons, "Back", () => App.Menu.Back(), ButtonStyle.Secondary), 180, 84);
            UIFactory.Size(UIFactory.Button(buttons, "Start", () =>
            {
                s.Save();
                App.HostGame(new HostConfig
                {
                    Name = s.HostName, Map = maps.Count > 0 ? maps[mapIndex] : "koth_ridgeline", MaxPlayers = s.HostMaxPlayers,
                    Bots = s.HostBots, Password = s.HostPassword, LanOnly = s.HostLanOnly, MasterServer = s.MasterServers,
                });
            }, ButtonStyle.Primary, 36), 300, 84);
        }
    }

    // ============================================================================ settings

    public sealed class SettingsPage : MenuPage
    {
        public override string Title => "Settings";

        public override void Build(RectTransform root)
        {
            var s = App.Settings;
            var row = UIFactory.HStack(root, 50, new RectOffset(0, 0, 0, 0), TextAnchor.UpperLeft);
            UIFactory.Stretch(row);
            var left = UIFactory.VStack(row, 6, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(left, null, null, 1, 1);
            UIFactory.TextField(left, "Player name", () => s.PlayerName, v => { if (!string.IsNullOrWhiteSpace(v)) s.PlayerName = v.Trim(); });
            UIFactory.Toggle(left, "Snap turning (off = smooth)", s.SnapTurn, v => s.SnapTurn = v, 28);
            UIFactory.Slider(left, "Snap angle", 15, 90, s.SnapAngle, true, v => $"{v:0}°", v => s.SnapAngle = Mathf.Round(v / 15f) * 15f);
            UIFactory.Slider(left, "Smooth turn speed", 30, 360, s.SmoothTurnSpeed, true, v => $"{v:0}°/s", v => s.SmoothTurnSpeed = v);
            UIFactory.Toggle(left, "Move where I look (off = where my hand points)", s.HeadRelativeMovement, v => s.HeadRelativeMovement = v, 26);
            UIFactory.Toggle(left, "Left-handed (weapon in left hand) - restart to apply", s.LeftHanded, v => s.LeftHanded = v, 26);
            UIFactory.Toggle(left, "Helmet HUD (off = classic HUD)", s.HelmetHud, v => App.Hud.SetTheme(v), 26);
            UIFactory.Button(left, "HUD layout: move, resize, choose eyes", () => App.Menu.Show(new HudPage()), ButtonStyle.Secondary, 28, 76);

            var right = UIFactory.VStack(row, 6, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(right, null, null, 1, 1);
            UIFactory.Slider(right, "Seated height boost", 0, 0.8f, s.HeightOffset, false, v => $"{v * 100:0} cm", v => { s.HeightOffset = v; if (App.Rig.IsXR) App.Rig.HeightOffset.localPosition = new Vector3(0, v, 0); });
            UIFactory.Slider(right, "Volume", 0, 1, s.Volume, false, v => $"{v * 100:0}%", v => { s.Volume = v; App.Sounds.Volume = v; });
            UIFactory.Slider(right, "Mouse sensitivity", 0.2f, 3f, s.MouseSensitivity, false, v => $"{v:0.0}x", v => s.MouseSensitivity = v);
            UIFactory.Slider(right, "Graphics (lower = quieter, cooler GPU)", 0, 2, s.GraphicsQuality, true, v => GraphicsQuality.Label((int)v),
                v => { s.GraphicsQuality = (int)v; GraphicsQuality.Apply(s.GraphicsQuality); });
            UIFactory.TextField(right, "Master server(s) for the Internet tab", () => s.MasterServers, v => s.MasterServers = v.Trim(), false, "host:27010");
            UIFactory.Toggle(right, "Force desktop mode (no VR) - restart to apply", s.ForceDesktop, v => s.ForceDesktop = v, 26);
            UIFactory.Size(UIFactory.Label(right, $"Your player ID (give it to a server admin to be added to admins.cfg):\n<color=#ffd27a>{s.PlayerGuid}</color>", 22, TextAnchor.UpperLeft, UIFactory.TextDim), null, 70);
            UIFactory.Spacer(right);
            var buttons = UIFactory.HStack(right, 16, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleRight);
            UIFactory.Size(buttons, null, 84);
            UIFactory.Size(UIFactory.Rect("Spacer", buttons), null, null, 1, -1);
            UIFactory.Size(UIFactory.Button(buttons, "Controller mapping", () => App.Menu.Show(new ControlsPage()), ButtonStyle.Secondary, 30), 340, 84);
            UIFactory.Size(UIFactory.Button(buttons, "Save & Back", () => { App.SaveSettings(); App.Menu.Back(); }), 320, 84);
        }

        public override void OnClosed() => App.SaveSettings();
    }

    // ============================================================================ controller mapping

    /// <summary>Remap every VR button action, and mirror the stick/face-button layout between hands.</summary>
    public sealed class ControlsPage : MenuPage
    {
        public override string Title => "Controller Mapping";
        public override string Subtitle => "Click a button to cycle through inputs";

        private readonly List<(string action, Button button)> rows = new List<(string, Button)>();

        public override void Build(RectTransform root)
        {
            var s = App.Settings;
            rows.Clear();
            var col = UIFactory.VStack(root, 10, new RectOffset(0, 0, 0, 0));
            UIFactory.Stretch(col);
            UIFactory.Toggle(col, "Mirror controls (swap sticks and A/B with X/Y; trigger and grip stay on the weapon hand)", s.MirrorControls,
                v => { s.MirrorControls = v; Refresh(); }, 26);
            UIFactory.Toggle(col, "Hands-on reloading: grab ammo from the pouch on your hip and load it into the gun", s.ManualReload,
                v => s.ManualReload = v, 26);

            var grid = UIFactory.HStack(col, 30, new RectOffset(0, 0, 0, 0), TextAnchor.UpperLeft);
            UIFactory.Size(grid, null, null, 1, 1);
            const int columns = 3;
            var half = (RigInput.Remappable.Length + columns - 1) / columns;
            for (var c = 0; c < columns; c++)
            {
                var list = UIFactory.VStack(grid, 6, new RectOffset(0, 0, 0, 0));
                UIFactory.Size(list, null, null, 1, 1);
                for (var i = c * half; i < Mathf.Min(RigInput.Remappable.Length, (c + 1) * half); i++)
                {
                    var action = RigInput.Remappable[i];
                    UIFactory.Size(UIFactory.Label(list, RigInput.ActionLabel(action), 26, TextAnchor.LowerLeft, UIFactory.TextDim), null, 36);
                    var b = UIFactory.Button(list, "", () => Cycle(action), ButtonStyle.Secondary, 30, 66);
                    rows.Add((action, b));
                }
            }
            var hand = s.LeftHanded ? "left" : "right";
            UIFactory.Size(UIFactory.Label(col, $"Weapon hand: {hand} (change in Settings > Left-handed). Moving and turning sticks swap with Mirror controls. " +
                "The left controller's menu button always opens the menu.", 22, TextAnchor.UpperLeft, UIFactory.TextDim), null, 60);
            var buttons = UIFactory.HStack(col, 16, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleRight);
            UIFactory.Size(buttons, null, 84);
            UIFactory.Size(UIFactory.Rect("Spacer", buttons), null, null, 1, -1);
            UIFactory.Size(UIFactory.Button(buttons, "Reset to defaults", () => { s.Bindings.Clear(); s.MirrorControls = false; App.Menu.Replace(new ControlsPage()); }, ButtonStyle.Ghost, 28), 340, 84);
            UIFactory.Size(UIFactory.Button(buttons, "Save & Back", () => { App.SaveSettings(); App.Menu.Back(); }), 320, 84);
            Refresh();
        }

        private void Cycle(string action)
        {
            var s = App.Settings;
            var current = RigInput.BindingFor(s, action);
            var i = System.Array.IndexOf(RigInput.Options, current);
            s.Bindings[action] = RigInput.Options[(i + 1) % RigInput.Options.Length];
            Refresh();
        }

        private void Refresh()
        {
            var s = App.Settings;
            foreach (var (action, button) in rows)
            {
                var binding = RigInput.BindingFor(s, action);
                var label = RigInput.OptionLabel(s, binding);
                // Flag inputs used by more than one action so double-bindings are obvious.
                var shared = binding != "none" && rows.Exists(r => r.action != action && RigInput.BindingFor(s, r.action) == binding);
                UIFactory.SetButtonText(button, shared ? label + "  <color=#ff8a5c>(shared)</color>" : label);
            }
        }

        public override void OnClosed() => App.SaveSettings();
    }

    // ============================================================================ level creator info

    public sealed class LevelCreatorPage : MenuPage
    {
        public override string Title => "Level Creator";

        public override void Build(RectTransform root)
        {
            var col = UIFactory.VStack(root, 16, new RectOffset(0, 0, 0, 0));
            UIFactory.Stretch(col);
            var text =
                "<b>Build maps in the Unity editor:</b> open the project and choose <color=#ffd27a>TF_VR > Level Creator</color>. Add boxes, ramps, stairs and " +
                "cylinders, drop in spawns, control points, flags, health/ammo and resupply lockers, then press <b>Play-test</b> to jump straight in with bots.\n\n" +
                "<b>Or describe a map to Claude:</b> maps are plain JSON (docs/LEVEL_CREATION.md), so an assistant can write a complete, playable map from a description.\n\n" +
                "<b>Sharing:</b> put the .json in your server's tfvr/maps folder. Players without the map download it automatically when they join, like TF2's map downloads.\n\n" +
                $"<b>Your local maps folder</b> (maps here appear in Create Server):\n<color=#b8ad9e>{ClientPaths.MapsDir}</color>";
            UIFactory.Size(UIFactory.Label(col, text, 28, TextAnchor.UpperLeft), null, null, -1, 1);
            var row = UIFactory.HStack(col, 16, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(row, null, 84);
            UIFactory.Size(UIFactory.Button(row, "Back", () => App.Menu.Back(), ButtonStyle.Secondary), 200, 84);
            if (!App.IsXR && !Application.isMobilePlatform)
                UIFactory.Size(UIFactory.Button(row, "Open maps folder", () => Application.OpenURL("file://" + ClientPaths.MapsDir), ButtonStyle.Secondary, 30), 340, 84);
        }
    }

    // ============================================================================ connecting

    public sealed class ConnectingPage : MenuPage
    {
        private readonly string address;
        private Text status;
        private Image bar;
        public ConnectingPage(string address) { this.address = address; }
        public override string Title => "Connecting";
        public override string Subtitle => address;

        public override void Build(RectTransform root)
        {
            var col = UIFactory.VStack(root, 24, new RectOffset(120, 120, 120, 0));
            UIFactory.Stretch(col);
            status = UIFactory.Label(col, "Connecting...", 40, TextAnchor.MiddleCenter);
            UIFactory.Size(status, null, 80);
            var bg = UIFactory.Panel(col, UIFactory.PanelLight, "Progress");
            UIFactory.Size(bg, null, 30);
            bar = UIFactory.Panel(bg.transform, UIFactory.Accent, "Fill");
            bar.rectTransform.anchorMin = Vector2.zero;
            bar.rectTransform.anchorMax = new Vector2(0, 1);
            bar.rectTransform.offsetMin = bar.rectTransform.offsetMax = Vector2.zero;
            UIFactory.Spacer(col, 40, 0);
            var b = UIFactory.Button(col, "Cancel", () => App.Disconnect("Cancelled."), ButtonStyle.Secondary);
            UIFactory.Size(b, 300, 84);
        }

        public override void Tick()
        {
            var s = App.Session;
            var n = App.Net;
            if (s == null || n == null) return;
            var text = n.State == NetClient.Status.Resolving ? "Looking up server..." :
                       n.State == NetClient.Status.Connecting ? "Connecting..." :
                       s.State == ClientSession.Phase.Handshake ? "Joining..." : s.StatusText;
            status.text = text;
            var p = s.State == ClientSession.Phase.DownloadingMap ? s.Progress : n.State == NetClient.Status.Connected ? 0.5f : 0.1f + Mathf.PingPong(Time.time * 0.3f, 0.3f);
            bar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(p), 1);
        }
    }

    // ============================================================================ in-game: team, class, pause, admin

    public sealed class TeamSelectPage : MenuPage
    {
        public override string Title => "Choose a Team";
        public override string Subtitle => App.Session != null ? $"{App.Session.MapName}  ·  {GameModes.Title(App.Session.Mode)}" : "";

        public override void Build(RectTransform root)
        {
            var s = App.Session;
            var col = UIFactory.VStack(root, 24, new RectOffset(0, 0, 10, 0));
            UIFactory.Stretch(col);
            var row = UIFactory.HStack(col, 40, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleCenter);
            UIFactory.Size(row, null, 360);
            int Count(Team t) => s?.Players.Values.Count(p => p.Team == t) ?? 0;
            UIFactory.Size(UIFactory.Button(row, $"RED\n<size=30>{Count(Team.Red)} players</size>", () => s?.JoinTeam(Team.Red), ButtonStyle.Red, 64, 340), 560, 340);
            UIFactory.Size(UIFactory.Button(row, $"BLUE\n<size=30>{Count(Team.Blue)} players</size>", () => s?.JoinTeam(Team.Blue), ButtonStyle.Blue, 64, 340), 560, 340);
            var row2 = UIFactory.HStack(col, 30, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleCenter);
            UIFactory.Size(row2, null, 90);
            UIFactory.Size(UIFactory.Button(row2, "Auto-assign", () => s?.JoinTeam(Team.Unassigned, true), ButtonStyle.Primary), 360, 84);
            UIFactory.Size(UIFactory.Button(row2, "Spectate", () => s?.JoinTeam(Team.Spectator), ButtonStyle.Secondary), 300, 84);
            UIFactory.Size(UIFactory.Button(row2, "Disconnect", () => App.Disconnect(), ButtonStyle.Danger), 300, 84);
        }
    }

    public sealed class ClassSelectPage : MenuPage
    {
        public override string Title => "Choose a Class";
        public override string Subtitle => App.Session != null ? $"Team {Teams.Name(App.Session.LocalTeam)}" : "";

        public override void Build(RectTransform root)
        {
            var s = App.Session;
            var defs = s?.Defs ?? GameDefs.CreateDefault();
            var col = UIFactory.VStack(root, 18, new RectOffset(0, 0, 0, 0));
            UIFactory.Stretch(col);
            // Six classes fill the page. Seven or eight go four in a row; from nine on the list scrolls.
            var columns = defs.Classes.Count <= 6 ? 3 : 4;
            var width = columns == 3 ? 490 : 355;
            var grid = UIFactory.Grid(defs.Classes.Count > 8 ? UIFactory.ScrollList(col) : col, new Vector2(width, 290), new Vector2(20, 20), columns);
            UIFactory.Size(grid, null, defs.Classes.Count > 8 ? (defs.Classes.Count + columns - 1) / columns * 310 : 620);
            for (var i = 0; i < defs.Classes.Count; i++)
            {
                var idx = i;
                var c = defs.Classes[i];
                var weapons = string.Join(", ", Enumerable.Range(0, 3).Select(slot => defs.Weapon(LoadoutPage.ChosenWeapon(defs, idx, slot))?.Name).Where(n => n != null));
                var label = $"<b><size=38>{c.Name}</size></b>\n<size=23>{c.Health} HP · speed {c.Speed:0.#}{(c.Jumps > 1 ? " · double jump" : "")}</size>\n<size=21>{weapons}</size>\n<size={(columns == 3 ? 20 : 18)}><color=#3a2e22>{c.Description}</color></size>";
                var cell = UIFactory.VStack(grid, 6, new RectOffset(0, 0, 0, 0));
                var b = UIFactory.Button(cell, label, () => s?.JoinClass(idx), s != null && s.LocalClass == idx ? ButtonStyle.Primary : ButtonStyle.Secondary, 26, 232);
                UIFactory.Size(UIFactory.Button(cell, "Loadout", () => App.Menu.Show(new LoadoutPage(idx)), ButtonStyle.Secondary, 24, 52), width, 52);
                var img = b.GetComponent<Image>();
                var accent = MaterialLibrary.Hex(c.Color);
                var colors = b.colors;
                colors.normalColor = Color.Lerp(UIFactory.PanelLight, accent, 0.35f);
                colors.highlightedColor = Color.Lerp(UIFactory.PanelLight, accent, 0.7f);
                b.colors = colors;
                var t = b.GetComponentInChildren<Text>();
                t.alignment = TextAnchor.MiddleCenter;
                t.fontStyle = FontStyle.Normal;
                t.color = UIFactory.TextColor;
            }
            var row = UIFactory.HStack(col, 20, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(row, null, 84);
            UIFactory.Size(UIFactory.Button(row, "Change team", () => App.ShowTeamSelect(), ButtonStyle.Secondary), 300, 84);
            if (s != null && s.Alive) UIFactory.Size(UIFactory.Button(row, "Resume", () => App.CloseMenus(), ButtonStyle.Secondary), 240, 84);
        }
    }

    /// <summary>Pick one weapon per slot for a class. Picks are saved in settings and used the next time you spawn.</summary>
    public sealed class LoadoutPage : MenuPage
    {
        private const float ButtonHeight = 68;
        private readonly int classIndex;
        public LoadoutPage(int classIndex) { this.classIndex = classIndex; }

        private static GameDefs Defs => App.Session?.Defs ?? GameDefs.CreateDefault();
        public override string Title => $"{Defs.Class(classIndex)?.Name ?? "Class"} Loadout";
        public override string Subtitle => "Pick a weapon for each slot. Changes apply when you next spawn.";

        /// <summary>The weapon index your saved picks give a class in a slot (stock when nothing valid is saved).</summary>
        public static int ChosenWeapon(GameDefs defs, int classIndex, int slot)
        {
            var c = defs.Class(classIndex);
            var id = c != null ? App.Settings.LoadoutPick(c.Id, slot) : null;
            return defs.LoadoutWeaponIndex(classIndex, slot, id != null ? defs.WeaponIndexOf(id) : -1);
        }

        public override void Build(RectTransform root)
        {
            var defs = Defs;
            var c = defs.Class(classIndex);
            var col = UIFactory.VStack(root, 12, new RectOffset(0, 0, 0, 0));
            UIFactory.Stretch(col);
            if (c == null) return;
            for (var slot = 0; slot < 3; slot++)
            {
                var sl = slot;
                var chosen = ChosenWeapon(defs, classIndex, slot);
                // The buttons in a row, and the text under them over the full width: some weapons have a lot to tell.
                var row = UIFactory.HStack(col, 14, new RectOffset(0, 0, 0, 0));
                UIFactory.Size(row, null, ButtonHeight);
                var name = UIFactory.Label(row, GameDefs.SlotNames[slot], 30, TextAnchor.MiddleLeft, UIFactory.TextColor, FontStyle.Bold);
                UIFactory.Size(name, 170, ButtonHeight);
                foreach (var wi in defs.SlotOptions(classIndex, slot))
                {
                    var w = defs.Weapon(wi);
                    var stock = wi == defs.SlotWeaponIndex(classIndex, slot);
                    var pick = wi;
                    UIFactory.Size(UIFactory.Button(row, w.Name + (stock ? "\n<size=20>(stock)</size>" : ""), () =>
                    {
                        App.Settings.SetLoadoutPick(c.Id, sl, stock ? "" : defs.Weapon(pick).Id);
                        App.SaveSettings();
                        App.Menu.Rebuild();
                    }, wi == chosen ? ButtonStyle.Primary : ButtonStyle.Secondary, 26, ButtonHeight), 320, ButtonHeight);
                }
                var cw = defs.Weapon(chosen);
                var info = UIFactory.Label(col, cw == null ? "" : $"<b>{cw.Name}</b>  {cw.Description}\n<size=20>{cw.Summary()}</size>", 23, TextAnchor.UpperLeft, UIFactory.TextDim);
                UIFactory.Size(info, null, null, 1, 1);
            }
            var buttons = UIFactory.HStack(col, 20, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(buttons, null, 84);
            var s = App.Session;
            if (s != null) UIFactory.Size(UIFactory.Button(buttons, $"Play as {c.Name}", () => s.JoinClass(classIndex), ButtonStyle.Primary), 360, 84);
            UIFactory.Size(UIFactory.Button(buttons, "Back", () => App.Menu.Back(), ButtonStyle.Secondary), 240, 84);
        }
    }

    public sealed class PausePage : MenuPage
    {
        public override string Title => App.Session?.ServerName ?? "Paused";
        public override string Subtitle => App.Session != null ? $"{App.Session.MapName}  ·  {GameModes.Title(App.Session.Mode)}" : "";

        public override void Build(RectTransform root)
        {
            var s = App.Session;
            var row = UIFactory.HStack(root, 40, new RectOffset(0, 0, 0, 0), TextAnchor.UpperLeft);
            UIFactory.Stretch(row);
            const int size = 34, high = 76; // nine buttons have to fit
            var left = UIFactory.VStack(row, 8, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(left, 560, null, 0, 1);
            UIFactory.Button(left, "Resume", () => App.CloseMenus(), ButtonStyle.Primary, 40, 88);
            UIFactory.Button(left, "Change Class", () => App.ShowClassSelect(), ButtonStyle.Secondary, size, high);
            UIFactory.Button(left, "Change Team", () => App.ShowTeamSelect(), ButtonStyle.Secondary, size, high);
            UIFactory.Button(left, "Chat", () => App.OpenChat(false), ButtonStyle.Secondary, size, high);
            UIFactory.Button(left, "Team Chat", () => App.OpenChat(true), ButtonStyle.Secondary, size, high);
            if (s != null && s.IsAdmin) UIFactory.Button(left, "Server Admin", () => App.Menu.Show(new AdminPage()), ButtonStyle.Secondary, size, high);
            UIFactory.Button(left, "Settings", () => App.Menu.Show(new SettingsPage()), ButtonStyle.Secondary, size, high);
            if (s != null && s.Alive) UIFactory.Button(left, "Suicide (respawn)", () => { s.SendSuicide(); App.CloseMenus(); }, ButtonStyle.Ghost, size, high);
            UIFactory.Spacer(left);
            UIFactory.Button(left, App.Listen != null ? "Stop Server & Leave" : "Disconnect", () => App.Disconnect(), ButtonStyle.Danger, size, high);

            var right = UIFactory.VStack(row, 10, new RectOffset(20, 20, 10, 10));
            UIFactory.Size(right, null, null, 1, 1);
            right.gameObject.AddComponent<Image>().color = new Color(1, 1, 1, 0.04f);
            var players = s?.Players.Values.OrderBy(p => p.Team).ThenByDescending(p => p.Score).ToList() ?? new List<PlayerInfoEntry>();
            UIFactory.Size(UIFactory.Label(right, $"Players ({players.Count})", 30, TextAnchor.MiddleLeft, UIFactory.AccentLight, FontStyle.Bold), null, 44);
            var list = UIFactory.ScrollList(right, 4);
            foreach (var p in players)
            {
                var color = p.Team == Team.Red ? "#e0574a" : p.Team == Team.Blue ? "#5c93db" : "#b8ad9e";
                var cls = s.Defs.Class(p.ClassId == Protocol.NoClass ? -1 : p.ClassId)?.Name ?? "-";
                UIFactory.Size(UIFactory.Label(list, $"<color={color}>{p.Name}</color>  <size=22><color=#b8ad9e>{cls} · {p.Score} pts · {(p.IsBot ? "bot" : p.Ping + " ms")}</color></size>", 26), null, 38);
            }
            if (s != null && !string.IsNullOrWhiteSpace(s.Motd))
                UIFactory.Size(UIFactory.Label(right, s.Motd, 22, TextAnchor.UpperLeft, UIFactory.TextDim), null, 90);
        }
    }

    /// <summary>In-game admin tools (for players listed in the server's admins.cfg, or the host of a listen server).</summary>
    public sealed class AdminPage : MenuPage
    {
        public override string Title => "Server Admin";

        public override void Build(RectTransform root)
        {
            var s = App.Session;
            var row = UIFactory.HStack(root, 30, new RectOffset(0, 0, 0, 0), TextAnchor.UpperLeft);
            UIFactory.Stretch(row);

            var maps = UIFactory.VStack(row, 8, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(maps, 520, null, 0, 1);
            UIFactory.Size(UIFactory.Label(maps, "Change map", 28, TextAnchor.MiddleLeft, UIFactory.TextDim), null, 36);
            var list = UIFactory.ScrollList(maps);
            foreach (var m in s.MapList.Maps)
            {
                var map = m;
                var b = UIFactory.Button(list, map, () => App.Menu.ShowModal("Change map?", $"Switch everyone to {map}?", "Change", () => s.SendAdmin("changelevel " + map), "Cancel"), map == s.MapName ? ButtonStyle.Primary : ButtonStyle.Ghost, 28, 60);
                b.GetComponentInChildren<Text>().alignment = TextAnchor.MiddleLeft;
            }

            var tools = UIFactory.VStack(row, 12, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(tools, 420, null, 0, 1);
            UIFactory.Size(UIFactory.Label(tools, "Round & bots", 28, TextAnchor.MiddleLeft, UIFactory.TextDim), null, 36);
            UIFactory.Button(tools, "Restart round", () => s.SendAdmin("mp_restartgame 3"), ButtonStyle.Secondary, 30, 76);
            UIFactory.Button(tools, "Add 2 bots", () => s.SendAdmin("bot_add 2"), ButtonStyle.Secondary, 30, 76);
            UIFactory.Button(tools, "Remove all bots", () => s.SendAdmin("tfvr_bot_quota 0; bot_kick all"), ButtonStyle.Secondary, 30, 76);
            UIFactory.Button(tools, "Show server status", () => s.SendAdmin("status"), ButtonStyle.Secondary, 30, 76);
            UIFactory.Button(tools, "Type a console command", () => ScreenKeyboard.Open("Console command", "", false, cmd => s.SendAdmin(cmd)), ButtonStyle.Secondary, 30, 76);
            if (GameConstants.CheatsInThisBuild)
            {
                // The server refuses the first one unless you host, and the others until it is on.
                cheatsAllowed = UIFactory.Button(tools, "", () => s.SendAdmin(Has(Cheats.Allowed) ? "sv_cheats 0" : "sv_cheats 1"), ButtonStyle.Secondary, 30, 76).GetComponentInChildren<Text>();
                var cheats = UIFactory.HStack(tools, 8, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleCenter);
                UIFactory.Size(cheats, null, 76);
                foreach (var (cheat, name, command) in CheatButtons)
                {
                    var b = UIFactory.Button(cheats, name, () => s.SendAdmin(command), ButtonStyle.Secondary, 24, 76);
                    UIFactory.Size(b, 134, 76);
                    cheatTexts.Add((cheat, name, b.GetComponentInChildren<Text>()));
                }
                ShowCheats();
            }
            UIFactory.Spacer(tools);
            UIFactory.Button(tools, "Back", () => App.Menu.Back(), ButtonStyle.Secondary, 30, 80);

            var players = UIFactory.VStack(row, 8, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(players, null, null, 1, 1);
            UIFactory.Size(UIFactory.Label(players, "Players (tap to kick)", 28, TextAnchor.MiddleLeft, UIFactory.TextDim), null, 36);
            var plist = UIFactory.ScrollList(players);
            foreach (var p in s.Players.Values.Where(p => p.Id != s.LocalId).OrderBy(p => p.Name))
            {
                var id = p.Id;
                var name = p.Name;
                UIFactory.Button(plist, $"{name}{(p.IsBot ? " (bot)" : "")}", () => App.Menu.ShowModal("Kick player?", $"Kick {name} from the server?", "Kick", () => s.SendAdmin($"kick #{id}"), "Cancel"), ButtonStyle.Ghost, 26, 56);
            }
            // Console output: full history, wrapped, scrollable, and updated live as replies arrive.
            UIFactory.Size(UIFactory.Label(players, "Console output", 24, TextAnchor.MiddleLeft, UIFactory.TextDim), null, 30);
            var outList = UIFactory.ScrollList(players, 0);
            UIFactory.Size(outList.parent.parent, null, 300, -1, 0);
            output = UIFactory.Label(outList, App.ConsoleLog, 19, TextAnchor.UpperLeft, UIFactory.TextColor);
            output.horizontalOverflow = HorizontalWrapMode.Wrap;
            output.verticalOverflow = VerticalWrapMode.Overflow;
            scroll = outList.GetComponentInParent<ScrollRect>();
            shownVersion = App.ConsoleVersion;
            ScrollToEnd();
        }

        private Text output;
        private ScrollRect scroll;
        private int shownVersion;

        private static readonly (Cheats cheat, string name, string command)[] CheatButtons =
            { (Cheats.God, "God", "god"), (Cheats.Fly, "Fly", "fly"), (Cheats.InfiniteAmmo, "Ammo", "infammo") };
        private Text cheatsAllowed;
        private readonly List<(Cheats cheat, string name, Text text)> cheatTexts = new List<(Cheats, string, Text)>();

        private static bool Has(Cheats cheat) => App.Session != null && (App.Session.Local.Cheats & cheat) != 0;

        private void ShowCheats()
        {
            if (cheatsAllowed == null) return;
            cheatsAllowed.text = Has(Cheats.Allowed) ? "Cheats: allowed" : "Cheats: off";
            foreach (var (cheat, name, text) in cheatTexts)
            {
                if (text == null) continue; // from before the page was built again
                text.text = Has(cheat) ? name + " ON" : name;
                text.color = Has(cheat) ? UIFactory.AccentLight : Has(Cheats.Allowed) ? UIFactory.TextColor : UIFactory.TextDim;
            }
        }

        public override void Tick()
        {
            ShowCheats();
            if (output == null || shownVersion == App.ConsoleVersion) return;
            shownVersion = App.ConsoleVersion;
            // Keep following new output only if you're already at the bottom, so you can scroll back and read.
            var atEnd = scroll == null || scroll.verticalNormalizedPosition < 0.02f;
            output.text = App.ConsoleLog;
            if (atEnd) ScrollToEnd();
        }

        private void ScrollToEnd()
        {
            if (scroll == null) return;
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 0f;
        }
    }
}
