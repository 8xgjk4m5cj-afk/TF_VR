using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace TFVR.Client
{
    /// <summary>
    /// Graphics presets (Settings > Graphics). VR renders two eyes at the headset's refresh rate, so the GPU works
    /// hard even in simple scenes; these trade sharpness/shadows for less GPU load, heat and fan noise.
    /// All numbers live in <see cref="Presets"/> for easy revision.
    /// </summary>
    public static class GraphicsQuality
    {
        public struct Preset
        {
            public string Name;
            public float RenderScale;     // eye texture resolution multiplier (1 = what SteamVR asks for)
            public int Msaa;              // anti-aliasing samples: 1, 2, 4
            public float ShadowDistance;  // meters; 0 = no shadows
            public int ShadowCascades;
            public bool Hdr;
        }

        public static readonly Preset[] Presets =
        {
            new Preset { Name = "Low (quiet, cool)", RenderScale = 0.8f, Msaa = 1, ShadowDistance = 0f, ShadowCascades = 1, Hdr = false },
            new Preset { Name = "Balanced", RenderScale = 1.0f, Msaa = 2, ShadowDistance = 35f, ShadowCascades = 2, Hdr = false },
            new Preset { Name = "High", RenderScale = 1.0f, Msaa = 4, ShadowDistance = 70f, ShadowCascades = 4, Hdr = true },
        };

        public static string Label(int level) => Presets[Mathf.Clamp(level, 0, Presets.Length - 1)].Name;

        public static void Apply(int level)
        {
            var p = Presets[Mathf.Clamp(level, 0, Presets.Length - 1)];
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.msaaSampleCount = p.Msaa;
                urp.shadowDistance = p.ShadowDistance;
                urp.shadowCascadeCount = p.ShadowCascades;
                urp.supportsHDR = p.Hdr;
                urp.renderScale = XRSettings.enabled ? 1f : p.RenderScale;
            }
            QualitySettings.shadows = p.ShadowDistance > 0 ? UnityEngine.ShadowQuality.All : UnityEngine.ShadowQuality.Disable;
            if (XRSettings.enabled) XRSettings.eyeTextureResolutionScale = p.RenderScale;
            Debug.Log($"TF_VR: graphics preset {p.Name} (scale {p.RenderScale}, MSAA {p.Msaa}x, shadows {p.ShadowDistance} m)");
        }
    }
}
