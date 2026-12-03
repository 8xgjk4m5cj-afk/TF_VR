// Engine-independent math shared by the Unity client and the dedicated server.
// Conventions match Unity: left-handed, +Y up, +Z forward, meters, degrees for Euler angles.
using System;

namespace TFVR.Shared
{
    [Serializable]
    public struct Vec3 : IEquatable<Vec3>
    {
        public float x, y, z;

        public Vec3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 One = new Vec3(1, 1, 1);
        public static readonly Vec3 Up = new Vec3(0, 1, 0);
        public static readonly Vec3 Down = new Vec3(0, -1, 0);
        public static readonly Vec3 Forward = new Vec3(0, 0, 1);
        public static readonly Vec3 Right = new Vec3(1, 0, 0);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.x, -a.y, -a.z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.x * s, a.y * s, a.z * s);
        public static Vec3 operator *(float s, Vec3 a) => new Vec3(a.x * s, a.y * s, a.z * s);
        public static Vec3 operator /(Vec3 a, float s) => new Vec3(a.x / s, a.y / s, a.z / s);
        public static bool operator ==(Vec3 a, Vec3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        public static bool operator !=(Vec3 a, Vec3 b) => !(a == b);

        public float Length => (float)Math.Sqrt(x * x + y * y + z * z);
        public float LengthSq => x * x + y * y + z * z;
        public float HorizontalLength => (float)Math.Sqrt(x * x + z * z);
        public Vec3 Horizontal => new Vec3(x, 0, z);

        public Vec3 Normalized
        {
            get
            {
                var len = Length;
                return len > 1e-6f ? this / len : Zero;
            }
        }

        public static float Dot(Vec3 a, Vec3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vec3 Cross(Vec3 a, Vec3 b) =>
            new Vec3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public static float Distance(Vec3 a, Vec3 b) => (a - b).Length;
        public static float DistanceSq(Vec3 a, Vec3 b) => (a - b).LengthSq;
        public static Vec3 Scale(Vec3 a, Vec3 b) => new Vec3(a.x * b.x, a.y * b.y, a.z * b.z);
        public static Vec3 Min(Vec3 a, Vec3 b) => new Vec3(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
        public static Vec3 Max(Vec3 a, Vec3 b) => new Vec3(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));

        public static Vec3 Lerp(Vec3 a, Vec3 b, float t)
        {
            t = MathUtil.Clamp01(t);
            return new Vec3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
        }

        public static Vec3 LerpUnclamped(Vec3 a, Vec3 b, float t) =>
            new Vec3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);

        public static Vec3 ClampLength(Vec3 v, float max)
        {
            var len = v.Length;
            return len > max && len > 0 ? v * (max / len) : v;
        }

        /// <summary>Unit vector for a yaw angle in degrees (0 = +Z, 90 = +X), matching Unity.</summary>
        public static Vec3 FromYaw(float yawDeg)
        {
            var r = yawDeg * MathUtil.Deg2Rad;
            return new Vec3((float)Math.Sin(r), 0, (float)Math.Cos(r));
        }

        public static float YawOf(Vec3 dir) => (float)(Math.Atan2(dir.x, dir.z) * MathUtil.Rad2Deg);

        public bool IsFinite => MathUtil.IsFinite(x) && MathUtil.IsFinite(y) && MathUtil.IsFinite(z);

        public bool Equals(Vec3 o) => this == o;
        public override bool Equals(object obj) => obj is Vec3 o && this == o;
        public override int GetHashCode() => x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2);
        public override string ToString() => $"({x:0.###}, {y:0.###}, {z:0.###})";
    }

    [Serializable]
    public struct Quat : IEquatable<Quat>
    {
        public float x, y, z, w;

        public Quat(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }

        public static readonly Quat Identity = new Quat(0, 0, 0, 1);

        public static Quat AngleAxis(float degrees, Vec3 axis)
        {
            axis = axis.Normalized;
            var half = degrees * MathUtil.Deg2Rad * 0.5f;
            var s = (float)Math.Sin(half);
            return new Quat(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(half));
        }

        /// <summary>Same convention as UnityEngine.Quaternion.Euler: roll (Z), then pitch (X), then yaw (Y).</summary>
        public static Quat Euler(float pitchX, float yawY, float rollZ) =>
            AngleAxis(yawY, Vec3.Up) * AngleAxis(pitchX, Vec3.Right) * AngleAxis(rollZ, Vec3.Forward);

        public static Quat Euler(Vec3 e) => Euler(e.x, e.y, e.z);
        public static Quat FromYaw(float yawDeg) => AngleAxis(yawDeg, Vec3.Up);

        public static Quat operator *(Quat a, Quat b) => new Quat(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        public static Vec3 operator *(Quat q, Vec3 v)
        {
            // v' = v + 2w(q×v) + 2q×(q×v)
            var qv = new Vec3(q.x, q.y, q.z);
            var t = Vec3.Cross(qv, v) * 2f;
            return v + t * q.w + Vec3.Cross(qv, t);
        }

        public Quat Inverse
        {
            get
            {
                var n = x * x + y * y + z * z + w * w;
                if (n < 1e-12f) return Identity;
                return new Quat(-x / n, -y / n, -z / n, w / n);
            }
        }

        public Quat Normalized
        {
            get
            {
                var n = (float)Math.Sqrt(x * x + y * y + z * z + w * w);
                return n < 1e-9f ? Identity : new Quat(x / n, y / n, z / n, w / n);
            }
        }

        public Vec3 Forward => this * Vec3.Forward;
        public Vec3 Up => this * Vec3.Up;
        public Vec3 RightDir => this * Vec3.Right;
        public float Yaw => Vec3.YawOf(Forward);

        public static Quat Slerp(Quat a, Quat b, float t)
        {
            t = MathUtil.Clamp01(t);
            var cos = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
            if (cos < 0) { b = new Quat(-b.x, -b.y, -b.z, -b.w); cos = -cos; }
            if (cos > 0.9995f)
                return new Quat(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t, a.w + (b.w - a.w) * t).Normalized;
            var theta = (float)Math.Acos(cos);
            var sin = (float)Math.Sin(theta);
            var wa = (float)Math.Sin((1 - t) * theta) / sin;
            var wb = (float)Math.Sin(t * theta) / sin;
            return new Quat(a.x * wa + b.x * wb, a.y * wa + b.y * wb, a.z * wa + b.z * wb, a.w * wa + b.w * wb);
        }

        public bool IsFinite => MathUtil.IsFinite(x) && MathUtil.IsFinite(y) && MathUtil.IsFinite(z) && MathUtil.IsFinite(w);

        public bool Equals(Quat o) => x == o.x && y == o.y && z == o.z && w == o.w;
        public override bool Equals(object obj) => obj is Quat o && Equals(o);
        public override int GetHashCode() => x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2) ^ (w.GetHashCode() >> 1);
        public override string ToString() => $"({x:0.###}, {y:0.###}, {z:0.###}, {w:0.###})";
    }

    public struct Plane
    {
        /// <summary>Outward unit normal.</summary>
        public Vec3 n;
        /// <summary>Points p with Dot(n,p) - d &lt;= 0 are behind (inside) the plane.</summary>
        public float d;

        public Plane(Vec3 n, float d) { this.n = n; this.d = d; }
        public float Distance(Vec3 p) => Vec3.Dot(n, p) - d;
    }

    public static class MathUtil
    {
        public const float Deg2Rad = (float)(Math.PI / 180.0);
        public const float Rad2Deg = (float)(180.0 / Math.PI);

        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => v < 0 ? 0 : (v > 1 ? 1 : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float InverseLerp(float a, float b, float v) => Math.Abs(b - a) < 1e-9f ? 0 : Clamp01((v - a) / (b - a));
        public static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        public static float MoveTowards(float current, float target, float maxDelta) =>
            Math.Abs(target - current) <= maxDelta ? target : current + Math.Sign(target - current) * maxDelta;

        /// <summary>Ray vs sphere. Returns distance along the (normalized) ray or -1.</summary>
        public static float RaySphere(Vec3 origin, Vec3 dir, Vec3 center, float radius)
        {
            var m = origin - center;
            var b = Vec3.Dot(m, dir);
            var c = m.LengthSq - radius * radius;
            if (c > 0 && b > 0) return -1;
            var disc = b * b - c;
            if (disc < 0) return -1;
            var t = -b - (float)Math.Sqrt(disc);
            return t < 0 ? 0 : t;
        }

        /// <summary>Ray vs vertical capsule (segment from bottom to top center points). Returns distance or -1.</summary>
        public static float RayCapsule(Vec3 origin, Vec3 dir, Vec3 a, Vec3 b, float radius)
        {
            // Sample-free analytic solution: test infinite cylinder, then the end spheres.
            var best = -1f;
            var ab = b - a;
            var ao = origin - a;
            var abLenSq = ab.LengthSq;
            if (abLenSq < 1e-8f) return RaySphere(origin, dir, a, radius);
            var abDotD = Vec3.Dot(ab, dir);
            var abDotAo = Vec3.Dot(ab, ao);
            var qa = abLenSq - abDotD * abDotD;
            var qb = abLenSq * Vec3.Dot(ao, dir) - abDotAo * abDotD;
            var qc = abLenSq * ao.LengthSq - abDotAo * abDotAo - radius * radius * abLenSq;
            if (Math.Abs(qa) > 1e-8f)
            {
                var disc = qb * qb - qa * qc;
                if (disc >= 0)
                {
                    var t = (-qb - (float)Math.Sqrt(disc)) / qa;
                    var y = abDotAo + t * abDotD;
                    if (t >= 0 && y > 0 && y < abLenSq) best = t;
                }
            }
            var ts = RaySphere(origin, dir, a, radius);
            if (ts >= 0 && (best < 0 || ts < best)) best = ts;
            ts = RaySphere(origin, dir, b, radius);
            if (ts >= 0 && (best < 0 || ts < best)) best = ts;
            return best;
        }

        /// <summary>Closest point on segment ab to p.</summary>
        public static Vec3 ClosestOnSegment(Vec3 a, Vec3 b, Vec3 p)
        {
            var ab = b - a;
            var len = ab.LengthSq;
            if (len < 1e-8f) return a;
            var t = Clamp01(Vec3.Dot(p - a, ab) / len);
            return a + ab * t;
        }
    }

    /// <summary>Deterministic, allocation-free PRNG (xorshift32). Same results on client and server.</summary>
    public struct FastRandom
    {
        private uint state;
        public FastRandom(uint seed) { state = seed == 0 ? 0x9E3779B9u : seed; }

        public uint NextUInt()
        {
            var x = state;
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            state = x;
            return x;
        }

        public float NextFloat() => (NextUInt() & 0xFFFFFF) / (float)0x1000000;
        public float Range(float min, float max) => min + (max - min) * NextFloat();
        public int Range(int min, int maxExclusive) => maxExclusive <= min ? min : min + (int)(NextUInt() % (uint)(maxExclusive - min));

        /// <summary>Random direction inside a cone of the given half-angle (degrees) around dir.</summary>
        public Vec3 Cone(Vec3 dir, float halfAngleDeg)
        {
            if (halfAngleDeg <= 0) return dir;
            var basisUp = Math.Abs(dir.y) > 0.95f ? Vec3.Right : Vec3.Up;
            var right = Vec3.Cross(basisUp, dir).Normalized;
            var up = Vec3.Cross(dir, right);
            var angle = Range(0f, 6.2831853f);
            var radius = (float)Math.Tan(halfAngleDeg * MathUtil.Deg2Rad) * (float)Math.Sqrt(NextFloat());
            return (dir + right * ((float)Math.Cos(angle) * radius) + up * ((float)Math.Sin(angle) * radius)).Normalized;
        }
    }
}
