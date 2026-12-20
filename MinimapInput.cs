using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BetterCompass;

internal enum DragFeedback { None, Dragging, Snapped, SnappedDrop }

internal sealed class MinimapInput
{
    private readonly List<RaycastResult> hits = new List<RaycastResult>();
    private EventSystem pointerOwner;
    private PointerEventData pointerEvent;
    private bool dragging, moved;
    private Vector2 grabOffset, pressPosition;

    internal Rect Update(IMinimapSettings settings, PanelPlacement placement, out DragFeedback feedback, bool preview = false)
    {
        var rect = placement.FromSettings(settings.X, settings.Y);
        feedback = DragFeedback.None;
        if (preview || !Application.isFocused)
        {
            Cancel();
            return rect;
        }

        // An in-game menu can own the cursor while the game is frozen (e.g. ModMenu preview).
        bool gameplayInput = Time.timeScale > 0;
        bool modifier = gameplayInput && Held(settings.DragModifier);
        if (gameplayInput)
        {
            MapCursor.Set(CursorUser.Minimap, dragging || modifier);
            settings.StepZoom((Pressed(settings.ZoomIn) ? 1 : 0) - (Pressed(settings.ZoomOut) ? 1 : 0));
        }
        else if (EventSystem.current && EventSystem.current.currentInputModule is { } module &&
                 module.isActiveAndEnabled && module.GetType().FullName == "ModMenu.ModMenuPointerModule" &&
                 Cursor.visible && Cursor.lockState == CursorLockMode.None)
        {
            // ModMenu already showed the pointer and suspended InputHandler. Don't restore
            // a pre-Alt gameplay lock over its preview when the minimap stops polling Alt.
            MapCursor.Set(CursorUser.Minimap, true);
        }

        var mouse = (Vector2)Input.mousePosition;
        bool pointer = MapCursor.Ready;
        float wheel = Input.mouseScrollDelta.y;
        bool press = Input.GetMouseButtonDown(0);
        var hitRect = dragging ? placement.At(mouse - grabOffset, out _) : rect;
        if (pointer && (press || wheel != 0) && hitRect.Contains(mouse) && !OverMenuControl(mouse))
        {
            if (wheel != 0)
                settings.StepZoom(wheel > 0 ? 1 : -1);
            if (press && !dragging)
            {
                dragging = true;
                moved = false;
                pressPosition = mouse;
                grabOffset = mouse - rect.position;
            }
        }

        if (!dragging)
            return rect;
        if (!pointer)
        {
            Cancel();
            return rect;
        }

        moved |= mouse != pressPosition;
        rect = placement.At(mouse - grabOffset, out bool snapped);
        if (Input.GetMouseButton(0))
        {
            feedback = snapped && moved ? DragFeedback.Snapped : DragFeedback.Dragging;
            return rect;
        }

        dragging = false;
        if (moved)
        {
            settings.SavePosition(placement.ToSettings(rect, settings.X, settings.Y));
            rect = placement.FromSettings(settings.X, settings.Y);
            if (snapped)
                feedback = DragFeedback.SnappedDrop;
        }
        if (gameplayInput && !modifier)
            MapCursor.Set(CursorUser.Minimap, false);
        return rect;
    }

    // The HUD never registers a raycaster. Only yield if a real menu control is under the mouse;
    // a dimmer or the empty parts of a translucent preview do not consume the minimap gesture.
    private bool OverMenuControl(Vector2 mouse)
    {
        var events = EventSystem.current;
        if (!events || !events.isActiveAndEnabled)
            return false;
        if (pointerOwner != events)
        {
            pointerOwner = events;
            pointerEvent = new PointerEventData(events);
        }
        pointerEvent.Reset();
        pointerEvent.position = mouse;
        events.RaycastAll(pointerEvent, hits);
        var top = hits.Count > 0 ? hits[0].gameObject : null;
        hits.Clear();
        return top && (ExecuteEvents.GetEventHandler<IPointerDownHandler>(top) ||
            ExecuteEvents.GetEventHandler<IPointerClickHandler>(top) ||
            ExecuteEvents.GetEventHandler<IScrollHandler>(top));
    }

    internal void Cancel()
    {
        dragging = false;
        MapCursor.Set(CursorUser.Minimap, false);
    }

    private static bool Held(KeyCode key) => key != KeyCode.None && Input.GetKey(key);
    private static bool Pressed(KeyCode key) => key != KeyCode.None && Input.GetKeyDown(key);
}
