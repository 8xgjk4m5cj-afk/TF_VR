using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TFVR.Client
{
    /// <summary>
    /// All gameplay input in one place, bound for VR controllers (any OpenXR profile via usages), keyboard + mouse
    /// and gamepad at the same time. Handedness swaps which controller holds the weapon.
    ///
    /// VR (right-handed):  left stick move, right stick turn, right trigger fire, right grip alt-fire,
    ///                     A jump, B next weapon, right stick click reload, Y scoreboard, left menu button = menu.
    /// Desktop:            WASD move, mouse look, LMB fire, RMB alt-fire, Space jump, 1-3 / wheel weapons,
    ///                     R reload, Tab scoreboard, Esc menu, T chat.
    /// </summary>
    public sealed class RigInput : IDisposable
    {
        public InputAction Move, Turn, Look, Jump, Fire, AltFire, NextWeapon, PrevWeapon, Slot1, Slot2, Slot3, Reload, Menu, Scoreboard, Chat;
        private readonly InputActionMap map = new InputActionMap("TF_VR Gameplay");

        public RigInput(bool leftHanded)
        {
            var weapon = leftHanded ? "{LeftHand}" : "{RightHand}";
            var off = leftHanded ? "{RightHand}" : "{LeftHand}";

            Move = map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            Move.AddBinding($"<XRController>{off}/{{Primary2DAxis}}");
            Move.AddBinding("<Gamepad>/leftStick");
            Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow").With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");

            Turn = map.AddAction("Turn", InputActionType.Value, expectedControlLayout: "Vector2");
            Turn.AddBinding($"<XRController>{weapon}/{{Primary2DAxis}}");

            Look = map.AddAction("Look", InputActionType.Value, expectedControlLayout: "Vector2");
            Look.AddBinding("<Mouse>/delta");
            Look.AddBinding("<Gamepad>/rightStick").WithProcessor("scaleVector2(x=12,y=12)");

            Jump = Button("Jump", $"<XRController>{weapon}/{{PrimaryButton}}", "<Keyboard>/space", "<Gamepad>/buttonSouth");
            Fire = Button("Fire", $"<XRController>{weapon}/{{TriggerButton}}", "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
            AltFire = Button("AltFire", $"<XRController>{weapon}/{{GripButton}}", "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
            NextWeapon = Button("NextWeapon", $"<XRController>{weapon}/{{SecondaryButton}}", "<Keyboard>/e", "<Gamepad>/buttonNorth");
            PrevWeapon = Button("PrevWeapon", "<Keyboard>/q", "<Gamepad>/leftShoulder");
            Slot1 = Button("Slot1", "<Keyboard>/1");
            Slot2 = Button("Slot2", "<Keyboard>/2");
            Slot3 = Button("Slot3", "<Keyboard>/3");
            Reload = Button("Reload", $"<XRController>{weapon}/{{Primary2DAxisClick}}", "<Keyboard>/r", "<Gamepad>/buttonWest");
            Menu = Button("Menu", "<XRController>{LeftHand}/{MenuButton}", "<Keyboard>/escape", "<Gamepad>/start");
            Scoreboard = Button("Scoreboard", $"<XRController>{off}/{{SecondaryButton}}", "<Keyboard>/tab", "<Gamepad>/select");
            Chat = Button("Chat", "<Keyboard>/t", "<Keyboard>/enter");
            map.Enable();
        }

        private InputAction Button(string name, params string[] bindings)
        {
            var a = map.AddAction(name, InputActionType.Button);
            foreach (var b in bindings) a.AddBinding(b);
            return a;
        }

        public Vector2 MoveValue => Vector2.ClampMagnitude(Move.ReadValue<Vector2>(), 1f);
        public Vector2 TurnValue => Turn.ReadValue<Vector2>();
        public Vector2 LookDelta => Look.ReadValue<Vector2>();

        /// <summary>Mouse wheel for weapon cycling on desktop (+1 / -1 / 0).</summary>
        public int WheelStep
        {
            get
            {
                var m = Mouse.current;
                if (m == null) return 0;
                var y = m.scroll.ReadValue().y;
                return y > 0.1f ? -1 : y < -0.1f ? 1 : 0;
            }
        }

        public void Dispose()
        {
            map.Disable();
            map.Dispose();
        }
    }
}
