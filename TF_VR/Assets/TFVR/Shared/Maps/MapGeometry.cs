// Brush -> convex solid expansion (Quake/Source-style brushes) and a small collision world.
// The client renders exactly these solids and the server traces bullets/projectiles against them,
// so what players see is what the server simulates.
using System;
using System.Collections.Generic;
using TFVR.Shared.Net;

namespace TFVR.Shared.Maps
{
    public sealed class ConvexSolid
    {
        public int BrushIndex;
        public string Mat = "concrete";
        public string Tint = "";
        public bool Solid = true;
        public Team Blocks = Team.Unassigned;
        public Vec3[] Verts;
        /// <summary>Faces as vertex index loops. Winding is such that Cross(v1-v0, v2-v0) points outward.</summary>
        public int[][] Faces;
        public Plane[] Planes;
        public Vec3 Min, Max, Center;

        public bool ContainsPoint(Vec3 p, float radius = 0f)
        {
            if (p.x < Min.x - radius || p.y < Min.y - radius || p.z < Min.z - radius ||
                p.x > Max.x + radius || p.y > Max.y + radius || p.z > Max.z + radius) return false;
            foreach (var pl in Planes)
                if (pl.Distance(p) > radius) return false;
            return true;
        }
    }

    public struct TraceHit
    {
        public float Distance;
        public Vec3 Point;
        public Vec3 Normal;
        public int SolidIndex;
        public bool StartSolid;
    }

    public static class MapGeometry
    {
        /// <summary>Expands every brush into one or more convex solids (stairs expand into one solid per step).</summary>
        public static List<ConvexSolid> BuildSolids(MapData map)
        {
            var solids = new List<ConvexSolid>(map.Brushes.Count);
            for (var i = 0; i < map.Brushes.Count; i++) AppendSolids(map.Brushes[i], i, solids);
            return solids;
        }

        public static void AppendSolids(MapBrush brush, int brushIndex, List<ConvexSolid> output)
        {
            var rot = Quat.Euler(brush.Rot);
            switch (brush.Shape)
            {
                case BrushShape.Box:
                    output.Add(Finish(brush, brushIndex, UnitBox(-0.5f, 0.5f, -0.5f, 0.5f, -0.5f, 0.5f), rot));
                    break;
                case BrushShape.Wedge:
                    output.Add(Finish(brush, brushIndex, UnitWedge(), rot));
                    break;
                case BrushShape.Cylinder:
                    output.Add(Finish(brush, brushIndex, UnitCylinder(brush.Sides), rot));
                    break;
                case BrushShape.Stairs:
                    var n = Math.Max(1, brush.Steps);
                    for (var s = 0; s < n; s++)
                    {
                        var y1 = -0.5f + (s + 1) / (float)n;
                        var z0 = -0.5f + s / (float)n;
                        output.Add(Finish(brush, brushIndex, UnitBox(-0.5f, 0.5f, -0.5f, y1, z0, 0.5f), rot));
                    }
                    break;
            }
        }

        private struct LocalShape
        {
            public Vec3[] Verts;
            public int[][] Faces;
        }

        private static LocalShape UnitBox(float x0, float x1, float y0, float y1, float z0, float z1) => new LocalShape
        {
            Verts = new[]
            {
                new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x0, y1, z0),
                new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1),
            },
            Faces = new[]
            {
                new[] { 0, 1, 5, 4 }, new[] { 3, 7, 6, 2 }, new[] { 0, 3, 2, 1 },
                new[] { 4, 5, 6, 7 }, new[] { 0, 4, 7, 3 }, new[] { 1, 2, 6, 5 },
            },
        };

        /// <summary>Ramp rising toward +Z: full height at the back (z=+0.5), zero height at the front.</summary>
        private static LocalShape UnitWedge() => new LocalShape
        {
            Verts = new[]
            {
                new Vec3(-0.5f, -0.5f, -0.5f), new Vec3(0.5f, -0.5f, -0.5f), new Vec3(0.5f, -0.5f, 0.5f), new Vec3(-0.5f, -0.5f, 0.5f),
                new Vec3(-0.5f, 0.5f, 0.5f), new Vec3(0.5f, 0.5f, 0.5f),
            },
            Faces = new[]
            {
                new[] { 0, 1, 2, 3 }, new[] { 3, 2, 5, 4 }, new[] { 0, 4, 5, 1 }, new[] { 0, 3, 4 }, new[] { 1, 5, 2 },
            },
        };

        private static LocalShape UnitCylinder(int sides)
        {
            sides = MathUtil.Clamp(sides, 3, 48);
            var verts = new Vec3[sides * 2];
            for (var i = 0; i < sides; i++)
            {
                var a = i / (float)sides * 6.2831853f;
                var x = (float)Math.Cos(a) * 0.5f;
                var z = (float)Math.Sin(a) * 0.5f;
                verts[i] = new Vec3(x, -0.5f, z);
                verts[i + sides] = new Vec3(x, 0.5f, z);
            }
            var faces = new int[sides + 2][];
            var bottom = new int[sides];
            var top = new int[sides];
            for (var i = 0; i < sides; i++) { bottom[i] = i; top[i] = sides + i; }
            faces[0] = bottom;
            faces[1] = top;
            for (var i = 0; i < sides; i++)
            {
                var j = (i + 1) % sides;
                faces[2 + i] = new[] { i, j, sides + j, sides + i };
            }
            return new LocalShape { Verts = verts, Faces = faces };
        }

        private static ConvexSolid Finish(MapBrush brush, int brushIndex, LocalShape shape, Quat rot)
        {
            var verts = new Vec3[shape.Verts.Length];
            var min = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vec3(float.MinValue, float.MinValue, float.MinValue);
            var center = Vec3.Zero;
            for (var i = 0; i < verts.Length; i++)
            {
                var v = brush.Pos + rot * Vec3.Scale(shape.Verts[i], brush.Size);
                verts[i] = v;
                min = Vec3.Min(min, v);
                max = Vec3.Max(max, v);
                center += v;
            }
            center /= verts.Length;

            var faces = new int[shape.Faces.Length][];
            var planes = new Plane[shape.Faces.Length];
            for (var f = 0; f < shape.Faces.Length; f++)
            {
                var loop = (int[])shape.Faces[f].Clone();
                var n = NewellNormal(verts, loop);
                var faceCenter = Vec3.Zero;
                foreach (var idx in loop) faceCenter += verts[idx];
                faceCenter /= loop.Length;
                if (Vec3.Dot(n, faceCenter - center) < 0)
                {
                    Array.Reverse(loop);
                    n = -n;
                }
                faces[f] = loop;
                planes[f] = new Plane(n, Vec3.Dot(n, faceCenter));
            }

            return new ConvexSolid
            {
                BrushIndex = brushIndex, Mat = brush.Mat, Tint = brush.Tint, Solid = brush.Solid, Blocks = brush.Blocks,
                Verts = verts, Faces = faces, Planes = planes, Min = min, Max = max, Center = center,
            };
        }

        /// <summary>Robust polygon normal (Newell's method); returned normalized.</summary>
        private static Vec3 NewellNormal(Vec3[] verts, int[] loop)
        {
            var n = Vec3.Zero;
            for (var i = 0; i < loop.Length; i++)
            {
                var a = verts[loop[i]];
                var b = verts[loop[(i + 1) % loop.Length]];
                n.x += (a.y - b.y) * (a.z + b.z);
                n.y += (a.z - b.z) * (a.x + b.x);
                n.z += (a.x - b.x) * (a.y + b.y);
            }
            // Numerically identical in direction to Cross(v1-v0, v2-v0) for planar convex loops.
            // In Unity's left-handed space that direction is the front face, so outward loops render from outside.
            return n.Normalized;
        }
    }

    public enum TraceMask
    {
        /// <summary>Bullets and projectiles: solid brushes only (team blockers are passable).</summary>
        Shots,
        /// <summary>Player movement: solid brushes plus blockers for the given team.</summary>
        Movement,
    }

    /// <summary>Static collision world built from a map's brushes.</summary>
    public sealed class CollisionWorld
    {
        public readonly List<ConvexSolid> Solids;
        public readonly Vec3 Min, Max;

        public CollisionWorld(MapData map) : this(MapGeometry.BuildSolids(map)) { }

        public CollisionWorld(List<ConvexSolid> solids)
        {
            Solids = solids;
            Min = new Vec3(-50, -50, -50);
            Max = new Vec3(50, 50, 50);
            if (solids.Count > 0)
            {
                Min = solids[0].Min; Max = solids[0].Max;
                foreach (var s in solids) { Min = Vec3.Min(Min, s.Min); Max = Vec3.Max(Max, s.Max); }
            }
        }

        private static bool Relevant(ConvexSolid s, TraceMask mask, Team team)
        {
            if (!s.Solid) return false;
            if (s.Blocks == Team.Unassigned) return true;
            return mask == TraceMask.Movement && s.Blocks == team;
        }

        /// <summary>Sweeps a sphere of <paramref name="radius"/> (0 = ray) along dir (must be normalized).</summary>
        public bool Trace(Vec3 origin, Vec3 dir, float maxDist, out TraceHit hit, float radius = 0f, TraceMask mask = TraceMask.Shots, Team team = Team.Unassigned)
        {
            hit = new TraceHit { Distance = maxDist, Point = origin + dir * maxDist, SolidIndex = -1 };
            var found = false;
            for (var i = 0; i < Solids.Count; i++)
            {
                var s = Solids[i];
                if (!Relevant(s, mask, team)) continue;
                if (!RayAabb(origin, dir, s.Min, s.Max, radius, hit.Distance)) continue;
                if (RayConvex(origin, dir, s, radius, hit.Distance, out var t, out var n, out var startSolid))
                {
                    found = true;
                    hit.Distance = t;
                    hit.Normal = n;
                    hit.SolidIndex = i;
                    hit.StartSolid = startSolid;
                    hit.Point = origin + dir * t;
                    if (startSolid) break;
                }
            }
            return found;
        }

        public bool LineOfSight(Vec3 a, Vec3 b)
        {
            var d = b - a;
            var len = d.Length;
            if (len < 1e-4f) return true;
            return !Trace(a, d / len, len, out _);
        }

        public bool PointInSolid(Vec3 p, float radius = 0f, TraceMask mask = TraceMask.Shots, Team team = Team.Unassigned)
        {
            foreach (var s in Solids)
                if (Relevant(s, mask, team) && s.ContainsPoint(p, radius)) return true;
            return false;
        }

        /// <summary>Height of the first surface below p (within maxDrop), or float.NegativeInfinity.</summary>
        public float GroundHeight(Vec3 p, float maxDrop, float radius = 0f, TraceMask mask = TraceMask.Movement, Team team = Team.Unassigned)
        {
            return Trace(p, Vec3.Down, maxDrop, out var hit, radius, mask, team) ? hit.Point.y - radius : float.NegativeInfinity;
        }

        private static bool RayAabb(Vec3 o, Vec3 d, Vec3 min, Vec3 max, float r, float maxDist)
        {
            float tmin = 0f, tmax = maxDist;
            for (var axis = 0; axis < 3; axis++)
            {
                float oo, dd, lo, hi;
                if (axis == 0) { oo = o.x; dd = d.x; lo = min.x - r; hi = max.x + r; }
                else if (axis == 1) { oo = o.y; dd = d.y; lo = min.y - r; hi = max.y + r; }
                else { oo = o.z; dd = d.z; lo = min.z - r; hi = max.z + r; }
                if (Math.Abs(dd) < 1e-8f)
                {
                    if (oo < lo || oo > hi) return false;
                    continue;
                }
                var inv = 1f / dd;
                var t1 = (lo - oo) * inv;
                var t2 = (hi - oo) * inv;
                if (t1 > t2) { var tmp = t1; t1 = t2; t2 = tmp; }
                if (t1 > tmin) tmin = t1;
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return false;
            }
            return true;
        }

        /// <summary>Ray (optionally fattened by radius) against a convex solid, Cyrus-Beck clipping.</summary>
        public static bool RayConvex(Vec3 o, Vec3 d, ConvexSolid s, float radius, float maxDist, out float tHit, out Vec3 normal, out bool startSolid)
        {
            var tEnter = float.NegativeInfinity;
            var tExit = maxDist;
            normal = -d;
            tHit = 0;
            startSolid = false;
            foreach (var pl in s.Planes)
            {
                var dist = Vec3.Dot(pl.n, o) - (pl.d + radius);
                var denom = Vec3.Dot(pl.n, d);
                if (Math.Abs(denom) < 1e-8f)
                {
                    if (dist > 0) return false;
                    continue;
                }
                if (dist > 0 && denom > 0) return false;
                var t = -dist / denom;
                if (denom < 0)
                {
                    if (t > tEnter) { tEnter = t; normal = pl.n; }
                }
                else if (t < tExit) tExit = t;
                if (tEnter > tExit) return false;
            }
            if (tExit < 0) return false;
            if (tEnter < 0)
            {
                startSolid = true;
                tHit = 0;
                normal = -d;
                return true;
            }
            if (tEnter > maxDist) return false;
            tHit = tEnter;
            return true;
        }
    }
}
