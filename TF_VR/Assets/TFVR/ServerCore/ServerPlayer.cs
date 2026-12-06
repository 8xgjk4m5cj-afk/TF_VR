using System;
using System.Collections.Generic;
using TFVR.Server.Net;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed class WeaponState
    {
        public int WeaponIndex = -1;
        public WeaponDef Def;
        public int Clip;
        public int Reserve;
        public float NextFire;
        public float ReloadEnd;
        public float SpinUp;      // seconds spun up
        public float LastFire = -100f;
        public float NextInsertAt;  // hands-on reload rate limit

        public bool Reloading => ReloadEnd > 0;

        public void Fill()
        {
            if (Def == null) return;
            Clip = Def.ClipSize;
            Reserve = Def.MaxReserve;
            ReloadEnd = 0;
        }
    }

    /// <summary>Hitbox sample for lag compensation.</summary>
    public struct HitboxSample
    {
        public float Time;
        public Vec3 Feet;
        public Vec3 Head;
        public bool Alive;
        public float Scale;   // body size (0 = 1)
        public float Radius => GameConstants.PlayerRadius * (Scale > 0 ? Scale : 1f);
        public float HeadRadius => GameConstants.HeadRadius * (Scale > 0 ? Scale : 1f);
    }

    public sealed class ServerPlayer
    {
        public byte Id;
        public string Name = "player";
        public string Guid = "";
        public ClientConnection Conn;
        public bool IsBot;
        public bool IsAdmin;
        public ClientPlatform Platform;
        public string Address = "";
        public float ConnectedAt;

        /// <summary>Handshake done and the client has loaded the current map.</summary>
        public bool InGame;
        public string LoadedMapHash = "";

        public Team Team = Team.Unassigned;
        public int ClassIndex = -1;
        public int DesiredClass = -1;
        /// <summary>Chosen weapon index per slot for <see cref="DesiredClass"/> (-1 = stock). Applied at spawn.</summary>
        public readonly int[] Loadout = { -1, -1, -1 };

        // Barrier wall (ClassDef.ShieldArc): hit points, raised/broken, and the brief resist after it breaks.
        public float ShieldHp;
        public bool ShieldUp, ShieldBroken;
        public float ShieldResistUntil = -1;
        public bool AltWasDown; // for alt-fire press detection
        public bool Alive;
        public float Health;
        public int MaxHealth = 100;
        public float RespawnAt = -1;
        public float DiedAt;
        public float SpawnedAt;
        public float LastDamagedAt = -100;
        public float LastAttackAt = -100;

        public PlayerPose Pose;
        public Vec3 LastValidPosition;
        public byte ActiveSlot;
        public StateButtons Buttons;
        public uint LastStateSeq;
        public float LastStateTime;
        public float RenderTime;
        public float ImpulseAllowanceUntil;
        public float MatchedSpeed, MatchedSpeedUntil; // heal beam: run as fast as the patient
        public float ImpulseSpeedAllowance;  // m/s of extra movement allowed after knockback
        public int SpeedViolations;
        public byte TeleportId;
        public float LastAcceptedPoseAt;
        public float NoUdpSince = -1;

        public readonly WeaponState[] Weapons = { new WeaponState(), new WeaponState(), new WeaponState() };
        public ServerPlayer HealTarget;
        public float HealTargetLostAt;
        public float HealingDone;
        public float ResupplyCooldownUntil;
        public FlagObjective CarriedFlag;

        public int Kills, Deaths, Assists, Captures, Defenses;
        public int KillStreak;
        public int Score => Kills + Captures * 2 + Defenses + Assists / 2 + (int)(HealingDone / 600f);

        public float PingMs;
        public float LastHeard;
        public float LastPingAt;
        public bool InfoDirty = true;
        public float ChatAllowance = 4;
        public float LastChatAt;
        public float IdleSince;

        public BotBrain Bot;
        public readonly Dictionary<byte, float> RecentDamagers = new Dictionary<byte, float>();

        private readonly HitboxSample[] history = new HitboxSample[64];
        private int historyHead;
        private int historyCount;

        public bool HasFlag => CarriedFlag != null;
        public bool Playing => InGame && Teams.IsPlaying(Team);
        public Vec3 Feet => Pose.Position;
        /// <summary>Body size from the class (1 = normal). Scales hitboxes up from the feet.</summary>
        public float BodyScale = 1f;
        public Vec3 HeadWorld => Pose.Position + Pose.HeadPos * BodyScale;
        public Vec3 Center => Pose.Position + new Vec3(0, 0.9f * BodyScale, 0);
        /// <summary>Current hitbox (no lag compensation).</summary>
        public HitboxSample Hitbox => new HitboxSample { Feet = Pose.Position, Head = HeadWorld, Alive = Alive, Scale = BodyScale };

        /// <summary>The hand without the weapon (whichever hand is farther from the aim ray origin).</summary>
        public void OffHand(out Vec3 position, out Vec3 forward)
        {
            var leftIsOff = Vec3.Distance(Pose.LeftPos, Pose.AimPos) > Vec3.Distance(Pose.RightPos, Pose.AimPos);
            position = Pose.Position + (leftIsOff ? Pose.LeftPos : Pose.RightPos);
            forward = (leftIsOff ? Pose.LeftRot : Pose.RightRot).Forward;
        }
        /// <summary>This player's barrier wall right now (false if it isn't raised or their class has none).</summary>
        public bool Shield(ClassDef cls, out ShieldWall wall)
        {
            wall = default;
            if (!ShieldUp || !Alive) return false;
            OffHand(out _, out var fwd);
            return ShieldWall.For(cls, Pose.Position, HeadWorld, fwd, out wall);
        }

        public WeaponState Active => ActiveSlot < Weapons.Length ? Weapons[ActiveSlot] : null;

        public string DisplayName => string.IsNullOrEmpty(Name) ? $"player{Id}" : Name;

        public void RecordHistory(float time)
        {
            history[historyHead] = new HitboxSample { Time = time, Feet = Pose.Position, Head = HeadWorld, Alive = Alive, Scale = BodyScale };
            historyHead = (historyHead + 1) % history.Length;
            if (historyCount < history.Length) historyCount++;
        }

        public void ClearHistory() { historyCount = 0; historyHead = 0; }

        /// <summary>Where this player's hitboxes were at <paramref name="time"/> (interpolated).</summary>
        public HitboxSample SampleAt(float time)
        {
            if (historyCount == 0) return new HitboxSample { Time = time, Feet = Pose.Position, Head = HeadWorld, Alive = Alive, Scale = BodyScale };
            var newer = history[(historyHead - 1 + history.Length) % history.Length];
            if (time >= newer.Time) return newer; // at or after the latest tick
            for (var i = 1; i < historyCount; i++)
            {
                var s = history[(historyHead - 1 - i + history.Length) % history.Length];
                if (s.Time <= time)
                {
                    var span = newer.Time - s.Time;
                    var t = span > 1e-5f ? (time - s.Time) / span : 1f;
                    return new HitboxSample
                    {
                        Time = time,
                        Feet = Vec3.Lerp(s.Feet, newer.Feet, t),
                        Head = Vec3.Lerp(s.Head, newer.Head, t),
                        Alive = t < 0.5f ? s.Alive : newer.Alive,
                        Scale = newer.Scale,
                    };
                }
                newer = s;
            }
            return newer; // older than our history window: use the oldest sample
        }

        /// <summary>Body capsule from a hitbox sample: (bottom, top) centers, radius s.Radius.</summary>
        public static void Capsule(HitboxSample s, out Vec3 bottom, out Vec3 top)
        {
            bottom = s.Feet + new Vec3(0, s.Radius, 0);
            var headY = Math.Max(s.Head.y - 0.25f * (s.Scale > 0 ? s.Scale : 1f), bottom.y + 0.1f);
            top = new Vec3(s.Feet.x, headY, s.Feet.z);
        }

        public PlayerInfoEntry ToInfo() => new PlayerInfoEntry
        {
            Id = Id, Name = DisplayName, Team = Team, ClassId = ClassIndex < 0 ? Protocol.NoClass : (byte)ClassIndex,
            IsBot = IsBot, IsAdmin = IsAdmin, Platform = Platform, Ping = (ushort)Math.Min(9999, Math.Max(0, PingMs)),
            Score = (short)Score, Kills = (short)Kills, Deaths = (short)Deaths, Assists = (short)Assists, Captures = (short)Captures, Alive = Alive,
        };

        public void Send(byte[] frame) => Conn?.Send(frame);
    }
}
