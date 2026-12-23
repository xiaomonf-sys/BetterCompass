using System;

namespace BetterCompass;

internal sealed class GamepadMapCursorState
{
    private bool visible, deviceLast, rightDown, leftDown, pending, hasSnap;
    private float pressedAt, snapX, snapY;
    private bool claimed, rightAimed;

    internal void SetSnap(bool active, float x, float y)
    {
        hasSnap = active;
        snapX = x;
        snapY = y;
    }

    // Callers are ordered water, shop, collectible. Even a toggle-off owns the press.
    internal bool ClaimInspect()
    {
        if (!InspectPressed || claimed) return false;
        claimed = true;
        return true;
    }

    internal bool IsActive { get; private set; }
    internal float X { get; private set; }
    internal float Y { get; private set; }
    internal bool InspectPressed { get; private set; }
    internal bool MarkerPressed { get; private set; }
    internal bool MarkerInProgress => pending || WheelOpen;
    internal bool WheelOpen { get; private set; }
    internal bool Delete { get; private set; }
    internal int Sector { get; private set; } = -1;
    internal int Placement { get; private set; } = -1;

    internal void Update(bool open, bool device, bool mouseOrKey, float width, float height,
        float dt, float rx, float ry, bool r3, bool l3, bool leftPanning = false)
    {
        claimed = false;
        bool inspect = r3 && !rightDown;
        bool mark = l3 && !leftDown;
        rightDown = r3;
        leftDown = l3;
        float magnitude = MathF.Sqrt(rx * rx + ry * ry);
        bool moving = magnitude > .18f;
        bool opening = open && !visible;
        if (opening || leftPanning || WheelOpen || mark)
            rightAimed = hasSnap = false;
        if (opening)
        {
            X = width / 2;
            Y = height / 2;
        }
        // A stale last-controller flag must not undo mouse takeover on the next frame.
        IsActive = open && !mouseOrKey && (IsActive || moving || inspect || mark ||
            device && (!visible || !deviceLast));
        visible = open;
        deviceLast = device;
        if (!IsActive)
        {
            hasSnap = false;
            CancelMarker();
        }
        MarkerPressed = IsActive && mark;
        InspectPressed = IsActive && inspect && !pending && !WheelOpen && !mark;
        Delete = false;
        Placement = -1;
        if (!IsActive || opening || pending || WheelOpen || mark) return;
        if (moving)
        {
            rightAimed = !leftPanning;
            float norm = Math.Min(1f, (magnitude - .18f) / .82f);
            float curved = norm * (.35f + .65f * norm);
            float mult = hasSnap ? .78f : 1f;
            float speed = .38f * height * dt * curved * mult / magnitude;
            X = Clamp(X + rx * speed, width);
            Y = Clamp(Y + ry * speed, height);
        }
        else if (rightAimed && hasSnap)
        {
            float dx = snapX - X, dy = snapY - Y;
            float radius = 18f * Math.Clamp(height / 1080f, .7f, 2f);
            float distanceSq = dx * dx + dy * dy;
            if (distanceSq > radius * radius)
            {
                rightAimed = false;
                return;
            }
            if (distanceSq <= .25f)
            {
                rightAimed = false;
                X = Clamp(snapX, width);
                Y = Clamp(snapY, height);
            }
            else
            {
                float k = 1f - MathF.Exp(-8f * Math.Max(0f, dt));
                X = Clamp(X + dx * k, width);
                Y = Clamp(Y + dy * k, height);
            }
        }
        else rightAimed = false;
    }

    private static float Clamp(float value, float size)
    {
        float margin = Math.Min(18, size / 2);
        return Math.Max(margin, Math.Min(value, size - margin));
    }

    internal void CancelMarker()
    {
        rightAimed = hasSnap = false;
        pending = WheelOpen = false;
        Sector = -1;
    }

    // Resolve after projecting the current frame's markers, so taps target the marker under the press.
    internal void Marker(bool hovering, float now, float rx, float ry, float lx, float ly, int count)
    {
        if (MarkerPressed)
        {
            pressedAt = now;
            pending = hovering;
            WheelOpen = !hovering;
        }
        if (pending && now - pressedAt >= .25f)
        {
            pending = false;
            WheelOpen = true;
        }
        if (WheelOpen)
        {
            if (rx * rx + ry * ry < .25f * .25f) (rx, ry) = (lx, ly);
            Sector = Direction(rx, ry, .35f, count);
        }
        if (leftDown || (!pending && !WheelOpen)) return;
        Delete = pending;
        Placement = Sector;
        CancelMarker();
    }

    internal static int Direction(float x, float y, float deadzone, int count)
    {
        if (x * x + y * y < deadzone * deadzone || count <= 0) return -1;
        // Clockwise from twelve o'clock, with half a sector on either side of up.
        double turns = Math.Atan2(x, y) / (2 * Math.PI);
        return ((int)Math.Floor(turns * count + .5) + count) % count;
    }
}
