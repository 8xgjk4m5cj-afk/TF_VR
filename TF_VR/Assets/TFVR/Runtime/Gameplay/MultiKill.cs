using System.Collections.Generic;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// Multi-kill callouts: kill again within <see cref="Tuning.Window"/> seconds of your last kill and the streak
    /// climbs - DOUBLE KILL, TRIPLE KILL, QUAD KILL, PENTA KILL, then UNSTOPPABLE. Each step fires everything at once,
    /// bigger every tier: a synthesized stinger (SoundBank "multikill&lt;tier&gt;"), an optional recorded sound bite,
    /// a callout that punches onto the HUD, a coloured flash at the visor edges, a title and a burst over the victim,
    /// and a rising rhythm of controller pulses. Purely client-side; every number is in <see cref="Tuning"/>.
    /// </summary>
    public sealed class MultiKill
    {
        public static class Tuning
        {
            public const float Window = 1f;            // s after a kill in which the next one extends the streak (owner: 1 s)
            public const float BatchTime = 0.08f;      // s: kills this close together (one blast) are celebrated once
            public const int TopTier = 6;              // highest tier with its own stinger (6+ = UNSTOPPABLE)
            public const float Volume = 1f;            // stinger volume when there is no announcer clip
            public const float VolumeUnderVoice = 0.55f; // stinger volume under the announcer, so the words are clear
            public const float VoiceDelay = 0.12f;     // s after the stinger's thump before the announcer speaks
            public const float VoiceVolume = 1f;
            public const float VoicePitch = 0.9f;      // < 1 = deeper (and slightly slower) announcer
            public const float CalloutSeconds = 2.4f;  // how long the HUD callout stays
            public const float FlashSeconds = 0.45f;   // visor-edge flash
            public const float PulseGap = 0.075f;      // s between controller pulses (one pulse per kill in the streak)

            /// <summary>Per tier (index = kills in the streak; 6 and up use the last entry): title, colour, and the
            /// announcer clip (see SoundBank.LoadCallouts). The bundled deep-voiced announcer is the WARLORD pack by
            /// VoiceBosch (docs/CREDITS.md) in Resources/TFVR/Callouts; a Callouts/&lt;name&gt;.wav next to the
            /// game replaces it.</summary>
            public static readonly (string Title, Color Color, string Voice)[] Tiers =
            {
                default, default,
                ("DOUBLE KILL", new Color(1f, 0.83f, 0.22f), "double_kill"),
                ("TRIPLE KILL", new Color(1f, 0.52f, 0.12f), "triple_kill"),
                ("RAMPAGE", new Color(1f, 0.26f, 0.58f), "rampage"),
                ("ANNIHILATION", new Color(0.72f, 0.36f, 1f), "annihilation"),
                ("UNSTOPPABLE", new Color(0.35f, 0.95f, 1f), "unstoppable"),
            };
        }

        public static IEnumerable<string> VoiceNames()
        {
            for (var i = 2; i < Tuning.Tiers.Length; i++) yield return Tuning.Tiers[i].Voice;
        }

        private readonly GameApp app;
        private int streak;
        private float lastKill = -100f;
        private readonly List<(float at, float amp, float dur, bool both)> pulses = new List<(float, float, float, bool)>();
        private string pendingVoice;
        private float voiceAt;
        private float batchAt = -1f;   // when the kills gathered so far get celebrated (-1 = none waiting)
        private Vector3 batchPos;

        public MultiKill(GameApp app) => this.app = app;

        /// <summary>Kills in the current streak (1 = a single kill so far).</summary>
        public int Streak => Time.time - lastKill <= Tuning.Window ? streak : 0;

        /// <summary>The local player killed someone. Kills arriving together (one rocket, three bodies) are gathered
        /// for <see cref="Tuning.BatchTime"/> and celebrated once, at the highest tier reached: the kill ding for a
        /// lone kill, the multi-kill stinger otherwise.</summary>
        public void OnKill(Vector3 victimPos)
        {
            var now = Time.time;
            streak = now - lastKill <= Tuning.Window ? streak + 1 : 1;
            lastKill = now;
            batchPos = victimPos;
            if (batchAt < 0f) batchAt = now + Tuning.BatchTime;
        }

        private void Celebrate()
        {
            if (streak < 2) { app.Sounds.Play2D("killding", 0.9f); return; }
            Fire(streak, batchPos);
        }

        private void Fire(int kills, Vector3 victimPos)
        {
            var tierIndex = Mathf.Min(kills, Tuning.Tiers.Length - 1);
            var (title, color, voice) = Tuning.Tiers[tierIndex];
            var top = kills >= Tuning.TopTier;

            var hasVoice = app.Sounds.Has("voice_" + voice);
            app.Sounds.Play2D("multikill" + Mathf.Min(kills, Tuning.TopTier), hasVoice ? Tuning.VolumeUnderVoice : Tuning.Volume);
            if (hasVoice) { pendingVoice = "voice_" + voice; voiceAt = Time.time + Tuning.VoiceDelay; }

            app.Hud.Callout(title, $"{kills} KILLS", color, tierIndex, top, Tuning.CalloutSeconds);
            app.Hud.Flash(color, Tuning.FlashSeconds);

            app.Fx.CalloutText(victimPos, title, color);
            app.Fx.CritBurst(victimPos, color);

            // Controller: one pulse per kill in the streak, getting stronger, then a big both-hands hit.
            pulses.Clear();
            var t0 = Time.time;
            for (var i = 0; i < kills; i++)
                pulses.Add((t0 + i * Tuning.PulseGap, Mathf.Lerp(0.45f, 0.85f, i / Mathf.Max(1f, kills - 1f)), 0.05f, false));
            pulses.Add((t0 + kills * Tuning.PulseGap + 0.03f, 1f, 0.18f + 0.03f * Mathf.Min(kills, 6), true));
        }

        /// <summary>Called every frame by the session.</summary>
        public void Update()
        {
            var now = Time.time;
            if (batchAt >= 0f && now >= batchAt) { batchAt = -1f; Celebrate(); }
            for (var i = 0; i < pulses.Count; i++)
            {
                if (pulses[i].at > now) continue;
                var p = pulses[i];
                app.Haptic(p.amp, p.dur, p.both);
                pulses.RemoveAt(i--);
            }
            if (pendingVoice != null && now >= voiceAt)
            {
                app.Sounds.PlayVoice(pendingVoice, Tuning.VoiceVolume, Tuning.VoicePitch);
                pendingVoice = null;
            }
        }

        public void Reset()
        {
            streak = 0;
            lastKill = -100f;
            pulses.Clear();
            pendingVoice = null;
            batchAt = -1f;
        }
    }
}
