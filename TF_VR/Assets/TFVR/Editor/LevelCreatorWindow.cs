// TF_VR > Level Creator: build maps from brushes (box, ramp, stairs, cylinder) and gameplay entities, mirror one
// team's half to the other, validate, save to tfvr-map JSON, and play-test instantly with bots.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TFVR.Client;
using TFVR.Shared;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TFVR.EditorTools
{
    public sealed class LevelCreatorWindow : EditorWindow
    {
        private static readonly float[] GridSizes = { 0.125f, 0.25f, 0.5f, 1f, 2f };
        private static readonly string[] GridLabels = { "1/8 m", "1/4 m", "1/2 m", "1 m", "2 m" };
        private static readonly string[] Modes = { "koth", "cp", "ctf", "tdm" };
        private int gridIndex = 2;
        private int materialIndex;
        private int playtestBots = 4;
        private Vector2 scroll;
        private List<MapIssue> issues = new List<MapIssue>();
        private string lastSavedPath = "";

        private static string MapsAssetDir => "Assets/TFVR/Resources/Maps";
        private float Grid => GridSizes[gridIndex];

        [MenuItem("TF_VR/Level Creator", priority = 10)]
        public static void Open()
        {
            var w = GetWindow<LevelCreatorWindow>("Level Creator");
            w.minSize = new Vector2(340, 520);
        }

        private static MapRoot FindRoot() => Object.FindAnyObjectByType<MapRoot>(FindObjectsInactive.Include);

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.Space(4);
            var root = FindRoot();
            DrawFileSection(root);
            if (root == null)
            {
                EditorGUILayout.HelpBox("No map in the open scene. Create a new one or open an existing map JSON.", MessageType.Info);
                EditorGUILayout.EndScrollView();
                return;
            }
            DrawMapSection(root);
            DrawBrushSection(root);
            DrawEntitySection(root);
            DrawToolsSection(root);
            DrawValidation();
            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ file

        private void DrawFileSection(MapRoot root)
        {
            EditorGUILayout.LabelField("Map file", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("New map")) NewMap();
                if (GUILayout.Button("Open map...")) OpenMapDialog();
            }
            if (root == null) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Save (built into game)")) Save(root, Path.Combine(MapsAssetDir, MapData.SanitizeName(root.mapName) + ".json"));
                if (GUILayout.Button("Save as...")) SaveAs(root);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                playtestBots = EditorGUILayout.IntSlider("Bots", playtestBots, 0, 12);
            }
            var play = GUI.backgroundColor;
            GUI.backgroundColor = new Color(1f, 0.7f, 0.35f);
            if (GUILayout.Button("▶  Play-test this map", GUILayout.Height(32))) Playtest(root);
            GUI.backgroundColor = play;
            if (!string.IsNullOrEmpty(lastSavedPath)) EditorGUILayout.LabelField("Last saved: " + lastSavedPath, EditorStyles.miniLabel);
        }

        private void NewMap()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AddEditorLight();
            var go = new GameObject("Map (TF_VR)");
            var root = go.AddComponent<MapRoot>();
            var starter = new MapData { Name = "koth_mymap", Title = "My Map", Mode = "koth" };
            starter.Settings["koth_timer"] = "180";
            starter.AddBox(new Vec3(0, -0.5f, 0), new Vec3(40, 1, 80), "grass");
            starter.AddBox(new Vec3(0, 0.5f, 0), new Vec3(10, 1, 10), "concrete");
            starter.AddEntity(EntityTypes.ControlPoint, new Vec3(0, 1, 0)).Props["name"] = "the Point";
            for (var i = 0; i < 6; i++)
            {
                starter.AddEntity(EntityTypes.Spawn, new Vec3(-5 + i * 2, 0, -34), Team.Red, 0);
                starter.AddEntity(EntityTypes.Spawn, new Vec3(-5 + i * 2, 0, 34), Team.Blue, 180);
            }
            starter.AddEntity(EntityTypes.Resupply, new Vec3(0, 0, -37), Team.Red);
            starter.AddEntity(EntityTypes.Resupply, new Vec3(0, 0, 37), Team.Blue, 180);
            root.Import(starter);
            Selection.activeGameObject = go;
            SceneView.lastActiveSceneView?.Frame(new Bounds(Vector3.zero, new Vector3(40, 10, 80)), false);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static void AddEditorLight()
        {
            var light = new GameObject("Editor Light (not exported)");
            var l = light.AddComponent<Light>();
            l.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50, 210, 0);
        }

        private void OpenMapDialog()
        {
            var dir = Directory.Exists(MapsAssetDir) ? MapsAssetDir : Application.dataPath;
            var path = EditorUtility.OpenFilePanel("Open TF_VR map", dir, "json");
            if (string.IsNullOrEmpty(path)) return;
            OpenMap(path);
        }

        public static void OpenMap(string path)
        {
            MapData data;
            try { data = MapData.FromJson(File.ReadAllText(path)); }
            catch (System.Exception e) { EditorUtility.DisplayDialog("Open map", "Could not read map: " + e.Message, "OK"); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AddEditorLight();
            var go = new GameObject("Map (TF_VR)");
            go.AddComponent<MapRoot>().Import(data);
            Selection.activeGameObject = go;
        }

        private void SaveAs(MapRoot root)
        {
            var path = EditorUtility.SaveFilePanel("Save TF_VR map", MapsAssetDir, MapData.SanitizeName(root.mapName), "json");
            if (!string.IsNullOrEmpty(path)) Save(root, path);
        }

        private bool Save(MapRoot root, string path)
        {
            var data = root.Export();
            issues = MapValidator.Validate(data);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, data.ToJson(true) + "\n", new UTF8Encoding(false));
            // Also drop a copy in the player's maps folder so Create Server and the play-test can load it.
            File.WriteAllText(Path.Combine(ClientPaths.MapsDir, data.Name + ".json"), data.ToJson(true) + "\n", new UTF8Encoding(false));
            lastSavedPath = path;
            AssetDatabase.Refresh();
            Debug.Log($"TF_VR: saved {data.Name} ({data.Brushes.Count} brushes, {data.Entities.Count} entities) to {path}" +
                      (issues.Count > 0 ? $" with {issues.Count} validation note(s)" : ""));
            return !issues.Any(i => i.IsError);
        }

        private void Playtest(MapRoot root)
        {
            var path = Path.Combine(MapsAssetDir, MapData.SanitizeName(root.mapName) + ".json");
            if (!Save(root, path))
            {
                if (!EditorUtility.DisplayDialog("Play-test", "The map has validation errors (see the Level Creator window). Play anyway?", "Play anyway", "Cancel")) return;
            }
            SessionState.SetString("TFVR.PlaytestMap", MapData.SanitizeName(root.mapName));
            SessionState.SetInt("TFVR.PlaytestBots", playtestBots);
            EditorApplication.isPlaying = true;
        }

        // ------------------------------------------------------------------ map settings

        private void DrawMapSection(MapRoot root)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Map", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var name = EditorGUILayout.TextField("Name (file)", root.mapName);
            var title = EditorGUILayout.TextField("Title", root.title);
            var modeIdx = Mathf.Max(0, System.Array.IndexOf(Modes, root.mode));
            modeIdx = EditorGUILayout.Popup("Game mode", modeIdx, new[] { "King of the Hill", "Control Points", "Capture the Flag", "Team Deathmatch" });
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(root, "Edit map");
                root.mapName = MapData.SanitizeName(name);
                root.title = title;
                root.mode = Modes[modeIdx];
                EditorUtility.SetDirty(root);
            }
            EditorGUILayout.HelpBox("Name prefix sets the default mode like Source maps: koth_, cp_, ctf_, tdm_. Select the map root object for sky, sun, fog and settings.", MessageType.None);
            if (GUILayout.Button("Select map root (environment & settings)")) Selection.activeGameObject = root.gameObject;
        }

        // ------------------------------------------------------------------ brushes

        private void DrawBrushSection(MapRoot root)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Brushes (geometry)", EditorStyles.boldLabel);
            var mats = MaterialLibrary.Palette.Keys.OrderBy(k => k).ToArray();
            materialIndex = Mathf.Clamp(materialIndex, 0, mats.Length - 1);
            materialIndex = EditorGUILayout.Popup("Material", materialIndex, mats);
            gridIndex = EditorGUILayout.Popup("Grid", gridIndex, GridLabels);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Box")) AddBrush(root, BrushShape.Box, new Vector3(2, 1, 2), mats[materialIndex]);
                if (GUILayout.Button("Ramp")) AddBrush(root, BrushShape.Wedge, new Vector3(2, 1, 3), mats[materialIndex]);
                if (GUILayout.Button("Stairs")) AddBrush(root, BrushShape.Stairs, new Vector3(2, 2, 3), mats[materialIndex]);
                if (GUILayout.Button("Cylinder")) AddBrush(root, BrushShape.Cylinder, new Vector3(1, 3, 1), mats[materialIndex]);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Wall 4m")) AddBrush(root, BrushShape.Box, new Vector3(4, 3, 0.4f), mats[materialIndex]);
                if (GUILayout.Button("Floor 8x8")) AddBrush(root, BrushShape.Box, new Vector3(8, 0.5f, 8), mats[materialIndex]);
                if (GUILayout.Button("Crate")) AddBrush(root, BrushShape.Box, new Vector3(1.2f, 1.2f, 1.2f), "wood");
            }
            var selected = Selection.gameObjects.Select(g => g.GetComponent<BrushAuthoring>()).Where(b => b != null).ToList();
            if (selected.Count > 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button($"Apply material to {selected.Count} selected"))
                    {
                        Undo.RecordObjects(selected.ToArray(), "Set material");
                        foreach (var b in selected) { b.material = mats[materialIndex]; b.Rebuild(); EditorUtility.SetDirty(b); }
                    }
                }
            }
            EditorGUILayout.HelpBox("Move / rotate / scale brushes with the normal tools - a brush's scale IS its size in meters. Ramps rise toward their blue (+Z) arrow.", MessageType.None);
        }

        private void AddBrush(MapRoot root, BrushShape shape, Vector3 size, string material)
        {
            var parent = Folder(root, "Brushes");
            var pos = Snap(PivotPoint() + Vector3.up * size.y * 0.5f);
            var b = BrushAuthoring.Create(parent, new MapBrush { Shape = shape, Pos = pos.ToVec3(), Size = size.ToVec3(), Mat = material });
            Undo.RegisterCreatedObjectUndo(b.gameObject, "Add brush");
            Selection.activeGameObject = b.gameObject;
        }

        // ------------------------------------------------------------------ entities

        private void DrawEntitySection(MapRoot root)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Gameplay entities", EditorStyles.boldLabel);
            Row(("Red spawn", () => AddEntity(root, EntityTypes.Spawn, Team.Red)), ("Blue spawn", () => AddEntity(root, EntityTypes.Spawn, Team.Blue)));
            Row(("Control point", () => AddEntity(root, EntityTypes.ControlPoint, Team.Unassigned, ("name", "Point"), ("index", NextPointIndex(root).ToString()))),
                ("Hurt zone", () => AddEntity(root, EntityTypes.Hurt, Team.Unassigned, ("damage", "1000"))));
            Row(("Red flag", () => AddEntity(root, EntityTypes.Flag, Team.Red)), ("Blue flag", () => AddEntity(root, EntityTypes.Flag, Team.Blue)));
            Row(("Red capture zone", () => AddEntity(root, EntityTypes.CaptureZone, Team.Red)), ("Blue capture zone", () => AddEntity(root, EntityTypes.CaptureZone, Team.Blue)));
            Row(("Health S", () => AddEntity(root, EntityTypes.Health, Team.Unassigned, ("size", "small"))),
                ("Health M", () => AddEntity(root, EntityTypes.Health, Team.Unassigned, ("size", "medium"))),
                ("Health L", () => AddEntity(root, EntityTypes.Health, Team.Unassigned, ("size", "large"))));
            Row(("Ammo S", () => AddEntity(root, EntityTypes.Ammo, Team.Unassigned, ("size", "small"))),
                ("Ammo M", () => AddEntity(root, EntityTypes.Ammo, Team.Unassigned, ("size", "medium"))),
                ("Ammo L", () => AddEntity(root, EntityTypes.Ammo, Team.Unassigned, ("size", "large"))));
            Row(("Red resupply", () => AddEntity(root, EntityTypes.Resupply, Team.Red)), ("Blue resupply", () => AddEntity(root, EntityTypes.Resupply, Team.Blue)));
            Row(("Red spawn room", () => AddEntity(root, EntityTypes.SpawnRoom, Team.Red)), ("Blue spawn room", () => AddEntity(root, EntityTypes.SpawnRoom, Team.Blue)));
            Row(("Light", () => AddEntity(root, EntityTypes.Light, Team.Unassigned, ("color", "#ffd9a0"), ("range", "10"), ("intensity", "1.5"))));
            EditorGUILayout.HelpBox("Select an entity to edit its team, size (trigger volume) and props in the Inspector. Spawn facing = the object's Z axis.", MessageType.None);
        }

        private static void Row(params (string label, System.Action action)[] buttons)
        {
            using (new EditorGUILayout.HorizontalScope())
                foreach (var (label, action) in buttons)
                    if (GUILayout.Button(label)) action();
        }

        private static int NextPointIndex(MapRoot root) => root.GetComponentsInChildren<EntityAuthoring>(true).Count(e => e.type == EntityTypes.ControlPoint);

        private void AddEntity(MapRoot root, string type, Team team, params (string key, string value)[] props)
        {
            var parent = Folder(root, "Entities");
            var e = new MapEntity { Type = type, Team = team, Pos = Snap(PivotPoint()).ToVec3(), Yaw = team == Team.Blue ? 180 : 0 };
            foreach (var (k, v) in props) e.Props[k] = v;
            var a = EntityAuthoring.Create(parent, e);
            Undo.RegisterCreatedObjectUndo(a.gameObject, "Add entity");
            Selection.activeGameObject = a.gameObject;
        }

        // ------------------------------------------------------------------ tools

        private void DrawToolsSection(MapRoot root)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Tools", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Snap selection to grid")) SnapSelection();
                if (GUILayout.Button("Mirror selection to other team")) MirrorSelection(root);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Validate")) issues = MapValidator.Validate(root.Export());
                if (GUILayout.Button("Copy all built-in maps to Server")) BuildTools.CopyMapsToServer();
            }
            EditorGUILayout.HelpBox("Mirror: builds the other half of a symmetric map. It reflects across Z = 0, swaps red/blue teams, team materials (red_* <-> blue_*), door blockers and spawn facing.", MessageType.None);
        }

        private void SnapSelection()
        {
            foreach (var go in Selection.gameObjects)
            {
                Undo.RecordObject(go.transform, "Snap to grid");
                go.transform.position = Snap(go.transform.position);
                if (go.GetComponent<BrushAuthoring>() != null)
                {
                    var s = go.transform.localScale;
                    go.transform.localScale = new Vector3(Mathf.Max(Grid, Mathf.Round(s.x / Grid) * Grid), Mathf.Max(Grid, Mathf.Round(s.y / Grid) * Grid), Mathf.Max(Grid, Mathf.Round(s.z / Grid) * Grid));
                }
            }
        }

        private static void MirrorSelection(MapRoot root)
        {
            var created = new List<GameObject>();
            foreach (var go in Selection.gameObjects)
            {
                var brush = go.GetComponent<BrushAuthoring>();
                var ent = go.GetComponent<EntityAuthoring>();
                if (brush == null && ent == null) continue;
                var copy = Object.Instantiate(go, go.transform.parent);
                copy.name = SwapTeams(go.name);
                var p = go.transform.position;
                copy.transform.position = new Vector3(p.x, p.y, -p.z);
                // Reflection across Z: q' = mirror(q) * yaw(180) keeps left/right-symmetric shapes correct.
                var q = go.transform.rotation;
                copy.transform.rotation = new Quaternion(-q.x, -q.y, q.z, q.w) * Quaternion.Euler(0, 180, 0);
                if (brush != null)
                {
                    var b = copy.GetComponent<BrushAuthoring>();
                    b.material = SwapTeams(b.material);
                    b.blocks = Teams.Enemy(b.blocks) == Team.Unassigned ? b.blocks : Teams.Enemy(b.blocks);
                    b.Rebuild();
                }
                if (ent != null)
                {
                    var e = copy.GetComponent<EntityAuthoring>();
                    if (Teams.IsPlaying(e.team)) e.team = Teams.Enemy(e.team);
                    foreach (var kv in e.props) if (kv.key == "owner") kv.value = SwapTeams(kv.value);
                }
                Undo.RegisterCreatedObjectUndo(copy, "Mirror");
                created.Add(copy);
            }
            if (created.Count > 0) Selection.objects = created.ToArray();
        }

        private static string SwapTeams(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace("red", "\u0001").Replace("blue", "red").Replace("\u0001", "blue")
                    .Replace("Red", "\u0002").Replace("Blue", "Red").Replace("\u0002", "Blue");
        }

        // ------------------------------------------------------------------ validation

        private void DrawValidation()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField($"Validation ({issues.Count})", EditorStyles.boldLabel);
            if (issues.Count == 0) EditorGUILayout.LabelField("No issues found (press Validate or Save).", EditorStyles.miniLabel);
            foreach (var i in issues) EditorGUILayout.HelpBox(i.Message, i.IsError ? MessageType.Error : MessageType.Warning);
        }

        // ------------------------------------------------------------------ helpers

        private Vector3 Snap(Vector3 v) => new Vector3(Mathf.Round(v.x / Grid) * Grid, Mathf.Round(v.y / Grid) * Grid, Mathf.Round(v.z / Grid) * Grid);

        private static Vector3 PivotPoint()
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return Vector3.zero;
            var p = sv.pivot;
            // Drop onto whatever is below the pivot (so new things land on the floor).
            if (Physics.Raycast(p + Vector3.up * 50f, Vector3.down, out var hit, 200f)) p.y = hit.point.y;
            else p.y = Mathf.Max(0, p.y);
            return p;
        }

        private static Transform Folder(MapRoot root, string name)
        {
            var t = root.transform.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            Undo.RegisterCreatedObjectUndo(go, "Create folder");
            return go.transform;
        }
    }

    [CustomEditor(typeof(EntityAuthoring))]
    public sealed class EntityAuthoringEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var e = (EntityAuthoring)target;
            var idx = Mathf.Max(0, System.Array.IndexOf(EntityTypes.All, e.type));
            EditorGUI.BeginChangeCheck();
            idx = EditorGUILayout.Popup("Type", idx, EntityTypes.All);
            if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(e, "Entity type"); e.type = EntityTypes.All[idx]; }
            DrawPropertiesExcluding(serializedObject, "m_Script", "type");
            serializedObject.ApplyModifiedProperties();
            string help;
            switch (e.type)
            {
                case EntityTypes.ControlPoint: help = "props: name, index (capture order), owner (red/blue/none), captime (seconds). Size = capture zone."; break;
                case EntityTypes.Health: case EntityTypes.Ammo: help = "props: size = small | medium | large"; break;
                case EntityTypes.Light: help = "props: color (#rrggbb), range (m), intensity"; break;
                case EntityTypes.Hurt: help = "props: damage per second (1000 or more = instant kill, e.g. pits)"; break;
                case EntityTypes.SpawnRoom: help = "Inside your own spawn room a class change respawns you instantly."; break;
                case EntityTypes.CaptureZone: help = "CTF: bring the enemy flag here to score (team = the team that scores here)."; break;
                default: help = ""; break;
            }
            if (help.Length > 0) EditorGUILayout.HelpBox(help, MessageType.None);
        }
    }
}
