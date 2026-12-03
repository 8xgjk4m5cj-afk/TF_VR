using System;
using System.Collections.Generic;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;
using UnityEngine;
using UnityEngine.Rendering;

namespace TFVR.Client
{
    /// <summary>
    /// Built-in map materials: a painterly palette with procedurally generated tiling textures (no art assets needed).
    /// Maps reference these by id ("concrete", "red_trim", ...) or define their own in the map's "materials" list.
    /// Shaders come from template materials in Resources/TFVR so builds always include them.
    /// </summary>
    public sealed class MaterialLibrary
    {
        public sealed class Def
        {
            public string Color;
            public string Pattern;
            public float Scale;
            public float Smoothness;
            public float Metallic;
            public float Emission;
            public float Alpha = 1f;
            public Def(string color, string pattern, float scale = 0.5f, float smooth = 0.15f, float metal = 0f, float emission = 0f, float alpha = 1f)
            { Color = color; Pattern = pattern; Scale = scale; Smoothness = smooth; Metallic = metal; Emission = emission; Alpha = alpha; }
        }

        public static readonly Dictionary<string, Def> Palette = new Dictionary<string, Def>(StringComparer.OrdinalIgnoreCase)
        {
            ["concrete"] = new Def("#9b978f", "concrete"),
            ["concrete_dark"] = new Def("#6a6763", "concrete"),
            ["plaster"] = new Def("#d9ccb4", "plaster"),
            ["brick"] = new Def("#9b5440", "brick"),
            ["wood"] = new Def("#8d6239", "planks"),
            ["wood_dark"] = new Def("#5b3c24", "planks"),
            ["metal"] = new Def("#8f979c", "metal", 0.5f, 0.55f, 0.55f),
            ["metal_dark"] = new Def("#4b5156", "metal", 0.5f, 0.5f, 0.55f),
            ["rust"] = new Def("#8a4a2b", "rust"),
            ["grass"] = new Def("#6f8f3d", "grass", 0.25f),
            ["dirt"] = new Def("#8c6c49", "dirt", 0.3f),
            ["sand"] = new Def("#cdb487", "sand", 0.3f),
            ["rock"] = new Def("#7d756b", "rock", 0.25f),
            ["roof"] = new Def("#6e3a2d", "roof"),
            ["hazard"] = new Def("#e0b52a", "hazard", 0.5f, 0.3f),
            ["water"] = new Def("#2f6d8a", "water", 0.15f, 0.9f, 0f, 0f, 0.72f),
            ["glow"] = new Def("#ffe6a8", "plain", 0.5f, 0.2f, 0f, 2.2f),
            ["black"] = new Def("#232323", "plain"),
            ["white"] = new Def("#e9e4da", "plain"),
            ["red"] = new Def("#b33a2e", "plain", 0.5f, 0.25f),
            ["red_dark"] = new Def("#6e2520", "planks"),
            ["red_trim"] = new Def("#c94c3c", "stripes", 0.5f, 0.3f),
            ["red_wall"] = new Def("#a8594a", "brick"),
            ["blue"] = new Def("#3e6da6", "plain", 0.5f, 0.25f),
            ["blue_dark"] = new Def("#283f66", "planks"),
            ["blue_trim"] = new Def("#4f86c6", "stripes", 0.5f, 0.3f),
            ["blue_wall"] = new Def("#5d7290", "siding"),
            ["forcefield_red"] = new Def("#ff5a46", "grid", 1f, 0.1f, 0f, 1.2f, 0.28f),
            ["forcefield_blue"] = new Def("#4c96ff", "grid", 1f, 0.1f, 0f, 1.2f, 0.28f),
            ["container_rust"] = new Def("#9a4b2c", "container", 0.6f, 0.3f, 0.3f),
            ["container_blue"] = new Def("#2f5f8f", "container", 0.6f, 0.3f, 0.3f),
            ["container_green"] = new Def("#4d6b3a", "container", 0.6f, 0.3f, 0.3f),
            ["grid"] = new Def("#3a4250", "grid", 1f, 0.2f),
        };

        public static readonly Color Red = Hex("#c8463a");
        public static readonly Color Blue = Hex("#4a7fc0");
        public static readonly Color Neutral = Hex("#e8e2d6");

        public static Color TeamColor(Team t) => t == Team.Red ? Red : t == Team.Blue ? Blue : Neutral;

        private readonly Material lit, litTransparent, unlit, unlitTransparent, particleAdditive, particleAlpha, skybox;
        private readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        private readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
        private readonly Dictionary<string, MapMaterial> mapOverrides = new Dictionary<string, MapMaterial>(StringComparer.OrdinalIgnoreCase);

        public MaterialLibrary()
        {
            lit = Template("TFVR/Lit", "Universal Render Pipeline/Lit");
            litTransparent = Template("TFVR/LitTransparent", "Universal Render Pipeline/Lit");
            unlit = Template("TFVR/Unlit", "Universal Render Pipeline/Unlit");
            unlitTransparent = Template("TFVR/UnlitTransparent", "Universal Render Pipeline/Unlit");
            particleAdditive = Template("TFVR/ParticleAdditive", "Universal Render Pipeline/Particles/Unlit");
            particleAlpha = Template("TFVR/ParticleAlpha", "Universal Render Pipeline/Particles/Unlit");
            skybox = Template("TFVR/Skybox", "Skybox/Procedural");
        }

        private static Material Template(string resource, string shaderFallback)
        {
            var m = Resources.Load<Material>(resource);
            if (m != null) return m;
            var shader = Shader.Find(shaderFallback);
            if (shader == null)
            {
                Debug.LogError($"TF_VR: material template {resource} missing and shader '{shaderFallback}' not found. Run TF_VR > Setup > Configure Project.");
                shader = Shader.Find("Hidden/InternalErrorShader");
            }
            return new Material(shader) { name = resource };
        }

        public void SetMapMaterials(IEnumerable<MapMaterial> defs)
        {
            mapOverrides.Clear();
            foreach (var d in defs) mapOverrides[d.Id] = d;
            // Cached materials may have been overridden by this map.
            foreach (var key in new List<string>(cache.Keys))
                if (key.StartsWith("map:", StringComparison.Ordinal)) cache.Remove(key);
        }

        public Def Resolve(string id)
        {
            if (id != null && mapOverrides.TryGetValue(id, out var m))
                return new Def(m.Color, m.Pattern, m.Scale, m.Smoothness, m.Metallic, m.Emission);
            return id != null && Palette.TryGetValue(id, out var d) ? d : Palette["concrete"];
        }

        /// <summary>World-space texture scale (tiles per meter) for UV generation.</summary>
        public float TexScale(string id) => Mathf.Max(0.02f, Resolve(id).Scale);

        public bool IsTransparent(string id) => Resolve(id).Alpha < 0.99f;

        public Material Get(string id, string tint = null)
        {
            var key = (id != null && mapOverrides.ContainsKey(id) ? "map:" : "") + id + "|" + tint;
            if (cache.TryGetValue(key, out var mat)) return mat;
            var d = Resolve(id);
            var color = Hex(string.IsNullOrEmpty(tint) ? d.Color : tint);
            var transparent = d.Alpha < 0.99f;
            mat = new Material(transparent ? litTransparent : lit) { name = "TFVR_" + id };
            color.a = d.Alpha;
            mat.SetColor("_BaseColor", color);
            mat.SetTexture("_BaseMap", Texture(d.Pattern));
            mat.SetFloat("_Smoothness", d.Smoothness);
            mat.SetFloat("_Metallic", d.Metallic);
            if (d.Emission > 0)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * d.Emission);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            return Remember(key, mat);
        }

        /// <summary>Caches a generated material; in the editor (not playing) marks it DontSave so it never ends up in a scene file.</summary>
        private Material Remember(string key, Material mat)
        {
            if (!Application.isPlaying) mat.hideFlags = HideFlags.DontSave;
            cache[key] = mat;
            return mat;
        }

        public Material Unlit(Color c)
        {
            var key = "unlit|" + ColorUtility.ToHtmlStringRGBA(c);
            if (cache.TryGetValue(key, out var mat)) return mat;
            mat = new Material(c.a < 0.99f ? unlitTransparent : unlit);
            mat.SetColor("_BaseColor", c);
            return Remember(key, mat);
        }

        public Material Lit(Color c, float smoothness = 0.25f, float metallic = 0f)
        {
            var key = $"lit|{ColorUtility.ToHtmlStringRGBA(c)}|{smoothness}|{metallic}";
            if (cache.TryGetValue(key, out var mat)) return mat;
            mat = new Material(lit);
            mat.SetColor("_BaseColor", c);
            mat.SetTexture("_BaseMap", Texture("plain"));
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            return Remember(key, mat);
        }

        /// <summary>Unique instance for per-object color changes (holograms, flags).</summary>
        public Material NewUnlitInstance(Color c)
        {
            var m = new Material(c.a < 0.99f ? unlitTransparent : unlit);
            m.SetColor("_BaseColor", c);
            return m;
        }

        public Material Additive => particleAdditive;
        public Material AlphaParticle => particleAlpha;
        public Material SkyboxTemplate => skybox;

        public Texture2D Texture(string pattern)
        {
            pattern = string.IsNullOrEmpty(pattern) ? "plain" : pattern.ToLowerInvariant();
            if (textures.TryGetValue(pattern, out var t)) return t;
            t = TextureGen.Generate(pattern);
            if (!Application.isPlaying) t.hideFlags = HideFlags.DontSave;
            textures[pattern] = t;
            return t;
        }

        public static Color Hex(string hex)
        {
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex.StartsWith("#") ? hex : "#" + hex, out var c)) return c;
            return Color.magenta;
        }
    }

    /// <summary>Small procedural tiling textures (128x128 luminance-style patterns tinted by the material color).</summary>
    public static class TextureGen
    {
        private const int N = 128;

        public static Texture2D Generate(string pattern)
        {
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "tfvr_" + pattern, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color32[N * N];
            var rng = new System.Random(pattern.GetHashCode());
            for (var y = 0; y < N; y++)
            for (var x = 0; x < N; x++)
            {
                var u = x / (float)N;
                var v = y / (float)N;
                var l = Sample(pattern, u, v, x, y, rng);
                var b = (byte)Mathf.Clamp(Mathf.RoundToInt(l * 255f), 0, 255);
                px[y * N + x] = new Color32(b, b, b, 255);
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        // Tileable value noise.
        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                var h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
            }
        }

        private static float Noise(float u, float v, int cells, int seed)
        {
            var x = u * cells;
            var y = v * cells;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            int Wrap(int i) => ((i % cells) + cells) % cells;
            var a = Hash(Wrap(x0), Wrap(y0), seed);
            var b = Hash(Wrap(x0 + 1), Wrap(y0), seed);
            var c = Hash(Wrap(x0), Wrap(y0 + 1), seed);
            var d = Hash(Wrap(x0 + 1), Wrap(y0 + 1), seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Fbm(float u, float v, int baseCells, int seed)
        {
            float sum = 0, amp = 0.5f, norm = 0;
            for (var o = 0; o < 4; o++)
            {
                sum += Noise(u, v, baseCells << o, seed + o * 17) * amp;
                norm += amp;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        private static float Sample(string p, float u, float v, int x, int y, System.Random rng)
        {
            switch (p)
            {
                case "concrete":
                    return 0.82f + (Fbm(u, v, 4, 1) - 0.5f) * 0.22f + (Hash(x, y, 9) > 0.985f ? -0.12f : 0f);
                case "plaster":
                    return 0.9f + (Fbm(u, v, 3, 2) - 0.5f) * 0.12f;
                case "brick":
                {
                    var row = Mathf.FloorToInt(v * 8);
                    var off = (row % 2) * 0.125f;
                    var bu = (u + off) * 4f;
                    var mortar = (v * 8 % 1f) < 0.12f || (bu % 1f) < 0.06f;
                    var brickId = Mathf.FloorToInt(bu) + row * 13;
                    return mortar ? 0.95f : 0.68f + Hash(brickId, row, 3) * 0.14f + (Fbm(u, v, 8, 4) - 0.5f) * 0.1f;
                }
                case "planks":
                {
                    var plank = Mathf.FloorToInt(u * 4);
                    var seam = (u * 4 % 1f) < 0.04f;
                    var grain = Mathf.Sin((v * 18f + Noise(u * 4, v, 4, plank) * 3f) * Mathf.PI) * 0.05f;
                    var endJoint = ((v + Hash(plank, 0, 5)) % 1f) < 0.015f;
                    return seam || endJoint ? 0.55f : 0.8f + Hash(plank, 1, 6) * 0.1f + grain;
                }
                case "siding":
                {
                    var band = v * 8 % 1f;
                    return band < 0.08f ? 0.62f : 0.86f + (Fbm(u, v, 4, 7) - 0.5f) * 0.08f + band * 0.05f;
                }
                case "metal":
                {
                    var brushed = (Noise(u * 0.1f, v, 64, 8) - 0.5f) * 0.08f;
                    var gu = u * 2 % 1f;
                    var gv = v * 2 % 1f;
                    var rivet = (new Vector2(gu - 0.06f, gv - 0.06f)).sqrMagnitude < 0.0012f;
                    return rivet ? 1f : 0.82f + brushed + (Fbm(u, v, 2, 9) - 0.5f) * 0.08f;
                }
                case "rust":
                    return 0.7f + (Fbm(u, v, 4, 10) - 0.5f) * 0.4f;
                case "grass":
                    return 0.72f + (Fbm(u, v, 6, 11) - 0.5f) * 0.35f + (Hash(x, y, 12) - 0.5f) * 0.12f;
                case "dirt":
                    return 0.78f + (Fbm(u, v, 5, 13) - 0.5f) * 0.3f + (Hash(x, y, 14) > 0.97f ? 0.12f : 0f);
                case "sand":
                    return 0.86f + (Fbm(u, v, 3, 15) - 0.5f) * 0.12f + Mathf.Sin((u + v * 0.3f + Noise(u, v, 4, 16) * 0.4f) * 18f) * 0.03f;
                case "rock":
                {
                    var n = Fbm(u, v, 3, 17);
                    var cracks = Mathf.Abs(Noise(u, v, 6, 18) - 0.5f) < 0.02f ? -0.25f : 0f;
                    return 0.65f + n * 0.35f + cracks;
                }
                case "roof":
                {
                    var row = Mathf.FloorToInt(v * 6);
                    var off = (row % 2) * 0.5f;
                    var edge = (v * 6 % 1f);
                    var tile = ((u * 5 + off) % 1f) < 0.05f;
                    return tile ? 0.55f : 0.65f + edge * 0.3f;
                }
                case "hazard":
                    return ((u + v) * 4 % 1f) < 0.5f ? 1f : 0.12f;
                case "stripes":
                    return (v * 4 % 1f) < 0.5f ? 1f : 0.8f;
                case "grid":
                {
                    var gu = u * 4 % 1f;
                    var gv = v * 4 % 1f;
                    return gu < 0.03f || gv < 0.03f ? 1f : 0.55f;
                }
                case "container":
                {
                    var rib = Mathf.Abs(Mathf.Sin(u * Mathf.PI * 10f));
                    return 0.7f + rib * 0.22f + (Fbm(u, v, 4, 19) - 0.5f) * 0.12f;
                }
                case "water":
                    return 0.85f + (Fbm(u, v, 4, 20) - 0.5f) * 0.25f;
                default:
                    return 0.95f + (Fbm(u, v, 4, 21) - 0.5f) * 0.06f;
            }
        }
    }
}
