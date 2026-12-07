using TFVR.Shared.Game;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TFVR.Client
{
    /// <summary>
    /// Everything that makes a scoped rifle (WeaponDef.ScopeZoom &gt; 0) feel like a real one, on the local player's gun:
    /// <list type="bullet">
    /// <item><b>A real magnifying scope (VR).</b> A small camera on the gun renders a zoomed picture onto the eyepiece.
    /// Shoulder the rifle and put your eye behind the eyepiece to look through it, like a real scope: a little off the
    /// middle a dark crescent creeps in from the side, far off the picture goes black. Mil-dot crosshair; a charge bar
    /// under it fills (red to green) and pings when full. Scoped shots leave along the crosshair (<see cref="ScopeRay"/>),
    /// so what it covers is what you hit.</item>
    /// <item><b>Desktop:</b> hold alt-fire (right mouse) to zoom.</item>
    /// <item><b>Recoil and bolt:</b> the gun kicks up and back on every shot, then the bolt opens and throws out the empty
    /// case. It holds one round (owner 2026-12-06): the bolt stays open until you load the next, then snaps shut.</item>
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
            public const int TextureSize = 768;      // px of the scope picture (square)
            public const float EyeBest = 0.035f;     // m off the scope's axis before the picture starts to fade ...
            public const float EyeWorst = 0.06f;     // ... and black from here
            public const float ShadowPerMetre = 25f; // how far the dark crescent moves in (lens radii) per m off the axis
            public const float ShadowHole = 1.5f;    // the clear area, in lens radii: 1.5 leaves 2 cm of free movement
            public const float EyeNear = 0.015f;     // m behind the eyepiece: the picture shows from here ...
            public const float EyeFar = 0.35f;       // ... to here, fading out beyond
            public const float ScopedAt = 0.5f;      // picture visibility (0..1) that counts as "looking through the scope"
            public const float QuickscopeWindow = 0.45f; // s: shooting within this long of getting your eye on the scope
            public const float BoltDelay = 0.28f;    // s after a shot before the bolt opens ...
            public const float BoltTime = 0.14f;     // ... how long it takes to open or close ...
            public const float BoltTravel = 0.07f;   // ... and how far back it goes (m)
            public const float CaseTime = 0.9f;      // s the thrown-out empty case flies before it disappears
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
        private readonly Material shadowMat;
        private float kick;            // 0..1 recoil, decays
        private float boltStart = -10f;
        private float boltOpen;        // 0 closed .. 1 all the way back
        private bool boltWantsOpen;
        private GameObject emptyCase;
        private Vector3 caseVelocity;
        private float caseUntil;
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
            // At the front of the scope, so it can't look through a wall the barrel pokes into. The gun itself is on a
            // layer this camera skips, so the barrel never shows in the picture.
            go.transform.localPosition = new Vector3(0, WeaponModels.ScopeHeight, WeaponModels.ScopeFrontZ);
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = GunLayer;
            cam = go.AddComponent<Camera>();
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.targetTexture = rt;
            cam.fieldOfView = Tuning.LensView / Mathf.Max(1f, def.ScopeZoom);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 2000f;
            cam.cullingMask = ~((1 << 5) | (1 << GunLayer)); // no HUD, no menus, not this gun
            cam.allowHDR = false;
            cam.allowMSAA = true;
            cam.depth = -10;
            cam.enabled = false;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderShadows = false;
            data.renderPostProcessing = false;
            data.allowXRRendering = false;

            // The eyepiece, back to front: the camera picture, the crosshair, the charge bar, the shadow.
            lensMat = app.Mats.NewUnlitInstance(Color.black);
            ownMaterials.Add(lensMat);
            lensMat.SetTexture("_BaseMap", rt);
            Pane("Scope Picture", 0f, lensMat, Disc());
            Pane("Scope Reticle", -0.0008f, Overlay(ReticleTexture(), Color.white, 3001), Disc());
            if (def.ChargeTime > 0)
            {
                chargeMat = Overlay(null, new Color(1f, 0.3f, 0.2f), 3002);
                chargeBar = Pane("Scope Charge", -0.0012f, chargeMat, null).transform;
            }
            shadowMat = Overlay(ShadowTexture(), Color.white, 3003);
            shadowMat.SetTextureScale("_BaseMap", Vector2.one / ShadowSpan);
            Pane("Scope Shadow", -0.0016f, shadowMat, Disc());
        }

        private const int GunLayer = 1;         // built-in "TransparentFX" layer, unused elsewhere: this gun, so its own scope camera can skip it
        private const float ShadowSpan = 4f;    // the shadow picture is this many times wider than the lens, so it can slide

        private readonly System.Collections.Generic.List<Material> ownMaterials = new System.Collections.Generic.List<Material>();

        private Material Overlay(Texture texture, Color color, int queue)
        {
            var m = app.Mats.NewUnlitInstance(new Color(color.r, color.g, color.b, 0.98f)); // MaterialLibrary makes it see-through only below 0.99
            if (texture != null) m.SetTexture("_BaseMap", texture);
            m.renderQueue = queue;
            ownMaterials.Add(m);
            return m;
        }

        /// <summary>One layer of the eyepiece: a round pane (or a plain square without <paramref name="mesh"/>) facing your eye.</summary>
        private GameObject Pane(string name, float z, Material mat, Mesh mesh)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(q.GetComponent<Collider>());
            if (mesh != null) q.GetComponent<MeshFilter>().sharedMesh = mesh;
            q.name = name;
            q.layer = GunLayer;
            q.transform.SetParent(model.ScopeEye, false);
            q.transform.localPosition = new Vector3(0, 0, z); // the visible side faces back, toward your eye
            q.transform.localScale = Vector3.one * Tuning.LensSize;
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return q;
        }

        private static Mesh disc;

        /// <summary>A flat circle the size of the quad primitive, facing -Z.</summary>
        private static Mesh Disc()
        {
            if (disc != null) return disc;
            const int n = 48;
            var v = new Vector3[n + 1];
            var uv = new Vector2[n + 1];
            var tri = new int[n * 3];
            uv[n] = new Vector2(0.5f, 0.5f);
            for (var i = 0; i < n; i++)
            {
                var a = -i * Mathf.PI * 2f / n; // clockwise as your eye sees it
                v[i] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 0.5f;
                uv[i] = new Vector2(v[i].x + 0.5f, v[i].y + 0.5f);
                tri[i * 3] = n;
                tri[i * 3 + 1] = i;
                tri[i * 3 + 2] = (i + 1) % n;
            }
            disc = new Mesh { name = "Scope Disc", vertices = v, uv = uv, triangles = tri };
            disc.RecalculateNormals();
            disc.RecalculateBounds();
            return disc;
        }

        private static Texture2D shadowTexture, reticleTexture;

        /// <summary>Black with a soft round hole in the middle: slides across the lens as your eye leaves the middle.</summary>
        private static Texture2D ShadowTexture()
        {
            if (shadowTexture != null) return shadowTexture;
            const int n = 256;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "tfvr_scope_shadow", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            for (var i = 0; i < px.Length; i++)
            {
                var d = new Vector2(i % n + 0.5f - n * 0.5f, i / n + 0.5f - n * 0.5f).magnitude / (n * 0.5f) * ShadowSpan; // in lens radii
                px[i] = new Color32(0, 0, 0, (byte)(255f * Mathf.SmoothStep(0f, 1f, (d - Tuning.ShadowHole) / 0.35f)));
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return shadowTexture = tex;
        }

        /// <summary>VR: where the crosshair points, for shots fired while looking through the scope.</summary>
        public bool ScopeRay(out Vector3 origin, out Vector3 dir)
        {
            origin = cam != null ? cam.transform.position : default;
            dir = cam != null ? cam.transform.forward : default;
            return cam != null && Scoped;
        }

        /// <summary>Mil-dot crosshair: fine black lines with thick outer posts, a red centre dot, dots every
        /// "mil", and solid black outside the round lens.</summary>
        private static Texture2D ReticleTexture()
        {
            if (reticleTexture != null) return reticleTexture;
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
            return reticleTexture = tex;
        }

        public void Dispose()
        {
            foreach (var m in ownMaterials) Object.Destroy(m);
            if (cam != null) Object.Destroy(cam.gameObject);
            if (rt != null) { rt.Release(); Object.Destroy(rt); }
            if (emptyCase != null) Object.Destroy(emptyCase);
            SetDesktopZoom(0f);
        }

        /// <summary>The local player fired: kick, then rack the bolt.</summary>
        public void OnShot()
        {
            lastShot = Time.time;
            kick = 1f;
            boltStart = Time.time + Tuning.BoltDelay;
            wasCharged = false;
            app.Haptic(1f, 0.12f);
            app.HapticOffHand(0.7f, 0.1f);
        }

        /// <param name="altHeld">Desktop zoom button.</param>
        /// <param name="loaded">There is a round in the gun.</param>
        public void Update(float dt, bool altHeld, bool loaded)
        {
            var now = Time.time;

            // Recoil (visual).
            kick = Mathf.MoveTowards(kick, 0f, Tuning.KickRecover * dt * Mathf.Max(0.15f, kick));
            var k = kick * kick;
            model.Root.transform.localRotation = Quaternion.Euler(-Tuning.KickAngle * k, 0, 0);
            model.Root.transform.localPosition = new Vector3(0, 0, -Tuning.KickBack * k);

            // Bolt: opens after a shot and throws out the empty case, stays open while the gun is empty, snaps shut on a
            // new round. A clack and a click in the hand each way.
            if (model.Bolt != null)
            {
                var open = !loaded && now >= boltStart;
                if (open != boltWantsOpen)
                {
                    boltWantsOpen = open;
                    app.Sounds.Play("bolt", model.Bolt.position, 0.8f, open ? 1f : 1.15f);
                    app.Haptic(0.5f, 0.04f);
                    if (open && now - boltStart < 1f) ThrowCase(now);
                }
                boltOpen = Mathf.MoveTowards(boltOpen, open ? 1f : 0f, dt / Tuning.BoltTime);
                model.Bolt.localPosition = new Vector3(0.03f, 0.02f, -0.1f - Tuning.BoltTravel * boltOpen);
                model.Bolt.localRotation = Quaternion.Euler(0, 0, 70f * Mathf.Clamp01(boltOpen * 3f));
            }
            if (emptyCase != null)
            {
                if (now > caseUntil) { Object.Destroy(emptyCase); emptyCase = null; }
                else
                {
                    caseVelocity += Physics.gravity * dt;
                    emptyCase.transform.position += caseVelocity * dt;
                    emptyCase.transform.Rotate(900f * dt, 300f * dt, 0, Space.Self);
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

        private void ThrowCase(float now)
        {
            if (emptyCase != null) Object.Destroy(emptyCase);
            emptyCase = new GameObject("Empty Case");
            WeaponModels.Cartridge(emptyCase, app.Mats, bullet: false);
            var gun = model.Root.transform;
            emptyCase.transform.SetPositionAndRotation(model.LoadPort.position, gun.rotation);
            caseVelocity = gun.right * 1.6f + gun.up * 1.5f - gun.forward * 0.4f + app.Rig.Motor.Velocity;
            caseUntil = now + Tuning.CaseTime;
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
            var bestOff = Vector2.zero;
            for (var side = -1; side <= 1; side += 2)
            {
                var eye = head.position + head.right * (0.032f * side);
                var local = eyePiece.InverseTransformPoint(eye); // the eye should be behind (negative z), on the axis
                var off = new Vector2(local.x, local.y);
                var behind = -local.z;
                var lateral = 1f - Mathf.InverseLerp(Tuning.EyeBest, Tuning.EyeWorst, off.magnitude);
                var relief = Mathf.InverseLerp(Tuning.EyeNear * 0.5f, Tuning.EyeNear, behind) * (1f - Mathf.InverseLerp(Tuning.EyeFar, Tuning.EyeFar * 1.4f, behind));
                if (lateral * relief > best) { best = lateral * relief; bestOff = off; }
            }
            // Like looking down a tube: the clear circle slides the way your eye moved, so moving back re-centres it.
            var shift = bestOff * Tuning.ShadowPerMetre;
            shadowMat.SetTextureOffset("_BaseMap", (Vector2.one * (ShadowSpan - 1f) - shift) * (0.5f / ShadowSpan));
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
