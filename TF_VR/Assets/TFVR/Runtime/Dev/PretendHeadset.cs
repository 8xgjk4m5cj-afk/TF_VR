using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TFVR.Server;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;

namespace TFVR.Client
{
    /// <summary>
    /// Developer tool: plays the VR game without a headset, following a script, and saves pictures of what each eye
    /// would see. That way VR-only features (touch menu, scope, hand reload, HUD) can be checked on any PC:
    ///   TF_VR.exe -batchmode -fakevr script.txt -shots outFolder -logFile log.txt
    /// The headset and controllers are simulated input devices, so the game's own input, hands and menus run exactly as
    /// in VR. Results are logged as "PRETEND: ..." lines; the exit code is the number of failed "expect" lines.
    /// Only active with -fakevr; such runs never read or save the player's settings.
    /// Positions are metres from where you stand (x right, y up, z ahead); angles are yaw (right) and pitch (down).
    /// Commands: see <see cref="Run"/>.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class PretendHeadset : MonoBehaviour
    {
        public static bool Requested => CommandLine.Has("-fakevr");

        private const float HalfEyeDistance = 0.032f;
        private const float EyeFov = 96f;      // degrees, about what a Quest 3 eye sees
        private const int PictureSize = 1100;  // px

        private sealed class Hand
        {
            public XRSimulatedController Device;
            public XRSimulatedControllerState State;
            public Vector3 Pos;
            public Quaternion Aim = Quaternion.identity; // where the hand points (the grip is tilted from this, see PlayerRig.FixAim)
        }

        private XRSimulatedHMD hmd;
        private XRSimulatedHMDState hmdState;
        private readonly Hand left = new Hand { Pos = new Vector3(-0.25f, 1.05f, 0.3f) }, right = new Hand { Pos = new Vector3(0.25f, 1.05f, 0.3f) };
        private string outDir;
        private int failures;
        private static GameApp App => GameApp.I;

        public static void Create()
        {
            var go = new GameObject("Pretend Headset");
            DontDestroyOnLoad(go);
            var p = go.AddComponent<PretendHeadset>();
            p.hmd = InputSystem.AddDevice<XRSimulatedHMD>();
            p.left.Device = InputSystem.AddDevice<XRSimulatedController>("Pretend Left");
            InputSystem.SetDeviceUsage(p.left.Device, UnityEngine.InputSystem.CommonUsages.LeftHand);
            p.right.Device = InputSystem.AddDevice<XRSimulatedController>("Pretend Right");
            InputSystem.SetDeviceUsage(p.right.Device, UnityEngine.InputSystem.CommonUsages.RightHand);
            p.SetHead(new Vector3(0, 1.65f, 0), Quaternion.identity);
            p.Push();
        }

        private void SetHead(Vector3 pos, Quaternion rot)
        {
            hmdState.centerEyePosition = hmdState.devicePosition = pos;
            hmdState.centerEyeRotation = hmdState.deviceRotation = rot;
            hmdState.isTracked = true;
            hmdState.trackingState = 3;
        }

        private void Push()
        {
            InputState.Change(hmd, hmdState);
            foreach (var h in new[] { left, right })
            {
                h.State.devicePosition = h.Pos;
                h.State.deviceRotation = h.Aim * Quaternion.Euler(35f, 0, 0);
                h.State.isTracked = true;
                h.State.trackingState = 3;
                InputState.Change(h.Device, h.State);
            }
        }

        private void Update()
        {
            Push();
            // The simulated controllers have no "aim" pose (real ones do), so it is put straight onto the rig.
            var rig = App != null ? App.Rig : null;
            if (rig == null) return;
            SetAim(rig.LeftAim, left);
            SetAim(rig.RightAim, right);
        }

        private static void SetAim(Transform aim, Hand h)
        {
            var driver = aim.GetComponent<UnityEngine.InputSystem.XR.TrackedPoseDriver>();
            if (driver != null) driver.enabled = false;
            aim.localPosition = h.Pos;
            aim.localRotation = h.Aim;
        }

        /// <summary>Called by GameApp once the game is ready.</summary>
        public static void Begin()
        {
            var p = FindAnyObjectByType<PretendHeadset>();
            p.outDir = CommandLine.Get("-shots") ?? Application.persistentDataPath;
            Directory.CreateDirectory(p.outDir);
            p.StartCoroutine(p.Run(File.ReadAllLines(CommandLine.Get("-fakevr"))));
        }

        // ------------------------------------------------------------------ the script

        private IEnumerator Run(string[] lines)
        {
            Say("started");
            for (var n = 0; n < lines.Length; n++)
            {
                var line = lines[n].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var a = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var rest = line.Length > a[0].Length ? line.Substring(a[0].Length).Trim() : "";
                IEnumerator step = null;
                try { step = Step(a, rest); }
                catch (Exception e) { Fail($"line {n + 1} \"{line}\": {e.GetType().Name} {e.Message}"); }
                if (step != null) yield return step;
                yield return null;
            }
            Say(failures == 0 ? "DONE, everything as expected" : $"DONE with {failures} failure(s)");
            Application.Quit(failures);
        }

        private IEnumerator Step(string[] a, string rest)
        {
            float F(int i, float fallback = 0f) => i < a.Length ? float.Parse(a[i], CultureInfo.InvariantCulture) : fallback;
            var s = App.Session;
            switch (a[0].ToLowerInvariant())
            {
                // ---- time
                case "wait": return Wait(F(1));
                case "waitfor": return WaitFor(rest);
                // ---- body: head x y z yaw pitch roll | left/right x y z yaw pitch roll | move left/right x y z seconds
                case "head": SetHead(new Vector3(F(1), F(2, 1.65f), F(3)), Quaternion.Euler(F(5), F(4), F(6))); return null;
                case "left": case "right": { var h = HandOf(a[0]); h.Pos = new Vector3(F(1), F(2), F(3)); h.Aim = Quaternion.Euler(F(5), F(4), F(6)); return null; }
                case "move": return Glide(HandOf(a[1]), new Vector3(F(2), F(3), F(4)), F(5, 0.3f));
                case "hold": case "release": Button(HandOf(a[1]), a[2], a[0] == "hold"); return null;
                case "press": return Press(HandOf(a[1]), a[2]);
                case "stick": HandOf(a[1]).State.primary2DAxis = new Vector2(F(2), F(3)); return null;
                // ---- game: host map bots | team red/blue | class id weapon weapon ... | slot n | admin ... | page name
                case "host": App.HostGame(new HostConfig { Name = "Pretend", Map = a[1], Bots = (int)F(2), MaxPlayers = 12, Port = 27993, LanOnly = true }); return null;
                case "team": s.JoinTeam(a[1] == "red" ? Team.Red : Team.Blue); return null;
                case "class": JoinClass(a); return null;
                case "slot": return SwitchTo((int)F(1));
                case "admin": s.SendAdmin(rest); return null;
                case "page": App.OpenMenu(Page(a[1]), true); return null;
                case "loadout": ShowLoadout(a[1], a.Skip(2)); return null; // loadout class weapon weapon ...
                case "classes": return ClassPage((int)F(1)); // classes n: the class page as if there were n classes (in a match)
                case "loadouts": return AllLoadouts(); // every weapon's text on the loadout page must fit its box
                case "menu": if (a[1] == "open") App.OpenMenu(new PausePage(), true); else App.CloseMenus(); return null;
                case "hp": App.Hud.SetHealth((int)F(1), (int)F(2), true); return null;
                case "theme": App.Hud.SetTheme(a[1] != "classic"); return null;
                case "savedhud": SavedHud(); return null; // the HUD layout as text and back, as when the game is started again
                case "teleport": App.Rig.Teleport(new Vector3(F(1), F(2), F(3)), F(4)); return null;
                // ---- hosted server: place x y z yaw (you) | statue team class weapon x y z yaw (a bot that stands still) | charge 0..1 (your heal beam)
                case "place":
                    App.Rig.Teleport(new Vector3(F(1), F(2), F(3)), F(4));
                    OnServer(g => g.ForceSetPosition(g.PlayerById(App.Session.LocalId), new Vec3(F(1), F(2), F(3)), Vec3.Zero));
                    return null;
                case "statue": OnServer(g => Statue(g, a[1] == "red" ? Team.Red : Team.Blue, a[2], a[3], new Vec3(F(4), F(5), F(6)), F(7))); return null;
                case "charge": OnServer(g => g.PlayerById(App.Session.LocalId).BeamCharge = F(1)); return null;
                // ---- pictures: shot name [fov] (middle of the head) | eyes name | world name x y z atx aty atz [fov]
                case "shot": Picture(a[1], App.Rig.Head.position, App.Rig.Head.rotation, F(2, EyeFov), 0); return null;
                case "eyes":
                    for (var e = 0; e < 2; e++)
                        Picture(a[1] + (e == 0 ? "_left" : "_right"), App.Rig.Head.position + App.Rig.Head.right * (e == 0 ? -HalfEyeDistance : HalfEyeDistance), App.Rig.Head.rotation, EyeFov, 2 + e);
                    return null;
                case "world":
                {
                    var from = new Vector3(F(2), F(3), F(4));
                    Picture(a[1], from, Quaternion.LookRotation(new Vector3(F(5), F(6), F(7)) - from), F(8, 60f), 0);
                    return null;
                }
                // ---- fingers: touch left|right label | swipe left|right dx dy label (cm) | reach left|right depth label (cm, stays there) | type text
                case "touch": return Swipe(HandOf(a[1]), Label(string.Join(" ", a.Skip(2))), Vector2.zero);
                case "swipe": return Swipe(HandOf(a[1]), Label(string.Join(" ", a.Skip(4))), new Vector2(F(2), F(3)) * 0.01f);
                case "reach": { var h = HandOf(a[1]); var to = Label(string.Join(" ", a.Skip(3))); return PutTip(h, to, Middle(to) + to.forward * F(2) * 0.01f, 0.2f); }
                case "type": return TypeText(rest);
                case "laser": return Laser(HandOf(a[1]), F(2), Label(string.Join(" ", a.Skip(3)))); // laser left|right cm label: point from that far and click
                case "jumps": return CountJumps(F(1), (int)F(2)); // jumps seconds atLeast: hold the jump button and count
                case "slide": return JumpAndLand(F(1), a[2] == "yes", F(3)); // slide secondsBeforeLanding yes|no [shove m/s]: jump (shoved forward like by a blast), press again that long before (negative: after) landing
                // ---- checks: expect page title | expect text ... | expect alive | expect clip n reserve | expect no text ...
                case "expect": Expect(rest); return null;
                case "print": Say(State()); return null;
                default: Fail("unknown command " + a[0]); return null;
            }
        }

        private void SavedHud()
        {
            var text = App.Settings.HudLayout.ToJson().ToJson(false);
            if (!TFVR.Shared.JsonValue.TryParse(text, out var j, out var error)) { Fail("HUD layout can't be read back: " + error); return; }
            var back = HudLayout.FromJson(j);
            foreach (var part in HudLayout.Parts)
                if (!back[part.Part].SameAs(App.Settings.HudLayout[part.Part])) Fail("HUD layout: " + part.Name + " changes when saved");
            Say("saved HUD layout: " + text);
        }

        private Hand HandOf(string name) => name.ToLowerInvariant() == "left" ? left : right;

        private static IEnumerator Wait(float seconds)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        private IEnumerator WaitFor(string what)
        {
            var end = Time.realtimeSinceStartup + 25f;
            while (!True(what)) { if (Time.realtimeSinceStartup > end) { Fail("gave up waiting for " + what + "; " + State()); yield break; } yield return null; }
        }

        private static IEnumerator Glide(Hand h, Vector3 to, float seconds)
        {
            var from = h.Pos;
            for (var t = 0f; t < seconds; t += Time.deltaTime) { h.Pos = Vector3.Lerp(from, to, t / seconds); yield return null; }
            h.Pos = to;
            yield return null;
        }

        // ------------------------------------------------------------------ fingers

        /// <summary>Something on the menu screen or keyboard, by the text on it ("slider:Volume" = the slider under it).</summary>
        private static Transform Label(string label)
        {
            if (label.StartsWith("slider:")) return Label(label.Substring(7)).parent.GetComponentInChildren<Slider>().transform;
            var texts = App.Touch.Panels.Where(p => p.Active).SelectMany(p => p.Canvas.GetComponentsInChildren<Text>()).ToList();
            var t = texts.FirstOrDefault(x => string.Equals(x.text, label, StringComparison.Ordinal))
                    ?? texts.FirstOrDefault(x => x.text.IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0);
            return t != null ? t.transform : throw new ArgumentException("nothing to touch says " + label);
        }

        /// <summary>Moves the hand so that its fingertip ends up at a point in the world, pointing straight at the panel (null: as it already points).</summary>
        private static IEnumerator PutTip(Hand h, Transform facing, Vector3 tip, float seconds)
        {
            var space = App.Rig.HeightOffset;
            if (facing != null) h.Aim = Quaternion.Inverse(space.rotation) * Quaternion.LookRotation(facing.forward, facing.up);
            var finger = ControllerModel.Tip(ReferenceEquals(h, FindAnyObjectByType<PretendHeadset>().left));
            return Glide(h, space.InverseTransformPoint(tip) - h.Aim * finger, seconds);
        }

        private static Vector3 Middle(Transform t) => t.TransformPoint(((RectTransform)t).rect.center);

        private static IEnumerator Swipe(Hand h, Transform on, Vector2 by)
        {
            var at = Middle(on);
            Vector3 forward = on.forward, side = on.right * by.x + on.up * by.y;
            yield return PutTip(h, on, at - forward * 0.05f, 0.2f);
            yield return PutTip(h, on, at + forward * 0.012f, 0.1f);
            if (by != Vector2.zero) yield return PutTip(h, on, at + forward * 0.012f + side, 0.3f);
            if (by != Vector2.zero) yield return Wait(0.15f);
            yield return PutTip(h, null, at - forward * 0.05f + side, 0.1f);
            yield return Wait(0.1f);
        }

        private static IEnumerator Laser(Hand h, float cm, Transform at)
        {
            yield return PutTip(h, at, Middle(at) - at.forward * cm * 0.01f, 0.2f);
            // The laser leaves the hand a little beside the tip: aim it at the middle of the label.
            h.Pos += h.Aim * new Vector3(0, ControllerModel.Tip(false).y, 0);
            yield return Wait(0.15f);
            yield return Press(h, "trigger");
            yield return Wait(0.15f);
        }

        private IEnumerator CountJumps(float seconds, int atLeast)
        {
            var jump = App.Rig.Input.Jump;
            int count = 0, presses = 0;
            var up = false;
            Button(right, "primary", true);
            for (var end = Time.time + seconds; Time.time < end;)
            {
                yield return null;
                if (jump.WasPressedThisFrame()) presses++;
                var rising = App.Rig.Motor.Velocity.y > 1f;
                if (rising && !up) count++;
                up = rising;
            }
            Button(right, "primary", false);
            if (count < atLeast || presses != 1) Fail($"{count} jumps from {presses} press(es) in {seconds} s");
            else Say($"ok: {count} jumps from one press in {seconds} s");
        }

        /// <summary>One jump and a second press around the landing, then held: did it slide, how fast, and did it stay on the ground?</summary>
        private IEnumerator JumpAndLand(float early, bool slides, float shove)
        {
            var m = App.Rig.Motor;
            while (!m.Grounded) yield return null;
            yield return Press(right, "primary");
            while (m.Grounded) yield return null;
            if (shove > 0f) m.ApplyImpulse(Vector3.forward * shove);
            // Back on flat ground the fall is as fast as the take-off.
            var landing = -Mathf.Sqrt(2f * TFVR.Shared.Game.GameConstants.Gravity * m.JumpHeight);
            while (!m.Grounded && m.Velocity.y > landing + early * TFVR.Shared.Game.GameConstants.Gravity) yield return null;
            if (early > 0f && m.Grounded) Fail("landed before the press: start on flat, open ground");
            if (early < 0f) { while (!m.Grounded) yield return null; yield return Wait(-early); }
            Button(right, "primary", true);
            var slid = false;
            float top = 0f, rise = 0f;
            var start = m.transform.position;
            for (var end = Time.time + 0.7f; Time.time < end;)
            {
                yield return null;
                slid |= m.Sliding;
                top = Mathf.Max(top, new Vector2(m.Velocity.x, m.Velocity.z).magnitude);
                rise = Mathf.Max(rise, m.Velocity.y);
            }
            Button(right, "primary", false);
            var what = $"pressed {early} s before landing: {(slid ? "slid" : "no slide")}, top speed {top:0.0} (run {m.Speed * m.SpeedScale:0.0}), {(rise > 1f ? "jumped" : "stayed down")}, {Vector3.Distance(start, m.transform.position):0.0} m";
            if (slid != slides || slid == rise > 1f) Fail(what); else Say("ok: " + what);
            yield return Wait(1.2f);
        }

        private IEnumerator TypeText(string text)
        {
            var n = 0;
            foreach (var c in text)
            {
                var hand = ++n % 2 == 0 ? left : right; // both hands, like real typing
                if (char.IsUpper(c)) yield return Swipe(hand, Label("Shift"), Vector2.zero);
                yield return Swipe(hand, Label(c == ' ' ? "Space" : c.ToString()), Vector2.zero);
            }
        }

        private static void Button(Hand h, string name, bool down)
        {
            switch (name.ToLowerInvariant())
            {
                case "trigger": h.State.trigger = down ? 1f : 0f; h.State = h.State.WithButton(ControllerButton.TriggerButton, down); break;
                case "grip": h.State.grip = down ? 1f : 0f; h.State = h.State.WithButton(ControllerButton.GripButton, down); break;
                case "primary": h.State = h.State.WithButton(ControllerButton.PrimaryButton, down); break;
                case "secondary": h.State = h.State.WithButton(ControllerButton.SecondaryButton, down); break;
                case "menu": h.State = h.State.WithButton(ControllerButton.MenuButton, down); break;
                case "stick": h.State = h.State.WithButton(ControllerButton.Primary2DAxisClick, down); break;
                default: throw new ArgumentException("no button called " + name);
            }
        }

        private static IEnumerator Press(Hand h, string name)
        {
            Button(h, name, true);
            yield return Wait(0.12f);
            Button(h, name, false);
            yield return Wait(0.08f);
        }

        private static void JoinClass(string[] a)
        {
            var defs = App.Session.Defs;
            var index = defs.Classes.FindIndex(c => c.Id == a[1]);
            if (index < 0) throw new ArgumentException("no class " + a[1]);
            for (var slot = 0; slot < 3; slot++) App.Settings.SetLoadoutPick(a[1], slot, "");
            foreach (var id in a.Skip(2))
            {
                var w = defs.Weapon(defs.WeaponIndexOf(id)) ?? throw new ArgumentException("no weapon " + id);
                App.Settings.SetLoadoutPick(a[1], w.Slot, id);
            }
            App.Session.JoinClass(index);
        }

        private static void ShowLoadout(string classId, IEnumerable<string> weapons)
        {
            var defs = App.Session?.Defs ?? GameDefs.CreateDefault();
            foreach (var id in weapons) App.Settings.SetLoadoutPick(classId, defs.Weapon(defs.WeaponIndexOf(id)).Slot, id);
            App.OpenMenu(new LoadoutPage(defs.ClassIndexOf(classId)), true);
        }

        private IEnumerator AllLoadouts()
        {
            foreach (var w in GameDefs.CreateDefault().Weapons)
            {
                ShowLoadout(w.ClassId, new[] { w.Id });
                yield return null;
                yield return null;
                CheckFits(w.Id);
            }
        }

        private IEnumerator ClassPage(int count)
        {
            var all = App.Session.Defs.Classes;
            var real = all.Count;
            while (all.Count < count) all.Add(all[all.Count - real]);
            App.OpenMenu(new ClassSelectPage(), true);
            yield return Wait(0.4f);
            CheckFits(count + " classes");
            Picture("classes" + count, App.Rig.Head.position, App.Rig.Head.rotation, 60f, 0);
            App.CloseMenus();
            all.RemoveRange(real, all.Count - real);
        }

        private void CheckFits(string what)
        {
            Canvas.ForceUpdateCanvases();
            foreach (var t in App.Menu.PageRoot.GetComponentsInChildren<Text>())
                if (t.preferredHeight > t.rectTransform.rect.height + 1f)
                    Fail($"{what}: text {t.preferredHeight:0} high in a box of {t.rectTransform.rect.height:0}: {t.text.Substring(0, Mathf.Min(50, t.text.Length)).Replace('\n', ' ')}");
        }

        private static int serverSteps;

        /// <summary>Runs something on the hosted server's own thread.</summary>
        private static void OnServer(Action<GameServer> what)
        {
            var server = App.Listen.Server;
            var name = "pretend_" + ++serverSteps;
            server.Commands.RegisterCommand(name, "", (ctx, a) => what(server));
            App.Listen.Command(name);
        }

        private static void Statue(GameServer g, Team team, string classId, string weaponId, Vec3 at, float yaw)
        {
            var bot = g.AddBot(team, g.Defs.ClassIndexOf(classId));
            g.Spawn(bot);
            bot.Bot = null; // no brain: stays put
            var index = g.Defs.WeaponIndexOf(weaponId);
            var def = g.Defs.Weapon(index);
            if (def != null)
            {
                bot.Weapons[def.Slot].WeaponIndex = index;
                bot.Weapons[def.Slot].Def = def;
                bot.ActiveSlot = (byte)def.Slot;
            }
            bot.Pose = PlayerPose.Standing(at, yaw);
        }

        private IEnumerator SwitchTo(int slot)
        {
            var weaponHand = App.Rig.LeftHanded ? left : right;
            for (var i = 0; i < 4 && App.Session?.Weapons != null && App.Session.Weapons.Slot != slot; i++) yield return Press(weaponHand, "secondary");
            if (App.Session?.Weapons?.Slot != slot) Fail($"couldn't switch to slot {slot}");
        }

        private static MenuPage Page(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "main": return new MainMenuPage();
                case "settings": return new SettingsPage();
                case "create": return new CreateServerPage();
                case "direct": return new DirectConnectPage();
                case "class": return new ClassSelectPage();
                case "pause": return new PausePage();
                case "admin": return new AdminPage();
                case "hud": return new HudPage();
                default: throw new ArgumentException("no page " + name);
            }
        }

        // ------------------------------------------------------------------ checks

        private void Expect(string what)
        {
            if (True(what)) Say("ok: " + what);
            else Fail("expected " + what + "; " + State());
        }

        private static bool True(string what)
        {
            var a = what.Split(new[] { ' ' }, 2);
            var arg = a.Length > 1 ? a[1] : "";
            var s = App.Session;
            switch (a[0])
            {
                case "page": return App.Menu.Visible && App.Menu.Current != null && App.Menu.Current.Title.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0;
                case "text": return Texts().Any(t => t.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0);
                case "no": return !True(arg);
                case "ingame": return App.InGame;
                case "alive": return s != null && s.Alive && s.Local.Alive && s.Weapons?.Current != null;
                case "menu": return App.Menu.Visible;
                case "clip": { var n = arg.Split(' '); return s != null && s.Local.Clip[s.Weapons.Slot] == int.Parse(n[0]) && (n.Length < 2 || s.Local.Reserve[s.Weapons.Slot] == int.Parse(n[1])); }
                case "slider": { var n = arg.Split(' '); return Mathf.Abs(Label("slider:" + n[0]).GetComponent<Slider>().normalizedValue - float.Parse(n[1], CultureInfo.InvariantCulture)) < 0.06f; }
                case "scrolled": return App.Menu.GetComponentsInChildren<ScrollRect>().Any(r => r.content.rect.height > r.viewport.rect.height + 1f && r.verticalNormalizedPosition < 0.98f);
                case "scoped": return s?.Weapons != null && s.Weapons.Scoped;
                case "shield": return s != null && s.Local.ShieldUp;
                case "weapon": return s?.Weapons?.Current != null && s.Weapons.Current.Id == arg;
                default: throw new ArgumentException("can't check \"" + what + "\"");
            }
        }

        private static IEnumerable<string> Texts() =>
            FindObjectsByType<Text>().Where(t => t.isActiveAndEnabled && t.canvas != null && t.canvas.enabled && t.text.Length > 0).Select(t => t.text);

        private static string State()
        {
            var s = App.Session;
            var page = App.Menu.Visible ? "page " + App.Menu.Current?.Title : "no menu";
            if (s == null || !App.InGame) return page;
            var w = s.Weapons;
            return $"{page}, {(s.Alive ? "alive" : "dead")} on {s.MapName} at {App.Rig.FeetPosition}, health {s.Local.Health}/{s.Local.MaxHealth}" +
                   (w?.Current == null ? "" : $", {w.Current.Id} {s.Local.Clip[w.Slot]}/{s.Local.Reserve[w.Slot]}{(w.Scoped ? " scoped" : "")}");
        }

        private static void Say(string text) => Debug.Log("PRETEND: " + text);

        private void Fail(string text)
        {
            failures++;
            Debug.LogError("PRETEND: FAIL " + text);
        }

        // ------------------------------------------------------------------ pictures

        /// <param name="hudEye">0 = every HUD element, 2 = only what the left eye gets, 3 = the right eye (see HudEye.shader).</param>
        private void Picture(string name, Vector3 pos, Quaternion rot, float fov, int hudEye)
        {
            Canvas.ForceUpdateCanvases();
            // Cameras that draw into a texture (the rifle scope) first: without a window nothing else draws them.
            foreach (var c in FindObjectsByType<Camera>()) if (c.isActiveAndEnabled && c.targetTexture != null) c.Render();

            var rt = new RenderTexture(PictureSize, PictureSize, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var go = new GameObject("Picture Camera");
            go.transform.SetPositionAndRotation(pos, rot);
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(App.Rig.Camera);
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.fieldOfView = fov;
            cam.aspect = 1f;
            cam.targetTexture = rt;
            cam.enabled = false;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            var stereo = Shader.GetGlobalFloat("_TFVR_HudStereo");
            Shader.SetGlobalFloat("_TFVR_HudStereo", hudEye);
            cam.Render();
            Shader.SetGlobalFloat("_TFVR_HudStereo", stereo);

            var before = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = before;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
            cam.targetTexture = null;
            Destroy(go);
            rt.Release();
            Destroy(rt);
            Say("picture " + name);
        }
    }
}
