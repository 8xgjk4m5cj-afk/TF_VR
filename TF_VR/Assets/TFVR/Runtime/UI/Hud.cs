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
    /// In-game HUD. Desktop: screen overlay. VR: a world-space "visor" panel in front of the eyes, elements kept
    /// toward the edges of view. Same layout code for both.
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
            public static readonly Color Back = new Color(0.01f, 0.05f, 0.07f, 0.38f);  // cluster backing
            public static readonly Color Warn = new Color(1f, 0.42f, 0.35f);            // low health / empty clip
            public static readonly Color Overheal = new Color(0.75f, 0.9f, 1f);
            public static readonly Color SegmentOff = new Color(0.62f, 0.93f, 1f, 0.12f);
            public const int HealthSegments = 12;
            public const float SideYaw = 12f;    // degrees the side clusters turn toward the eye (VR)
            public const float TopPitch = 8f;    // degrees the top/bottom clusters tilt toward the eye (VR)
            public const float HurtEdge = 140f;  // px width of the red damage glow at the visor edges
        }

        /// <summary>VR comfort: the HUD normally floats VrDistance ahead. When a wall or player is closer than that, it
        /// slides in front of them (never nearer than MinDistance), keeping the same apparent size, so your eyes never
        /// see it "inside" something. It comes in fast and drifts back out slowly.</summary>
        public static class DepthTuning
        {
            public const float VrDistance = 1.0f;   // m, normal HUD distance
            public const float MinDistance = 0.45f; // m, closest it will come
            public const float Margin = 0.12f;      // m, kept in front of the obstacle
            public const float ProbeRadius = 0.25f; // m, width of the "is something in front of me" check
            public const float InSpeed = 14f;       // how fast it moves closer (higher = faster)
            public const float OutSpeed = 3f;       // how fast it returns
        }

        private const float W = 1600, H = 900;
        private const float VrDistance = DepthTuning.VrDistance;
        private const float VrScale = 0.00068f; // m per HUD pixel at VrDistance
        private float depth = VrDistance;
        private Canvas canvas;
        private Text health, healthLabel, ammo, weaponName, timer, objective, center, chat, respawn, scoreboardText, hint, shield;
        private RectTransform feedRoot;
        private Image healthBar, hitMarker, crosshair, scoreboardBg;
        private Image[] healthSegments;
        private readonly List<Image> hurtImages = new List<Image>();
        private float hurtStrength;
        private Color textColor = UIFactory.TextColor;
        private float centerUntil, hintUntil, hitUntil, hurtUntil;
        private readonly List<(string text, float until, bool mine)> feedLines = new List<(string, float, bool)>();
        private readonly List<(string text, float until)> chatLines = new List<(string, float)>();
        private bool xr, helmet, crosshairOn;
        private static Material onTopMaterial;

        public bool Helmet => helmet;

        public static Hud Create(PlayerRig rig, bool helmet)
        {
            var go = new GameObject("HUD");
            DontDestroyOnLoad(go);
            var hud = go.AddComponent<Hud>();
            hud.xr = rig.IsXR;
            hud.helmet = helmet;
            if (rig.IsXR)
            {
                go.transform.SetParent(rig.Head, false);
                go.transform.localPosition = new Vector3(0, -0.02f, VrDistance);
                hud.canvas = go.AddComponent<Canvas>();
                hud.canvas.renderMode = RenderMode.WorldSpace;
                var rt = (RectTransform)go.transform;
                rt.sizeDelta = new Vector2(W, H);
                rt.localScale = Vector3.one * VrScale;
                hud.canvas.sortingOrder = 10;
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
            healthSegments = null;
            healthBar = null;

            if (helmet) BuildHelmet(); else BuildClassic();

            if (xr) DrawOnTop();
            RenderFeed();
            chat.text = string.Join("\n", chatLines.Select(c => c.text));
            crosshair.gameObject.SetActive(!xr && crosshairOn);
        }

        /// <summary>VR: draw the HUD over everything, so the shield, your hands or a wall right in front of you can't
        /// hide it (a world-space canvas normally obeys depth like any other object).</summary>
        private void DrawOnTop()
        {
            if (onTopMaterial == null)
            {
                onTopMaterial = new Material(Canvas.GetDefaultCanvasMaterial()) { name = "HUD (always on top)" };
                onTopMaterial.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                onTopMaterial.renderQueue = (int)RenderQueue.Overlay;
            }
            foreach (var g in canvas.GetComponentsInChildren<Graphic>(true)) g.material = onTopMaterial;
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
                var label = UIFactory.Label(box.transform, mine ? text.Replace(FeedLook.DimTag, FeedLook.MineDimTag) : text, 24, TextAnchor.MiddleRight, mine ? FeedLook.MineText : textColor);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                if (xr && onTopMaterial != null) { box.material = onTopMaterial; label.material = onTopMaterial; }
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
            UIFactory.Anchor(hpBg.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(xr ? 220 : 40, xr ? 150 : 40), new Vector2(300, 110));
            healthBar = UIFactory.Panel(hpBg.transform, new Color(0.45f, 0.85f, 0.45f, 0.9f), "Health Bar");
            healthBar.rectTransform.anchorMin = new Vector2(0, 0);
            healthBar.rectTransform.anchorMax = new Vector2(1, 0);
            healthBar.rectTransform.pivot = new Vector2(0, 0);
            healthBar.rectTransform.sizeDelta = new Vector2(0, 12);
            health = UIFactory.Label(hpBg.transform, "125", 72, TextAnchor.MiddleLeft, UIFactory.TextColor, FontStyle.Bold);
            UIFactory.Stretch(health.rectTransform, 20, 0, 0, 12);
            healthLabel = UIFactory.Label(hpBg.transform, "HEALTH", 22, TextAnchor.UpperRight, UIFactory.TextDim, FontStyle.Bold);
            UIFactory.Stretch(healthLabel.rectTransform, 0, 10, 14, 0);

            ammo = L("6 / 32", 56, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(xr ? -220 : -40, xr ? 175 : 65), new Vector2(420, 80));
            ammo.rectTransform.pivot = new Vector2(1, 0);
            weaponName = L("Scattergun", 26, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(xr ? -220 : -40, xr ? 150 : 40), new Vector2(420, 34), FontStyle.Normal);
            weaponName.rectTransform.pivot = new Vector2(1, 0);

            timer = L("", 40, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, xr ? -120 : -16), new Vector2(700, 50));
            timer.rectTransform.pivot = new Vector2(0.5f, 1);
            objective = L("", 28, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, xr ? -168 : -64), new Vector2(1100, 80), FontStyle.Normal);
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
            UIFactory.Stretch(visor, xr ? 150 : 14, xr ? 90 : 10, xr ? 150 : 14, xr ? 100 : 10);
            Brackets(visor, 70, 3, HelmetTuning.VisorFrame);

            // ---- vitals (bottom left)
            var hp = Cluster("Vitals", new Vector2(0, 0), new Vector2(0, 0), new Vector2(xr ? 220 : 40, xr ? 150 : 40), new Vector2(330, 124), -HelmetTuning.SideYaw, HelmetTuning.TopPitch);
            healthLabel = UIFactory.Label(hp, "VITALS", 20, TextAnchor.UpperLeft, HelmetTuning.GlowDim, FontStyle.Bold);
            UIFactory.Stretch(healthLabel.rectTransform, 18, 10, 0, 0);
            health = UIFactory.Label(hp, "125", 70, TextAnchor.MiddleLeft, HelmetTuning.Glow, FontStyle.Bold);
            UIFactory.Stretch(health.rectTransform, 18, 18, 0, 24);
            var hpUnit = UIFactory.Label(hp, "HP", 24, TextAnchor.MiddleRight, HelmetTuning.GlowDim, FontStyle.Bold);
            UIFactory.Stretch(hpUnit.rectTransform, 0, 18, 18, 24);
            var bar = UIFactory.Rect("Segments", hp);
            bar.anchorMin = new Vector2(0, 0); bar.anchorMax = new Vector2(1, 0); bar.pivot = new Vector2(0.5f, 0);
            bar.offsetMin = new Vector2(18, 14); bar.offsetMax = new Vector2(-18, 26);
            healthSegments = new Image[HelmetTuning.HealthSegments];
            for (var i = 0; i < healthSegments.Length; i++)
            {
                var seg = UIFactory.Panel(bar, HelmetTuning.Glow, "Seg");
                var a = i / (float)healthSegments.Length;
                var b = (i + 1) / (float)healthSegments.Length;
                seg.rectTransform.anchorMin = new Vector2(a, 0);
                seg.rectTransform.anchorMax = new Vector2(b, 1);
                seg.rectTransform.offsetMin = new Vector2(2, 0);
                seg.rectTransform.offsetMax = new Vector2(-2, 0);
                healthSegments[i] = seg;
            }

            // ---- weapon (bottom right)
            var wp = Cluster("Weapon", new Vector2(1, 0), new Vector2(1, 0), new Vector2(xr ? -220 : -40, xr ? 150 : 40), new Vector2(380, 124), HelmetTuning.SideYaw, HelmetTuning.TopPitch);
            weaponName = L(wp, "Scattergun", 22, TextAnchor.UpperRight, new Vector2(1, 1), new Vector2(-18, -10), new Vector2(344, 30), FontStyle.Bold);
            weaponName.rectTransform.pivot = new Vector2(1, 1);
            weaponName.color = HelmetTuning.GlowDim;
            ammo = L(wp, "6 / 32", 60, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(-18, 10), new Vector2(344, 80));
            ammo.rectTransform.pivot = new Vector2(1, 0);

            // ---- match (top centre)
            var top = Cluster("Match", new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, xr ? -112 : -12), new Vector2(560, 64), 0f, -HelmetTuning.TopPitch);
            timer = L(top, "", 40, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(540, 56));
            for (var side = -1; side <= 1; side += 2)
            {
                var tick = UIFactory.Panel(top, HelmetTuning.Frame, "Tick");
                UIFactory.Anchor(tick.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(side * 230, 0), new Vector2(40, 2));
            }
            objective = L("", 26, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, xr ? -184 : -84), new Vector2(1100, 80), FontStyle.Normal);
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
            center = L("", 46, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 170), new Vector2(1300, 140));
            hint = L("", 30, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, -170), new Vector2(1200, 60), FontStyle.Normal);
            respawn = L("", 40, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 40), new Vector2(1200, 160));

            feedRoot = UIFactory.Rect("Kill Feed", root);
            UIFactory.Anchor(feedRoot, new Vector2(1, 1), new Vector2(1, 1), new Vector2(xr ? -230 : -30, xr ? -130 : -20), new Vector2(760, 300));
            var stack = feedRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            stack.spacing = 4;
            stack.childAlignment = TextAnchor.UpperRight;
            stack.childControlWidth = false;
            stack.childControlHeight = true;
            stack.childForceExpandWidth = stack.childForceExpandHeight = false;
            chat = L("", 24, TextAnchor.LowerLeft, new Vector2(0, 0), new Vector2(xr ? 220 : 40, (xr ? 280 : 170) + (helmet ? 14 : 0)), new Vector2(760, 240), FontStyle.Normal);
            chat.rectTransform.pivot = new Vector2(0, 0);

            // Mender barrier readout, just above the weapon cluster (bottom right).
            shield = L("", 26, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(xr ? -220 : -40, (xr ? 285 : 175) + (helmet ? 6 : 0)), new Vector2(460, 36));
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
            var over = hp > max;
            var low = frac < 0.35f && alive;
            if (healthSegments != null)
            {
                var lit = alive ? Mathf.CeilToInt(frac * healthSegments.Length) : 0;
                var on = over ? HelmetTuning.Overheal : low ? HelmetTuning.Warn : HelmetTuning.Glow;
                for (var i = 0; i < healthSegments.Length; i++) healthSegments[i].color = i < lit ? on : HelmetTuning.SegmentOff;
                health.color = low ? HelmetTuning.Warn : HelmetTuning.Glow;
                return;
            }
            healthBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(hp / (float)Mathf.Max(1, max)), 0);
            healthBar.color = over ? new Color(0.45f, 0.8f, 1f) : frac < 0.35f ? new Color(0.95f, 0.3f, 0.25f) : new Color(0.45f, 0.85f, 0.45f);
            health.color = low ? new Color(1f, 0.45f, 0.4f) : UIFactory.TextColor;
        }

        /// <summary>Mender barrier status: hp percent, raised/lowered, broken (recharging), and the brief retreat resistance.</summary>
        public void SetShield(bool visible, float fraction, bool up, bool broken, bool resist)
        {
            if (shield == null) return;
            if (!visible) { shield.text = ""; return; }
            var pct = Mathf.RoundToInt(Mathf.Clamp01(fraction) * 100f);
            var warn = helmet ? HelmetTuning.Warn : new Color(1f, 0.45f, 0.4f);
            string state;
            if (broken) state = "BROKEN - recharging";
            else if (up) state = "UP";
            else state = "ready (alt-fire)";
            shield.text = $"BARRIER {pct}%  {state}" + (resist ? "  <b>RESIST</b>" : "");
            shield.color = broken ? warn : up ? (helmet ? HelmetTuning.Overheal : new Color(0.45f, 0.8f, 1f)) : textColor;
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
            if (feedLines.Count > 6) feedLines.RemoveAt(0);
            RenderFeed();
        }

        public void Chat(string line)
        {
            chatLines.Add((line, Time.time + 12f));
            if (chatLines.Count > 7) chatLines.RemoveAt(0);
            chat.text = string.Join("\n", chatLines.Select(c => c.text));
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
            var hurt = Mathf.Clamp01((hurtUntil - now) / 0.3f);
            foreach (var img in hurtImages)
            {
                var c = img.color;
                img.color = new Color(c.r, c.g, c.b, hurt * hurtStrength);
            }
            if (feedLines.RemoveAll(f => f.until < now) > 0) RenderFeed();
            if (chatLines.Count > 0 && chatLines[0].until < now) { chatLines.RemoveAt(0); chat.text = string.Join("\n", chatLines.Select(c => c.text)); }
        }

        private void LateUpdate()
        {
            if (!xr || !canvas.enabled) return;
            var head = transform.parent;
            if (head == null) return;
            var target = VrDistance;
            // Walls and other solid map geometry only: skip UI (5) and Ignore Raycast (2), which holds your own body
            // capsule and other players' hit capsules.
            const int solidWorld = ~((1 << 5) | (1 << 2));
            if (Physics.SphereCast(head.position, DepthTuning.ProbeRadius, head.forward, out var hit, VrDistance, solidWorld, QueryTriggerInteraction.Ignore))
                target = Mathf.Clamp(Vector3.Dot(hit.point - head.position, head.forward) - DepthTuning.Margin, DepthTuning.MinDistance, VrDistance);
            var speed = target < depth ? DepthTuning.InSpeed : DepthTuning.OutSpeed;
            depth = Mathf.Lerp(depth, target, 1f - Mathf.Exp(-speed * Time.deltaTime));
            var k = depth / VrDistance;
            transform.localPosition = new Vector3(0, -0.02f * k, depth);
            transform.localScale = Vector3.one * (VrScale * k);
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
            chat.text = center.text = hint.text = respawn.text = "";
        }
    }
}
