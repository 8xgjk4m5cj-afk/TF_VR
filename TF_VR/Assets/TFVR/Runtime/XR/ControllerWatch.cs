using System;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Input;

namespace TFVR.Client
{
    /// <summary>
    /// Notices when the controllers are taken away. Steam Link's "Enable Hand Tracking Passthrough" (on by default)
    /// swaps controllers the headset loses sight of (dark room, under the desk) for camera-tracked hands: trigger and
    /// grip turn into pinches, the hands lag behind as if in honey, and there is no thumbstick and no vibration, so you
    /// stop moving. SteamVR did that 25 times in the owner's session of 2026-12-06. The game can't prevent it, but it
    /// can say what is going on, leave a line in the log, and let vibration start fresh when the controllers are back.
    /// </summary>
    public sealed class ControllerWatch
    {
        public static class Tuning
        {
            public const float CheckEvery = 0.1f;  // s
            public const float LostAfter = 0.5f;   // s without a thumbstick before we say so (swaps take a moment)
        }

        private sealed class Stick
        {
            public string Name;
            public bool Seen;          // has been live at least once (so a runtime that can't tell never raises an alarm)
            public float GoneSince = -1f;
            public bool Lost;
        }

        private readonly PlayerRig rig;
        private readonly Stick left = new Stick { Name = "left" }, right = new Stick { Name = "right" };
        private float nextCheck;
        private bool focused = true;

        /// <summary>A controller that worked before is gone or replaced by a tracked hand.</summary>
        public bool Lost => left.Lost || right.Lost;

        /// <summary>Raised with the new value of <see cref="Lost"/>.</summary>
        public event Action<bool> LostChanged;
        /// <summary>The headset stopped (false) or started (true) giving this game its input: SteamVR dashboard, Quest
        /// menu, headset taken off. Not the same as the desktop window's focus.</summary>
        public event Action<bool> FocusChanged;

        public ControllerWatch(PlayerRig r) { rig = r; }

        public void Update()
        {
            var now = Time.unscaledTime;
            if (now < nextCheck) return;
            nextCheck = now + Tuning.CheckEvery;

            var f = OpenXRUtility.IsSessionFocused;
            if (f != focused) { focused = f; FocusChanged?.Invoke(f); }
            var wasLost = Lost;
            if (f)
            {
                Check(left, OpenXRInput.GetActionIsActive(rig.Input.LeftStick), now);
                Check(right, OpenXRInput.GetActionIsActive(rig.Input.RightStick), now);
            }
            else // no input at all right now: nothing to conclude
            {
                if (!left.Lost) left.GoneSince = -1f;
                if (!right.Lost) right.GoneSince = -1f;
            }
            if (Lost != wasLost) LostChanged?.Invoke(Lost);
        }

        private static void Check(Stick s, bool live, float now)
        {
            if (live)
            {
                if (s.Lost) Debug.Log($"Controllers: {s.Name} controller is back after {now - s.GoneSince:0.0} s.");
                s.Seen = true;
                s.Lost = false;
                s.GoneSince = -1f;
                return;
            }
            if (!s.Seen) return;
            if (s.GoneSince < 0f) s.GoneSince = now;
            if (s.Lost || now - s.GoneSince < Tuning.LostAfter) return;
            s.Lost = true;
            Debug.LogWarning($"Controllers: {s.Name} controller lost (asleep, or SteamVR switched to hand tracking). No thumbstick until it is back.");
        }
    }
}
