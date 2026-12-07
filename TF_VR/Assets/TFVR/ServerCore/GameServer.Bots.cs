// Simple server-side bots for testing and filling servers: they walk toward the objective, steer around
// walls with traces, jump small obstacles, fight visible enemies and use the same weapon code as players.
using System;
using System.Linq;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed class BotBrain
    {
        public Vec3 Velocity;
        public float Yaw;
        public bool Grounded;
        public ServerPlayer Target;
        public float NextThink;
        public Vec3 Goal;
        public bool HasGoal;
        public float StuckTimer;
        public Vec3 LastProgressPos;
        public float StrafeSign = 1f;
        public float NextStrafeSwap;
        public float JumpsUsed;
        public System.Random Rng;
        public System.Collections.Generic.List<Vec3> Path;
        public int PathIndex;
        public float NextRepath;
        public Vec3 PathGoal;

        public BotBrain(int seed) { Rng = new System.Random(seed); }
        public void Reset() { Target = null; HasGoal = false; Velocity = Vec3.Zero; StuckTimer = 0; Path = null; NextThink = NextRepath = NextStrafeSwap = 0; }
        public void OnSpawn() => Reset();
    }

    public sealed partial class GameServer
    {
        private static readonly string[] BotNames =
        {
            "Sprocket", "Gearbox", "Rivet", "Widget", "Gizmo", "Piston", "Ratchet", "Dynamo", "Servo", "Cogsworth",
            "Flux", "Bolt", "Tinker", "Wrench", "Spanner", "Socket", "Chassis", "Turbine", "Kilowatt", "Ampere",
            "Diode", "Pulley", "Lever", "Axle", "Torque", "Valve", "Gasket", "Sparkplug", "Crank", "Dial", "Fuse", "Coil",
        };

        public ServerPlayer AddBot(Team team = Team.Unassigned, int classIndex = -1, string name = null)
        {
            if (Players.Count >= MaxPlayers) return null;
            var id = FreeSlot();
            if (id == 0) return null;
            var bot = new ServerPlayer
            {
                Id = (byte)id, IsBot = true, Platform = ClientPlatform.Bot, Guid = "bot-" + id, ConnectedAt = Now, LastHeard = Now,
                Bot = new BotBrain(id * 7919 + (int)TickCount), InGame = true,
            };
            var available = BotNames.Where(n => Players.All(p => !string.Equals(p.DisplayName, n, StringComparison.OrdinalIgnoreCase))).ToList();
            bot.Name = UniqueName(name ?? (available.Count > 0 ? available[random.Next(available.Count)] : "Bot"));
            slots[id] = bot;
            Players.Add(bot);
            bot.Team = Teams.IsPlaying(team) ? team : AutoTeam(bot);
            bot.ClassIndex = bot.DesiredClass = classIndex >= 0 && classIndex < Defs.Classes.Count ? classIndex : PickBotClass(bot.Team);
            bot.RespawnAt = Now;
            bot.InfoDirty = true;
            ServerLog.Info($"Bot \"{bot.DisplayName}\" joined {Teams.Name(bot.Team)} as {Defs.Class(bot.ClassIndex)?.Name}");
            Events.RaisePlayerConnected(bot);
            return bot;
        }

        private int PickBotClass(Team team)
        {
            // Avoid stacking: pick the class with the fewest players on this team (ties broken randomly).
            var counts = Enumerable.Range(0, Defs.Classes.Count).Select(i => (i, n: PlayersOnTeam(team).Count(p => p.ClassIndex == i) + random.NextDouble() * 0.5)).ToList();
            return counts.OrderBy(c => c.n).First().i;
        }

        private void MaintainBotQuota()
        {
            var quota = BotQuota.Int;
            var bots = Players.Where(p => p.IsBot).ToList();
            if (quota <= 0) return;
            var humans = Players.Count(p => !p.IsBot && Teams.IsPlaying(p.Team));
            var want = Math.Max(0, Math.Min(MaxPlayers - Players.Count(p => !p.IsBot), quota - humans));
            if (bots.Count < want) AddBot();
            else if (bots.Count > want) RemovePlayer(bots.Last(), "Bot quota");
        }

        private const float BotMinClickInterval = 0.3f;
        private float BotSkill => BotDifficulty.Float;

        private void UpdateBot(ServerPlayer p, float dt)
        {
            var b = p.Bot;
            if (b == null || !p.Alive) { p.Buttons = StateButtons.None; return; }
            var cls = Defs.Class(p.ClassIndex);
            var world = Map.World;

            if (Now >= b.NextThink)
            {
                b.NextThink = Now + 0.2f + (float)b.Rng.NextDouble() * 0.1f;
                Think(p, b);
            }

            // ---- choose movement direction
            var pos = p.Feet;
            var wish = Vec3.Zero;
            var following = false;
            var jumpForPath = false;
            if (b.HasGoal && Nav != null)
            {
                if (b.Path == null || Now >= b.NextRepath || Vec3.Distance(b.Goal, b.PathGoal) > 3f)
                {
                    b.Path = Nav.FindPath(pos, b.Goal, p.Team);
                    b.PathIndex = 0;
                    b.PathGoal = b.Goal;
                    b.NextRepath = Now + 2f + (float)b.Rng.NextDouble();
                }
                if (b.Path != null && b.PathIndex < b.Path.Count)
                {
                    var wp = b.Path[b.PathIndex];
                    var to = (wp - pos).Horizontal;
                    while (to.Length < 0.7f && b.PathIndex < b.Path.Count - 1)
                    {
                        b.PathIndex++;
                        wp = b.Path[b.PathIndex];
                        to = (wp - pos).Horizontal;
                    }
                    if (to.Length > 0.3f) { wish = to.Normalized; following = true; }
                    if (wp.y - pos.y > GameConstants.MaxStepHeight && to.Length < 1.6f) jumpForPath = true;
                }
            }
            if (!following && b.HasGoal)
            {
                var to = (b.Goal - pos).Horizontal;
                if (to.Length > 0.8f) wish = to.Normalized;
            }
            // Push the objective while shooting; only stop to duel when an enemy is close (or there's nothing to do).
            var duel = b.Target != null && ((b.Target.Feet - pos).HorizontalLength < 12f || !b.HasGoal);
            if (duel)
            {
                var toT = (b.Target.Feet - pos).Horizontal;
                var dist = toT.Length;
                var w = p.Active?.Def;
                var ideal = w == null ? 8f : w.Kind == WeaponKind.Melee ? 0.9f : w.Kind == WeaponKind.Projectile ? 9f : w.EffectiveRange > 100 ? 25f : 7f;
                var radial = dist > ideal ? toT.Normalized : dist < ideal * 0.6f ? -toT.Normalized : Vec3.Zero;
                if (Now > b.NextStrafeSwap) { b.StrafeSign = -b.StrafeSign; b.NextStrafeSwap = Now + 0.6f + (float)b.Rng.NextDouble() * 1.2f; }
                var strafe = Vec3.Cross(Vec3.Up, toT.Normalized) * b.StrafeSign;
                wish = (radial + strafe * 0.8f + wish * 0.5f).Normalized;
            }
            var blockedLow = false;
            if (!following || duel) wish = SteerAround(p, pos, wish, out blockedLow);
            blockedLow |= jumpForPath;

            // ---- integrate
            var speed = (cls?.Speed ?? 3.5f) * (p.Active?.Def != null && (p.Buttons & StateButtons.Fire) != 0 ? p.Active.Def.FiringMoveScale : 1f);
            var targetVel = wish * speed;
            // Bots accelerate like players of their class (ClassDef.Accel / AirAccel).
            var groundAccel = cls?.Accel ?? 80f;
            var accel = b.Grounded ? groundAccel : (cls != null && cls.AirAccel > 0f ? cls.AirAccel : 30f * GameConstants.AirControl);
            var horiz = b.Velocity.Horizontal;
            var dv = targetVel - horiz;
            var maxDv = accel * dt;
            if (dv.Length > maxDv) dv = dv.Normalized * maxDv;
            if (b.Grounded || targetVel.LengthSq > 0.01f) horiz = horiz + dv;
            b.Velocity = new Vec3(horiz.x, b.Velocity.y, horiz.z);

            if (b.Grounded && blockedLow && b.Velocity.y <= 0.1f)
                b.Velocity = new Vec3(b.Velocity.x, (float)Math.Sqrt(2 * GameConstants.Gravity * (cls?.JumpHeight ?? 1.1f)), b.Velocity.z);
            b.Velocity = new Vec3(b.Velocity.x, Math.Max(-GameConstants.MaxFallSpeed, b.Velocity.y - GameConstants.Gravity * dt), b.Velocity.z);

            var move = b.Velocity * dt;
            var next = pos;
            // Horizontal: refuse moves into walls (with a little sliding along them).
            var hmove = move.Horizontal;
            if (hmove.LengthSq > 1e-8f)
            {
                var hlen = hmove.Length;
                var hdir = hmove / hlen;
                var chest = pos + new Vec3(0, GameConstants.MaxStepHeight + 0.15f, 0);
                if (!world.Trace(chest, hdir, hlen + GameConstants.PlayerRadius, out _, 0.1f, TraceMask.Movement, p.Team)) next = next + hmove;
                else
                {
                    foreach (var axis in new[] { new Vec3(hmove.x, 0, 0), new Vec3(0, 0, hmove.z) })
                    {
                        var alen = axis.Length;
                        if (alen < 1e-5f) continue;
                        if (!world.Trace(chest, axis / alen, alen + GameConstants.PlayerRadius, out _, 0.1f, TraceMask.Movement, p.Team)) { next = next + axis; break; }
                    }
                    b.Velocity = new Vec3(b.Velocity.x * 0.5f, b.Velocity.y, b.Velocity.z * 0.5f);
                }
            }
            // Vertical: ground snap with step-up.
            var ground = world.GroundHeight(next + new Vec3(0, GameConstants.MaxStepHeight + 0.05f, 0), GameConstants.MaxStepHeight + 0.05f + Math.Max(0.05f, -move.y), 0.15f, TraceMask.Movement, p.Team);
            var newY = next.y + move.y;
            if (!float.IsNegativeInfinity(ground) && newY <= ground + 0.02f && b.Velocity.y <= 0.5f)
            {
                newY = ground;
                b.Grounded = true;
                if (b.Velocity.y < 0) b.Velocity = new Vec3(b.Velocity.x, 0, b.Velocity.z);
            }
            else
            {
                b.Grounded = false;
                if (move.y > 0 && world.Trace(next + new Vec3(0, 1.6f, 0), Vec3.Up, move.y + 0.1f, out _, 0.1f, TraceMask.Movement, p.Team))
                {
                    newY = next.y;
                    b.Velocity = new Vec3(b.Velocity.x, 0, b.Velocity.z);
                }
            }
            if (b.Grounded) b.Velocity = new Vec3(b.Velocity.x * (1f - Math.Min(1f, 8f * dt) * (targetVel.LengthSq < 0.01f ? 1f : 0f)), b.Velocity.y, b.Velocity.z * (1f - Math.Min(1f, 8f * dt) * (targetVel.LengthSq < 0.01f ? 1f : 0f)));
            next = new Vec3(next.x, newY, next.z);

            // Stuck detection: pick a random detour.
            if ((next - b.LastProgressPos).HorizontalLength > 1f) { b.LastProgressPos = next; b.StuckTimer = 0; }
            else if (wish.LengthSq > 0.1f && (b.StuckTimer += dt) > 2.5f)
            {
                b.StuckTimer = 0;
                b.NextRepath = 0;
                if (b.Path == null)
                {
                    b.Goal = next + Vec3.FromYaw((float)b.Rng.NextDouble() * 360f) * 6f;
                    b.HasGoal = true;
                    b.NextThink = Now + 2f;
                }
                else if (b.Grounded) b.Velocity = new Vec3(b.Velocity.x, (float)Math.Sqrt(2 * GameConstants.Gravity * 1.0f), b.Velocity.z);
            }

            // ---- pose & aim
            var aimTarget = b.Target != null ? AimPoint(p, b.Target) : next + new Vec3(0, 1.5f, 0) + (wish.LengthSq > 0.1f ? wish : Vec3.FromYaw(b.Yaw)) * 10f;
            var head = next + new Vec3(0, 1.62f, 0);
            var aimDir = (aimTarget - head).Normalized;
            var desiredYaw = Vec3.YawOf(aimDir);
            b.Yaw = desiredYaw;
            var pitch = -(float)Math.Asin(MathUtil.Clamp(aimDir.y, -1f, 1f)) * MathUtil.Rad2Deg;
            var aimRot = Quat.Euler(pitch, desiredYaw, 0);
            var right = Vec3.FromYaw(desiredYaw + 90);
            p.Pose = new PlayerPose
            {
                Position = next, Velocity = b.Velocity,
                HeadPos = new Vec3(0, 1.62f, 0), HeadRot = aimRot,
                LeftPos = new Vec3(0, 1.15f, 0) - right * 0.22f + Vec3.FromYaw(desiredYaw) * 0.3f, LeftRot = aimRot,
                RightPos = new Vec3(0, 1.25f, 0) + right * 0.2f + Vec3.FromYaw(desiredYaw) * 0.35f, RightRot = aimRot,
                AimPos = new Vec3(0, 1.35f, 0) + right * 0.2f + Vec3.FromYaw(desiredYaw) * 0.45f, AimRot = aimRot,
            };
            p.LastValidPosition = next;
            p.Buttons = b.Grounded ? StateButtons.Grounded : StateButtons.None;
            BotCombat(p, b, aimDir);
        }

        private Vec3 AimPoint(ServerPlayer bot, ServerPlayer t)
        {
            var def = bot.Active?.Def;
            var skill = BotSkill;
            var target = t.Center + new Vec3(0, 0.25f, 0);
            if (def != null && def.Kind == WeaponKind.Projectile)
            {
                // Lead the target and aim at the feet for splash.
                var dist = Vec3.Distance(bot.HeadWorld, t.Center);
                var tof = dist / Math.Max(1f, def.ProjectileSpeed);
                target = t.Feet + t.Pose.Velocity * (tof * 0.8f) + new Vec3(0, def.SplashRadius > 0 ? 0.2f : 1.0f, 0);
                if (def.ProjectileGravity > 0) target = target + new Vec3(0, 0.5f * GameConstants.Gravity * def.ProjectileGravity * tof * tof, 0);
            }
            else if (def != null && def.HeadshotMultiplier > 1 && skill >= 2) target = t.HeadWorld;
            var error = (3.5f - skill) * 0.12f * Math.Max(1f, Vec3.Distance(bot.HeadWorld, target) / 10f);
            var r = bot.Bot.Rng;
            return target + new Vec3((float)(r.NextDouble() - 0.5) * error, (float)(r.NextDouble() - 0.5) * error, (float)(r.NextDouble() - 0.5) * error);
        }

        private void Think(ServerPlayer p, BotBrain b)
        {
            var world = Map.World;
            ServerPlayer best = null;
            var bestDist = 40f;
            foreach (var o in Players)
            {
                if (!o.Alive || o.Team == p.Team || !Teams.IsPlaying(o.Team) || !o.InGame) continue;
                var d = Vec3.Distance(p.HeadWorld, o.Center);
                if (d >= bestDist) continue;
                if (!world.LineOfSight(p.HeadWorld, o.Center + new Vec3(0, 0.3f, 0))) continue;
                best = o;
                bestDist = d;
            }
            b.Target = best;

            // Weapon choice: melee when very close, otherwise primary (or secondary if primary is empty/beam with no patient).
            var primary = p.Weapons[0];
            var slot = 0;
            // Keep the beam out to use a full charge in the fight, if there is someone to use it on.
            var charged = p.BeamChargeOn || p.BeamCharge >= 1f && !p.HasFlag && primary.Def != null &&
                          Players.Any(o => o != p && o.Alive && o.Team == p.Team && Vec3.Distance(o.Center, p.Feet) < primary.Def.Range);
            if (primary.Def != null && primary.Def.Kind == WeaponKind.Beam)
                slot = !charged && best != null && Vec3.Distance(p.Feet, best.Feet) < 15f ? 1 : 0;
            else if (primary.Def != null && primary.Def.UsesAmmo && primary.Clip == 0 && primary.Reserve == 0) slot = 1;
            if (!charged && best != null && bestDist < 1.6f && p.Weapons[2].Def != null) slot = 2;
            if (slot != p.ActiveSlot) { p.ActiveSlot = (byte)slot; p.HealTarget = null; }

            var goal = Rules.Mode?.BotGoal(p);
            if (primary.Def != null && primary.Def.Kind == WeaponKind.Beam && p.ActiveSlot == 0)
            {
                // Menders follow the most hurt / closest teammate.
                var patient = Players.Where(o => o != p && o.Alive && o.Team == p.Team).OrderBy(o => o.Health / Math.Max(1, o.MaxHealth) + Vec3.Distance(o.Feet, p.Feet) * 0.02f).FirstOrDefault();
                if (patient != null) goal = patient.Feet;
            }
            if (goal == null)
            {
                var enemySpawns = Map.Data.EntitiesOfType(EntityTypes.Spawn).Where(s => s.Team == Teams.Enemy(p.Team)).ToList();
                if (enemySpawns.Count > 0 && (!b.HasGoal || Vec3.Distance(p.Feet, b.Goal) < 2f)) goal = enemySpawns[b.Rng.Next(enemySpawns.Count)].Pos;
                else if (b.HasGoal) goal = b.Goal;
            }
            if (goal != null) { b.Goal = goal.Value; b.HasGoal = true; }
        }

        private Vec3 SteerAround(ServerPlayer p, Vec3 pos, Vec3 wish, out bool blockedLow)
        {
            blockedLow = false;
            if (wish.LengthSq < 0.01f) return Vec3.Zero;
            var world = Map.World;
            var knee = pos + new Vec3(0, GameConstants.MaxStepHeight + 0.1f, 0);
            var chest = pos + new Vec3(0, 1.3f, 0);
            const float look = 1.4f;
            bool Free(Vec3 d) => !world.Trace(knee, d, look, out _, 0.2f, TraceMask.Movement, p.Team) && !world.Trace(chest, d, look, out _, 0.2f, TraceMask.Movement, p.Team);
            if (Free(wish))
            {
                // Avoid walking off big drops.
                var ahead = pos + wish * 1.2f + new Vec3(0, 0.5f, 0);
                var ground = world.GroundHeight(ahead, 8f, 0f, TraceMask.Movement, p.Team);
                if (!float.IsNegativeInfinity(ground) || p.Bot.Target != null) return wish;
            }
            // Something low in the way but clear at chest height: jump.
            if (world.Trace(knee, wish, 0.8f, out _, 0.2f, TraceMask.Movement, p.Team) && !world.Trace(chest, wish, 1.0f, out _, 0.2f, TraceMask.Movement, p.Team))
            {
                blockedLow = true;
                return wish;
            }
            var yaw = Vec3.YawOf(wish);
            foreach (var off in new[] { 35f, -35f, 70f, -70f, 110f, -110f, 150f, -150f })
            {
                var d = Vec3.FromYaw(yaw + off * p.Bot.StrafeSign);
                if (Free(d)) return d;
            }
            return -wish;
        }

        private void BotCombat(ServerPlayer p, BotBrain b, Vec3 aimDir)
        {
            var ws = p.Active;
            var def = ws?.Def;
            if (def == null || Rules.State == RoundState.RoundEnd && p.Team != Rules.LastWinner && Rules.LastWinner != Team.Unassigned) return;

            if (def.Kind == WeaponKind.Beam)
            {
                var hasPatient = Players.Any(o => o != p && o.Alive && o.Team == p.Team && Vec3.Distance(o.Center, p.Feet) < def.Range);
                if (hasPatient)
                {
                    var patient = Players.Where(o => o != p && o.Alive && o.Team == p.Team).OrderBy(o => Vec3.Distance(o.Center, p.Feet)).First();
                    var dir = (patient.Center - p.Pose.AimWorld).Normalized;
                    p.Pose.AimRot = Quat.Euler(-(float)Math.Asin(MathUtil.Clamp(dir.y, -1, 1)) * MathUtil.Rad2Deg, Vec3.YawOf(dir), 0);
                    if (!def.BeamAlwaysOn) p.Buttons |= StateButtons.Fire; // always-on beams heal by themselves (Fire = shield)
                    // A full charge is for a fight: use it once an enemy is close. Not on a flag carrier if it would cost them the flag.
                    if (p.BeamCharge >= 1f && p.HealTarget != null && !p.HasFlag && !(def.BeamCharge == BeamCharge.Protect && p.HealTarget.HasFlag) && b.Target != null && b.Target.Alive && Vec3.Distance(p.Feet, b.Target.Feet) < 15f)
                        p.Buttons |= StateButtons.Special;
                }
                return;
            }
            var t = b.Target;
            if (t == null || !t.Alive) return;
            var dist = Vec3.Distance(p.HeadWorld, t.Center);
            // Reaction: only shoot when roughly facing the target and within the weapon's useful range.
            var effective = def.Kind == WeaponKind.Melee ? 1.8f : def.Kind == WeaponKind.Projectile ? 35f : Math.Min(def.EffectiveRange, 45f);
            if (dist > effective) return;
            if (def.Automatic)
            {
                p.Buttons |= StateButtons.Fire;
                return;
            }
            if (Now < ws.NextFire) return;
            if (def.Kind == WeaponKind.Melee)
            {
                ws.NextFire = Now + def.FireInterval;
                ws.LastFire = Now;
                var hand = p.Pose.Position + p.Pose.RightPos;
                var s = t.SampleAt(Now);
                ServerPlayer.Capsule(s, out var a, out var c);
                if (Vec3.Distance(MathUtil.ClosestOnSegment(a, c, hand), hand) - s.Radius <= def.Range * 0.5f + 0.35f && !MeleeBlocked(p, t, s, ws, hand))
                    Damage(t, p, def.Damage, ws.WeaponIndex, DamageFlags.Melee, hand);
                return;
            }
            // Semi-auto guns can fire as fast as a person clicks; bots click at a steadier human pace.
            if (Now - ws.LastFire < BotMinClickInterval) return;
            // Marksman bots wait for some charge depending on skill.
            if (def.ChargeTime > 0 && Now - ws.LastFire < def.FireInterval + def.ChargeTime * 0.25f * BotSkill) return;
            if (!CanFire(ws)) { TryAutoReload(p, ws); return; }
            FireWeapon(p, ws, p.Pose.AimWorld, aimDir, Now);
        }
    }
}
