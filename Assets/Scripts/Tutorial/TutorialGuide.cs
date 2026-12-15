using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// The tutorial's ghost hand. Rather than describing a gesture it performs one over the live board
/// or HUD — pressing the unit and drawing the route, tapping the card, tapping the target — and
/// loops it until the student has done the same. Nothing here takes the pointer: the layer and the
/// hand ignore picking so the real gesture lands on the board underneath.
/// </summary>
public sealed class TutorialGuide
{
    public enum Gesture
    {
        None,
        Drag,
        TapBoard,
        TapElement,
    }

    private const float DragCycleSeconds = 2.6f;
    private const float TapCycleSeconds = 1.3f;
    private const float EntrySeconds = 0.2f;
    private const float RippleSeconds = 0.6f;
    private const float DotSpacing = 15f;
    private const float FlipMargin = 110f;
    private const float UprightTilt = -14f;
    private const float FlippedTilt = 166f;
    private const float PressedScale = 0.88f;

    private static readonly Vector2 Fingertip = new(28f, 5f);
    private static readonly Vector2 HoverOffset = new(12f, 16f);
    private static readonly Color Accent = TeamPalette.AbilityBright;
    private static readonly Color Ink = new(0.122f, 0.157f, 0.18f, 1f);

    private readonly VisualElement overlay;
    private readonly VisualElement hand;
    private readonly Camera camera;
    private readonly IVisualElementScheduledItem ticker;
    private readonly List<Vector3> worldPath = new();
    private readonly List<Vector2> screenPath = new();
    private readonly Vector2[] targetQuad = new Vector2[4];

    private Gesture gesture;
    private VisualElement targetElement;
    private Rect targetRect;
    private bool hasTargetQuad;
    private float startedAt;
    private float cycle;
    private float travel;
    private float press;
    private float rippleAge = -1f;
    private Vector2 ripplePoint;
    private bool visible;

    public TutorialGuide(VisualElement overlay, Camera camera)
    {
        this.overlay = overlay;
        this.camera = camera;
        if (overlay == null)
            return;

        overlay.pickingMode = PickingMode.Ignore;
        overlay.Q<VisualElement>("tutorial-hand")?.RemoveFromHierarchy();
        hand = new VisualElement { name = "tutorial-hand", pickingMode = PickingMode.Ignore };
        hand.AddToClassList("tutorial-hand");
        hand.generateVisualContent += PaintHand;
        overlay.Add(hand);
        overlay.generateVisualContent += PaintOverlay;
        ticker = overlay.schedule.Execute(Step).Every(0);
        ticker.Pause();
        Hide();
    }

    public bool IsUsable => overlay != null && hand != null && camera != null;
    public Gesture Current => visible ? gesture : Gesture.None;

    /// <summary>Presses on the first cell and draws through the rest, as a route is drawn.</summary>
    public void ShowDrag(IReadOnlyList<Vector3> cells)
    {
        if (cells == null || cells.Count < 2)
        {
            Hide();
            return;
        }

        bool same = gesture == Gesture.Drag && SamePath(cells);
        if (!same)
        {
            worldPath.Clear();
            worldPath.AddRange(cells);
        }
        Begin(Gesture.Drag, null, !same);
    }

    public void ShowTap(Vector3 cell)
    {
        bool same =
            gesture == Gesture.TapBoard && worldPath.Count == 1 && worldPath[0] == cell;
        if (!same)
        {
            worldPath.Clear();
            worldPath.Add(cell);
        }
        Begin(Gesture.TapBoard, null, !same);
    }

    public void ShowTap(VisualElement element)
    {
        if (element == null)
        {
            Hide();
            return;
        }
        Begin(Gesture.TapElement, element, gesture != Gesture.TapElement || targetElement != element);
    }

    public void Hide()
    {
        if (overlay == null)
            return;

        gesture = Gesture.None;
        targetElement = null;
        if (!visible && overlay.ClassListContains("hidden"))
            return;

        visible = false;
        ticker?.Pause();
        overlay.AddToClassList("hidden");
    }

    /// <summary>
    /// The HUD re-binds whenever its document is re-enabled and the element tree outlives that, so
    /// the paint callbacks come off here rather than piling up across rebinds.
    /// </summary>
    public void Dispose()
    {
        Hide();
        if (overlay != null)
            overlay.generateVisualContent -= PaintOverlay;
        if (hand != null)
        {
            hand.generateVisualContent -= PaintHand;
            hand.RemoveFromHierarchy();
        }
    }

    private void Begin(Gesture next, VisualElement element, bool restart)
    {
        if (!IsUsable)
            return;

        gesture = next;
        targetElement = element;
        cycle = next == Gesture.Drag ? DragCycleSeconds : TapCycleSeconds;
        if (restart || !visible)
            startedAt = Time.realtimeSinceStartup;

        if (visible)
            return;

        visible = true;
        overlay.RemoveFromClassList("hidden");
        ticker.Resume();
        Step();
    }

    private bool SamePath(IReadOnlyList<Vector3> cells)
    {
        if (cells.Count != worldPath.Count)
            return false;
        for (int i = 0; i < cells.Count; i++)
        {
            if (cells[i] != worldPath[i])
                return false;
        }
        return true;
    }

    private void Step()
    {
        if (!visible || overlay.panel == null)
            return;

        float elapsed = Time.realtimeSinceStartup - startedAt;
        float u = elapsed % cycle;
        float entry = Mathf.Clamp01(elapsed / EntrySeconds);

        if (!TryResolveTargets())
        {
            hand.style.opacity = 0f;
            overlay.MarkDirtyRepaint();
            return;
        }

        Vector2 point;
        float alpha;
        float lift;
        if (gesture == Gesture.Drag)
            StepDrag(u, out point, out alpha, out lift);
        else
            StepTap(u, out point, out alpha, out lift);

        PlaceHand(point, lift, alpha * entry);
        overlay.MarkDirtyRepaint();
    }

    /// <summary>
    /// Arrive over the unit, press, draw the route at a readable pace, let go on the last cell,
    /// then fade so the loop does not read as the hand dragging the unit back.
    /// </summary>
    private void StepDrag(float u, out Vector2 point, out float alpha, out float lift)
    {
        const float pressAt = 0.3f;
        const float travelAt = 0.45f;
        const float releaseAt = 1.95f;
        const float fadeAt = 2.1f;

        alpha = u < pressAt ? Ease(u / pressAt) : u < fadeAt ? 1f : 1f - Ease((u - fadeAt) / (cycle - fadeAt));
        lift = u < pressAt ? 1f - Ease(u / pressAt) : 0f;
        press =
            u < pressAt ? 0f
            : u < travelAt ? (u - pressAt) / (travelAt - pressAt)
            : u < releaseAt ? 1f
            : 1f - Mathf.Clamp01((u - releaseAt) / (fadeAt - releaseAt));
        travel = u < travelAt ? 0f : u < releaseAt ? EaseInOut((u - travelAt) / (releaseAt - travelAt)) : 1f;
        rippleAge = u >= pressAt ? u - pressAt : -1f;
        ripplePoint = screenPath[0];
        point = PointAlong(screenPath, travel);
    }

    /// <summary>A hover, a press with a ripple, and back up, so it reads as "tap here" and not "hold".</summary>
    private void StepTap(float u, out Vector2 point, out float alpha, out float lift)
    {
        const float pressAt = 0.35f;
        const float releaseAt = 0.5f;
        const float upAt = 0.7f;

        alpha = 1f;
        travel = 1f;
        lift =
            u < pressAt ? 1f - Ease(u / pressAt)
            : u < upAt ? 0f
            : Ease((u - upAt) / (cycle - upAt));
        press =
            u < pressAt ? 0f
            : u < releaseAt ? (u - pressAt) / (releaseAt - pressAt)
            : u < upAt ? 1f - (u - releaseAt) / (upAt - releaseAt)
            : 0f;
        rippleAge = u >= pressAt ? u - pressAt : -1f;
        point = gesture == Gesture.TapElement ? targetRect.center : screenPath[0];
        ripplePoint = point;
    }

    private bool TryResolveTargets()
    {
        if (gesture == Gesture.TapElement)
        {
            if (
                targetElement?.panel == null
                || targetElement.resolvedStyle.display == DisplayStyle.None
                || float.IsNaN(targetElement.worldBound.width)
                || targetElement.worldBound.width <= 0f
            )
            {
                return false;
            }

            Rect bound = targetElement.worldBound;
            Vector2 min = overlay.WorldToLocal(bound.min);
            Vector2 max = overlay.WorldToLocal(bound.max);
            targetRect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            hasTargetQuad = false;
            return true;
        }

        if (worldPath.Count == 0 || camera == null)
            return false;

        screenPath.Clear();
        foreach (Vector3 cell in worldPath)
            screenPath.Add(Project(cell));

        Vector3 end = worldPath[^1];
        float half = GameLoop.cellSize * 0.5f;
        targetQuad[0] = Project(end + new Vector3(-half, 0f, -half));
        targetQuad[1] = Project(end + new Vector3(half, 0f, -half));
        targetQuad[2] = Project(end + new Vector3(half, 0f, half));
        targetQuad[3] = Project(end + new Vector3(-half, 0f, half));
        hasTargetQuad = true;
        return true;
    }

    private Vector2 Project(Vector3 world)
    {
        Vector2 panelPoint = RuntimePanelUtils.CameraTransformWorldToPanel(overlay.panel, world, camera);
        return overlay.WorldToLocal(panelPoint);
    }

    /// <summary>
    /// Near the bottom of the screen the hand would hang off the edge, so it turns over and points
    /// down from above. The dock's buttons are the usual reason.
    /// </summary>
    private void PlaceHand(Vector2 point, float lift, float alpha)
    {
        bool flipped = point.y > overlay.layout.height - FlipMargin;
        Vector2 hover = flipped ? -HoverOffset : HoverOffset;
        Vector2 tip = point + hover * lift;
        float scale = Mathf.Lerp(1f, PressedScale, press);

        hand.style.translate = new Translate(tip.x - Fingertip.x, tip.y - Fingertip.y);
        hand.style.rotate = new Rotate(Angle.Degrees(flipped ? FlippedTilt : UprightTilt));
        hand.style.scale = new Scale(new Vector2(scale, scale));
        hand.style.opacity = alpha;
        hand.MarkDirtyRepaint();
    }

    private void PaintOverlay(MeshGenerationContext context)
    {
        if (!visible)
            return;

        Painter2D painter = context.painter2D;
        float elapsed = Time.realtimeSinceStartup - startedAt;
        float pulse = 0.5f + 0.5f * Mathf.Sin(elapsed * Mathf.PI * 2f / 1.1f);

        if (gesture == Gesture.TapElement)
            PaintElementRing(painter, pulse);
        else
            PaintTargetCell(painter, pulse);

        if (gesture == Gesture.Drag && screenPath.Count >= 2)
            PaintRoute(painter);

        PaintRipple(painter);
    }

    private void PaintElementRing(Painter2D painter, float pulse)
    {
        if (targetRect.width <= 0f)
            return;

        Rect steady = Inflate(targetRect, 5f);
        painter.lineJoin = LineJoin.Round;
        painter.lineWidth = 3f;
        painter.strokeColor = Accent.WithAlpha(0.7f + 0.3f * pulse);
        StrokeRect(painter, steady);

        float u = ((Time.realtimeSinceStartup - startedAt) % cycle) / cycle;
        painter.lineWidth = 2f;
        painter.strokeColor = Accent.WithAlpha(1f - u);
        StrokeRect(painter, Inflate(steady, 4f + 14f * Ease(u)));
    }

    private void PaintTargetCell(Painter2D painter, float pulse)
    {
        if (!hasTargetQuad)
            return;

        painter.lineJoin = LineJoin.Round;
        painter.fillColor = Accent.WithAlpha(0.12f + 0.12f * pulse);
        painter.BeginPath();
        painter.MoveTo(targetQuad[0]);
        for (int i = 1; i < targetQuad.Length; i++)
            painter.LineTo(targetQuad[i]);
        painter.ClosePath();
        painter.Fill();

        painter.lineWidth = 3f;
        painter.strokeColor = Accent.WithAlpha(0.75f + 0.25f * pulse);
        painter.Stroke();
    }

    /// <summary>
    /// Footprints rather than a line, so the guide never reads as a route that has already been
    /// ordered. The stretch the hand has covered fills in behind it.
    /// </summary>
    private void PaintRoute(Painter2D painter)
    {
        float length = PathLength(screenPath);
        if (length <= 0f)
            return;

        int dots = Mathf.Max(2, Mathf.FloorToInt(length / DotSpacing));
        for (int i = 1; i < dots; i++)
        {
            float s = (float)i / dots;
            bool covered = s <= travel;
            Vector2 dot = PointAlong(screenPath, s);
            painter.fillColor = covered ? Accent : Color.white.WithAlpha(0.85f);
            painter.strokeColor = covered ? Ink.WithAlpha(0.55f) : Accent;
            painter.lineWidth = 1.5f;
            painter.BeginPath();
            painter.Arc(dot, covered ? 4.5f : 3.5f, Angle.Degrees(0f), Angle.Degrees(360f));
            painter.Fill();
            painter.Stroke();
        }

        Vector2 tip = screenPath[^1];
        Vector2 from = PointAlong(screenPath, Mathf.Max(0f, 1f - 12f / length));
        Vector2 direction = (tip - from).normalized;
        Vector2 side = new(-direction.y, direction.x);
        Vector2 back = tip - direction * 13f;
        painter.lineJoin = LineJoin.Round;
        painter.lineCap = LineCap.Round;
        painter.fillColor = Accent;
        painter.strokeColor = Ink.WithAlpha(0.55f);
        painter.lineWidth = 1.5f;
        painter.BeginPath();
        painter.MoveTo(tip + direction * 3f);
        painter.LineTo(back + side * 8f);
        painter.LineTo(back - side * 8f);
        painter.ClosePath();
        painter.Fill();
        painter.Stroke();
    }

    private void PaintRipple(Painter2D painter)
    {
        if (rippleAge < 0f || rippleAge > RippleSeconds)
            return;

        float u = rippleAge / RippleSeconds;
        painter.lineWidth = 3f * (1f - u) + 1f;
        painter.strokeColor = Accent.WithAlpha(1f - u);
        painter.BeginPath();
        painter.Arc(ripplePoint, 8f + 26f * Ease(u), Angle.Degrees(0f), Angle.Degrees(360f));
        painter.Stroke();
    }

    /// <summary>
    /// A pointing hand drawn in the hand element's own space, fingertip at <see cref="Fingertip"/>.
    /// White with an ink edge so it holds against both the pale deck and the dark walls.
    /// </summary>
    private void PaintHand(MeshGenerationContext context)
    {
        Painter2D painter = context.painter2D;
        painter.lineJoin = LineJoin.Round;
        painter.lineCap = LineCap.Round;

        Vector2 shadow = new Vector2(3f, 5f) * (1f - 0.7f * press);
        painter.fillColor = Ink.WithAlpha(0.28f);
        TraceHand(painter, Fingertip + shadow);
        painter.Fill();

        painter.fillColor = Color.white;
        painter.strokeColor = Ink;
        painter.lineWidth = 2.5f;
        TraceHand(painter, Fingertip);
        painter.Fill();
        painter.Stroke();

        painter.lineWidth = 2f;
        painter.BeginPath();
        painter.MoveTo(Fingertip + new Vector2(22f, 37f));
        painter.LineTo(Fingertip + new Vector2(22f, 47f));
        painter.MoveTo(Fingertip + new Vector2(35f, 41f));
        painter.LineTo(Fingertip + new Vector2(35f, 49f));
        painter.Stroke();
    }

    private static void TraceHand(Painter2D painter, Vector2 o)
    {
        painter.BeginPath();
        painter.MoveTo(o + new Vector2(-8f, 8f));
        painter.Arc(o + new Vector2(0f, 8f), 8f, Angle.Degrees(180f), Angle.Degrees(360f));
        painter.LineTo(o + new Vector2(8f, 34f));
        painter.Arc(o + new Vector2(15f, 34f), 7f, Angle.Degrees(180f), Angle.Degrees(360f));
        painter.LineTo(o + new Vector2(22f, 37f));
        painter.Arc(o + new Vector2(28.5f, 37f), 6.5f, Angle.Degrees(180f), Angle.Degrees(360f));
        painter.LineTo(o + new Vector2(35f, 41f));
        painter.Arc(o + new Vector2(40f, 41f), 5f, Angle.Degrees(180f), Angle.Degrees(360f));
        painter.LineTo(o + new Vector2(45f, 60f));
        painter.BezierCurveTo(o + new Vector2(45f, 74f), o + new Vector2(36f, 82f), o + new Vector2(22f, 82f));
        painter.LineTo(o + new Vector2(8f, 82f));
        painter.BezierCurveTo(o + new Vector2(-2f, 82f), o + new Vector2(-8f, 74f), o + new Vector2(-12f, 64f));
        painter.BezierCurveTo(o + new Vector2(-18f, 58f), o + new Vector2(-27f, 50f), o + new Vector2(-24f, 43f));
        painter.BezierCurveTo(o + new Vector2(-21f, 37f), o + new Vector2(-13f, 39f), o + new Vector2(-8f, 46f));
        painter.ClosePath();
    }

    private static void StrokeRect(Painter2D painter, Rect rect)
    {
        painter.BeginPath();
        painter.MoveTo(new Vector2(rect.xMin, rect.yMin));
        painter.LineTo(new Vector2(rect.xMax, rect.yMin));
        painter.LineTo(new Vector2(rect.xMax, rect.yMax));
        painter.LineTo(new Vector2(rect.xMin, rect.yMax));
        painter.ClosePath();
        painter.Stroke();
    }

    private static Rect Inflate(Rect rect, float by)
    {
        return Rect.MinMaxRect(rect.xMin - by, rect.yMin - by, rect.xMax + by, rect.yMax + by);
    }

    private static float PathLength(List<Vector2> path)
    {
        float length = 0f;
        for (int i = 1; i < path.Count; i++)
            length += Vector2.Distance(path[i - 1], path[i]);
        return length;
    }

    private static Vector2 PointAlong(List<Vector2> path, float s)
    {
        if (path.Count == 1)
            return path[0];

        float remaining = Mathf.Clamp01(s) * PathLength(path);
        for (int i = 1; i < path.Count; i++)
        {
            float segment = Vector2.Distance(path[i - 1], path[i]);
            if (remaining <= segment && segment > 0f)
                return Vector2.Lerp(path[i - 1], path[i], remaining / segment);
            remaining -= segment;
        }
        return path[^1];
    }

    private static float Ease(float t)
    {
        t = Mathf.Clamp01(t);
        return 1f - (1f - t) * (1f - t) * (1f - t);
    }

    private static float EaseInOut(float t)
    {
        t = Mathf.Clamp01(t);
        return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f;
    }
}
