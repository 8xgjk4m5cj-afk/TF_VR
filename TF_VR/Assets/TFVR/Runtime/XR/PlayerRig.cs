using System.Collections.Generic;
using TFVR.Shared;
using TFVR.Shared.Net;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using TrackedPoseDriver = UnityEngine.InputSystem.XR.TrackedPoseDriver;

namespace TFVR.Client
{
    /// <summary>
    /// The local player's body. Built entirely in code:
    ///   VR:      XROrigin -> Camera Offset -> Height Offset -> { Main Camera, hands (grip pose), aims (pointer pose + UI ray) }
    ///   Desktop: CharacterController + camera at eye height with a weapon "viewmodel" hand.
    /// Both expose the same Head/hand/aim transforms so the rest of the game doesn't care which mode is active.
    /// </summary>
    public sealed class PlayerRig : MonoBehaviour
    {
        public bool IsXR { get; private set; }
        public bool LeftHanded { get; private set; }
        public Camera Camera { get; private set; }
        public Transform Head { get; private set; }
        public Transform LeftHand { get; private set; }
        public Transform RightHand { get; private set; }
        public Transform LeftAim { get; private set; }
        public Transform RightAim { get; private set; }
        public Transform HeightOffset { get; private set; }
        public XROrigin Origin { get; private set; }
        public CharacterController Body { get; private set; }
        public PlayerMotor Motor { get; private set; }
        public RigInput Input { get; private set; }
        public XRRayInteractor LeftRay { get; private set; }
        public XRRayInteractor RightRay { get; private set; }

        public Transform WeaponHand => LeftHanded ? LeftHand : RightHand;
        public Transform OffHand => LeftHanded ? RightHand : LeftHand;
        public Transform WeaponAim => LeftHanded ? LeftAim : RightAim;
        public Transform OffAim => LeftHanded ? RightAim : LeftAim;
        /// <summary>Weapons hang here: in VR it sits at the grip but points exactly along the aim ray shots use.</summary>
        public Transform WeaponMount { get; private set; }
        /// <summary>The original grip-tilted mount, kept for the minigun (player preference).</summary>
        public Transform GripMount { get; private set; }
        private GameObject leftGlove, rightGlove;
        private Transform leftMount, rightMount;         // at the grip, along the aim ray, like WeaponMount
        private Transform leftController, rightController; // what you touch menus with (VR only)
        private InputAction leftTrigger, rightTrigger;     // the laser's click button (VR only)
        private bool showLeftGlove = true, showRightGlove = true, showControllers;
        public Renderer[] GloveParts { get; private set; }
        private bool pointersEnabled = true;

        public static PlayerRig Create(bool xr, AppSettings settings, Material laserMaterial, Material gloveMaterial, MaterialLibrary mats)
        {
            var go = new GameObject("Player Rig");
            DontDestroyOnLoad(go);
            var rig = go.AddComponent<PlayerRig>();
            rig.IsXR = xr;
            rig.LeftHanded = settings.LeftHanded;
            rig.Input = new RigInput(settings);
            rig.Body = go.AddComponent<CharacterController>();
            rig.Body.height = 1.75f;
            rig.Body.radius = GameConstantsUnity.PlayerRadius;
            rig.Body.center = new Vector3(0, 0.875f + 0.02f, 0);
            rig.Body.stepOffset = 0.45f;
            rig.Body.slopeLimit = 50f;
            rig.Body.skinWidth = 0.02f;
            rig.Body.minMoveDistance = 0f;
            go.layer = 2; // Ignore Raycast: our own capsule never blocks UI rays or local traces
            if (xr) rig.BuildXR(settings, laserMaterial);
            else rig.BuildDesktop();
            rig.leftGlove = BuildGlove(rig.LeftHand, gloveMaterial, true);
            rig.rightGlove = BuildGlove(rig.RightHand, gloveMaterial, false);
            var gloves = new List<Renderer>(rig.leftGlove.GetComponentsInChildren<Renderer>(true));
            gloves.AddRange(rig.rightGlove.GetComponentsInChildren<Renderer>(true));
            if (xr)
            {
                rig.leftMount = Child(rig.LeftAim, "Controller Mount", Vector3.zero);
                rig.rightMount = Child(rig.RightAim, "Controller Mount", Vector3.zero);
                rig.leftController = ControllerModel.Build(rig.leftMount, true, mats);
                rig.rightController = ControllerModel.Build(rig.rightMount, false, mats);
                rig.leftTrigger = Trigger("{LeftHand}");
                rig.rightTrigger = Trigger("{RightHand}");
            }
            rig.GloveParts = gloves.ToArray();
            rig.WeaponMount = new GameObject("Weapon Mount").transform;
            rig.WeaponMount.SetParent(xr ? rig.WeaponAim : rig.WeaponHand, false);
            rig.GripMount = new GameObject("Grip Mount").transform;
            rig.GripMount.SetParent(rig.WeaponHand, false);
            rig.GripMount.localRotation = xr ? Quaternion.Euler(35f, 0, 0) : Quaternion.identity;
            rig.Motor = go.AddComponent<PlayerMotor>();
            rig.Motor.Init(rig, settings);
            return rig;
        }

        private void BuildXR(AppSettings settings, Material laserMaterial)
        {
            var offset = new GameObject("Camera Offset").transform;
            offset.SetParent(transform, false);
            HeightOffset = new GameObject("Height Offset").transform;
            HeightOffset.SetParent(offset, false);
            HeightOffset.localPosition = new Vector3(0, settings.HeightOffset, 0);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.SetParent(HeightOffset, false);
            Camera = camGo.AddComponent<Camera>();
            Camera.nearClipPlane = 0.015f; // close enough to put your eye right up to a rifle scope
            Camera.farClipPlane = 600f;
            camGo.AddComponent<AudioListener>();
            var hmd = camGo.AddComponent<TrackedPoseDriver>();
            Bind(hmd, "<XRHMD>/centerEyePosition", "<XRHMD>/centerEyeRotation", "<XRHMD>/trackingState");
            Head = camGo.transform;

            LeftHand = TrackedChild("Left Hand", "{LeftHand}", "device");
            RightHand = TrackedChild("Right Hand", "{RightHand}", "device");
            LeftAim = TrackedChild("Left Aim", "{LeftHand}", "pointer");
            RightAim = TrackedChild("Right Aim", "{RightHand}", "pointer");

            Origin = gameObject.AddComponent<XROrigin>();
            Origin.Origin = gameObject;
            Origin.CameraFloorOffsetObject = offset.gameObject;
            Origin.Camera = Camera;
            Origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

            LeftRay = AddRay(LeftAim, "{LeftHand}", laserMaterial);
            RightRay = AddRay(RightAim, "{RightHand}", laserMaterial);
        }

        private Transform TrackedChild(string name, string hand, string pose)
        {
            var t = new GameObject(name).transform;
            t.SetParent(HeightOffset, false);
            var tpd = t.gameObject.AddComponent<TrackedPoseDriver>();
            Bind(tpd, $"<XRController>{hand}/{pose}Position", $"<XRController>{hand}/{pose}Rotation", $"<XRController>{hand}/trackingState");
            return t;
        }

        private static void Bind(TrackedPoseDriver tpd, string pos, string rot, string state)
        {
            tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
            tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            tpd.positionInput = new InputActionProperty(new InputAction(binding: pos, expectedControlType: "Vector3"));
            tpd.rotationInput = new InputActionProperty(new InputAction(binding: rot, expectedControlType: "Quaternion"));
            tpd.trackingStateInput = new InputActionProperty(new InputAction(binding: state, expectedControlType: "Integer"));
        }

        /// <summary>XRI ray for pointing at world-space menus. Trigger = click. Hidden during gameplay.</summary>
        private static XRRayInteractor AddRay(Transform aim, string hand, Material laserMaterial)
        {
            var go = aim.gameObject;
            go.SetActive(false);
            var ray = go.AddComponent<XRRayInteractor>();
            ray.maxRaycastDistance = 20f;
            ray.enableUIInteraction = true;
            ray.raycastTriggerInteraction = QueryTriggerInteraction.Ignore;
            ray.raycastMask = ~(1 << 2);
            ray.selectInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            ray.activateInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            ray.uiPressInput.inputSourceMode = XRInputButtonReader.InputSourceMode.InputAction;
            ray.uiPressInput.inputActionPerformed = new InputAction("UI Press", InputActionType.Button, $"<XRController>{hand}/{{TriggerButton}}");
            ray.uiPressInput.inputActionValue = new InputAction("UI Press Value", InputActionType.Value, $"<XRController>{hand}/{{Trigger}}", expectedControlType: "Axis");
            ray.uiScrollInput.inputSourceMode = XRInputValueReader.InputSourceMode.Unused;

            var line = go.AddComponent<LineRenderer>();
            line.material = laserMaterial;
            line.widthMultiplier = 0.006f;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            var visual = go.AddComponent<XRInteractorLineVisual>();
            visual.lineWidth = 0.006f;
            visual.setLineColorGradient = true;
            visual.validColorGradient = Gradient(new Color(1f, 0.85f, 0.45f, 1f), new Color(1f, 0.85f, 0.45f, 0.2f));
            visual.invalidColorGradient = Gradient(new Color(1f, 1f, 1f, 0.6f), new Color(1f, 1f, 1f, 0f));
            visual.blockedColorGradient = Gradient(new Color(1f, 0.5f, 0.3f, 0.6f), new Color(1f, 0.5f, 0.3f, 0f));
            visual.overrideInteractorLineLength = true;
            visual.lineLength = 4f;
            go.SetActive(true);
            return ray;
        }

        private static InputAction Trigger(string hand)
        {
            var a = new InputAction("Menu Trigger", InputActionType.Button, $"<XRController>{hand}/{{TriggerButton}}");
            a.Enable();
            return a;
        }

        /// <summary>That hand's trigger is down: its laser is clicking or dragging something.</summary>
        public bool TriggerHeld(bool left) => (left ? leftTrigger : rightTrigger)?.IsPressed() ?? false;

        private static Gradient Gradient(Color a, Color b)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(a, 0), new GradientColorKey(b, 1) }, new[] { new GradientAlphaKey(a.a, 0), new GradientAlphaKey(b.a, 1) });
            return g;
        }

        private void BuildDesktop()
        {
            HeightOffset = transform;
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.SetParent(transform, false);
            camGo.transform.localPosition = new Vector3(0, 1.62f, 0);
            Camera = camGo.AddComponent<Camera>();
            Camera.nearClipPlane = 0.03f;
            Camera.farClipPlane = 600f;
            Camera.fieldOfView = 80f;
            camGo.AddComponent<AudioListener>();
            Head = camGo.transform;
            // A "viewmodel" weapon hand in the lower right, and an off hand that reports a plausible pose.
            RightHand = Child(Head, "Right Hand", new Vector3(0.2f, -0.2f, 0.42f));
            LeftHand = Child(Head, "Left Hand", new Vector3(-0.25f, -0.32f, 0.3f));
            RightAim = Child(Head, "Right Aim", Vector3.zero);
            LeftAim = Child(Head, "Left Aim", Vector3.zero);
        }

        private static Transform Child(Transform parent, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            return t;
        }

        private static GameObject BuildGlove(Transform hand, Material mat, bool left)
        {
            var root = new GameObject("Glove");
            root.transform.SetParent(hand, false);
            var palm = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(palm.GetComponent<Collider>());
            palm.transform.SetParent(root.transform, false);
            palm.transform.localScale = new Vector3(0.075f, 0.035f, 0.1f);
            palm.transform.localPosition = new Vector3(0, -0.01f, -0.02f);
            palm.GetComponent<Renderer>().sharedMaterial = mat;
            var cuff = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(cuff.GetComponent<Collider>());
            cuff.transform.SetParent(root.transform, false);
            cuff.transform.localScale = new Vector3(0.07f, 0.03f, 0.07f);
            cuff.transform.localPosition = new Vector3(0, -0.01f, -0.09f);
            cuff.transform.localRotation = Quaternion.Euler(90, 0, 0);
            cuff.GetComponent<Renderer>().sharedMaterial = mat;
            return root;
        }

        public Transform ControllerMount(bool left) => left ? leftMount : rightMount;
        public Transform Controller(bool left) => left ? leftController : rightController;

        /// <summary>Your real controllers instead of gloves, while a menu can be touched.</summary>
        public void ShowControllers(bool on)
        {
            if (showControllers == on) return;
            showControllers = on;
            ShowHands();
        }

        public void SetGloveColor(Color c)
        {
            foreach (var r in GloveParts) r.material.color = c;
        }

        public void SetGlovesVisible(bool left, bool right)
        {
            showLeftGlove = left;
            showRightGlove = right;
            ShowHands();
        }

        private void ShowHands()
        {
            if (leftGlove != null) leftGlove.SetActive(showLeftGlove && IsXR && !showControllers);
            if (rightGlove != null) rightGlove.SetActive(showRightGlove && IsXR && !showControllers);
            if (leftController != null) leftController.gameObject.SetActive(showControllers);
            if (rightController != null) rightController.gameObject.SetActive(showControllers);
        }

        /// <summary>One hand's laser (off only while that hand touches the screen).</summary>
        public void SetRay(bool left, bool on)
        {
            var ray = left ? LeftRay : RightRay;
            if (ray == null || ray.enabled == on) return;
            ray.enabled = on;
            ray.GetComponent<LineRenderer>().enabled = on;
        }

        /// <summary>UI rays on (menus open) or off (gameplay). Desktop uses the mouse and ignores this.</summary>
        public void SetPointersEnabled(bool on)
        {
            pointersEnabled = on;
            if (LeftRay != null) LeftRay.gameObject.GetComponent<LineRenderer>().enabled = on;
            if (RightRay != null) RightRay.gameObject.GetComponent<LineRenderer>().enabled = on;
            if (LeftRay != null) LeftRay.enabled = on;
            if (RightRay != null) RightRay.enabled = on;
        }

        public bool PointersEnabled => pointersEnabled;

        /// <summary>World position of the player's feet (under the head in VR).</summary>
        public Vector3 FeetPosition
        {
            get
            {
                var c = Body.center;
                return transform.TransformPoint(new Vector3(c.x, 0, c.z));
            }
        }

        public float HeadYaw
        {
            get
            {
                var f = Head.forward;
                f.y = 0;
                return f.sqrMagnitude < 1e-4f ? transform.eulerAngles.y : Quaternion.LookRotation(f).eulerAngles.y;
            }
        }

        /// <summary>Something in the weapon hand so heavy that it trails the controller (<see cref="HeldShield"/>). The server
        /// and other players then get its place for that hand. Null = the hand is where the controller is.</summary>
        public Transform HeavyHold;

        /// <summary>Snapshot of head/hands/aim for the network (positions relative to the feet).</summary>
        public PlayerPose CapturePose()
        {
            var feet = FeetPosition;
            var aim = IsXR ? WeaponAim : Head;
            var pose = new PlayerPose
            {
                Position = feet.ToVec3(),
                Velocity = Motor.Velocity.ToVec3(),
                HeadPos = (Head.position - feet).ToVec3(), HeadRot = Head.rotation.ToQuat(),
                // Hand rotations are the POINTING direction (same as the lasers), so held items such as the
                // Heavy's shield face where the hand points, for you, other players and the server alike.
                LeftPos = (LeftHand.position - feet).ToVec3(), LeftRot = (IsXR ? LeftAim : LeftHand).rotation.ToQuat(),
                RightPos = (RightHand.position - feet).ToVec3(), RightRot = (IsXR ? RightAim : RightHand).rotation.ToQuat(),
                AimPos = (aim.position - feet).ToVec3(), AimRot = aim.rotation.ToQuat(),
            };
            if (HeavyHold == null) return pose;
            pose.AimPos = (HeavyHold.position - feet).ToVec3();
            pose.AimRot = HeavyHold.rotation.ToQuat();
            if (LeftHanded) { pose.LeftPos = pose.AimPos; pose.LeftRot = pose.AimRot; }
            else { pose.RightPos = pose.AimPos; pose.RightRot = pose.AimRot; }
            return pose;
        }

        /// <summary>Moves the rig so the player's feet are at <paramref name="feet"/> facing <paramref name="yaw"/>.</summary>
        public void Teleport(Vector3 feet, float yaw)
        {
            Body.enabled = false;
            if (IsXR)
            {
                var delta = Mathf.DeltaAngle(HeadYaw, yaw);
                transform.RotateAround(Head.position, Vector3.up, delta);
                var currentFeet = FeetPosition;
                transform.position += new Vector3(feet.x - currentFeet.x, feet.y - currentFeet.y, feet.z - currentFeet.z);
            }
            else
            {
                transform.SetPositionAndRotation(feet, Quaternion.Euler(0, yaw, 0));
                Motor.ResetLook();
            }
            Body.enabled = true;
            Motor.Velocity = Vector3.zero;
        }

        private void LateUpdate()
        {
            if (!IsXR) return;
            // If the runtime doesn't provide an aim pose, derive it from the grip pose.
            FixAim(LeftAim, LeftHand);
            FixAim(RightAim, RightHand);
            // Grip and aim are rigid on the same controller, so this offset stays right through the
            // before-render pose update too. Result: the barrel points exactly where shots go, held in the hand.
            WeaponMount.localPosition = WeaponAim.InverseTransformPoint(WeaponHand.position);
            WeaponMount.localRotation = Quaternion.identity;
            leftMount.localPosition = LeftAim.InverseTransformPoint(LeftHand.position);
            rightMount.localPosition = RightAim.InverseTransformPoint(RightHand.position);
        }

        /// <summary>Re-creates the input bindings after the player changes controller mapping settings.</summary>
        public void RebuildInput(AppSettings settings)
        {
            Input?.Dispose();
            Input = new RigInput(settings);
        }

        private static void FixAim(Transform aim, Transform grip)
        {
            if (aim.localPosition.sqrMagnitude > 1e-6f || grip.localPosition.sqrMagnitude < 1e-6f) return;
            aim.SetPositionAndRotation(grip.position, grip.rotation * Quaternion.Euler(-35f, 0, 0));
        }

        private void OnDestroy()
        {
            Input?.Dispose();
            leftTrigger?.Dispose();
            rightTrigger?.Dispose();
        }
    }

    public static class GameConstantsUnity
    {
        public const float PlayerRadius = 0.3f;
    }

    public static class VecExt
    {
        public static Vec3 ToVec3(this Vector3 v) => new Vec3(v.x, v.y, v.z);
        public static Vector3 ToUnity(this Vec3 v) => new Vector3(v.x, v.y, v.z);
        public static Quat ToQuat(this Quaternion q) => new Quat(q.x, q.y, q.z, q.w);
        public static Quaternion ToUnity(this Quat q) => new Quaternion(q.x, q.y, q.z, q.w);
    }
}
