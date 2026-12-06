using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// VR crosshair for weapons with <c>WeaponDef.Crosshair</c> (the rocket launcher by default): a small "+" placed
    /// where the aim ray meets the world, always facing you and always the same apparent size. Desktop already has a
    /// screen-centre crosshair, so this only shows in VR. WeaponDef.CrosshairStyle "ring" shows an open circle the
    /// size of the pellet spread instead (shotguns): everything inside the ring can be hit.
    /// </summary>
    public sealed class AimReticle
    {
        public static class Tuning
        {
            public const float AngularSize = 0.035f; // reticle width as a fraction of its distance (~2 degrees)
            public const float MaxDistance = 200f;   // shown at this distance when the ray hits nothing
            public const float PullBack = 0.08f;     // meters toward you from the surface so walls don't hide it
            public static readonly Color Color = new Color(1f, 1f, 1f, 0.9f);
            public const int RingSegments = 28;
            public const float RingThickness = 0.07f;  // same line weight as the "+"
            public const float RingMinRadius = 0.6f;   // in reticle units, so a tight spread still reads as a ring
        }

        private readonly GameApp app;
        private readonly Transform root, cross, ring;
        private float ringRadius = -1f;

        public AimReticle(GameApp a)
        {
            app = a;
            root = new GameObject("Aim Reticle").transform;
            cross = new GameObject("Cross").transform;
            cross.SetParent(root, false);
            ring = new GameObject("Ring").transform;
            ring.SetParent(root, false);
            var mat = app.Mats.NewUnlitInstance(Tuning.Color);
            const float arm = 0.32f, thick = 0.07f, gap = 0.18f;
            void bar(Vector3 pos, Vector3 scale, Transform parent = null)
            {
                var go = MapWorld.Primitive(PrimitiveType.Cube, parent ?? cross, Vector3.zero, scale, mat);
                go.transform.localPosition = pos;
                go.layer = 2; // Ignore Raycast: never blocks shots or other raycasts
                go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var off = gap + arm * 0.5f;
            bar(new Vector3(off, 0, 0), new Vector3(arm, thick, 0.01f));
            bar(new Vector3(-off, 0, 0), new Vector3(arm, thick, 0.01f));
            bar(new Vector3(0, off, 0), new Vector3(thick, arm, 0.01f));
            bar(new Vector3(0, -off, 0), new Vector3(thick, arm, 0.01f));
            bar(Vector3.zero, new Vector3(thick, thick, 0.01f));
            for (var i = 0; i < Tuning.RingSegments; i++) bar(Vector3.zero, Vector3.one, ring);
            bar(Vector3.zero, new Vector3(thick * 0.8f, thick * 0.8f, 0.01f), ring); // centre dot
            root.gameObject.SetActive(false);
        }

        /// <summary>Call every frame. <paramref name="show"/> false hides it.</summary>
        public void Update(bool show, Vector3 origin, Vector3 dir, float range, bool ringStyle = false, float spreadDegrees = 0f)
        {
            show &= app.Rig.IsXR;
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (!show) return;
            if (cross.gameObject.activeSelf == ringStyle) cross.gameObject.SetActive(!ringStyle);
            if (ring.gameObject.activeSelf != ringStyle) ring.gameObject.SetActive(ringStyle);
            if (ringStyle) SetRing(Mathf.Max(Tuning.RingMinRadius, Mathf.Tan(spreadDegrees * Mathf.Deg2Rad) / Tuning.AngularSize));
            var max = Mathf.Min(range > 0 ? range : Tuning.MaxDistance, Tuning.MaxDistance);
            var point = Physics.Raycast(origin, dir, out var hit, max, ~(1 << 2), QueryTriggerInteraction.Ignore)
                ? hit.point - dir * Tuning.PullBack
                : origin + dir * max;
            var eye = app.Rig.Head.position;
            var dist = Mathf.Max(0.3f, Vector3.Distance(eye, point));
            root.position = point;
            root.rotation = Quaternion.LookRotation(point - eye, app.Rig.Head.up);
            root.localScale = Vector3.one * (dist * Tuning.AngularSize);
        }

        /// <summary>Lays the ring segments out on a circle of <paramref name="radius"/> reticle units.</summary>
        private void SetRing(float radius)
        {
            if (Mathf.Abs(radius - ringRadius) < 1e-3f) return;
            ringRadius = radius;
            var n = Tuning.RingSegments;
            var len = 2f * Mathf.PI * radius / n * 0.62f; // dashed: segments cover ~60% of the circle
            for (var i = 0; i < n; i++)
            {
                var a = (i + 0.5f) / n * Mathf.PI * 2f;
                var seg = ring.GetChild(i);
                seg.localPosition = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0);
                seg.localRotation = Quaternion.Euler(0, 0, a * Mathf.Rad2Deg + 90f);
                seg.localScale = new Vector3(len, Tuning.RingThickness, 0.01f);
            }
        }

        public void Dispose()
        {
            if (root != null) Object.Destroy(root.gameObject);
        }
    }
}
