using System;
using TFVR.Shared;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    /// <summary>Axis-aligned trigger volume. Position is the center of the volume's floor.</summary>
    public struct ZoneBox
    {
        public Vec3 Base;
        public Vec3 Size;

        public ZoneBox(Vec3 basePos, Vec3 size) { Base = basePos; Size = size; }

        public bool Contains(Vec3 feet) =>
            Math.Abs(feet.x - Base.x) <= Size.x * 0.5f &&
            Math.Abs(feet.z - Base.z) <= Size.z * 0.5f &&
            feet.y >= Base.y - 0.6f && feet.y <= Base.y + Size.y;

        public Vec3 Center => Base + new Vec3(0, Size.y * 0.5f, 0);
    }

    public sealed class ControlPoint
    {
        public int Index;
        public string Name = "Point";
        public ZoneBox Zone;
        public float CapTime = 10f;
        public Team InitialOwner;
        public Team Owner;
        public Team CappingTeam;
        public float Progress;
        public bool LockedForRed, LockedForBlue;
        public bool Contested;
        public byte Cappers;
        public float LastCappersAt;

        public bool LockedFor(Team t) => t == Team.Red ? LockedForRed : t == Team.Blue ? LockedForBlue : true;

        public void Reset()
        {
            Owner = InitialOwner;
            CappingTeam = Team.Unassigned;
            Progress = 0;
            Contested = false;
            Cappers = 0;
        }

        /// <summary>Capture speed multiplier for n players: 1, 1.5, 1.83, 2.08 ... (harmonic series, capped at 4).</summary>
        public static float RateFor(int n)
        {
            var r = 0f;
            for (var k = 1; k <= Math.Min(n, 4); k++) r += 1f / k;
            return r;
        }

        public ControlPointState ToState() => new ControlPointState
        {
            Owner = Owner, CappingTeam = CappingTeam, Progress = Progress, LockedForRed = LockedForRed,
            LockedForBlue = LockedForBlue, Contested = Contested, Cappers = Cappers,
        };

        public static ControlPoint FromEntity(MapEntity e, int fallbackIndex, float defaultCapTime) => new ControlPoint
        {
            Index = e.PropInt("index", fallbackIndex),
            Name = e.Prop("name", "Point " + (fallbackIndex + 1)),
            Zone = new ZoneBox(e.Pos, e.SizeOr(EntityTypes.DefaultPointZone)),
            CapTime = Math.Max(1f, e.PropFloat("captime", defaultCapTime)),
            InitialOwner = Teams.Parse(e.Prop("owner", Teams.Name(e.Team))),
        };
    }

    public sealed class FlagObjective
    {
        public int Index;
        public Team Team;
        public Vec3 Home;
        public Vec3 Position;
        public FlagStatus Status;
        public ServerPlayer Carrier;
        public float DroppedAt;
        public float ReturnTime = 60f;
        public ZoneBox CaptureZone;

        public void ReturnHome()
        {
            if (Carrier != null) Carrier.CarriedFlag = null;
            Carrier = null;
            Status = FlagStatus.Home;
            Position = Home;
        }

        public FlagState ToState(float now) => new FlagState
        {
            Team = Team, Status = Status, CarrierId = Carrier?.Id ?? 0, Position = Position,
            ReturnIn = Status == FlagStatus.Dropped ? Math.Max(0, ReturnTime - (now - DroppedAt)) : 0,
        };
    }

    public sealed class PickupState
    {
        public int Index;
        public MapEntity Entity;
        public bool IsHealth;
        public float Fraction;
        public bool Active = true;
        public float RespawnAt;
    }
}
