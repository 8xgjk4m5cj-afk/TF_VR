// One-click (and automatic, first-run) project configuration:
//   * OpenXR for Windows (SteamVR / Steam Link / Meta Link) and Android (native Meta Quest), manual XR start
//   * Controller profiles: Meta Quest Touch Plus (Quest 3), Oculus Touch, Valve Index, HTC Vive
//   * Player settings for Windows / Quest / macOS, the Boot scene, and shader-template materials
// Menu: TF_VR > Setup > Configure Project
using System;
using System.IO;
using System.Linq;
using TFVR.Client;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace TFVR.EditorTools
{
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        public const int SetupVersion = 1;
        private const string StampPath = "ProjectSettings/TFVRSetup.json";
        public const string BootScenePath = "Assets/TFVR/Scenes/Boot.unity";
        private const string XRSettingsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        private const string TemplateDir = "Assets/TFVR/Resources/TFVR";

        static ProjectSetup()
        {
            // Configure automatically the first time the project is opened with this code (or when SetupVersion bumps).
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                if (ReadStamp() >= SetupVersion) return;
                Debug.Log("TF_VR: first-time project setup...");
                ConfigureProject();
            };
        }

        private static int ReadStamp()
        {
            try { return File.Exists(StampPath) ? int.Parse(File.ReadAllText(StampPath).Trim().Trim('{', '}').Split(':').Last().Trim()) : 0; }
            catch { return 0; }
        }

        [MenuItem("TF_VR/Setup/Configure Project (XR, Quest, PC VR)", priority = 0)]
        public static void ConfigureProject()
        {
            try
            {
                AssetDatabase.StartAssetEditing();
                ConfigurePlayer();
            }
            finally { AssetDatabase.StopAssetEditing(); }
            CreateMaterialTemplates();
            ConfigureXR();
            ConfigureRenderPipelines();
            CreateBootScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            File.WriteAllText(StampPath, "{ \"setupVersion\": " + SetupVersion + " }\n");
            Debug.Log("TF_VR: project configured (OpenXR: Windows + Android/Quest, Boot scene, materials). See README.md for how to run.");
        }

        /// <summary>Batch-mode entry point: Unity -batchmode -executeMethod TFVR.EditorTools.ProjectSetup.ConfigureProjectBatch -quit</summary>
        public static void ConfigureProjectBatch()
        {
            ConfigureProject();
            Debug.Log("TF_VR: batch setup finished");
        }

        // ------------------------------------------------------------------ player settings

        private static void ConfigurePlayer()
        {
            if (PlayerSettings.companyName == "DefaultCompany") PlayerSettings.companyName = "TF_VR";
            PlayerSettings.productName = "TF_VR";
            PlayerSettings.bundleVersion = TFVR.Shared.Net.Protocol.GameVersion;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;

            // Windows PC VR (SteamVR / Steam Link / Meta Link). Mono so it can also be built from a Mac.
            var standalone = NamedBuildTarget.Standalone;
            PlayerSettings.SetScriptingBackend(standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Direct3D12 });
            PlayerSettings.SetApplicationIdentifier(standalone, "com.tfvr.game");

            // Native Meta Quest (Android): IL2CPP, ARM64, Vulkan, Quest-compatible SDK levels.
            var android = NamedBuildTarget.Android;
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.SetApplicationIdentifier(android, "com.tfvr.game");
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;

            // macOS: desktop (flat) test builds.
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        }

        // ------------------------------------------------------------------ XR

        private static void ConfigureXR()
        {
            Directory.CreateDirectory("Assets/XR");
            var perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XRSettingsPath);
            if (perTarget == null)
            {
                EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out perTarget);
                if (perTarget == null || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(perTarget)))
                {
                    perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(perTarget, XRSettingsPath);
                }
            }
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);

            foreach (var group in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                if (!perTarget.HasSettingsForBuildTarget(group)) perTarget.CreateDefaultSettingsForBuildTarget(group);
                if (!perTarget.HasManagerSettingsForBuildTarget(group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(group);
                var general = perTarget.SettingsForBuildTarget(group);
                // The game starts XR itself (XRBoot) so it can fall back to desktop mode when there is no headset.
                general.InitManagerOnStart = false;
                var manager = perTarget.ManagerSettingsForBuildTarget(group);
                manager.automaticLoading = false;
                manager.automaticRunning = false;
                if (!manager.activeLoaders.Any(l => l != null && l.GetType().FullName == "UnityEngine.XR.OpenXR.OpenXRLoader"))
                {
                    if (!XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.OpenXR.OpenXRLoader", group))
                        Debug.LogError($"TF_VR: could not assign the OpenXR loader for {group}");
                }
                EditorUtility.SetDirty(general);
                EditorUtility.SetDirty(manager);
            }
            EditorUtility.SetDirty(perTarget);
            AssetDatabase.SaveAssets();

            ConfigureOpenXR(BuildTargetGroup.Standalone, new[]
            {
                "com.unity.openxr.feature.input.metaquestplus",   // Quest 3 / 3S controllers (Steam Link, Link)
                "com.unity.openxr.feature.input.oculustouch",     // Quest 2 / Rift controllers
                "com.unity.openxr.feature.input.valveindex",      // Index knuckles
                "com.unity.openxr.feature.input.htcvive",         // Vive wands
            });
            ConfigureOpenXR(BuildTargetGroup.Android, new[]
            {
                "com.unity.openxr.feature.metaquest",
                "com.unity.openxr.feature.input.metaquestplus",
                "com.unity.openxr.feature.input.oculustouch",
            });
        }

        private static void ConfigureOpenXR(BuildTargetGroup group, string[] enable)
        {
            FeatureHelpers.RefreshFeatures(group);
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (settings == null) { Debug.LogError($"TF_VR: OpenXR settings for {group} not found"); return; }
            settings.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
            foreach (var id in enable)
            {
                var feature = FeatureHelpers.GetFeatureWithIdForBuildTarget(group, id);
                if (feature == null) { Debug.LogWarning($"TF_VR: OpenXR feature {id} not available for {group}"); continue; }
                feature.enabled = true;
                EditorUtility.SetDirty(feature);
            }
            var mock = FeatureHelpers.GetFeatureWithIdForBuildTarget(group, "com.unity.openxr.feature.mockruntime");
            if (mock != null) mock.enabled = false;
            EditorUtility.SetDirty(settings);
        }

        // ------------------------------------------------------------------ rendering

        private static void ConfigureRenderPipelines()
        {
            // VR needs MSAA for clean edges; keep shadows modest for Quest.
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
            {
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset == null) continue;
                asset.msaaSampleCount = 4;
                var mobile = AssetDatabase.GUIDToAssetPath(guid).Contains("Mobile");
                asset.shadowDistance = mobile ? 30f : 70f;
                asset.renderScale = 1f;
                EditorUtility.SetDirty(asset);
            }
        }

        // ------------------------------------------------------------------ materials

        /// <summary>
        /// Template materials in Resources: the game clones these at runtime. Having them as assets guarantees the
        /// shaders and keyword variants (transparent, emission) are included in player builds.
        /// </summary>
        public static void CreateMaterialTemplates()
        {
            Directory.CreateDirectory(TemplateDir);
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var particles = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var sky = Shader.Find("Skybox/Procedural");
            Save("Lit", Make(lit, false, false));
            Save("LitTransparent", Make(lit, true, false));
            Save("LitEmissive", Make(lit, false, true));
            Save("LitTransparentEmissive", Make(lit, true, true));
            Save("Unlit", Make(unlit, false, false));
            Save("UnlitTransparent", Make(unlit, true, false));
            var add = Make(particles, true, false);
            add.SetFloat("_Blend", 2f);
            add.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            add.SetFloat("_DstBlend", (float)BlendMode.One);
            Save("ParticleAdditive", add);
            Save("ParticleAlpha", Make(particles, true, false));
            var skybox = new Material(sky);
            skybox.SetFloat("_SunDisk", 2f);
            Save("Skybox", skybox);
        }

        private static Material Make(Shader shader, bool transparent, bool emissive)
        {
            var m = new Material(shader);
            if (transparent)
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent;
                m.SetShaderPassEnabled("DepthOnly", false);
                m.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (emissive)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.white);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            return m;
        }

        private static void Save(string name, Material m)
        {
            var path = $"{TemplateDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) { existing.shader = m.shader; existing.CopyPropertiesFromMaterial(m); existing.shaderKeywords = m.shaderKeywords; existing.renderQueue = m.renderQueue; EditorUtility.SetDirty(existing); return; }
            m.name = name;
            AssetDatabase.CreateAsset(m, path);
        }

        // ------------------------------------------------------------------ scenes

        /// <summary>The only scene in the build. It just holds the GameApp, which builds everything else in code.</summary>
        public static void CreateBootScene()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BootScenePath));
            if (!File.Exists(BootScenePath))
            {
                // Additive so an open scene in the editor is left alone; batch mode has nothing to preserve.
                var mode = Application.isBatchMode ? NewSceneMode.Single : NewSceneMode.Additive;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, mode);
                var go = new GameObject("TF_VR Bootstrap");
                go.AddComponent<GameApp>();
                EditorSceneManager.SaveScene(scene, BootScenePath);
                if (mode == NewSceneMode.Additive) EditorSceneManager.CloseScene(scene, true);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScenePath, true) };
        }
    }
}
