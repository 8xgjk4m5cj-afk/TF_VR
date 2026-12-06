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
        private bool firingHeld, altHeld;
        private float lastAutoFx;
        private FastRandom spreadRng = new FastRandom(777);
        private readonly HandReload handReload;
        private readonly AimReticle reticle;
        private GameObject shield; // class barrier wall (ClassDef.ShieldArc), steered by the off hand
        private ClassDef shieldClass;

        public LocalWeapons(ClientSession s, GameApp a)
        {
            session = s;
            app = a;
            beam = app.Fx.NewBeam(new Color(0.6f, 1f, 0.7f, 0.9f), 0.05f);
            handReload = new HandReload(s, a);
            reticle = new AimReticle(a);
        }

        public void Dispose()
        {
            Clear();
            handReload.Dispose();
            reticle.Dispose();
            if (shield != null) Object.Destroy(shield);
        }

        private GameDefs Defs => session.Defs;
        public WeaponDef Current => WeaponIn(Slot);
        private WeaponDef WeaponIn(int slot) => Defs.Weapon(session.LoadoutWeapon(slot));

        public StateButtons HeldButtons =>
            (firingHeld ? StateButtons.Fire : StateButtons.None) | (altHeld ? StateButtons.AltFire : StateButtons.None);

        public void SetClass(int cls)
        {
            classIndex = cls;
            Slot = 0;
            if (shield != null) Object.Destroy(shield);
            shield = null;
            var c = Defs.Class(cls);
            shieldClass = c;
            if (c != null && c.ShieldArc > 0)
            {
                shield = WeaponModels.BuildShieldWall(c, MaterialLibrary.TeamColor(session.LocalTeam), app.Mats, own: true);
                PlaceShield();
            }
            spinUp = 0;
            Equip();
        }

        /// <summary>Puts your wall where the server has it: same body axis (head offset scaled by body size, like the
        /// server's hitbox head) and the off hand's pointing direction.</summary>
        private void PlaceShield()
        {
            var rig = app.Rig;
            var feet = rig.FeetPosition;
            var head = feet + (rig.Head.position - feet) * (shieldClass?.Scale ?? 1f);
            var pointing = (rig.IsXR ? rig.OffAim : rig.OffHand).forward;
            if (ShieldWall.For(shieldClass, feet.ToVec3(), head.ToVec3(), pointing.ToVec3(), out var wall))
                WeaponModels.PlaceShieldWall(shield, wall);
        }

        public void Clear()
        {
            if (model != null) Object.Destroy(model.Root);
            model = null;
            if (loop != null) Object.Destroy(loop.gameObject);
            loop = null;
            if (beam != null) beam.enabled = false;
            firingHeld = altHeld = false;
            app.Rig.Motor.SpeedScale = 1f;
            handReload?.Update(null, Slot, null, false); // hide the pouch (death, class change)
            reticle?.Update(false, default, default, 0);
        }

        private void Equip()
        {
            Clear();
            var def = Current;
            if (def == null) return;
            model = WeaponModels.Build(def.Model, MaterialLibrary.TeamColor(session.LocalTeam), app.Mats, app.Rig.WeaponMount);
            if (!app.Rig.IsXR) model.Root.transform.localScale = Vector3.one * 0.9f;
            if (def.Model == "minigun" || def.Model == "beam") loop = app.Sounds.Loop(def.Model == "beam" ? "beam" : "spin", model.Root.transform, 0.45f);
            nextFire = Mathf.Max(nextFire, Time.time + 0.25f);
            lastTip = model.Muzzle.position;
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
            var wallUp = session.Alive && session.Local.ShieldUp;
            if (shield != null && shield.activeSelf != wallUp) shield.SetActive(wallUp);
            if (shield != null && shield.activeSelf) PlaceShield();
            if (def == null || model == null) { firingHeld = altHeld = false; handReload.Update(null, Slot, null, false); reticle.Update(false, default, default, 0); return; }

            // Weapon switching.
            if (input.NextWeapon.WasPressedThisFrame() || input.WheelStep > 0) Switch(NextSlot(1));
            else if (input.PrevWeapon.WasPressedThisFrame() || input.WheelStep < 0) Switch(NextSlot(-1));
            else if (input.Slot1.WasPressedThisFrame()) Switch(0);
            else if (input.Slot2.WasPressedThisFrame()) Switch(1);
            else if (input.Slot3.WasPressedThisFrame()) Switch(2);
            def = Current;
            if (input.Reload.WasPressedThisFrame()) session.SendReload(Slot);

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
            var firingScale = def.FiringMoveScale < 1f && (firingHeld || altHeld) && def.Automatic ? def.FiringMoveScale : 1f;
            app.Rig.Motor.SpeedScale = firingScale * def.ActiveMoveScale * MatchSpeedScale(def);
            handReload.Update(def, Slot, model, session.Alive);
            var (aimFrom, aimDir) = AimRay();
            reticle.Update(def.Crosshair && session.Alive, aimFrom, aimDir, def.EffectiveRange);
            if (model.Spinner != null) model.Spinner.Rotate(0, 0, spinUp / Mathf.Max(0.01f, def.SpinUp) * 1500f * dt, Space.Self);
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
            var aim = app.Rig.IsXR ? app.Rig.WeaponAim : app.Rig.Head;
            return (aim.position, aim.forward);
        }

        private void FireSemi(WeaponDef def)
        {
            nextFire = Time.time + def.FireInterval;
            var (origin, dir) = AimRay();
            session.SendFire(new FireMsg { Slot = (byte)Slot, Origin = origin.ToVec3(), Direction = dir.ToVec3(), RenderTime = session.RenderTime });
            ShotFx(def, origin, dir);
        }

        private void ShotFx(WeaponDef def, Vector3 origin, Vector3 dir)
        {
            var muzzle = model.Muzzle;
            app.Fx.MuzzleFlash(muzzle.position, muzzle.forward, def.Kind == WeaponKind.Projectile ? 0.2f : 0.12f);
            app.Sounds.Play(SoundBank.ShotFor(def.Model), muzzle.position, 0.9f);
            app.Haptic(def.Kind == WeaponKind.Projectile || def.Pellets > 1 ? 0.75f : 0.4f, 0.06f);
            if (def.Kind != WeaponKind.Hitscan) return;
            var color = new Color(1f, 0.9f, 0.6f, 0.9f);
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
                app.Fx.Tracer(muzzle.position, end, color, def.Pellets > 1 ? 0.008f : 0.012f);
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
            if (!def.BeamMatchSpeed || !firingHeld) return 1f;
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
            var active = firingHeld && targetId != 0 && session.Avatars.TryGetValue(targetId, out var target) && target.gameObject.activeSelf;
            beam.enabled = active;
            if (active)
            {
                session.Avatars.TryGetValue(targetId, out var t);
                beam.startColor = beam.endColor = Color.Lerp(MaterialLibrary.TeamColor(session.LocalTeam), Color.white, 0.35f);
                Effects.SetBeam(beam, model.Muzzle.position, model.Muzzle.forward, t.transform.position + Vector3.up * 1.1f);
                if (Random.value < 0.1f) app.Haptic(0.12f, 0.03f);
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
                if (speed < 2.2f) return;
                var hits = Physics.OverlapSphere(model.Muzzle.position, 0.28f, 1 << 2, QueryTriggerInteraction.Collide);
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
