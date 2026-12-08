using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// The Quest 3 controller in your hand while a menu is open, the same size and in the same place as the real one
    /// (67 x 60 x 124 mm), so you can touch the menu with what you feel in your hand. Our own simple shape, built from
    /// measurements. Everything is measured from the grip (the middle of your fist), x to the right, z along the laser,
    /// for the right hand; the left one is its mirror image.
    /// </summary>
    public static class ControllerModel
    {
        /// <summary>What touches the menu: the front edge of the controller. A small dot marks it.</summary>
        public static Vector3 Tip(bool left) => new Vector3(0, 0.034f, 0.075f);

        // The laser starts here as seen from the grip (OpenXR aim pose of this controller), and the handle is tilted
        // this many degrees against the laser.
        private static readonly Vector3 LaserFromGrip = new Vector3(0, 0.03f, 0.095f);
        private const float HandleAngle = 39.4f;

        private struct Ring { public Vector3 Middle; public float HalfX, HalfY; }
        private static Ring R(float x, float y, float z, float halfX, float halfY) => new Ring { Middle = new Vector3(x, y, z), HalfX = halfX, HalfY = halfY };

        // Cuts through the controller, all measured from where the laser starts. Handle: along its own length.
        private static readonly Ring[] Handle =
        {
            R(0.012f, 0.037f, 0.055f, 0.012f, 0.014f), R(0.0125f, 0.037f, 0.07f, 0.015f, 0.019f), R(0.0125f, 0.037f, 0.0855f, 0.0157f, 0.021f),
            R(0.0135f, 0.0365f, 0.1095f, 0.0152f, 0.0203f), R(0.014f, 0.0355f, 0.1215f, 0.0137f, 0.0185f), R(0.0137f, 0.035f, 0.1295f, 0.0115f, 0.015f),
            R(0.0135f, 0.0352f, 0.1345f, 0.0078f, 0.0098f), R(0.0135f, 0.0353f, 0.1375f, 0.0025f, 0.003f),
        };
        // Head: from the round button plate down. x, height, z, half width, half length.
        private static readonly Ring[] Head =
        {
            R(0, 0.0075f, -0.056f, 0.0305f, 0.0305f), R(0, 0.005f, -0.056f, 0.033f, 0.0328f), R(0, -0.002f, -0.0565f, 0.0333f, 0.0328f),
            R(0.002f, -0.01f, -0.0585f, 0.031f, 0.0305f), R(0.005f, -0.018f, -0.0615f, 0.0255f, 0.027f), R(0.008f, -0.026f, -0.065f, 0.018f, 0.021f),
            R(0.0095f, -0.031f, -0.067f, 0.01f, 0.012f),
        };

        public static Transform Build(Transform mount, bool left, MaterialLibrary mats)
        {
            var root = new GameObject("Controller").transform;
            root.SetParent(mount, false);
            var shell = mats.Lit(new Color(0.86f, 0.86f, 0.87f), 0.35f);
            var black = mats.Lit(new Color(0.07f, 0.07f, 0.08f), 0.45f);
            var button = mats.Lit(new Color(0.17f, 0.17f, 0.18f), 0.5f);
            var grey = mats.Lit(new Color(0.62f, 0.62f, 0.64f), 0.4f);

            Loft("Handle", Handle, true, shell);
            Loft("Head", Head, false, shell);
            Part(PrimitiveType.Cylinder, new Vector3(0, 0.0074f, -0.056f), new Vector3(0.0604f, 0.0005f, 0.0604f), black);  // button plate
            Part(PrimitiveType.Cylinder, new Vector3(0.001f, 0.0082f, -0.0645f), new Vector3(0.0102f, 0.001f, 0.0102f), button);  // A / X
            Part(PrimitiveType.Cylinder, new Vector3(-0.009f, 0.0082f, -0.0515f), new Vector3(0.0102f, 0.001f, 0.0102f), button); // B / Y
            Part(PrimitiveType.Cylinder, new Vector3(0.0175f, 0.0078f, -0.0665f), new Vector3(0.009f, 0.0007f, 0.009f), button);  // menu
            Part(PrimitiveType.Cylinder, new Vector3(0.012f, 0.0095f, -0.047f), new Vector3(0.009f, 0.003f, 0.009f), black);      // thumbstick
            Part(PrimitiveType.Cylinder, new Vector3(0.012f, 0.0135f, -0.047f), new Vector3(0.016f, 0.0016f, 0.016f), button);
            Part(PrimitiveType.Sphere, new Vector3(-0.0055f, -0.013f, -0.0385f), new Vector3(0.031f, 0.033f, 0.027f), grey);      // trigger
            Part(PrimitiveType.Sphere, new Vector3(-0.003f, -0.024f, -0.083f), new Vector3(0.012f, 0.022f, 0.028f), grey);        // grip button
            var dot = Part(PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.006f, mats.Unlit(UIFactory.AccentLight));
            dot.localPosition = Tip(left);
            root.gameObject.SetActive(false);
            return root;

            Vector3 Place(Vector3 fromLaser)
            {
                var p = fromLaser + LaserFromGrip;
                return left ? new Vector3(-p.x, p.y, p.z) : p;
            }

            Transform Part(PrimitiveType type, Vector3 at, Vector3 size, Material mat)
            {
                var go = GameObject.CreatePrimitive(type);
                Object.Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(root, false);
                go.transform.localPosition = Place(at);
                go.transform.localScale = size;
                go.GetComponent<Renderer>().sharedMaterial = mat;
                return go.transform;
            }

            // A smooth skin over a row of ovals, closed at both ends.
            void Loft(string name, Ring[] rings, bool handle, Material mat)
            {
                const int around = 28;
                var points = new Vector3[rings.Length * around + 2];
                var along = Quaternion.Euler(-HandleAngle, 0, 0);
                Vector3 At(Ring r, float x, float y) => Place(handle
                    ? along * new Vector3(r.Middle.x + x * r.HalfX, r.Middle.y + y * r.HalfY, -r.Middle.z)
                    : r.Middle + new Vector3(x * r.HalfX, 0, y * r.HalfY));
                for (var i = 0; i < rings.Length; i++)
                    for (var k = 0; k < around; k++)
                    {
                        var a = k * Mathf.PI * 2f / around;
                        points[i * around + k] = At(rings[i], Mathf.Cos(a), Mathf.Sin(a));
                    }
                int first = points.Length - 2, last = points.Length - 1;
                points[first] = At(rings[0], 0, 0);
                points[last] = At(rings[rings.Length - 1], 0, 0);
                var tris = new System.Collections.Generic.List<int>();
                for (var k = 0; k < around; k++)
                {
                    var next = (k + 1) % around;
                    for (var i = 0; i < rings.Length - 1; i++)
                    {
                        int a = i * around + k, b = i * around + next, c = a + around, d = b + around;
                        tris.AddRange(new[] { a, b, c, b, d, c });
                    }
                    var end = (rings.Length - 1) * around;
                    tris.AddRange(new[] { first, next, k, last, end + k, end + next });
                }
                // Facing outwards, whichever way round the ovals run (and mirrored for the left hand).
                var volume = 0f;
                for (var i = 0; i < tris.Count; i += 3) volume += Vector3.Dot(points[tris[i]] - points[first], Vector3.Cross(points[tris[i + 1]] - points[first], points[tris[i + 2]] - points[first]));
                if (volume < 0) tris.Reverse();
                var mesh = new Mesh { name = name, vertices = points, uv = new Vector2[points.Length], triangles = tris.ToArray() };
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                var go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            }
        }
    }
}