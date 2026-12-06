using System.Collections.Generic;
using TFVR.Shared.Maps;
using UnityEngine;
using UnityEngine.Rendering;

namespace TFVR.Client
{
    /// <summary>
    /// The world the game boots into: a "digital rain" space. Black void, a glowing green grid floor, dark data
    /// pillars, and columns of falling green code all around. The menu screen stands on a platform in the middle.
    /// Everything is generated in code (no art assets).
    /// </summary>
    public sealed class MenuWorld
    {
        public GameObject Root { get; private set; }

        private static readonly Color Green = new Color(0.15f, 1f, 0.35f);

        public static MenuWorld Create(MaterialLibrary mats)
        {
            var w = new MenuWorld { Root = new GameObject("Menu World") };
            var t = w.Root.transform;

            // Floor: near-black with bright green grid lines every 2 m.
            var floorMat = mats.NewUnlitInstance(Color.white);
            floorMat.SetTexture("_BaseMap", GridTexture());
            floorMat.SetTextureScale("_BaseMap", new Vector2(120f, 120f));
            var ground = MapWorld.Primitive(PrimitiveType.Cylinder, t, new Vector3(0, -0.05f, 0), new Vector3(240f, 0.05f, 240f), floorMat, keepCollider: true);
            ground.name = "Ground";
            // A primitive cylinder's collider is a capsule: stretched this wide it becomes a ~120 m tall invisible dome
            // that launches you to its top when you first move. Use a flat box instead.
            Object.Destroy(ground.GetComponent<Collider>());
            var floor = ground.AddComponent<BoxCollider>();
            floor.size = new Vector3(1f, 2f, 1f); // cylinder mesh is 1 wide, 2 tall in local space

            // Platform under the player: dark glass with a glowing rim.
            var platform = MapWorld.Primitive(PrimitiveType.Cylinder, t, new Vector3(0, -0.02f, 0), new Vector3(6f, 0.03f, 6f), mats.Lit(new Color(0.02f, 0.05f, 0.03f), 0.9f, 0.2f));
            platform.name = "Platform";
            var rim = MapWorld.Primitive(PrimitiveType.Cylinder, t, new Vector3(0, -0.03f, 0), new Vector3(6.4f, 0.03f, 6.4f), mats.Unlit(Green));
            rim.name = "Platform Rim";

            // Dark pillars with glowing edges give the space scale.
            var pillarMat = mats.Lit(new Color(0.01f, 0.02f, 0.015f), 0.85f, 0.3f);
            var edgeMat = mats.Unlit(new Color(0.1f, 0.75f, 0.28f));
            for (var i = 0; i < 9; i++)
            {
                var angle = i / 9f * Mathf.PI * 2f + 0.3f;
                var dist = 40f + (i % 3) * 12f;
                var h = 8f + (i * 7 % 5) * 4f;
                var pillar = new GameObject("Pillar").transform;
                pillar.SetParent(t, false);
                pillar.position = new Vector3(Mathf.Sin(angle) * dist, 0, Mathf.Cos(angle) * dist);
                pillar.rotation = Quaternion.Euler(0, i * 37f, 0);
                var body = MapWorld.Primitive(PrimitiveType.Cube, pillar, pillar.position + Vector3.up * h * 0.5f, new Vector3(2.5f, h, 2.5f), pillarMat);
                body.transform.rotation = pillar.rotation;
                for (var e = 0; e < 4; e++)
                {
                    var corner = pillar.rotation * new Vector3(e < 2 ? -1.26f : 1.26f, 0, e % 2 == 0 ? -1.26f : 1.26f);
                    var edge = MapWorld.Primitive(PrimitiveType.Cube, pillar, pillar.position + corner + Vector3.up * h * 0.5f, new Vector3(0.06f, h, 0.06f), edgeMat);
                    edge.transform.rotation = pillar.rotation;
                }
            }

            w.rain = DigitalRain.Create(t, mats);
            BuildMarker.Create(t, mats);

            w.env = new MapEnvironment
            {
                SkyTop = "#000000", SkyHorizon = "#03140a", Ground = "#000000", SunColor = "#7dffa0", SunIntensity = 0.55f,
                SunPitch = 65f, SunYaw = 200f, Ambient = "#0e2a18", FogColor = "#021208", FogDensity = 0.022f,
            };
            w.mats = mats;
            w.sun = MapWorld.ApplyEnvironment(w.env, mats, t);
            w.sun.shadows = LightShadows.None;
            return w;
        }

        private MapEnvironment env;
        private MaterialLibrary mats;
        private Light sun;
        private DigitalRain rain;

        public void SetVisible(bool visible)
        {
            if (Root == null) return;
            Root.SetActive(visible);
            if (!visible) return;
            MapWorld.ApplyRenderSettings(env, mats);
            RenderSettings.skybox.SetFloat("_Exposure", 0.25f);
            RenderSettings.skybox.SetFloat("_SunSize", 0.01f);
            RenderSettings.sun = sun;
        }

        private static Texture2D GridTexture()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "tfvr_matrix_grid", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            var px = new Color32[n * n];
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var line = x < 2 || y < 2;
                var sub = x == n / 2 || y == n / 2;
                px[y * n + x] = line ? new Color32(40, 255, 100, 255) : sub ? new Color32(6, 60, 24, 255) : new Color32(0, 8, 3, 255);
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }
    }

    /// <summary>
    /// TEMPORARY (owner, 2026-12-05): a spinning gold cube on the boot platform with the time this build was made
    /// floating above it, so the owner can see at a glance that they're running the newest build. The time is read
    /// from the game code's file, so it updates on every build by itself. Delete this class and its Create call in
    /// MenuWorld.Create to remove it.
    /// </summary>
    public sealed class BuildMarker : MonoBehaviour
    {
        private Transform cube, label;

        public static void Create(Transform parent, MaterialLibrary mats)
        {
            var go = new GameObject("Build Marker (temporary)");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(2.2f, 0f, 2.2f);
            var m = go.AddComponent<BuildMarker>();

            var gold = new Color(1f, 0.78f, 0.15f);
            MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, go.transform.position + Vector3.up * 0.5f, new Vector3(0.08f, 0.5f, 0.08f), mats.Unlit(new Color(0.3f, 0.25f, 0.1f)));
            m.cube = MapWorld.Primitive(PrimitiveType.Cube, go.transform, go.transform.position + Vector3.up * 1.25f, Vector3.one * 0.35f, mats.Unlit(gold)).transform;

            var text = new GameObject("Build Time");
            text.transform.SetParent(go.transform, false);
            text.transform.localPosition = Vector3.up * 1.75f;
            var tm = text.AddComponent<TextMesh>();
            tm.font = UIFactory.Font;
            text.GetComponent<MeshRenderer>().sharedMaterial = UIFactory.Font.material;
            tm.anchor = TextAnchor.LowerCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontSize = 64;
            tm.characterSize = 0.012f;
            tm.color = gold;
            tm.text = "BUILD\n" + BuildTime();
            m.label = text.transform;
        }

        private static string BuildTime()
        {
            try
            {
                var path = typeof(BuildMarker).Assembly.Location;
                if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                    return System.IO.File.GetLastWriteTime(path).ToString("MMM d  h:mm tt");
            }
            catch (System.Exception) { }
            return "unknown";
        }

        private void Update()
        {
            if (cube != null) cube.rotation = Quaternion.Euler(25f, Time.time * 60f, 15f);
            var cam = Camera.main;
            if (label != null && cam != null)
            {
                var away = label.position - cam.transform.position;
                away.y = 0f;
                if (away.sqrMagnitude > 0.0001f) label.rotation = Quaternion.LookRotation(away);
            }
        }
    }

    /// <summary>
    /// Falling columns of green glyphs. Each column is a quad facing the center with its own scroll speed, using
    /// one shared procedurally generated glyph texture (per-renderer offsets via property blocks, so it's one material).
    /// </summary>
    public sealed class DigitalRain : MonoBehaviour
    {
        private const int Cells = 64;          // glyph cells in the texture (one column)
        private const int CellPx = 16;

        private readonly List<(Renderer r, float speed, float tiling, float offset)> columns = new List<(Renderer, float, float, float)>();
        private MaterialPropertyBlock block;
        private static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");

        public static DigitalRain Create(Transform parent, MaterialLibrary mats)
        {
            var go = new GameObject("Digital Rain");
            go.transform.SetParent(parent, false);
            var rain = go.AddComponent<DigitalRain>();
            rain.block = new MaterialPropertyBlock();

            var mat = mats.NewUnlitInstance(new Color(1f, 1f, 1f, 0.99f)); // transparent unlit
            mat.SetTexture("_BaseMap", GlyphTexture());
            mat.SetFloat("_Cull", 0f);
            mat.renderQueue = 3000;

            var rng = new System.Random(1999);
            float R() => (float)rng.NextDouble();
            for (var i = 0; i < 170; i++)
            {
                var angle = R() * Mathf.PI * 2f;
                var dist = 9f + R() * R() * 60f;
                var width = 0.45f + R() * 0.35f;
                var height = 10f + R() * 26f;
                var baseY = -2f + R() * 10f;
                var pos = new Vector3(Mathf.Sin(angle) * dist, baseY + height * 0.5f, Mathf.Cos(angle) * dist);
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(quad.GetComponent<Collider>());
                quad.name = "Rain Column";
                quad.transform.SetParent(go.transform, false);
                quad.transform.position = pos;
                // The quad's visible face points back toward the platform.
                quad.transform.rotation = Quaternion.LookRotation(new Vector3(pos.x, 0, pos.z).normalized);
                quad.transform.localScale = new Vector3(width, height, 1f);
                var r = quad.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                var tiling = height / width / Cells; // square glyph cells
                rain.columns.Add((r, 0.08f + R() * 0.22f, tiling, R()));
            }
            rain.Apply(0f);
            return rain;
        }

        private void Update() => Apply(Time.time);

        private void Apply(float time)
        {
            foreach (var (r, speed, tiling, offset) in columns)
            {
                // Step a whole glyph at a time so the rain "ticks" like a terminal instead of sliding smoothly.
                var scroll = Mathf.Floor((offset + time * speed) * Cells) / Cells;
                block.SetVector(BaseMapSt, new Vector4(1f, tiling, 0f, scroll));
                r.SetPropertyBlock(block);
            }
        }

        /// <summary>One tall column of 5x7 pixel glyphs with bright "heads" and fading trails. Alpha carries brightness.</summary>
        private static Texture2D GlyphTexture()
        {
            int w = CellPx, h = CellPx * Cells;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "tfvr_digital_rain", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color32[w * h];
            var rng = new System.Random(42);

            // Brightness per cell: a few streaks, each a bright head with a trail fading upward (the rain falls down).
            var level = new float[Cells];
            for (var c = 0; c < Cells; c++) level[c] = 0.06f;
            var heads = new List<int>();
            for (var s = 0; s < 4; s++)
            {
                var head = s * (Cells / 4) + rng.Next(0, 6);
                heads.Add(head);
                var trail = 10 + rng.Next(0, 10);
                for (var k = 0; k <= trail; k++)
                {
                    var c = (head + k) % Cells; // texture v grows upward, so the trail sits above the head
                    level[c] = Mathf.Max(level[c], Mathf.Lerp(1f, 0.08f, k / (float)trail));
                }
            }

            for (var c = 0; c < Cells; c++)
            {
                var glyph = rng.Next();
                var isHead = heads.Contains(c);
                for (var gy = 0; gy < 7; gy++)
                for (var gx = 0; gx < 5; gx++)
                {
                    // Random-but-symmetric-ish 5x7 glyphs read as "characters".
                    var mirror = gx > 2 ? 4 - gx : gx;
                    var on = ((glyph >> ((gy * 3 + mirror) % 30)) & 1) == 1 || (gy == 0 && mirror == 1 && (glyph & 64) != 0);
                    if (!on) continue;
                    var a = (byte)Mathf.RoundToInt(255f * level[c]);
                    var col = isHead ? new Color32(210, 255, 220, a) : new Color32(30, 255, 90, a);
                    // Each glyph dot is 2x2 pixels, glyph centered in its 16x16 cell.
                    for (var dy = 0; dy < 2; dy++)
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var x = 3 + gx * 2 + dx;
                        var y = c * CellPx + 1 + (6 - gy) * 2 + dy;
                        px[y * w + x] = col;
                    }
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }
    }
}
