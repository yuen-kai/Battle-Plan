using UnityEngine;
using UnityEngine.UIElements;

// Adds mouse wheel and mouse drag scrolling to a horizontal ScrollView, which handles touch itself.
public sealed class UnitStripScroller : Manipulator
{
    private const float VerticalWheelStep = 60f;
    private const float DragThreshold = 10f;

    private int pointer = PointerId.invalidPointerId;
    private VisualElement pressed;
    private float pressedAt;
    private float pressedOffset;

    private ScrollView Strip => (ScrollView)target;

    protected override void RegisterCallbacksOnTarget()
    {
        target.RegisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
        target.RegisterCallback<PointerDownEvent>(OnDown, TrickleDown.TrickleDown);
        target.RegisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
        target.RegisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
        target.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
    }

    protected override void UnregisterCallbacksFromTarget()
    {
        Forget();
        target.UnregisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
        target.UnregisterCallback<PointerDownEvent>(OnDown, TrickleDown.TrickleDown);
        target.UnregisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
        target.UnregisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
        target.UnregisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
    }

    private void OnWheel(WheelEvent evt)
    {
        evt.StopImmediatePropagation();
        float step = Mathf.Abs(evt.delta.x) > Mathf.Abs(evt.delta.y)
            ? -evt.delta.x * Strip.mouseWheelScrollSize
            : evt.delta.y * VerticalWheelStep;
        ScrollTo(Strip.scrollOffset.x + step);
    }

    private void OnDown(PointerDownEvent evt)
    {
        if (evt.pointerType != UnityEngine.UIElements.PointerType.mouse || evt.button != 0)
            return;
        Forget();
        pointer = evt.pointerId;
        // A pressed Button captures the pointer, so the moves reach only the Button.
        pressed = evt.target as VisualElement;
        if (pressed == target)
            pressed = null;
        pressed?.RegisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
        pressed?.RegisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
        pressedAt = evt.position.x;
        pressedOffset = Strip.scrollOffset.x;
    }

    private void OnMove(PointerMoveEvent evt)
    {
        if (evt.pointerId != pointer)
            return;
        if ((evt.pressedButtons & 1) == 0)
        {
            Release();
            return;
        }

        float dragged = evt.position.x - pressedAt;
        if (!target.HasPointerCapture(pointer))
        {
            if (Mathf.Abs(dragged) < DragThreshold)
                return;
            target.CapturePointer(pointer);
        }
        ScrollTo(pressedOffset - dragged);
        evt.StopPropagation();
    }

    private void OnUp(PointerUpEvent evt)
    {
        if (evt.pointerId == pointer)
            Release();
    }

    private void OnCaptureOut(PointerCaptureOutEvent evt)
    {
        if (evt.target == target && evt.pointerId == pointer)
            Forget();
    }

    private void Release()
    {
        int held = pointer;
        Forget();
        if (target.HasPointerCapture(held))
            target.ReleasePointer(held);
    }

    private void Forget()
    {
        pointer = PointerId.invalidPointerId;
        pressed?.UnregisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
        pressed?.UnregisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
        pressed = null;
    }

    private void ScrollTo(float offset)
    {
        float span = Mathf.Max(0f, Strip.horizontalScroller.highValue);
        Strip.scrollOffset = new Vector2(Mathf.Clamp(offset, 0f, span), 0f);
    }
}
