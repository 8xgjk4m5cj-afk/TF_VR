using System;
using System.Collections.Generic;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed partial class GameServer
    {
        private readonly List<SnapshotPlayer> snapPlayers = new List<SnapshotPlayer>();
        private readonly List<SnapshotProjectile> snapProjectiles = new List<SnapshotProjectile>();

        private GameStateBlock BuildGameState()
        {
            var g = new GameStateBlock { State = Rules.State, MapTimeLeft = Rules.MapTimeLeft, Winner = Rules.LastWinner };
            g.StateTimeLeft = float.IsInfinity(Rules.StateEndsAt) ? -1f : Math.Max(0, Rules.StateEndsAt - Now);
            Rules.Mode?.FillState(g);
            var n = Math.Min(pickups.Count, 255);
            g.PickupCount = (byte)n;
            g.PickupBits = new byte[(n + 7) / 8];
            for (var i = 0; i < n; i++)
                if (pickups[i].Active) g.PickupBits[i >> 3] |= (byte)(1 << (i & 7));
            return g;
        }

        private void SendSnapshots()
        {
            if (Net == null) return;
            var game = BuildGameState();

            snapPlayers.Clear();
            foreach (var p in Players)
            {
                if (!p.InGame || !Teams.IsPlaying(p.Team)) continue;
                var active = p.Active;
                var firing = (p.Buttons & StateButtons.Fire) != 0 && p.Alive;
                if (active?.Def != null && active.Def.SpinUp > 0) firing = active.SpinUp >= active.Def.SpinUp && firing || (p.Buttons & StateButtons.AltFire) != 0 && p.Alive;
                snapPlayers.Add(new SnapshotPlayer
                {
                    Id = p.Id, Team = p.Team, Alive = p.Alive, HasFlag = p.HasFlag, Firing = firing,
                    Grounded = (p.Buttons & StateButtons.Grounded) != 0, ClassId = p.ClassIndex < 0 ? Protocol.NoClass : (byte)p.ClassIndex,
                    ActiveSlot = p.ActiveSlot, WeaponIndex = active != null && active.WeaponIndex >= 0 ? (byte)active.WeaponIndex : Protocol.StockWeapon,
                    ShieldUp = p.ShieldUp && p.Alive, ShieldWeapon = p.ShieldWeapon >= 0 ? (byte)p.ShieldWeapon : Protocol.StockWeapon,
                    CritBoosted = IsCritBoosted(p), Protected = p.Protected(Now), Health = (short)Math.Ceiling(Math.Max(0, p.Health)), BeamTargetId = p.HealTarget?.Id ?? 0,
                    Pose = p.Pose.SeenByOthers((p.Buttons & StateButtons.LeftHanded) != 0),
                });
            }
            snapProjectiles.Clear();
            foreach (var pr in projectiles)
                snapProjectiles.Add(new SnapshotProjectile { Id = pr.Id, WeaponIndex = (byte)Math.Max(0, pr.WeaponIndex), Team = pr.Team, Crit = pr.Crit, Position = pr.Position, Velocity = pr.Velocity });

            foreach (var p in Players)
            {
                var conn = p.Conn;
                if (conn == null || !p.InGame || conn.IsClosed) continue;
                if (conn.UdpEndPoint == null && !conn.UseTcpForSnapshots) continue;

                var snap = new Snapshot { Tick = TickCount, ServerTime = Now, Game = game };
                snap.Local = BuildLocal(p);
                foreach (var sp in snapPlayers) if (sp.Id != p.Id) snap.Players.Add(sp);
                snap.Projectiles.AddRange(snapProjectiles);

                if (conn.UseTcpForSnapshots)
                {
                    // Over TCP there is no MTU concern; still reuse the part format for one code path on the client.
                    foreach (var part in snap.Serialize(16 * 1024, (byte)S2C.Snapshot))
                    {
                        var w = new NetWriter(part.Length + 8);
                        w.WriteUInt((uint)part.Length);
                        w.WriteBytes(part, 0, part.Length);
                        if (conn.QueuedBytes < 256 * 1024) conn.Send(w.ToArray()); // skip if the client is backlogged
                    }
                }
                else
                {
                    foreach (var part in snap.Serialize(Protocol.MaxUdpPacket, (byte)UdpMsg.Snapshot))
                        Net.SendUdp(part, conn.UdpEndPoint);
                }
            }
        }

        private LocalStateBlock BuildLocal(ServerPlayer p)
        {
            var l = new LocalStateBlock
            {
                Health = (short)Math.Ceiling(Math.Max(0, p.Health)), MaxHealth = (short)p.MaxHealth, Alive = p.Alive,
                RespawnIn = p.Alive || p.RespawnAt < 0 ? 0 : Math.Max(0, p.RespawnAt - Now), ActiveSlot = p.ActiveSlot,
                LastStateSeq = p.LastStateSeq, BeamTargetId = p.HealTarget?.Id ?? 0,
                ShieldUp = p.ShieldUp && p.Alive, ShieldBroken = p.ShieldBroken, ShieldResist = Now < p.ShieldResistUntil,
                BeamCharge = p.BeamCharge, BeamChargeOn = p.BeamChargeOn, CritBoosted = IsCritBoosted(p), Protected = p.Protected(Now),
                Cheats = CheatsAllowed ? p.Cheats | Cheats.Allowed : Cheats.None,
            };
            if (p.ShieldSpec != null) l.ShieldFraction = MathUtil.Clamp01(p.ShieldHp / p.ShieldSpec.Energy);
            for (var i = 0; i < 3; i++)
            {
                var ws = p.Weapons[i];
                l.Clip[i] = (short)ws.Clip;
                l.Reserve[i] = (short)ws.Reserve;
                if (ws.Reloading) l.ReloadingMask |= (byte)(1 << i);
            }
            return l;
        }
    }
}
