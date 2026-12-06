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
    /// In-game HUD. Desktop: screen overlay. VR: a head-locked panel far away (so it reads as "at infinity", etched
    /// into the eyes rather than an object in front of you), drawn over everything, with every element out in the
    /// periphery and each side shown to one eye only (left-side elements to the left eye, right-side to the right),
    /// so it behaves like a flat overlay. Same layout code for both; <see cref="VrTuning"/> holds the VR numbers.
    /// Two looks, picked in Settings (AppSettings.HelmetHud): <b>Helmet</b> (default since 2026-12-05) - pale-cyan
    /// instrument clusters with corner brackets, angled toward the eye like the inside of a curved visor; and
    /// <b>Classic</b> - the original warm panels. In VR both are drawn on top of everything (shield, nearby walls),
    /// like a display inside the helmet.
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        /// <summary>Helmet look, all in one place so it is easy to revise.</summary>
        public static class HelmetTuning
        {
            public static readonly Color Glow = new Color(0.62f, 0.93f, 1f);            // main symbol colour
            public static readonly Color GlowDim = new Color(0.62f, 0.93f, 1f, 0.6f);   // labels
            public static readonly Color Frame = new Color(0.62f, 0.93f, 1f, 0.45f);    // brackets / lines
            public static readonly Color VisorFrame = new Color(0.62f, 0.93f, 1f, 0.18f);// faint visor corners
            public static readonly Color Back = new Color(0.01f, 0.05f, 0.07f, 0.55f);  // cluster backing (darker = clearer text)
            public static readonly Color Warn = new Color(1f, 0.42f, 0.35f);            // low health / empty clip
            public static readonly Color Overheal = new Color(0.75f, 0.9f, 1f);
            public static readonly Color SegmentOff = new Color(0.62f, 0.93f, 1f, 0.12f);
            public const int HealthSegments = 12;
            public const float SideYaw = 12f;    // degrees the side clusters turn toward the eye (VR)
            public const float TopPitch = 8f;    // degrees the top/bottom clusters tilt toward the eye (VR)
            public const float HurtEdge = 140f;  // px width of the red damage glow at the visor edges
        }

        /// <summary>VR placement, all in one place.</summary>
        public static class VrTuning
        {
            /// <summary>m ahead of the eyes. Far enough that both eyes look straight ahead (parallel), the way they do
            /// at infinity; the HUD is drawn over everything, so nothing can come in front of it.</summary>
            public const float Distance = 20f;
            /// <summary>m per HUD pixel per m of distance: the 1600 x 900 HUD spans about 75 x 46 degrees.</summary>
            public const float ScalePerMeter = 0.00095f;
            public const float Drop = 0.02f;          // the whole display sits this far below eye level (per m)
            /// <summary>px from the left/right/top/bottom edge of the HUD (about 21 px per degree). Owner 2026-12-05:
            /// at 40 px the corners (kill feed, vitals, ammo) fell into the blurry, cut-off edges of the Quest 3
            /// lenses, so everything sits further in. The match timer keeps its old place (the owner liked it).</summary>
            public const float SideMargin = 190f;
            public const float TopMargin = 110f, BottomMargin = 120f;
            public const float TimerTopMargin = 40f;
            /// <summary>Left-side elements are shown to the left eye only and right-side ones to the right eye only.
            /// Elements within CenterBand (fraction of the width) of the middle show to both eyes.</summary>
            public const bool OneEyePerSide = true;
            public const float CenterBand = 0.16f;
            /// <summary>Width of the side columns that hold messages (centre text, hints, respawn) in VR, keeping the
            /// middle of your view clear.</summary>
            public const float MessageColumn = 520f;
        }

        private const float W = 1600, H = 900;
        private float SideMargin => xr ? VrTuning.SideMargin : 40f;
        private float BottomMargin => xr ? VrTuning.BottomMargin : 40f;
        private float TopMargin => xr ? VrTuning.TopMargin : 12f;
        private float TimerTop => xr ? VrTuning.TimerTopMargin : 12f;

        /// <summary>Health and shield bars share one colour code (owner 2026-12-05: simple and colour coded):
        /// green when healthy, yellow when hurt, red (pulsing) when low, blue when overhealed.</summary>
        public static class BarLook
        {
            public static readonly Color Good = new Color(0.3f, 0.95f, 0.4f);
            public static readonly Color Hurt = new Color(1f, 0.85f, 0.2f);
            public static readonly Color Low = new Color(1f, 0.25f, 0.2f);
            public static readonly Color Over = new Color(0.4f, 0.8f, 1f);
            public static readonly Color Broken = new Color(0.45f, 0.45f, 0.48f);
            public static readonly Color Track = new Color(0f, 0f, 0f, 0.55f);
            public const float HurtBelow = 0.6f, LowBelow = 0.35f; // fraction of max
            public const float HealthBarHeight = 18f, ShieldBarHeight = 22f, ShieldBarWidth = 380f;

            public static Color For(float frac, bool over)
            {
                if (over) return Over;
                if (frac >= HurtBelow) return Good;
                if (frac >= LowBelow) return Hurt;
                return Color.Lerp(Low, Color.white, 0.25f + 0.25f * Mathf.Sin(Time.time * 10f)); // pulses
            }
        }
        private Canvas canvas;
        private Text health, healthLabel, ammo, weaponName, timer, objective, center, chat, respawn, scoreboardText, hint, shield;
        private Text callout, calloutSub;
        private Vector2 calloutBase;
        private float calloutStart, calloutUntil, flashStart, flashUntil;
        private Color calloutColor, flashColor;
        private int calloutTier;
        private bool calloutRainbow;

        /// <summary>Multi-kill callout animation (see MultiKill), in one place.</summary>
        public static class CalloutLook
        {
            public const int DesktopSize = 84, VrSize = 60;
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
        private RectTransform feedRoot;
        private Image healthBar, hitMarker, crosshair, scoreboardBg;
        private Image shieldTrack, shieldFill; // shield energy / kritz charge bar (bottom right, above the ammo)
        private readonly List<Image> hurtImages = new List<Image>();
        private float hurtStrength;
        private Color textColor = UIFactory.TextColor;
        private float centerUntil, hintUntil, hitUntil, hurtUntil;
        private readonly List<(string text, float until, bool mine)> feedLines = new List<(string, float, bool)>();
        private readonly List<(string text, float until)> chatLines = new List<(string, float)>();
        private bool xr, helmet, crosshairOn;
        private static readonly Material[] eyeMaterials = new Material[3]; // VR: both eyes, left only, right only

        public bool Helmet => helmet;

        public static Hud Create(PlayerRig rig, bool helmet)
        {
            var go = new GameObject("HUD");
            go.layer = 5; // UI: the rifle scope camera leaves this layer out, so the HUD never shows inside the scope
            DontDestroyOnLoad(go);
            var hud = go.AddComponent<Hud>();
            hud.xr = rig.IsXR;
            hud.helmet = helmet;
            if (rig.IsXR)
            {
                go.transform.SetParent(rig.Head, false);
                go.transform.localPosition = new Vector3(0, -VrTuning.Drop * VrTuning.Distance, VrTuning.Distance);
                hud.canvas = go.AddComponent<Canvas>();
                hud.canvas.renderMode = RenderMode.WorldSpace;
                var rt = (RectTransform)go.transform;
                rt.sizeDelta = new Vector2(W, H);
                rt.localScale = Vector3.one * (VrTuning.ScalePerMeter * VrTuning.Distance);
                hud.canvas.sortingOrder = 10;
                Shader.SetGlobalFloat("_TFVR_HudStereo", VrTuning.OneEyePerSide ? 1f : 0f);
            }
            else
            {
                hud.canvas = go.AddComponent<Canvas>();
                hud.canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(W, H);
                scaler.matchWidthOrHeight = 0.5f;
            }
            hud.Rebuild();
            hud.SetVisible(false);
            return hud;
        }

        /// <summary>Switch between the Helmet and Classic look (Settings). Kill feed and chat carry over.</summary>
        public void SetTheme(bool helmetTheme)
        {
            if (helmetTheme == helmet) return;
            helmet = helmetTheme;
            Rebuild();
        }

        private void Rebuild()
        {
            // Detach first so the old widgets (destroyed at end of frame) never mix with the new ones.
            var old = new List<Transform>();
            foreach (Transform child in canvas.transform) old.Add(child);
            foreach (var t in old) { t.SetParent(null, false); Destroy(t.gameObject); }
            hurtImages.Clear();
            healthBar = null;

            if (helmet) BuildHelmet(); else BuildClassic();

            if (xr) DrawOnTop();
            RenderFeed();
            chat.text = string.Join("\n", chatLines.Select(c => c.text));
            crosshair.gameObject.SetActive(!xr && crosshairOn);
            if (xr) hitMarker.gameObject.SetActive(false); // VR aims with the hand, not the view centre: keep it clear
        }

        /// <summary>VR: draw the HUD over everything, so the shield, your hands or a wall can't hide it, and give each
        /// element the material for its side (left side: left eye only, right side: right eye only, middle: both).</summary>
        private void DrawOnTop()
        {
            foreach (var g in canvas.GetComponentsInChildren<Graphic>(true)) g.material = EyeMaterial(SideOf(g.rectTransform));
        }

        /// <summary>0 = middle (both eyes), 1 = left, 2 = right, from where the element sits on the HUD.</summary>
        private int SideOf(RectTransform rt)
        {
            var c = canvas.transform.InverseTransformPoint(rt.TransformPoint(rt.rect.center));
            var band = W * VrTuning.CenterBand * 0.5f;
            return c.x < -band ? 1 : c.x > band ? 2 : 0;
        }

        private static Material EyeMaterial(int side)
        {
            if (!VrTuning.OneEyePerSide) side = 0;
            if (eyeMaterials[side] != null) return eyeMaterials[side];
            var shader = Resources.Load<Shader>("TFVR/HudEye");
            Material m;
            if (shader != null && shader.isSupported) m = new Material(shader);
            else
            {
                // Fallback: the stock UI shader drawn on top (both eyes).
                m = new Material(Canvas.GetDefaultCanvasMaterial());
                m.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            }
            m.name = side == 0 ? "HUD (both eyes)" : side == 1 ? "HUD (left eye)" : "HUD (right eye)";
            m.SetFloat("_EyeMask", side);
            m.renderQueue = (int)RenderQueue.Overlay;
            return eyeMaterials[side] = m;
        }

        /// <summary>Kill feed colours: every line sits in its own box; lines about you (your kills, assists and deaths)
        /// get a bright box with dark text, like the classic team shooter feed.</summary>
        private static class FeedLook
        {
            public static readonly Color ClassicBox = new Color(0.08f, 0.07f, 0.065f, 0.72f);
            public static readonly Color ClassicMine = new Color(0.93f, 0.89f, 0.8f, 0.95f);
            public static readonly Color HelmetBox = new Color(0.01f, 0.05f, 0.07f, 0.55f);
            public static readonly Color HelmetMine = new Color(0.88f, 0.97f, 1f, 0.92f);
            public static readonly Color MineText = new Color(0.1f, 0.09f, 0.08f);
            public const string DimTag = "#b8ad9e";     // grey used for weapon names in the feed text
            public const string MineDimTag = "#5a4e42"; // the same, darkened to read on a bright box
        }

        private void RenderFeed()
        {
            var old = new List<Transform>();
            foreach (Transform child in feedRoot) old.Add(child);
            foreach (var t in old) { t.SetParent(null, false); Destroy(t.gameObject); }
            foreach (var (text, _, mine) in feedLines)
            {
                var box = UIFactory.Panel(feedRoot, mine ? (helmet ? FeedLook.HelmetMine : FeedLook.ClassicMine) : (helmet ? FeedLook.HelmetBox : FeedLook.ClassicBox), "Feed Line");
                box.raycastTarget = false;
                var row = box.gameObject.AddComponent<HorizontalLayoutGroup>();
                row.padding = new RectOffset(14, 14, 5, 5);
                row.childControlWidth = row.childControlHeight = true;
                row.childForceExpandWidth = row.childForceExpandHeight = false;
                box.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
                var label = UIFactory.Label(box.transform, mine ? text.Replace(FeedLook.DimTag, FeedLook.MineDimTag) : text, xr ? 26 : 24, TextAnchor.MiddleRight, mine ? FeedLook.MineText : textColor);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                if (xr) { box.material = label.material = EyeMaterial(SideOf(feedRoot)); }
            }
        }

        private Text L(string text, int size, TextAnchor align, Vector2 anchor, Vector2 pos, Vector2 sizePx, FontStyle style = FontStyle.Bold) =>
            L(canvas.transform, text, size, align, anchor, pos, sizePx, style);

        private Text L(Transform parent, string text, int size, TextAnchor align, Vector2 anchor, Vector2 pos, Vector2 sizePx, FontStyle style = FontStyle.Bold)
        {
            var t = UIFactory.Label(parent, text, size, align, textColor, style);
            UIFactory.Anchor(t.rectTransform, anchor, anchor, pos, sizePx);
            var shadow = t.gameObject.AddComponent<Shadow>();
            shadow.effectColor = helmet ? new Color(0f, 0.08f, 0.12f, 0.85f) : new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(2, -2);
            return t;
        }

        // ============================================================================ classic look (original)

        private void BuildClassic()
        {
            textColor = UIFactory.TextColor;
            var root = canvas.transform;
            var hurtFlash = UIFactory.Panel(root, new Color(0.8f, 0.05f, 0.02f, 0f), "Hurt");
            UIFactory.Stretch(hurtFlash.rectTransform);
            hurtFlash.raycastTarget = false;
            hurtImages.Add(hurtFlash);
            hurtStrength = 0.28f;

            var hpBg = UIFactory.Panel(root, new Color(0, 0, 0, 0.45f), "Health Bg");
            UIFactory.Anchor(hpBg.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(SideMargin, BottomMargin), new Vector2(300, 110));
            healthBar = UIFactory.Panel(hpBg.transform, new Color(0.45f, 0.85f, 0.45f, 0.9f), "Health Bar");
            healthBar.rectTransform.anchorMin = new Vector2(0, 0);
            healthBar.rectTransform.anchorMax = new Vector2(1, 0);
            healthBar.rectTransform.pivot = new Vector2(0, 0);
            healthBar.rectTransform.sizeDelta = new Vector2(0, BarLook.HealthBarHeight);
            health = UIFactory.Label(hpBg.transform, "125", 72, TextAnchor.MiddleLeft, UIFactory.TextColor, FontStyle.Bold);
            UIFactory.Stretch(health.rectTransform, 20, 0, 0, BarLook.HealthBarHeight);
            healthLabel = UIFactory.Label(hpBg.transform, "HEALTH", 22, TextAnchor.UpperRight, UIFactory.TextDim, FontStyle.Bold);
            UIFactory.Stretch(healthLabel.rectTransform, 0, 10, 14, 0);

            ammo = L("6 / 32", 56, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(-SideMargin, BottomMargin + 25), new Vector2(420, 80));
            ammo.rectTransform.pivot = new Vector2(1, 0);
            weaponName = L("Scattergun", 26, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(-SideMargin, BottomMargin), new Vector2(420, 34), FontStyle.Normal);
            weaponName.rectTransform.pivot = new Vector2(1, 0);

            timer = L("", 40, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -TimerTop - 4), new Vector2(700, 50));
            timer.rectTransform.pivot = new Vector2(0.5f, 1);
            objective = L("", 28, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -TimerTop - 52), new Vector2(1100, 80), FontStyle.Normal);
            objective.rectTransform.pivot = new Vector2(0.5f, 1);
            objective.supportRichText = true;

            BuildCommon(new Color(0.08f, 0.07f, 0.065f, 0.9f));
        }

        // ============================================================================ helmet look

        private void BuildHelmet()
        {
            textColor = HelmetTuning.Glow;
            var root = canvas.transform;

            // Damage: a red glow at the visor edges instead of tinting the whole view.
            hurtStrength = 0.45f;
            foreach (var (min, max, pivot, size) in new[]
            {
                (new Vector2(0, 0), new Vector2(0, 1), new Vector2(0, 0.5f), new Vector2(HelmetTuning.HurtEdge, 0)),
                (new Vector2(1, 0), new Vector2(1, 1), new Vector2(1, 0.5f), new Vector2(HelmetTuning.HurtEdge, 0)),
                (new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, HelmetTuning.HurtEdge)),
                (new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, HelmetTuning.HurtEdge)),
            })
            {
                var edge = UIFactory.Panel(root, new Color(0.9f, 0.08f, 0.04f, 0f), "Hurt Edge");
                edge.raycastTarget = false;
                var rt = edge.rectTransform;
                rt.anchorMin = min; rt.anchorMax = max; rt.pivot = pivot; rt.anchoredPosition = Vector2.zero; rt.sizeDelta = size;
                hurtImages.Add(edge);
            }

            // Faint visor corners framing the whole display.
            var visor = UIFactory.Rect("Visor Frame", root);
            UIFactory.Stretch(visor, xr ? 8 : 14, xr ? 8 : 10, xr ? 8 : 14, xr ? 8 : 10);
            Brackets(visor, 70, 3, HelmetTuning.VisorFrame);

            // ---- vitals (bottom left)
            var hp = Cluster("Vitals", new Vector2(0, 0), new Vector2(0, 0), new Vector2(SideMargin, BottomMargin), new Vector2(330, 124), -HelmetTuning.SideYaw, HelmetTuning.TopPitch);
            healthLabel = UIFactory.Label(hp, "VITALS", 20, TextAnchor.UpperLeft, HelmetTuning.GlowDim, FontStyle.Bold);
            UIFactory.Stretch(healthLabel.rectTransform, 18, 10, 0, 0);
            health = UIFactory.Label(hp, "125", 70, TextAnchor.MiddleLeft, HelmetTuning.Glow, FontStyle.Bold);
            UIFactory.Stretch(health.rectTransform, 18, 18, 0, 32);
            var hpUnit = UIFactory.Label(hp, "HP", 24, TextAnchor.MiddleRight, HelmetTuning.GlowDim, FontStyle.Bold);
            UIFactory.Stretch(hpUnit.rectTransform, 0, 18, 18, 32);
            // One solid, colour-coded bar (was 12 segments): simpler to read at a glance.
            var track = UIFactory.Panel(hp, BarLook.Track, "Health Track");
            track.raycastTarget = false;
            var trt = track.rectTransform;
            trt.anchorMin = new Vector2(0, 0); trt.anchorMax = new Vector2(1, 0); trt.pivot = new Vector2(0.5f, 0);
            trt.offsetMin = new Vector2(18, 12); trt.offsetMax = new Vector2(-18, 12 + BarLook.HealthBarHeight);
            healthBar = UIFactory.Panel(trt, BarLook.Good, "Health Bar");
            healthBar.raycastTarget = false;
            healthBar.rectTransform.anchorMin = new Vector2(0, 0);
            healthBar.rectTransform.anchorMax = new Vector2(1, 1);
            healthBar.rectTransform.offsetMin = healthBar.rectTransform.offsetMax = Vector2.zero;

            // ---- weapon (bottom right)
            var wp = Cluster("Weapon", new Vector2(1, 0), new Vector2(1, 0), new Vector2(-SideMargin, BottomMargin), new Vector2(380, 124), HelmetTuning.SideYaw, HelmetTuning.TopPitch);
            weaponName = L(wp, "Scattergun", 22, TextAnchor.UpperRight, new Vector2(1, 1), new Vector2(-18, -10), new Vector2(344, 30), FontStyle.Bold);
            weaponName.rectTransform.pivot = new Vector2(1, 1);
            weaponName.color = HelmetTuning.GlowDim;
            ammo = L(wp, "6 / 32", 60, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(-18, 10), new Vector2(344, 80));
            ammo.rectTransform.pivot = new Vector2(1, 0);

            // ---- match (top centre)
            var top = Cluster("Match", new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -TimerTop), new Vector2(560, 64), 0f, -HelmetTuning.TopPitch);
            timer = L(top, "", 40, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(540, 56));
            for (var side = -1; side <= 1; side += 2)
            {
                var tick = UIFactory.Panel(top, HelmetTuning.Frame, "Tick");
                UIFactory.Anchor(tick.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(side * 230, 0), new Vector2(40, 2));
            }
            objective = L("", 26, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -TimerTop - 72), new Vector2(1100, 80), FontStyle.Normal);
            objective.rectTransform.pivot = new Vector2(0.5f, 1);
            objective.supportRichText = true;
            if (xr) objective.rectTransform.localRotation = Quaternion.Euler(-HelmetTuning.TopPitch, 0, 0);

            BuildCommon(new Color(0.01f, 0.05f, 0.07f, 0.9f));
            Brackets(scoreboardBg.rectTransform, 46, 3, HelmetTuning.Frame);
        }

        /// <summary>A helmet instrument cluster: faint backing, corner brackets, turned toward the eye in VR.</summary>
        private RectTransform Cluster(string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, float yaw, float pitch)
        {
            var bg = UIFactory.Panel(canvas.transform, HelmetTuning.Back, name);
            bg.raycastTarget = false;
            UIFactory.Anchor(bg.rectTransform, anchor, pivot, pos, size);
            if (xr) bg.rectTransform.localRotation = Quaternion.Euler(pitch, yaw, 0);
            Brackets(bg.rectTransform, 22, 3, HelmetTuning.Frame);
            return bg.rectTransform;
        }

        /// <summary>Four L-shaped corner marks around a rect.</summary>
        private static void Brackets(RectTransform rt, float length, float thickness, Color color)
        {
            foreach (var corner in new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) })
            {
                var h = UIFactory.Panel(rt, color, "Bracket");
                h.raycastTarget = false;
                UIFactory.Anchor(h.rectTransform, corner, corner, Vector2.zero, new Vector2(length, thickness));
                var v = UIFactory.Panel(rt, color, "Bracket");
                v.raycastTarget = false;
                UIFactory.Anchor(v.rectTransform, corner, corner, Vector2.zero, new Vector2(thickness, length));
            }
        }

        // ============================================================================ shared by both looks

        private void BuildCommon(Color scoreboardColor)
        {
            var root = canvas.transform;
            if (xr)
            {
                // VR: keep the middle of your view clear. Big announcements go in the right-hand column (right eye),
                // hints and the respawn timer in the left-hand column (left eye).
                // Right-hand column, top to bottom: kill feed, announcements, multi-kill callout and its sub-line,
                // shield/kritz bar, weapon cluster (y below is from the middle of the HUD; 450 px to each edge).
                var col = VrTuning.MessageColumn;
                center = L("", 40, TextAnchor.MiddleRight, new Vector2(1, 0.5f), new Vector2(-SideMargin, 77), new Vector2(col, 130));
                center.rectTransform.pivot = new Vector2(1, 0.5f);
                callout = L("", CalloutLook.VrSize, TextAnchor.MiddleRight, new Vector2(1, 0.5f), new Vector2(-SideMargin, -41), new Vector2(col, 90));
                callout.rectTransform.pivot = new Vector2(1, 0.5f);
                calloutSub = L("", 28, TextAnchor.MiddleRight, new Vector2(1, 0.5f), new Vector2(-SideMargin, -108), new Vector2(col, 40));
                calloutSub.rectTransform.pivot = new Vector2(1, 0.5f);
                hint = L("", 28, TextAnchor.MiddleLeft, new Vector2(0, 0.5f), new Vector2(SideMargin, 110), new Vector2(col, 90), FontStyle.Normal);
                hint.rectTransform.pivot = new Vector2(0, 0.5f);
                respawn = L("", 36, TextAnchor.MiddleLeft, new Vector2(0, 0.5f), new Vector2(SideMargin, -10), new Vector2(col, 150));
                respawn.rectTransform.pivot = new Vector2(0, 0.5f);
            }
            else
            {
                center = L("", 46, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 170), new Vector2(1300, 140));
                hint = L("", 30, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, -170), new Vector2(1200, 60), FontStyle.Normal);
                respawn = L("", 40, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 40), new Vector2(1200, 160));
                callout = L("", CalloutLook.DesktopSize, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 300), new Vector2(1400, 120));
                calloutSub = L("", 30, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 375), new Vector2(800, 44));
            }
            callout.horizontalOverflow = calloutSub.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = callout.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.65f);
            outline.effectDistance = new Vector2(3, -3);
            calloutBase = callout.rectTransform.anchoredPosition;
            callout.text = calloutSub.text = "";

            feedRoot = UIFactory.Rect("Kill Feed", root);
            UIFactory.Anchor(feedRoot, new Vector2(1, 1), new Vector2(1, 1), new Vector2(xr ? -SideMargin : -30, xr ? -TopMargin : -20), new Vector2(xr ? 480 : 760, 300));
            var stack = feedRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            stack.spacing = 4;
            stack.childAlignment = TextAnchor.UpperRight;
            stack.childControlWidth = false;
            stack.childControlHeight = true;
            stack.childForceExpandWidth = stack.childForceExpandHeight = false;
            chat = L("", 24, TextAnchor.LowerLeft, new Vector2(0, 0), new Vector2(SideMargin, BottomMargin + 130 + (helmet ? 14 : 0)), new Vector2(xr ? 600 : 760, 240), FontStyle.Normal);
            chat.rectTransform.pivot = new Vector2(0, 0);

            // Shield energy (or kritz charge): a big colour-coded bar just above the weapon cluster (bottom right),
            // with its label on top.
            shieldTrack = UIFactory.Panel(root, BarLook.Track, "Shield Track");
            shieldTrack.raycastTarget = false;
            UIFactory.Anchor(shieldTrack.rectTransform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-SideMargin, BottomMargin + 134), new Vector2(BarLook.ShieldBarWidth, BarLook.ShieldBarHeight));
            if (helmet) Brackets(shieldTrack.rectTransform, 10, 2, HelmetTuning.Frame);
            shieldFill = UIFactory.Panel(shieldTrack.transform, BarLook.Good, "Shield Fill");
            shieldFill.raycastTarget = false;
            shieldFill.rectTransform.anchorMin = new Vector2(0, 0);
            shieldFill.rectTransform.anchorMax = new Vector2(1, 1);
            shieldFill.rectTransform.offsetMin = new Vector2(3, 3);
            shieldFill.rectTransform.offsetMax = new Vector2(-3, -3);
            shieldTrack.gameObject.SetActive(false);
            shield = L("", 28, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(-SideMargin, BottomMargin + 134 + BarLook.ShieldBarHeight + 4), new Vector2(460, 36));
            shield.rectTransform.pivot = new Vector2(1, 0);

            crosshair = UIFactory.Panel(root, helmet ? new Color(HelmetTuning.Glow.r, HelmetTuning.Glow.g, HelmetTuning.Glow.b, 0.9f) : new Color(1, 1, 1, 0.85f), "Crosshair");
            UIFactory.Anchor(crosshair.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6, 6));
            hitMarker = UIFactory.Panel(root, new Color(1f, 0.95f, 0.6f, 0f), "Hit");
            UIFactory.Anchor(hitMarker.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(26, 26));
            hitMarker.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);

            scoreboardBg = UIFactory.Panel(root, scoreboardColor, "Scoreboard");
            UIFactory.Anchor(scoreboardBg.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1240, 700));
            scoreboardText = UIFactory.Label(scoreboardBg.transform, "", 24, TextAnchor.UpperLeft, UIFactory.TextColor);
            scoreboardText.font = UIFactory.Font;
            UIFactory.Stretch(scoreboardText.rectTransform, 30, 24, 30, 24);
            scoreboardBg.gameObject.SetActive(false);
        }

        public void SetVisible(bool visible) => canvas.enabled = visible;

        public void SetHealth(int hp, int max, bool alive)
        {
            health.text = alive ? hp.ToString() : "--";
            var frac = max > 0 ? Mathf.Clamp01(hp / (float)max) : 0f;
            var over = hp > max && alive;
            // Overheal shows as a full blue bar; otherwise the bar's length and colour follow your health.
            healthBar.rectTransform.anchorMax = new Vector2(alive ? frac : 0f, healthBar.rectTransform.anchorMax.y);
            healthBar.gameObject.SetActive(alive && frac > 0f);
            var color = BarLook.For(frac, over);
            healthBar.color = color;
            health.color = alive ? color : textColor;
        }

        /// <summary>Shows the bar above the ammo filled to <paramref name="frac"/> in <paramref name="color"/>, or hides it.</summary>
        private void SetSpecialBar(bool visible, float frac, Color color)
        {
            if (shieldTrack == null) return;
            if (shieldTrack.gameObject.activeSelf != visible) shieldTrack.gameObject.SetActive(visible);
            if (!visible) return;
            frac = Mathf.Clamp01(frac);
            shieldFill.gameObject.SetActive(frac > 0.005f);
            shieldFill.rectTransform.anchorMax = new Vector2(frac, 1);
            shieldFill.color = color;
        }

        /// <summary>Barrier shield status: a colour-coded energy bar (green, yellow, red as it drains; grey while it
        /// cools down after emptying; brighter and pulsing while open), plus the state and the button that opens it.</summary>
        public void SetShield(bool visible, float fraction, bool up, bool broken, bool resist, string button = "Special")
        {
            if (shield == null) return;
            if (!visible) { shield.text = ""; SetSpecialBar(false, 0, default); return; }
            var frac = Mathf.Clamp01(fraction);
            var pct = Mathf.RoundToInt(frac * 100f);
            string state;
            if (broken) state = "COOLDOWN";
            else if (up) state = "OPEN";
            else state = $"ready ({button})";
            shield.text = $"SHIELD {pct}%  {state}" + (resist ? "  <b>RESIST</b>" : "");
            var color = broken ? BarLook.Broken : BarLook.For(frac, false);
            if (up && !broken) color = Color.Lerp(color, Color.white, 0.2f + 0.2f * Mathf.Sin(Time.time * 6f));
            SetSpecialBar(true, broken ? 1f : frac, broken ? new Color(color.r, color.g, color.b, 0.35f) : color);
            shield.color = color;
        }

        /// <summary>Kritz: the Mender's charge (when <paramref name="isHealer"/>), or "CRITS" on anyone crit boosted.
        /// Shares the bar and line above the ammo with the shield (only one of the two is ever shown).</summary>
        public void SetKritz(bool visible, bool isHealer, float charge, bool active)
        {
            if (shield == null) return;
            if (!visible) { shield.text = ""; SetSpecialBar(false, 0, default); return; }
            var crit = new Color(0.45f, 1f, 0.3f);
            if (active)
            {
                shield.text = "<b>CRITS ACTIVE</b>";
                shield.color = Color.Lerp(crit, Color.white, 0.5f + 0.5f * Mathf.Sin(Time.time * 10f));
                SetSpecialBar(true, 1f, shield.color);
                return;
            }
            var pct = Mathf.FloorToInt(Mathf.Clamp01(charge) * 100f);
            shield.text = pct >= 100 ? "KRITZ READY (Special)" : $"KRITZ {pct}%";
            shield.color = pct >= 100 ? crit : textColor;
            SetSpecialBar(isHealer, charge, pct >= 100 ? Color.Lerp(crit, Color.white, 0.3f + 0.3f * Mathf.Sin(Time.time * 8f)) : new Color(crit.r, crit.g, crit.b, 0.75f));
        }

        public void SetWeapon(WeaponDef def, int clip, int reserve, bool reloading)
        {
            if (def == null) { ammo.text = ""; weaponName.text = ""; return; }
            weaponName.text = helmet ? def.Name.ToUpperInvariant() + (reloading ? "  // RELOADING" : "") : def.Name + (reloading ? "  (reloading)" : "");
            if (!def.UsesAmmo) ammo.text = def.Kind == WeaponKind.Beam ? "BEAM" : "";
            else if (def.MaxReserve == 0) ammo.text = clip.ToString();
            else ammo.text = $"{clip} <size=34>/ {reserve}</size>";
            var warn = helmet ? HelmetTuning.Warn : new Color(1f, 0.45f, 0.4f);
            ammo.color = def.UsesAmmo && clip == 0 ? warn : textColor;
        }

        public void SetGameState(GameStateBlock g, MapWorld world, Team local)
        {
            if (g == null) return;
            string Clock(float s) { if (s < 0) return ""; var t = Mathf.CeilToInt(s); return $"{t / 60}:{t % 60:00}"; }
            var sb = new StringBuilder();
            switch (g.State)
            {
                case RoundState.WaitingForPlayers: timer.text = "Waiting for players"; break;
                case RoundState.Pregame: timer.text = "Starting in " + Clock(g.StateTimeLeft); break;
                case RoundState.Setup: timer.text = "Setup " + Clock(g.StateTimeLeft); break;
                case RoundState.RoundEnd: timer.text = g.Winner == Team.Unassigned ? "Stalemate" : $"{Teams.Name(g.Winner)} wins!"; break;
                case RoundState.GameOver: timer.text = "Map complete"; break;
                default: timer.text = g.StateTimeLeft >= 0 ? Clock(g.StateTimeLeft) : (g.MapTimeLeft >= 0 ? Clock(g.MapTimeLeft) : ""); break;
            }
            var red = "<color=#e0574a>";
            var blue = "<color=#5c93db>";
            switch (g.Mode)
            {
                case GameModeKind.Koth:
                    sb.Append($"{red}RED {Clock(g.RedTimer)}</color>     {blue}BLUE {Clock(g.BlueTimer)}</color>");
                    if (g.Points.Count > 0)
                    {
                        var p = g.Points[0];
                        if (p.LockedForRed && p.LockedForBlue && g.State == RoundState.Running) sb.Append("\n<size=22>Point locked</size>");
                        else if (p.Contested) sb.Append("\n<size=22>CONTESTED</size>");
                        else if (p.Progress > 0) sb.Append($"\n<size=22>{Teams.Name(p.CappingTeam)} capturing {Mathf.RoundToInt(p.Progress * 100)}%</size>");
                    }
                    break;
                case GameModeKind.Cp:
                    for (var i = 0; i < g.Points.Count; i++)
                    {
                        var p = g.Points[i];
                        var c = p.Owner == Team.Red ? red : p.Owner == Team.Blue ? blue : "<color=#e8e2d6>";
                        sb.Append(c).Append('[').Append((char)('A' + i));
                        if (p.Progress > 0) sb.Append(' ').Append(Mathf.RoundToInt(p.Progress * 100)).Append('%');
                        sb.Append("]</color>  ");
                    }
                    break;
                case GameModeKind.Ctf:
                    sb.Append($"{red}RED {g.RedScore}</color>   {blue}BLUE {g.BlueScore}</color>");
                    foreach (var f in g.Flags)
                    {
                        if (f.Status == FlagStatus.Home) continue;
                        sb.Append($"\n<size=22>{Teams.Name(f.Team)} flag {(f.Status == FlagStatus.Carried ? "TAKEN" : $"dropped ({Mathf.CeilToInt(f.ReturnIn)}s)")}</size>");
                    }
                    break;
                default:
                    sb.Append($"{red}RED {g.RedScore}</color>   {blue}BLUE {g.BlueScore}</color>");
                    break;
            }
            objective.text = sb.ToString();
        }

        public void Center(string text, float seconds = 3f, Color? color = null)
        {
            center.text = text;
            center.color = color ?? textColor;
            centerUntil = Time.time + seconds;
        }

        public void Hint(string text, float seconds = 2f)
        {
            hint.text = text;
            hintUntil = Time.time + seconds;
        }

        public void SetRespawn(string text) => respawn.text = text ?? "";

        /// <param name="mine">The line is about you (you killed, assisted or died): highlighted.</param>
        public void KillFeed(string line, bool mine = false)
        {
            feedLines.Add((line, Time.time + (mine ? 9f : 6f), mine));
            if (feedLines.Count > (xr ? 5 : 6)) feedLines.RemoveAt(0); // VR: 5, so it never runs into the announcements

            RenderFeed();
        }

        public void Chat(string line)
        {
            chatLines.Add((line, Time.time + 12f));
            if (chatLines.Count > 7) chatLines.RemoveAt(0);
            chat.text = string.Join("\n", chatLines.Select(c => c.text));
        }

        /// <summary>Multi-kill callout: <paramref name="title"/> punches in big in <paramref name="color"/> (or cycling
        /// colours when <paramref name="rainbow"/>), with <paramref name="sub"/> above it; shakes harder the higher the tier.</summary>
        public void Callout(string title, string sub, Color color, int tier, bool rainbow, float seconds)
        {
            callout.text = title;
            calloutSub.text = sub;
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

        private void AnimateCallout(float now)
        {
            if (callout.text.Length == 0) return;
            if (now > calloutUntil) { callout.text = calloutSub.text = ""; callout.rectTransform.localScale = Vector3.one; return; }
            var t = now - calloutStart;
            float scale;
            if (t < CalloutLook.PunchTime) { var k = t / CalloutLook.PunchTime; scale = Mathf.Lerp(xr ? CalloutLook.VrPunchFrom : CalloutLook.PunchFrom, 0.9f, k * k); }
            else if (t < CalloutLook.PunchTime + CalloutLook.SettleTime) scale = Mathf.Lerp(0.9f, 1f, Mathf.Sin((t - CalloutLook.PunchTime) / CalloutLook.SettleTime * Mathf.PI * 0.5f));
            else scale = 1f + 0.03f * Mathf.Sin(t * 9f) * Mathf.Exp(-(t - 0.25f) * 2f); // gentle throb after it lands
            callout.rectTransform.localScale = Vector3.one * scale;

            var shake = t < CalloutLook.ShakeTime ? CalloutLook.ShakePerTier * calloutTier * (1f - t / CalloutLook.ShakeTime) : 0f;
            callout.rectTransform.anchoredPosition = calloutBase + (shake > 0 ? new Vector2(Random.Range(-shake, shake), Random.Range(-shake, shake)) : Vector2.zero);

            var c = calloutRainbow ? Color.HSVToRGB(Mathf.Repeat(t * 0.9f, 1f), 0.75f, 1f) : calloutColor;
            if (t < CalloutLook.WhiteTime) c = Color.Lerp(Color.white, c, t / CalloutLook.WhiteTime);
            var alpha = Mathf.Clamp01((calloutUntil - now) / CalloutLook.FadeTime);
            callout.color = new Color(c.r, c.g, c.b, alpha);
            calloutSub.color = new Color(c.r, c.g, c.b, alpha * 0.85f);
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
                var color = team == Team.Red ? "#e0574a" : "#5c93db";
                var players = s.Players.Values.Where(p => p.Team == team).OrderByDescending(p => p.Score).ToList();
                var score = team == Team.Red ? s.Game?.RedScore ?? 0 : s.Game?.BlueScore ?? 0;
                sb.Append($"<color={color}><b>{Teams.Name(team).ToUpper()}  {score}</b>   ({players.Count} players)</color>\n");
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

        private void Update()
        {
            var now = Time.time;
            if (center.text.Length > 0 && now > centerUntil) center.text = "";
            if (hint.text.Length > 0 && now > hintUntil) hint.text = "";
            var hit = Mathf.Clamp01((hitUntil - now) / 0.15f);
            hitMarker.color = new Color(1f, 0.95f, 0.6f, hit);
            var hurt = Mathf.Clamp01((hurtUntil - now) / 0.3f) * hurtStrength;
            var flash = flashUntil > now ? Mathf.Clamp01((flashUntil - now) / Mathf.Max(0.01f, flashUntil - flashStart)) * CalloutLook.FlashAlpha * (helmet ? 1f : 0.4f) : 0f;
            var hurtColor = helmet ? new Color(0.9f, 0.08f, 0.04f) : new Color(0.8f, 0.05f, 0.02f);
            foreach (var img in hurtImages)
                img.color = flash > hurt ? new Color(flashColor.r, flashColor.g, flashColor.b, flash) : new Color(hurtColor.r, hurtColor.g, hurtColor.b, hurt);
            AnimateCallout(now);
            if (feedLines.RemoveAll(f => f.until < now) > 0) RenderFeed();
            if (chatLines.Count > 0 && chatLines[0].until < now) { chatLines.RemoveAt(0); chat.text = string.Join("\n", chatLines.Select(c => c.text)); }
        }

        public void SetCrosshair(bool on)
        {
            crosshairOn = on;
            if (!xr) crosshair.gameObject.SetActive(on);
        }

        public void ClearTransient()
        {
            feedLines.Clear();
            chatLines.Clear();
            RenderFeed();
            chat.text = center.text = hint.text = respawn.text = callout.text = calloutSub.text = "";
            flashUntil = 0f;
        }
    }
}
