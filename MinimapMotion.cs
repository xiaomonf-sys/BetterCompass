using UnityEngine;

namespace BetterCompass;

internal struct MinimapMotion
{
    private bool initialized;
    private Vector2 center;

    internal Vector2 Step(Vector2 target, float pixelsPerUnit, float deltaTime, bool snap)
    {
        if (snap || !initialized)
        {
            initialized = true;
            return center = target;
        }

        var delta = target - center;
        // Ignore subpixel drift at rest; use the same response time at any frame rate.
        if (delta.sqrMagnitude * pixelsPerUnit * pixelsPerUnit > 0.25f * 0.25f)
            center += delta * (1 - Mathf.Exp(-20f * deltaTime));
        return center;
    }
}
