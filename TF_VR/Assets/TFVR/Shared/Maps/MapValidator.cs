using System.Collections.Generic;
using System.Linq;
using TFVR.Shared.Net;

namespace TFVR.Shared.Maps
{
    public sealed class MapIssue
    {
        public bool IsError;
        public string Message;
        public override string ToString() => (IsError ? "ERROR: " : "warning: ") + Message;
    }

    /// <summary>Checks that a map is playable for its game mode. Used by the server and the Level Creator.</summary>
    public static class MapValidator
    {
        public static List<MapIssue> Validate(MapData map)
        {
            var issues = new List<MapIssue>();
            void Error(string m) => issues.Add(new MapIssue { IsError = true, Message = m });
            void Warn(string m) => issues.Add(new MapIssue { IsError = false, Message = m });

            if (map.Brushes.Count == 0) Error("Map has no brushes (nothing to stand on).");
            var spawns = map.EntitiesOfType(EntityTypes.Spawn).ToList();
            var redSpawns = spawns.Count(s => s.Team == Team.Red);
            var blueSpawns = spawns.Count(s => s.Team == Team.Blue);
            var neutral = spawns.Count(s => s.Team == Team.Unassigned);
            if (redSpawns == 0 && neutral == 0) Error("No spawn points for Red (add 'spawn' entities with team red).");
            if (blueSpawns == 0 && neutral == 0) Error("No spawn points for Blue (add 'spawn' entities with team blue).");
            if (redSpawns > 0 && redSpawns < 4) Warn($"Only {redSpawns} Red spawn(s); 6+ recommended so players don't spawn inside each other.");
            if (blueSpawns > 0 && blueSpawns < 4) Warn($"Only {blueSpawns} Blue spawn(s); 6+ recommended.");

            var mode = map.ModeKind;
            var points = map.EntitiesOfType(EntityTypes.ControlPoint).ToList();
            switch (mode)
            {
                case GameModeKind.Koth:
                    if (points.Count != 1) Error($"KOTH needs exactly one control_point (found {points.Count}).");
                    break;
                case GameModeKind.Cp:
                    if (points.Count < 1) Error("CP mode needs at least one control_point.");
                    var indices = points.Select(p => p.PropInt("index", -1)).ToList();
                    if (indices.Any(i => i < 0)) Warn("Some control points have no 'index' prop; they will be ordered by position.");
                    if (indices.Where(i => i >= 0).Distinct().Count() != indices.Count(i => i >= 0)) Error("Duplicate control point indices.");
                    break;
                case GameModeKind.Ctf:
                    var flags = map.EntitiesOfType(EntityTypes.Flag).ToList();
                    if (flags.Count(f => f.Team == Team.Red) != 1 || flags.Count(f => f.Team == Team.Blue) != 1)
                        Error("CTF needs exactly one red and one blue 'flag'.");
                    var zones = map.EntitiesOfType(EntityTypes.CaptureZone).ToList();
                    if (zones.Count(z => z.Team == Team.Red) == 0 || zones.Count(z => z.Team == Team.Blue) == 0)
                        Warn("No capture_zone for one team; the flag home position will be used as the capture zone.");
                    break;
            }

            if (!map.EntitiesOfType(EntityTypes.Resupply).Any()) Warn("No resupply lockers; players can only refill from ammo/health packs.");

            // Spawns must sit on something and not inside walls.
            var world = new CollisionWorld(map);
            foreach (var s in spawns)
            {
                var feet = s.Pos + new Vec3(0, 0.05f, 0);
                if (world.PointInSolid(feet + new Vec3(0, 1f, 0), 0.2f))
                    Error($"Spawn at {s.Pos} is inside solid geometry.");
                else if (float.IsNegativeInfinity(world.GroundHeight(feet + new Vec3(0, 0.5f, 0), 6f)))
                    Warn($"Spawn at {s.Pos} has no floor within 6m below it.");
            }

            var known = new HashSet<string>(EntityTypes.All);
            foreach (var e in map.Entities)
                if (!known.Contains(e.Type)) Warn($"Unknown entity type '{e.Type}' (ignored by the game).");
            return issues;
        }
    }
}
