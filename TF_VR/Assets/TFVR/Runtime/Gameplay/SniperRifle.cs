using TFVR.Shared.Game;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TFVR.Client
{
    /// <summary>
    /// Everything that makes a scoped rifle (WeaponDef.ScopeZoom &gt; 0) feel like a real one, on the local player's gun:
    /// <list type="bullet">
    /// <item><b>A real magnifying scope (VR).</b> A small camera on the gun renders a zoomed picture onto the eyepiece.
    /// Shoulder the rifle and put your eye behind the eyepiece to look through it, like a real scope: the picture only
    /// shows when your eye is lined up and at the right distance (eye relief), and goes dark at the edges otherwise.
    /// Mil-dot crosshair; a charge bar under it fills (red to green) and pings when full.</item>
    /// <item><b>Desktop:</b> hold alt-fire (right mouse) to zoom.</item>
    /// <item><b>Recoil and bolt:</b> the gun kicks up and back on every shot, then the bolt racks with a clack and two
    /// clicks in the hand.</item>
    /// <item><b>Style tracking</b> for kill callouts: was the shot through the scope, a quickscope, mid-air (see MultiKill).</item>
    /// </list>
    /// Every number is in <see cref="Tuning"/>.
    /// </summary>
    public sealed class SniperRifle
    {
        public static class Tuning
        {
            public const float LensView = 30f;       // degrees the eyepiece picture covers; camera FOV = LensView / zoom
            public const float LensSize = 0.044f;    // m across the eyepiece picture
            public const int TextureSize = 640;      // px of the scope picture (square)
            public const float EyeBest = 0.012f;     // m off the scope's axis with a full picture ...
            public const float EyeWorst = 0.032f;    // ... and black from here (the "eye box")
            public const float EyeNear = 0.015f;     // m behind the eyepiece: the picture shows from here ...
            public const float EyeFar = 0.2f;        // ... to here (eye relief), fading out beyond
            public const float ScopedAt = 0.5f;      // picture visibility (0..1) that counts as "looking through the scope"
            public const float QuickscopeWindow = 0.45f; // s: shooting within this long of getting your eye on the scope
            public const float BoltDelay = 0.28f;    // s after a shot before the bolt racks ...
            public const float BoltTime = 0.32f;     // ... how long it takes ...
            public const float BoltTravel = 0.07f;   // ... and how far back it goes (m)
            public const float KickAngle = 8f;       // degrees the gun kicks up on a shot (visual only: aim stays true)
            public const float KickBack = 0.045f;    // m it kicks back
            public const float KickRecover = 9f;     // how fast it settles (per second)
            public const float DesktopZoomSpeed = 12f;
        }

        private readonly GameApp app;
        private readonly WeaponDef def;
        private readonly WeaponModels.Built model;
        private readonly Camera cam;
        private readonly RenderTexture rt;
        private readonly Material lensMat;
        private readonly Transform chargeBar;
        private readonly Material chargeMat;
        private float kick;            // 0..1 recoil, decays
        private float boltStart = -10f;
        private bool boltClicked;
        private bool wasCharged = true;
        // Last shot per rifle, kept across weapon switches (the server's charge doesn't reset when you switch either).
        private static readonly System.Collections.Generic.Dictionary<string, float> LastShots = new System.Collections.Generic.Dictionary<string, float>();
        private float lastShot
        {
            get => LastShots.TryGetValue(def.Id, out var t) ? t : -100f;
            set => LastShots[def.Id] = value;
        }
        private float desktopZoom;     // 0..1
        private float desktopFov = -1f;

        /// <summary>Looking through the scope right now (VR: eye lined up; desktop: zoomed).</summary>
        public bool Scoped { get; private set; }
        /// <summary>When the current look through the scope began.</summary>
        public float ScopedSince { get; private set; }

        public SniperRifle(GameApp app, WeaponDef def, WeaponModels.Built model)
        {
            this.app = app;
            this.def = def;
            this.model = model;
            wasCharged = Charge(Time.time) >= 1f;
            if (!app.Rig.IsXR || model.ScopeEye == null) return;

            rt = new RenderTexture(Tuning.TextureSize, Tuning.TextureSize, 24, RenderTextureFormat.Default) { name = "Scope", antiAliasing = 2 };
            var go = new GameObject("Scope Camera");
            go.transform.SetParent(model.Root.transform, false);
            // Out past the muzzle on the scope's axis, so the gun never shows in its own scope; the picture lines up
            // with the aim ray (parallax of a few cm, like a zeroed real scope).
            go.transform.localPosition = new Vector3(0, WeaponModels.ScopeHeight, 0.9f);
            cam = go.AddComponent<Camera>();
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.targetTexture = rt;
            cam.fieldOfView = Tuning.LensView / Mathf.Max(1f, def.ScopeZoom);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 2000f;
            cam.cullingMask = ~(1 << 5); // no HUD or menus in the scope
            cam.allowHDR = false;
            cam.allowMSAA = true;
            cam.depth = -10;
            cam.enabled = false;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderShadows = false;
            data.renderPostProcessing = false;

            // The eyepiece: the camera picture, then the crosshair and black ring drawn over it.
            lensMat = app.Mats.NewUnlitInstance(Color.black);
            lensMat.SetTexture("_BaseMap", rt);
            Quad("Scope Picture", model.ScopeEye, 0f, lensMat);
            var reticleMat = app.Mats.NewUnlitInstance(new Color(1f, 1f, 1f, 0.99f)); // transparent
            reticleMat.SetTexture("_BaseMap", ReticleTexture());
            reticleMat.renderQueue = 3001;
            Quad("Scope Reticle", model.ScopeEye, -0.0008f, reticleMat);
            if (def.ChargeTime > 0)
            {
                chargeMat = app.Mats.NewUnlitInstance(new Color(1f, 0.3f, 0.2f, 0.99f));
                chargeMat.renderQueue = 3002;
                chargeBar = Quad("Scope Charge", model.ScopeEye, -0.0012f, chargeMat).transform;
            }
        }

        private static GameObject Quad(string name, Transform parent, float z, Material mat)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(q.GetComponent<Collider>());
            q.name = name;
            q.transform.SetParent(parent, false);
            q.transform.localPosition = new Vector3(0, 0, z); // the quad's visible side faces back, toward your eye
            q.transform.localScale = Vector3.one * Tuning.LensSize;
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return q;
        }

        /// <summary>Mil-dot crosshair: fine black lines with thick outer posts, a red centre dot, dots every
        /// "mil", and solid black outside the round lens.</summary>
        private static Texture2D ReticleTexture()
        {
            const int n = 256;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "tfvr_scope_reticle", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var px = new Color32[n * n];
            var c = (n - 1) * 0.5f;
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                float dx = x - c, dy = y - c;
                var r = Mathf.Sqrt(dx * dx + dy * dy) / c;     // 0 centre .. 1 rim
                var a = 0f;
                var col = new Color(0, 0, 0, 0);
                // Outside the lens: black. A soft dark ring just inside it (the tube's shadow).
                if (r > 0.97f) a = 1f;
                else if (r > 0.82f) a = Mathf.SmoothStep(0f, 0.85f, (r - 0.82f) / 0.15f);
                // Crosshair: thin lines near the middle, thick posts toward the edge.
                var ax = Mathf.Abs(dx);
                var ay = Mathf.Abs(dy);
                var thin = 0.7f;
                var thick = 3.2f;
                var onV = (ay < c * 0.97f) && ax < (ay > c * 0.45f ? thick : thin);
                var onH = (ax < c * 0.97f) && ay < (ax > c * 0.45f ? thick : thin);
                if ((onV || onH) && r > 0.035f) a = Mathf.Max(a, 0.95f);
                // Mil dots along both lines.
                for (var i = 1; i <= 4; i++)
                {
                    var d = i * c * 0.1f;
                    if (Mathf.Abs(ax - d) < 1.6f && ay < 1.6f || Mathf.Abs(ay - d) < 1.6f && ax < 1.6f) a = Mathf.Max(a, 1f);
                }
                // Red centre dot.
                if (r < 0.022f) { col = new Color(1f, 0.15f, 0.1f, 1f); a = 1f; }
                col.a = a;
                px[y * n + x] = col;
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        public void Dispose()
        {
            if (cam != null) Object.Destroy(cam.gameObject);
            if (rt != null) { rt.Release(); Object.Destroy(rt); }
            SetDesktopZoom(0f);
        }

        /// <summary>The local player fired: kick, then rack the bolt.</summary>
        public void OnShot()
        {
            lastShot = Time.time;
            kick = 1f;
            boltStart = Time.time + Tuning.BoltDelay;
            boltClicked = false;
            wasCharged = false;
            app.Haptic(1f, 0.12f);
            app.HapticOffHand(0.7f, 0.1f);
        }

        /// <param name="altHeld">Desktop zoom button.</param>
        public void Update(float dt, bool altHeld)
        {
            var now = Time.time;

            // Recoil (visual).
            kick = Mathf.MoveTowards(kick, 0f, Tuning.KickRecover * dt * Mathf.Max(0.15f, kick));
            var k = kick * kick;
            model.Root.transform.localRotation = Quaternion.Euler(-Tuning.KickAngle * k, 0, 0);
            model.Root.transform.localPosition = new Vector3(0, 0, -Tuning.KickBack * k);

            // Bolt: back and forward again, with a clack and a click in the hand at each end.
            if (model.Bolt != null)
            {
                var t = (now - boltStart) / Tuning.BoltTime;
                var travel = t <= 0f || t >= 1f ? 0f : Mathf.Sin(t * Mathf.PI);
                model.Bolt.localPosition = new Vector3(0.03f, 0.02f, -0.1f - Tuning.BoltTravel * travel);
                model.Bolt.localRotation = Quaternion.Euler(0, 0, 70f * Mathf.Clamp01(travel * 3f));
                if (t >= 0f && !boltClicked)
                {
                    boltClicked = true;
                    app.Sounds.Play("bolt", model.Bolt.position, 0.8f);
                    app.Haptic(0.5f, 0.04f);
                }
            }

            // Charge: a ping and a tick in the hand the moment it's full.
            var charge = Charge(now);
            if (def.ChargeTime > 0 && charge >= 1f && !wasCharged)
            {
                wasCharged = true;
                app.Sounds.Play2D("charged", 0.35f);
                app.Haptic(0.3f, 0.03f);
            }

            bool scoped;
            if (app.Rig.IsXR) scoped = UpdateLens(charge);
            else
            {
                desktopZoom = Mathf.MoveTowards(desktopZoom, altHeld ? 1f : 0f, Tuning.DesktopZoomSpeed * dt);
                SetDesktopZoom(desktopZoom);
                scoped = desktopZoom > 0.9f;
            }
            if (scoped && !Scoped) ScopedSince = now;
            Scoped = scoped;
        }

        /// <summary>0..1 charge, the same way the server works it out (time since the last shot past the fire interval).</summary>
        public float Charge(float now) => def.ChargeTime > 0 ? Mathf.Clamp01((now - lastShot - def.FireInterval) / def.ChargeTime) : 1f;

        /// <summary>VR eyepiece: how well an eye lines up with it decides how much of the picture you see.</summary>
        private bool UpdateLens(float charge)
        {
            if (cam == null) return false;
            var head = app.Rig.Head;
            var eyePiece = model.ScopeEye;
            // Try both eyes (about 3.2 cm either side of the head's centre) and use whichever is behind the scope.
            var best = 0f;
            for (var side = -1; side <= 1; side += 2)
            {
                var eye = head.position + head.right * (0.032f * side);
                var local = eyePiece.InverseTransformPoint(eye); // the eye should be behind (negative z), on the axis
                var off = new Vector2(local.x, local.y).magnitude;
                var behind = -local.z;
                var lateral = 1f - Mathf.InverseLerp(Tuning.EyeBest, Tuning.EyeWorst, off);
                var relief = Mathf.InverseLerp(Tuning.EyeNear * 0.5f, Tuning.EyeNear, behind) * (1f - Mathf.InverseLerp(Tuning.EyeFar, Tuning.EyeFar * 1.6f, behind));
                best = Mathf.Max(best, lateral * relief);
            }
            // Render only when someone could see it: saves the GPU the extra camera the rest of the time.
            cam.enabled = best > 0.01f;
            lensMat.color = new Color(best, best, best, 1f);
            if (chargeBar != null)
            {
                chargeBar.localScale = new Vector3(Tuning.LensSize * 0.4f * Mathf.Max(0.02f, charge), Tuning.LensSize * 0.02f, 1f);
                chargeBar.localPosition = new Vector3(0, -Tuning.LensSize * 0.28f, chargeBar.localPosition.z);
                var c = charge >= 1f ? new Color(0.3f, 1f, 0.4f) : Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(1f, 0.85f, 0.2f), charge);
                chargeMat.color = new Color(c.r * best, c.g * best, c.b * best, 0.99f * best);
            }
            return best >= Tuning.ScopedAt;
        }

        private void SetDesktopZoom(float z)
        {
            if (app.Rig.IsXR) return;
            var view = app.Rig.Head.GetComponentInChildren<Camera>();
            if (view == null) view = Camera.main;
            if (view == null) return;
            if (desktopFov < 0) desktopFov = view.fieldOfView;
            view.fieldOfView = Mathf.Lerp(desktopFov, desktopFov / Mathf.Max(1f, def.ScopeZoom), z);
        }
    }
}
