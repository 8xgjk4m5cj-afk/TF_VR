using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TFVR.Client
{
    /// <summary>
    /// The keyboard you type on in VR: a tilted board with raised keys that pops up in front of the menu screen when
    /// something has to be typed. Keys sink under your finger and click as they go down; both hands can type. The laser
    /// works on it too. What is typed, and what happens with it, is <see cref="ScreenKeyboard"/>'s business.
    /// </summary>
    public sealed class TouchKeyboard : MonoBehaviour
    {
        /// <summary>Size and place, in one spot. Lengths in m.</summary>
        public static class Tuning
        {
            public const float MetersPerPixel = 0.0005f;
            public const float Key = 0.034f, Gap = 0.005f;
            public const float KeyHeight = 0.012f;   // how far the keys stand up from the board
            public const float Travel = 0.009f;      // how far they sink
            public const float PressDepth = 0.005f;  // how far down they click
            public const float SpringBack = 0.12f;   // m/s
            /// <summary>In front of the middle of the menu screen: right, up, towards the screen. And how far it lies back.</summary>
            public static readonly Vector3 Place = new Vector3(0, -0.13f, -0.17f);
            public const float Tilt = 40f;
        }

        private sealed class KeyCap
        {
            public RectTransform Rect;
            public Text Label;
            public char Char;      // 0 = not a letter
            public float Sunk;     // m
            public float PushedTo; // m, by a finger this frame
        }

        private readonly Dictionary<GameObject, KeyCap> keys = new Dictionary<GameObject, KeyCap>();
        private Text prompt;
        private Material side;

        /// <summary>Where the typed text goes.</summary>
        public Text Field { get; private set; }
        public TouchPanel Panel { get; private set; }

        private static float Px(float metres) => metres / Tuning.MetersPerPixel;

        public static TouchKeyboard Create(Transform screen, Camera eventCamera, MaterialLibrary mats, string[] rows,
            Action<char> type, Action shift, Action delete, Action cancel, Action done)
        {
            const int columns = 11;
            const float step = Tuning.Key + Tuning.Gap, edge = 0.012f, top = 0.062f;
            var width = columns * step - Tuning.Gap + edge * 2f;
            var height = (rows.Length + 1) * step - Tuning.Gap + edge * 2f + top;

            var go = new GameObject("Keyboard");
            go.transform.SetParent(screen, false);
            go.transform.localPosition = Tuning.Place;
            go.transform.localRotation = Quaternion.Euler(Tuning.Tilt, 0, 0);
            var k = go.AddComponent<TouchKeyboard>();
            k.side = mats.Lit(new Color(0.1f, 0.095f, 0.09f), 0.3f);
            var board = MapWorld.Primitive(PrimitiveType.Cube, go.transform, Vector3.zero, new Vector3(width + 0.02f, height + 0.02f, 0.015f), mats.Lit(new Color(0.12f, 0.11f, 0.1f), 0.6f, 0.3f));
            board.transform.localPosition = new Vector3(0, 0, 0.009f);

            var canvas = UIFactory.CreateWorldCanvas("Keys", go.transform, new Vector2(Px(width), Px(height)), Tuning.MetersPerPixel, eventCamera, true);
            canvas.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = MenuScreen.Touch.TextSharpness;
            var root = (RectTransform)canvas.transform;
            UIFactory.Stretch(UIFactory.Panel(root, UIFactory.PanelColor, "Background").rectTransform);

            var strip = UIFactory.Panel(root, UIFactory.PanelLight, "Field");
            UIFactory.Anchor(strip.rectTransform, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -Px(0.008f)), new Vector2(Px(width - edge * 2f), Px(top - 0.004f)));
            k.prompt = UIFactory.Label(strip.transform, "", 24, TextAnchor.UpperLeft, UIFactory.AccentLight, FontStyle.Bold);
            UIFactory.Stretch(k.prompt.rectTransform, 18, 8, 18, 0);
            k.Field = UIFactory.Label(strip.transform, "", 38, TextAnchor.LowerLeft);
            UIFactory.Stretch(k.Field.rectTransform, 18, 0, 18, 12);
            k.Field.horizontalOverflow = HorizontalWrapMode.Overflow;

            void Add(string label, float column, int row, float span, Action press, ButtonStyle style, char c = '\0')
            {
                var b = UIFactory.Button(root, label, press, style, c != '\0' ? 38 : 28);
                var rt = (RectTransform)b.transform;
                var w = span * step - Tuning.Gap;
                UIFactory.Anchor(rt, new Vector2(0, 1), new Vector2(0.5f, 0.5f),
                    new Vector2(Px(edge + column * step + w * 0.5f), -Px(edge + top + row * step + Tuning.Key * 0.5f)), new Vector2(Px(w), Px(Tuning.Key)));
                // The body of the key, under its face.
                var body = MapWorld.Primitive(PrimitiveType.Cube, rt, Vector3.zero, new Vector3(Px(w), Px(Tuning.Key), Px(Tuning.KeyHeight)), k.side);
                body.transform.localPosition = new Vector3(0, 0, Px(Tuning.KeyHeight) * 0.5f + 1f);
                body.transform.localRotation = Quaternion.identity;
                var key = new KeyCap { Rect = rt, Label = b.GetComponentInChildren<Text>(), Char = c };
                b.onClick.AddListener(() => key.Sunk = Tuning.Travel); // the laser has no finger to push it down
                k.keys[b.gameObject] = key;
                k.Sink(key);
            }
            for (var r = 0; r < rows.Length; r++)
                for (var i = 0; i < rows[r].Length; i++)
                {
                    var c = rows[r][i];
                    Add(c.ToString(), i, r, 1f, () => type(c), ButtonStyle.Secondary, c);
                }
            Add("Shift", 0f, rows.Length, 1.75f, shift, ButtonStyle.Secondary);
            Add("Space", 1.75f, rows.Length, 3.75f, () => type(' '), ButtonStyle.Secondary);
            Add("Delete", 5.5f, rows.Length, 1.75f, delete, ButtonStyle.Secondary);
            Add("Cancel", 7.25f, rows.Length, 1.75f, cancel, ButtonStyle.Danger);
            Add("Done", 9f, rows.Length, 2f, done, ButtonStyle.Primary);

            k.Panel = new TouchPanel
            {
                Canvas = canvas, Lift = Tuning.KeyHeight, PressDepth = Tuning.PressDepth, ClickOnPress = true,
                Pushed = (target, depth) => { if (target != null && k.keys.TryGetValue(target, out var key)) key.PushedTo = Mathf.Max(key.PushedTo, depth); },
            };
            go.SetActive(false);
            return k;
        }

        public void Show(string what)
        {
            prompt.text = what;
            gameObject.SetActive(true);
        }

        public void Hide() => gameObject.SetActive(false);

        public void SetShift(bool on)
        {
            foreach (var k in keys.Values)
                if (char.IsLetter(k.Char)) k.Label.text = (on ? char.ToUpperInvariant(k.Char) : k.Char).ToString();
        }

        private void Sink(KeyCap k)
        {
            var p = k.Rect.localPosition;
            p.z = -Px(Tuning.KeyHeight - k.Sunk);
            k.Rect.localPosition = p;
        }

        private void LateUpdate()
        {
            foreach (var k in keys.Values)
            {
                var to = Mathf.Min(k.PushedTo, Tuning.Travel);
                k.PushedTo = 0f;
                if (k.Sunk <= 0f && to <= 0f) continue;
                k.Sunk = Mathf.Max(to, k.Sunk - Tuning.SpringBack * Time.unscaledDeltaTime);
                Sink(k);
            }
        }
    }
}
