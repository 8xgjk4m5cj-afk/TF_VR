using TFVR.Shared;
using TFVR.Shared.Game;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// The visible barrier shield (WeaponDef.Shield): a curved translucent panel with a bright frame, a slice of a
    /// circle around its owner (see <see cref="ShieldWall"/>, the same shape the server tests hits against). It trails
    /// the off hand with the same turret-like smoothing the server uses (<see cref="ShieldAim"/>).
    /// </summary>
    public sealed class ShieldView
    {
        /// <summary>Look of the shield, in one place.</summary>
        public static class Look
        {
            public const float FillAlpha = 0.16f;      // the see-through face, as others see it
            public const float FrameAlpha = 0.8f;      // the bright border
            public const float OwnFillAlpha = 0.07f;   // your own shield is fainter so it doesn't get in your way
            public const float OwnFrameAlpha = 0.45f;
            public const float FrameThickness = 0.045f; // m
            public const int Segments = 24;            // smoothness of the curve
        }

        public readonly GameObject Root;
        private readonly ShieldSpec spec;
        private readonly Mesh fill, frame;
        private readonly Vector3[] fillVerts, frameVerts;
        private ShieldAim aim;
        private float lastRadius = -1, lastHalf = -1, lastHeight = -1;

        public ShieldView(ShieldSpec spec, Color teamColor, MaterialLibrary mats, bool own, Transform parent = null)
        {
            this.spec = spec;
            Root = new GameObject("Barrier Shield");
            if (parent != null) Root.transform.SetParent(parent, false);
            var fillColor = new Color(teamColor.r, teamColor.g, teamColor.b, own ? Look.OwnFillAlpha : Look.FillAlpha);
            var edge = new Color(Mathf.Lerp(teamColor.r, 1f, 0.35f), Mathf.Lerp(teamColor.g, 1f, 0.35f), Mathf.Lerp(teamColor.b, 1f, 0.35f), own ? Look.OwnFrameAlpha : Look.FrameAlpha);
            var n = Look.Segments;
            fill = NewPart("Fill", mats.Unlit(fillColor), (n + 1) * 2, out fillVerts, BuildStrip(n, 0));
            // Frame: top band, bottom band (strips along the curve) and two posts at the ends.
            var frameTris = new System.Collections.Generic.List<int>();
            frameTris.AddRange(BuildStrip(n, 0));
            frameTris.AddRange(BuildStrip(n, (n + 1) * 2));
            frameTris.AddRange(BuildStrip(1, (n + 1) * 4));
            frameTris.AddRange(BuildStrip(1, (n + 1) * 4 + 4));
            frame = NewPart("Frame", mats.Unlit(edge), (n + 1) * 4 + 8, out frameVerts, frameTris.ToArray());
            Root.SetActive(false);
        }

        private Mesh NewPart(string name, Material mat, int vertexCount, out Vector3[] verts, int[] tris)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root.transform, false);
            var mesh = new Mesh { name = "Shield " + name };
            mesh.MarkDynamic();
            verts = new Vector3[vertexCount];
            mesh.vertices = verts;
            mesh.triangles = tris;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return mesh;
        }

        /// <summary>Triangles for a strip of <paramref name="quads"/> quads whose vertices come in (lower, upper) pairs,
        /// both faces (the shield is seen from both sides).</summary>
        private static int[] BuildStrip(int quads, int first)
        {
            var tris = new int[quads * 12];
            for (var i = 0; i < quads; i++)
            {
                int a = first + i * 2, b = a + 1, c = a + 2, d = a + 3, k = i * 12;
                tris[k] = a; tris[k + 1] = b; tris[k + 2] = c; tris[k + 3] = c; tris[k + 4] = b; tris[k + 5] = d;
                tris[k + 6] = a; tris[k + 7] = c; tris[k + 8] = b; tris[k + 9] = c; tris[k + 10] = d; tris[k + 11] = b;
            }
            return tris;
        }

        public bool Visible
        {
            get => Root.activeSelf;
            set
            {
                if (Root.activeSelf == value) return;
                Root.SetActive(value);
                if (value) aim.Valid = false; // snap to the hand when it opens
            }
        }

        /// <summary>Steer and place the shield. <paramref name="offForward"/> is where the off hand points.</summary>
        public void Update(Vector3 feet, Vector3 head, Vector3 offForward, float dt)
        {
            if (!Root.activeSelf) return;
            aim.Step(spec, offForward.ToVec3(), ShieldWall.Lean(feet.ToVec3(), head.ToVec3()), dt);
            var wall = ShieldWall.For(spec, feet.ToVec3(), head.ToVec3(), aim);
            Root.transform.SetPositionAndRotation(wall.Pivot.ToUnity(), Quaternion.Euler(0, aim.Yaw, 0));
            if (Mathf.Abs(wall.Radius - lastRadius) > 1e-3f || Mathf.Abs(wall.HalfAngle - lastHalf) > 1e-4f || Mathf.Abs(wall.Height - lastHeight) > 1e-3f)
                Rebuild(wall);
        }

        private void Rebuild(ShieldWall wall)
        {
            lastRadius = wall.Radius;
            lastHalf = wall.HalfAngle;
            lastHeight = wall.Height;
            var n = Look.Segments;
            var bottom = wall.Bottom - wall.Pivot.y;
            var top = wall.Top - wall.Pivot.y;
            var t = Look.FrameThickness;
            Vector3 At(float angle, float y) => new Vector3(Mathf.Sin(angle) * wall.Radius, y, Mathf.Cos(angle) * wall.Radius);
            for (var i = 0; i <= n; i++)
            {
                var a = Mathf.Lerp(-wall.HalfAngle, wall.HalfAngle, i / (float)n);
                fillVerts[i * 2] = At(a, bottom);
                fillVerts[i * 2 + 1] = At(a, top);
                frameVerts[i * 2] = At(a, top - t * 0.5f);
                frameVerts[i * 2 + 1] = At(a, top + t * 0.5f);
                frameVerts[(n + 1) * 2 + i * 2] = At(a, bottom - t * 0.5f);
                frameVerts[(n + 1) * 2 + i * 2 + 1] = At(a, bottom + t * 0.5f);
            }
            // End posts: thin vertical quads at each edge, as wide as the frame.
            var dA = t / Mathf.Max(0.3f, wall.Radius);
            var p = (n + 1) * 4;
            void Post(int at, float angle)
            {
                frameVerts[at] = At(angle - dA * 0.5f, bottom); frameVerts[at + 1] = At(angle - dA * 0.5f, top);
                frameVerts[at + 2] = At(angle + dA * 0.5f, bottom); frameVerts[at + 3] = At(angle + dA * 0.5f, top);
            }
            Post(p, -wall.HalfAngle);
            Post(p + 4, wall.HalfAngle);
            fill.vertices = fillVerts;
            fill.RecalculateBounds();
            frame.vertices = frameVerts;
            frame.RecalculateBounds();
        }

        public void Destroy()
        {
            if (Root != null) Object.Destroy(Root);
            Object.Destroy(fill);
            Object.Destroy(frame);
        }
    }
}
