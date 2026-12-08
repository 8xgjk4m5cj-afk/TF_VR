using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// The local player's weapons. Firing is predicted locally (muzzle flash, tracers, sound, haptics right away) and
    /// sent to the server, which decides hits. Automatic weapons and beams are driven by the held-trigger state.
    /// Melee in VR is a real swing: move the weapon hand fast into an enemy.
    /// </summary>
    public sealed class LocalWeapons
    {
        private readonly ClientSession session;
        private readonly GameApp app;
        private int classIndex = -1;
        public int Slot { get; private set; }
        private WeaponModels.Built model;
        private float nextFire, spinUp, nextMelee;
        private LineRenderer beam;
        private AudioSource loop;
        private Vector3 lastTip;
        private Vector3 tipVelocity;
        private bool firingHeld, altHeld, specialHeld;
        private float lastAutoFx;
        private float nextBeamBuzz;
        private FastRandom spreadRng = new FastRandom(777);
        private readonly HandReload handReload;
        private readonly AimReticle reticle;
        private ShieldView shield;  // barrier shield from a loadout weapon (WeaponDef.Shield), steered by the off hand
        private float bodyScale = 1f;
        private Light critLight;    // crit boosted (a charged Fury Beam on us): the gun glows
        private readonly ProtectGlow protectGlow; // protected (a charged Guardian Beam): gun and gloves glow all over
        private HeldShield held;    // a shield in the weapon hand (WeaponDef.HandShield), heavy to move
        private SniperRifle sniper; // scoped rifles (WeaponDef.ScopeZoom): scope, recoil, bolt, style tracking

        /// <summary>The local player's last scoped-rifle shot, for style kill callouts (see MultiKill).</summary>
        public struct RifleShot { public float Time; public bool Scoped, Quick, Midair; }
        public RifleShot LastRifleShot { get; private set; } = new RifleShot { Time = -100f };

        public LocalWeapons(ClientSession s, GameApp a)
        {
            session = s;
            app = a;
            beam = app.Fx.NewBeam(new Color(0.6f, 1f, 0.7f, 0.9f), 0.05f);
            handReload = new HandReload(s, a);
            reticle = new AimReticle(a);
            protectGlow = new ProtectGlow(a.Mats, ProtectGlow.Tuning.Own);
        }

        public void Dispose()
        {
            Clear();
            handReload.Dispose();
            reticle.Dispose();
            shield?.Destroy();
            if (critLight != null) Object.Destroy(critLight.gameObject);
            protectGlow.Destroy();
        }

        /// <summary>Looking through a rifle scope right now.</summary>
        public bool Scoped => sniper != null && sniper.Scoped;

        private GameDefs Defs => session.Defs;
        public WeaponDef Current => WeaponIn(Slot);
        private WeaponDef WeaponIn(int slot) => Defs.Weapon(session.LoadoutWeapon(slot));

        public StateButtons HeldButtons =>
            (firingHeld ? StateButtons.Fire : StateButtons.None) | (altHeld ? StateButtons.AltFire : StateButtons.None) |
            (specialHeld ? StateButtons.Special : StateButtons.None);

        /// <summary>The loadout weapon that gives a shield this life (null = none).</summary>
        public WeaponDef ShieldWeapon
        {
            get { for (var s = 0; s < 3; s++) { var w = WeaponIn(s); if (w?.Shield != null) return w; } return null; }
        }

        /// <summary>The loadout beam that builds a charge this life (null = none).</summary>
        public WeaponDef ChargeBeam
        {
            get { for (var s = 0; s < 3; s++) { var w = WeaponIn(s); if (w != null && w.BeamCharge != BeamCharge.None) return w; } return null; }
        }

        public void SetClass(int cls)
        {
            classIndex = cls;
            Slot = 0;
            shield?.Destroy();
            shield = null;
            bodyScale = Defs.Class(cls)?.Scale ?? 1f;
            var spec = ShieldWeapon?.Shield;
            if (spec != null) shield = new ShieldView(spec, MaterialLibrary.TeamColor(session.LocalTeam), app.Mats, own: true);
            spinUp = 0;
            Equip();
        }

        /// <summary>Puts your shield where the server has it: same body axis (head offset scaled by body size, like
        /// the server's hitbox head), the off hand's pointing direction, and the same smoothing.</summary>
        private void PlaceShield(float dt)
        {
            var rig = app.Rig;
            var feet = rig.FeetPosition;
            var head = feet + (rig.Head.position - feet) * bodyScale;
            var pointing = (rig.IsXR ? rig.OffAim : rig.OffHand).forward;
            shield.Update(feet, head, pointing, dt);
        }

        public void Clear()
        {
            sniper?.Dispose();
            sniper = null;
            held?.Dispose();
            held = null;
            if (model != null) Object.Destroy(model.Root);
            model = null;
            if (loop != null) Object.Destroy(loop.gameObject);
            loop = null;
            if (beam != null) beam.enabled = false;
            if (shield != null && !session.Alive) shield.Visible = false; // a weapon switch leaves it up
            firingHeld = altHeld = specialHeld = false;
            app.Rig.Motor.SpeedScale = 1f;
            if (critLight != null) Object.Destroy(critLight.gameObject);
            critLight = null;
            protectGlow?.Update(false, default, app.Rig.GloveParts, null);
            handReload?.Update(null, Slot, null, false); // hide the pouch (death, class change)
            reticle?.Update(false, default, default, 0);
        }

        private const float SwitchDelay = 0.25f; // s; the server's own is a little shorter (GameServer.ApplyState)

        private void Equip()
        {
            Clear();
            var def = Current;
            if (def == null) return;
            model = WeaponModels.Build(def.Model, MaterialLibrary.TeamColor(session.LocalTeam), app.Mats, app.Rig.WeaponMount, def.HandShield);
            if (!app.Rig.IsXR) model.Root.transform.localScale = Vector3.one * 0.9f;
            if (def.HandShield != null) held = new HeldShield(app.Rig, def.HandShield, model);
            if (def.Model == "minigun" || def.Kind == WeaponKind.Beam) loop = app.Sounds.Loop(def.Kind == WeaponKind.Beam ? "beam" : "spin", model.Root.transform, 0.45f);
            nextFire = Mathf.Max(nextFire, Time.time + SwitchDelay);
            nextMelee = Mathf.Max(nextMelee, Time.time + SwitchDelay); // the server refuses earlier hits
            lastTip = model.Muzzle.position;
            if (def.ScopeZoom > 0) sniper = new SniperRifle(app, def, model);
        }

        private void Switch(int slot)
        {
            if (slot == Slot || WeaponIn(slot) == null) return;
            Slot = slot;
            spinUp = 0;
            Equip();
            app.Haptic(0.2f, 0.04f);
        }

        public void Update(float dt, bool allowFire)
        {
            var input = app.Rig.Input;
            var def = Current;
            specialHeld = allowFire && input.Special.IsPressed();
            if (shield != null)
            {
                shield.Visible = session.Alive && session.Local.ShieldUp;
                PlaceShield(dt);
            }
            if (def == null || model == null) { firingHeld = altHeld = false; handReload.Update(null, Slot, null, false); reticle.Update(false, default, default, 0); return; }

            // Weapon switching.
            var typing = !app.IsXR && ScreenKeyboard.IsOpen; // desktop: those are letters
            if (typing) { }
            else if (input.NextWeapon.WasPressedThisFrame() || input.WheelStep > 0) Switch(NextSlot(1));
            else if (input.PrevWeapon.WasPressedThisFrame() || input.WheelStep < 0) Switch(NextSlot(-1));
            else if (input.Slot1.WasPressedThisFrame()) Switch(0);
            else if (input.Slot2.WasPressedThisFrame()) Switch(1);
            else if (input.Slot3.WasPressedThisFrame()) Switch(2);
            def = Current;
            if (!typing && input.Reload.WasPressedThisFrame()) session.SendReload(Slot);

            // VR menus turn the hands into pointing hands: the weapon and the ammo pouch are away until it closes.
            var handsFree = app.IsXR && app.Menu.Visible;
            if (model.Root.activeSelf == handsFree) model.Root.SetActive(!handsFree);
            held?.Update(dt);
            var muzzle = model.Muzzle;
            tipVelocity = Vector3.Lerp(tipVelocity, (muzzle.position - lastTip) / Mathf.Max(dt, 1e-4f), 0.5f);
            lastTip = muzzle.position;

            firingHeld = allowFire && input.Fire.IsPressed();
            altHeld = allowFire && input.AltFire.IsPressed();
            var clip = session.Local.Clip[Slot];
            var reloading = (session.Local.ReloadingMask & (1 << Slot)) != 0;
            var hasAmmo = !def.UsesAmmo || clip > 0;

            switch (def.Kind)
            {
                case WeaponKind.Melee: UpdateMelee(def, allowFire); break;
                case WeaponKind.Beam: UpdateBeam(def); break;
                default:
                    if (def.Automatic) UpdateAutomatic(def, dt, hasAmmo && !reloading);
                    else if (firingHeld && Time.time >= nextFire && hasAmmo && !reloading) FireSemi(def);
                    else if (input.Fire.WasPressedThisFrame() && allowFire && !hasAmmo) app.Sounds.Play2D("click", 0.5f, 0.6f);
                    break;
            }
            // Speed: some weapons speed you up while held (melee 1.5x); some slow you while firing (minigun).
            // A heal beam's speed match never stacks with its own speed bonus: you get whichever is faster.
            var firingScale = def.FiringMoveScale < 1f && (firingHeld || altHeld) && def.Automatic ? def.FiringMoveScale : 1f;
            app.Rig.Motor.SpeedScale = Mathf.Max(firingScale * def.ActiveMoveScale, MatchSpeedScale(def));
            UpdateCritGlow(session.Local.CritBoosted);
            protectGlow.Update(session.Alive && session.Local.Protected, MaterialLibrary.TeamColor(session.LocalTeam), app.Rig.GloveParts, model);
            model.SetCharge(session.Local.BeamCharge);
            sniper?.Update(dt, altHeld, clip > 0);
            handReload.Update(def, Slot, model, session.Alive && !handsFree);
            var (aimFrom, aimDir) = AimRay();
            reticle.Update(def.Crosshair && session.Alive && !Scoped, aimFrom, aimDir, def.EffectiveRange, def.CrosshairStyle == "ring", def.Spread);
            if (model.Spinner != null) model.Spinner.Rotate(0, 0, (def.SpinUp > 0 ? spinUp / def.SpinUp : spinUp) * 1500f * dt, Space.Self); // no spin-up: 0 or 1
        }

        /// <summary>Crit boosted: the gun glows and pulses in team colour.</summary>
        private void UpdateCritGlow(bool on)
        {
            if (on && critLight == null && model != null)
            {
                critLight = new GameObject("Crit Glow").AddComponent<Light>();
                critLight.transform.SetParent(model.Root.transform, false);
                critLight.transform.localPosition = new Vector3(0, 0.05f, 0.2f);
                critLight.type = LightType.Point;
                critLight.range = 1.2f;
                critLight.color = Color.Lerp(MaterialLibrary.TeamColor(session.LocalTeam), Color.white, 0.2f);
                critLight.shadows = LightShadows.None;
            }
            if (critLight == null) return;
            if (critLight.gameObject.activeSelf != on) critLight.gameObject.SetActive(on);
            if (on) critLight.intensity = 2f + 1.5f * Mathf.Sin(Time.time * 9f);
        }

        /// <summary>The server rolled a crit on one of our shots (random crits can't be predicted): draw it over the
        /// normal effect we already showed.</summary>
        public void ServerCritFx(System.Collections.Generic.List<Vec3> ends)
        {
            if (model == null) return;
            var from = model.Muzzle.position;
            app.Sounds.Play("critshot", from, 0.9f);
            var team = MaterialLibrary.TeamColor(session.LocalTeam);
            foreach (var e in ends) app.Fx.CritTracer(from, e.ToUnity(), team);
        }

        private int NextSlot(int dir)
        {
            for (var i = 1; i <= 3; i++)
            {
                var s = ((Slot + dir * i) % 3 + 3) % 3;
                if (WeaponIn(s) != null) return s;
            }
            return Slot;
        }

        private (Vector3 origin, Vector3 dir) AimRay()
        {
            // Looking through a scope: exactly along its crosshair (it sits a little above the barrel).
            if (sniper != null && sniper.ScopeRay(out var from, out var along)) return (from, along);
            var aim = app.Rig.IsXR ? app.Rig.WeaponAim : app.Rig.Head;
            return (aim.position, aim.forward);
        }

        private void FireSemi(WeaponDef def)
        {
            nextFire = Time.time + def.FireInterval;
            var (origin, dir) = AimRay();
            session.SendFire(new FireMsg { Slot = (byte)Slot, Origin = origin.ToVec3(), Direction = dir.ToVec3(), RenderTime = session.RenderTime });
            ShotFx(def, origin, dir);
            if (sniper != null)
            {
                var scoped = sniper.Scoped;
                LastRifleShot = new RifleShot
                {
                    Time = Time.time, Scoped = scoped, Midair = !app.Rig.Motor.Grounded,
                    Quick = scoped && Time.time - sniper.ScopedSince <= SniperRifle.Tuning.QuickscopeWindow,
                };
                sniper.OnShot();
            }
        }

        private void ShotFx(WeaponDef def, Vector3 origin, Vector3 dir)
        {
            var muzzle = model.Muzzle;
            app.Fx.MuzzleFlash(muzzle.position, muzzle.forward, def.Kind == WeaponKind.Projectile ? 0.2f : 0.12f);
            app.Sounds.Play(SoundBank.ShotFor(def.Model), muzzle.position, 0.9f);
            app.Haptic(def.Kind == WeaponKind.Projectile || def.Pellets > 1 ? 0.75f : 0.4f, 0.06f);
            if (def.Kind != WeaponKind.Hitscan) return;
            var boosted = session.Local.CritBoosted;
            if (boosted) app.Sounds.Play("critshot", muzzle.position, 0.8f);
            var color = new Color(1f, 0.9f, 0.6f, 0.9f);
            var team = MaterialLibrary.TeamColor(session.LocalTeam);
            for (var i = 0; i < Mathf.Min(def.Pellets, 12); i++)
            {
                var d = spreadRng.Cone(dir.ToVec3(), def.Spread).ToUnity();
                var range = Mathf.Min(def.EffectiveRange, 1000f);
                var end = origin + d * range;
                if (Physics.Raycast(origin, d, out var hit, range, ~(1 << 2), QueryTriggerInteraction.Ignore))
                {
                    end = hit.point;
                    app.Fx.Impact(hit.point, hit.normal);
                }
                if (boosted) app.Fx.CritTracer(muzzle.position, end, team);
                else if (def.ScopeZoom > 0) app.Fx.Tracer(muzzle.position, end, Effects.RifleTrail, Effects.RifleTrailWidth, Effects.RifleTrailTime);
                else app.Fx.Tracer(muzzle.position, end, color, def.Pellets > 1 ? 0.008f : 0.012f);
            }
        }

        private void UpdateAutomatic(WeaponDef def, float dt, bool canShoot)
        {
            var spinning = firingHeld || altHeld;
            spinUp = def.SpinUp > 0 ? (spinning ? Mathf.Min(def.SpinUp, spinUp + dt) : Mathf.Max(0, spinUp - dt * 2f)) : (spinning ? 1f : 0f);
            if (loop != null)
            {
                if (spinning && !loop.isPlaying) loop.Play();
                else if (!spinning && loop.isPlaying) loop.Stop();
                loop.pitch = def.SpinUp > 0 ? 0.6f + 0.6f * spinUp / def.SpinUp : 1f;
            }
            var ready = def.SpinUp <= 0 || spinUp >= def.SpinUp;
            if (!firingHeld || !ready || !canShoot) return;
            if (Time.time - lastAutoFx < def.FireInterval) return;
            lastAutoFx = Time.time;
            var (origin, dir) = AimRay();
            ShotFx(def, origin, dir);
        }

        /// <summary>Heal beam: run as fast as a faster patient (their class speed and held-weapon bonus).</summary>
        private float MatchSpeedScale(WeaponDef def)
        {
            if (!def.BeamMatchSpeed || !(firingHeld || def.BeamAlwaysOn)) return 1f;
            var id = session.Local.BeamTargetId;
            if (id == 0 || !session.Avatars.TryGetValue(id, out var t) || !t.gameObject.activeSelf) return 1f;
            var tc = Defs.Class(t.ClassIndex);
            var mine = Mathf.Max(0.1f, app.Rig.Motor.Speed);
            var theirs = (tc?.Speed ?? 0f) * (Defs.Weapon(t.WeaponIndex)?.ActiveMoveScale ?? 1f);
            return Mathf.Max(1f, theirs / mine);
        }

        private void UpdateBeam(WeaponDef def)
        {
            var targetId = session.Local.BeamTargetId;
            var active = (firingHeld || def.BeamAlwaysOn) && targetId != 0 && session.Avatars.TryGetValue(targetId, out var target) && target.gameObject.activeSelf;
            beam.enabled = active;
            if (active)
            {
                session.Avatars.TryGetValue(targetId, out var t);
                var charged = session.Local.BeamChargeOn;
                beam.startColor = beam.endColor = Color.Lerp(MaterialLibrary.TeamColor(session.LocalTeam), Color.white, charged ? 0.6f : 0.35f);
                beam.widthMultiplier = charged ? Effects.ChargedBeamWidth : 0.05f;
                if (loop != null) loop.pitch = charged ? 1.5f : 1f;
                Effects.SetBeam(beam, model.Muzzle.position, model.Muzzle.forward, t.transform.position + Vector3.up * 1.1f);
                // Steady gentle hum (fainter and slower for always-on beams, which hum all the time).
                if (Time.time >= nextBeamBuzz) { app.Haptic(def.BeamAlwaysOn ? 0.06f : 0.12f, 0.06f); nextBeamBuzz = Time.time + (def.BeamAlwaysOn ? 0.5f : 0.25f); }
            }
            if (loop != null)
            {
                if (active && !loop.isPlaying) loop.Play();
                else if (!active && loop.isPlaying) loop.Stop();
            }
        }

        private void UpdateMelee(WeaponDef def, bool allowFire)
        {
            if (Time.time < nextMelee || !allowFire) return;
            if (app.Rig.IsXR)
            {
                // A real swing: the weapon tip must be moving fast. Hit whatever enemy it passes through.
                var speed = tipVelocity.magnitude;
                if (speed < (held != null ? held.Spec.BashSpeed : 2.2f)) return;
                var hits = held != null ? held.Touching() : Physics.OverlapSphere(model.Muzzle.position, 0.28f, 1 << 2, QueryTriggerInteraction.Collide);
                foreach (var h in hits)
                {
                    var av = h.GetComponentInParent<RemotePlayerView>();
                    if (av == null || !av.Alive || av.Team == session.LocalTeam) continue;
                    SendMelee(def, av, model.Muzzle.position, tipVelocity);
                    return;
                }
                if (speed > 4f && Time.time >= nextMelee)
                {
                    nextMelee = Time.time + 0.25f;
                    app.Sounds.Play("swing", model.Muzzle.position, 0.5f);
                }
                return;
            }
            if (!firingHeld) return;
            nextMelee = Time.time + def.FireInterval;
            app.Sounds.Play("swing", model.Muzzle.position, 0.7f);
            var head = app.Rig.Head;
            if (Physics.Raycast(head.position, head.forward, out var hit, 1.9f, 1 << 2, QueryTriggerInteraction.Collide))
            {
                var av = hit.collider.GetComponentInParent<RemotePlayerView>();
                if (av != null && av.Alive && av.Team != session.LocalTeam)
                    SendMelee(def, av, hit.point - head.forward * 0.15f, head.forward * 4f);
            }
        }

        private void SendMelee(WeaponDef def, RemotePlayerView target, Vector3 handPos, Vector3 velocity)
        {
            nextMelee = Time.time + def.FireInterval;
            session.SendMelee(new MeleeMsg { Slot = (byte)Slot, TargetId = target.Id, HandPos = handPos.ToVec3(), HandVelocity = velocity.ToVec3(), RenderTime = session.RenderTime });
            app.Sounds.Play("thud", handPos, 1f);
            app.Haptic(0.9f, 0.08f);
        }
    }
}
