using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// VR crosshair for weapons with <c>WeaponDef.Crosshair</c> (the rocket launcher by default): a small "+" placed
    /// where the aim ray meets the world, always facing you and always the same apparent size. Desktop already has a
    /// screen-centre crosshair, so this only shows in VR.
    /// </summary>
    public sealed class AimReticle
    {
        public static class Tuning
        {
            public const float AngularSize = 0.035f; // reticle width as a fraction of its distance (~2 degrees)
            public const float MaxDistance = 200f;   // shown at this distance when the ray hits nothing
            public const float PullBack = 0.08f;     // meters toward you from the surface so walls don't hide it
            public static readonly Color Color = new Color(1f, 1f, 1f, 0.9f);
        }

        private readonly GameApp app;
        private readonly Transform root;

        public AimReticle(GameApp a)
        {
            app = a;
            root = new GameObject("Aim Reticle").transform;
            var mat = app.Mats.NewUnlitInstance(Tuning.Color);
            const float arm = 0.32f, thick = 0.07f, gap = 0.18f;
            void bar(Vector3 pos, Vector3 scale)
            {
                var go = MapWorld.Primitive(PrimitiveType.Cube, root, Vector3.zero, scale, mat);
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
            root.gameObject.SetActive(false);
        }

        /// <summary>Call every frame. <paramref name="show"/> false hides it.</summary>
        public void Update(bool show, Vector3 origin, Vector3 dir, float range)
        {
            show &= app.Rig.IsXR;
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (!show) return;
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

        public void Dispose()
        {
            if (root != null) Object.Destroy(root.gameObject);
        }
    }
}
