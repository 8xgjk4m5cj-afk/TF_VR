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
            public const float GrabRadius = 0.2f;     // how close the hand must be to grab
            public const float LoadRadius = 0.12f;    // how close the round must be to the load port
        }

        private readonly ClientSession session;
        private readonly GameApp app;
        private readonly Transform pouch;
        private readonly Renderer glow;
        private readonly Material glowMat;
        private GameObject held;
        private int heldSlot = -1;

        public HandReload(ClientSession s, GameApp a)
        {
            session = s;
            app = a;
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
            if (!show) { pouch.gameObject.SetActive(false); DropHeld(); return; }
            pouch.gameObject.SetActive(true);
            PlacePouch();
            if (heldSlot != slot) DropHeld();

            var hand = app.Rig.OffHand;
            var clip = session.Local.Clip[slot];
            var reserve = session.Local.Reserve[slot];
            var needsAmmo = clip < def.ClipSize && reserve > 0;
            var near = Vector3.Distance(hand.position, pouch.position) < Tuning.GrabRadius;

            // Pouch glow: bright when your hand can grab, pulsing when the clip is empty, off when full.
            glow.enabled = needsAmmo && held == null;
            var pulse = clip == 0 ? 0.25f + 0.25f * Mathf.Sin(Time.time * 8f) : 0f;
            glowMat.SetColor("_BaseColor", new Color(1f, 0.8f, 0.3f, near ? 0.6f : 0.2f + pulse));

            var grabbing = app.Rig.Input.Grab.IsPressed();
            if (held == null)
            {
                if (needsAmmo && near && app.Rig.Input.Grab.WasPressedThisFrame())
                {
                    held = WeaponModels.BuildAmmoItem(def.Model, MaterialLibrary.TeamColor(session.LocalTeam), app.Mats, hand);
                    held.transform.localPosition = new Vector3(0, -0.02f, 0.04f);
                    heldSlot = slot;
                    app.Sounds.Play("click", hand.position, 0.4f, 0.8f);
                    HapticOff(0.25f, 0.04f);
                }
                return;
            }

            if (!grabbing) { DropHeld(); return; } // let go away from the gun: the round goes back in the pouch
            if (model?.LoadPort != null && Vector3.Distance(held.transform.position, model.LoadPort.position) < Tuning.LoadRadius)
            {
                session.SendReloadInsert(slot);
                app.Sounds.Play(def.SingleRoundReload ? "load" : "mag_in", model.LoadPort.position, 0.8f);
                app.Haptic(0.5f, 0.05f, both: true);
                Object.Destroy(held);
                held = null;
            }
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

        private void HapticOff(float amp, float dur)
        {
            // Only the off hand should buzz when grabbing; GameApp.Haptic targets the weapon hand, so use both lightly.
            app.Haptic(amp * 0.6f, dur, both: true);
        }

        private void DropHeld()
        {
            if (held != null) Object.Destroy(held);
            held = null;
            heldSlot = -1;
        }

        public void Dispose()
        {
            DropHeld();
            if (pouch != null) Object.Destroy(pouch.gameObject);
        }
    }
}
