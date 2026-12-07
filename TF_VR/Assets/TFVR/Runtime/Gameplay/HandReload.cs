using TFVR.Shared.Game;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// VR hands-on reloading. An ammo pouch rides on the hip opposite the weapon hand. Squeeze Grab (off-hand grip by
    /// default) at the pouch to take a round - a shell, rocket, grenade or sticky bomb, or a magazine for pistols and
    /// SMGs - then bring it to the gun's load port to load it. "single" weapons take one round per insert, "magazine"
    /// weapons fill in one go. The server validates every insert (spare ammo, room in the clip, insert rate).
    ///
    /// The pouch is placed relative to the HEAD, not the floor, so it's in the same comfortable spot seated or
    /// standing: a little out from the hip and forward, so you reach for it without fully extending your arm.
    /// All placement numbers are in <see cref="Tuning"/> for easy revision.
    /// </summary>
    public sealed class HandReload
    {
        public static class Tuning
        {
            public const float BelowHead = 0.62f;     // meters below the eyes
            public const float Sideways = 0.30f;      // out to the side (off-hand side)
            public const float Forward = 0.10f;       // slightly in front of the body
            public const float GrabRadius = 0.35f;    // how close the hand must be to grab (generous: no need to look)
            public const float LoadRadius = 0.3f;     // how close the round must be to a load port
            public const float HoverBuzz = 0.35f;     // vibration when the hand is over the pouch and ammo can be taken
            public const float HoverBuzzTime = 0.06f;
            public const float HoverExitRadius = 0.42f; // the hand must move this far out before the hover buzz re-arms
            public const float HoverRebuzzGap = 0.4f;   // s: never hover-buzz more often than this
            public const float GrabBuzz = 0.5f;       // vibration when a round is taken
            public const float LoadBuzz = 0.7f;       // vibration when a round goes in
            public const float ConfirmTime = 1f;      // s the server has to count a loaded round before we call it refused
        }

        private readonly ClientSession session;
        private readonly GameApp app;
        private readonly Transform pouch;
        private readonly Renderer glow;
        private readonly Material glowMat;
        private GameObject held;
        private int heldSlot = -1;
        private float readyAt;          // the weapon's insert cooldown: nothing loads (or buzzes) before this
        private int askedSlot = -1;     // we loaded a round here and the server's ammo count hasn't moved yet (-1 = none)
        private int askedClip, askedReserve;
        private float askedUntil;
        private bool letGoFirst;        // the server didn't take it: open the hand before another round can be taken
        private bool wasHoverReady;
        private bool inHoverZone;       // hysteresis: entered at GrabRadius, left at HoverExitRadius
        private float lastHoverBuzz = -10f;

        public HandReload(ClientSession s, GameApp a)
        {
            session = s;
            app = a;
            if (app.Haptics != null) app.Haptics.FocusChanged += ResetHover;
            pouch = new GameObject("Ammo Pouch").transform;
            var bag = MapWorld.Primitive(PrimitiveType.Cube, pouch, Vector3.zero, new Vector3(0.16f, 0.12f, 0.09f), app.Mats.Lit(new Color(0.3f, 0.27f, 0.2f), 0.25f));
            bag.transform.localPosition = Vector3.zero;
            var flap = MapWorld.Primitive(PrimitiveType.Cube, pouch, Vector3.zero, new Vector3(0.165f, 0.03f, 0.095f), app.Mats.Lit(new Color(0.22f, 0.2f, 0.15f), 0.25f));
            flap.transform.localPosition = new Vector3(0, 0.055f, 0);
            glowMat = app.Mats.NewUnlitInstance(new Color(1f, 0.8f, 0.3f, 0.35f));
            var g = MapWorld.Primitive(PrimitiveType.Cube, pouch, Vector3.zero, new Vector3(0.2f, 0.16f, 0.13f), glowMat);
            g.transform.localPosition = Vector3.zero;
            glow = g.GetComponent<Renderer>();
            pouch.gameObject.SetActive(false);
        }

        private bool Enabled => app.IsXR && app.Settings.ManualReload;

        /// <summary>Called every frame by LocalWeapons with the current weapon.</summary>
        public void Update(WeaponDef def, int slot, WeaponModels.Built model, bool alive)
        {
            var show = Enabled && alive && def != null && def.Reloads;
            if (!show) { pouch.gameObject.SetActive(false); DropHeld(); ResetHover(); askedSlot = -1; letGoFirst = false; return; }
            pouch.gameObject.SetActive(true);
            PlacePouch();
            if (heldSlot != slot) DropHeld();

            var hand = app.Rig.OffHand;
            var clip = session.Local.Clip[slot];
            var reserve = session.Local.Reserve[slot];
            var needsAmmo = clip < def.ClipSize && reserve > 0;
            var grabbing = app.Rig.Input.Grab.IsPressed();
            CheckLastRound(def, slot, clip, reserve, grabbing);
            var ready = Time.time >= readyAt && askedSlot < 0 && !letGoFirst;
            var dist = Vector3.Distance(hand.position, pouch.position);
            var near = dist < Tuning.GrabRadius;
            // The pouch follows the head, so a resting hand sits right at the grab edge and wobbles across it; the
            // hover buzz uses a wider exit edge so it doesn't flicker on and off.
            inHoverZone = inHoverZone ? dist < Tuning.HoverExitRadius : near;

            // Pouch glow: bright when your hand can grab, pulsing when the clip is empty, off when full.
            glow.enabled = needsAmmo && held == null;
            var pulse = clip == 0 ? 0.25f + 0.25f * Mathf.Sin(Time.time * 8f) : 0f;
            glowMat.SetColor("_BaseColor", new Color(1f, 0.8f, 0.3f, near && ready ? 0.6f : 0.2f + pulse));

            // Buzz the off hand once when it's over the pouch and a round can be taken (and again each time the
            // insert cooldown finishes while it stays there), so you can reload by feel without looking.
            var hoverReady = held == null && needsAmmo && inHoverZone && ready;
            // (If the gap holds a buzz back, the edge isn't used up: it buzzes as soon as the gap has passed.)
            if (hoverReady && !wasHoverReady)
            {
                if (Time.time - lastHoverBuzz >= Tuning.HoverRebuzzGap)
                {
                    app.HapticOffHand(Tuning.HoverBuzz, Tuning.HoverBuzzTime);
                    lastHoverBuzz = Time.time;
                    wasHoverReady = true;
                }
            }
            else wasHoverReady = hoverReady;

            if (held == null)
            {
                if (needsAmmo && near && grabbing && ready)
                {
                    held = WeaponModels.BuildAmmoItem(def.Model, MaterialLibrary.TeamColor(session.LocalTeam), app.Mats, hand);
                    held.transform.localPosition = new Vector3(0, -0.02f, 0.04f);
                    heldSlot = slot;
                    app.Sounds.Play("click", hand.position, 0.4f, 0.8f);
                    app.HapticOffHand(Tuning.GrabBuzz, 0.04f);
                }
                return;
            }

            if (!grabbing) { DropHeld(); return; } // let go away from the gun: the round goes back in the pouch
            var port = NearestPort(model, held.transform.position);
            if (port != null && ready)
            {
                session.SendReloadInsert(slot);
                readyAt = Time.time + def.InsertInterval;
                askedSlot = slot;
                askedClip = clip;
                askedReserve = reserve;
                askedUntil = Time.time + Tuning.ConfirmTime;
                app.Sounds.Play(def.SingleRoundReload ? "load" : "mag_in", port.position, 0.8f);
                app.Haptic(Tuning.LoadBuzz, 0.05f, both: true);
                Object.Destroy(held);
                held = null;
            }
        }

        /// <summary>A loaded round counts when the server's ammo numbers move. If they don't, stop: with the grip held
        /// between pouch and gun the game used to take and load "another" round forever, buzzing both hands each time
        /// (2026-12-06, when the server refused every reload after a map change).</summary>
        private void CheckLastRound(WeaponDef def, int slot, int clip, int reserve, bool grabbing)
        {
            if (!grabbing) letGoFirst = false;
            if (askedSlot < 0) return;
            if (askedSlot != slot || clip != askedClip || reserve != askedReserve) { askedSlot = -1; return; }
            if (Time.time < askedUntil) return;
            askedSlot = -1;
            letGoFirst = grabbing;
            Debug.LogWarning($"Hand reload: the server didn't take the round ({def.Id} {clip}/{def.ClipSize}, {reserve} spare).");
        }

        private static Transform NearestPort(WeaponModels.Built model, Vector3 at)
        {
            if (model == null) return null;
            foreach (var p in model.LoadPorts)
                if (Vector3.Distance(at, p.position) < Tuning.LoadRadius) return p;
            return null;
        }

        private void PlacePouch()
        {
            var head = app.Rig.Head;
            var fwd = head.forward;
            fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = app.Rig.transform.forward;
            fwd.Normalize();
            var right = Vector3.Cross(Vector3.up, fwd);
            var side = app.Rig.LeftHanded ? 1f : -1f; // off-hand side
            pouch.position = head.position + Vector3.down * Tuning.BelowHead + right * (Tuning.Sideways * side) + fwd * Tuning.Forward;
            pouch.rotation = Quaternion.LookRotation(fwd);
        }

        private void DropHeld()
        {
            if (held != null) Object.Destroy(held);
            held = null;
            heldSlot = -1;
        }

        /// <summary>Re-arms the hover buzz (pouch hidden, or vibration was reset because focus changed).</summary>
        private void ResetHover()
        {
            wasHoverReady = false;
            inHoverZone = false;
        }

        public void Dispose()
        {
            if (app.Haptics != null) app.Haptics.FocusChanged -= ResetHover;
            DropHeld();
            if (pouch != null) Object.Destroy(pouch.gameObject);
        }
    }
}
