using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TFVR.Client
{
    /// <summary>
    /// All gameplay input in one place, bound for VR controllers (any OpenXR profile via usages), keyboard + mouse
    /// and gamepad at the same time.
    ///
    /// VR bindings are described by role, not by physical hand: "weapon" is the hand holding the gun, "off" is the
    /// other one. Left-handed mode swaps which physical hand is the weapon hand; Mirror Controls swaps the sticks and
    /// face buttons between hands (trigger and grip stay on the weapon hand). Every button action can be remapped in
    /// Settings > Controller Mapping and is saved in <see cref="AppSettings.Bindings"/>.
    ///
    /// Defaults (right-handed): left stick move, right stick turn, right trigger fire, right grip alt-fire,
    /// A jump, B next weapon, right stick click reload, X menu (recenters the menu in the boot world), Y scoreboard,
    /// left trigger Special (the Mender's barrier shield or beam charge).
    /// The left controller's menu button always opens the menu too, so you can't lock yourself out.
    /// Desktop: WASD move, mouse look, LMB fire, RMB alt-fire, F / middle mouse Special, Space jump, 1-3 / wheel weapons, R reload,
    /// Tab scoreboard, Esc menu, T chat.
    /// </summary>
    public sealed class RigInput : IDisposable
    {
        public InputAction Move, Turn, Look, Jump, Fire, AltFire, Special, NextWeapon, PrevWeapon, Slot1, Slot2, Slot3, Reload, Menu, Scoreboard, Chat, Grab, LeftStick, RightStick;
        private readonly InputActionMap map = new InputActionMap("TF_VR Gameplay");

        // ------------------------------------------------------------------ binding model

        /// <summary>Actions the player can remap, in the order the mapping screen lists them.</summary>
        public static readonly string[] Remappable = { "Fire", "AltFire", "Special", "Jump", "NextWeapon", "PrevWeapon", "Reload", "Grab", "Menu", "Scoreboard" };

        public static readonly string[] Options =
        {
            "weapon:trigger", "weapon:grip", "weapon:primary", "weapon:secondary", "weapon:stickclick",
            "off:trigger", "off:grip", "off:primary", "off:secondary", "off:stickclick", "none",
        };

        private static readonly Dictionary<string, string> Defaults = new Dictionary<string, string>
        {
            ["Fire"] = "weapon:trigger", ["AltFire"] = "weapon:grip", ["Special"] = "off:trigger", ["Jump"] = "weapon:primary",
            ["NextWeapon"] = "weapon:secondary", ["PrevWeapon"] = "none", ["Reload"] = "weapon:stickclick",
            ["Menu"] = "off:primary", ["Scoreboard"] = "off:secondary", ["Grab"] = "off:grip",
        };

        public static string DefaultFor(string action) => Defaults.TryGetValue(action, out var d) ? d : "none";

        public static string BindingFor(AppSettings s, string action) =>
            s.Bindings != null && s.Bindings.TryGetValue(action, out var b) && Array.IndexOf(Options, b) >= 0 ? b : DefaultFor(action);

        public static string ActionLabel(string action) => action switch
        {
            "AltFire" => "Alt-fire / detonate", "Special" => "Special (shield / beam charge)", "NextWeapon" => "Next weapon", "PrevWeapon" => "Previous weapon",
            "Grab" => "Grab ammo (hip pouch)", "Reload" => "Reload button",
            "Menu" => "Menu (recenter in boot world)", _ => action,
        };

        /// <summary>True if this control sits on the physical left controller for the current settings.</summary>
        private static bool IsLeft(AppSettings s, string role, string control)
        {
            var weaponLeft = s.LeftHanded;
            var mirrored = s.MirrorControls && control != "trigger" && control != "grip";
            var weaponRole = role == "weapon";
            if (mirrored) weaponRole = !weaponRole;
            return weaponRole ? weaponLeft : !weaponLeft;
        }

        /// <summary>Human label for an option, using the real button names ("Right A", "Left Trigger").</summary>
        public static string OptionLabel(AppSettings s, string option)
        {
            if (option == "none" || string.IsNullOrEmpty(option)) return "Not bound";
            var (role, control) = Split(option);
            var left = IsLeft(s, role, control);
            var hand = left ? "Left" : "Right";
            var name = control switch
            {
                "trigger" => "Trigger", "grip" => "Grip", "primary" => left ? "X" : "A", "secondary" => left ? "Y" : "B",
                "stickclick" => "Stick click", _ => control,
            };
            return $"{hand} {name}";
        }

        private static (string role, string control) Split(string option)
        {
            var i = option.IndexOf(':');
            return i < 0 ? ("weapon", option) : (option.Substring(0, i), option.Substring(i + 1));
        }

        private static string XrPath(AppSettings s, string option)
        {
            if (option == "none" || string.IsNullOrEmpty(option)) return null;
            var (role, control) = Split(option);
            var hand = IsLeft(s, role, control) ? "{LeftHand}" : "{RightHand}";
            var usage = control switch
            {
                "trigger" => "{TriggerButton}", "grip" => "{GripButton}", "primary" => "{PrimaryButton}",
                "secondary" => "{SecondaryButton}", "stickclick" => "{Primary2DAxisClick}", _ => null,
            };
            return usage == null ? null : $"<XRController>{hand}/{usage}";
        }

        // ------------------------------------------------------------------ construction

        public RigInput(AppSettings s)
        {
            var moveHand = IsLeft(s, "off", "stick") ? "{LeftHand}" : "{RightHand}";
            var turnHand = IsLeft(s, "weapon", "stick") ? "{LeftHand}" : "{RightHand}";
            // Deadzones stop stick drift from slowly walking/flying/turning you while you stand still.
            const string deadzone = "stickDeadzone(min=0.2,max=0.95)";

            Move = map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            Move.AddBinding($"<XRController>{moveHand}/{{Primary2DAxis}}").WithProcessor(deadzone);
            Move.AddBinding("<Gamepad>/leftStick").WithProcessor(deadzone);
            Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow").With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");

            Turn = map.AddAction("Turn", InputActionType.Value, expectedControlLayout: "Vector2");
            Turn.AddBinding($"<XRController>{turnHand}/{{Primary2DAxis}}").WithProcessor(deadzone);

            // Raw sticks by physical hand (menus: scroll the list your laser points at).
            LeftStick = map.AddAction("LeftStick", InputActionType.Value, expectedControlLayout: "Vector2");
            LeftStick.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}").WithProcessor(deadzone);
            RightStick = map.AddAction("RightStick", InputActionType.Value, expectedControlLayout: "Vector2");
            RightStick.AddBinding("<XRController>{RightHand}/{Primary2DAxis}").WithProcessor(deadzone);

            Look = map.AddAction("Look", InputActionType.Value, expectedControlLayout: "Vector2");
            Look.AddBinding("<Mouse>/delta");
            Look.AddBinding("<Gamepad>/rightStick").WithProcessor(deadzone).WithProcessor("scaleVector2(x=12,y=12)");

            Jump = Button("Jump", s, "<Keyboard>/space", "<Gamepad>/buttonSouth");
            Fire = Button("Fire", s, "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
            AltFire = Button("AltFire", s, "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
            Special = Button("Special", s, "<Keyboard>/f", "<Mouse>/middleButton", "<Gamepad>/rightShoulder");
            NextWeapon = Button("NextWeapon", s, "<Keyboard>/e", "<Gamepad>/buttonNorth");
            PrevWeapon = Button("PrevWeapon", s, "<Keyboard>/q", "<Gamepad>/leftShoulder");
            Slot1 = Button("Slot1", null, "<Keyboard>/1");
            Slot2 = Button("Slot2", null, "<Keyboard>/2");
            Slot3 = Button("Slot3", null, "<Keyboard>/3");
            Reload = Button("Reload", s, "<Keyboard>/r", "<Gamepad>/buttonWest");
            Menu = Button("Menu", s, "<XRController>{LeftHand}/{MenuButton}", "<Keyboard>/escape", "<Gamepad>/start");
            Scoreboard = Button("Scoreboard", s, "<Keyboard>/tab", "<Gamepad>/select");
            Chat = Button("Chat", null, "<Keyboard>/t", "<Keyboard>/enter");
            Grab = Button("Grab", s);
            map.Enable();
        }

        /// <summary>Adds a button action: the player's VR mapping (if remappable) plus fixed desktop/gamepad bindings.</summary>
        private InputAction Button(string name, AppSettings s, params string[] bindings)
        {
            var a = map.AddAction(name, InputActionType.Button);
            if (s != null)
            {
                var xr = XrPath(s, BindingFor(s, name));
                if (xr != null) a.AddBinding(xr);
            }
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
