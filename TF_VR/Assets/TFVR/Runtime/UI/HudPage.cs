using System;
using TFVR.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace TFVR.Client
{
    /// <summary>
    /// Settings > HUD layout: pick a part of the VR HUD, then move it, push it nearer or farther, resize it and choose
    /// which eyes see it. While this page is open the HUD itself shows sample values (see Hud.ShowDemo).
    /// The controls sit in the middle of the screen, because the HUD keeps the middle of your view clear.
    /// </summary>
    public sealed class HudPage : MenuPage
    {
        public override string Title => "HUD Layout";
        public override string Subtitle => App.IsXR ? "look straight ahead: an example HUD shows above this page" : "these settings only change the HUD in VR";

        /// <summary>The part being adjusted.</summary>
        public HudPart Part { get; private set; } = HudPart.Health;

        private static HudLayout Layout => App.Settings.HudLayout;

        public override void Build(RectTransform root)
        {
            var col = UIFactory.VStack(root, 8, new RectOffset(0, 0, 0, 0));
            UIFactory.Anchor(col, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720, 780));

            var pick = UIFactory.Grid(col, new Vector2(174, 60), new Vector2(8, 8), 4);
            UIFactory.Size(pick, null, 128);
            foreach (var info in HudLayout.Parts)
            {
                var part = info.Part;
                UIFactory.Button(pick, info.Name, () => { Part = part; App.Menu.Rebuild(); }, part == Part ? ButtonStyle.Primary : ButtonStyle.Secondary, 27, 60);
            }

            var at = Layout[Part];
            UIFactory.Slider(col, "Sideways", -HudLayout.MaxX, HudLayout.MaxX, at.X, true, v => Degrees(v, "left", "right"), v => Change((ref HudPlacement p) => p.X = v));
            UIFactory.Slider(col, "Height", -HudLayout.MaxY, HudLayout.MaxY, at.Y, true, v => Degrees(v, "down", "up"), v => Change((ref HudPlacement p) => p.Y = v));
            UIFactory.Slider(col, "Distance", 0f, 1f, Mathf.InverseLerp(Mathf.Log(HudLayout.MinDistance), Mathf.Log(HudLayout.MaxDistance), Mathf.Log(at.Distance)), false,
                v => Metres(v) < 10f ? $"{Metres(v):0.00} m" : $"{Metres(v):0} m", v => Change((ref HudPlacement p) => p.Distance = Metres(v)));
            UIFactory.Slider(col, "Size", HudLayout.MinSize, HudLayout.MaxSize, at.Size, false, v => $"{Percent(v) * 100f:0}%", v => Change((ref HudPlacement p) => p.Size = Percent(v)));

            var eyes = UIFactory.HStack(col, 8, new RectOffset(0, 0, 0, 0));
            UIFactory.Size(eyes, null, 66);
            foreach (HudEyes e in Enum.GetValues(typeof(HudEyes)))
            {
                var eye = e;
                var label = e == HudEyes.Both ? "Both eyes" : e == HudEyes.Left ? "Left eye" : "Right eye";
                UIFactory.Size(UIFactory.Button(eyes, label, () => { Change((ref HudPlacement p) => p.Eyes = eye); App.Menu.Rebuild(); },
                    at.Eyes == e ? ButtonStyle.Primary : ButtonStyle.Secondary, 28, 66), 234, 66);
            }

            var buttons = UIFactory.HStack(col, 8, new RectOffset(0, 0, 8, 0));
            UIFactory.Size(buttons, null, 84);
            UIFactory.Size(UIFactory.Button(buttons, "Reset " + HudLayout.Of(Part).Name.ToLowerInvariant(), () => { Layout.Reset(Part); Redraw(); }, ButtonStyle.Ghost, 27, 76), 254, 76);
            UIFactory.Size(UIFactory.Button(buttons, "Reset all", () => { Layout.ResetAll(); Redraw(); }, ButtonStyle.Ghost, 27, 76), 180, 76);
            UIFactory.Size(UIFactory.Button(buttons, "Save & Back", () => App.Menu.Back(), ButtonStyle.Primary, 32, 76), 270, 76);
        }

        private delegate void Edit(ref HudPlacement p);

        private void Change(Edit edit)
        {
            var p = Layout[Part];
            edit(ref p);
            Layout[Part] = p;
            App.Hud.ApplyLayout();
        }

        private static void Redraw()
        {
            App.Hud.ApplyLayout();
            App.Menu.Rebuild();
        }

        private static float Percent(float v) => Mathf.Round(v * 20f) / 20f;

        /// <summary>The distance slider runs from 0.3 to 20 m with most of its travel up close, where it matters.</summary>
        private static float Metres(float slider)
        {
            var m = Mathf.Exp(Mathf.Lerp(Mathf.Log(HudLayout.MinDistance), Mathf.Log(HudLayout.MaxDistance), slider));
            return m < 2f ? Mathf.Round(m * 20f) / 20f : m < 10f ? Mathf.Round(m * 2f) / 2f : Mathf.Round(m);
        }

        private static string Degrees(float v, string negative, string positive) => Mathf.Abs(v) < 0.5f ? "middle" : $"{Mathf.Abs(v):0}° {(v < 0 ? negative : positive)}";

        public override void OnClosed() => App.Settings.Save();
    }
}
