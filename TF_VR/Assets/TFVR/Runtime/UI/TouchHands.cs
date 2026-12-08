using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TFVR.Client
{
    /// <summary>A surface fingers can touch: the menu screen, the keyboard.</summary>
    public sealed class TouchPanel
    {
        public Canvas Canvas;
        /// <summary>How far the surface sits in front of the canvas (m). The keyboard's keys stand up from their board.</summary>
        public float Lift;
        /// <summary>How deep a finger has to push before it counts (m). 0 = glass.</summary>
        public float PressDepth;
        /// <summary>Clicks as the finger goes in (keys). Otherwise when it lifts off, so a touch can also become a swipe.</summary>
        public bool ClickOnPress;
        /// <summary>Told every frame what a finger is on and how deep (m), so it can move with the finger.</summary>
        public Action<GameObject, float> Pushed;

        public bool Active => Canvas != null && Canvas.isActiveAndEnabled;
    }

    /// <summary>
    /// VR menus are touched: while a menu is open you see your real controllers (<see cref="ControllerModel"/>), and their
    /// front edge (the "finger" here) works the screen like a touch display. Touch a button and lift off to press it, swipe
    /// a list to scroll it, drag a slider sideways. The controller stops at the glass and that hand buzzes. The laser and
    /// trigger work at any distance too; only a hand that is touching the glass, or clicking with its trigger, does one
    /// thing at a time. Works on any uGUI page; the pages don't know about it.
    /// </summary>
    public sealed class TouchHands
    {
        public static class Tuning
        {
            public const float Near = 0.3f;         // m from the surface where we start to follow the finger
            public const float Hover = 0.06f;       // m from the surface where the button under the finger lights up
            public const float LiftOff = 0.008f;    // m the finger has to come back out before the touch ends
            public const float SwipeStart = 0.012f; // m sideways before a touch becomes a swipe
            public const float Margin = 0.03f;      // m around the edge that still belongs to the panel
            public const float TooDeep = 0.25f;     // m behind the surface: the hand went through, forget the touch
            public const float TouchBuzz = 0.25f, TouchBuzzTime = 0.05f;
        }

        private sealed class Finger
        {
            public bool Left;
            public TouchPanel Panel;
            public bool Armed;       // has been in front of the panel: a finger that starts behind it can't press
            public bool Down;
            public bool NoLaser;     // touching, or the trigger pulled during a touch hasn't been let go yet
            public float Depth;
            public Vector3 Tip;
            public Vector2 DownAt;   // on the panel, in m
            public GameObject Hovered, ClickTarget;
            public Slider Undecided; // touched a slider inside a list: is it a drag along the slider or a swipe of the list?
            public PointerEventData Data;
        }

        public readonly List<TouchPanel> Panels = new List<TouchPanel>(); // first one wins where two overlap
        private readonly PlayerRig rig;
        private readonly Finger[] fingers = { new Finger { Left = true }, new Finger() };

        /// <summary>The hand whose touch is being handled right now (null = the laser or mouse did it).</summary>
        public bool? ClickingLeft { get; private set; }

        public TouchHands(PlayerRig rig) { this.rig = rig; }

        public void Update(bool on)
        {
            rig.ShowControllers(on);
            foreach (var f in fingers)
            {
                ClickingLeft = f.Left;
                try { Track(f, on); }
                finally { ClickingLeft = null; }
                f.NoLaser = f.Down || f.NoLaser && rig.TriggerHeld(f.Left);
                rig.SetRay(f.Left, rig.PointersEnabled && !f.NoLaser);
                // The controller you see stops at the surface.
                var inside = f.Down ? Mathf.Max(0f, f.Depth - f.Panel.PressDepth) : 0f;
                rig.Controller(f.Left).position = rig.ControllerMount(f.Left).position - (f.Down ? f.Panel.Canvas.transform.forward * inside : Vector3.zero);
            }
        }

        private void Track(Finger f, bool on)
        {
            var tip = rig.ControllerMount(f.Left).TransformPoint(ControllerModel.Tip(f.Left));
            if (f.Down && !(on && f.Panel.Active)) Release(f, false);
            var panel = !on ? null : f.Down ? f.Panel : PanelAt(tip);
            if (panel != f.Panel)
            {
                Leave(f);
                f.Panel = panel;
                f.Armed = false;
                f.Depth = float.MinValue;
            }
            if (panel == null) return;

            var depth = DepthOf(panel, tip);
            if (!f.Down)
            {
                if (rig.TriggerHeld(f.Left)) f.Armed = false; // the laser is busy: no second click from bumping into the glass
                else if (depth < panel.PressDepth - Tuning.LiftOff) f.Armed = true;
                if (f.Armed && depth >= panel.PressDepth)
                {
                    // Where the finger went through the surface, not where it is now: a quick poke is already past it.
                    var t = f.Depth > float.MinValue && depth > f.Depth ? Mathf.Clamp01((panel.PressDepth - f.Depth) / (depth - f.Depth)) : 1f;
                    f.Armed = false;
                    var at = Vector3.Lerp(f.Tip, tip, t);
                    if (On(panel, at, 0f)) Press(f, at);
                }
                else Hover(f, depth > -Tuning.Hover ? GraphicAt(panel, OnSurface(panel, tip)) : null);
            }
            else if (depth < panel.PressDepth - Tuning.LiftOff) Release(f, On(panel, tip, 0f));
            else if (depth > Tuning.TooDeep || !On(panel, tip, Tuning.Margin)) Release(f, false);
            else Move(f, tip);
            f.Depth = depth;
            f.Tip = tip;
            panel.Pushed?.Invoke(f.Hovered, Mathf.Max(0f, depth));
        }

        // ------------------------------------------------------------------ geometry

        private static float DepthOf(TouchPanel p, Vector3 world) => Vector3.Dot(world - p.Canvas.transform.position, p.Canvas.transform.forward) + p.Lift;

        /// <summary>The point of the surface straight under <paramref name="world"/>.</summary>
        private static Vector3 OnSurface(TouchPanel p, Vector3 world) => world - p.Canvas.transform.forward * DepthOf(p, world);

        /// <summary>Position on the panel in metres from its middle.</summary>
        private static Vector2 Flat(TouchPanel p, Vector3 world)
        {
            var t = p.Canvas.transform;
            return new Vector2(Vector3.Dot(world - t.position, t.right), Vector3.Dot(world - t.position, t.up));
        }

        private static bool On(TouchPanel p, Vector3 world, float margin)
        {
            var at = Flat(p, world);
            var rt = (RectTransform)p.Canvas.transform;
            var half = new Vector2(rt.rect.width * rt.lossyScale.x, rt.rect.height * rt.lossyScale.y) * 0.5f;
            return Mathf.Abs(at.x) <= half.x + margin && Mathf.Abs(at.y) <= half.y + margin;
        }

        private TouchPanel PanelAt(Vector3 tip)
        {
            foreach (var p in Panels)
            {
                if (!p.Active) continue;
                var depth = DepthOf(p, tip);
                if (depth > -Tuning.Near && depth < Tuning.TooDeep && On(p, tip, Tuning.Margin)) return p;
            }
            return null;
        }

        private static GameObject GraphicAt(TouchPanel p, Vector3 world)
        {
            var cam = p.Canvas.worldCamera;
            var screen = cam.WorldToScreenPoint(world);
            if (screen.z <= 0f) return null;
            Graphic best = null;
            var graphics = GraphicRegistry.GetRaycastableGraphicsForCanvas(p.Canvas);
            for (var i = 0; i < graphics.Count; i++)
            {
                var g = graphics[i];
                if (g.depth < 0 || g.canvasRenderer.cull || best != null && g.depth <= best.depth) continue;
                var local = g.rectTransform.InverseTransformPoint(world);
                if (g.rectTransform.rect.Contains(new Vector2(local.x, local.y)) && g.Raycast(screen, cam)) best = g;
            }
            return best != null ? best.gameObject : null;
        }

        // ------------------------------------------------------------------ touching

        private static void Place(Finger f, Vector3 world, GameObject on)
        {
            var cam = f.Panel.Canvas.worldCamera;
            Vector2 screen = cam.WorldToScreenPoint(world);
            f.Data.delta = screen - f.Data.position;
            f.Data.position = screen;
            f.Data.pointerCurrentRaycast = new RaycastResult
            {
                gameObject = on, module = f.Panel.Canvas.GetComponent<BaseRaycaster>(), worldPosition = world,
                worldNormal = -f.Panel.Canvas.transform.forward, screenPosition = screen,
            };
        }

        private void Press(Finger f, Vector3 world)
        {
            world = OnSurface(f.Panel, world);
            var go = GraphicAt(f.Panel, world);
            f.Down = true;
            f.DownAt = Flat(f.Panel, world);
            f.Data = new PointerEventData(EventSystem.current) { pointerId = f.Left ? -101 : -102, button = PointerEventData.InputButton.Left };
            Place(f, world, go);
            f.Data.pressPosition = f.Data.position;
            f.Data.pointerPressRaycast = f.Data.pointerCurrentRaycast;
            f.ClickTarget = null;
            f.Undecided = null;
            Hover(f, go);
            GameApp.I.Haptics?.Request(f.Left, Tuning.TouchBuzz, Tuning.TouchBuzzTime);
            if (go == null) return;
            var drag = ExecuteEvents.GetEventHandler<IDragHandler>(go);
            if (drag != null && drag.TryGetComponent<Slider>(out var slider) && ListAround(slider) != null) f.Undecided = slider;
            else Begin(f, go, drag);
        }

        private static ScrollRect ListAround(Component c) => c.transform.parent != null ? c.transform.parent.GetComponentInParent<ScrollRect>() : null;

        private static void Begin(Finger f, GameObject go, GameObject drag)
        {
            f.ClickTarget = ExecuteEvents.GetEventHandler<IPointerClickHandler>(go);
            f.Data.rawPointerPress = go;
            f.Data.eligibleForClick = true;
            f.Data.pointerPress = ExecuteEvents.ExecuteHierarchy(go, f.Data, ExecuteEvents.pointerDownHandler) ?? f.ClickTarget;
            f.Data.pointerDrag = drag;
            if (drag != null) ExecuteEvents.Execute(drag, f.Data, ExecuteEvents.initializePotentialDrag);
            if (!f.Panel.ClickOnPress || f.ClickTarget == null) return;
            f.Data.eligibleForClick = false;
            ExecuteEvents.Execute(f.ClickTarget, f.Data, ExecuteEvents.pointerClickHandler);
        }

        private static void Move(Finger f, Vector3 tip)
        {
            var world = OnSurface(f.Panel, tip);
            Place(f, world, f.Data.pointerCurrentRaycast.gameObject);
            var moved = Flat(f.Panel, world) - f.DownAt;
            if (f.Undecided != null)
            {
                if (moved.magnitude < Tuning.SwipeStart) return;
                var slider = f.Undecided;
                f.Undecided = null;
                if (Mathf.Abs(moved.x) >= Mathf.Abs(moved.y)) Begin(f, slider.gameObject, slider.gameObject);
                else f.Data.pointerDrag = ListAround(slider).gameObject;
            }
            if (f.Data.pointerDrag == null) return;
            if (!f.Data.dragging)
            {
                if (f.Data.useDragThreshold && moved.magnitude < Tuning.SwipeStart) return;
                // It's a swipe, so the button it started on isn't pressed.
                if (f.Data.pointerPress != null && f.Data.pointerPress != f.Data.pointerDrag)
                {
                    ExecuteEvents.Execute(f.Data.pointerPress, f.Data, ExecuteEvents.pointerUpHandler);
                    f.Data.pointerPress = null;
                    f.Data.eligibleForClick = false;
                }
                f.Data.dragging = true;
                ExecuteEvents.Execute(f.Data.pointerDrag, f.Data, ExecuteEvents.beginDragHandler);
            }
            ExecuteEvents.Execute(f.Data.pointerDrag, f.Data, ExecuteEvents.dragHandler);
        }

        private static void Release(Finger f, bool click)
        {
            f.Down = false;
            var d = f.Data;
            if (f.Undecided != null && click) Begin(f, f.Undecided.gameObject, null); // a tap on the slider
            f.Undecided = null;
            if (d.pointerPress != null) ExecuteEvents.Execute(d.pointerPress, d, ExecuteEvents.pointerUpHandler);
            if (d.dragging && d.pointerDrag != null) ExecuteEvents.Execute(d.pointerDrag, d, ExecuteEvents.endDragHandler);
            d.dragging = false;
            var target = f.ClickTarget;
            f.ClickTarget = null;
            d.pointerPress = d.pointerDrag = null;
            // Last: the click may open another page and throw all of this away.
            if (click && d.eligibleForClick && target != null) ExecuteEvents.Execute(target, d, ExecuteEvents.pointerClickHandler);
        }

        private static void Hover(Finger f, GameObject go)
        {
            var target = go != null ? ExecuteEvents.GetEventHandler<IPointerEnterHandler>(go) : null;
            if (target == f.Hovered) return;
            var data = new PointerEventData(EventSystem.current) { pointerId = f.Left ? -101 : -102 };
            if (f.Hovered != null) ExecuteEvents.Execute(f.Hovered, data, ExecuteEvents.pointerExitHandler);
            f.Hovered = target;
            if (target != null) ExecuteEvents.Execute(target, data, ExecuteEvents.pointerEnterHandler);
        }

        private static void Leave(Finger f)
        {
            if (f.Panel == null) return;
            Hover(f, null);
            f.Panel.Pushed?.Invoke(null, 0f);
        }
    }
}
