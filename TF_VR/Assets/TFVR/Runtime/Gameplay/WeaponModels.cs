using TFVR.Shared;
using TFVR.Shared.Game;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>Weapon models assembled from primitives (stand-ins until real art exists). +Z is the barrel direction.</summary>
    public static class WeaponModels
    {
        /// <summary>Rifle scope axis height above the grip, and how far behind the grip the picture sits (m). The picture
        /// floats just behind the eyepiece: inside it, the eyepiece's own end covered it up.</summary>
        public const float ScopeHeight = 0.085f, ScopeEyeZ = -0.207f;
        /// <summary>The front of the scope, where its camera looks out.</summary>
        public const float ScopeFrontZ = 0.15f;

        /// <summary>How far the rocket launcher's tube is moved back (m), so you hold it at the front and rockets leave at your
        /// hand, where they really start (owner 2026-12-08, on trial). 0 = the old launcher, held in the middle.</summary>
        public const float LauncherBack = 0.5f;

        public sealed class Built
        {
            public GameObject Root;
            public Transform Muzzle;
            public Transform Spinner; // minigun barrels
            /// <summary>Rifle scope: the eyepiece (rear lens, +Z looks out of the scope) and the bolt handle.</summary>
            public Transform ScopeEye, Bolt;
            /// <summary>Heal beams with a charge: what fills the glass tank on top. Null on other guns.</summary>
            public Transform Tank;
            /// <summary>Every solid piece of the model (not what gets attached later, like the scope's picture).</summary>
            public Renderer[] Parts;
            public void SetCharge(float charge) { if (Tank != null) Tank.localScale = new Vector3(1, 1, Mathf.Max(0.01f, charge)); }
            /// <summary>Where hands-on reloads go in (shell port, rocket tube ends, grenade drum, magazine well).
            /// A round touching ANY of these loads; LoadPort is the first one.</summary>
            public readonly System.Collections.Generic.List<Transform> LoadPorts = new System.Collections.Generic.List<Transform>();
            public Transform LoadPort => LoadPorts.Count > 0 ? LoadPorts[0] : Muzzle;
        }

        /// <param name="shield">The size of a "hand_shield" (the server blocks with exactly this shape).</param>
        public static Built Build(string model, Color teamColor, MaterialLibrary mats, Transform parent, HandShieldSpec shield = null)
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
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.07f, 0.15f - LauncherBack), new Vector3(0.13f, 0.42f, 0.13f), mats.Lit(new Color(0.33f, 0.37f, 0.28f), 0.3f, 0.2f), 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.07f, 0.57f - LauncherBack), new Vector3(0.15f, 0.02f, 0.15f), team, 90);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.04f, 0.02f), new Vector3(0.04f, 0.12f, 0.05f), dark);
                    b.Muzzle = muzzle(0.6f - LauncherBack, 0.07f);
                    port(0f, 0.07f, -0.28f - LauncherBack); // back of the tube
                    port(0f, 0.07f, 0.58f - LauncherBack);  // front of the tube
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
                case "guardian":
                case "fury":
                {
                    // Heal beams with a charge: a glass tank on top that fills up, and prongs around a glowing core. The
                    // Guardian (protects) is white and gold with a closed crown; the Fury (crits) dark and green with spikes.
                    var fury = model == "fury";
                    var shell = fury ? mats.Lit(new Color(0.24f, 0.25f, 0.28f), 0.55f, 0.5f) : mats.Lit(new Color(0.88f, 0.87f, 0.83f), 0.5f);
                    var accent = fury ? new Color(0.3f, 1f, 0.12f) : new Color(1f, 0.66f, 0.05f);
                    const float tankY = 0.08f, tankBack = -0.045f, tankLength = 0.16f;
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.04f), new Vector3(0.07f, 0.08f, 0.21f), shell);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.04f), new Vector3(0.076f, 0.03f, 0.13f), team);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.08f, -0.02f), new Vector3(0.035f, 0.1f, 0.045f), dark);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0, 0.17f), new Vector3(0.075f, 0.03f, 0.075f), team, 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0, 0.22f), new Vector3(0.05f, 0.03f, 0.05f), metal, 90);
                    Part(root, PrimitiveType.Sphere, new Vector3(0, 0, 0.27f), Vector3.one * 0.045f, mats.Unlit(accent));
                    var prongs = fury ? 3 : 4;
                    for (var i = 0; i < prongs; i++)
                    {
                        var around = Quaternion.Euler(0, 0, 90f + i * 360f / prongs);
                        var prong = Part(root, PrimitiveType.Cube, around * new Vector3(fury ? 0.045f : 0.036f, 0, 0.275f), new Vector3(0.012f, 0.014f, fury ? 0.13f : 0.09f), metal);
                        prong.transform.localRotation = around * Quaternion.Euler(0, fury ? 14f : -8f, 0); // spread open / closing in
                    }
                    foreach (var z in new[] { tankBack, tankBack + tankLength })
                        Part(root, PrimitiveType.Cylinder, new Vector3(0, tankY, z), new Vector3(0.066f, 0.007f, 0.066f), fury ? dark : mats.Lit(new Color(0.85f, 0.66f, 0.25f), 0.7f, 0.8f), 90);
                    b.Tank = new GameObject("Charge").transform;
                    b.Tank.SetParent(root.transform, false);
                    b.Tank.localPosition = new Vector3(0, tankY, tankBack);
                    Part(b.Tank.gameObject, PrimitiveType.Cylinder, new Vector3(0, 0, tankLength * 0.5f), new Vector3(0.046f, tankLength * 0.5f, 0.046f), mats.Unlit(accent), 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, tankY, tankBack + tankLength * 0.5f), new Vector3(0.056f, tankLength * 0.5f, 0.056f), mats.Unlit(new Color(0.75f, 0.88f, 1f, 0.12f)), 90);
                    b.SetCharge(0);
                    b.Muzzle = muzzle(0.33f);
                    break;
                }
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
                {
                    // Bolt-action rifle: stock reaching back toward the shoulder, long barrel with a muzzle brake, and
                    // a big scope whose eyepiece sits behind the grip, where your eye is when you shoulder it.
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.01f, -0.02f), new Vector3(0.05f, 0.08f, 0.42f), wood);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.035f, -0.3f), new Vector3(0.045f, 0.12f, 0.16f), wood); // stock
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.03f, 0.48f), new Vector3(0.026f, 0.3f, 0.026f), dark, 90);
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.03f, 0.8f), new Vector3(0.04f, 0.035f, 0.04f), dark, 90); // muzzle brake
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, ScopeHeight, -0.04f), new Vector3(0.042f, 0.13f, 0.042f), dark, 90); // tube
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, ScopeHeight, 0.11f), new Vector3(0.058f, 0.035f, 0.058f), dark, 90); // objective bell
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, ScopeHeight, ScopeEyeZ + 0.027f), new Vector3(0.05f, 0.025f, 0.05f), dark, 90); // eyepiece (ends 2 mm in front of the picture)
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, ScopeHeight + 0.028f, -0.03f), new Vector3(0.022f, 0.012f, 0.022f), team); // turret
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0.04f, -0.06f), new Vector3(0.012f, 0.04f, 0.012f), dark); // ring mounts
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0.04f, 0.06f), new Vector3(0.012f, 0.04f, 0.012f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(0.024f, 0.026f, -0.03f), new Vector3(0.006f, 0.02f, 0.08f), mats.Lit(new Color(0.03f, 0.03f, 0.03f), 0.1f)); // chamber opening
                    port(0.03f, 0.03f, -0.03f);
                    var bolt = new GameObject("Bolt").transform;
                    bolt.SetParent(root.transform, false);
                    bolt.localPosition = new Vector3(0.03f, 0.02f, -0.1f);
                    Part(bolt.gameObject, PrimitiveType.Cylinder, new Vector3(0.025f, 0, 0), new Vector3(0.012f, 0.025f, 0.012f), metal).transform.localRotation = Quaternion.Euler(0, 0, 90);
                    Part(bolt.gameObject, PrimitiveType.Sphere, new Vector3(0.052f, 0, 0), Vector3.one * 0.022f, metal);
                    b.Bolt = bolt;
                    var eye = new GameObject("Scope Eye").transform;
                    eye.SetParent(root.transform, false);
                    eye.localPosition = new Vector3(0, ScopeHeight, ScopeEyeZ);
                    b.ScopeEye = eye;
                    b.Muzzle = muzzle(0.84f, 0.03f);
                    break;
                }
                case "smg":
                case "pistol":
                    var len = model == "smg" ? 0.2f : 0.14f;
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0.02f, len * 0.5f), new Vector3(0.035f, 0.05f, len), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.04f, 0.0f), new Vector3(0.03f, 0.09f, 0.04f), team);
                    b.Muzzle = muzzle(len + 0.02f, 0.02f);
                    port(0f, -0.1f, 0f); // magazine well under the grip
                    break;
                case "hand_shield":
                {
                    // A blast door cut off its hinges: a steel plate with a thick rim and a team stripe; behind it two
                    // braces and the bar you carry it by. The grip is at the origin, the plate in front of it.
                    var s = shield ?? new HandShieldSpec();
                    float w = s.Width, h = s.Above + s.Below, y = (s.Above - s.Below) * 0.5f, z = s.Forward;
                    const float rim = 0.05f;
                    Part(root, PrimitiveType.Cube, new Vector3(0, y, z), new Vector3(w - rim, h - rim, 0.02f), metal);
                    foreach (var side in new[] { -1f, 1f })
                    {
                        Part(root, PrimitiveType.Cube, new Vector3(side * (w - rim) * 0.5f, y, z), new Vector3(rim, h, 0.045f), dark);
                        Part(root, PrimitiveType.Cube, new Vector3(0, y + side * (h - rim) * 0.5f, z), new Vector3(w - rim * 2f, rim, 0.045f), dark);
                        Part(root, PrimitiveType.Cube, new Vector3(side * w * 0.22f, y, z - 0.02f), new Vector3(0.05f, h - rim * 2f, 0.025f), dark); // braces
                        Part(root, PrimitiveType.Cube, new Vector3(side * 0.09f, 0, z * 0.5f - 0.005f), new Vector3(0.025f, 0.035f, z), dark);       // bar ends
                        for (var i = -1; i <= 1; i++)
                            Part(root, PrimitiveType.Cylinder, new Vector3(side * (w * 0.5f - 0.09f), y + i * (h * 0.5f - 0.1f), z + 0.012f), new Vector3(0.035f, 0.008f, 0.035f), dark, 90); // bolts
                    }
                    Part(root, PrimitiveType.Cube, new Vector3(0, y + h * 0.2f, z + 0.009f), new Vector3(w - rim * 2f, 0.16f, 0.008f), team);
                    Part(root, PrimitiveType.Cube, new Vector3(0, y - h * 0.28f, z + 0.009f), new Vector3(w - rim * 2f, 0.05f, 0.008f), team);
                    Part(root, PrimitiveType.Cube, Vector3.zero, new Vector3(0.2f, 0.03f, 0.03f), metal);            // the bar
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, -0.005f), new Vector3(0.085f, 0.06f, 0.06f), team); // your hand on it
                    b.Muzzle = muzzle(z + 0.02f, y);
                    break;
                }
                default: // melee
                    Part(root, PrimitiveType.Cylinder, new Vector3(0, 0, 0.18f), new Vector3(0.035f, 0.2f, 0.035f), wood, 90);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.42f), new Vector3(0.06f, 0.06f, 0.12f), metal);
                    Part(root, PrimitiveType.Cube, new Vector3(0, 0, 0.02f), new Vector3(0.045f, 0.045f, 0.06f), team);
                    b.Muzzle = muzzle(0.45f);
                    break;
            }
            b.Parts = root.GetComponentsInChildren<Renderer>();
            return b;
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
                case "rifle": // one long cartridge
                    Cartridge(root, mats);
                    break;
                default: // magazine
                    Part(root, PrimitiveType.Cube, new Vector3(0, -0.04f, 0), new Vector3(0.025f, 0.1f, 0.035f), mats.Lit(new Color(0.16f, 0.16f, 0.17f), 0.5f, 0.6f));
                    break;
            }
            return root;
        }

        /// <summary>A rifle round, about 8 cm long, pointing along +Z. Without the bullet it is the empty case.</summary>
        public static void Cartridge(GameObject root, MaterialLibrary mats, bool bullet = true)
        {
            Part(root, PrimitiveType.Cylinder, new Vector3(0, 0, 0f), new Vector3(0.015f, 0.026f, 0.015f), mats.Lit(new Color(0.85f, 0.68f, 0.28f), 0.75f, 0.85f), 90);
            if (bullet) Part(root, PrimitiveType.Capsule, new Vector3(0, 0, 0.032f), new Vector3(0.011f, 0.016f, 0.011f), mats.Lit(new Color(0.75f, 0.4f, 0.25f), 0.7f, 0.8f), 90);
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
