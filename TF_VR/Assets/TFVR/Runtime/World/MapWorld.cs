using System.Collections.Generic;
using System.Linq;
using TFVR.Shared;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;
using UnityEngine;
using UnityEngine.Rendering;

namespace TFVR.Client
{
    /// <summary>
    /// Builds a playable Unity world from a TF_VR map: merged meshes per material (few draw calls for Quest),
    /// convex colliders, team force fields, lights, sky/fog/ambient, and live views for objectives and pickups.
    /// </summary>
    public sealed class MapWorld
    {
        public GameObject Root { get; private set; }
        public MapData Data { get; private set; }
        public CollisionWorld Collision { get; private set; }
        public readonly List<ControlPointView> Points = new List<ControlPointView>();
        public readonly List<FlagView> Flags = new List<FlagView>();
        public readonly List<PickupView> Pickups = new List<PickupView>();
        private readonly List<(Team blocks, Collider collider)> blockers = new List<(Team, Collider)>();

        public static MapWorld Build(MapData data, MaterialLibrary mats)
        {
            var w = new MapWorld { Data = data };
            w.Root = new GameObject("Map " + data.Name);
            mats.SetMapMaterials(data.Materials);
            var solids = MapGeometry.BuildSolids(data);
            w.Collision = new CollisionWorld(solids);
            w.BuildGeometry(solids, mats);
            w.BuildEntities(mats);
            ApplyEnvironment(data.Environment, mats, w.Root.transform);
            return w;
        }

        public void Destroy()
        {
            if (Root != null) Object.Destroy(Root);
            Root = null;
        }

        /// <summary>Enables the force fields that block this team (enemy spawn doors).</summary>
        public void SetLocalTeam(Team team)
        {
            foreach (var (blocks, col) in blockers)
                if (col != null) col.enabled = blocks == team;
        }

        // ------------------------------------------------------------------ geometry

        private void BuildGeometry(List<ConvexSolid> solids, MaterialLibrary mats)
        {
            var geo = new GameObject("Geometry");
            geo.transform.SetParent(Root.transform, false);
            geo.isStatic = true;
            var colliders = new GameObject("Colliders");
            colliders.transform.SetParent(Root.transform, false);
            colliders.isStatic = true;

            // Render: one mesh per (material, tint).
            foreach (var group in solids.GroupBy(s => s.Mat + "|" + s.Tint))
            {
                var first = group.First();
                var mesh = BuildMesh(group, mats.TexScale(first.Mat), group.Key);
                var go = new GameObject("Mesh " + group.Key.TrimEnd('|'));
                go.transform.SetParent(geo.transform, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mats.Get(first.Mat, first.Tint);
                var transparent = mats.IsTransparent(first.Mat);
                mr.shadowCastingMode = transparent ? ShadowCastingMode.Off : ShadowCastingMode.On;
            }

            // Collide: one convex collider per solid.
            for (var i = 0; i < solids.Count; i++)
            {
                var s = solids[i];
                if (!s.Solid) continue;
                var go = new GameObject("Col " + i);
                go.transform.SetParent(colliders.transform, false);
                go.isStatic = s.Blocks == Team.Unassigned;
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = BuildMesh(new[] { s }, 1f, "col");
                mc.convex = true;
                if (s.Blocks != Team.Unassigned)
                {
                    blockers.Add((s.Blocks, mc));
                    mc.enabled = false;
                    go.layer = 2;
                }
            }
        }

        private static Mesh BuildMesh(IEnumerable<ConvexSolid> solids, float texScale, string name)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            foreach (var s in solids)
            {
                for (var f = 0; f < s.Faces.Length; f++)
                {
                    var loop = s.Faces[f];
                    var n = s.Planes[f].n.ToUnity();
                    var ax = Mathf.Abs(n.x);
                    var ay = Mathf.Abs(n.y);
                    var az = Mathf.Abs(n.z);
                    var start = verts.Count;
                    foreach (var idx in loop)
                    {
                        var p = s.Verts[idx].ToUnity();
                        verts.Add(p);
                        normals.Add(n);
                        Vector2 uv;
                        if (ay >= ax && ay >= az) uv = new Vector2(p.x, p.z);
                        else if (ax >= az) uv = new Vector2(p.z, p.y);
                        else uv = new Vector2(p.x, p.y);
                        uvs.Add(uv * texScale);
                    }
                    for (var k = 1; k + 1 < loop.Length; k++)
                    {
                        tris.Add(start);
                        tris.Add(start + k);
                        tris.Add(start + k + 1);
                    }
                }
            }
            var mesh = new Mesh { name = name };
            if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        // ------------------------------------------------------------------ entities

        private void BuildEntities(MaterialLibrary mats)
        {
            var ents = new GameObject("Entities");
            ents.transform.SetParent(Root.transform, false);
            var pointIndex = 0;
            foreach (var e in Data.Entities)
            {
                var pos = e.Pos.ToUnity();
                switch (e.Type)
                {
                    case EntityTypes.ControlPoint:
                        Points.Add(ControlPointView.Create(ents.transform, e, pointIndex++, mats));
                        break;
                    case EntityTypes.Flag:
                        Flags.Add(FlagView.Create(ents.transform, e, mats));
                        break;
                    case EntityTypes.Health:
                    case EntityTypes.Ammo:
                        Pickups.Add(PickupView.Create(ents.transform, e, mats));
                        break;
                    case EntityTypes.CaptureZone:
                    {
                        var size = e.SizeOr(EntityTypes.DefaultCaptureZone).ToUnity();
                        var decal = Primitive(PrimitiveType.Cube, ents.transform, pos + Vector3.up * 0.03f, new Vector3(size.x, 0.02f, size.z), mats.Unlit(WithAlpha(MaterialLibrary.TeamColor(e.Team), 0.25f)));
                        decal.name = "Capture Zone " + Teams.Name(e.Team);
                        break;
                    }
                    case EntityTypes.Resupply:
                    {
                        var strip = Primitive(PrimitiveType.Cube, ents.transform, pos + new Vector3(0, 2.55f, 0), new Vector3(1.6f, 0.08f, 0.08f), mats.Unlit(MaterialLibrary.TeamColor(e.Team)));
                        strip.transform.rotation = Quaternion.Euler(0, e.Yaw, 0);
                        strip.name = "Resupply Light";
                        break;
                    }
                    case EntityTypes.Light:
                    {
                        var go = new GameObject("Light");
                        go.transform.SetParent(ents.transform, false);
                        go.transform.position = pos;
                        var l = go.AddComponent<Light>();
                        l.type = LightType.Point;
                        l.color = MaterialLibrary.Hex(e.Prop("color", "#ffd9a0"));
                        l.range = e.PropFloat("range", 10f);
                        l.intensity = e.PropFloat("intensity", 1.5f);
                        l.shadows = LightShadows.None;
                        l.renderMode = LightRenderMode.Auto;
                        break;
                    }
                }
            }
            // CP views are indexed like the server: by "index" prop (default: order in the file).
            Points.Sort((a, b) => a.SortKey.CompareTo(b.SortKey));
            for (var i = 0; i < Points.Count; i++) Points[i].SetLetter(i);
        }

        public static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        public static GameObject Primitive(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(type);
            if (!keepCollider) Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = mat.renderQueue >= 3000 ? ShadowCastingMode.Off : ShadowCastingMode.On;
            return go;
        }

        // ------------------------------------------------------------------ environment

        public static Light ApplyEnvironment(MapEnvironment env, MaterialLibrary mats, Transform parent)
        {
            ApplyRenderSettings(env, mats);
            var sunGo = new GameObject("Sun");
            sunGo.transform.SetParent(parent, false);
            sunGo.transform.rotation = Quaternion.Euler(env.SunPitch, env.SunYaw, 0);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = MaterialLibrary.Hex(env.SunColor);
            sun.intensity = env.SunIntensity;
            sun.shadows = Application.isMobilePlatform ? LightShadows.None : LightShadows.Soft;
            sun.shadowStrength = 0.75f;
            RenderSettings.sun = sun;
            return sun;
        }

        /// <summary>Sky, ambient light and fog (global state, re-applied whenever the world changes).</summary>
        public static void ApplyRenderSettings(MapEnvironment env, MaterialLibrary mats)
        {
            var sky = Object.Instantiate(mats.SkyboxTemplate);
            sky.SetColor("_SkyTint", MaterialLibrary.Hex(env.SkyTop));
            sky.SetColor("_GroundColor", MaterialLibrary.Hex(env.Ground));
            sky.SetFloat("_AtmosphereThickness", 0.85f);
            sky.SetFloat("_Exposure", 1.15f);
            sky.SetFloat("_SunSize", 0.035f);
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            var ambient = MaterialLibrary.Hex(env.Ambient);
            RenderSettings.ambientSkyColor = Color.Lerp(ambient, MaterialLibrary.Hex(env.SkyTop), 0.35f);
            RenderSettings.ambientEquatorColor = Color.Lerp(ambient, MaterialLibrary.Hex(env.SkyHorizon), 0.4f);
            RenderSettings.ambientGroundColor = Color.Lerp(ambient, MaterialLibrary.Hex(env.Ground), 0.5f) * 0.7f;
            RenderSettings.fog = env.FogDensity > 0;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogColor = MaterialLibrary.Hex(env.FogColor);
            RenderSettings.fogDensity = env.FogDensity;
            DynamicGI.UpdateEnvironment();
        }
    }

    // ---------------------------------------------------------------------- entity views

    public sealed class ControlPointView : MonoBehaviour
    {
        public float SortKey;
        private Renderer ring, beam, progressRing;
        private Material ringMat, beamMat, progressMat;
        private TextMesh label;
        private Transform progress;
        private float pulse;
        public string PointName;

        public static ControlPointView Create(Transform parent, MapEntity e, int order, MaterialLibrary mats)
        {
            var go = new GameObject("Control Point " + e.Prop("name", "?"));
            go.transform.SetParent(parent, false);
            go.transform.position = e.Pos.ToUnity();
            var v = go.AddComponent<ControlPointView>();
            v.PointName = e.Prop("name", "Point");
            v.SortKey = e.PropInt("index", order) * 10000f + order;
            var size = e.SizeOr(EntityTypes.DefaultPointZone).ToUnity();
            var radius = Mathf.Min(size.x, size.z) * 0.5f;

            var plate = MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, go.transform.position + Vector3.up * 0.02f, new Vector3(radius * 1.6f, 0.02f, radius * 1.6f), mats.Get("metal_dark"));
            plate.name = "Plate";
            v.ringMat = mats.NewUnlitInstance(MaterialLibrary.Neutral);
            var ringGo = MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, go.transform.position + Vector3.up * 0.045f, new Vector3(radius * 1.25f, 0.01f, radius * 1.25f), v.ringMat);
            v.ring = ringGo.GetComponent<Renderer>();
            v.progressMat = mats.NewUnlitInstance(Color.white);
            var progressGo = MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, go.transform.position + Vector3.up * 0.05f, new Vector3(0.01f, 0.012f, 0.01f), v.progressMat);
            v.progress = progressGo.transform;
            v.progressRing = progressGo.GetComponent<Renderer>();
            v.beamMat = mats.NewUnlitInstance(new Color(1, 1, 1, 0.18f));
            var beamGo = MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, go.transform.position + Vector3.up * 6f, new Vector3(0.35f, 6f, 0.35f), v.beamMat);
            v.beam = beamGo.GetComponent<Renderer>();
            v.beam.shadowCastingMode = ShadowCastingMode.Off;

            var labelGo = new GameObject("Label");
            labelGo.transform.SetParent(go.transform, false);
            labelGo.transform.localPosition = Vector3.up * 3.4f;
            v.label = labelGo.AddComponent<TextMesh>();
            v.label.text = ((char)('A' + Mathf.Clamp(order, 0, 25))).ToString();
            v.label.characterSize = 0.12f;
            v.label.fontSize = 64;
            v.label.anchor = TextAnchor.MiddleCenter;
            v.label.alignment = TextAlignment.Center;
            v.label.font = UIFactory.Font;
            labelGo.GetComponent<MeshRenderer>().sharedMaterial = UIFactory.Font.material;
            v.SetState(null, 0);
            return v;
        }

        public void SetLetter(int index) { if (label != null) label.text = ((char)('A' + Mathf.Clamp(index, 0, 25))).ToString(); }

        public void SetState(ControlPointState s, float dt)
        {
            var owner = s?.Owner ?? Team.Unassigned;
            var c = MaterialLibrary.TeamColor(owner);
            var locked = s != null && s.LockedForRed && s.LockedForBlue;
            pulse += dt * (s != null && s.Contested ? 10f : 2f);
            var brightness = locked ? 0.45f : 0.85f + Mathf.Sin(pulse) * 0.15f;
            ringMat.SetColor("_BaseColor", c * brightness);
            beamMat.SetColor("_BaseColor", MapWorld.WithAlpha(c, locked ? 0.06f : 0.18f));
            if (label != null) label.color = locked ? new Color(0.6f, 0.6f, 0.6f) : c;
            var p = s != null ? s.Progress : 0f;
            progressRing.enabled = p > 0.001f;
            if (p > 0.001f)
            {
                var r = ring.transform.localScale.x * p;
                progress.localScale = new Vector3(r, 0.012f, r);
                progressMat.SetColor("_BaseColor", MaterialLibrary.TeamColor(s.CappingTeam));
            }
        }

        private void LateUpdate()
        {
            var cam = Camera.main;
            if (label != null && cam != null) label.transform.rotation = Quaternion.LookRotation(label.transform.position - cam.transform.position);
        }
    }

    public sealed class FlagView : MonoBehaviour
    {
        public Team Team;
        private Transform cloth;
        private Vector3 home;
        private float wave;

        public static FlagView Create(Transform parent, MapEntity e, MaterialLibrary mats)
        {
            var go = new GameObject("Flag " + Teams.Name(e.Team));
            go.transform.SetParent(parent, false);
            go.transform.position = e.Pos.ToUnity();
            var v = go.AddComponent<FlagView>();
            v.Team = e.Team;
            v.home = go.transform.position;
            var color = MaterialLibrary.TeamColor(e.Team);
            MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, go.transform.position + Vector3.up * 0.9f, new Vector3(0.05f, 0.9f, 0.05f), mats.Get("metal")).name = "Pole";
            var clothGo = MapWorld.Primitive(PrimitiveType.Cube, go.transform, go.transform.position + new Vector3(0.38f, 1.5f, 0), new Vector3(0.7f, 0.45f, 0.03f), mats.Lit(color, 0.2f));
            v.cloth = clothGo.transform;
            var briefcase = MapWorld.Primitive(PrimitiveType.Cube, go.transform, go.transform.position + Vector3.up * 0.2f, new Vector3(0.5f, 0.35f, 0.15f), mats.Lit(color * 0.7f, 0.4f, 0.2f));
            briefcase.name = "Case";
            var glow = MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, go.transform.position + Vector3.up * 0.02f, new Vector3(1.6f, 0.01f, 1.6f), mats.Unlit(MapWorld.WithAlpha(color, 0.35f)));
            glow.name = "Glow";
            return v;
        }

        public void SetState(FlagState s, Transform carrierAnchor)
        {
            if (s == null) return;
            if (s.Status == FlagStatus.Carried && carrierAnchor != null)
            {
                transform.position = carrierAnchor.position + Vector3.down * 1.3f;
                transform.rotation = carrierAnchor.rotation;
            }
            else
            {
                transform.position = s.Position.ToUnity();
                transform.rotation = Quaternion.identity;
            }
        }

        private void Update()
        {
            wave += Time.deltaTime * 4f;
            if (cloth != null) cloth.localRotation = Quaternion.Euler(0, Mathf.Sin(wave) * 12f, 0);
        }
    }

    public sealed class PickupView : MonoBehaviour
    {
        public bool IsHealth;
        private Transform model;
        private float phase;

        public static PickupView Create(Transform parent, MapEntity e, MaterialLibrary mats)
        {
            var go = new GameObject((e.Type == EntityTypes.Health ? "Health " : "Ammo ") + e.Prop("size", "medium"));
            go.transform.SetParent(parent, false);
            go.transform.position = e.Pos.ToUnity();
            var v = go.AddComponent<PickupView>();
            v.IsHealth = e.Type == EntityTypes.Health;
            v.phase = Random.value * 6f;
            var s = e.Prop("size", "medium") == "small" ? 0.55f : e.Prop("size", "medium") == "large" ? 1.05f : 0.8f;
            var model = new GameObject("Model").transform;
            model.SetParent(go.transform, false);
            model.localPosition = Vector3.up * 0.45f;
            v.model = model;
            if (v.IsHealth)
            {
                MapWorld.Primitive(PrimitiveType.Cube, model, model.position, new Vector3(0.5f, 0.32f, 0.36f) * s, mats.Lit(new Color(0.95f, 0.93f, 0.88f), 0.4f)).name = "Kit";
                var red = mats.Lit(new Color(0.85f, 0.15f, 0.12f), 0.3f);
                MapWorld.Primitive(PrimitiveType.Cube, model, model.position + Vector3.up * 0.165f * s, new Vector3(0.3f, 0.01f, 0.09f) * s, red);
                MapWorld.Primitive(PrimitiveType.Cube, model, model.position + Vector3.up * 0.165f * s, new Vector3(0.09f, 0.01f, 0.3f) * s, red);
            }
            else
            {
                MapWorld.Primitive(PrimitiveType.Cube, model, model.position, new Vector3(0.52f, 0.32f, 0.34f) * s, mats.Lit(new Color(0.33f, 0.38f, 0.22f), 0.3f, 0.2f)).name = "Crate";
                MapWorld.Primitive(PrimitiveType.Cube, model, model.position + Vector3.up * 0.165f * s, new Vector3(0.53f, 0.012f, 0.08f) * s, mats.Lit(new Color(0.9f, 0.75f, 0.2f), 0.3f));
            }
            return v;
        }

        public void SetActive(bool active)
        {
            if (model.gameObject.activeSelf != active) model.gameObject.SetActive(active);
        }

        private void Update()
        {
            phase += Time.deltaTime;
            model.localRotation = Quaternion.Euler(0, phase * 50f, 0);
            model.localPosition = Vector3.up * (0.45f + Mathf.Sin(phase * 2f) * 0.06f);
        }
    }
}
