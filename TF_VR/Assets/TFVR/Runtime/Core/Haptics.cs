using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.OpenXR.Input;
using XRNode = UnityEngine.XR.XRNode;
using XRInputDevices = UnityEngine.XR.InputDevices;

namespace TFVR.Client
{
    /// <summary>
    /// Every controller vibration goes through here (GameApp.Haptic / HapticOffHand call it).
    ///
    /// Why a central place: the game used to fire each buzz straight at the controller. With SteamVR + Steam Link
    /// that caused trouble: many tiny overlapping pulses (a new pulse replaces the one playing, so a weak short one
    /// could chop a strong one into flicker), nothing ever told the controllers to STOP (so a vibration started at
    /// launch by the runtime ran on), and pulses sent while the headset was showing a system overlay were silently
    /// lost. Now:
    ///  - requests from one frame are merged per hand and sent once, at most every <see cref="Tuning.MinSendGap"/>
    ///    seconds, and a weaker pulse never cuts off a stronger one still playing;
    ///  - pulses use OpenXR's haptic action (the documented path); the old rumble command is only a fallback;
    ///  - all vibration is stopped at boot (twice), on focus loss/regain, when lost controllers come back, on pause,
    ///    when entering the menu and on quit;
    ///  - a pulse with no controller to play it (SteamVR swapped it for hand tracking) doesn't count as played: it waits
    ///    for the controller as long as it would have lasted.
    /// </summary>
    public sealed class Haptics
    {
        public static class Tuning
        {
            public const float MinPulse = 0.05f;          // s: shorter pulses get lost or feel like a tick over Steam Link
            public const float MinSendGap = 0.04f;        // s between pulses sent to one hand (stronger ones may cut in)
            public const float StopAfterBootDelay = 1f;   // s after boot to send a second "stop everything"
        }

        private sealed class Hand
        {
            public string Usage;
            public XRNode Node;
            public InputAction Action;
            public float PendingAmp, PendingEnd;  // merged request waiting to be sent (amp 0 = none)
            public float PlayingAmp, PlayingEnd;  // what was last sent and until when it plays
            public float LastSend = -10f;
        }

        private readonly Hand left, right;
        private bool warnedFallback, warnedNoDevice;

        /// <summary>Raised after all vibration was stopped because the app lost or regained focus or its controllers
        /// (HandReload uses it to re-arm its "hand over the pouch" buzz).</summary>
        public event System.Action FocusChanged;

        public Haptics()
        {
            left = NewHand("LeftHaptic", CommonUsages.LeftHand, XRNode.LeftHand);
            right = NewHand("RightHaptic", CommonUsages.RightHand, XRNode.RightHand);
        }

        private static Hand NewHand(string name, string usage, XRNode node)
        {
            // Same binding XR Interaction Toolkit uses for its haptics: the controller profile's haptic output.
            var action = new InputAction(name, InputActionType.PassThrough, $"<XRController>{{{usage}}}/{{Haptic}}");
            action.Enable();
            return new Hand { Usage = usage, Node = node, Action = action };
        }

        /// <summary>Queue a pulse on one hand. Pulses asked for in the same frame are merged (strongest, longest).</summary>
        public void Request(bool leftHand, float amplitude, float duration)
        {
            amplitude = Mathf.Clamp01(amplitude);
            if (amplitude <= 0f) return;
            var h = leftHand ? left : right;
            var end = Time.unscaledTime + Mathf.Max(duration, Tuning.MinPulse);
            h.PendingAmp = Mathf.Max(h.PendingAmp, amplitude);
            h.PendingEnd = Mathf.Max(h.PendingEnd, end);
        }

        /// <summary>Called once per frame (GameApp.LateUpdate) to send the merged pulses.</summary>
        public void Flush()
        {
            Flush(left);
            Flush(right);
        }

        private void Flush(Hand h)
        {
            if (h.PendingAmp <= 0f) return;
            var now = Time.unscaledTime;
            var remaining = h.PendingEnd - now;
            if (remaining < Tuning.MinPulse * 0.5f) { ClearPending(h); return; } // waited too long: it's over

            var playing = now < h.PlayingEnd;
            if (playing && h.PendingAmp <= h.PlayingAmp)
            {
                // Never chop a stronger pulse with a weaker one: if it ends first it adds nothing (drop it), otherwise
                // it waits and plays out the rest once the strong one is done.
                if (h.PendingEnd <= h.PlayingEnd + 0.01f) ClearPending(h);
                return;
            }
            // Rate limit (a stronger pulse may always cut in).
            if (now - h.LastSend < Tuning.MinSendGap && !playing) return;

            // A stronger pulse cutting into a weaker, longer one: the weaker one's tail resumes afterwards.
            var resumeAmp = playing ? h.PlayingAmp : 0f;
            var resumeEnd = h.PlayingEnd;
            var amp = h.PendingAmp;
            var dur = Mathf.Max(remaining, Tuning.MinPulse);
            if (!Send(h, amp, dur)) return; // no controller: still pending, and dropped above once its time is over
            h.PlayingAmp = amp;
            h.PlayingEnd = now + dur;
            h.LastSend = now;
            ClearPending(h);
            if (resumeAmp > 0f && resumeEnd > h.PlayingEnd + Tuning.MinPulse * 0.5f) { h.PendingAmp = resumeAmp; h.PendingEnd = resumeEnd; }
        }

        private static void ClearPending(Hand h) { h.PendingAmp = 0f; h.PendingEnd = 0f; }

        /// <summary>The controller this hand's haptic action is bound to (only real controllers have a haptic output),
        /// else the hand's rumble-capable controller.</summary>
        private static InputDevice DeviceOf(Hand h)
        {
            foreach (var c in h.Action.controls) return c.device;
            return InputSystem.GetDevice<XRControllerWithRumble>(h.Usage);
        }

        /// <summary>False if there is no controller to play it on.</summary>
        private bool Send(Hand h, float amplitude, float duration)
        {
            var device = DeviceOf(h);
            if (device == null)
            {
                if (!warnedNoDevice) { warnedNoDevice = true; Debug.Log($"Haptics: no {h.Usage} controller found (yet)."); }
                return false;
            }
            warnedNoDevice = false; // say so again if it disappears later
            if (OpenXRInput.GetActionHandle(h.Action, device) != 0)
            {
                OpenXRInput.SendHapticImpulse(h.Action, amplitude, 0f, duration, device);
                return true;
            }
            // Not an OpenXR haptic action (other XR provider): the older rumble command.
            if (!warnedFallback) { warnedFallback = true; Debug.Log($"Haptics: no OpenXR haptic action for {device.layout}, using the rumble command."); }
            (device as XRControllerWithRumble)?.SendImpulse(amplitude, duration);
            return true;
        }

        /// <summary>Stops all vibration on both controllers right now and forgets anything pending.</summary>
        public void StopAll(string why = null)
        {
            Stop(left);
            Stop(right);
            if (why != null) Debug.Log($"Haptics: stopped ({why}).");
        }

        private static void Stop(Hand h)
        {
            ClearPending(h);
            h.PlayingAmp = 0f;
            h.PlayingEnd = 0f;
            var device = DeviceOf(h);
            if (device != null) OpenXRInput.StopHaptics(h.Action, device);
            // Belt and braces: the same stop through Unity's XR device API.
            var xr = XRInputDevices.GetDeviceAtXRNode(h.Node);
            if (xr.isValid) xr.StopHaptics();
        }

        /// <summary>The app lost or regained focus (SteamVR dashboard, Steam Link / Quest overlay, alt-tab).</summary>
        public void OnFocus(bool focused) => Restart(focused ? "focus regained" : "focus lost");

        /// <summary>Forget what was playing and start fresh (see <see cref="FocusChanged"/>).</summary>
        public void Restart(string why)
        {
            StopAll(why);
            FocusChanged?.Invoke();
        }

        public void Dispose()
        {
            left.Action.Dispose();
            right.Action.Dispose();
        }
    }
}
