using TFVR.Shared;
using TFVR.Shared.Game;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>Weapon models assembled from primitives (stand-ins until real art exists). +Z is the barrel direction.</summary>
    public static class WeaponModels
    {
        public sealed class Built
        {
            public GameObject Root;
            public Transform Muzzle;
            public Transform Spinner; // minigun barrels
            /// <summary>Where hands-on reloads go in (shell port, rocket tube ends, grenade drum, magazine well).
            /// A round touching ANY of these loads; LoadPort is the first one.</summary>
            public readonly System.Collections.Generic.List<Transform> LoadPorts = new System.Collections.Generic.List<Transform>();
            public Transform LoadPort => LoadPorts.Count > 0 ? LoadPorts[0] : Muzzle;
        }

        public static Built Build(string model, Color teamColor, MaterialLibrary mats, Transform parent)
        {
            var root = new GameObject("Weapon " + model);
            root.transform.SetParent(parent, false);
            var dark = mats.Lit(new Color(0.16f, 0.16f, 0.17f), 0.5f, 0.6f);
            var metal = mats.Lit(new Color(0.55f, 0.56f, 0.58f), 0.6f, 0.7f);
            var wood = mats.Get("wood");
            var team = mats.Lit(teamColor, 0.3f);
            var b = new Built { Root = root };
            Transform muzzle(float z, float y = 0f) { var m = new GameObject("Muzzle").transform; m.SetParent(root.transform, false); m.localPosition = new Vector3(0, y, z); return m; }
            void port(float x, float y, float z) { var t = new GameObject("Load Port").transform; t.SetParent(root.transform, false); t.localPosition = new Vector3(x, y, z); b.LoadPorts.Add(t); }

            switch (model)
            {
                case "scattergun":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.05f), new Vector3(0.05f, 0.07f, 0.2f), wood);
                    Part(root, PrimitiveType.Cylinder, new Vector3(-0.015f, 0.02f, 0.3f), new Vector3(0.035f, 0.2f, 0.035f), dark, 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0.015f, 0.02f, 0.3f), new Vector3(0.035f, 0.2f, 0.035f), dark, 90);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.05f, -0.03f), new Vector3(0.035f, 0.1f, 0.04f), team);
                    b.Muzzle = muzzle(0.5f, 0.02f);
                    port(0.035f, 0f, 0.08f);
                    break;
                case "shotgun":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.0f), new Vector3(0.05f, 0.07f, 0.22f), wood);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.02f, 0.3f), new Vector3(0.04f, 0.22f, 0.04f), dark, 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, -0.02f, 0.25f), new Vector3(0.045f, 0.12f, 0.045f), team, 90);
                    b.Muzzle = muzzle(0.52f, 0.02f);
                    port(0.035f, -0.01f, 0.1f);
                    break;
                case "rocket":
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.07f, 0.15f), new Vector3(0.13f, 0.42f, 0.13f), mats.Lit(new Color(0.33f, 0.37f, 0.28f), 0.3f, 0.2f), 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.07f, 0.57f), new Vector3(0.15f, 0.02f, 0.15f), team, 90);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.04f, 0.02f), new Vector3(0.04f, 0.12f, 0.05f), dark);
                    b.Muzzle = muzzle(0.6f, 0.07f);
                    port(0f, 0.07f, -0.28f); // back of the tube
                    port(0f, 0.07f, 0.58f);  // front of the tube
                    break;
                case "minigun":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.05f), new Vector3(0.16f, 0.16f, 0.3f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0.1f, 0.05f), new Vector3(0.04f, 0.04f, 0.22f), team);
                    var spinner = new GameObject("Barrels").transform;
                    spinner.SetParent(root.transform, false);
                    spinner.localPosition = new Vector3(0, 0, 0.42f);
                    for (var i = 0; i < 6; i++)
                    {
                        var a = i / 6f * Mathf.PI * 2f;
                        Part(spinner.gameObject, PrimitiveType.Cylinder, new Vector3(Mathf.Cos(a) * 0.04f, Mathf.Sin(a) * 0.04f, 0), new Vector3(0.025f, 0.22f, 0.025f), metal, 90);
                    }
                    b.Spinner = spinner;
                    b.Muzzle = muzzle(0.66f);
                    break;
                case "beam":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.04f), new Vector3(0.08f, 0.1f, 0.22f), mats.Lit(new Color(0.85f, 0.85f, 0.82f), 0.5f));
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.02f, 0.22f), new Vector3(0.06f, 0.08f, 0.06f), team, 90);
                    Part(root, PrimitiveType.Sphere, new Vector3(0, 0.02f, 0.32f), new Vector3(0.06f, 0.06f, 0.06f), mats.Unlit(teamColor));
                    b.Muzzle = muzzle(0.34f, 0.02f);
                    break;
                case "syringe":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.05f), new Vector3(0.06f, 0.08f, 0.22f), mats.Lit(new Color(0.8f, 0.82f, 0.85f), 0.5f));
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.07f, 0.08f), new Vector3(0.05f, 0.1f, 0.05f), mats.Lit(new Color(0.4f, 0.9f, 0.5f, 1f), 0.8f), 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.0f, 0.25f), new Vector3(0.02f, 0.08f, 0.02f), metal, 90);
                    b.Muzzle = muzzle(0.34f);
                    port(0.05f, 0.07f, 0.08f);
                    break;
                case "grenade":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.02f), new Vector3(0.06f, 0.08f, 0.2f), wood);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.03f, 0.12f), new Vector3(0.11f, 0.05f, 0.11f), dark, 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.03f, 0.3f), new Vector3(0.07f, 0.14f, 0.07f), team, 90);
                    b.Muzzle = muzzle(0.45f, 0.03f);
                    port(0.07f, 0.03f, 0.12f); // side of the drum
                    break;
                case "sticky":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.02f), new Vector3(0.07f, 0.09f, 0.22f), dark);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.03f, 0.28f), new Vector3(0.09f, 0.16f, 0.09f), mats.Lit(new Color(0.22f, 0.26f, 0.34f), 0.4f, 0.3f), 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, -0.02f, 0.1f), new Vector3(0.12f, 0.05f, 0.12f), team);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.06f, -0.04f), new Vector3(0.035f, 0.1f, 0.04f), wood);
                    b.Muzzle = muzzle(0.46f, 0.03f);
                    port(0.07f, -0.02f, 0.1f);
                    break;
                case "rifle":
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.02f), new Vector3(0.05f, 0.08f, 0.34f), wood);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.03f, 0.45f), new Vector3(0.025f, 0.28f, 0.025f), dark, 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.08f, 0.08f), new Vector3(0.04f, 0.1f, 0.04f), dark, 90);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0.08f, 0.08f), new Vector3(0.02f, 0.02f, 0.02f), team);
                    b.Muzzle = muzzle(0.74f, 0.03f);
                    break;
                case "smg":
                case "pistol":
                    var len = model == "smg" ? 0.2f : 0.14f;
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0.02f, len * 0.5f), new Vector3(0.035f, 0.05f, len), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.04f, 0.0f), new Vector3(0.03f, 0.09f, 0.04f), team);
                    b.Muzzle = muzzle(len + 0.02f, 0.02f);
                    port(0f, -0.1f, 0f); // magazine well under the grip
                    break;
                default: // melee
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0, 0.18f), new Vector3(0.035f, 0.2f, 0.035f), wood, 90);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.42f), new Vector3(0.06f, 0.06f, 0.12f), metal);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.02f), new Vector3(0.045f, 0.045f, 0.06f), team);
                    b.Muzzle = muzzle(0.45f);
                    break;
            }
            return b;
        }

        /// <summary>Look of the barrier wall, in one place.</summary>
        public static class ShieldLook
        {
            public const float FillAlpha = 0.16f;      // the see-through face, as others see it
            public const float FrameAlpha = 0.8f;      // the bright border
            public const float OwnFillAlpha = 0.07f;   // your own wall is fainter so it doesn't get in your way
            public const float OwnFrameAlpha = 0.45f;
            public const float FrameThickness = 0.035f;
        }

        /// <summary>Barrier wall (ClassDef.ShieldArc, see ShieldWall): a flat translucent panel with a bright border.
        /// Its size changes with distance, so place (and size) it every frame with <see cref="PlaceShieldWall"/>.</summary>
        public static GameObject BuildShieldWall(ClassDef c, Color teamColor, MaterialLibrary mats, bool own, Transform parent = null)
        {
            var root = new GameObject("Barrier Wall");
            if (parent != null) root.transform.SetParent(parent, false);
            var fill = new Color(teamColor.r, teamColor.g, teamColor.b, own ? ShieldLook.OwnFillAlpha : ShieldLook.FillAlpha);
            var edge = new Color(Mathf.Lerp(teamColor.r, 1f, 0.35f), Mathf.Lerp(teamColor.g, 1f, 0.35f), Mathf.Lerp(teamColor.b, 1f, 0.35f), own ? ShieldLook.OwnFrameAlpha : ShieldLook.FrameAlpha);
            // Children in a fixed order: fill, top, bottom, left, right (PlaceShieldWall relies on it).
            Part(root, PrimitiveType.Cube, Vector3.zero, Vector3.one, mats.Unlit(fill));
            for (var i = 0; i < 4; i++) Part(root, PrimitiveType.Cube, Vector3.zero, Vector3.one, mats.Unlit(edge));
            foreach (var r in root.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return root;
        }

        public static void PlaceShieldWall(GameObject wallObject, ShieldWall wall)
        {
            var root = wallObject.transform;
            root.SetPositionAndRotation(wall.Center.ToUnity(), Quaternion.LookRotation(wall.Normal.ToUnity(), Vector3.up));
            var w = wall.Width;
            var h = wall.Height;
            var t = ShieldLook.FrameThickness;
            void Set(int i, Vector3 pos, Vector3 size) { var c = root.GetChild(i); c.localPosition = pos; c.localScale = size; }
            Set(0, Vector3.zero, new Vector3(w, h, 0.01f));
            Set(1, new Vector3(0, h * 0.5f, 0), new Vector3(w + t, t, t));
            Set(2, new Vector3(0, -h * 0.5f, 0), new Vector3(w + t, t, t));
            Set(3, new Vector3(-w * 0.5f, 0, 0), new Vector3(t, h, t));
            Set(4, new Vector3(w * 0.5f, 0, 0), new Vector3(t, h, t));
        }

        /// <summary>The round/magazine held in the hand during a hands-on reload, by weapon model.</summary>
        public static GameObject BuildAmmoItem(string model, Color teamColor, MaterialLibrary mats, Transform parent)
        {
            var root = new GameObject("Ammo " + model);
            root.transform.SetParent(parent, false);
            switch (model)
            {
                case "scattergun":
                case "shotgun":
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0, 0.02f), new Vector3(0.022f, 0.03f, 0.022f), mats.Lit(new Color(0.8f, 0.15f, 0.1f), 0.4f), 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0, -0.015f), new Vector3(0.023f, 0.008f, 0.023f), mats.Lit(new Color(0.85f, 0.7f, 0.3f), 0.7f, 0.8f), 90);
                    break;
                case "rocket":
                    Part(root, PrimitiveType.Capsule, new Vector3(0, 0, 0.05f), new Vector3(0.07f, 0.12f, 0.07f), mats.Lit(new Color(0.33f, 0.37f, 0.28f), 0.3f, 0.2f), 90);
                    Part(root, PrimitiveType.Sphere, new Vector3(0, 0, 0.17f), new Vector3(0.05f, 0.05f, 0.05f), mats.Lit(teamColor, 0.3f));
                    break;
                case "grenade":
                    Part(root, PrimitiveType.Sphere, Vector3.zero, new Vector3(0.07f, 0.07f, 0.09f), mats.Lit(teamColor * 0.8f, 0.5f, 0.3f));
                    break;
                case "sticky":
                    Part(root, PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.07f, mats.Lit(teamColor, 0.6f, 0.2f));
                    Part(root, PrimitiveType.Cube, Vector3.zero, new Vector3(0.09f, 0.012f, 0.012f), mats.Lit(new Color(0.2f, 0.2f, 0.2f), 0.4f));
                    break;
                default: // magazine
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.04f, 0), new Vector3(0.025f, 0.1f, 0.035f), mats.Lit(new Color(0.16f, 0.16f, 0.17f), 0.5f, 0.6f));
                    break;
            }
            return root;
        }

        private static GameObject Part(GameObject root, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat, float pitch = 0f)
        {
            var go = GameObject.CreatePrimitive(type);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(pitch, 0, 0);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }
    }
}
