using System.Collections.Generic;
using System.Linq;
using System.Text;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace TFVR.Client
{
    /// <summary>
    /// In-game HUD, made of parts (<see cref="HudPart"/>). In VR every part is its own small panel fixed to the head: it
    /// faces the eyes, is drawn over everything, and sits where the player's <see cref="HudLayout"/> says (direction,
    /// distance, size, which eyes). Bars and symbols are close up, text is far away on a dark plate. On desktop the same
    /// parts have fixed places on the screen (<see cref="Desktop"/>).
    /// While the HUD layout page is open the HUD shows sample values instead of the match, with the part being adjusted
    /// highlighted. Otherwise the VR HUD steps aside while a menu is open, so nothing covers the touch screen.
    /// Two looks (AppSettings.HelmetHud): Helmet (cyan, corner brackets) and Classic (the original warm colours).
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        /// <summary>How parts are drawn in VR. Where they sit is in <see cref="HudLayout"/>.</summary>
        public static class VrTuning
        {
            /// <summary>Design pixels per degree of view, the same at every distance: 200 px is always 10 degrees wide.</summary>
            public const float PixelsPerDegree = 20f;
            /// <summary>Letters are drawn at this many times their design size. At 1 the headset has to stretch them,
            /// which is what made the old HUD text blurry.</summary>
            public const float Sharpness = 2f;
            public const float FrameDistance = 20f;      // m: damage edges, visor corners, scoreboard
            public const float FramePixel = 0.00095f;    // m per pixel per m: the 1600 x 900 frame spans about 75 x 46 degrees
            public const float DimInDemo = 0.4f;         // how visible the other parts are while you adjust one
        }

        /// <summary>One colour code for health, shield and ammo (owner 2026-12-06): blue = fine, yellow = getting low,
        /// pulsing red = nearly gone, green = overhealed.</summary>
        public static class BarLook
        {
            public static readonly Color Good = new Color(0.3f, 0.68f, 1f);
            public static readonly Color Over = new Color(0.3f, 0.95f, 0.4f);
            public static readonly Color Hurt = new Color(1f, 0.85f, 0.2f);
            public static readonly Color Low = new Color(1f, 0.25f, 0.2f);
            public static readonly Color Broken = new Color(0.45f, 0.45f, 0.48f);
            public static readonly Color Spare = new Color(1f, 0.68f, 0.22f);      // ammo you carry outside the gun
            public static readonly Color Protect = new Color(1f, 0.8f, 0.25f);     // a Guardian Beam's charge, with a shield
            public static readonly Color Crits = new Color(0.45f, 1f, 0.3f);       // a Fury Beam's charge, with a star
            public static readonly Color Track = new Color(0f, 0f, 0f, 0.55f);
            public const float HurtBelow = 0.6f, LowBelow = 0.35f;                 // fraction of full health or shield
            public const float AmmoHurtBelow = 0.55f, AmmoLowBelow = 0.3f;         // fraction of a full clip
            public const int MaxSymbols = 12;                                      // clips up to this: one symbol per round; bigger: ten blocks
            public const float SpentAlpha = 0.16f;                                 // how visible a fired round's symbol stays

            public static Color For(float frac, bool over = false, float hurtBelow = HurtBelow, float lowBelow = LowBelow)
            {
                if (over) return Over;
                if (frac >= hurtBelow) return Good;
                return frac >= lowBelow ? Hurt : Pulse(Low);
            }

            public static Color Pulse(Color c, float speed = 10f) => Color.Lerp(c, Color.white, 0.25f + 0.25f * Mathf.Sin(Time.time * speed));
        }

        /// <summary>Multi-kill callout animation (see MultiKill), in one place.</summary>
        public static class CalloutLook
        {
            public const int DesktopSize = 84, VrSize = 56;
            public const float PunchFrom = 1.9f;     // starts this big ...
            public const float VrPunchFrom = 1.35f;  // (VR: less, so it never swells into the middle of the view)
            public const float PunchTime = 0.13f;    // ... slams down to slightly under size in this long ...
            public const float SettleTime = 0.12f;   // ... and springs back to size
            public const float WhiteTime = 0.07f;    // flashes white on impact
            public const float ShakePerTier = 2.5f;  // px of shake per kill in the streak, fading over ShakeTime
            public const float ShakeTime = 0.35f;
            public const float FadeTime = 0.5f;
            public const float FlashAlpha = 0.5f;    // visor-edge flash strength (classic look: a fraction of this)
        }

        private sealed class Look
        {
            public Color Text, Back, Shadow, Frame, VisorFrame, MineBack, Scoreboard, Hurt;
            public bool Brackets;
            public float HurtEdge, HurtStrength, FlashScale; // HurtEdge 0 = tint the whole view instead of the edges
        }

        private static readonly Look HelmetLook = new Look
        {
            Text = new Color(0.72f, 0.95f, 1f), Back = new Color(0.01f, 0.05f, 0.07f, 0.62f), Shadow = new Color(0f, 0.08f, 0.12f, 0.85f),
            Frame = new Color(0.62f, 0.93f, 1f, 0.5f), VisorFrame = new Color(0.62f, 0.93f, 1f, 0.18f), MineBack = new Color(0.88f, 0.97f, 1f, 0.92f),
            Scoreboard = new Color(0.01f, 0.05f, 0.07f, 0.9f), Hurt = new Color(0.9f, 0.08f, 0.04f),
            Brackets = true, HurtEdge = 140f, HurtStrength = 0.45f, FlashScale = 1f,
        };

        private static readonly Look ClassicLook = new Look
        {
            Text = UIFactory.TextColor, Back = new Color(0.08f, 0.07f, 0.065f, 0.7f), Shadow = new Color(0, 0, 0, 0.8f),
            MineBack = new Color(0.93f, 0.89f, 0.8f, 0.95f), Scoreboard = new Color(0.08f, 0.07f, 0.065f, 0.9f), Hurt = new Color(0.8f, 0.05f, 0.02f),
            HurtStrength = 0.28f, FlashScale = 0.4f,
        };

        // Colours inside text. Names arrive in the middle column's colours; plates are dark or (lines about you) bright.
        private static readonly (string Dark, string Tag, string Bright)[] Tags =
        {
            ("#ff7a6c", "#e0574a", "#b3261a"), // red team
            ("#7fb2ff", "#5c93db", "#1f5fb8"), // blue team
            ("#b8ad9e", "#b8ad9e", "#5a4e42"), // weapon names
        };
        private const string Red = "<color=#e0574a>", Blue = "<color=#5c93db>";
        private static readonly Color MineText = new Color(0.1f, 0.09f, 0.08f);

        private static string OnDark(string text) { foreach (var t in Tags) text = text.Replace(t.Tag, t.Dark); return text; }
        private static string OnBright(string text) { foreach (var t in Tags) text = text.Replace(t.Tag, t.Bright); return text; }

        private const float W = 1600, H = 900;

        /// <summary>Design size of each part, and the point of it that sits at the layout's position (the top edge for
        /// parts that grow downward).</summary>
        private static (Vector2 Size, Vector2 Pivot) Shape(HudPart part, bool xr)
        {
            var middle = new Vector2(0.5f, 0.5f);
            var top = new Vector2(0.5f, 1f);
            switch (part)
            {
                case HudPart.Health: case HudPart.Ammo: return (new Vector2(290, 122), middle);
                case HudPart.Special: return (new Vector2(290, 56), middle);
                case HudPart.Timer: return (new Vector2(440, 120), xr ? top : new Vector2(0.5f, 0f));
                case HudPart.KillFeed: return (new Vector2(620, 190), top);
                case HudPart.Announcements: return (new Vector2(xr ? 470 : 1300, 290), middle);
                case HudPart.Hints: return (new Vector2(xr ? 430 : 1200, 190), middle);
                default: return (new Vector2(xr ? 430 : 760, 190), middle);
            }
        }

        /// <summary>Desktop: the corner or edge a part hangs on, and its offset in pixels (1600 x 900 screen).</summary>
        private static (Vector2 Anchor, Vector2 Pos) Desktop(HudPart part)
        {
            switch (part)
            {
                case HudPart.Health: return (new Vector2(0, 0), new Vector2(185, 95));
                case HudPart.Ammo: return (new Vector2(1, 0), new Vector2(-185, 95));
                case HudPart.Special: return (new Vector2(1, 0), new Vector2(-185, 196));
                case HudPart.Timer: return (new Vector2(0.5f, 0), new Vector2(0, 20));
                case HudPart.KillFeed: return (new Vector2(0.5f, 1), new Vector2(0, -14));
                case HudPart.Announcements: return (new Vector2(0.5f, 0.5f), new Vector2(0, 175));
                case HudPart.Hints: return (new Vector2(0.5f, 0.5f), new Vector2(0, -170));
                default: return (new Vector2(0, 0), new Vector2(420, 265));
            }
        }

        private sealed class PartView
        {
            public RectTransform Root;
            public CanvasGroup Group;
            public GameObject Marker; // frame around the part you are adjusting
        }

        /// <summary>Text on a plate that hugs it, up to a width where it wraps.</summary>
        private sealed class Note
        {
            public static readonly Vector2 Padding = new Vector2(18, 7);
            public Image Plate;
            public Text Label;
            public float MaxWidth;
            public float Height => Plate.gameObject.activeSelf ? Plate.rectTransform.sizeDelta.y : 0f;

            public void Show(string text, Color color)
            {
                var on = !string.IsNullOrEmpty(text);
                if (Plate.gameObject.activeSelf != on) Plate.gameObject.SetActive(on);
                if (!on) return;
                Label.color = color;
                if (Label.text == text) return;
                Label.text = text;
                var width = Mathf.Min(MaxWidth, Mathf.Ceil(Label.preferredWidth) + 2f) + Padding.x * 2f;
                Plate.rectTransform.sizeDelta = new Vector2(width, 40f); // the width first: it decides where lines break
                Plate.rectTransform.sizeDelta = new Vector2(width, Mathf.Ceil(Label.preferredHeight) + Padding.y * 2f);
            }
        }

        private AppSettings settings;
        private Look look;
        private bool xr, wanted, demo, crosshairOn;
        private HudPart demoPart;
        private Canvas overlay; // desktop only: holds everything
        private readonly Dictionary<HudPart, PartView> parts = new Dictionary<HudPart, PartView>();
        private readonly List<Canvas> canvases = new List<Canvas>();
        private static readonly Material[] eyeMaterials = new Material[3];

        private Text health, callout, calloutSub, scoreboardText;
        private Image healthIcon, healthBar, spareBar, specialIcon, specialBar, hitMarker, crosshair, scoreboardBg;
        private RectTransform rounds, spareTrack, feedRoot;
        private readonly List<Image> roundImages = new List<Image>();
        private (string Model, int Clip) roundsFor;
        private Note timer, center, hint, respawn, chat;
        private readonly List<Image> hurtImages = new List<Image>();

        // What the match says. The demo only replaces what is drawn, so all this stays up to date behind it.
        private string centerText = "", hintText = "", respawnText = "", timerText = "";
        private Color? centerColor;
        private float centerUntil, hintUntil, hitUntil, hurtUntil;
        private float calloutStart, calloutUntil, flashStart, flashUntil;
        private string calloutTitle = "", calloutLine = "";
        private Color calloutColor, flashColor;
        private int calloutTier;
        private bool calloutRainbow;
        private readonly List<(string text, float until, bool mine)> feedLines = new List<(string, float, bool)>();
        private readonly List<(string text, float until)> chatLines = new List<(string, float)>();

        public static Hud Create(PlayerRig rig, AppSettings settings)
        {
            var go = new GameObject("HUD");
            go.layer = 5; // UI: the rifle scope camera leaves this layer out, so the HUD never shows inside the scope
            DontDestroyOnLoad(go);
            var hud = go.AddComponent<Hud>();
            hud.xr = rig.IsXR;
            hud.settings = settings;
            if (hud.xr)
            {
                go.transform.SetParent(rig.Head, false);
                Shader.SetGlobalFloat("_TFVR_HudStereo", 1f);
            }
            else
            {
                hud.overlay = go.AddComponent<Canvas>();
                hud.overlay.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(W, H);
                scaler.matchWidthOrHeight = 0.5f;
            }
            hud.Rebuild();
            return hud;
        }

        /// <summary>Switch between the Helmet and Classic look (Settings). Everything on screen carries over.</summary>
        public void SetTheme(bool helmet)
        {
            settings.HelmetHud = helmet;
            Rebuild();
        }

        // ============================================================================ building

        private void Rebuild()
        {
            // Detach first so the old widgets (destroyed at end of frame) never mix with the new ones.
            var old = new List<Transform>();
            foreach (Transform child in transform) old.Add(child);
            foreach (var t in old) { t.SetParent(null, false); Destroy(t.gameObject); }
            parts.Clear();
            canvases.Clear();
            hurtImages.Clear();
            roundImages.Clear();
            roundsFor = default;
            look = settings.HelmetHud ? HelmetLook : ClassicLook;

            BuildFrame();
            BuildHealth();
            BuildAmmo();
            BuildSpecial();
            BuildText();
            BuildScoreboard();
            foreach (var part in parts.Values) part.Marker = Marker(part.Root);
            ApplyLayout();
            RenderFeed();
            ShowChat();
            UpdateVisible();
        }

        /// <summary>An empty surface: its own panel in VR, a place on the screen on desktop.</summary>
        private RectTransform Surface(string name, Vector2 size, int order)
        {
            RectTransform rt;
            if (xr)
            {
                var go = new GameObject(name) { layer = 5 };
                go.transform.SetParent(transform, false);
                var canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.sortingOrder = order;
                go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = VrTuning.Sharpness;
                canvases.Add(canvas);
                rt = (RectTransform)go.transform;
            }
            else
            {
                rt = UIFactory.Rect(name, transform);
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            }
            rt.sizeDelta = size;
            return rt;
        }

        private RectTransform Part(HudPart part)
        {
            var (size, pivot) = Shape(part, xr);
            var rt = Surface(HudLayout.Of(part).Name, size, 10);
            rt.pivot = pivot;
            if (!xr)
            {
                var (anchor, pos) = Desktop(part);
                rt.anchorMin = rt.anchorMax = anchor;
                rt.anchoredPosition = pos;
            }
            parts[part] = new PartView { Root = rt, Group = rt.gameObject.AddComponent<CanvasGroup>() };
            return rt;
        }

        /// <summary>A part whose items stack below each other.</summary>
        private RectTransform Stack(HudPart part, TextAnchor align, float spacing = 6)
        {
            var rt = Part(part);
            var l = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            l.spacing = spacing;
            l.childAlignment = align;
            l.childControlWidth = l.childControlHeight = l.childForceExpandWidth = l.childForceExpandHeight = false;
            return rt;
        }

        private static Image Box(Transform parent, Color color, string name)
        {
            var img = UIFactory.Panel(parent, color, name);
            img.raycastTarget = false;
            return img;
        }

        private RectTransform Plate(RectTransform root)
        {
            var back = Box(root, look.Back, "Back");
            UIFactory.Stretch(back.rectTransform);
            if (look.Brackets) Brackets(back.rectTransform, 22, 3, look.Frame);
            return back.rectTransform;
        }

        private Image Symbol(Transform parent, HudIcons.Icon icon)
        {
            var img = Box(parent, look.Text, icon.ToString());
            img.sprite = HudIcons.Get(icon);
            return img;
        }

        private Text Words(Transform parent, int size, TextAnchor align, FontStyle style = FontStyle.Bold)
        {
            var t = UIFactory.Label(parent, "", size, align, look.Text, style);
            var shadow = t.gameObject.AddComponent<Shadow>();
            shadow.effectColor = look.Shadow;
            shadow.effectDistance = new Vector2(2, -2);
            return t;
        }

        private Note MakeNote(Transform parent, int size, float maxWidth, TextAnchor align = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Bold, Color? back = null)
        {
            var n = new Note { Plate = Box(parent, back ?? look.Back, "Note"), MaxWidth = maxWidth };
            n.Label = Words(n.Plate.transform, size, align, style);
            UIFactory.Stretch(n.Label.rectTransform, Note.Padding.x, Note.Padding.y, Note.Padding.x, Note.Padding.y);
            n.Plate.gameObject.SetActive(false);
            return n;
        }

        /// <summary>A dark track with a coloured fill along the bottom of a plate. Returns the fill, see <see cref="Fill"/>.</summary>
        private static Image Bar(Transform parent, float left, float right, float bottom, float height, out RectTransform track)
        {
            track = Box(parent, BarLook.Track, "Track").rectTransform;
            track.anchorMin = new Vector2(0, 0);
            track.anchorMax = new Vector2(1, 0);
            track.offsetMin = new Vector2(left, bottom);
            track.offsetMax = new Vector2(-right, bottom + height);
            var area = UIFactory.Rect("Area", track);
            UIFactory.Stretch(area, 2, 2, 2, 2);
            var fill = Box(area, BarLook.Good, "Fill");
            UIFactory.Stretch(fill.rectTransform);
            return fill;
        }

        private static void Fill(Image fill, float frac, Color color)
        {
            fill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(frac), 1);
            fill.color = color;
        }

        /// <summary>Four L-shaped corner marks around a rect.</summary>
        private static void Brackets(RectTransform rt, float length, float thickness, Color color)
        {
            foreach (var corner in new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) })
            {
                UIFactory.Anchor(Box(rt, color, "Bracket").rectTransform, corner, corner, Vector2.zero, new Vector2(length, thickness));
                UIFactory.Anchor(Box(rt, color, "Bracket").rectTransform, corner, corner, Vector2.zero, new Vector2(thickness, length));
            }
        }

        private static GameObject Marker(RectTransform part)
        {
            var frame = UIFactory.Rect("Marker", part);
            frame.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            UIFactory.Stretch(frame, -12, -12, -12, -12);
            foreach (var (min, max, size) in new[]
            {
                (new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 4)), (new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 4)),
                (new Vector2(0, 0), new Vector2(0, 1), new Vector2(4, 0)), (new Vector2(1, 0), new Vector2(1, 1), new Vector2(4, 0)),
            })
            {
                var line = Box(frame, UIFactory.AccentLight, "Line").rectTransform;
                line.anchorMin = min; line.anchorMax = max; line.anchoredPosition = Vector2.zero; line.sizeDelta = size;
            }
            frame.gameObject.SetActive(false);
            return frame.gameObject;
        }

        /// <summary>Damage glow at the edges of the view, and the faint visor corners of the helmet look.</summary>
        private void BuildFrame()
        {
            var root = Surface("Frame", new Vector2(W, H), 9);
            if (xr) PlaceFar(root);
            else UIFactory.Stretch(root);
            if (look.HurtEdge <= 0f)
            {
                var tint = Box(root, new Color(0, 0, 0, 0), "Hurt");
                UIFactory.Stretch(tint.rectTransform);
                hurtImages.Add(tint);
            }
            else
            {
                foreach (var (min, max, pivot, size) in new[]
                {
                    (new Vector2(0, 0), new Vector2(0, 1), new Vector2(0, 0.5f), new Vector2(look.HurtEdge, 0)),
                    (new Vector2(1, 0), new Vector2(1, 1), new Vector2(1, 0.5f), new Vector2(look.HurtEdge, 0)),
                    (new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, look.HurtEdge)),
                    (new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, look.HurtEdge)),
                })
                {
                    var edge = Box(root, new Color(0, 0, 0, 0), "Hurt Edge");
                    var rt = edge.rectTransform;
                    rt.anchorMin = min; rt.anchorMax = max; rt.pivot = pivot; rt.anchoredPosition = Vector2.zero; rt.sizeDelta = size;
                    hurtImages.Add(edge);
                }
            }
            if (look.Brackets)
            {
                var visor = UIFactory.Rect("Visor Frame", root);
                UIFactory.Stretch(visor, 10, 10, 10, 10);
                Brackets(visor, 70, 3, look.VisorFrame);
            }
            // VR aims with the hand, not the middle of the view, so only desktop gets a crosshair and a hit marker.
            if (xr) { Paint(root, HudEyes.Both); return; }
            var middle = new Vector2(0.5f, 0.5f);
            crosshair = Box(root, new Color(look.Text.r, look.Text.g, look.Text.b, 0.9f), "Crosshair");
            UIFactory.Anchor(crosshair.rectTransform, middle, middle, Vector2.zero, new Vector2(6, 6));
            crosshair.gameObject.SetActive(crosshairOn);
            hitMarker = Box(root, new Color(1f, 0.95f, 0.6f, 0f), "Hit");
            UIFactory.Anchor(hitMarker.rectTransform, middle, middle, Vector2.zero, new Vector2(26, 26));
            hitMarker.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        }

        private void BuildHealth()
        {
            var plate = Plate(Part(HudPart.Health));
            healthIcon = Symbol(plate, HudIcons.Icon.Cross);
            UIFactory.Anchor(healthIcon.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(16, -11), new Vector2(56, 56));
            health = Words(plate, 74, TextAnchor.MiddleLeft);
            UIFactory.Stretch(health.rectTransform, 88, 4, 0, 42);
            healthBar = Bar(plate, 16, 16, 14, 26, out _);
        }

        private const float RoundsWidth = 258, RoundsHeight = 72, RoundGap = 4;

        private void BuildAmmo()
        {
            var plate = Plate(Part(HudPart.Ammo));
            rounds = UIFactory.Rect("Rounds", plate);
            UIFactory.Anchor(rounds, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -12), new Vector2(RoundsWidth, RoundsHeight));
            spareBar = Bar(plate, 16, 16, 14, 14, out spareTrack);
        }

        private void BuildSpecial()
        {
            var plate = Plate(Part(HudPart.Special));
            specialIcon = Symbol(plate, HudIcons.Icon.Shield);
            UIFactory.Anchor(specialIcon.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(38, 38));
            specialBar = Bar(plate, 64, 16, 16, 24, out _);
        }

        private void BuildText()
        {
            timer = MakeNote(Stack(HudPart.Timer, xr ? TextAnchor.UpperCenter : TextAnchor.LowerCenter), 30, 620);
            feedRoot = Stack(HudPart.KillFeed, TextAnchor.UpperCenter, 4);

            var width = Shape(HudPart.Announcements, xr).Size.x;
            var messages = Stack(HudPart.Announcements, TextAnchor.LowerCenter);
            center = MakeNote(messages, xr ? 40 : 46, width - Note.Padding.x * 2f);
            // The multi-kill callout keeps its place even when empty, so the message above it never jumps.
            var holder = UIFactory.Rect("Callout", messages);
            holder.sizeDelta = new Vector2(width, 118);
            callout = Words(holder, xr ? CalloutLook.VrSize : CalloutLook.DesktopSize, TextAnchor.MiddleCenter);
            UIFactory.Anchor(callout.rectTransform, new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f), CalloutPos, new Vector2(width, 80));
            calloutSub = Words(holder, 28, TextAnchor.MiddleCenter);
            UIFactory.Anchor(calloutSub.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 0.5f), new Vector2(0, 18), new Vector2(width, 36));
            callout.horizontalOverflow = calloutSub.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = callout.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.65f);
            outline.effectDistance = new Vector2(3, -3);

            width = Shape(HudPart.Hints, xr).Size.x - Note.Padding.x * 2f;
            var hints = Stack(HudPart.Hints, TextAnchor.MiddleCenter);
            hint = MakeNote(hints, 30, width, TextAnchor.MiddleCenter, FontStyle.Normal);
            respawn = MakeNote(hints, 36, width);

            chat = MakeNote(Stack(HudPart.Chat, TextAnchor.LowerLeft), 26, Shape(HudPart.Chat, xr).Size.x - Note.Padding.x * 2f, TextAnchor.LowerLeft, FontStyle.Normal);
        }

        private void BuildScoreboard()
        {
            var root = Surface("Scoreboard", new Vector2(1240, 700), 11);
            if (xr) PlaceFar(root);
            scoreboardBg = Box(root, look.Scoreboard, "Back");
            UIFactory.Stretch(scoreboardBg.rectTransform);
            if (look.Brackets) Brackets(scoreboardBg.rectTransform, 46, 3, look.Frame);
            scoreboardText = UIFactory.Label(scoreboardBg.transform, "", 24, TextAnchor.UpperLeft, UIFactory.TextColor);
            UIFactory.Stretch(scoreboardText.rectTransform, 30, 24, 30, 24);
            scoreboardBg.gameObject.SetActive(false);
            if (xr) Paint(root, HudEyes.Both);
        }

        // ============================================================================ VR placement

        /// <summary>VR: puts every part where the player's layout says. Desktop parts stay where they are.</summary>
        public void ApplyLayout()
        {
            if (!xr) return;
            foreach (var kv in parts)
            {
                var at = settings.HudLayout[kv.Key];
                var direction = Quaternion.Euler(-at.Y, at.X, 0);
                var rt = kv.Value.Root;
                rt.localPosition = direction * Vector3.forward * at.Distance;
                rt.localRotation = direction; // square to your line of sight
                rt.localScale = Vector3.one * (at.Distance * at.Size * Mathf.Tan(Mathf.Deg2Rad) / VrTuning.PixelsPerDegree);
                Paint(rt, at.Eyes);
            }
        }

        private static void PlaceFar(RectTransform rt)
        {
            rt.localPosition = new Vector3(0, 0, VrTuning.FrameDistance);
            rt.localScale = Vector3.one * (VrTuning.FrameDistance * VrTuning.FramePixel);
        }

        /// <summary>VR: draw everything under <paramref name="root"/> on top of the world, for these eyes.</summary>
        private static void Paint(Transform root, HudEyes eyes)
        {
            var m = EyeMaterial(eyes);
            foreach (var g in root.GetComponentsInChildren<Graphic>(true)) g.material = m;
        }

        private void Repaint(HudPart part)
        {
            if (xr) Paint(parts[part].Root, settings.HudLayout[part].Eyes);
        }

        private static Material EyeMaterial(HudEyes eyes)
        {
            var i = (int)eyes;
            if (eyeMaterials[i] != null) return eyeMaterials[i];
            var shader = Resources.Load<Shader>("TFVR/HudEye");
            Material m;
            if (shader != null && shader.isSupported) m = new Material(shader);
            else
            {
                // Fallback: the stock UI shader drawn on top (always both eyes).
                m = new Material(Canvas.GetDefaultCanvasMaterial());
                m.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            }
            m.name = $"HUD ({eyes})";
            m.SetFloat("_EyeMask", i);
            m.renderQueue = (int)RenderQueue.Overlay;
            return eyeMaterials[i] = m;
        }

        // ============================================================================ bars and symbols

        private void Present(HudPart part, bool on)
        {
            var go = parts[part].Root.gameObject;
            if (go.activeSelf != on) go.SetActive(on);
        }

        public void SetHealth(int hp, int max, bool alive) { if (!demo) ShowHealth(hp, max, alive); }

        private void ShowHealth(int hp, int max, bool alive)
        {
            Present(HudPart.Health, alive);
            if (!alive) return;
            var frac = max > 0 ? Mathf.Clamp01(hp / (float)max) : 0f;
            var color = BarLook.For(frac, hp > max);
            health.text = hp.ToString();
            health.color = healthIcon.color = color;
            Fill(healthBar, frac, color);
        }

        public void SetWeapon(WeaponDef def, int clip, int reserve, bool reloading)
        {
            if (demo) return;
            if (def == null || !def.UsesAmmo) Present(HudPart.Ammo, false);
            else ShowAmmo(def.Model, def.ClipSize, clip, def.MaxReserve, reserve, reloading);
        }

        /// <summary>The clip as symbols, one per round (ten blocks for big clips), and a thin bar for the ammo you carry.</summary>
        private void ShowAmmo(string model, int clipSize, int clip, int maxReserve, int reserve, bool reloading)
        {
            Present(HudPart.Ammo, clipSize > 0);
            if (clipSize <= 0) return;
            if (roundsFor != (model, clipSize)) BuildRounds(model, clipSize);
            var color = BarLook.For(clip / (float)clipSize, false, BarLook.AmmoHurtBelow, BarLook.AmmoLowBelow);
            // Fired rounds stay as faint shapes: red and pulsing when the gun is empty, blinking while it reloads.
            var spent = clip <= 0 ? BarLook.Low : look.Text;
            spent.a = clip <= 0 ? 0.45f + 0.25f * Mathf.Sin(Time.time * 10f) : reloading ? 0.3f + 0.15f * Mathf.Sin(Time.time * 8f) : BarLook.SpentAlpha;
            if (clipSize <= BarLook.MaxSymbols)
                for (var i = 0; i < roundImages.Count; i++) roundImages[i].color = i < clip ? color : spent;
            else
            {
                var full = clip * (float)roundImages.Count / clipSize;
                for (var i = 0; i < roundImages.Count; i++)
                {
                    roundImages[i].rectTransform.anchorMax = new Vector2(1, Mathf.Clamp01(full - i));
                    roundImages[i].color = color;
                    roundImages[i].transform.parent.GetComponent<Image>().color = spent;
                }
            }
            if (spareTrack.gameObject.activeSelf != maxReserve > 0) spareTrack.gameObject.SetActive(maxReserve > 0);
            if (maxReserve > 0) Fill(spareBar, reserve / (float)maxReserve, BarLook.Spare);
        }

        private void BuildRounds(string model, int clipSize)
        {
            roundsFor = (model, clipSize);
            roundImages.Clear();
            for (var i = rounds.childCount - 1; i >= 0; i--) { var old = rounds.GetChild(i); old.SetParent(null, false); Destroy(old.gameObject); }
            var middle = new Vector2(0.5f, 0.5f);
            if (clipSize <= BarLook.MaxSymbols)
            {
                var icon = HudIcons.ForAmmo(model);
                var size = Mathf.Min(RoundsHeight, (RoundsWidth / clipSize - RoundGap) / HudIcons.Width(icon));
                var pitch = size * HudIcons.Width(icon) + RoundGap;
                for (var i = 0; i < clipSize; i++)
                {
                    var round = Symbol(rounds, icon);
                    UIFactory.Anchor(round.rectTransform, middle, middle, new Vector2((i - (clipSize - 1) * 0.5f) * pitch, 0), new Vector2(size, size));
                    roundImages.Add(round);
                }
            }
            else
            {
                const int blocks = 10;
                var pitch = RoundsWidth / blocks;
                for (var i = 0; i < blocks; i++)
                {
                    var block = Box(rounds, look.Text, "Block");
                    UIFactory.Anchor(block.rectTransform, middle, middle, new Vector2((i - (blocks - 1) * 0.5f) * pitch, 0), new Vector2(pitch - 6f, RoundsHeight * 0.86f));
                    var fill = Box(block.transform, look.Text, "Fill");
                    UIFactory.Stretch(fill.rectTransform);
                    roundImages.Add(fill);
                }
            }
            Repaint(HudPart.Ammo);
        }

        private void ShowSpecial(HudIcons.Icon icon, float frac, Color color)
        {
            Present(HudPart.Special, true);
            specialIcon.sprite = HudIcons.Get(icon);
            specialIcon.color = color;
            Fill(specialBar, frac, color);
        }

        /// <summary>Barrier shield energy: blue, yellow, red as it drains; grey while it recovers after emptying; pulsing
        /// while open, flashing white while the retreat resistance runs.</summary>
        public void SetShield(bool visible, float fraction, bool up, bool broken, bool resist)
        {
            if (demo) return;
            if (!visible) { Present(HudPart.Special, false); return; }
            var color = broken ? BarLook.Broken : BarLook.For(fraction);
            if (resist) color = Color.Lerp(color, Color.white, 0.5f + 0.5f * Mathf.Sin(Time.time * 14f));
            else if (up && !broken) color = BarLook.Pulse(color, 6f);
            ShowSpecial(HudIcons.Icon.Shield, fraction, color);
        }

        /// <summary>A heal beam's charge: a gold shield (protects) or a green star (crits). It pulses when it is full and
        /// flashes while it is <paramref name="working"/>. Shares its place with the barrier shield (only one of the two is
        /// ever shown).</summary>
        public void SetBeamCharge(BeamCharge kind, float charge, bool working)
        {
            if (demo) return;
            if (kind == BeamCharge.None) { Present(HudPart.Special, false); return; }
            var color = kind == BeamCharge.Protect ? BarLook.Protect : BarLook.Crits;
            if (working) color = Color.Lerp(color, Color.white, 0.5f + 0.5f * Mathf.Sin(Time.time * 10f));
            else if (charge >= 1f) color = BarLook.Pulse(color, 8f);
            else color.a = 0.75f;
            ShowSpecial(kind == BeamCharge.Protect ? HudIcons.Icon.Shield : HudIcons.Icon.Star, charge, color);
        }

        // ============================================================================ text

        public void SetGameState(GameStateBlock g, MapWorld world, Team local)
        {
            if (g == null) return;
            string Clock(float s) { if (s < 0) return ""; var t = Mathf.CeilToInt(s); return $"{t / 60}:{t % 60:00}"; }
            string time;
            switch (g.State)
            {
                case RoundState.WaitingForPlayers: time = "Waiting for players"; break;
                case RoundState.Pregame: time = "Starting in " + Clock(g.StateTimeLeft); break;
                case RoundState.Setup: time = "Setup " + Clock(g.StateTimeLeft); break;
                case RoundState.RoundEnd: time = g.Winner == Team.Unassigned ? "Stalemate" : $"{Teams.Name(g.Winner)} wins!"; break;
                case RoundState.GameOver: time = "Map complete"; break;
                default: time = g.StateTimeLeft >= 0 ? Clock(g.StateTimeLeft) : (g.MapTimeLeft >= 0 ? Clock(g.MapTimeLeft) : ""); break;
            }
            var sb = new StringBuilder();
            switch (g.Mode)
            {
                case GameModeKind.Koth:
                    sb.Append($"{Red}RED {Clock(g.RedTimer)}</color>     {Blue}BLUE {Clock(g.BlueTimer)}</color>");
                    if (g.Points.Count > 0)
                    {
                        var p = g.Points[0];
                        if (p.LockedForRed && p.LockedForBlue && g.State == RoundState.Running) sb.Append("\n<size=26>Point locked</size>");
                        else if (p.Contested) sb.Append("\n<size=26>CONTESTED</size>");
                        else if (p.Progress > 0) sb.Append($"\n<size=26>{Teams.Name(p.CappingTeam)} capturing {Mathf.RoundToInt(p.Progress * 100)}%</size>");
                    }
                    break;
                case GameModeKind.Cp:
                    for (var i = 0; i < g.Points.Count; i++)
                    {
                        var p = g.Points[i];
                        sb.Append(i > 0 ? "  " : "").Append(p.Owner == Team.Red ? Red : p.Owner == Team.Blue ? Blue : "<color=#e8e2d6>").Append('[').Append((char)('A' + i));
                        if (p.Progress > 0) sb.Append(' ').Append(Mathf.RoundToInt(p.Progress * 100)).Append('%');
                        sb.Append("]</color>");
                    }
                    break;
                case GameModeKind.Ctf:
                    sb.Append($"{Red}RED {g.RedScore}</color>   {Blue}BLUE {g.BlueScore}</color>");
                    foreach (var f in g.Flags)
                    {
                        if (f.Status == FlagStatus.Home) continue;
                        sb.Append($"\n<size=26>{Teams.Name(f.Team)} flag {(f.Status == FlagStatus.Carried ? "TAKEN" : $"dropped ({Mathf.CeilToInt(f.ReturnIn)}s)")}</size>");
                    }
                    break;
                default:
                    sb.Append($"{Red}RED {g.RedScore}</color>   {Blue}BLUE {g.BlueScore}</color>");
                    break;
            }
            timerText = OnDark(time.Length > 0 ? $"<size=44>{time}</size>\n{sb}" : sb.ToString());
        }

        public void Center(string text, float seconds = 3f, Color? color = null)
        {
            centerText = text;
            centerColor = color;
            centerUntil = Time.time + seconds;
        }

        private static Color Lighter(Color team) => Color.Lerp(team, Color.white, 0.35f); // team colours, readable on a dark plate

        public void Hint(string text, float seconds = 2f)
        {
            hintText = text;
            hintUntil = Time.time + seconds;
        }

        public void SetRespawn(string text) => respawnText = text ?? "";

        /// <param name="mine">The line is about you (you killed, assisted or died): highlighted.</param>
        public void KillFeed(string line, bool mine = false)
        {
            feedLines.Add((line, Time.time + (mine ? 9f : 6f), mine));
            if (feedLines.Count > (xr ? 4 : 5)) feedLines.RemoveAt(0); // VR: 4, so it never hangs down into the middle of the view
            RenderFeed();
        }

        private static readonly (string text, float until, bool mine)[] SampleFeed =
        {
            ($"{Red}Ada</color> <color=#b8ad9e>[Scattergun]</color> {Blue}Grace</color>", 0f, false),
            ($"<b>{Blue}You</color> <color=#b8ad9e>[Charge Rifle HS]</color> {Red}Alan</color></b>", 0f, true),
            ($"{Blue}Linus</color> <color=#b8ad9e>[Grenade Launcher]</color> {Red}Ada</color>", 0f, false),
        };

        /// <summary>Every line sits on its own plate; lines about you get a bright plate with dark text.</summary>
        private void RenderFeed()
        {
            for (var i = feedRoot.childCount - 1; i >= 0; i--)
            {
                var old = feedRoot.GetChild(i);
                if (old.name != "Note") continue;
                old.SetParent(null, false);
                Destroy(old.gameObject);
            }
            IEnumerable<(string text, float until, bool mine)> lines = feedLines;
            if (demo) lines = SampleFeed;
            foreach (var (text, _, mine) in lines)
            {
                var line = MakeNote(feedRoot, 29, 900, TextAnchor.MiddleCenter, FontStyle.Normal, mine ? look.MineBack : look.Back);
                if (mine) line.Label.GetComponent<Shadow>().enabled = false;
                line.Show(mine ? OnBright(text) : OnDark(text), mine ? MineText : look.Text);
            }
            Repaint(HudPart.KillFeed);
        }

        public void Chat(string line)
        {
            chatLines.Add((line, Time.time + 12f));
            if (chatLines.Count > (xr ? 5 : 7)) chatLines.RemoveAt(0);
            ShowChat();
        }

        private void ShowChat()
        {
            if (demo) { chat.Show(OnDark($"{Red}Ada</color>: nice shot!\n{Blue}Linus</color>: pushing the point"), look.Text); return; }
            // The newest lines that fit: a taller plate would slide down over the health.
            for (var skip = 0; skip == 0 || skip < chatLines.Count; skip++)
            {
                chat.Show(OnDark(string.Join("\n", chatLines.Skip(skip).Select(c => c.text))), look.Text);
                if (chat.Height <= Shape(HudPart.Chat, xr).Size.y) break;
            }
        }

        /// <summary>Multi-kill callout: <paramref name="title"/> punches in big in <paramref name="color"/> (or cycling
        /// colours when <paramref name="rainbow"/>), with <paramref name="sub"/> under it; shakes harder the higher the tier.</summary>
        public void Callout(string title, string sub, Color color, int tier, bool rainbow, float seconds)
        {
            calloutTitle = title;
            calloutLine = sub;
            calloutColor = color;
            calloutTier = tier;
            calloutRainbow = rainbow;
            calloutStart = Time.time;
            calloutUntil = Time.time + seconds;
        }

        /// <summary>A short coloured glow at the visor edges (helmet look) or a light full-view tint (classic).</summary>
        public void Flash(Color color, float seconds)
        {
            flashColor = color;
            flashStart = Time.time;
            flashUntil = Time.time + seconds;
        }

        private static readonly Vector2 CalloutPos = new Vector2(0, -40);

        private void AnimateCallout(float now)
        {
            if (now > calloutUntil) { callout.text = calloutSub.text = ""; return; }
            callout.text = calloutTitle;
            calloutSub.text = calloutLine;
            var t = now - calloutStart;
            float scale;
            if (t < CalloutLook.PunchTime) { var k = t / CalloutLook.PunchTime; scale = Mathf.Lerp(xr ? CalloutLook.VrPunchFrom : CalloutLook.PunchFrom, 0.9f, k * k); }
            else if (t < CalloutLook.PunchTime + CalloutLook.SettleTime) scale = Mathf.Lerp(0.9f, 1f, Mathf.Sin((t - CalloutLook.PunchTime) / CalloutLook.SettleTime * Mathf.PI * 0.5f));
            else scale = 1f + 0.03f * Mathf.Sin(t * 9f) * Mathf.Exp(-(t - 0.25f) * 2f); // gentle throb after it lands
            callout.rectTransform.localScale = Vector3.one * scale;

            var shake = t < CalloutLook.ShakeTime ? CalloutLook.ShakePerTier * calloutTier * (1f - t / CalloutLook.ShakeTime) : 0f;
            callout.rectTransform.anchoredPosition = CalloutPos + (shake > 0 ? new Vector2(Random.Range(-shake, shake), Random.Range(-shake, shake)) : Vector2.zero);

            var c = calloutRainbow ? Color.HSVToRGB(Mathf.Repeat(t * 0.9f, 1f), 0.75f, 1f) : calloutColor;
            if (t < CalloutLook.WhiteTime) c = Color.Lerp(Color.white, c, t / CalloutLook.WhiteTime);
            var alpha = Mathf.Clamp01((calloutUntil - now) / CalloutLook.FadeTime);
            callout.color = new Color(c.r, c.g, c.b, alpha);
            calloutSub.color = new Color(c.r, c.g, c.b, alpha * 0.9f);
        }

        public void HitMarker() => hitUntil = Time.time + 0.15f;
        public void Hurt() => hurtUntil = Time.time + 0.3f;

        public void ShowScoreboard(bool show, ClientSession s)
        {
            scoreboardBg.gameObject.SetActive(show);
            if (!show || s == null) return;
            var sb = new StringBuilder();
            sb.Append($"<size=34><b>{s.ServerName}</b></size>   <color=#b8ad9e>{s.MapName}  ·  {GameModes.Title(s.Mode)}</color>\n\n");
            foreach (var team in new[] { Team.Red, Team.Blue })
            {
                var players = s.Players.Values.Where(p => p.Team == team).OrderByDescending(p => p.Score).ToList();
                var score = team == Team.Red ? s.Game?.RedScore ?? 0 : s.Game?.BlueScore ?? 0;
                sb.Append($"{(team == Team.Red ? Red : Blue)}<b>{Teams.Name(team).ToUpper()}  {score}</b>   ({players.Count} players)</color>\n");
                sb.Append("<color=#b8ad9e>  Name                          Class        Score  K   D   A   Ping</color>\n");
                foreach (var p in players)
                {
                    var cls = s.Defs?.Class(p.ClassId == Protocol.NoClass ? -1 : p.ClassId)?.Name ?? "-";
                    var me = p.Id == s.LocalId ? "<color=#ffd27a>" : "";
                    var end = p.Id == s.LocalId ? "</color>" : "";
                    var name = p.Name.Length > 26 ? p.Name.Substring(0, 25) + "~" : p.Name;
                    sb.Append($"{me}  {name,-28}  {cls,-11} {p.Score,5}  {p.Kills,-3} {p.Deaths,-3} {p.Assists,-3} {(p.IsBot ? "BOT" : p.Ping.ToString()),4}{(p.Alive ? "" : "  dead")}{end}\n");
                }
                sb.Append('\n');
            }
            var spectators = s.Players.Values.Where(p => !Teams.IsPlaying(p.Team)).Select(p => p.Name).ToList();
            if (spectators.Count > 0) sb.Append($"<color=#b8ad9e>Spectators: {string.Join(", ", spectators)}</color>");
            scoreboardText.text = sb.ToString();
        }

        // ============================================================================ every frame

        private void Update()
        {
            UpdateVisible();
            if (xr) transform.localRotation = demo ? Level(transform.parent) : Quaternion.identity;
            var now = Time.time;
            if (demo) ShowDemo();
            else
            {
                timer.Show(timerText, look.Text);
                center.Show(now > centerUntil ? "" : centerText, centerColor.HasValue ? Lighter(centerColor.Value) : look.Text);
                hint.Show(now > hintUntil ? "" : hintText, look.Text);
                respawn.Show(respawnText, look.Text);
                AnimateCallout(now);
            }
            var hurt = Mathf.Clamp01((hurtUntil - now) / 0.3f) * look.HurtStrength;
            var flash = flashUntil > now ? Mathf.Clamp01((flashUntil - now) / Mathf.Max(0.01f, flashUntil - flashStart)) * CalloutLook.FlashAlpha * look.FlashScale : 0f;
            foreach (var img in hurtImages)
                img.color = flash > hurt ? new Color(flashColor.r, flashColor.g, flashColor.b, flash) : new Color(look.Hurt.r, look.Hurt.g, look.Hurt.b, hurt);
            if (hitMarker != null) hitMarker.color = new Color(1f, 0.95f, 0.6f, Mathf.Clamp01((hitUntil - now) / 0.15f));
            if (feedLines.RemoveAll(f => f.until < now) > 0) RenderFeed();
            if (chatLines.RemoveAll(c => c.until < now) > 0) ShowChat();
        }

        /// <summary>Shown in a match. VR: hidden while a menu is open, except on the HUD layout page, which gets the demo.</summary>
        private void UpdateVisible()
        {
            var menu = GameApp.I.Menu;
            var page = menu.Visible ? menu.Current as HudPage : null;
            if ((page != null) != demo)
            {
                demo = page != null;
                if (!demo) EndDemo();
                RenderFeed();
                ShowChat();
            }
            if (demo) demoPart = page.Part;
            var show = demo || (wanted && !(xr && menu.Visible));
            if (overlay != null) overlay.enabled = show;
            foreach (var c in canvases) c.enabled = show;
        }

        /// <summary>The example HUD stays where it is when you look straight ahead while you look down at the sliders.</summary>
        private static Quaternion Level(Transform head)
        {
            if (head.forward.y >= 0f) return Quaternion.identity;
            var ahead = Vector3.ProjectOnPlane(head.forward + head.up * 0.5f, Vector3.up); // also right when looking straight down
            var down = Mathf.InverseLerp(0f, -0.15f, head.forward.y); // eases in, so it doesn't jump at the horizon
            return Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(head.rotation) * Quaternion.LookRotation(ahead), down);
        }

        /// <summary>Sample values for the HUD layout page: health and ammo run through their colours.</summary>
        private void ShowDemo()
        {
            var t = Time.unscaledTime;
            var stage = (int)(t / 2f) % 4;
            ShowHealth(stage == 0 ? 125 : stage == 1 ? 70 : stage == 2 ? 30 : 185, 125, true);
            ShowAmmo("scattergun", 6, 6 - (int)(t * 1.1f) % 7, 32, 20, false);
            var charge = Mathf.PingPong(t * 0.2f, 1f);
            ShowSpecial(HudIcons.Icon.Shield, charge, BarLook.For(charge));
            timer.Show(OnDark($"<size=44>4:20</size>\n{Red}RED 2</color>   {Blue}BLUE 1</color>"), look.Text);
            center.Show("Blue captured the point!", Lighter(MaterialLibrary.Blue));
            hint.Show("Hints show up here", look.Text);
            respawn.Show("Respawning in 5", look.Text);
            callout.text = "DOUBLE KILL";
            calloutSub.text = "2 KILLS";
            callout.color = calloutSub.color = MultiKill.Tuning.Tiers[2].Color;
            callout.rectTransform.localScale = Vector3.one;
            callout.rectTransform.anchoredPosition = CalloutPos;
            foreach (var kv in parts)
            {
                var selected = kv.Key == demoPart;
                kv.Value.Group.alpha = selected ? 1f : VrTuning.DimInDemo;
                if (kv.Value.Marker.activeSelf != selected) kv.Value.Marker.SetActive(selected);
            }
        }

        private void EndDemo()
        {
            settings.Save();
            foreach (var p in parts.Values) { p.Group.alpha = 1f; p.Marker.SetActive(false); }
            // The match fills these in again on its next update.
            Present(HudPart.Health, false);
            Present(HudPart.Ammo, false);
            Present(HudPart.Special, false);
        }

        public void SetVisible(bool visible) => wanted = visible;

        public void SetCrosshair(bool on)
        {
            crosshairOn = on;
            if (crosshair != null) crosshair.gameObject.SetActive(on);
        }

        public void ClearTransient()
        {
            feedLines.Clear();
            chatLines.Clear();
            centerText = hintText = respawnText = timerText = "";
            calloutUntil = flashUntil = 0f;
            RenderFeed();
            ShowChat();
        }
    }
}
