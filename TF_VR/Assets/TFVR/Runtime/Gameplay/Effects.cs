using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TFVR.Client
{
    /// <summary>Pooled, code-built visual effects: tracers, muzzle flashes, explosions, impacts, beams, damage numbers.</summary>
    public sealed class Effects : MonoBehaviour
    {
        private MaterialLibrary mats;
        private readonly List<Fx> active = new List<Fx>();
        private readonly Stack<LineRenderer> lines = new Stack<LineRenderer>();
        private readonly Stack<GameObject> spheres = new Stack<GameObject>();
        private readonly Stack<TextMesh> texts = new Stack<TextMesh>();
        private ParticleSystem sparks, smoke;

        private sealed class Fx
        {
            public float Start, Duration;
            public LineRenderer Line;
            public GameObject Sphere;
            public Light Light;
            public TextMesh Text;
            public Vector3 Velocity;
            public float MaxScale;
            public float BaseSize;
            public Color Color;
        }

        public static Effects Create(Transform parent, MaterialLibrary mats)
        {
            var go = new GameObject("Effects");
            go.transform.SetParent(parent, false);
            var fx = go.AddComponent<Effects>();
            fx.mats = mats;
            fx.sparks = fx.BuildParticles("Sparks", mats.Additive, new Color(1f, 0.75f, 0.35f), 0.35f, 6f, 0.05f, 0.4f);
            fx.smoke = fx.BuildParticles("Smoke", mats.AlphaParticle, new Color(0.35f, 0.33f, 0.3f, 0.6f), 1.4f, 1.6f, 0.6f, -0.05f);
            return fx;
        }

        private ParticleSystem BuildParticles(string name, Material mat, Color color, float life, float speed, float size, float gravity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.5f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.3f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 600;
            var emission = ps.emission;
            emission.rateOverTime = 0;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.1f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        private LineRenderer GetLine()
        {
            if (lines.Count > 0) { var l = lines.Pop(); l.gameObject.SetActive(true); return l; }
            var go = new GameObject("Line");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = mats.Additive;
            lr.positionCount = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.numCapVertices = 2;
            return lr;
        }

        private GameObject GetSphere()
        {
            if (spheres.Count > 0) { var s = spheres.Pop(); s.SetActive(true); return s; }
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        private TextMesh GetText()
        {
            if (texts.Count > 0) { var t = texts.Pop(); t.gameObject.SetActive(true); return t; }
            var go = new GameObject("Text");
            go.transform.SetParent(transform, false);
            var tm = go.AddComponent<TextMesh>();
            tm.font = UIFactory.Font;
            go.GetComponent<MeshRenderer>().sharedMaterial = UIFactory.Font.material;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontSize = 64;
            tm.characterSize = 0.03f;
            return tm;
        }

        /// <summary>Sniper rifle shots leave a thick, lingering vapour trail everyone can see (and trace back).</summary>
        public static readonly Color RifleTrail = new Color(0.95f, 0.97f, 1f, 0.85f);
        public const float RifleTrailWidth = 0.035f, RifleTrailTime = 0.9f;

        public void Tracer(Vector3 from, Vector3 to, Color color, float width = 0.012f, float duration = 0.07f)
        {
            var l = GetLine();
            l.SetPosition(0, from);
            l.SetPosition(1, to);
            l.widthMultiplier = width;
            l.startColor = color;
            l.endColor = new Color(color.r, color.g, color.b, color.a * 0.3f);
            active.Add(new Fx { Start = Time.time, Duration = duration, Line = l, Color = color });
        }

        public void MuzzleFlash(Vector3 at, Vector3 dir, float size = 0.12f)
        {
            var s = GetSphere();
            s.transform.position = at + dir * size * 0.5f;
            s.transform.localScale = Vector3.one * size;
            s.GetComponent<Renderer>().sharedMaterial = mats.Unlit(new Color(1f, 0.85f, 0.45f));
            active.Add(new Fx { Start = Time.time, Duration = 0.05f, Sphere = s, MaxScale = size });
        }

        public void Explosion(Vector3 at, float radius)
        {
            var s = GetSphere();
            s.transform.position = at;
            s.transform.localScale = Vector3.one * 0.2f;
            s.GetComponent<Renderer>().sharedMaterial = mats.Unlit(new Color(1f, 0.6f, 0.2f, 0.75f));
            if (!s.TryGetComponent<Light>(out var light)) light = s.AddComponent<Light>();
            light.enabled = true;
            light.type = LightType.Point;
            light.color = new Color(1f, 0.65f, 0.3f);
            light.range = radius * 3f;
            light.intensity = 4f;
            light.shadows = LightShadows.None;
            active.Add(new Fx { Start = Time.time, Duration = 0.35f, Sphere = s, MaxScale = radius * 1.4f, Light = light });
            sparks.transform.position = at;
            sparks.Emit(28);
            smoke.transform.position = at;
            smoke.Emit(12);
        }

        // ------------------------------------------------------------------ critical hits (meant to be loud)

        /// <summary>Look of crits, in one place.</summary>
        public static class CritLook
        {
            public static readonly Color Text = new Color(0.45f, 1f, 0.3f);   // classic bright green "CRITICAL HIT!!!"
            public const float TracerWidth = 0.035f, TracerTime = 0.3f;
            public const int BurstRays = 10;
            public const float BurstLength = 0.9f;
        }

        /// <summary>Glowing team-coloured tracer with a white-hot core.</summary>
        public void CritTracer(Vector3 from, Vector3 to, Color team)
        {
            var glow = Color.Lerp(team, Color.white, 0.25f);
            glow.a = 1f;
            Tracer(from, to, glow, CritLook.TracerWidth, CritLook.TracerTime);
            Tracer(from, to, new Color(1f, 1f, 1f, 0.95f), CritLook.TracerWidth * 0.35f, CritLook.TracerTime * 0.7f);
        }

        /// <summary>Starburst of light rays, a flash and a shower of sparks where a crit lands.</summary>
        public void CritBurst(Vector3 at, Color team)
        {
            var c = Color.Lerp(team, Color.white, 0.4f);
            for (var i = 0; i < CritLook.BurstRays; i++)
            {
                var dir = Random.onUnitSphere;
                Tracer(at, at + dir * CritLook.BurstLength * Random.Range(0.6f, 1.2f), c, 0.025f, 0.22f);
            }
            var s = GetSphere();
            s.transform.position = at;
            s.transform.localScale = Vector3.one * 0.1f;
            s.GetComponent<Renderer>().sharedMaterial = mats.Unlit(new Color(c.r, c.g, c.b, 0.8f));
            active.Add(new Fx { Start = Time.time, Duration = 0.18f, Sphere = s, MaxScale = 0.7f });
            sparks.transform.position = at;
            sparks.Emit(24);
        }

        /// <summary>Big green "CRITICAL HIT!!!" that pops above the victim.</summary>
        public void CritText(Vector3 at)
        {
            var t = GetText();
            t.text = "<b>CRITICAL\nHIT!!!</b>";
            t.richText = true;
            t.color = CritLook.Text;
            var cam = Camera.main;
            var pos = at + Vector3.up * 0.8f;
            var dist = 3f;
            if (cam != null)
            {
                var toCam = cam.transform.position - pos;
                dist = toCam.magnitude;
                pos += toCam.normalized * Mathf.Min(0.6f, dist * 0.3f);
            }
            t.characterSize = 0.06f * Mathf.Clamp(dist / 4f, 0.8f, 6f);
            t.transform.position = pos;
            active.Add(new Fx { Start = Time.time, Duration = 1.3f, Text = t, Velocity = Vector3.up * (0.5f + dist * 0.04f), BaseSize = t.characterSize });
        }

        /// <summary>A multi-kill title ("DOUBLE KILL") that pops up over the victim, bigger and slower than crit text.</summary>
        public void CalloutText(Vector3 at, string title, Color color)
        {
            var t = GetText();
            t.text = $"<b>{title}</b>";
            t.richText = true;
            t.color = color;
            var cam = Camera.main;
            var pos = at + Vector3.up * 1.2f;
            var dist = 3f;
            if (cam != null)
            {
                var toCam = cam.transform.position - pos;
                dist = toCam.magnitude;
                pos += toCam.normalized * Mathf.Min(0.8f, dist * 0.3f);
            }
            t.characterSize = 0.075f * Mathf.Clamp(dist / 4f, 0.8f, 6f);
            t.transform.position = pos;
            active.Add(new Fx { Start = Time.time, Duration = 1.8f, Text = t, Velocity = Vector3.up * (0.35f + dist * 0.03f), BaseSize = t.characterSize });
            sparks.transform.position = at + Vector3.up;
            sparks.Emit(50);
        }

        /// <summary>A crit explosion: the normal blast plus a team-coloured shock sphere and extra sparks.</summary>
        public void CritExplosion(Vector3 at, float radius, Color team)
        {
            Explosion(at, radius);
            var s = GetSphere();
            s.transform.position = at;
            s.transform.localScale = Vector3.one * 0.2f;
            var c = Color.Lerp(team, Color.white, 0.3f);
            s.GetComponent<Renderer>().sharedMaterial = mats.Unlit(new Color(c.r, c.g, c.b, 0.55f));
            active.Add(new Fx { Start = Time.time, Duration = 0.45f, Sphere = s, MaxScale = radius * 2.2f });
            sparks.transform.position = at;
            sparks.Emit(40);
            for (var i = 0; i < CritLook.BurstRays; i++) Tracer(at, at + Random.onUnitSphere * radius * 1.6f, c, 0.04f, 0.3f);
        }

        public void Impact(Vector3 at, Vector3 normal)
        {
            sparks.transform.position = at + normal * 0.02f;
            sparks.Emit(4);
        }

        /// <summary>
        /// Floating damage number. Scaled with distance so it reads the same size near or far, pulled toward the
        /// viewer so it isn't hidden inside the target, bold, and bright (headshots red with a "!").
        /// </summary>
        public void DamageNumber(Vector3 at, int amount, bool heal, bool crit)
        {
            var t = GetText();
            t.text = $"<b>{(heal ? "+" : "-")}{amount}{(crit ? "!" : "")}</b>";
            t.richText = true;
            t.color = heal ? new Color(0.45f, 1f, 0.55f) : crit ? new Color(1f, 0.25f, 0.2f) : new Color(1f, 0.95f, 0.25f);
            var cam = Camera.main;
            var pos = at + Vector3.up * 0.35f;
            var dist = 3f;
            if (cam != null)
            {
                var toCam = cam.transform.position - pos;
                dist = toCam.magnitude;
                pos += toCam.normalized * Mathf.Min(0.6f, dist * 0.3f);
            }
            t.characterSize = (crit ? 0.05f : 0.038f) * Mathf.Clamp(dist / 4f, 0.8f, 6f);
            t.transform.position = pos;
            active.Add(new Fx { Start = Time.time, Duration = 1.1f, Text = t, Velocity = Vector3.up * (0.6f + dist * 0.05f) + Random.insideUnitSphere * 0.15f, BaseSize = t.characterSize });
        }

        private void LateUpdate()
        {
            var cam = Camera.main;
            for (var i = active.Count - 1; i >= 0; i--)
            {
                var f = active[i];
                var t = (Time.time - f.Start) / f.Duration;
                if (t >= 1f)
                {
                    if (f.Line != null) { f.Line.gameObject.SetActive(false); lines.Push(f.Line); }
                    if (f.Sphere != null)
                    {
                        if (f.Light != null) f.Light.enabled = false;
                        f.Sphere.SetActive(false);
                        spheres.Push(f.Sphere);
                    }
                    if (f.Text != null) { f.Text.gameObject.SetActive(false); texts.Push(f.Text); }
                    active.RemoveAt(i);
                    continue;
                }
                if (f.Line != null)
                {
                    var c = f.Color;
                    c.a *= 1f - t;
                    f.Line.startColor = c;
                    f.Line.endColor = new Color(c.r, c.g, c.b, c.a * 0.3f);
                }
                if (f.Sphere != null && f.MaxScale > 0) f.Sphere.transform.localScale = Vector3.one * Mathf.Lerp(f.MaxScale * 0.3f, f.MaxScale, Mathf.Sqrt(t));
                if (f.Light != null) f.Light.intensity = Mathf.Lerp(4f, 0f, t);
                if (f.Text != null)
                {
                    f.Text.transform.position += f.Velocity * Time.deltaTime;
                    if (f.BaseSize > 0) f.Text.characterSize = f.BaseSize * (t < 0.12f ? Mathf.Lerp(1.6f, 1f, t / 0.12f) : 1f); // pop in
                    if (cam != null) f.Text.transform.rotation = Quaternion.LookRotation(f.Text.transform.position - cam.transform.position);
                    var c = f.Text.color;
                    c.a = 1f - t * t;
                    f.Text.color = c;
                }
            }
        }

        /// <summary>A persistent line (heal beam, laser) owned by the caller.</summary>
        public LineRenderer NewBeam(Color color, float width)
        {
            var go = new GameObject("Beam");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = mats.Additive;
            lr.positionCount = 12;
            lr.widthMultiplier = width;
            lr.startColor = color;
            lr.endColor = color;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.enabled = false;
            return lr;
        }

        /// <summary>A heal beam while its charge is in use: thick and throbbing.</summary>
        public static float ChargedBeamWidth => 0.12f + 0.03f * Mathf.Sin(Time.time * 18f);

        /// <summary>Curved beam from a to b (bends with the aim direction like a heal gun).</summary>
        public static void SetBeam(LineRenderer lr, Vector3 a, Vector3 aimDir, Vector3 b)
        {
            var mid = a + aimDir * Vector3.Distance(a, b) * 0.5f;
            for (var i = 0; i < lr.positionCount; i++)
            {
                var t = i / (float)(lr.positionCount - 1);
                var p = Vector3.Lerp(Vector3.Lerp(a, mid, t), Vector3.Lerp(mid, b, t), t);
                p += Mathf.Sin(t * Mathf.PI * 3f + Time.time * 12f) * 0.03f * Mathf.Sin(t * Mathf.PI) * Vector3.up;
                lr.SetPosition(i, p);
            }
        }
    }
}
