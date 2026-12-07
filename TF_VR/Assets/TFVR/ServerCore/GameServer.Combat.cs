// Server-authoritative combat: hitscan with lag compensation, simulated projectiles with splash and
// knockback (rocket jumps), heal beams with overheal, VR melee validation, pickups and hazard zones.
using System;
using System.Collections.Generic;
using System.Linq;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed class Projectile
    {
        public ushort Id;
        public ServerPlayer Owner;
        public Team Team;
        public int WeaponIndex;
        public WeaponDef Def;
        public Vec3 Position;
        public Vec3 Velocity;
        public float SpawnTime;
        public bool Bounced;
        public bool Crit;         // x CritMultiplier damage (never on its owner), glowing in flight
        public bool Stuck;        // sticky bomb attached to a surface
        public bool Dead;
        public bool Armed(float now) => Def.Sticky && now - SpawnTime >= Def.ArmTime;
    }

    /// <summary>Ammo (or health) dropped in the world, e.g. by a dead player. Expires after a while.</summary>
    public sealed class DroppedItem
    {
        public ushort Id;
        public Vec3 Position;
        public bool IsHealth;
        public float Fraction;
        public float ExpiresAt;
    }

    public sealed partial class GameServer
    {
        private readonly List<Projectile> projectiles = new List<Projectile>();
        private ushort nextProjectileId = 1;
        private readonly List<PickupState> pickups = new List<PickupState>();
        private readonly List<(ZoneBox zone, Team team)> resupplyZones = new List<(ZoneBox, Team)>();
        private readonly List<(ZoneBox zone, Team team)> spawnRooms = new List<(ZoneBox, Team)>();
        private readonly List<(ZoneBox zone, float dps)> hurtZones = new List<(ZoneBox, float)>();
        private readonly List<DroppedItem> droppedItems = new List<DroppedItem>();
        private ushort nextDroppedId = 1;

        /// <summary>How much ammo a dead player's dropped pack refills (fraction of max), and how long it lasts.</summary>
        public const float DroppedAmmoFraction = 0.5f, DroppedItemLifetime = 20f;

        public IReadOnlyList<Projectile> Projectiles => projectiles;
        public IReadOnlyList<PickupState> Pickups => pickups;

        // ------------------------------------------------------------------ per-tick player update

        private void UpdatePlayers(float dt)
        {
            foreach (var p in Players.ToList())
            {
                if (p.IsBot && p.InGame) UpdateBot(p, dt);
                if (!p.Alive || !p.InGame) continue;

                // Regeneration and overheal decay.
                var cls = Defs.Class(p.ClassIndex);
                if (cls != null && cls.Regen > 0 && p.Health < p.MaxHealth && Now - p.LastDamagedAt > 2f)
                    p.Health = Math.Min(p.MaxHealth, p.Health + cls.Regen * dt);
                if (p.Health > p.MaxHealth)
                    p.Health = Math.Max(p.MaxHealth, p.Health - p.MaxHealth * 0.5f / 15f * dt);
                // Special button (off-hand trigger): hold up the shield of a shield weapon, or use a heal beam's charge.
                var special = (p.Buttons & StateButtons.Special) != 0;
                var specialPressed = special && !p.SpecialWasDown;
                p.SpecialWasDown = special;
                // A weapon with ShieldOnFire (Triage Beam) makes the main trigger a shield button too while it's out.
                var shieldHeld = special || ((p.Buttons & StateButtons.Fire) != 0 && p.Active?.Def != null && p.Active.Def.ShieldOnFire);
                var shieldPressed = shieldHeld && !p.ShieldWasHeld;
                p.ShieldWasHeld = shieldHeld;
                if (p.ShieldSpec != null) UpdateShield(p, shieldHeld, shieldPressed, dt);
                var beam = ChargeBeam(p);
                if (beam != null) UpdateBeamCharge(p, beam, specialPressed, dt);

                for (var i = 0; i < p.Weapons.Length; i++)
                {
                    var ws = p.Weapons[i];
                    if (ws.Reloading && Now >= ws.ReloadEnd) FinishReload(ws);
                }

                // Sticky bombs: holding alt-fire (grip) detonates every armed bomb, whatever weapon is out.
                if ((p.Buttons & StateButtons.AltFire) != 0 || p.IsBot) DetonateStickies(p, p.IsBot);

                var active = p.Active;
                if (active?.Def == null) continue;
                var def = active.Def;
                var firing = (p.Buttons & StateButtons.Fire) != 0;
                var spinning = firing || (p.Buttons & StateButtons.AltFire) != 0;

                if (def.Kind == WeaponKind.Beam)
                {
                    if (firing || def.BeamAlwaysOn) UpdateBeam(p, def, dt);
                    else p.HealTarget = null;
                    continue;
                }
                // An empty gun that comes out again, or gets new spare ammo (with hands-on reloading this does nothing).
                if (def.UsesAmmo && active.Clip <= 0) TryAutoReload(p, active);
                if (!def.Automatic) continue;

                if (def.SpinUp > 0) active.SpinUp = spinning ? Math.Min(def.SpinUp, active.SpinUp + dt) : Math.Max(0, active.SpinUp - dt * 2f);
                if (!firing || active.SpinUp < def.SpinUp) continue;
                var guard = 0;
                while (Now >= active.NextFire && guard++ < 4)
                {
                    if (!CanFire(active)) { TryAutoReload(p, active); break; }
                    FireWeapon(p, active, p.Pose.AimWorld, p.Pose.AimDir, p.RenderTime);
                }
            }
        }

        // ------------------------------------------------------------------ barrier shield (WeaponDef.Shield)

        /// <summary>
        /// The shield is open while its button is held (Special / off-hand trigger) and it isn't in cooldown. Open, it
        /// drains by itself (and from every hit it stops, see <see cref="DamageShield"/>); closed, it refills after
        /// RegenDelay, slowly when low and faster when high. Hitting zero closes it, forces Cooldown seconds before it
        /// can refill or open again, and gives the owner alone BreakResist for a moment to retreat. After that it takes a
        /// new press, so a button still held doesn't open it again on its first drop of energy.
        /// </summary>
        private void UpdateShield(ServerPlayer p, bool held, bool pressed, float dt)
        {
            var s = p.ShieldSpec;
            if (pressed)
            {
                if (p.ShieldBroken) SendMessage(p, MessageKind.Hint, "Shield cooling down", 1.2f);
                else if (p.ShieldHp > 0) { p.ShieldUp = true; p.ShieldAim.Valid = false; }
            }
            else if (p.ShieldUp && !held) { p.ShieldUp = false; p.ShieldRegenAt = Now + s.RegenDelay; }
            if (p.ShieldBroken && Now >= p.ShieldCooldownUntil)
            {
                p.ShieldBroken = false;
                SendMessage(p, MessageKind.Hint, "Shield recharging", 1.2f);
            }
            if (p.ShieldUp)
            {
                p.StepShieldAim(dt);
                if (s.Drain > 0) DamageShield(p, s.Drain * dt / Math.Max(0.0001f, s.DamageScale));
                return;
            }
            if (p.ShieldBroken || Now < p.ShieldRegenAt) return;
            var rate = MathUtil.Lerp(s.RegenSlow, s.RegenFast, MathUtil.Clamp01(p.ShieldHp / s.Energy));
            p.ShieldHp = Math.Min(s.Energy, p.ShieldHp + rate * dt);
        }

        /// <summary>Damage stopped by an open shield comes off its energy (x DamageScale). At zero it breaks: closed,
        /// forced cooldown, and its owner alone gets a short damage resist to retreat.</summary>
        private void DamageShield(ServerPlayer owner, float amount)
        {
            var s = owner?.ShieldSpec;
            if (s == null || !owner.ShieldUp || amount <= 0) return;
            owner.ShieldHp -= amount * s.DamageScale;
            if (owner.ShieldHp > 0) return;
            owner.ShieldHp = 0;
            owner.ShieldUp = false;
            owner.ShieldBroken = true;
            owner.ShieldCooldownUntil = Now + s.Cooldown;
            owner.ShieldResistUntil = Now + s.BreakResistTime;
            SendMessage(owner, MessageKind.Center, "SHIELD DOWN - fall back!", 2f);
        }

        // ------------------------------------------------------------------ heal beam charge (WeaponDef.BeamCharge)

        /// <summary>The rules around a heal beam's charge; TF2's numbers (owner 2026-12-06: replicas of its medi guns).
        /// How long it takes to fill and how long it lasts is per weapon: Roster/Mender.cs.</summary>
        public static class ChargeTuning
        {
            public const float ToppedUp = 0.95f;     // a patient this close to full overheal (142.5% health)...
            public const float ToppedUpRate = 0.5f;  // ...fills the charge at this rate
            public const float SetupRate = 3f;       // faster before the gates open
            public const float Linger = 1f;          // s of protection left after the beam lets go or the charge runs out
            public const float ExtraDrain = 0.5f;    // runs down this much faster per earlier patient who is still protected
        }

        /// <summary>Special uses a full charge, with the beam in hand. It then runs down to nothing over BeamChargeLasts
        /// seconds, whatever you do, and only helps while the beam is out: Protect covers the medic and the patient, Crits
        /// (see <see cref="IsCritBoosted"/>) only the patient.</summary>
        private void UpdateBeamCharge(ServerPlayer p, WeaponDef beam, bool specialPressed, float dt)
        {
            var inHand = p.Active?.Def == beam;
            if (specialPressed && !p.BeamChargeOn)
            {
                if (p.BeamCharge < 1f) SendMessage(p, MessageKind.Hint, $"Charge {(int)(p.BeamCharge * 100)}%", 1f);
                else if (!inHand) SendMessage(p, MessageKind.Hint, $"Take out the {beam.Name} to use its charge", 2f);
                else if (beam.BeamCharge == BeamCharge.Protect && p.HasFlag) SendMessage(p, MessageKind.Hint, "Not while you carry the flag", 2f);
                else p.BeamChargeOn = true;
            }
            if (!p.BeamChargeOn) return;
            var earlier = 0;
            foreach (var o in Players) if (o != p && o != p.HealTarget && o.ProtectedBy == p && o.Protected(Now)) earlier++;
            p.BeamCharge -= dt / beam.BeamChargeLasts * (1f + ChargeTuning.ExtraDrain * earlier);
            if (p.BeamCharge <= 0) { p.BeamCharge = 0; p.BeamChargeOn = false; return; }
            if (!inHand || beam.BeamCharge != BeamCharge.Protect) return;
            Protect(p, p);
            if (p.HealTarget != null) Protect(p.HealTarget, p);
        }

        private void Protect(ServerPlayer p, ServerPlayer by)
        {
            if (!p.Alive) return;
            p.ProtectedUntil = Now + ChargeTuning.Linger;
            p.ProtectedBy = by;
            Rules.Mode?.OnPlayerProtected(p);
        }

        /// <summary>The beam in this player's loadout that builds a charge (null = none).</summary>
        private static WeaponDef ChargeBeam(ServerPlayer p)
        {
            foreach (var w in p.Weapons) if (w.Def != null && w.Def.BeamCharge != BeamCharge.None) return w.Def;
            return null;
        }

        /// <summary>Crit boosted right now: a charged Fury Beam is on you. It ends the moment the beam lets go.</summary>
        private bool IsCritBoosted(ServerPlayer p)
        {
            if (!p.Alive) return false;
            foreach (var m in Players)
                if (m.Alive && m.BeamChargeOn && m.HealTarget == p && m.Active?.Def != null && m.Active.Def.BeamCharge == BeamCharge.Crits) return true;
            return false;
        }

        /// <summary>Is this shot a critical hit? Crit boosted always; otherwise the weapon's random chance (when the
        /// server allows random crits).</summary>
        private bool RollCrit(ServerPlayer p, WeaponDef def, ref FastRandom rng)
        {
            if (IsCritBoosted(p)) return true;
            if (!MpRandomCrits.Bool) return false;
            var chance = def.RandomCritChance;
            return chance > 0 && rng.NextFloat() < chance;
        }

        /// <summary>The nearest enemy shield (an enemy of <paramref name="shooter"/>) a ray hits before
        /// <paramref name="maxDist"/>: an open barrier, or one held in the hand (<paramref name="handHeld"/>), which is
        /// tested where the shooter saw it, like the body behind it.</summary>
        private ServerPlayer NearestEnemyWall(ServerPlayer shooter, Vec3 origin, Vec3 dir, float maxDist, float pad, float renderTime, out float t, out bool handHeld)
        {
            ServerPlayer best = null;
            t = maxDist;
            handHeld = false;
            foreach (var o in Players)
            {
                if (!o.Alive || !o.InGame || o == shooter) continue;
                if (shooter != null && o.Team == shooter.Team) continue;
                if (o.Shield(out var wall) && wall.Ray(origin, dir, pad, out var tw) && tw < t) { best = o; t = tw; handHeld = false; }
                if (o.SampleAt(renderTime).ShieldRay(origin, dir, pad, out var th) && th < t) { best = o; t = th; handHeld = true; }
            }
            return best;
        }

        /// <summary>A hand-held shield stopped something: its holder and the attacker hear it and see where.</summary>
        private void SendBlocked(ServerPlayer holder, ServerPlayer attacker, float amount, int weaponIndex, Vec3 at)
        {
            var w = Protocol.BeginFrame((byte)S2C.Damage);
            new DamageMsg
            {
                VictimId = holder.Id, AttackerId = attacker?.Id ?? 0, WeaponIndex = (byte)Math.Max(0, weaponIndex), Amount = (short)Math.Max(1, Math.Round(amount)),
                VictimHealth = (short)Math.Max(0, Math.Ceiling(holder.Health)), Position = at, Flags = DamageFlags.Blocked,
            }.Write(w);
            var frame = Protocol.EndFrame(w);
            holder.Send(frame);
            if (attacker != null && attacker != holder) attacker.Send(frame);
        }

        private static bool CanFire(WeaponState ws) => ws.Def != null && !ws.Reloading && (!ws.Def.UsesAmmo || ws.Clip > 0);

        /// <summary>Starts a timed reload, unless the player reloads by hand (VR hands-on reloading).</summary>
        private void TryAutoReload(ServerPlayer p, WeaponState ws)
        {
            if ((p.Buttons & StateButtons.ManualReload) != 0) return;
            StartTimedReload(ws);
        }

        private void StartTimedReload(WeaponState ws)
        {
            if (ws.Def != null && ws.Def.Reloads && !ws.Reloading && ws.Clip < ws.Def.ClipSize && ws.Reserve > 0)
                ws.ReloadEnd = Now + ws.Def.ReloadTime;
        }

        /// <summary>
        /// Hands-on reload: the player took a round (or magazine) from their ammo pouch and put it in the gun.
        /// Validated here: the weapon must reload, have spare ammo and room, and inserts can't come faster than
        /// the weapon's InsertInterval.
        /// </summary>
        private void HandleReloadInsert(ServerPlayer p, byte slot)
        {
            if (!p.Alive || slot >= p.Weapons.Length) return;
            var ws = p.Weapons[slot];
            var def = ws.Def;
            if (def == null || !def.Reloads || ws.Reserve <= 0 || ws.Clip >= def.ClipSize) return;
            if (Now < ws.NextInsertAt)
            {
                // Once in a while is network jitter; again and again is a bug, so leave a trace in the log.
                if (++ws.RefusedInserts == 3)
                    ServerLog.Warn($"Hand reload refused 3 times in a row for {p.DisplayName}: {def.Id} {ws.Clip}/{def.ClipSize}, {ws.Reserve} spare, allowed again in {ws.NextInsertAt - Now:0.0} s");
                return;
            }
            ws.RefusedInserts = 0;
            var take = Math.Min(def.SingleRoundReload ? 1 : def.ClipSize - ws.Clip, ws.Reserve);
            ws.Clip += take;
            ws.Reserve -= take;
            ws.ReloadEnd = 0;
            ws.NextInsertAt = Now + def.InsertInterval * 0.8f; // client waits the full interval; slack absorbs network jitter
        }

        private void HandleSuicide(ServerPlayer p)
        {
            if (!p.Alive || !p.InGame) return;
            Kill(p, null, -1, DamageFlags.Self);
        }

        private void FinishReload(WeaponState ws)
        {
            ws.ReloadEnd = 0;
            var need = ws.Def.ClipSize - ws.Clip;
            var take = Math.Min(need, ws.Reserve);
            ws.Clip += take;
            ws.Reserve -= take;
        }

        public void StartReload(ServerPlayer p, int slot)
        {
            if (!p.Alive || slot < 0 || slot >= p.Weapons.Length) return;
            StartTimedReload(p.Weapons[slot]); // the reload button always works, even with hands-on reloading
        }

        // ------------------------------------------------------------------ firing

        private void HandleFire(ServerPlayer p, FireMsg msg)
        {
            if (!p.Alive || msg.Slot >= p.Weapons.Length) return;
            if (Rules.State == RoundState.RoundEnd && p.Team != Rules.LastWinner && Rules.LastWinner != Team.Unassigned) return; // humiliation
            var ws = p.Weapons[msg.Slot];
            var def = ws.Def;
            if (def == null || def.Kind == WeaponKind.Melee || def.Kind == WeaponKind.Beam || def.Automatic) return;
            if (Now + 0.06f < ws.NextFire) return; // faster than the weapon allows (small jitter tolerance)
            if (!CanFire(ws)) { TryAutoReload(p, ws); return; }
            if (msg.Slot != p.ActiveSlot) p.ActiveSlot = msg.Slot;

            var expected = p.Pose.AimWorld;
            var origin = msg.Origin.IsFinite && Vec3.Distance(msg.Origin, expected) <= 1.25f ? msg.Origin : expected;
            var dir = msg.Direction.IsFinite && msg.Direction.LengthSq > 0.5f ? msg.Direction.Normalized : p.Pose.AimDir;
            FireWeapon(p, ws, origin, dir, MathUtil.Clamp(msg.RenderTime, Now - GameConstants.MaxLagCompensation, Now));
        }

        private void FireWeapon(ServerPlayer p, WeaponState ws, Vec3 origin, Vec3 dir, float renderTime)
        {
            var def = ws.Def;
            var charge = def.ChargeTime > 0 ? MathUtil.Clamp01((Now - ws.LastFire - def.FireInterval) / def.ChargeTime) : 0f;
            if (def.UsesAmmo && !Has(p, Cheats.InfiniteAmmo)) ws.Clip--;
            // Keep a steady cadence while firing continuously; after a pause the cadence restarts from now.
            var next = ws.NextFire + def.FireInterval;
            ws.NextFire = next < Now ? Now + def.FireInterval : next;
            ws.LastFire = Now;
            p.LastAttackAt = Now;
            p.IdleSince = Now;

            // Don't let shots start inside walls (e.g. gun poked through geometry in VR).
            var head = p.HeadWorld;
            var toMuzzle = origin - head;
            var muzzleDist = toMuzzle.Length;
            if (muzzleDist > 0.01f && Map.World.Trace(head, toMuzzle / muzzleDist, muzzleDist, out var blocked))
                origin = blocked.Point - (toMuzzle / muzzleDist) * 0.05f;

            if (def.Kind == WeaponKind.Hitscan) FireHitscan(p, ws, def, origin, dir, renderTime, charge);
            else if (def.Kind == WeaponKind.Projectile) SpawnProjectile(p, ws, def, origin, dir);
            if (def.UsesAmmo && ws.Clip <= 0) TryAutoReload(p, ws);
        }

        private struct ShotTarget
        {
            public ServerPlayer Player;
            public float Distance;
            public bool Head;
        }

        /// <summary>Closest player hit by a ray at the rewound time (lag compensation).</summary>
        private ShotTarget TraceLagCompensated(ServerPlayer shooter, Vec3 origin, Vec3 dir, float maxDist, float renderTime, bool includeTeammates = false)
        {
            var all = TraceAllLagCompensated(shooter, origin, dir, maxDist, renderTime, includeTeammates);
            return all.Count > 0 ? all[0] : new ShotTarget { Distance = maxDist };
        }

        /// <summary>Every player a ray passes through before <paramref name="maxDist"/>, nearest first, at the rewound
        /// time (lag compensation). Used by piercing bullets (WeaponDef.Pierce).</summary>
        private List<ShotTarget> TraceAllLagCompensated(ServerPlayer shooter, Vec3 origin, Vec3 dir, float maxDist, float renderTime, bool includeTeammates = false)
        {
            var hits = new List<ShotTarget>();
            foreach (var o in Players)
            {
                if (o == shooter || !o.Alive || !o.InGame) continue;
                if (!includeTeammates && o.Team == shooter.Team && !MpFriendlyFire.Bool) continue;
                var s = o.SampleAt(renderTime);
                if (!s.Alive) continue;
                var tHead = MathUtil.RaySphere(origin, dir, s.Head, s.HeadRadius);
                ServerPlayer.Capsule(s, out var a, out var b);
                var tBody = MathUtil.RayCapsule(origin, dir, a, b, s.Radius);
                var headHit = tHead >= 0 && (tBody < 0 || tHead <= tBody + 0.05f);
                var t = headHit ? tHead : tBody;
                // Held close, a shield sits inside the (rounder, wider) hit shape of the body. It still comes first.
                if (o.Team != shooter.Team && s.ShieldRay(origin, dir, 0f, out var tShield) && tShield <= (headHit ? t : t + s.Radius)) continue;
                if (t >= 0 && t < maxDist) hits.Add(new ShotTarget { Player = o, Distance = t, Head = headHit });
            }
            hits.Sort((x, y) => x.Distance.CompareTo(y.Distance));
            return hits;
        }

        private void FireHitscan(ServerPlayer p, WeaponState ws, WeaponDef def, Vec3 origin, Vec3 dir, float renderTime, float charge)
        {
            var rng = new FastRandom((uint)(TickCount * 2654435761u) ^ ((uint)p.Id << 16) ^ (uint)ws.Clip);
            var crit = RollCrit(p, def, ref rng);
            var ends = new List<Vec3>(def.Pellets);
            var totals = new Dictionary<ServerPlayer, (float dmg, bool head, Vec3 point, Vec3 dir)>();
            var blocked = new Dictionary<ServerPlayer, (float dmg, Vec3 point)>(); // by a hand-held shield
            var chargeScale = def.ChargeMultiplier > 1 ? MathUtil.Lerp(1f, def.ChargeMultiplier, charge) : 1f;
            for (var i = 0; i < def.Pellets; i++)
            {
                var pd = rng.Cone(dir, def.Spread);
                var maxDist = def.EffectiveRange;
                if (Map.World.Trace(origin, pd, maxDist, out var wh)) maxDist = wh.Distance;
                // Bodies along the bullet: the first one, or up to 1 + Pierce of them for piercing rounds.
                var bodies = TraceAllLagCompensated(p, origin, pd, maxDist, renderTime);
                var limit = 1 + Math.Max(0, def.Pierce);
                if (bodies.Count > limit) bodies.RemoveRange(limit, bodies.Count - limit);
                // An enemy barrier wall in the way soaks up the bullet (all of it at ShieldBulletResist 1).
                var stopAt = bodies.Count >= limit ? bodies[bodies.Count - 1].Distance : maxDist;
                var wallOwner = NearestEnemyWall(p, origin, pd, stopAt, 0f, renderTime, out var tWall, out var handHeld);
                var passed = 1f;
                var endDist = stopAt;
                foreach (var hit in bodies)
                {
                    if (wallOwner != null && tWall <= hit.Distance) break; // handled below, after the wall
                    AddHit(hit, 1f);
                }
                if (wallOwner != null)
                {
                    var resist = handHeld ? 1f : wallOwner.ShieldSpec?.BulletResist ?? 1f;
                    var stopped = def.Damage * (crit ? GameConstants.CritMultiplier : def.FalloffMultiplier(tWall)) * chargeScale * resist;
                    if (!handHeld) DamageShield(wallOwner, stopped);
                    else
                    {
                        blocked.TryGetValue(wallOwner, out var sum);
                        blocked[wallOwner] = (sum.dmg + stopped, origin + pd * tWall);
                    }
                    passed = 1f - resist;
                    if (passed <= 0.001f) endDist = tWall;
                    else foreach (var hit in bodies) if (hit.Distance > tWall) AddHit(hit, passed);
                }
                ends.Add(origin + pd * endDist);

                void AddHit(ShotTarget hit, float through)
                {
                    // Crits: x CritMultiplier and no distance falloff (a crit headshot is still just a crit).
                    var dmg = def.Damage * chargeScale * through;
                    if (crit) dmg *= GameConstants.CritMultiplier;
                    else
                    {
                        dmg *= def.FalloffMultiplier(hit.Distance);
                        if (hit.Head && def.HeadshotMultiplier > 1) dmg *= def.HeadshotMultiplier;
                    }
                    totals.TryGetValue(hit.Player, out var acc);
                    totals[hit.Player] = (acc.dmg + dmg, acc.head || hit.Head, origin + pd * hit.Distance, pd);
                }
            }
            foreach (var kv in totals)
            {
                var flags = kv.Value.head && def.HeadshotMultiplier > 1 ? DamageFlags.Headshot : DamageFlags.None;
                if (crit) flags |= DamageFlags.Crit;
                // Impact shove (sniper rifles): along the bullet, with a little lift so it carries people off their feet.
                if (def.HitKnockback > 0 && kv.Key.Alive)
                {
                    var power = def.HitKnockback * MathUtil.Lerp(1f / 3f, 1f, def.ChargeTime > 0 ? charge : 1f) * (kv.Value.head ? 1.3f : 1f);
                    ApplyImpulse(kv.Key, (kv.Value.dir + new Vec3(0, 0.25f, 0)).Normalized * power);
                }
                Damage(kv.Key, p, kv.Value.dmg, ws.WeaponIndex, flags, kv.Value.point);
            }
            foreach (var kv in blocked) SendBlocked(kv.Key, p, kv.Value.dmg, ws.WeaponIndex, kv.Value.point);
            SendFireFx(p, ws.WeaponIndex, origin, ends, crit);
        }

        private void SendFireFx(ServerPlayer shooter, int weaponIndex, Vec3 origin, List<Vec3> ends, bool crit = false)
        {
            var w = Protocol.BeginFrame((byte)S2C.FireFx, 32 + ends.Count * 12);
            new FireFxMsg { ShooterId = shooter.Id, WeaponIndex = (byte)Math.Max(0, weaponIndex), Crit = crit, Origin = origin, Ends = ends }.Write(w);
            var frame = Protocol.EndFrame(w);
            // The shooter already predicted the normal effect locally; crits are decided here, so they get those too.
            BroadcastFrame(frame, o => (o != shooter || crit) && o.InGame);
        }

        // ------------------------------------------------------------------ projectiles

        private void SpawnProjectile(ServerPlayer p, WeaponState ws, WeaponDef def, Vec3 origin, Vec3 dir)
        {
            if (def.Sticky && def.MaxActive > 0)
            {
                // Over the limit: the oldest bomb goes off, like the classic sticky launcher.
                var mine = projectiles.Where(x => x.Owner == p && x.Def == def && !x.Dead).ToList();
                for (var i = 0; i <= mine.Count - def.MaxActive; i++) Explode(mine[i], mine[i].Position, null);
                projectiles.RemoveAll(x => x.Dead);
            }
            if (projectiles.Count >= 256) projectiles.RemoveAt(0);
            var rng = new FastRandom((uint)(TickCount * 2654435761u) ^ ((uint)p.Id << 16) ^ (uint)ws.Clip ^ 0x5bd1e995u);
            var crit = RollCrit(p, def, ref rng);
            projectiles.Add(new Projectile
            {
                Id = nextProjectileId++, Owner = p, Team = p.Team, WeaponIndex = ws.WeaponIndex, Def = def,
                Position = origin, Velocity = dir * def.ProjectileSpeed, SpawnTime = Now, Crit = crit,
            });
            if (nextProjectileId == 0) nextProjectileId = 1;
            SendFireFx(p, ws.WeaponIndex, origin, new List<Vec3>(), crit);
        }

        public void KillProjectiles() => projectiles.Clear();

        private void UpdateProjectiles(float dt)
        {
            for (var i = projectiles.Count - 1; i >= 0; i--)
            {
                var pr = projectiles[i];
                StepProjectile(pr, dt);
                if (pr.Dead) projectiles.RemoveAt(i);
            }
        }

        private void StepProjectile(Projectile pr, float dt)
        {
            var def = pr.Def;
            if (pr.Owner == null || (!def.Sticky && Now - pr.SpawnTime > 12f)) { pr.Dead = true; return; }
            if (pr.Stuck) return;
            if (def.Fuse > 0 && Now - pr.SpawnTime >= def.Fuse) { Explode(pr, pr.Position, null); return; }

            pr.Velocity = pr.Velocity + Vec3.Down * (GameConstants.Gravity * def.ProjectileGravity * dt);
            var move = pr.Velocity * dt;
            var dist = move.Length;
            if (dist < 1e-5f) return;
            var dir = move / dist;

            var worldHit = Map.World.Trace(pr.Position, dir, dist, out var wh, def.ProjectileRadius);
            var limit = worldHit ? wh.Distance : dist;

            // Direct hits on enemies (and the owner is immune to its own projectile for the first 0.25s).
            ServerPlayer direct = null, shieldOwner = null;
            var directT = limit;
            var shieldT = -1f;
            var handHeld = false;
            foreach (var o in Players)
            {
                if (!o.Alive || !o.InGame) continue;
                if (o == pr.Owner) continue;
                if (o.Team == pr.Team && !MpFriendlyFire.Bool) continue;
                // Enemy barrier walls stop rockets, grenades and stickies that fly into their outer face.
                if (o.Shield(out var wall) && wall.Ray(pr.Position, dir, def.ProjectileRadius, out var ts) && ts <= directT)
                {
                    direct = null; directT = ts; shieldT = ts; shieldOwner = o; handHeld = false;
                }
                // So does a shield held in the hand.
                var hb = o.Hitbox;
                if (!hb.ShieldRay(pr.Position, dir, def.ProjectileRadius, out var tHeld)) tHeld = float.MaxValue;
                if (tHeld <= directT) { direct = null; directT = tHeld; shieldT = tHeld; shieldOwner = o; handHeld = true; }
                if (def.Sticky) continue; // stickies only attach to the world; they never go off on players
                ServerPlayer.Capsule(hb, out var a, out var b);
                var t = MathUtil.RayCapsule(pr.Position, dir, a, b, hb.Radius + def.ProjectileRadius);
                // Held close, the shield sits inside the hit shape of the body. It still comes first.
                if (t >= 0 && tHeld <= t + hb.Radius + def.ProjectileRadius) t = -1f;
                if (t < 0) t = MathUtil.RaySphere(pr.Position, dir, o.HeadWorld, hb.HeadRadius + def.ProjectileRadius);
                if (t >= 0 && t <= directT && t < tHeld) { direct = o; directT = t; shieldT = -1f; shieldOwner = null; }
            }

            if (shieldT >= 0)
            {
                // Hit a wall: it soaks up the projectile's damage, which blows up right there (splash weapons) or just stops.
                var stopped = def.Damage * (pr.Crit ? GameConstants.CritMultiplier : 1f);
                var at = pr.Position + dir * shieldT;
                if (handHeld) SendBlocked(shieldOwner, pr.Owner, stopped, pr.WeaponIndex, at);
                else DamageShield(shieldOwner, stopped);
                if (def.SplashRadius > 0) Explode(pr, at, null);
                else pr.Dead = true;
                return;
            }

            if (direct != null)
            {
                var at = pr.Position + dir * directT;
                if (def.SplashRadius > 0) Explode(pr, at, direct);
                else
                {
                    Damage(direct, pr.Owner, def.Damage * (pr.Crit ? GameConstants.CritMultiplier : 1f), pr.WeaponIndex, pr.Crit ? DamageFlags.Crit : DamageFlags.None, at);
                    pr.Dead = true;
                }
                return;
            }

            if (worldHit)
            {
                if (def.Sticky)
                {
                    pr.Position = wh.Point + wh.Normal * def.ProjectileRadius;
                    pr.Velocity = Vec3.Zero;
                    pr.Stuck = true;
                }
                else if (def.Bounce)
                {
                    var v = pr.Velocity;
                    var n = wh.Normal;
                    v = (v - n * (2f * Vec3.Dot(v, n))) * 0.55f;
                    // Friction along the surface so grenades settle.
                    var normalPart = n * Vec3.Dot(v, n);
                    v = normalPart + (v - normalPart) * 0.8f;
                    pr.Velocity = v;
                    pr.Position = wh.Point + n * 0.02f;
                    pr.Bounced = true;
                    if (v.LengthSq < 0.05f) pr.Velocity = Vec3.Zero;
                }
                else if (def.SplashRadius > 0) Explode(pr, wh.Point + wh.Normal * 0.05f, null);
                else pr.Dead = true;
                return;
            }
            pr.Position = pr.Position + move;
            if (pr.Position.y < Map.World.Min.y - 30f) pr.Dead = true;
        }

        private void Explode(Projectile pr, Vec3 at, ServerPlayer direct)
        {
            pr.Dead = true;
            var def = pr.Def;
            var w = Protocol.BeginFrame((byte)S2C.Explosion);
            new ExplosionMsg { Position = at, Radius = def.SplashRadius, WeaponIndex = (byte)Math.Max(0, pr.WeaponIndex), OwnerId = pr.Owner?.Id ?? 0, Crit = pr.Crit }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w), o => o.InGame);

            // Gather everyone in the blast first, so self-damage can depend on whether an enemy was caught too.
            var hits = new List<(ServerPlayer o, bool self, float d, Vec3 closest)>();
            foreach (var o in Players.ToList())
            {
                if (!o.Alive || !o.InGame) continue;
                var self = o == pr.Owner;
                var teammate = !self && o.Team == pr.Team;
                if (teammate && !MpFriendlyFire.Bool) continue;

                var hb = o.Hitbox;
                ServerPlayer.Capsule(hb, out var a, out var b);
                var closest = MathUtil.ClosestOnSegment(a, b, at);
                var d = Math.Max(0, Vec3.Distance(closest, at) - hb.Radius);
                if (o != direct && d > def.SplashRadius) continue;
                if (o != direct && !Map.World.LineOfSight(at, closest) && !Map.World.LineOfSight(at, o.HeadWorld)) continue;
                hits.Add((o, self, d, closest));
            }
            var enemyHit = hits.Any(h => !h.self && h.o.Team != pr.Team);

            foreach (var (o, self, d, closest) in hits)
            {
                var falloff = o == direct ? def.DirectHitMultiplier : MathUtil.Lerp(1f, 0.5f, d / Math.Max(0.01f, def.SplashRadius));
                var dmg = def.Damage * falloff * (self ? def.SelfDamageScale : pr.Crit ? GameConstants.CritMultiplier : 1f);
                if (self && def.SelfDamageNeedsEnemyHit && !enemyHit) dmg = 0;
                // Blast in front of their shield: less damage and less shove.
                var shieldScale = self ? 1f : 1f - ShieldBlastResist(o, at);
                dmg *= shieldScale;

                if (def.Knockback > 0)
                {
                    var away = o.Center - at;
                    var dirKb = (away.LengthSq < 1e-4f ? Vec3.Up : away.Normalized) + new Vec3(0, 0.35f, 0);
                    var strength = def.Knockback * (1f - 0.5f * MathUtil.Clamp01(d / Math.Max(0.01f, def.SplashRadius)));
                    if (self) strength *= 1.25f * def.SelfKnockback; // generous self-knockback makes rocket/grenade jumps fun
                    var kb = dirKb.Normalized * strength;
                    if ((o.Buttons & StateButtons.Grounded) == 0) // already airborne: bigger shove (air rocket jumps, juggling)
                        kb = new Vec3(kb.x * def.AirKnockbackHorizontal, kb.y * def.AirKnockbackVertical, kb.z * def.AirKnockbackHorizontal);
                    ApplyImpulse(o, kb * shieldScale);
                }
                if (dmg > 0) Damage(o, pr.Owner, dmg, pr.WeaponIndex, DamageFlags.Splash | (self ? DamageFlags.Self : pr.Crit ? DamageFlags.Crit : DamageFlags.None), closest);
            }
        }

        /// <summary>Detonates the player's armed sticky bombs. Bots only detonate when an enemy is in the blast.</summary>
        private void DetonateStickies(ServerPlayer p, bool onlyIfEnemyNear)
        {
            var any = false;
            foreach (var pr in projectiles)
            {
                if (pr.Owner != p || pr.Dead || !pr.Armed(Now)) continue;
                if (onlyIfEnemyNear && !Players.Any(o => o.Alive && o.InGame && o.Team != p.Team && Vec3.Distance(o.Center, pr.Position) < pr.Def.SplashRadius * 0.8f)) continue;
                Explode(pr, pr.Position, null);
                any = true;
            }
            if (any) projectiles.RemoveAll(x => x.Dead);
        }

        private void RemoveStickies(ServerPlayer p)
        {
            foreach (var pr in projectiles) if (pr.Owner == p && pr.Def.Sticky) pr.Dead = true;
        }

        /// <summary>Fraction of a blast at <paramref name="at"/> stopped before it reaches <paramref name="victim"/>: the
        /// strongest raised wall or hand-held shield of the victim's team (their own or a teammate's) standing between
        /// them. They don't stack.</summary>
        private float ShieldBlastResist(ServerPlayer victim, Vec3 at)
        {
            var best = 0f;
            foreach (var o in Players)
            {
                if (!o.Alive || !o.InGame || o.Team != victim.Team) continue;
                var resist = o.ShieldSpec?.BlastResist ?? 0f;
                if (resist > best && o.Shield(out var wall) && wall.Blocks(at, victim.Center)) best = resist;
                var held = o.Active?.Def?.HandShield?.BlastResist ?? 0f;
                if (held > best && o.Hitbox.ShieldBlocks(at, victim.Center)) best = held;
            }
            return best;
        }

        public void ApplyImpulse(ServerPlayer p, Vec3 velocity) => ApplyImpulse(p, velocity, true);

        private void ApplyImpulse(ServerPlayer p, Vec3 velocity, bool chain)
        {
            // Healers whose beam is on this player get dragged along by blasts (one link only, no loops).
            if (chain)
                foreach (var h in Players)
                {
                    if (h == p || !h.Alive || h.HealTarget != p) continue;
                    var beam = h.Active?.Def;
                    if (beam != null && beam.BeamChain > 0) ApplyImpulse(h, velocity * beam.BeamChain, false);
                }
            // The movement check allows extra speed for a while after a shove, scaled to how big the shove was.
            var extra = velocity.Length + 10f;
            p.ImpulseSpeedAllowance = Now < p.ImpulseAllowanceUntil ? p.ImpulseSpeedAllowance + extra : extra;
            p.ImpulseAllowanceUntil = Now + 4f;
            if (p.IsBot) { if (p.Bot != null) p.Bot.Velocity = p.Bot.Velocity + velocity; return; }
            var w = Protocol.BeginFrame((byte)S2C.Impulse);
            w.WriteVec3(velocity);
            p.Send(Protocol.EndFrame(w));
        }

        // ------------------------------------------------------------------ beams and melee

        private void UpdateBeam(ServerPlayer p, WeaponDef def, float dt)
        {
            var origin = p.Pose.AimWorld;
            var aim = p.Pose.AimDir;
            var target = p.HealTarget;
            if (def.BeamAutoTarget) target = AutoHealTarget(p, def, origin, target);
            else if (target != null)
            {
                var dist = Vec3.Distance(origin, target.Center);
                var visible = Map.World.LineOfSight(origin, target.Center) || Map.World.LineOfSight(origin, target.HeadWorld);
                if (!target.Alive || target.Team != p.Team || dist > def.Range * 1.2f) target = null;
                else if (!visible)
                {
                    if (p.HealTargetLostAt < 0) p.HealTargetLostAt = Now;
                    else if (Now - p.HealTargetLostAt > 1f) target = null;
                }
                else p.HealTargetLostAt = -1;
            }
            if (target == null && !def.BeamAutoTarget)
            {
                // Acquire the teammate closest to the aim ray within a 12 degree cone.
                var bestScore = float.MaxValue;
                foreach (var o in Players)
                {
                    if (o == p || !o.Alive || o.Team != p.Team) continue;
                    var to = o.Center - origin;
                    var dist = to.Length;
                    if (dist > def.Range || dist < 0.1f) continue;
                    var angle = (float)Math.Acos(MathUtil.Clamp(Vec3.Dot(to / dist, aim), -1f, 1f)) * MathUtil.Rad2Deg;
                    if (angle > 12f) continue;
                    if (!Map.World.LineOfSight(origin, o.Center)) continue;
                    var score = angle + dist * 0.2f;
                    if (score < bestScore) { bestScore = score; target = o; }
                }
                p.HealTargetLostAt = -1;
            }
            p.HealTarget = target;
            if (target == null) return;
            if (def.BeamMatchSpeed)
            {
                // Remember the patient's top speed for the movement check (with a little grace after detaching).
                var tc = Defs.Class(target.ClassIndex);
                var tScale = 1f;
                foreach (var tw in target.Weapons) if (tw.Def != null) tScale = Math.Max(tScale, tw.Def.ActiveMoveScale);
                p.MatchedSpeed = (tc?.Speed ?? 0f) * tScale;
                p.MatchedSpeedUntil = Now + 1.5f;
            }
            // Heals faster on patients who haven't been hurt recently (up to 3x).
            var ramp = 1f + 2f * MathUtil.Clamp01((Now - target.LastDamagedAt - 10f) / 5f);
            var cap = target.MaxHealth * def.OverhealMax;
            if (def.BeamCharge != BeamCharge.None && !p.BeamChargeOn)
            {
                // (Overheal wears off every tick, so a topped-up patient is always a hair below the cap.)
                var rate = target.Health < cap * ChargeTuning.ToppedUp ? 1f : ChargeTuning.ToppedUpRate;
                if (Rules.State == RoundState.Setup) rate *= ChargeTuning.SetupRate;
                rate /= Math.Max(1, Players.Count(h => h.Alive && h.HealTarget == target)); // healers on one patient share
                p.BeamCharge = Math.Min(1f, p.BeamCharge + dt / def.BeamChargeBuild * rate);
            }
            if (target.Health >= cap) return;
            var amount = Math.Min(def.HealRate * ramp * dt, cap - target.Health);
            target.Health += amount;
            p.HealingDone += amount;
            if ((int)(p.HealingDone / 600f) != (int)((p.HealingDone - amount) / 600f)) p.InfoDirty = true;
        }

        /// <summary>Auto-targeting beam: the most injured teammate (lowest health fraction) in range and in sight. The
        /// current patient is kept unless someone else is clearly worse off, so the beam doesn't flicker.</summary>
        private ServerPlayer AutoHealTarget(ServerPlayer p, WeaponDef def, Vec3 origin, ServerPlayer current)
        {
            float Fraction(ServerPlayer o) => o.Health / Math.Max(1f, o.MaxHealth);
            bool Valid(ServerPlayer o) => o != null && o != p && o.Alive && o.InGame && o.Team == p.Team
                && Vec3.Distance(origin, o.Center) <= def.Range
                && (Map.World.LineOfSight(origin, o.Center) || Map.World.LineOfSight(origin, o.HeadWorld));
            ServerPlayer best = null;
            var bestFraction = float.MaxValue;
            foreach (var o in Players)
            {
                if (!Valid(o)) continue;
                var f = Fraction(o);
                if (f < bestFraction) { bestFraction = f; best = o; }
            }
            if (Valid(current) && (best == null || Fraction(current) <= bestFraction + 0.1f)) return current;
            return best;
        }

        private void HandleMelee(ServerPlayer p, MeleeMsg msg)
        {
            if (!p.Alive || msg.Slot >= p.Weapons.Length) return;
            var ws = p.Weapons[msg.Slot];
            if (ws.Def == null || ws.Def.Kind != WeaponKind.Melee) return;
            if (Now + 0.06f < ws.NextFire) return;
            ws.NextFire = Now + ws.Def.FireInterval;
            ws.LastFire = Now;
            p.LastAttackAt = Now;
            p.IdleSince = Now;

            var target = PlayerById(msg.TargetId);
            var expectedHand = p.Pose.Position + (p.Pose.RightPos.LengthSq > 0 ? p.Pose.RightPos : p.Pose.AimPos);
            var handOk = msg.HandPos.IsFinite && (Vec3.Distance(msg.HandPos, expectedHand) < 1.5f || Vec3.Distance(msg.HandPos, p.Pose.Position + p.Pose.LeftPos) < 1.5f);
            var swingOk = p.Platform == ClientPlatform.Desktop || p.IsBot || msg.HandVelocity.Length >= 1.2f;
            if (target == null || !target.Alive || target == p || !handOk || !swingOk) return;
            if (target.Team == p.Team && !MpFriendlyFire.Bool) return;
            var s = target.SampleAt(MathUtil.Clamp(msg.RenderTime, Now - GameConstants.MaxLagCompensation, Now));
            ServerPlayer.Capsule(s, out var a, out var b);
            var reach = Vec3.Distance(MathUtil.ClosestOnSegment(a, b, msg.HandPos), msg.HandPos) - s.Radius;
            var headReach = Vec3.Distance(s.Head, msg.HandPos) - s.HeadRadius;
            if (Math.Min(reach, headReach) > ws.Def.Range * 0.5f + 0.35f) return;
            if (!Map.World.LineOfSight(p.HeadWorld, msg.HandPos)) return;
            if (MeleeBlocked(p, target, s, ws, msg.HandPos)) return;
            var rng = new FastRandom((uint)(TickCount * 2654435761u) ^ ((uint)p.Id << 16) ^ 0x27d4eb2fu);
            var crit = RollCrit(p, ws.Def, ref rng);
            Damage(target, p, ws.Def.Damage * (crit ? GameConstants.CritMultiplier : 1f), ws.WeaponIndex, DamageFlags.Melee | (crit ? DamageFlags.Crit : DamageFlags.None), msg.HandPos);
        }

        /// <summary>A swing is stopped by the target's hand-held shield if it stands between the attacker and their weapon,
        /// or between the weapon and the body: reach around it, or over the top.</summary>
        private bool MeleeBlocked(ServerPlayer p, ServerPlayer target, HitboxSample s, WeaponState ws, Vec3 weapon)
        {
            if (target.Team == p.Team) return false;
            ServerPlayer.Capsule(s, out var a, out var b);
            if (!s.ShieldBlocks(p.HeadWorld, weapon) && !s.ShieldBlocks(weapon, MathUtil.ClosestOnSegment(a, b, weapon))) return false;
            SendBlocked(target, p, ws.Def.Damage, ws.WeaponIndex, weapon);
            return true;
        }

        // ------------------------------------------------------------------ damage & death

        public void Damage(ServerPlayer victim, ServerPlayer attacker, float amount, int weaponIndex, DamageFlags flags, Vec3 point)
        {
            if (victim == null || !victim.Alive || amount <= 0) return;
            if (attacker != null && attacker != victim)
            {
                if (attacker.Team == victim.Team && !MpFriendlyFire.Bool) return;
                if (Now - victim.SpawnedAt < MpSpawnProtect.Float) return;
            }
            if (victim.Protected(Now)) return; // a charged Guardian Beam (blasts still shove: ApplyImpulse is separate)
            if (Has(victim, Cheats.God)) return;
            // Holding a weapon that changes damage taken (ActiveDamageTaken), and the brief resist after a barrier breaks.
            amount *= victim.Active?.Def?.ActiveDamageTaken ?? 1f;
            if (Now < victim.ShieldResistUntil) amount *= 1f - (victim.ShieldSpec?.BreakResist ?? 0f);
            if (amount <= 0) return;
            var ev = new DamageEvent { Victim = victim, Attacker = attacker, Amount = amount, WeaponIndex = weaponIndex, Flags = flags };
            Events.RaiseDamage(ev);
            if (ev.Cancel || ev.Amount <= 0) return;
            amount = ev.Amount;

            victim.Health -= amount;
            victim.LastDamagedAt = Now;
            if (attacker != null && attacker != victim)
            {
                victim.RecentDamagers[attacker.Id] = Now;
                // LifeSteal: the attacker's weapon heals them for part of the damage (never past max health).
                var steal = Defs.Weapon(weaponIndex)?.LifeSteal ?? 0f;
                if (steal > 0 && attacker.Alive && attacker.Health < attacker.MaxHealth)
                    attacker.Health = Math.Min(attacker.MaxHealth, attacker.Health + amount * steal);
            }

            var msg = new DamageMsg
            {
                VictimId = victim.Id, AttackerId = attacker?.Id ?? 0, WeaponIndex = (byte)Math.Max(0, weaponIndex),
                Amount = (short)Math.Max(1, Math.Round(amount)), VictimHealth = (short)Math.Max(0, Math.Ceiling(victim.Health)), Position = point, Flags = flags,
            };
            var w = Protocol.BeginFrame((byte)S2C.Damage);
            msg.Write(w);
            var frame = Protocol.EndFrame(w);
            victim.Send(frame);
            if (attacker != null && attacker != victim) attacker.Send(frame);
            if (victim.Health <= 0) Kill(victim, attacker, weaponIndex, flags);
        }

        public void Kill(ServerPlayer victim, ServerPlayer killer, int weaponIndex, DamageFlags flags)
        {
            if (!victim.Alive) return;
            victim.Alive = false;
            victim.Health = 0;
            victim.Deaths++;
            victim.DiedAt = Now;
            victim.KillStreak = 0;
            victim.HealTarget = null;

            ServerPlayer assister = null;
            if (killer != null && killer != victim)
            {
                assister = victim.RecentDamagers.Where(kv => kv.Key != killer.Id && Now - kv.Value < 10f)
                    .OrderByDescending(kv => kv.Value).Select(kv => PlayerById(kv.Key)).FirstOrDefault(a => a != null && a.Team != victim.Team);
                assister ??= Players.FirstOrDefault(m => m.Alive && m.HealTarget == killer);
                if (killer.Team != victim.Team) { killer.Kills++; killer.KillStreak++; }
                killer.InfoDirty = true;
            }
            if (assister != null) { assister.Assists++; assister.InfoDirty = true; }
            victim.RespawnAt = Rules.RespawnTimeFor(victim, Now);
            victim.InfoDirty = true;
            RemoveStickies(victim);
            if (victim.ClassIndex >= 0) DropItem(victim.Feet, false, DroppedAmmoFraction);
            Rules.Mode?.OnPlayerKilled(victim, killer);

            var msg = new DeathMsg
            {
                VictimId = victim.Id, KillerId = killer?.Id ?? 0, AssisterId = assister?.Id ?? 0, WeaponIndex = (byte)Math.Max(0, weaponIndex),
                Flags = flags, RespawnDelay = Math.Max(0, victim.RespawnAt - Now), Position = victim.Feet,
            };
            var w = Protocol.BeginFrame((byte)S2C.Death);
            msg.Write(w);
            BroadcastFrame(Protocol.EndFrame(w));
            var weaponName = Defs.Weapon(weaponIndex)?.Id ?? "world";
            if (killer == null || killer == victim) ServerLog.Game($"\"{victim.DisplayName}<{victim.Id}><{Teams.Name(victim.Team)}>\" committed suicide with \"{weaponName}\"");
            else ServerLog.Game($"\"{killer.DisplayName}<{killer.Id}><{Teams.Name(killer.Team)}>\" killed \"{victim.DisplayName}<{victim.Id}><{Teams.Name(victim.Team)}>\" with \"{weaponName}\"{((flags & DamageFlags.Headshot) != 0 ? " (headshot)" : "")}");
            Events.RaisePlayerKilled(victim, killer, weaponIndex);
        }

        /// <summary>Removes a player from play without a death/kill (team change, class change in spawn).</summary>
        public void KillSilently(ServerPlayer p)
        {
            if (!p.Alive) return;
            p.Alive = false;
            p.Health = 0;
            p.DiedAt = Now;
            p.HealTarget = null;
            RemoveStickies(p);
            Rules.Mode?.OnPlayerRemoved(p);
            p.CarriedFlag = null;
            p.InfoDirty = true;
            var w = Protocol.BeginFrame((byte)S2C.Death);
            new DeathMsg { VictimId = p.Id, KillerId = 0, Flags = DamageFlags.Environment, RespawnDelay = 0, Position = p.Feet }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w));
        }

        // ------------------------------------------------------------------ pickups, resupply, hazards

        private void BuildPickupsAndZones()
        {
            pickups.Clear();
            droppedItems.Clear();
            resupplyZones.Clear();
            spawnRooms.Clear();
            hurtZones.Clear();
            foreach (var e in Map.Data.Entities)
            {
                switch (e.Type)
                {
                    case EntityTypes.Health:
                    case EntityTypes.Ammo:
                        if (pickups.Count < 255)
                            pickups.Add(new PickupState { Index = pickups.Count, Entity = e, IsHealth = e.Type == EntityTypes.Health, Fraction = EntityTypes.PickupFraction(e.Prop("size", "medium")) });
                        break;
                    case EntityTypes.Resupply:
                        resupplyZones.Add((new ZoneBox(e.Pos, e.SizeOr(EntityTypes.DefaultResupplyZone)), e.Team));
                        break;
                    case EntityTypes.SpawnRoom:
                        spawnRooms.Add((new ZoneBox(e.Pos, e.SizeOr(new Vec3(8, 4, 8))), e.Team));
                        break;
                    case EntityTypes.Hurt:
                        hurtZones.Add((new ZoneBox(e.Pos, e.SizeOr(new Vec3(4, 2, 4))), e.PropFloat("damage", 1000f)));
                        break;
                }
            }
        }

        public void ResetPickups()
        {
            foreach (var pk in pickups) { pk.Active = true; pk.RespawnAt = 0; }
            foreach (var d in droppedItems) SendDroppedItem(d, false, 0);
            droppedItems.Clear();
        }

        /// <summary>Drops a temporary pickup at (or below) a position, e.g. the ammo pack a dead player leaves.</summary>
        public void DropItem(Vec3 at, bool health, float fraction)
        {
            if (Map?.World == null) return;
            // Land it on the floor under the player (they may have died mid-air).
            var start = at + new Vec3(0, 0.5f, 0);
            var pos = Map.World.Trace(start, Vec3.Down, 60f, out var floor) ? floor.Point : at;
            if (droppedItems.Count >= 32) { SendDroppedItem(droppedItems[0], false, 0); droppedItems.RemoveAt(0); }
            var item = new DroppedItem { Id = nextDroppedId++, Position = pos, IsHealth = health, Fraction = fraction, ExpiresAt = Now + DroppedItemLifetime };
            if (nextDroppedId == 0) nextDroppedId = 1;
            droppedItems.Add(item);
            SendDroppedItem(item, true, 0);
        }

        private void SendDroppedItem(DroppedItem d, bool active, byte playerId)
        {
            var w = Protocol.BeginFrame((byte)S2C.DroppedItem);
            new DroppedItemMsg { Id = d.Id, Active = active, Kind = (byte)(d.IsHealth ? 1 : 0), Position = d.Position, PlayerId = playerId }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w), o => o.InGame);
        }

        /// <summary>Tells a player who just loaded the map about items already lying around.</summary>
        public void SendDroppedItemsTo(ServerPlayer p)
        {
            foreach (var d in droppedItems)
            {
                var w = Protocol.BeginFrame((byte)S2C.DroppedItem);
                new DroppedItemMsg { Id = d.Id, Active = true, Kind = (byte)(d.IsHealth ? 1 : 0), Position = d.Position }.Write(w);
                p.Send(Protocol.EndFrame(w));
            }
        }

        private void UpdateDroppedItems()
        {
            for (var i = droppedItems.Count - 1; i >= 0; i--)
            {
                var d = droppedItems[i];
                if (Now >= d.ExpiresAt) { SendDroppedItem(d, false, 0); droppedItems.RemoveAt(i); continue; }
                foreach (var p in Players)
                {
                    if (!p.Alive || !p.InGame) continue;
                    var delta = p.Feet - d.Position;
                    if (delta.HorizontalLength > 0.85f || delta.y < -0.8f || delta.y > 1.4f) continue;
                    if (d.IsHealth ? Heal(p, d.Fraction) : Refill(p, d.Fraction))
                    {
                        SendDroppedItem(d, false, p.Id);
                        droppedItems.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        public bool InOwnSpawnRoom(ServerPlayer p) => spawnRooms.Any(z => z.team == p.Team && z.zone.Contains(p.Feet)) ||
                                                      resupplyZones.Any(z => z.team == p.Team && z.zone.Contains(p.Feet));

        private void UpdatePickupsAndTriggers(float dt)
        {
            UpdateDroppedItems();
            foreach (var pk in pickups)
            {
                if (!pk.Active)
                {
                    if (Now >= pk.RespawnAt) { pk.Active = true; SendPickupEvent(pk, 0); }
                    continue;
                }
                foreach (var p in Players)
                {
                    if (!p.Alive || !p.InGame) continue;
                    var d = p.Feet - pk.Entity.Pos;
                    if (d.HorizontalLength > 0.85f || d.y < -0.8f || d.y > 1.4f) continue;
                    if (pk.IsHealth ? Heal(p, pk.Fraction) : Refill(p, pk.Fraction))
                    {
                        pk.Active = false;
                        pk.RespawnAt = Now + 10f;
                        SendPickupEvent(pk, p.Id);
                        break;
                    }
                }
            }

            foreach (var p in Players)
            {
                if (!p.Alive || !p.InGame) continue;
                if (Now >= p.ResupplyCooldownUntil)
                {
                    foreach (var z in resupplyZones)
                    {
                        if ((z.team != Team.Unassigned && z.team != p.Team) || !z.zone.Contains(p.Feet)) continue;
                        var healed = Heal(p, 1f);
                        var refilled = Refill(p, 1f);
                        p.ResupplyCooldownUntil = Now + 3f;
                        if (healed || refilled) SendMessage(p, MessageKind.Hint, "Resupplied", 1.5f);
                        break;
                    }
                }
                foreach (var z in hurtZones)
                {
                    if (!z.zone.Contains(p.Feet)) continue;
                    if (z.dps >= 1000f) Kill(p, null, -1, DamageFlags.Environment);
                    else Damage(p, null, z.dps * dt, -1, DamageFlags.Environment, p.Feet);
                    break;
                }
                if (p.Alive && p.Feet.y < Map.World.Min.y - 25f) Kill(p, null, -1, DamageFlags.Environment);
            }
        }

        private void SendPickupEvent(PickupState pk, byte playerId)
        {
            var w = Protocol.BeginFrame((byte)S2C.PickupEvent);
            new PickupEventMsg { PickupIndex = (byte)pk.Index, Active = pk.Active, PlayerId = playerId }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w), o => o.InGame);
        }

        /// <summary>Heals up to max health by a fraction of max health. Returns true if anything was healed.</summary>
        public bool Heal(ServerPlayer p, float fraction)
        {
            if (p.Health >= p.MaxHealth) return false;
            p.Health = Math.Min(p.MaxHealth, p.Health + p.MaxHealth * fraction);
            return true;
        }

        public bool Refill(ServerPlayer p, float fraction)
        {
            var any = false;
            foreach (var ws in p.Weapons)
            {
                if (ws.Def == null || !ws.Def.UsesAmmo) continue;
                if (ws.Def.MaxReserve > 0 && ws.Reserve < ws.Def.MaxReserve)
                {
                    ws.Reserve = Math.Min(ws.Def.MaxReserve, ws.Reserve + Math.Max(1, (int)Math.Ceiling(ws.Def.MaxReserve * fraction)));
                    any = true;
                }
                else if (ws.Def.MaxReserve == 0 && ws.Clip < ws.Def.ClipSize)
                {
                    ws.Clip = Math.Min(ws.Def.ClipSize, ws.Clip + Math.Max(1, (int)Math.Ceiling(ws.Def.ClipSize * fraction)));
                    any = true;
                }
            }
            return any;
        }
    }
}
