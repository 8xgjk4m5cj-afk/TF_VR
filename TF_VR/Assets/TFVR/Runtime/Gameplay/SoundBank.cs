using System.Collections.Generic;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>Synthesized sound effects (no audio assets needed) played from a pool of 3D audio sources.</summary>
    public sealed class SoundBank : MonoBehaviour
    {
        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly List<AudioSource> pool = new List<AudioSource>();
        private AudioSource ui;
        private const int Rate = 44100;

        public static SoundBank Create(Transform parent)
        {
            var go = new GameObject("Sounds");
            go.transform.SetParent(parent, false);
            var bank = go.AddComponent<SoundBank>();
            bank.ui = go.AddComponent<AudioSource>();
            bank.ui.spatialBlend = 0;
            bank.Build();
            return bank;
        }

        public float Volume
        {
            get => AudioListener.volume;
            set => AudioListener.volume = Mathf.Clamp01(value);
        }

        private void Build()
        {
            clips["shot_light"] = Noise(0.12f, 38f, 0.55f, 0.35f);
            clips["shot_heavy"] = Noise(0.3f, 14f, 0.9f, 0.6f, 120f);
            clips["shot_rifle"] = Noise(0.45f, 10f, 0.9f, 0.45f, 90f);
            clips["launch"] = Sweep(0.45f, 900f, 180f, 0.5f, true);
            clips["explosion"] = Noise(1.1f, 4f, 1f, 0.95f, 55f);
            clips["swing"] = Sweep(0.18f, 500f, 1400f, 0.3f, true);
            clips["thud"] = Noise(0.16f, 25f, 0.9f, 0.85f, 70f);
            clips["hit"] = Tone(new[] { 1760f }, 0.07f, 0.45f);
            clips["hurt"] = Noise(0.2f, 18f, 0.7f, 0.9f, 60f);
            clips["pickup"] = Tone(new[] { 880f, 1320f }, 0.09f, 0.4f);
            clips["resupply"] = Tone(new[] { 660f, 880f, 1100f }, 0.07f, 0.35f);
            clips["capture"] = Tone(new[] { 523f, 659f, 784f, 1046f }, 0.12f, 0.45f);
            clips["win"] = Tone(new[] { 523f, 659f, 784f, 1046f, 1318f }, 0.16f, 0.5f);
            clips["lose"] = Tone(new[] { 523f, 466f, 392f, 330f }, 0.2f, 0.45f);
            clips["alarm"] = Tone(new[] { 880f, 660f, 880f, 660f }, 0.12f, 0.35f);
            clips["click"] = Tone(new[] { 1500f }, 0.025f, 0.25f);
            clips["beam"] = Hum(1f, 196f);
            clips["spin"] = Hum(0.5f, 90f);
            clips["death"] = Sweep(0.6f, 400f, 90f, 0.5f, false);
            clips["spawn"] = Tone(new[] { 392f, 523f }, 0.1f, 0.35f);
            // Hit feedback: a bright bell "ding" (higher for headshots) and a two-note kill confirm.
            clips["hitmarker"] = Bell(new[] { 1568f }, 0.22f, 0.5f);
            clips["hitmarker_crit"] = Bell(new[] { 2093f }, 0.26f, 0.55f);
            // Critical hits: a bright three-note chime for the attacker, a sharp zap on crit shots, and a rising chord when kritz pops.
            clips["crit"] = Bell(new[] { 1319f, 1976f, 2637f }, 0.4f, 0.65f);
            clips["critshot"] = Tone(new[] { 1760f, 880f }, 0.06f, 0.35f);
            clips["kritz"] = Tone(new[] { 523f, 659f, 784f, 1047f }, 0.09f, 0.5f);
            clips["killding"] = Bell(new[] { 1568f, 2349f }, 0.16f, 0.55f);
            // Hands-on reload: a shell/rocket clunking in, and a magazine seating.
            clips["load"] = Noise(0.09f, 45f, 0.8f, 0.7f, 220f);
            clips["mag_in"] = Noise(0.12f, 35f, 0.9f, 0.55f, 160f);
        }

        // ------------------------------------------------------------------ synthesis

        private static AudioClip Make(string name, float[] data)
        {
            var c = AudioClip.Create(name, data.Length, 1, Rate, false);
            c.SetData(data, 0);
            return c;
        }

        /// <summary>Filtered noise burst with exponential decay (gunshots, explosions, thuds).</summary>
        private static AudioClip Noise(float seconds, float decay, float gain, float lowpass, float rumbleHz = 0f)
        {
            var n = (int)(seconds * Rate);
            var d = new float[n];
            var rng = new System.Random(n);
            float lp = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)Rate;
                var white = (float)(rng.NextDouble() * 2 - 1);
                lp += (white - lp) * Mathf.Lerp(0.95f, 0.05f, lowpass);
                var env = Mathf.Exp(-t * decay) * Mathf.Min(1f, t * 400f);
                var rumble = rumbleHz > 0 ? Mathf.Sin(t * rumbleHz * Mathf.PI * 2f) * Mathf.Exp(-t * decay * 0.6f) * 0.6f : 0f;
                d[i] = Mathf.Clamp((lp + rumble) * env * gain, -1f, 1f);
            }
            return Make("noise", d);
        }

        private static AudioClip Sweep(float seconds, float from, float to, float gain, bool noisy)
        {
            var n = (int)(seconds * Rate);
            var d = new float[n];
            var rng = new System.Random(7);
            float phase = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)n;
                var f = Mathf.Lerp(from, to, t);
                phase += f / Rate * Mathf.PI * 2f;
                var s = Mathf.Sin(phase) * 0.5f + (noisy ? (float)(rng.NextDouble() * 2 - 1) * 0.5f : 0f);
                d[i] = s * gain * Mathf.Sin(t * Mathf.PI);
            }
            return Make("sweep", d);
        }

        private static AudioClip Tone(float[] notes, float noteSeconds, float gain)
        {
            var per = (int)(noteSeconds * Rate);
            var d = new float[per * notes.Length];
            for (var k = 0; k < notes.Length; k++)
            for (var i = 0; i < per; i++)
            {
                var t = i / (float)Rate;
                var env = Mathf.Exp(-t * 9f) * Mathf.Min(1f, t * 300f);
                d[k * per + i] = (Mathf.Sin(t * notes[k] * Mathf.PI * 2f) + 0.3f * Mathf.Sin(t * notes[k] * 2f * Mathf.PI * 2f)) * env * gain;
            }
            return Make("tone", d);
        }

        /// <summary>Bell-like tone: inharmonic partials with a slow decay (cuts through gunfire without being harsh).</summary>
        private static AudioClip Bell(float[] notes, float noteSeconds, float gain)
        {
            var per = (int)(noteSeconds * Rate);
            var d = new float[per * notes.Length];
            for (var k = 0; k < notes.Length; k++)
            for (var i = 0; i < per; i++)
            {
                var t = i / (float)Rate;
                var f = notes[k];
                var env = Mathf.Exp(-t * 14f) * Mathf.Min(1f, t * 800f);
                var s = Mathf.Sin(t * f * Mathf.PI * 2f) + 0.5f * Mathf.Sin(t * f * 2.76f * Mathf.PI * 2f) * Mathf.Exp(-t * 25f)
                        + 0.25f * Mathf.Sin(t * f * 5.4f * Mathf.PI * 2f) * Mathf.Exp(-t * 40f);
                d[k * per + i] = Mathf.Clamp(s * env * gain * 0.6f, -1f, 1f);
            }
            return Make("bell", d);
        }

        private static AudioClip Hum(float seconds, float hz)
        {
            var n = (int)(seconds * Rate);
            var d = new float[n];
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)Rate;
                d[i] = (Mathf.Sin(t * hz * Mathf.PI * 2f) * 0.6f + Mathf.Sin(t * hz * 2.01f * Mathf.PI * 2f) * 0.25f) * (0.7f + 0.3f * Mathf.Sin(t * 12f * Mathf.PI * 2f)) * 0.3f;
            }
            return Make("hum", d);
        }

        // ------------------------------------------------------------------ playback

        private AudioSource Source()
        {
            foreach (var s in pool) if (!s.isPlaying) return s;
            var go = new GameObject("SFX");
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 2f;
            src.maxDistance = 70f;
            src.dopplerLevel = 0;
            pool.Add(src);
            return src;
        }

        public void Play(string clip, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            if (!clips.TryGetValue(clip, out var c) || pool.Count > 48 && AllBusy()) return;
            var s = Source();
            s.transform.position = position;
            s.clip = c;
            s.volume = volume;
            s.pitch = pitch * Random.Range(0.95f, 1.05f);
            s.loop = false;
            s.Play();
        }

        private bool AllBusy()
        {
            foreach (var s in pool) if (!s.isPlaying) return false;
            return true;
        }

        public void Play2D(string clip, float volume = 1f, float pitch = 1f)
        {
            if (clips.TryGetValue(clip, out var c)) ui.PlayOneShot(c, volume);
        }

        public void UiClick() => Play2D("click", 0.6f);

        public static string ShotFor(string model)
        {
            switch (model)
            {
                case "scattergun": case "shotgun": return "shot_heavy";
                case "rifle": return "shot_rifle";
                case "rocket": case "grenade": return "launch";
                case "melee": return "swing";
                default: return "shot_light";
            }
        }

        /// <summary>A looping source attached to something (minigun spin, heal beam hum).</summary>
        public AudioSource Loop(string clip, Transform attach, float volume)
        {
            var go = new GameObject("Loop " + clip);
            go.transform.SetParent(attach, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = clips.TryGetValue(clip, out var c) ? c : null;
            s.loop = true;
            s.spatialBlend = 1f;
            s.volume = volume;
            s.maxDistance = 30f;
            s.rolloffMode = AudioRolloffMode.Linear;
            return s;
        }
    }
}
