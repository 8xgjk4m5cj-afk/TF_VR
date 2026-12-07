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
        public int RefusedInserts;  // hand reloads refused in a row (logged when it keeps happening)

        public bool Reloading => ReloadEnd > 0;

        public void Fill()
        {
            if (Def == null) return;
            Clip = Def.ClipSize;
            Reserve = Def.MaxReserve;
            ReloadEnd = 0;
            NextInsertAt = 0;
            RefusedInserts = 0;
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
        public HandShieldSpec Held;  // the hand-held shield they have out (null = none) ...
        public Vec3 HeldAt;          // ... the hand that holds it, in the world ...
        public Quat HeldFacing;      // ... and where that hand points
        public float Radius => GameConstants.PlayerRadius * (Scale > 0 ? Scale : 1f);
        public float HeadRadius => GameConstants.HeadRadius * (Scale > 0 ? Scale : 1f);

        /// <summary>Does a ray hit the front of the shield they hold?</summary>
        public bool ShieldRay(Vec3 origin, Vec3 dir, float pad, out float t)
        {
            t = -1f;
            return Alive && Held != null && HandShield.For(Held, HeldAt, HeldFacing, Scale > 0 ? Scale : 1f).Ray(origin, dir, pad, out t);
        }

        /// <summary>Does the shield they hold stand between a blast or a swing and <paramref name="target"/>?</summary>
        public bool ShieldBlocks(Vec3 from, Vec3 target) =>
            Alive && Held != null && HandShield.For(Held, HeldAt, HeldFacing, Scale > 0 ? Scale : 1f).Blocks(from, target);
    }

    public sealed class ServerPlayer
    {
        public byte Id;
        public string Name = "player";
        public string Guid = "";
        public ClientConnection Conn;
        public bool IsBot;
        public bool IsAdmin;
        /// <summary>The person running this server from inside the game ("Create Server").</summary>
        public bool IsHost;
        public Cheats Cheats;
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

        // Barrier shield (WeaponDef.Shield, from a weapon in the loadout): energy bar, open/closed, the forced
        // cooldown after it empties, the brief resist after it breaks, and where it points (smoothed).
        public ShieldSpec ShieldSpec;      // null = no shield this life
        public int ShieldWeapon = -1;      // weapon index that gives it
        public float ShieldHp;             // energy
        public bool ShieldUp, ShieldBroken;
        public float ShieldCooldownUntil = -1, ShieldRegenAt = -1, ShieldResistUntil = -1;
        public ShieldAim ShieldAim;
        public bool ShieldWasHeld;         // shield button last tick: it takes a fresh press to open
        public bool SpecialWasDown;        // for Special-button press detection

        // Heal beam charge (WeaponDef.BeamCharge): 0..1, filled by healing. Once used (On) it runs down to 0.
        public float BeamCharge;
        public bool BeamChargeOn;
        // A charged Guardian Beam, their own or a teammate's: nothing hurts them until then.
        public float ProtectedUntil = -1;
        public ServerPlayer ProtectedBy;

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
        public int Corrections;              // times the movement check moved them back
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
        public HitboxSample Hitbox
        {
            get
            {
                var hand = Pose.SeenByOthers((Buttons & StateButtons.LeftHanded) != 0); // "right" = the hand with the weapon
                return new HitboxSample
                {
                    Feet = Pose.Position, Head = HeadWorld, Alive = Alive, Scale = BodyScale,
                    Held = Active?.Def?.HandShield, HeldAt = Pose.Position + hand.RightPos * BodyScale, HeldFacing = hand.RightRot,
                };
            }
        }

        /// <summary>The hand without the weapon (whichever hand is farther from the aim ray origin).</summary>
        public void OffHand(out Vec3 position, out Vec3 forward)
        {
            var leftIsOff = Vec3.Distance(Pose.LeftPos, Pose.AimPos) > Vec3.Distance(Pose.RightPos, Pose.AimPos);
            position = Pose.Position + (leftIsOff ? Pose.LeftPos : Pose.RightPos);
            forward = (leftIsOff ? Pose.LeftRot : Pose.RightRot).Forward;
        }
        /// <summary>This player's barrier shield right now (false if it isn't open or they have none).</summary>
        public bool Shield(out ShieldWall wall)
        {
            wall = default;
            if (!ShieldUp || !Alive || ShieldSpec == null) return false;
            if (!ShieldAim.Valid) StepShieldAim(0f);
            wall = ShieldWall.For(ShieldSpec, Pose.Position, HeadWorld, ShieldAim);
            return true;
        }

        /// <summary>Moves the shield toward the off hand (smoothed like a turret). Called every tick while open.</summary>
        public void StepShieldAim(float dt)
        {
            if (ShieldSpec == null) return;
            OffHand(out _, out var fwd);
            ShieldAim.Step(ShieldSpec, fwd, ShieldWall.Lean(Pose.Position, HeadWorld), dt);
        }

        public bool Protected(float now) => Alive && now < ProtectedUntil;

        public WeaponState Active => ActiveSlot < Weapons.Length ? Weapons[ActiveSlot] : null;

        public string DisplayName => string.IsNullOrEmpty(Name) ? $"player{Id}" : Name;

        public void RecordHistory(float time)
        {
            var now = Hitbox;
            now.Time = time;
            history[historyHead] = now;
            historyHead = (historyHead + 1) % history.Length;
            if (historyCount < history.Length) historyCount++;
        }

        public void ClearHistory() { historyCount = 0; historyHead = 0; }

        /// <summary>
        /// The server clock starts again at 0 on every map, so every time remembered from the old map must too. Left
        /// alone it lies the whole length of that map in the future: hand reloads were refused and chat was "too fast"
        /// for half an hour (found 2026-12-06). A new time field belongs in here; TFVR.Tests fails if one is missed.
        /// </summary>
        public void RestartClock(float oldNow)
        {
            ConnectedAt -= oldNow; // "connected for" keeps counting across maps
            // Counted from the start of the new map (LastHeard: a full sv_timeout to load it).
            LastHeard = IdleSince = LastChatAt = LastPingAt = LastStateTime = LastAcceptedPoseAt = RenderTime = 0;
            if (NoUdpSince >= 0) NoUdpSince = 0;
            // Over and done with.
            DiedAt = SpawnedAt = ResupplyCooldownUntil = ImpulseAllowanceUntil = MatchedSpeedUntil = 0;
            LastDamagedAt = LastAttackAt = -100;
            RespawnAt = HealTargetLostAt = ProtectedUntil = ShieldCooldownUntil = ShieldRegenAt = ShieldResistUntil = -1;
            RecentDamagers.Clear();
            ClearHistory();
            foreach (var w in Weapons) { w.NextFire = w.ReloadEnd = w.NextInsertAt = w.SpinUp = 0; w.LastFire = -100; }
            Bot?.Reset();
        }

        /// <summary>Where this player's hitboxes were at <paramref name="time"/> (interpolated).</summary>
        public HitboxSample SampleAt(float time)
        {
            if (historyCount == 0) return Hitbox;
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
                        Held = t < 0.5f ? s.Held : newer.Held,
                        HeldAt = Vec3.Lerp(s.HeldAt, newer.HeldAt, t),
                        HeldFacing = Quat.Slerp(s.HeldFacing, newer.HeldFacing, t),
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
