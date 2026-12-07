using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace TFVR.Client
{
    public enum ButtonStyle { Primary, Secondary, Danger, Red, Blue, Ghost }

    /// <summary>Builds uGUI widgets in code (no prefabs) with the TF_VR look: warm charcoal panels, cream text, orange accents.</summary>
    public static class UIFactory
    {
        public static readonly Color PanelColor = new Color(0.15f, 0.135f, 0.125f, 0.97f);
        public static readonly Color PanelLight = new Color(0.23f, 0.21f, 0.19f, 1f);
        public static readonly Color TextColor = new Color(0.95f, 0.91f, 0.83f);
        public static readonly Color TextDim = new Color(0.72f, 0.67f, 0.6f);
        public static readonly Color Accent = new Color(0.87f, 0.52f, 0.17f);
        public static readonly Color AccentLight = new Color(1f, 0.7f, 0.35f);
        public static readonly Color Danger = new Color(0.62f, 0.2f, 0.17f);

        private static Font font;
        public static Font Font
        {
            get
            {
                if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return font;
            }
        }

        public static Canvas CreateWorldCanvas(string name, Transform parent, Vector2 sizePx, float metersPerPixel, Camera eventCamera, bool xr)
        {
            var go = new GameObject(name);
            go.layer = 5; // UI
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eventCamera;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = sizePx;
            rt.localScale = Vector3.one * metersPerPixel;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 3f;
            scaler.referencePixelsPerUnit = 100f;
            AddRaycasters(go, xr);
            return canvas;
        }

        public static void AddRaycasters(GameObject canvas, bool xr)
        {
            if (xr) canvas.AddComponent<TrackedDeviceGraphicRaycaster>();
            else canvas.AddComponent<GraphicRaycaster>();
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rt, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static void Anchor(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        public static Image Panel(Transform parent, Color color, string name = "Panel")
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            return img;
        }

        public static Text Label(Transform parent, string text, int size = 32, TextAnchor align = TextAnchor.MiddleLeft, Color? color = null, FontStyle style = FontStyle.Normal)
        {
            var rt = Rect("Label", parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.color = color ?? TextColor;
            t.fontStyle = style;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            return t;
        }

        public static Color StyleColor(ButtonStyle s)
        {
            switch (s)
            {
                case ButtonStyle.Secondary: return PanelLight;
                case ButtonStyle.Danger: return Danger;
                case ButtonStyle.Red: return MaterialLibrary.Red;
                case ButtonStyle.Blue: return MaterialLibrary.Blue;
                case ButtonStyle.Ghost: return new Color(1, 1, 1, 0.06f);
                default: return Accent;
            }
        }

        public static Button Button(Transform parent, string text, Action onClick, ButtonStyle style = ButtonStyle.Primary, int fontSize = 34, float height = 84)
        {
            var img = Panel(parent, Color.white, "Button " + text);
            var btn = img.gameObject.AddComponent<Button>();
            var c = StyleColor(style);
            var colors = btn.colors;
            colors.normalColor = c;
            colors.highlightedColor = Color.Lerp(c, Color.white, 0.25f);
            colors.pressedColor = Color.Lerp(c, Color.black, 0.25f);
            colors.selectedColor = c;
            colors.disabledColor = new Color(c.r, c.g, c.b, 0.35f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            if (onClick != null) btn.onClick.AddListener(() =>
            {
                GameApp.I?.Sounds?.UiClick();
                GameApp.I?.HapticMenu(0.15f, 0.03f);
                onClick();
            });
            var label = Label(img.transform, text, fontSize, TextAnchor.MiddleCenter, style == ButtonStyle.Primary ? new Color(0.13f, 0.1f, 0.08f) : TextColor, FontStyle.Bold);
            Stretch(label.rectTransform, 12, 4, 12, 4);
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            Size(img, null, height);
            return btn;
        }

        public static void SetButtonText(Button b, string text)
        {
            var t = b.GetComponentInChildren<Text>();
            if (t != null) t.text = text;
        }

        public static Toggle Toggle(Transform parent, string label, bool value, Action<bool> onChange, int fontSize = 32)
        {
            var row = HStack(parent, 18, new RectOffset(0, 0, 0, 0));
            Size(row, null, 70);
            var box = Panel(row, PanelLight, "Box");
            Size(box, 56, 56);
            var check = Panel(box.transform, Accent, "Check");
            Stretch(check.rectTransform, 10, 10, 10, 10);
            var toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = box;
            toggle.graphic = check;
            toggle.isOn = value;
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.onValueChanged.AddListener(v => { GameApp.I?.Sounds?.UiClick(); onChange?.Invoke(v); });
            var text = Label(row, label, fontSize);
            Size(text, null, 56, 1);
            // The row itself needs a raycast target so clicking the label toggles too.
            var hit = row.gameObject.AddComponent<Image>();
            hit.color = new Color(0, 0, 0, 0);
            return toggle;
        }

        public static Slider Slider(Transform parent, string label, float min, float max, float value, bool whole, Func<float, string> format, Action<float> onChange, int fontSize = 30)
        {
            var col = VStack(parent, 6, new RectOffset(0, 0, 0, 0));
            Size(col, null, 104);
            var text = Label(col, $"{label}: {format(value)}", fontSize);
            Size(text, null, 40);
            var bg = Panel(col, PanelLight, "Slider");
            Size(bg, null, 46);
            var fillArea = Rect("Fill Area", bg.transform);
            Stretch(fillArea, 6, 6, 6, 6);
            var fill = Panel(fillArea, Accent, "Fill");
            fill.rectTransform.sizeDelta = Vector2.zero;
            var handleArea = Rect("Handle Area", bg.transform);
            Stretch(handleArea, 14, 0, 14, 0);
            var handle = Panel(handleArea, AccentLight, "Handle");
            handle.rectTransform.sizeDelta = new Vector2(28, 0);
            var s = bg.gameObject.AddComponent<Slider>();
            s.fillRect = fill.rectTransform;
            s.handleRect = handle.rectTransform;
            s.targetGraphic = handle;
            s.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            s.minValue = min;
            s.maxValue = max;
            s.wholeNumbers = whole;
            s.value = value;
            s.navigation = new Navigation { mode = Navigation.Mode.None };
            s.onValueChanged.AddListener(v => { text.text = $"{label}: {format(v)}"; onChange?.Invoke(v); });
            return s;
        }

        /// <summary>A button that shows a value and opens the on-screen keyboard to edit it.</summary>
        public static Button TextField(Transform parent, string label, Func<string> get, Action<string> set, bool secret = false, string hint = "")
        {
            var col = VStack(parent, 4, new RectOffset(0, 0, 0, 0));
            Size(col, null, 120);
            var title = Label(col, label, 28, TextAnchor.MiddleLeft, TextDim);
            Size(title, null, 34);
            Button field = null;
            string Display()
            {
                var v = get() ?? "";
                if (v.Length == 0) return string.IsNullOrEmpty(hint) ? "(tap to type)" : hint;
                return secret ? new string('*', v.Length) : v;
            }
            field = Button(col, Display(), () =>
            {
                ScreenKeyboard.Open(label, get(), secret, value =>
                {
                    set(value);
                    SetButtonText(field, Display());
                });
            }, ButtonStyle.Secondary, 32, 78);
            var t = field.GetComponentInChildren<Text>();
            t.alignment = TextAnchor.MiddleLeft;
            t.fontStyle = FontStyle.Normal;
            return field;
        }

        public static RectTransform VStack(Transform parent, float spacing, RectOffset padding, TextAnchor align = TextAnchor.UpperLeft)
        {
            var rt = Rect("VStack", parent);
            var l = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            l.spacing = spacing;
            l.padding = padding;
            l.childAlignment = align;
            l.childControlWidth = true;
            l.childControlHeight = true;
            l.childForceExpandWidth = true;
            l.childForceExpandHeight = false;
            return rt;
        }

        public static RectTransform HStack(Transform parent, float spacing, RectOffset padding, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var rt = Rect("HStack", parent);
            var l = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            l.spacing = spacing;
            l.padding = padding;
            l.childAlignment = align;
            l.childControlWidth = true;
            l.childControlHeight = true;
            l.childForceExpandWidth = false;
            l.childForceExpandHeight = false;
            return rt;
        }

        public static RectTransform Grid(Transform parent, Vector2 cell, Vector2 spacing, int columns)
        {
            var rt = Rect("Grid", parent);
            var g = rt.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = cell;
            g.spacing = spacing;
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = columns;
            g.childAlignment = TextAnchor.UpperCenter;
            return rt;
        }

        public static LayoutElement Size(Component c, float? width, float? height, float flexWidth = -1, float flexHeight = -1)
        {
            if (!c.TryGetComponent<LayoutElement>(out var le)) le = c.gameObject.AddComponent<LayoutElement>();
            if (width.HasValue) { le.preferredWidth = width.Value; le.minWidth = width.Value; }
            if (height.HasValue) { le.preferredHeight = height.Value; le.minHeight = height.Value; }
            if (flexWidth >= 0) le.flexibleWidth = flexWidth;
            if (flexHeight >= 0) le.flexibleHeight = flexHeight;
            return le;
        }

        public static RectTransform Spacer(Transform parent, float height = -1, float flex = 1)
        {
            var rt = Rect("Spacer", parent);
            Size(rt, null, height >= 0 ? height : (float?)null, -1, flex);
            return rt;
        }

        /// <summary>Scrollable vertical list. Drag with a finger/the ray/the mouse, or use the wheel.</summary>
        public static RectTransform ScrollList(Transform parent, float spacing = 8)
        {
            var bg = Panel(parent, new Color(0, 0, 0, 0.25f), "Scroll");
            var scroll = bg.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;
            var viewport = Rect("Viewport", bg.transform);
            Stretch(viewport, 6, 6, 6, 6);
            viewport.gameObject.AddComponent<RectMask2D>();
            var vpImg = viewport.gameObject.AddComponent<Image>();
            vpImg.color = new Color(0, 0, 0, 0);
            var content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = Vector2.zero;
            var l = content.gameObject.AddComponent<VerticalLayoutGroup>();
            l.spacing = spacing;
            l.childControlWidth = true;
            l.childControlHeight = true;
            l.childForceExpandWidth = true;
            l.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            Size(bg, null, null, 1, 1);
            return content;
        }

        public static void Clear(Transform t)
        {
            for (var i = t.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        /// <summary>One EventSystem for the whole game, driven by XRI's UI module (VR rays + mouse + gamepad).</summary>
        public static void EnsureEventSystem()
        {
            var es = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                var go = new GameObject("EventSystem");
                UnityEngine.Object.DontDestroyOnLoad(go);
                es = go.AddComponent<EventSystem>();
            }
            foreach (var m in es.GetComponents<BaseInputModule>())
                if (!(m is XRUIInputModule)) UnityEngine.Object.Destroy(m);
            if (!es.TryGetComponent<XRUIInputModule>(out var xrui)) xrui = es.gameObject.AddComponent<XRUIInputModule>();
            xrui.enableXRInput = true;
            xrui.enableMouseInput = true;
            xrui.enableGamepadInput = true;
            xrui.enableTouchInput = true;
            xrui.enableBuiltinActionsAsFallback = true;
        }
    }
}
