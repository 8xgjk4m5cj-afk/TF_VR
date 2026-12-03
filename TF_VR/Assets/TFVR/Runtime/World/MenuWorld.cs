using TFVR.Shared.Maps;
using UnityEngine;
using UnityEngine.Rendering;

namespace TFVR.Client
{
    /// <summary>
    /// The blank world the game boots into: an open, calm space with a soft horizon and a lit platform under the
    /// player. The fixed menu screen stands in front of you here.
    /// </summary>
    public sealed class MenuWorld
    {
        public GameObject Root { get; private set; }

        public static MenuWorld Create(MaterialLibrary mats)
        {
            var w = new MenuWorld { Root = new GameObject("Menu World") };
            var t = w.Root.transform;

            var ground = MapWorld.Primitive(PrimitiveType.Cylinder, t, new Vector3(0, -0.05f, 0), new Vector3(240f, 0.05f, 240f), mats.Get("grid", "#3b4554"), keepCollider: true);
            ground.name = "Ground";
            var platform = MapWorld.Primitive(PrimitiveType.Cylinder, t, new Vector3(0, -0.02f, 0), new Vector3(6f, 0.03f, 6f), mats.Lit(new Color(0.85f, 0.8f, 0.7f), 0.35f));
            platform.name = "Platform";
            var rim = MapWorld.Primitive(PrimitiveType.Cylinder, t, new Vector3(0, -0.03f, 0), new Vector3(6.4f, 0.03f, 6.4f), mats.Unlit(new Color(1f, 0.72f, 0.35f)));
            rim.name = "Platform Rim";

            // A few distant monoliths give the space scale and a horizon to rest your eyes on.
            for (var i = 0; i < 9; i++)
            {
                var angle = i / 9f * Mathf.PI * 2f + 0.3f;
                var dist = 45f + (i % 3) * 12f;
                var h = 6f + (i * 7 % 5) * 3f;
                var pos = new Vector3(Mathf.Sin(angle) * dist, h * 0.5f, Mathf.Cos(angle) * dist);
                var m = MapWorld.Primitive(PrimitiveType.Cube, t, pos, new Vector3(2.5f, h, 2.5f), mats.Get(i % 2 == 0 ? "concrete" : "concrete_dark"));
                m.transform.rotation = Quaternion.Euler(0, i * 37f, 0);
                m.name = "Monolith";
            }

            w.env = new MapEnvironment
            {
                SkyTop = "#2d4a78", SkyHorizon = "#e6b98a", Ground = "#2a2f38", SunColor = "#ffd7a8", SunIntensity = 1.1f,
                SunPitch = 18f, SunYaw = 200f, Ambient = "#6f7b8c", FogColor = "#c9a98c", FogDensity = 0.012f,
            };
            w.mats = mats;
            w.sun = MapWorld.ApplyEnvironment(w.env, mats, t);
            return w;
        }

        private MapEnvironment env;
        private MaterialLibrary mats;
        private Light sun;

        public void SetVisible(bool visible)
        {
            if (Root == null) return;
            Root.SetActive(visible);
            if (!visible) return;
            MapWorld.ApplyRenderSettings(env, mats);
            RenderSettings.sun = sun;
        }
    }
}
