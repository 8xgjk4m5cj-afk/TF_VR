using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TFVR.Client
{
    public abstract class MenuPage
    {
        public abstract string Title { get; }
        public virtual string Subtitle => "";
        protected static GameApp App => GameApp.I;
        public abstract void Build(RectTransform root);
        public virtual void Tick() { }
        public virtual void OnClosed() { }
    }

    /// <summary>
    /// The fixed, interactable menu screen: a physical monitor on a stand that appears in front of the player when the
    /// game boots (and whenever a menu is opened). It stays put in the world - walk around it. In VR it is a touch
    /// display within arm's reach (<see cref="TouchHands"/>), and you can always point at it and click.
    /// </summary>
    public sealed class MenuScreen : MonoBehaviour
    {
        public const float WidthPx = 1600, HeightPx = 1000, MetersPerPixel = 0.001f;

        /// <summary>The screen in VR: how big, how far away, how low.</summary>
        public static class Touch
        {
            public const float Scale = 0.5f;          // of the desktop size: 0.8 x 0.5 m
            public const float Distance = 0.55f;      // m in front of your head: touch it with a bent arm
            public const float BelowEyes = 0.14f;     // m, so you look slightly down at it
            public const float Tilt = 20f;            // degrees, leaning back like a lectern
            public const float TextSharpness = 2f;    // fits its size in the headset; more only shimmers
            // The HUD layout page lies down like a desk, so you see the example HUD above it and not through it.
            public const float DeskDrop = 0.34f, DeskNearer = -0.04f, DeskTilt = 55f; // m, m, degrees
            // (Its near edge has to stay more than a body's 0.3 m away, or the solid desk pushes you back.)
            public const float LowestDesk = 0.5f;     // m above the ground
        }

        public Canvas Canvas { get; private set; }
        /// <summary>VR only: what fingers can touch, the keyboard first because it stands in front of the screen.</summary>
        public TouchKeyboard Keyboard { get; private set; }
        public TouchPanel Panel { get; private set; }
        public RectTransform PageRoot { get; private set; }
        public RectTransform ModalRoot { get; private set; }
        public MenuPage Current { get; private set; }
        private readonly Stack<MenuPage> stack = new Stack<MenuPage>();
        private Text title, subtitle, footer, toast;
        private float toastUntil;
        private Transform screen, stand, standBase;
        private bool xr, showStand;
        private float groundY;
        private float scale = 1f, tilt;

        public bool Visible => gameObject.activeSelf;

        public static MenuScreen Create(Camera eventCamera, bool xr, MaterialLibrary mats)
        {
            var go = new GameObject("Menu Screen");
            DontDestroyOnLoad(go);
            var s = go.AddComponent<MenuScreen>();
            var width = WidthPx * MetersPerPixel;
            var height = HeightPx * MetersPerPixel;
            s.xr = xr;
            if (xr) { s.scale = Touch.Scale; s.tilt = Touch.Tilt; }
            var screen = s.screen = new GameObject("Screen").transform;
            screen.SetParent(go.transform, false);
            screen.localScale = Vector3.one * s.scale;
            screen.localRotation = Quaternion.Euler(s.tilt, 0, 0);

            // Physical monitor: bezel, back plate, stand and base.
            // Solid, like a real one (owner 2026-12-08): you bump into it.
            var bezel = MapWorld.Primitive(PrimitiveType.Cube, screen, Vector3.zero, new Vector3(width + 0.08f, height + 0.08f, 0.05f), mats.Lit(new Color(0.12f, 0.11f, 0.1f), 0.6f, 0.3f), keepCollider: true);
            bezel.transform.localPosition = new Vector3(0, 0, 0.03f);
            bezel.name = "Bezel";
            var accent = MapWorld.Primitive(PrimitiveType.Cube, screen, Vector3.zero, new Vector3(width + 0.08f, 0.012f, 0.052f), mats.Unlit(UIFactory.Accent));
            accent.transform.localPosition = new Vector3(0, -height * 0.5f - 0.04f, 0.03f);
            accent.name = "Accent";
            s.stand = MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, Vector3.zero, new Vector3(0.08f, 0.5f, 0.08f), mats.Lit(new Color(0.2f, 0.19f, 0.18f), 0.5f, 0.6f), keepCollider: true).transform;
            s.stand.name = "Stand";
            s.standBase = MapWorld.Primitive(PrimitiveType.Cylinder, go.transform, Vector3.zero, new Vector3(0.6f, 0.02f, 0.6f), mats.Lit(new Color(0.2f, 0.19f, 0.18f), 0.5f, 0.6f)).transform;
            s.standBase.name = "Stand Base";

            s.Canvas = UIFactory.CreateWorldCanvas("Menu Canvas", screen, new Vector2(WidthPx, HeightPx), MetersPerPixel, eventCamera, xr);
            s.Canvas.transform.localPosition = new Vector3(0, 0, 0);
            if (xr) s.Canvas.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = Touch.TextSharpness;
            var root = (RectTransform)s.Canvas.transform;
            var bg = UIFactory.Panel(root, UIFactory.PanelColor, "Background");
            UIFactory.Stretch(bg.rectTransform);

            var header = UIFactory.Panel(root, new Color(0.1f, 0.09f, 0.085f, 1f), "Header");
            UIFactory.Anchor(header.rectTransform, new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(WidthPx, 120));
            var stripe = UIFactory.Panel(header.transform, UIFactory.Accent, "Stripe");
            UIFactory.Anchor(stripe.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 0), Vector2.zero, new Vector2(WidthPx, 6));
            s.title = UIFactory.Label(header.transform, "TF_VR", 58, TextAnchor.MiddleLeft, UIFactory.TextColor, FontStyle.Bold);
            UIFactory.Stretch(s.title.rectTransform, 48, 0, 600, 10);
            s.subtitle = UIFactory.Label(header.transform, "", 28, TextAnchor.MiddleRight, UIFactory.TextDim);
            UIFactory.Stretch(s.subtitle.rectTransform, 600, 0, 48, 10);

            s.PageRoot = UIFactory.Rect("Page", root);
            UIFactory.Stretch(s.PageRoot, 48, 140, 48, 70);

            s.footer = UIFactory.Label(root, "", 24, TextAnchor.MiddleLeft, UIFactory.TextDim);
            UIFactory.Anchor(s.footer.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(48, 14), new Vector2(WidthPx - 96, 40));
            s.toast = UIFactory.Label(root, "", 28, TextAnchor.MiddleRight, UIFactory.AccentLight, FontStyle.Bold);
            UIFactory.Anchor(s.toast.rectTransform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-48, 14), new Vector2(900, 40));

            s.ModalRoot = UIFactory.Rect("Modal", root);
            UIFactory.Stretch(s.ModalRoot);
            s.ModalRoot.gameObject.SetActive(false);
            if (xr)
            {
                s.Panel = new TouchPanel { Canvas = s.Canvas };
                s.Keyboard = ScreenKeyboard.CreateTouch(go.transform, eventCamera, mats);
            }
            return s;
        }

        /// <summary>Stands the screen in front of the head (level, facing the player). Called on boot and when menus open.</summary>
        public void PlaceInFront(Transform head, float distance, float groundY, bool showStand)
        {
            var fwd = head.forward;
            fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            var pos = head.position + fwd * distance;
            pos.y = xr ? Mathf.Max(groundY + 0.7f, head.position.y - Touch.BelowEyes) : Mathf.Max(groundY + 0.9f, head.position.y - 0.12f);
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd));
            this.groundY = groundY;
            this.showStand = showStand;
            Arrange();
        }

        /// <summary>Upright, or lying down like a desk for the HUD layout page (VR). The stand follows.</summary>
        private void Arrange()
        {
            var desk = xr && Current is HudPage;
            if (xr)
            {
                tilt = desk ? Touch.DeskTilt : Touch.Tilt;
                var drop = desk ? Mathf.Clamp(transform.position.y - groundY - Touch.LowestDesk, 0f, Touch.DeskDrop) : 0f;
                screen.localPosition = new Vector3(0, -drop, desk ? -Touch.DeskNearer : 0f);
                screen.localRotation = Quaternion.Euler(tilt, 0, 0);
            }
            var pos = screen.position;
            var bottom = pos.y - (HeightPx * MetersPerPixel * 0.5f + 0.04f) * scale * Mathf.Cos(tilt * Mathf.Deg2Rad);
            var standLength = bottom - groundY;
            stand.gameObject.SetActive(showStand && standLength > 0.1f);
            standBase.gameObject.SetActive(showStand && standLength > 0.1f);
            if (standLength > 0.1f)
            {
                // Up to the middle of a screen that leans back, so there's no gap behind its lower edge.
                var top = bottom + (pos.y - bottom) * (tilt > 0 ? 0.9f : 0f);
                stand.localScale = new Vector3(0.08f * scale, (top - groundY) * 0.5f, 0.08f * scale);
                stand.position = new Vector3(pos.x, (groundY + top) * 0.5f, pos.z) + transform.forward * 0.05f;
                standBase.position = new Vector3(pos.x, groundY + 0.01f, pos.z) + transform.forward * 0.05f;
            }
        }

        public void SetVisible(bool visible)
        {
            if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
        }

        public void SetFooter(string text) => footer.text = text;

        public void Toast(string text, float seconds = 3f)
        {
            toast.text = text;
            toastUntil = Time.unscaledTime + seconds;
        }

        // ------------------------------------------------------------------ navigation

        public void Show(MenuPage page)
        {
            if (Current != null) stack.Push(Current);
            Present(page);
        }

        public void Replace(MenuPage page)
        {
            Current?.OnClosed();
            Present(page);
        }

        public void ResetTo(MenuPage page)
        {
            Current?.OnClosed();
            while (stack.Count > 0) stack.Pop().OnClosed();
            Current = null;
            Present(page);
        }

        public void Back()
        {
            if (stack.Count == 0) return;
            Current?.OnClosed();
            Current = null;
            Present(stack.Pop());
        }

        public bool CanGoBack => stack.Count > 0;

        public void Rebuild()
        {
            if (Current != null) Present(Current);
        }

        private void Present(MenuPage page)
        {
            CloseModal();
            UIFactory.Clear(PageRoot);
            Current = page;
            Arrange();
            title.text = page.Title;
            subtitle.text = page.Subtitle;
            var content = UIFactory.Rect("Content", PageRoot);
            UIFactory.Stretch(content);
            page.Build(content);
        }

        // ------------------------------------------------------------------ modal dialogs

        public void ShowModal(string heading, string body, string okText = "OK", Action onOk = null, string cancelText = null, Action onCancel = null)
        {
            UIFactory.Clear(ModalRoot);
            ModalRoot.gameObject.SetActive(true);
            var dim = UIFactory.Panel(ModalRoot, new Color(0, 0, 0, 0.7f), "Dim");
            UIFactory.Stretch(dim.rectTransform);
            var box = UIFactory.Panel(ModalRoot, UIFactory.PanelLight, "Dialog");
            UIFactory.Anchor(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1000, 560));
            var col = UIFactory.VStack(box.transform, 20, new RectOffset(48, 48, 40, 40));
            UIFactory.Stretch(col);
            UIFactory.Size(UIFactory.Label(col, heading, 44, TextAnchor.MiddleLeft, UIFactory.AccentLight, FontStyle.Bold), null, 60);
            var text = UIFactory.Label(col, body, 32, TextAnchor.UpperLeft);
            UIFactory.Size(text, null, null, -1, 1);
            var row = UIFactory.HStack(col, 20, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleRight);
            UIFactory.Size(row, null, 84);
            UIFactory.Size(UIFactory.Rect("Spacer", row), null, null, 1, -1);
            if (cancelText != null)
                UIFactory.Size(UIFactory.Button(row, cancelText, () => { CloseModal(); onCancel?.Invoke(); }, ButtonStyle.Secondary), 260, 84);
            UIFactory.Size(UIFactory.Button(row, okText, () => { CloseModal(); onOk?.Invoke(); }), 260, 84);
        }

        public void CloseModal()
        {
            if (ModalRoot == null) return;
            UIFactory.Clear(ModalRoot);
            ModalRoot.gameObject.SetActive(false);
            ScreenKeyboard.ClosedExternally();
        }

        public bool ModalOpen => ModalRoot != null && ModalRoot.gameObject.activeSelf;

        private void Update()
        {
            if (toast != null && toast.text.Length > 0 && Time.unscaledTime > toastUntil) toast.text = "";
            try { Current?.Tick(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    /// <summary>Typing text. In VR on the <see cref="TouchKeyboard"/> in front of the menu screen, on desktop on one drawn
    /// inside the screen. A real keyboard works too.</summary>
    public static class ScreenKeyboard
    {
        private static Action<string> onDone;
        private static string text = "";
        private static bool shift, secret, open;
        private static Text field;
        private static TouchKeyboard touch; // null on desktop

        private static readonly string[] Rows =
        {
            "1234567890-",
            "qwertyuiop_",
            "asdfghjkl:.",
            "zxcvbnm@/!?",
        };

        public static bool IsOpen => open;
        /// <summary>Closed in this very frame: the Enter that sent the text must not also open chat again.</summary>
        public static bool JustClosed => closedFrame == Time.frameCount;
        private static int closedFrame = -1;

        public static void Open(string prompt, string initial, bool isSecret, Action<string> done)
        {
            var screen = GameApp.I.Menu;
            screen.CloseModal(); // whatever was open, another text included
            onDone = done;
            text = initial ?? "";
            secret = isSecret;
            shift = false;
            open = true;
            touch = screen.Keyboard;
            if (touch != null)
            {
                field = touch.Field;
                touch.SetShift(false);
                touch.Show(prompt);
            }
            else BuildOnScreen(screen, prompt);
            Refresh();
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null) { kb.onTextInput -= OnTextInput; kb.onTextInput += OnTextInput; }
        }

        public static TouchKeyboard CreateTouch(Transform screen, Camera eventCamera, MaterialLibrary mats) =>
            TouchKeyboard.Create(screen, eventCamera, mats, Rows, c => Type(shift ? char.ToUpperInvariant(c) : c), () => SetShift(!shift), Backspace, Cancel, Done);

        private static void SetShift(bool on)
        {
            shift = on;
            if (touch != null) touch.SetShift(on);
        }

        private static void BuildOnScreen(MenuScreen screen, string prompt)
        {
            var modal = screen.ModalRoot;
            UIFactory.Clear(modal);
            modal.gameObject.SetActive(true);
            var dim = UIFactory.Panel(modal, new Color(0, 0, 0, 0.75f), "Dim");
            UIFactory.Stretch(dim.rectTransform);
            var col = UIFactory.VStack(modal, 12, new RectOffset(60, 60, 40, 30));
            UIFactory.Stretch(col);
            UIFactory.Size(UIFactory.Label(col, prompt, 36, TextAnchor.MiddleLeft, UIFactory.AccentLight, FontStyle.Bold), null, 50);
            var fieldBg = UIFactory.Panel(col, UIFactory.PanelLight, "Field");
            UIFactory.Size(fieldBg, null, 84);
            field = UIFactory.Label(fieldBg.transform, "", 40, TextAnchor.MiddleLeft);
            UIFactory.Stretch(field.rectTransform, 24, 0, 24, 0);
            BuildKeys(col);
        }

        private static void BuildKeys(RectTransform col)
        {
            foreach (var row in Rows)
            {
                var r = UIFactory.HStack(col, 10, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleCenter);
                UIFactory.Size(r, null, 92);
                foreach (var ch in row)
                {
                    var c = ch;
                    var b = UIFactory.Button(r, c.ToString(), () => Type(shift ? char.ToUpperInvariant(c) : c), ButtonStyle.Secondary, 38, 92);
                    UIFactory.Size(b, 118, 92);
                }
            }
            var bottom = UIFactory.HStack(col, 10, new RectOffset(0, 0, 0, 0), TextAnchor.MiddleCenter);
            UIFactory.Size(bottom, null, 92);
            UIFactory.Size(UIFactory.Button(bottom, "Shift", () => SetShift(!shift), ButtonStyle.Secondary, 32, 92), 170, 92);
            UIFactory.Size(UIFactory.Button(bottom, "Space", () => Type(' '), ButtonStyle.Secondary, 32, 92), 380, 92);
            UIFactory.Size(UIFactory.Button(bottom, "Delete", Backspace, ButtonStyle.Secondary, 32, 92), 190, 92);
            UIFactory.Size(UIFactory.Button(bottom, "Cancel", Cancel, ButtonStyle.Danger, 32, 92), 190, 92);
            UIFactory.Size(UIFactory.Button(bottom, "Done", Done, ButtonStyle.Primary, 32, 92), 240, 92);
        }

        private static void OnTextInput(char c)
        {
            if (!open) return;
            if (c == '\b') { Backspace(); return; }
            if (c == '\r' || c == '\n') { Done(); return; }
            if (c == 27) { Cancel(); return; }
            if (!char.IsControl(c)) Type(c);
        }

        private static void Type(char c)
        {
            if (text.Length >= 64) return;
            text += c;
            if (shift && char.IsLetter(c)) SetShift(false);
            Refresh();
        }

        private static void Backspace()
        {
            if (text.Length > 0) text = text.Substring(0, text.Length - 1);
            Refresh();
        }

        private static void Refresh()
        {
            if (field != null) field.text = (secret ? new string('*', text.Length) : text) + "<color=#e8913a>|</color>";
        }

        private static void Done()
        {
            var cb = onDone;
            var value = text;
            Close();
            cb?.Invoke(value);
        }

        private static void Cancel() => Close();

        private static void Close() => GameApp.I?.Menu?.CloseModal(); // which calls ClosedExternally

        internal static void ClosedExternally()
        {
            if (!open) return;
            open = false;
            closedFrame = Time.frameCount;
            onDone = null;
            if (touch != null) touch.Hide();
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null) kb.onTextInput -= OnTextInput;
        }
    }
}
