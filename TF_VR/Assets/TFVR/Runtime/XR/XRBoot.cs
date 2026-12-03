using System;
using System.Collections;
using UnityEngine;
using UnityEngine.XR.Management;

namespace TFVR.Client
{
    /// <summary>
    /// Starts OpenXR manually (XR Plug-in Management "Initialize XR on Startup" is off) so the game can fall back to a
    /// flat-screen desktop mode when no headset/runtime is present: on a Mac, on a PC without SteamVR, or with -desktop.
    /// On Windows the active OpenXR runtime is used - SteamVR for Steam Link / Index / Vive, or Meta Horizon Link.
    /// </summary>
    public static class XRBoot
    {
        public static bool Active { get; private set; }
        public static string RuntimeDescription { get; private set; } = "desktop";

        public static IEnumerator TryStart(bool forceDesktop, Action<bool> done)
        {
            if (forceDesktop) { RuntimeDescription = "desktop (forced)"; done(false); yield break; }
            if (Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.OSXPlayer)
            {
                RuntimeDescription = "desktop (macOS has no PC-VR runtime)";
                done(false);
                yield break;
            }
            var settings = XRGeneralSettings.Instance;
            var manager = settings != null ? settings.Manager : null;
            if (manager == null) { RuntimeDescription = "desktop (XR not configured)"; done(false); yield break; }

            if (manager.activeLoader == null) yield return manager.InitializeLoader();
            if (manager.activeLoader == null)
            {
                Debug.Log("TF_VR: no OpenXR runtime or headset found - starting in desktop mode.");
                RuntimeDescription = "desktop (no headset found)";
                done(false);
                yield break;
            }
            manager.StartSubsystems();
            Active = true;
            RuntimeDescription = "VR (" + manager.activeLoader.name + ")";
            Debug.Log("TF_VR: XR started with " + manager.activeLoader.name);
            yield return null;
            done(true);
        }

        public static void Stop()
        {
            if (!Active) return;
            Active = false;
            var settings = XRGeneralSettings.Instance;
            var manager = settings != null ? settings.Manager : null;
            if (manager == null) return;
            manager.StopSubsystems();
            manager.DeinitializeLoader();
        }
    }
}
