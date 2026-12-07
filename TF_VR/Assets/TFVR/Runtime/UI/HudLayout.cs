using System;
using System.Collections.Generic;
using TFVR.Shared;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>The parts of the in-game HUD you can move (Settings > HUD layout).</summary>
    public enum HudPart { Health, Ammo, Special, Timer, KillFeed, Announcements, Hints, Chat }

    /// <summary>Who sees a HUD part in VR. The numbers match _EyeMask in HudEye.shader.</summary>
    public enum HudEyes { Both = 0, Left = 1, Right = 2 }

    /// <summary>Where one HUD part sits in VR and who sees it.</summary>
    public struct HudPlacement
    {
        public float X;        // degrees to the right of straight ahead (negative = left)
        public float Y;        // degrees above straight ahead (negative = below)
        public float Distance; // m from your eyes. Doesn't change how big the part looks, only how near it feels
        public float Size;     // 1 = normal
        public HudEyes Eyes;

        public HudPlacement(float x, float y, float distance, float size = 1f, HudEyes eyes = HudEyes.Both)
        {
            X = x; Y = y; Distance = distance; Size = size; Eyes = eyes;
        }

        public bool SameAs(HudPlacement o) =>
            Mathf.Approximately(X, o.X) && Mathf.Approximately(Y, o.Y) && Mathf.Approximately(Distance, o.Distance) && Mathf.Approximately(Size, o.Size) && Eyes == o.Eyes;
    }

    /// <summary>
    /// The player's VR HUD layout: the defaults below plus whatever they changed. Only changes are saved, so better
    /// defaults in a later version still reach everyone who left a part alone.
    /// Owner 2026-12-06: bars and symbols work close up, anything you read belongs far away, and everything shows to
    /// both eyes (a part shown to one eye feels wrong as soon as it reaches toward the middle, where both eyes look).
    /// Kill feed at the top, timer at the bottom.
    /// </summary>
    public sealed class HudLayout
    {
        public const float MaxX = 45f, MaxY = 35f;
        public const float MinDistance = 0.3f, MaxDistance = 20f;
        public const float MinSize = 0.5f, MaxSize = 2f;

        private const float Near = 0.7f, Far = 20f; // m

        public sealed class Info
        {
            public HudPart Part;
            public string Name;
            public HudPlacement Default;
        }

        public static readonly Info[] Parts =
        {
            new Info { Part = HudPart.Health, Name = "Health", Default = new HudPlacement(-24f, -17f, Near) },
            new Info { Part = HudPart.Ammo, Name = "Ammo", Default = new HudPlacement(24f, -17f, Near) },
            new Info { Part = HudPart.Special, Name = "Charge", Default = new HudPlacement(24f, -10f, Near) },
            new Info { Part = HudPart.Timer, Name = "Timer", Default = new HudPlacement(0f, -16f, Far) },
            new Info { Part = HudPart.KillFeed, Name = "Kill feed", Default = new HudPlacement(0f, 21f, Far) },
            new Info { Part = HudPart.Announcements, Name = "Messages", Default = new HudPlacement(19f, 3f, Far) },
            new Info { Part = HudPart.Hints, Name = "Hints", Default = new HudPlacement(-19f, 8f, Far) },
            new Info { Part = HudPart.Chat, Name = "Chat", Default = new HudPlacement(-20f, -5f, Far) },
        };

        private readonly Dictionary<HudPart, HudPlacement> changed = new Dictionary<HudPart, HudPlacement>();

        public static Info Of(HudPart part) => Array.Find(Parts, p => p.Part == part);

        public HudPlacement this[HudPart part]
        {
            get => changed.TryGetValue(part, out var p) ? p : Of(part).Default;
            set
            {
                value.X = Mathf.Clamp(value.X, -MaxX, MaxX);
                value.Y = Mathf.Clamp(value.Y, -MaxY, MaxY);
                value.Distance = Mathf.Clamp(value.Distance, MinDistance, MaxDistance);
                value.Size = Mathf.Clamp(value.Size, MinSize, MaxSize);
                if (value.SameAs(Of(part).Default)) changed.Remove(part);
                else changed[part] = value;
            }
        }

        public void Reset(HudPart part) => changed.Remove(part);
        public void ResetAll() => changed.Clear();

        public JsonValue ToJson()
        {
            var j = JsonValue.NewObject();
            foreach (var kv in changed)
                j.Set(kv.Key.ToString(), JsonValue.NewObject().Set("x", kv.Value.X).Set("y", kv.Value.Y).Set("distance", kv.Value.Distance)
                    .Set("size", kv.Value.Size).Set("eyes", kv.Value.Eyes.ToString()));
            return j;
        }

        public static HudLayout FromJson(JsonValue j)
        {
            var layout = new HudLayout();
            foreach (var info in Parts)
            {
                var p = j[info.Part.ToString()];
                var d = info.Default;
                if (!Enum.TryParse<HudEyes>(p["eyes"].AsString(""), out var eyes)) eyes = d.Eyes;
                layout[info.Part] = new HudPlacement(p["x"].AsFloat(d.X), p["y"].AsFloat(d.Y), p["distance"].AsFloat(d.Distance), p["size"].AsFloat(d.Size), eyes);
            }
            return layout;
        }
    }
}
