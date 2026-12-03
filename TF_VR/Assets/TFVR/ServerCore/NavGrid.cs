// Automatic navigation grid for bots, generated from a map's collision geometry (no hand-placed waypoints needed).
// Every 1m column is scanned top-down for standable surfaces (so roofs and floors under them are separate nodes);
// neighbouring nodes are linked when a player could walk, climb stairs, hop up or drop down between them.
// Links remember which team a spawn-door blocker stops. A* finds routes.
using System;
using System.Collections.Generic;
using TFVR.Shared;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed class NavGrid
    {
        public struct Link
        {
            public int To;
            public byte BlockedMask; // bit 1 = blocked for Red, bit 2 = blocked for Blue
            public float Cost;
        }

        public sealed class Node
        {
            public Vec3 Pos;
            public int Col;
            public readonly List<Link> Links = new List<Link>(8);
        }

        public const float Cell = 1f;
        private const float MaxStepUp = 0.8f;
        private const float MaxDrop = 3.5f;
        private const float Headroom = 1.7f;

        public readonly List<Node> Nodes = new List<Node>();
        private readonly List<int>[] columns;
        private readonly float originX, originZ;
        private readonly int width, depth;

        private NavGrid(float ox, float oz, int w, int d)
        {
            originX = ox;
            originZ = oz;
            width = w;
            depth = d;
            columns = new List<int>[w * d];
        }

        public int NodeCount => Nodes.Count;

        public static NavGrid Build(CollisionWorld world, IList<ZoneBox> avoid)
        {
            var min = world.Min;
            var max = world.Max;
            var w = Math.Max(1, (int)Math.Ceiling((max.x - min.x) / Cell) + 1);
            var d = Math.Max(1, (int)Math.Ceiling((max.z - min.z) / Cell) + 1);
            if ((long)w * d > 250_000) { w = Math.Min(w, 500); d = Math.Min(d, 500); }
            var grid = new NavGrid(min.x, min.z, w, d);
            var top = max.y + 2f;

            for (var ix = 0; ix < w; ix++)
            for (var iz = 0; iz < d; iz++)
            {
                var x = min.x + ix * Cell;
                var z = min.z + iz * Cell;
                var y = top;
                for (var layer = 0; layer < 6; layer++)
                {
                    var start = new Vec3(x, y, z);
                    if (!world.Trace(start, Vec3.Down, y - min.y + 1f, out var hit, 0f, TraceMask.Shots) || hit.StartSolid) break;
                    var surface = hit.Point;
                    if (hit.Normal.y > 0.6f && Standable(world, surface) && !InAny(avoid, surface))
                    {
                        var col = ix + iz * w;
                        (grid.columns[col] ??= new List<int>(2)).Add(grid.Nodes.Count);
                        grid.Nodes.Add(new Node { Pos = surface, Col = col });
                    }
                    // Continue below this surface: step down through the solid until we're in free space again.
                    var probe = surface.y - 0.05f;
                    var guard = 0;
                    while (guard++ < 80 && world.PointInSolid(new Vec3(x, probe, z), 0f)) probe -= 0.25f;
                    if (probe < min.y - 0.5f) break;
                    y = probe;
                }
            }

            for (var i = 0; i < grid.Nodes.Count; i++) grid.LinkNode(world, i);
            return grid;
        }

        private static bool Standable(CollisionWorld world, Vec3 p)
        {
            for (var h = 0.35f; h <= Headroom; h += 0.45f)
                if (world.PointInSolid(p + new Vec3(0, h, 0), 0.22f)) return false;
            return true;
        }

        private static bool InAny(IList<ZoneBox> zones, Vec3 p)
        {
            foreach (var z in zones) if (z.Contains(p)) return true;
            return false;
        }

        private void LinkNode(CollisionWorld world, int index)
        {
            var a = Nodes[index];
            var ix = a.Col % width;
            var iz = a.Col / width;
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dz == 0) continue;
                var nx = ix + dx;
                var nz = iz + dz;
                if (nx < 0 || nz < 0 || nx >= width || nz >= depth) continue;
                var list = columns[nx + nz * width];
                if (list == null) continue;
                foreach (var j in list)
                {
                    var b = Nodes[j];
                    var rise = b.Pos.y - a.Pos.y;
                    if (rise > MaxStepUp || rise < -MaxDrop) continue;
                    // Clear path between the two at a height above any step in between.
                    var hFrom = Math.Max(a.Pos.y, b.Pos.y) + 0.9f;
                    var from = new Vec3(a.Pos.x, hFrom, a.Pos.z);
                    var to = new Vec3(b.Pos.x, hFrom, b.Pos.z);
                    var delta = to - from;
                    var len = delta.Length;
                    var dir = delta / len;
                    if (world.Trace(from, dir, len, out _, 0.2f, TraceMask.Shots)) continue;
                    // Dropping down: the lower node must also be reachable at its own chest height (no ledge lip).
                    if (rise < -0.5f)
                    {
                        var low = new Vec3(a.Pos.x, b.Pos.y + 0.9f, a.Pos.z);
                        if (world.Trace(low, dir, len, out _, 0.15f, TraceMask.Shots) && rise > -1.2f) continue;
                    }
                    byte blocked = 0;
                    if (world.Trace(from, dir, len, out _, 0.2f, TraceMask.Movement, Team.Red)) blocked |= 1;
                    if (world.Trace(from, dir, len, out _, 0.2f, TraceMask.Movement, Team.Blue)) blocked |= 2;
                    a.Links.Add(new Link { To = j, BlockedMask = blocked, Cost = len + Math.Max(0, rise) * 1.5f });
                }
            }
        }

        public int Nearest(Vec3 p, float maxVertical = 2.5f)
        {
            var ix = (int)Math.Round((p.x - originX) / Cell);
            var iz = (int)Math.Round((p.z - originZ) / Cell);
            var best = -1;
            var bestScore = float.MaxValue;
            for (var r = 0; r <= 3 && best < 0; r++)
            for (var dx = -r; dx <= r; dx++)
            for (var dz = -r; dz <= r; dz++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
                var nx = ix + dx;
                var nz = iz + dz;
                if (nx < 0 || nz < 0 || nx >= width || nz >= depth) continue;
                var list = columns[nx + nz * width];
                if (list == null) continue;
                foreach (var i in list)
                {
                    var n = Nodes[i].Pos;
                    var dy = n.y - p.y;
                    if (dy > 1.2f || dy < -maxVertical) continue;
                    var score = (n - p).HorizontalLength + Math.Abs(dy) * 1.5f;
                    if (score < bestScore) { bestScore = score; best = i; }
                }
            }
            return best;
        }

        /// <summary>A* from one point to another for a team. Returns waypoints (feet positions) or null.</summary>
        public List<Vec3> FindPath(Vec3 from, Vec3 to, Team team, int maxExpanded = 40000)
        {
            var start = Nearest(from);
            var goal = Nearest(to, 6f);
            if (start < 0 || goal < 0) return null;
            if (start == goal) return new List<Vec3> { Nodes[goal].Pos };
            var mask = (byte)(team == Team.Red ? 1 : team == Team.Blue ? 2 : 0);
            var goalPos = Nodes[goal].Pos;
            var g = new Dictionary<int, float> { [start] = 0 };
            var came = new Dictionary<int, int>();
            var open = new MinHeap();
            open.Push(start, Vec3.Distance(Nodes[start].Pos, goalPos));
            var closed = new HashSet<int>();
            var expanded = 0;
            while (open.Count > 0 && expanded++ < maxExpanded)
            {
                var cur = open.Pop();
                if (cur == goal) return Reconstruct(came, cur);
                if (!closed.Add(cur)) continue;
                var gc = g[cur];
                foreach (var link in Nodes[cur].Links)
                {
                    if ((link.BlockedMask & mask) != 0 || closed.Contains(link.To)) continue;
                    var ng = gc + link.Cost;
                    if (g.TryGetValue(link.To, out var old) && old <= ng) continue;
                    g[link.To] = ng;
                    came[link.To] = cur;
                    open.Push(link.To, ng + Vec3.Distance(Nodes[link.To].Pos, goalPos));
                }
            }
            return null;
        }

        private List<Vec3> Reconstruct(Dictionary<int, int> came, int cur)
        {
            var path = new List<Vec3> { Nodes[cur].Pos };
            while (came.TryGetValue(cur, out var prev)) { cur = prev; path.Add(Nodes[cur].Pos); }
            path.Reverse();
            // Drop collinear points so bots move in straight lines.
            var simplified = new List<Vec3>(path.Count);
            for (var i = 0; i < path.Count; i++)
            {
                if (i > 0 && i < path.Count - 1)
                {
                    var d1 = (path[i] - path[i - 1]).Normalized;
                    var d2 = (path[i + 1] - path[i]).Normalized;
                    if (Vec3.Dot(d1, d2) > 0.995f && Math.Abs(path[i].y - path[i - 1].y) < 0.1f) continue;
                }
                simplified.Add(path[i]);
            }
            return simplified;
        }

        private sealed class MinHeap
        {
            private readonly List<(int id, float pri)> items = new List<(int, float)>();
            public int Count => items.Count;

            public void Push(int id, float pri)
            {
                items.Add((id, pri));
                var i = items.Count - 1;
                while (i > 0)
                {
                    var parent = (i - 1) / 2;
                    if (items[parent].pri <= items[i].pri) break;
                    (items[parent], items[i]) = (items[i], items[parent]);
                    i = parent;
                }
            }

            public int Pop()
            {
                var top = items[0].id;
                var last = items[items.Count - 1];
                items.RemoveAt(items.Count - 1);
                if (items.Count == 0) return top;
                items[0] = last;
                var i = 0;
                while (true)
                {
                    int l = i * 2 + 1, r = l + 1, m = i;
                    if (l < items.Count && items[l].pri < items[m].pri) m = l;
                    if (r < items.Count && items[r].pri < items[m].pri) m = r;
                    if (m == i) break;
                    (items[m], items[i]) = (items[i], items[m]);
                    i = m;
                }
                return top;
            }
        }
    }
}
