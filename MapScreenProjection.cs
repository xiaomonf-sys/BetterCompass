using HarmonyLib;
using UnityEngine;

namespace BetterCompass;

internal static class MapScreenProjection
{
    private static readonly AccessTools.FieldRef<CameraRenderToMesh, Camera> SourceCamera =
        AccessTools.FieldRefAccess<CameraRenderToMesh, Camera>("sourceCamera");
    private static readonly AccessTools.FieldRef<CameraRenderToMesh, MeshRenderer> TargetMesh =
        AccessTools.FieldRefAccess<CameraRenderToMesh, MeshRenderer>("meshRenderer");

    internal static bool TryGetDisplayRect(Camera mapCam, out Rect screenRect)
    {
        if (mapCam && mapCam.TryGetComponent<CameraRenderToMesh>(out var rtm))
        {
            var srcCam = SourceCamera(rtm);
            var mesh = TargetMesh(rtm);
            if (srcCam && mesh && mesh.gameObject.activeInHierarchy)
            {
                var b = mesh.bounds;
                var minS = srcCam.WorldToScreenPoint(b.min);
                var maxS = srcCam.WorldToScreenPoint(b.max);
                float xMin = Mathf.Min(minS.x, maxS.x);
                float yMin = Mathf.Min(minS.y, maxS.y);
                float w = Mathf.Abs(maxS.x - minS.x);
                float h = Mathf.Abs(maxS.y - minS.y);
                if (w > 1f && h > 1f)
                {
                    screenRect = new Rect(xMin, yMin, w, h);
                    return true;
                }
            }
        }
        if (mapCam)
        {
            screenRect = mapCam.pixelRect;
            if (screenRect.width > 1f && screenRect.height > 1f)
                return true;
        }
        screenRect = new Rect(0f, 0f, Screen.width, Screen.height);
        return false;
    }

    internal static bool TryWorldToScreen(Camera mapCam, Vector3 worldPos, out Vector2 screenPos)
    {
        screenPos = default;
        if (!mapCam)
            return false;
        TryGetDisplayRect(mapCam, out var rect);
        return TryWorldToScreen(mapCam, worldPos, rect, out screenPos);
    }

    internal static bool TryWorldToScreen(Camera mapCam, Vector3 worldPos, Rect rect, out Vector2 screenPos)
    {
        screenPos = default;
        Vector3 vp = mapCam.WorldToViewportPoint(worldPos);
        if (vp.z < 0f) return false;
        screenPos = new Vector2(rect.x + vp.x * rect.width, rect.y + vp.y * rect.height);
        return true;
    }

    internal static bool TryScreenToWorldOnPlane(Camera mapCam, Vector2 screenPos, Transform planeTransform, out Vector3 worldPos)
    {
        worldPos = default;
        if (!mapCam || !planeTransform)
            return false;
        TryGetDisplayRect(mapCam, out var rect);
        if (rect.width <= 1f || rect.height <= 1f)
            return false;
        float vx = (screenPos.x - rect.x) / rect.width;
        float vy = (screenPos.y - rect.y) / rect.height;
        float depth = Vector3.Dot(planeTransform.position - mapCam.transform.position, mapCam.transform.forward);
        if (mapCam.orthographic)
            depth = Mathf.Abs(depth);
        else if (depth <= 0.01f)
            depth = Mathf.Abs(planeTransform.position.z - mapCam.transform.position.z);
        worldPos = mapCam.ViewportToWorldPoint(new Vector3(vx, vy, depth));
        return !float.IsNaN(worldPos.x) && !float.IsNaN(worldPos.y) && !float.IsInfinity(worldPos.x) && !float.IsInfinity(worldPos.y);
    }
}
