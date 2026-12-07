using System.Collections.Generic;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// Multi-kill callouts: kill again within <see cref="Tuning.Window"/> seconds of your last kill and the streak
    /// climbs - DOUBLE KILL, TRIPLE KILL, QUAD KILL, PENTA KILL, then UNSTOPPABLE. Each step fires everything at once,
    /// bigger every tier: a synthesized stinger (SoundBank "multikill&lt;tier&gt;"), an optional recorded sound bite,
    /// a callout that punches onto the HUD, a coloured flash at the visor edges, a title and a burst over the victim,
    /// and a rising rhythm of controller pulses. Scoped-rifle kills also earn style callouts (HEADSHOT, NO SCOPE,
    /// QUICKSCOPE, COLLATERAL, MIDAIR, LONG SHOT, with the distance). Purely client-side; every number is in <see cref="Tuning"/>.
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

            /// <summary>Style kills with a scoped rifle (owner 2026-12-05: sniping should be crazy fun), in priority
            /// order: the first that applies is the big title, the rest go on the line under it with the distance.
            /// Voice: the first of them that has a clip. The WARLORD pack has no line for most of these, so the closest
            /// ones stand in: no_scope says "Eradication", quickscope "Killshot", midair "Tango Down", long_shot
            /// "Precision Kill". Collateral has none.</summary>
            public static readonly (string Tag, Color Color, string Voice)[] Styles =
            {
                ("COLLATERAL", new Color(1f, 0.3f, 0.85f), "collateral"),   // one bullet, two or more kills
                ("NO SCOPE", new Color(1f, 0.55f, 0.1f), "no_scope"),       // shot without looking through the scope
                ("QUICKSCOPE", new Color(0.3f, 0.9f, 1f), "quickscope"),    // shot within SniperRifle.Tuning.QuickscopeWindow of scoping in
                ("MIDAIR", new Color(0.6f, 0.75f, 1f), "midair"),           // you were in the air
                ("HEADSHOT", new Color(1f, 0.25f, 0.2f), "headshot"),
                ("LONG SHOT", new Color(1f, 0.9f, 0.4f), "long_shot"),      // LongShot metres or more
            };
            public const float LongShot = 40f;      // m
            public const float StyleVolume = 0.85f;
            public const float StyleSeconds = 2f;
            public const int RainbowStyles = 3;     // this many style tags at once: rainbow title
        }

        /// <summary>How a kill was made, for style callouts (default = nothing special).</summary>
        public struct StyleKill
        {
            public bool Rifle, Headshot, NoScope, Quick, Midair;
            public float Distance;
        }

        public static IEnumerable<string> VoiceNames()
        {
            for (var i = 2; i < Tuning.Tiers.Length; i++) yield return Tuning.Tiers[i].Voice;
            foreach (var s in Tuning.Styles) yield return s.Voice;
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
        public void OnKill(Vector3 victimPos, StyleKill style = default)
        {
            var now = Time.time;
            streak = now - lastKill <= Tuning.Window ? streak + 1 : 1;
            lastKill = now;
            batchPos = victimPos;
            if (batchAt < 0f) { batchAt = now + Tuning.BatchTime; batchStyle = default; batchRifleKills = 0; }
            if (style.Rifle)
            {
                batchRifleKills++;
                batchStyle.Rifle = true;
                batchStyle.Headshot |= style.Headshot;
                batchStyle.NoScope |= style.NoScope;
                batchStyle.Quick |= style.Quick;
                batchStyle.Midair |= style.Midair;
                batchStyle.Distance = Mathf.Max(batchStyle.Distance, style.Distance);
            }
        }

        private StyleKill batchStyle;
        private int batchRifleKills;

        /// <summary>The style tags (index into Tuning.Styles) earned by the kills gathered in this batch.</summary>
        private List<int> StyleTags()
        {
            var tags = new List<int>();
            if (!batchStyle.Rifle) return tags;
            if (batchRifleKills >= 2) tags.Add(0);
            if (batchStyle.NoScope) tags.Add(1);
            if (batchStyle.Quick) tags.Add(2);
            if (batchStyle.Midair) tags.Add(3);
            if (batchStyle.Headshot) tags.Add(4);
            if (batchStyle.Distance >= Tuning.LongShot) tags.Add(5);
            return tags;
        }

        private string StyleLine(List<int> tags, int skip)
        {
            var parts = new List<string>();
            for (var i = skip; i < tags.Count; i++) parts.Add(Tuning.Styles[tags[i]].Tag);
            if (batchStyle.Rifle) parts.Add($"{Mathf.RoundToInt(batchStyle.Distance)} m");
            return string.Join("  ·  ", parts);
        }

        private void Celebrate()
        {
            var tags = StyleTags();
            if (streak < 2)
            {
                if (tags.Count > 0) FireStyle(tags, batchPos);
                else app.Sounds.Play2D("killding", 0.9f);
                return;
            }
            Fire(streak, batchPos, tags.Count > 0 ? StyleLine(tags, 0) : null);
        }

        /// <summary>A single style kill (HEADSHOT!, NO SCOPE! ...): chime, voice if there is one, callout, flash,
        /// title over the victim and a double pulse.</summary>
        private void FireStyle(List<int> tags, Vector3 victimPos)
        {
            var (tag, color, _) = Tuning.Styles[tags[0]];
            var title = tag + "!";
            var rainbow = tags.Count >= Tuning.RainbowStyles;
            app.Sounds.Play2D("killding", 0.7f);
            string voice = null;
            foreach (var i in tags) if (app.Sounds.Has("voice_" + Tuning.Styles[i].Voice)) { voice = "voice_" + Tuning.Styles[i].Voice; break; }
            app.Sounds.Play2D("style", voice != null ? Tuning.VolumeUnderVoice : Tuning.StyleVolume);
            if (voice != null) { pendingVoice = voice; voiceAt = Time.time + Tuning.VoiceDelay; }
            app.Hud.Callout(title, StyleLine(tags, 1), color, 1 + tags.Count, rainbow, Tuning.StyleSeconds);
            app.Hud.Flash(color, Tuning.FlashSeconds * 0.8f);
            app.Fx.CalloutText(victimPos, title, color);
            app.Fx.CritBurst(victimPos, color);
            pulses.Clear();
            var t0 = Time.time;
            pulses.Add((t0, 0.6f, 0.05f, false));
            pulses.Add((t0 + Tuning.PulseGap, 0.9f, 0.05f, false));
            pulses.Add((t0 + Tuning.PulseGap * 2f + 0.03f, 1f, 0.15f, true));
        }

        private void Fire(int kills, Vector3 victimPos, string sub = null)
        {
            var tierIndex = Mathf.Min(kills, Tuning.Tiers.Length - 1);
            var (title, color, voice) = Tuning.Tiers[tierIndex];
            var top = kills >= Tuning.TopTier;

            var hasVoice = app.Sounds.Has("voice_" + voice);
            app.Sounds.Play2D("multikill" + Mathf.Min(kills, Tuning.TopTier), hasVoice ? Tuning.VolumeUnderVoice : Tuning.Volume);
            if (hasVoice) { pendingVoice = "voice_" + voice; voiceAt = Time.time + Tuning.VoiceDelay; }

            app.Hud.Callout(title, sub ?? $"{kills} KILLS", color, tierIndex, top, Tuning.CalloutSeconds);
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
            batchStyle = default;
            batchRifleKills = 0;
        }
    }
}
