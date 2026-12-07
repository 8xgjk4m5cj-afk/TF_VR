using System.Collections.Generic;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>The HUD's symbols, drawn in code (no image files). They are white; the HUD colours them.</summary>
    public static class HudIcons
    {
        public enum Icon { Cross, Shield, Bolt, Star, Bullet, Cartridge, Shell, Rocket, Bomb, Needle }

        private const int Size = 96;   // px
        private const int Samples = 3; // per pixel and direction, for smooth edges
        private static readonly Dictionary<Icon, Sprite> made = new Dictionary<Icon, Sprite>();

        /// <summary>The symbol for one round of a weapon's ammo, by weapon model.</summary>
        public static Icon ForAmmo(string model)
        {
            switch (model)
            {
                case "scattergun": case "shotgun": return Icon.Shell;
                case "rocket": return Icon.Rocket;
                case "grenade": case "sticky": return Icon.Bomb;
                case "syringe": return Icon.Needle;
                case "rifle": return Icon.Cartridge;
                default: return Icon.Bullet;
            }
        }

        /// <summary>How much of the square the symbol fills sideways, so rows of them can be packed tightly.</summary>
        public static float Width(Icon icon)
        {
            switch (icon)
            {
                case Icon.Bullet: return 0.4f;
                case Icon.Cartridge: return 0.34f;
                case Icon.Shell: return 0.46f;
                case Icon.Rocket: return 0.6f;
                case Icon.Bomb: return 0.72f;
                case Icon.Needle: return 0.3f;
                default: return 0.84f;
            }
        }

        public static Sprite Get(Icon icon)
        {
            if (made.TryGetValue(icon, out var sprite) && sprite != null) return sprite;
            var shapes = Shapes(icon);
            var pixels = new Color32[Size * Size];
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                {
                    var inside = 0;
                    for (var s = 0; s < Samples * Samples; s++)
                    {
                        var p = new Vector2((x + (s % Samples + 0.5f) / Samples) / Size, (y + (s / Samples + 0.5f) / Samples) / Size);
                        foreach (var shape in shapes) if (Contains(shape, p)) { inside++; break; }
                    }
                    pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(255 * inside / (Samples * Samples)));
                }
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "HUD " + icon, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return made[icon] = Sprite.Create(tex, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        // ------------------------------------------------------------------ shapes: outlines on a 0..1 square, y up

        private static Vector2[][] Shapes(Icon icon)
        {
            switch (icon)
            {
                case Icon.Cross: return new[] { Box(0.35f, 0.08f, 0.65f, 0.92f), Box(0.08f, 0.35f, 0.92f, 0.65f) };
                case Icon.Shield: return new[] { Outline(0.5f, 0.97f, 0.88f, 0.84f, 0.88f, 0.5f, 0.78f, 0.27f, 0.5f, 0.03f, 0.22f, 0.27f, 0.12f, 0.5f, 0.12f, 0.84f) };
                case Icon.Bolt: return new[] { Outline(0.6f, 0.98f, 0.2f, 0.44f, 0.45f, 0.44f, 0.38f, 0.02f, 0.8f, 0.58f, 0.54f, 0.58f) };
                case Icon.Star: return new[] { Star(8, 0.49f, 0.24f) };
                case Icon.Bullet: return new[] { Box(0.3f, 0.05f, 0.7f, 0.14f), Box(0.34f, 0.18f, 0.66f, 0.56f), Tip(0.34f, 0.66f, 0.61f, 0.96f) };
                case Icon.Cartridge: return new[] { Box(0.33f, 0.02f, 0.67f, 0.08f), Outline(0.35f, 0.11f, 0.65f, 0.11f, 0.65f, 0.54f, 0.59f, 0.62f, 0.59f, 0.67f, 0.41f, 0.67f, 0.41f, 0.62f, 0.35f, 0.54f), Tip(0.41f, 0.59f, 0.71f, 0.99f) };
                case Icon.Shell: return new[] { Box(0.27f, 0.04f, 0.73f, 0.11f), Box(0.31f, 0.11f, 0.69f, 0.28f), Box(0.31f, 0.33f, 0.69f, 0.95f) };
                case Icon.Rocket: return new[] { Box(0.38f, 0.14f, 0.62f, 0.64f), Tip(0.34f, 0.66f, 0.68f, 0.99f), Outline(0.38f, 0.4f, 0.2f, 0.2f, 0.2f, 0.02f, 0.38f, 0.14f), Outline(0.62f, 0.4f, 0.8f, 0.2f, 0.8f, 0.02f, 0.62f, 0.14f) };
                case Icon.Bomb: return new[] { Circle(0.5f, 0.4f, 0.36f), Box(0.39f, 0.78f, 0.61f, 0.94f) };
                case Icon.Needle: return new[] { Box(0.35f, 0.02f, 0.65f, 0.09f), Box(0.46f, 0.09f, 0.54f, 0.2f), Box(0.38f, 0.2f, 0.62f, 0.64f), Outline(0.46f, 0.66f, 0.54f, 0.66f, 0.51f, 0.99f, 0.49f, 0.99f) };
                default: return new[] { Box(0.1f, 0.1f, 0.9f, 0.9f) };
            }
        }

        private static Vector2[] Outline(params float[] xy)
        {
            var p = new Vector2[xy.Length / 2];
            for (var i = 0; i < p.Length; i++) p[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
            return p;
        }

        private static Vector2[] Box(float x0, float y0, float x1, float y1) => Outline(x0, y0, x1, y0, x1, y1, x0, y1);

        private static Vector2[] Circle(float x, float y, float r)
        {
            var p = new Vector2[28];
            for (var i = 0; i < p.Length; i++) { var a = i * Mathf.PI * 2f / p.Length; p[i] = new Vector2(x + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r); }
            return p;
        }

        private static Vector2[] Star(int points, float outer, float inner)
        {
            var p = new Vector2[points * 2];
            for (var i = 0; i < p.Length; i++) { var a = i * Mathf.PI / points + Mathf.PI * 0.5f; var r = i % 2 == 0 ? outer : inner; p[i] = new Vector2(0.5f + Mathf.Cos(a) * r, 0.5f + Mathf.Sin(a) * r); }
            return p;
        }

        /// <summary>A rounded nose: flat at the bottom (y0), curving to a point at the top (y1).</summary>
        private static Vector2[] Tip(float x0, float x1, float y0, float y1)
        {
            const int n = 8;
            var p = new Vector2[n * 2 + 1];
            var mid = (x0 + x1) * 0.5f;
            var half = (x1 - x0) * 0.5f;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)n;
                var w = half * Mathf.Sqrt(1f - t * t);
                p[i] = new Vector2(mid + w, Mathf.Lerp(y0, y1, t));
                p[n * 2 - i] = new Vector2(mid - w, Mathf.Lerp(y0, y1, t));
            }
            p[n] = new Vector2(mid, y1);
            return p;
        }

        private static bool Contains(Vector2[] poly, Vector2 p)
        {
            var inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if (poly[i].y > p.y != poly[j].y > p.y && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) inside = !inside;
            return inside;
        }
    }
}
