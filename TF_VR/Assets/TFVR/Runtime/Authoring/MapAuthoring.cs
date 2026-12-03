// Level Creator scene components. A map in the editor is a MapRoot with BrushAuthoring / EntityAuthoring children:
// move, rotate and scale them with Unity's normal tools (scale = brush size), then save to tfvr-map JSON.
using System;
using System.Collections.Generic;
using System.Globalization;
using TFVR.Shared;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    [Serializable]
    public sealed class KeyValue
    {
        public string key = "";
        public string value = "";
        public KeyValue() { }
        public KeyValue(string k, string v) { key = k; value = v; }
    }

    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class MapRoot : MonoBehaviour
    {
        public string mapName = "koth_mymap";
        public string title = "My Map";
        public string author = "";
        [TextArea(2, 5)] public string description = "";
        public string mode = "koth";
        public List<KeyValue> settings = new List<KeyValue>();
        [Header("Environment")]
        public Color skyTop = MaterialLibrary.Hex("#4d8fd8");
        public Color skyHorizon = MaterialLibrary.Hex("#e9dcc4");
        public Color ground = MaterialLibrary.Hex("#5e5446");
        public Color sunColor = MaterialLibrary.Hex("#fff1d6");
        [Range(0, 3)] public float sunIntensity = 1.2f;
        [Range(0, 90)] public float sunPitch = 50f;
        [Range(0, 360)] public float sunYaw = 210f;
        public Color ambient = MaterialLibrary.Hex("#8a96a6");
        public Color fogColor = MaterialLibrary.Hex("#d8cfc0");
        [Range(0, 0.05f)] public float fogDensity = 0.004f;
        public List<CustomMaterial> customMaterials = new List<CustomMaterial>();

        [Serializable]
        public sealed class CustomMaterial
        {
            public string id = "custom";
            public Color color = Color.gray;
            public string pattern = "plain";
            public float scale = 0.5f;
            [Range(0, 1)] public float smoothness = 0.15f;
            [Range(0, 1)] public float metallic;
            public float emission;
        }

        private void OnEnable()
        {
            // In Play Mode the game builds the map from JSON instead (exactly what players get), so hide the editable copy.
            if (Application.isPlaying) gameObject.SetActive(false);
        }

        public MapData Export()
        {
            var map = new MapData
            {
                Name = MapData.SanitizeName(mapName), Title = title, Author = author, Description = description, Mode = mode,
                Environment = new MapEnvironment
                {
                    SkyTop = Hex(skyTop), SkyHorizon = Hex(skyHorizon), Ground = Hex(ground), SunColor = Hex(sunColor),
                    SunIntensity = sunIntensity, SunPitch = sunPitch, SunYaw = sunYaw, Ambient = Hex(ambient),
                    FogColor = Hex(fogColor), FogDensity = fogDensity,
                },
            };
            foreach (var kv in settings) if (!string.IsNullOrWhiteSpace(kv.key)) map.Settings[kv.key.Trim()] = kv.value ?? "";
            foreach (var m in customMaterials)
                map.Materials.Add(new MapMaterial { Id = m.id, Color = Hex(m.color), Pattern = m.pattern, Scale = m.scale, Smoothness = m.smoothness, Metallic = m.metallic, Emission = m.emission });
            foreach (var b in GetComponentsInChildren<BrushAuthoring>(true)) if (b.isActiveAndEnabled || !Application.isPlaying) map.Brushes.Add(b.ToBrush());
            foreach (var e in GetComponentsInChildren<EntityAuthoring>(true)) map.Entities.Add(e.ToEntity());
            return map;
        }

        public void Import(MapData map)
        {
            for (var i = transform.childCount - 1; i >= 0; i--) DestroyImmediate(transform.GetChild(i).gameObject);
            mapName = map.Name;
            title = map.Title;
            author = map.Author;
            description = map.Description;
            mode = map.Mode;
            settings.Clear();
            foreach (var kv in map.Settings) settings.Add(new KeyValue(kv.Key, kv.Value));
            var env = map.Environment;
            skyTop = MaterialLibrary.Hex(env.SkyTop); skyHorizon = MaterialLibrary.Hex(env.SkyHorizon); ground = MaterialLibrary.Hex(env.Ground);
            sunColor = MaterialLibrary.Hex(env.SunColor); sunIntensity = env.SunIntensity; sunPitch = env.SunPitch; sunYaw = env.SunYaw;
            ambient = MaterialLibrary.Hex(env.Ambient); fogColor = MaterialLibrary.Hex(env.FogColor); fogDensity = env.FogDensity;
            customMaterials.Clear();
            foreach (var m in map.Materials)
                customMaterials.Add(new CustomMaterial { id = m.Id, color = MaterialLibrary.Hex(m.Color), pattern = m.Pattern, scale = m.Scale, smoothness = m.Smoothness, metallic = m.Metallic, emission = m.Emission });
            var brushes = new GameObject("Brushes").transform;
            brushes.SetParent(transform, false);
            var ents = new GameObject("Entities").transform;
            ents.SetParent(transform, false);
            foreach (var b in map.Brushes) BrushAuthoring.Create(brushes, b);
            foreach (var e in map.Entities) EntityAuthoring.Create(ents, e);
        }

        public static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c).ToLowerInvariant();
    }

    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class BrushAuthoring : MonoBehaviour
    {
        public BrushShape shape = BrushShape.Box;
        public string material = "concrete";
        public bool solid = true;
        [Tooltip("Players of this team are blocked (enemy spawn doors). Unassigned = blocks nobody specially.")]
        public Team blocks = Team.Unassigned;
        [Range(1, 64)] public int steps = 8;
        [Range(3, 48)] public int sides = 16;
        [Tooltip("Optional color override, e.g. #ff8800")]
        public string tint = "";

        [NonSerialized] private string builtKey;
        private static MaterialLibrary editorMaterials;

        public static BrushAuthoring Create(Transform parent, MapBrush b)
        {
            var go = new GameObject(MapBrush.ShapeId(b.Shape) + " " + b.Mat);
            go.transform.SetParent(parent, false);
            go.transform.position = b.Pos.ToUnity();
            go.transform.rotation = Quat.Euler(b.Rot).ToUnity();
            go.transform.localScale = b.Size.ToUnity();
            var a = go.AddComponent<BrushAuthoring>();
            a.shape = b.Shape;
            a.material = b.Mat;
            a.solid = b.Solid;
            a.blocks = b.Blocks;
            a.steps = b.Steps;
            a.sides = b.Sides;
            a.tint = b.Tint;
            a.Rebuild();
            return a;
        }

        public MapBrush ToBrush()
        {
            var t = transform;
            var e = t.eulerAngles;
            return new MapBrush
            {
                Shape = shape, Pos = Round(t.position), Size = Round(Abs(t.lossyScale)),
                Rot = new Vec3(NormAngle(e.x), NormAngle(e.y), NormAngle(e.z)), Mat = material, Solid = solid, Blocks = blocks,
                Steps = steps, Sides = sides, Tint = tint ?? "",
            };
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        private static Vec3 Round(Vector3 v) => new Vec3(R(v.x), R(v.y), R(v.z));
        private static float R(float f) => (float)Math.Round(f, 3);
        private static float NormAngle(float a) { a = (float)Math.Round(a, 2) % 360f; if (a > 180f) a -= 360f; return Math.Abs(a) < 0.005f ? 0 : a; }

        private void OnEnable() => Rebuild();
        private void OnValidate() => builtKey = null;

        private void Update()
        {
            if (Application.isPlaying) return;
            var key = $"{shape}|{steps}|{sides}|{material}|{tint}";
            if (key != builtKey) Rebuild();
        }

        /// <summary>Preview mesh: the brush's unit shape (scaled by the transform), shared geometry code with the game.</summary>
        public void Rebuild()
        {
            builtKey = $"{shape}|{steps}|{sides}|{material}|{tint}";
            var unit = new MapBrush { Shape = shape, Pos = Vec3.Zero, Size = Vec3.One, Rot = Vec3.Zero, Steps = steps, Sides = sides };
            var solids = new List<ConvexSolid>();
            MapGeometry.AppendSolids(unit, 0, solids);
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            foreach (var s in solids)
            for (var f = 0; f < s.Faces.Length; f++)
            {
                var loop = s.Faces[f];
                var n = s.Planes[f].n.ToUnity();
                var start = verts.Count;
                foreach (var i in loop)
                {
                    var p = s.Verts[i].ToUnity();
                    verts.Add(p);
                    normals.Add(n);
                    uvs.Add(Mathf.Abs(n.y) > 0.5f ? new Vector2(p.x, p.z) : Mathf.Abs(n.x) > 0.5f ? new Vector2(p.z, p.y) : new Vector2(p.x, p.y));
                }
                for (var k = 1; k + 1 < loop.Length; k++) { tris.Add(start); tris.Add(start + k); tris.Add(start + k + 1); }
            }
            var mesh = new Mesh { name = "Brush Preview", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = mesh;
            editorMaterials ??= new MaterialLibrary();
            var mr = GetComponent<MeshRenderer>();
            mr.sharedMaterial = editorMaterials.Get(material, string.IsNullOrEmpty(tint) ? null : tint);
        }

        private void OnDrawGizmosSelected()
        {
            if (blocks == Team.Unassigned && solid) return;
            Gizmos.color = blocks != Team.Unassigned ? MaterialLibrary.TeamColor(blocks) : new Color(1, 1, 1, 0.3f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
        }
    }

    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class EntityAuthoring : MonoBehaviour
    {
        public string type = EntityTypes.Spawn;
        public Team team = Team.Unassigned;
        [Tooltip("Trigger volume size for zones (control_point, capture_zone, resupply, spawn_room, hurt). Zero = default.")]
        public Vector3 size = Vector3.zero;
        public List<KeyValue> props = new List<KeyValue>();

        public static EntityAuthoring Create(Transform parent, MapEntity e)
        {
            var go = new GameObject(e.Type + (e.Team != Team.Unassigned ? " " + Teams.Name(e.Team).ToLowerInvariant() : ""));
            go.transform.SetParent(parent, false);
            go.transform.position = e.Pos.ToUnity();
            go.transform.rotation = Quaternion.Euler(0, e.Yaw, 0);
            var a = go.AddComponent<EntityAuthoring>();
            a.type = e.Type;
            a.team = e.Team;
            a.size = e.Size.ToUnity();
            foreach (var kv in e.Props) a.props.Add(new KeyValue(kv.Key, kv.Value));
            return a;
        }

        public MapEntity ToEntity()
        {
            var p = transform.position;
            var e = new MapEntity
            {
                Type = type.Trim().ToLowerInvariant(), Pos = new Vec3((float)Math.Round(p.x, 3), (float)Math.Round(p.y, 3), (float)Math.Round(p.z, 3)),
                Yaw = (float)Math.Round(transform.eulerAngles.y, 1) % 360f, Team = team, Size = size.ToVec3(),
            };
            foreach (var kv in props) if (!string.IsNullOrWhiteSpace(kv.key)) e.Props[kv.key.Trim()] = kv.value ?? "";
            return e;
        }

        public string Prop(string key, string fallback = "")
        {
            foreach (var kv in props) if (kv.key == key) return kv.value;
            return fallback;
        }

        public Vector3 EffectiveSize()
        {
            if (size.x > 0 && size.y > 0 && size.z > 0) return size;
            switch (type)
            {
                case EntityTypes.ControlPoint: return EntityTypes.DefaultPointZone.ToUnity();
                case EntityTypes.CaptureZone: return EntityTypes.DefaultCaptureZone.ToUnity();
                case EntityTypes.Resupply: return EntityTypes.DefaultResupplyZone.ToUnity();
                case EntityTypes.SpawnRoom: return new Vector3(8, 4, 8);
                case EntityTypes.Hurt: return new Vector3(4, 2, 4);
                default: return Vector3.zero;
            }
        }

        private void OnDrawGizmos()
        {
            var c = team == Team.Unassigned ? new Color(1f, 0.85f, 0.3f) : MaterialLibrary.TeamColor(team);
            var p = transform.position;
            Gizmos.color = c;
            switch (type)
            {
                case EntityTypes.Spawn:
                    Gizmos.DrawWireCube(p + Vector3.up * 0.9f, new Vector3(0.6f, 1.8f, 0.6f));
                    Gizmos.DrawLine(p + Vector3.up * 1.6f, p + Vector3.up * 1.6f + transform.forward * 0.8f);
                    break;
                case EntityTypes.Flag:
                    Gizmos.DrawLine(p, p + Vector3.up * 1.8f);
                    Gizmos.DrawCube(p + new Vector3(0.35f, 1.55f, 0), new Vector3(0.7f, 0.45f, 0.03f));
                    break;
                case EntityTypes.Health:
                case EntityTypes.Ammo:
                    Gizmos.color = type == EntityTypes.Health ? new Color(1f, 0.3f, 0.3f) : new Color(0.6f, 0.8f, 0.3f);
                    Gizmos.DrawCube(p + Vector3.up * 0.3f, Vector3.one * 0.4f);
                    break;
                case EntityTypes.Light:
                    Gizmos.color = MaterialLibrary.Hex(Prop("color", "#ffd9a0"));
                    Gizmos.DrawWireSphere(p, 0.25f);
                    Gizmos.color = new Color(Gizmos.color.r, Gizmos.color.g, Gizmos.color.b, 0.15f);
                    float.TryParse(Prop("range", "10"), NumberStyles.Float, CultureInfo.InvariantCulture, out var range);
                    Gizmos.DrawWireSphere(p, Mathf.Max(0.5f, range));
                    break;
                default:
                    var s = EffectiveSize();
                    Gizmos.color = new Color(c.r, c.g, c.b, 0.9f);
                    Gizmos.DrawWireCube(p + Vector3.up * s.y * 0.5f, s);
                    Gizmos.color = new Color(c.r, c.g, c.b, 0.12f);
                    Gizmos.DrawCube(p + Vector3.up * s.y * 0.5f, s);
                    break;
            }
        }
    }
}
