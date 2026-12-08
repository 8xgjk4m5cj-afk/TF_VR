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
            clips["shot_rifle"] = Noise(0.9f, 5.5f, 1f, 0.6f, 65f); // long, booming crack with a rolling tail
            // Sniper rifles: the bolt racking after each shot, a soft ping at full charge, and the style-kill chime
            // (HEADSHOT / NO SCOPE / QUICKSCOPE / COLLATERAL ..., see MultiKill).
            clips["bolt"] = Noise(0.08f, 55f, 0.85f, 0.85f, 320f);
            clips["charged"] = Tone(new[] { 988f, 1480f }, 0.05f, 0.25f);
            clips["style"] = Bell(new[] { 1047f, 1568f, 2093f, 3136f }, 0.55f, 0.6f);
            clips["launch"] = Sweep(0.45f, 900f, 180f, 0.5f, true);
            clips["explosion"] = Noise(1.1f, 4f, 1f, 0.95f, 55f);
            clips["swing"] = Sweep(0.18f, 500f, 1400f, 0.3f, true);
            clips["slide"] = Sweep(0.5f, 260f, 90f, 0.35f, true); // landing slide (PlayerMotor)
            clips["thud"] = Noise(0.16f, 25f, 0.9f, 0.85f, 70f);
            clips["clank"] = Bell(new[] { 311f }, 0.35f, 0.9f); // something stopped by a hand-held shield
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
            // Critical hits: a bright three-note chime for the attacker and a sharp zap on crit shots.
            clips["crit"] = Bell(new[] { 1319f, 1976f, 2637f }, 0.4f, 0.65f);
            clips["critshot"] = Tone(new[] { 1760f, 880f }, 0.06f, 0.35f);
            // Heal beam charges: full; crits (Fury) or protection (Guardian) starting; either of them over.
            clips["charge_ready"] = Bell(new[] { 784f, 1175f, 1568f }, 0.3f, 0.5f);
            clips["charge_crits"] = Tone(new[] { 523f, 659f, 784f, 1047f }, 0.09f, 0.5f);
            clips["charge_protect"] = Bell(new[] { 262f, 392f, 523f, 784f }, 0.5f, 0.65f);
            clips["charge_over"] = Tone(new[] { 784f, 523f, 392f }, 0.09f, 0.4f);
            clips["killding"] = Bell(new[] { 1568f, 2349f }, 0.16f, 0.55f);
            // Hands-on reload: a shell/rocket clunking in, and a magazine seating.
            clips["load"] = Noise(0.09f, 45f, 0.8f, 0.7f, 220f);
            clips["mag_in"] = Noise(0.12f, 35f, 0.9f, 0.55f, 160f);
            // Multi-kill stingers (MultiKill.cs): one per tier, each bigger and a step higher than the last. They are
            // heavy to synthesize, so the samples are computed on a worker thread and turned into clips in Update.
            for (var tier = 2; tier <= MultiKill.Tuning.TopTier; tier++)
            {
                var t = tier;
                building.Add(("multikill" + t, System.Threading.Tasks.Task.Run(() => Fanfare(t))));
            }
        }

        private readonly List<(string name, System.Threading.Tasks.Task<float[]> task)> building = new List<(string, System.Threading.Tasks.Task<float[]>)>();

        private void Update()
        {
            for (var i = building.Count - 1; i >= 0; i--)
            {
                var (name, task) = building[i];
                if (!task.IsCompleted) continue;
                building.RemoveAt(i);
                if (task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) clips[name] = Make(name, task.Result);
                else Debug.LogWarning($"Could not build sound {name}: {task.Exception?.GetBaseException().Message}");
            }
        }

        // ------------------------------------------------------------------ custom sound bites

        /// <summary>
        /// Recorded sound bites (the announcer saying "Double kill!"), registered as "voice_&lt;name&gt;". The bundled ones
        /// live in Resources/TFVR/Callouts/&lt;name&gt;; a &lt;name&gt;.wav / .ogg / .mp3 in a "Callouts" folder next to the
        /// game's .exe (or in the game's save folder) replaces the bundled clip, so anyone can drop their own in.
        /// </summary>
        public System.Collections.IEnumerator LoadCallouts(IEnumerable<string> names)
        {
            var folders = new List<string> { System.IO.Path.Combine(Application.persistentDataPath, "Callouts") };
            var gameDir = System.IO.Path.GetDirectoryName(Application.dataPath);
            if (!string.IsNullOrEmpty(gameDir)) folders.Insert(0, System.IO.Path.Combine(gameDir, "Callouts"));
            foreach (var name in names)
            {
                // The bundled clip first, so it's ready at once; a file next to the game then replaces it.
                var res = Resources.Load<AudioClip>("TFVR/Callouts/" + name);
                if (res != null) clips["voice_" + name] = res;
                foreach (var folder in folders)
                {
                    string file = null;
                    var type = AudioType.UNKNOWN;
                    foreach (var (ext, t) in new[] { (".wav", AudioType.WAV), (".ogg", AudioType.OGGVORBIS), (".mp3", AudioType.MPEG) })
                    {
                        var f = System.IO.Path.Combine(folder, name + ext);
                        if (System.IO.File.Exists(f)) { file = f; type = t; break; }
                    }
                    if (file == null) continue;
                    using (var req = UnityEngine.Networking.UnityWebRequestMultimedia.GetAudioClip(new System.Uri(file).AbsoluteUri, type))
                    {
                        yield return req.SendWebRequest();
                        if (req.result == UnityEngine.Networking.UnityWebRequest.Result.Success)
                        {
                            var clip = UnityEngine.Networking.DownloadHandlerAudioClip.GetContent(req);
                            if (clip != null) { clips["voice_" + name] = clip; Debug.Log($"Sound bite loaded: {file}"); }
                        }
                        else Debug.LogWarning($"Could not load sound bite {file}: {req.error}");
                    }
                    break;
                }
            }
        }

        public bool Has(string clip) => clips.ContainsKey(clip);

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

        /// <summary>
        /// Multi-kill stinger, built to feel like a jackpot:
        ///  1. an instant sub "thump" you feel in the chest (the payoff lands on the frame of the kill),
        ///  2. a fast rising arpeggio of bright, fat (three detuned saws) notes - one more note per tier,
        ///  3. a held major chord with a little vibrato that rings out,
        ///  4. from triple kill up: sparkles on top; from quad kill up: a cymbal-like crash.
        /// Each tier is transposed two semitones higher than the one before, so the streak audibly climbs.
        /// </summary>
        /// <remarks>Pure maths (runs on a worker thread): returns the samples; the clip is made on the main thread.</remarks>
        private static float[] Fanfare(int tier)
        {
            const float Pi2 = Mathf.PI * 2f;
            var seconds = 1.5f + 0.1f * tier;
            var n = (int)(seconds * Rate);
            var d = new float[n];
            var rng = new System.Random(1000 + tier);
            var root = 523.25f * Mathf.Pow(2f, 2f * (tier - 2) / 12f); // C5, then D5, E5, F#5 ...
            int[] steps = { 0, 4, 7, 12, 16, 19, 24, 28 };              // major arpeggio climbing octaves
            var notes = Mathf.Min(tier + 1, steps.Length);
            const float NoteGap = 0.062f;
            var finalAt = 0.02f + (notes - 1) * NoteGap;

            float Saw(float f, float t)
            {
                var s = 0f;
                for (var h = 1; h <= 6; h++) s += Mathf.Sin(Pi2 * f * h * t) / h;
                return s * 0.55f;
            }
            void Add(int at, float value) { if (at >= 0 && at < n) d[at] += value; }

            // 1. Thump: a sine diving from ~155 Hz to 45 Hz, plus a tiny click for attack.
            var thumpN = (int)(0.35f * Rate);
            float phase = 0;
            for (var i = 0; i < thumpN; i++)
            {
                var t = i / (float)Rate;
                phase += (45f + 110f * Mathf.Exp(-t * 18f)) / Rate * Pi2;
                Add(i, Mathf.Sin(phase) * Mathf.Exp(-t * 9f) * (0.9f + 0.05f * tier) + (float)(rng.NextDouble() * 2 - 1) * Mathf.Exp(-t * 300f) * 0.35f);
            }

            // 2 + 3. Arpeggio; the last note holds and a lower chord swells under it.
            for (var k = 0; k < notes; k++)
            {
                var start = 0.02f + k * NoteGap;
                var last = k == notes - 1;
                var f = root * Mathf.Pow(2f, steps[k] / 12f);
                var len = last ? seconds - start : 0.24f;
                var s0 = (int)(start * Rate);
                var count = (int)(len * Rate);
                for (var i = 0; i < count; i++)
                {
                    var t = i / (float)Rate;
                    var env = Mathf.Min(1f, t * 330f) * Mathf.Exp(-t * (last ? 2.4f : 9f));
                    var vib = last ? 1f + 0.004f * Mathf.Sin(Pi2 * 5.5f * t) * Mathf.Min(1f, t * 3f) : 1f;
                    var ff = f * vib;
                    var v = (Saw(ff * 0.994f, t) + Saw(ff, t) + Saw(ff * 1.006f, t)) * 0.33f
                            + 0.35f * Mathf.Sin(Pi2 * ff * 2f * t) * Mathf.Exp(-t * 14f); // bell-like ping on top
                    Add(s0 + i, v * env * 0.42f);
                }
                if (!last) continue;
                foreach (var semis in new[] { -12, -8, -5 })
                {
                    var cf = root * Mathf.Pow(2f, semis / 12f);
                    for (var i = 0; i < count; i++)
                    {
                        var t = i / (float)Rate;
                        var env = Mathf.Min(1f, t * 60f) * Mathf.Exp(-t * 2f);
                        Add(s0 + i, (Saw(cf * 0.997f, t) + Saw(cf * 1.003f, t)) * 0.5f * env * 0.2f);
                    }
                }
            }

            // 4. Sparkles (triple and up): short high pings scattered over the tail.
            for (var p = 0; p < (tier - 2) * 7; p++)
            {
                var at = (int)((0.12f + (float)rng.NextDouble() * 0.9f) * Rate);
                var f = 2200f + (float)rng.NextDouble() * 2600f;
                for (var i = 0; i < (int)(0.12f * Rate); i++)
                {
                    var t = i / (float)Rate;
                    Add(at + i, Mathf.Sin(Pi2 * f * t) * Mathf.Exp(-t * 32f) * 0.09f);
                }
            }

            // Crash (quad and up): bright filtered noise that blooms on the final chord.
            if (tier >= 4)
            {
                var at = (int)(finalAt * Rate);
                float prev = 0;
                for (var i = 0; i < (int)(1.1f * Rate); i++)
                {
                    var t = i / (float)Rate;
                    var white = (float)(rng.NextDouble() * 2 - 1);
                    var high = white - prev; // crude high-pass: keeps the hiss, drops the rumble
                    prev = white;
                    Add(at + i, high * Mathf.Min(1f, t * 200f) * Mathf.Exp(-t * 3.5f) * 0.16f);
                }
            }

            // Glue: soft saturation for loudness, then normalise to just under full scale.
            var peak = 0f;
            for (var i = 0; i < n; i++)
            {
                d[i] = (float)System.Math.Tanh(d[i] * 1.5f);
                peak = Mathf.Max(peak, Mathf.Abs(d[i]));
            }
            if (peak > 0f) for (var i = 0; i < n; i++) d[i] *= 0.92f / peak;
            // Short fade at the very end so nothing clicks.
            var fade = Rate / 50;
            for (var i = 0; i < fade && i < n; i++) d[n - 1 - i] *= i / (float)fade;
            return d;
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

        /// <summary>The announcer: one voice at a time (a newer line cuts off the older one), with its own pitch.</summary>
        public void PlayVoice(string clip, float volume = 1f, float pitch = 1f)
        {
            if (!clips.TryGetValue(clip, out var c)) return;
            if (voice == null)
            {
                voice = gameObject.AddComponent<AudioSource>();
                voice.spatialBlend = 0f;
                voice.playOnAwake = false;
                voice.priority = 0; // never dropped when many sounds play
            }
            voice.Stop();
            voice.clip = c;
            voice.volume = volume;
            voice.pitch = pitch;
            voice.Play();
        }

        private AudioSource voice;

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
