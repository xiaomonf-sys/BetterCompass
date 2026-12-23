using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace BetterCompass;

internal sealed class VendorPinController : IDisposable
{
    private const float HoverScale = 1.28f;
    private const float ClickPulseScale = 1.12f;
    private const float HoverSpeed = 18f;
    private const float MinHitRadiusAt1080p = 18f;
    private const float HitBoundsPadding = 1.18f;

    private static readonly AccessTools.FieldRef<GameMap, bool> GameMapZoomed =
        AccessTools.FieldRefAccess<GameMap, bool>("isZoomed");
    private static readonly AccessTools.FieldRef<GameMap, InventoryMapManager> GameMapManager =
        AccessTools.FieldRefAccess<GameMap, InventoryMapManager>("mapManager");
    private static readonly AccessTools.FieldRef<InventoryMapManager, bool> ManagerZoomed =
        AccessTools.FieldRefAccess<InventoryMapManager, bool>("isZoomed");
    private static readonly AccessTools.FieldRef<InventoryMapManager, Camera> ManagerCamera =
        AccessTools.FieldRefAccess<InventoryMapManager, Camera>("mapCamera");

    private sealed class PinEntry
    {
        internal readonly string Id;
        internal readonly MapPin Pin;
        internal readonly Transform Transform;
        internal readonly SpriteRenderer Renderer;
        internal readonly Sprite OriginalSprite;
        internal readonly Vector3 BaseScale;
        internal float HoverFactor = 1f;
        internal bool Marked;

        internal PinEntry(string id, MapPin pin, SpriteRenderer renderer)
        {
            Id = id;
            Pin = pin;
            Transform = pin.transform;
            Renderer = renderer;
            OriginalSprite = renderer.sprite;
            BaseScale = Transform.localScale;
        }
    }

    private readonly string storePath;
    private readonly Dictionary<int, HashSet<string>> marksBySlot = new Dictionary<int, HashSet<string>>();
    private readonly Dictionary<Sprite, Sprite> grayscaleCache = new Dictionary<Sprite, Sprite>();
    private readonly List<Texture2D> createdTextures = new List<Texture2D>();
    private readonly List<PinEntry> pins = new List<PinEntry>();
    private readonly VendorShopPreview shopPreview;

    private GameMap trackedMap;
    private PinEntry previewPin;
    private int activeSlot = -1;
    private bool storeLoaded;

    internal VendorPinController(BepInEx.Logging.ManualLogSource log)
    {
        storePath = Path.Combine(Paths.ConfigPath, "BetterCompass.VendorMarks.txt");
        shopPreview = new VendorShopPreview(log);
    }

    internal bool Update(GameManager gm, GameMap map, KeyCode extraModifier, bool inventoryOpen,
        bool suppressInteraction = false)
    {
        if (!gm || !map)
        {
            ResetHoverAndCursor();
            return false;
        }

        EnsureLoaded();
        bool changed = false;

        if (trackedMap != map)
        {
            RebuildPins(map);
            changed = true;
        }

        int slot = gm.profileID;
        if (slot != activeSlot)
        {
            activeSlot = slot;
            ApplyMarksForSlot(slot);
            changed = true;
        }
        else
        {
            // Keep sprites consistent in case the game refreshed a renderer.
            for (int i = 0; i < pins.Count; i++)
                ApplySprite(pins[i]);
        }

        var manager = GameMapManager(map);
        bool onMapPane = inventoryOpen && manager && manager.isActiveAndEnabled;
        if (!onMapPane)
        {
            ResetHoverAndCursor();
            return changed;
        }

        bool altHeld = Application.isFocused && MapCursor.ModifierHeld(extraModifier);
        MapCursor.Set(CursorUser.Vendor, altHeld);

        bool mapZoomed = map.gameObject.activeInHierarchy && (GameMapZoomed(map) || ManagerZoomed(manager));
        if (!mapZoomed)
        {
            ClosePreview();
            ResetHoverScales(immediate: true);
            return changed;
        }

        var cam = ManagerCamera(manager);
        if (!cam || !cam.isActiveAndEnabled)
            cam = GameCameras.SilentInstance?.hudCamera;

        PinEntry hovered = null;
        bool pad = GamepadMapCursor.IsActive;
        if (pad && !GamepadMapCursor.WheelOpen && !suppressInteraction && cam)
        {
            for (int i = 0; i < pins.Count; i++)
            {
                var p = pins[i];
                if (p.Pin && p.Pin.gameObject.activeInHierarchy &&
                    MapScreenProjection.TryWorldToScreen(cam, p.Transform.position, out var ps))
                    GamepadMapCursor.OfferSnap(ps);
            }
        }
        if (!suppressInteraction && (pad || altHeld && MapCursor.Ready) && cam)
            hovered = FindHoveredPin(cam, pad ? GamepadMapCursor.Position : (Vector2)Input.mousePosition);

        bool inspect = hovered != null && GamepadMapCursor.ClaimInspect();
        if (GamepadMapCursor.InspectPressed && !inspect) ClosePreview();
        if (hovered != null && (inspect || Input.GetMouseButtonDown(0)))
        {
            if (previewPin == hovered)
            {
                ClosePreview();
            }
            else if (cam && MapScreenProjection.TryWorldToScreen(cam, hovered.Transform.position, out var pinScreen))
            {
                MapScreenProjection.TryGetDisplayRect(cam, out var mapRect);
                previewPin = hovered;
                shopPreview.ShowForVendor(hovered.Id, pinScreen, mapRect);
            }
            hovered.HoverFactor = ClickPulseScale;
        }

        if (hovered != null && Input.GetMouseButtonDown(1))
        {
            TogglePin(hovered, slot);
            hovered.HoverFactor = ClickPulseScale;
            changed = true;
        }

        if (previewPin != null)
        {
            if (!previewPin.Pin || !previewPin.Pin.gameObject.activeInHierarchy || !cam ||
                !MapScreenProjection.TryWorldToScreen(cam, previewPin.Transform.position, out var activePinScreen))
            {
                ClosePreview();
            }
            else
            {
                MapScreenProjection.TryGetDisplayRect(cam, out var mapRect);
                shopPreview.UpdatePosition(activePinScreen, mapRect);
            }
        }

        UpdateHoverScales(hovered, Time.unscaledDeltaTime);
        return changed;
    }

    internal void ResetHoverAndCursor()
    {
        ClosePreview();
        MapCursor.Set(CursorUser.Vendor, false);
        ResetHoverScales(immediate: true);
    }

    private void ClosePreview()
    {
        previewPin = null;
        shopPreview.Hide();
    }

    private void RebuildPins(GameMap map)
    {
        ResetHoverScales(immediate: true);
        pins.Clear();
        trackedMap = map;
        if (!map)
            return;

        var root = map.transform;
        var allPins = map.GetComponentsInChildren<MapPin>(true);
        for (int i = 0; i < allPins.Length; i++)
        {
            var pin = allPins[i];
            if (!pin || !IsVendorPin(pin, out var renderer))
                continue;
            string id = RelativePath(pin.transform, root);
            if (string.IsNullOrEmpty(id))
                continue;
            pins.Add(new PinEntry(id, pin, renderer));
        }

        if (activeSlot >= 0)
            ApplyMarksForSlot(activeSlot);
    }

    private static bool IsVendorPin(MapPin pin, out SpriteRenderer renderer)
    {
        renderer = pin.GetComponent<SpriteRenderer>();
        if (!renderer || !renderer.sprite)
            return false;
        string name = pin.gameObject.name;
        if (name.StartsWith("Shop Pin", StringComparison.OrdinalIgnoreCase) ||
            name.IndexOf("shop", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("vendor", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("merchant", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        string spriteName = renderer.sprite.name;
        return !string.IsNullOrEmpty(spriteName) &&
            (spriteName.IndexOf("shop", StringComparison.OrdinalIgnoreCase) >= 0 ||
             spriteName.IndexOf("vendor", StringComparison.OrdinalIgnoreCase) >= 0 ||
             spriteName.IndexOf("merchant", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static string RelativePath(Transform node, Transform root)
    {
        if (!node)
            return null;
        var parts = new List<string>();
        for (var t = node; t && t != root; t = t.parent)
            parts.Add(t.name);
        parts.Reverse();
        return string.Join("/", parts);
    }

    private void ApplyMarksForSlot(int slot)
    {
        marksBySlot.TryGetValue(slot, out var set);
        for (int i = 0; i < pins.Count; i++)
        {
            var entry = pins[i];
            entry.Marked = set != null && set.Contains(entry.Id);
            ApplySprite(entry);
        }
    }

    private void TogglePin(PinEntry entry, int slot)
    {
        if (!marksBySlot.TryGetValue(slot, out var set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            marksBySlot.Add(slot, set);
        }

        entry.Marked = !entry.Marked;
        if (entry.Marked)
            set.Add(entry.Id);
        else
            set.Remove(entry.Id);

        ApplySprite(entry);
        SaveStore();
    }

    private void ApplySprite(PinEntry entry)
    {
        if (!entry.Renderer || !entry.OriginalSprite)
            return;
        var target = entry.Marked ? GetGrayscaleSprite(entry.OriginalSprite) : entry.OriginalSprite;
        if (target && entry.Renderer.sprite != target)
            entry.Renderer.sprite = target;
    }

    private PinEntry FindHoveredPin(Camera cam, Vector2 mouseScreen)
    {
        float minRadius = MinHitRadiusAt1080p * Mathf.Max(0.5f, Screen.height / 1080f);
        PinEntry best = null;
        float bestDistSq = float.MaxValue;

        for (int i = 0; i < pins.Count; i++)
        {
            var entry = pins[i];
            if (!entry.Pin || !entry.Pin.gameObject.activeInHierarchy || !entry.Renderer || !entry.Renderer.enabled)
                continue;
            if (entry.Renderer.color.a <= 0.01f)
                continue;

            var bounds = entry.Renderer.bounds;
            if (!MapScreenProjection.TryWorldToScreen(cam, bounds.min, out var minS) ||
                !MapScreenProjection.TryWorldToScreen(cam, bounds.max, out var maxS))
                continue;

            var center = (minS + maxS) * 0.5f;
            float halfW = Mathf.Abs(maxS.x - minS.x) * 0.5f;
            float halfH = Mathf.Abs(maxS.y - minS.y) * 0.5f;
            // Normalize against current hover scale so edge hovering stays stable.
            float invHover = entry.HoverFactor > 0.01f ? 1f / entry.HoverFactor : 1f;
            float baseRadius = Mathf.Max(halfW, halfH) * invHover;
            float hitRadius = Mathf.Max(baseRadius * HitBoundsPadding, minRadius);

            float distSq = (mouseScreen - center).sqrMagnitude;
            if (distSq <= hitRadius * hitRadius && distSq < bestDistSq)
            {
                bestDistSq = distSq;
                best = entry;
            }
        }

        return best;
    }

    private void UpdateHoverScales(PinEntry hovered, float dt)
    {
        float blend = 1f - Mathf.Exp(-HoverSpeed * Mathf.Clamp(dt, 0f, 0.1f));
        for (int i = 0; i < pins.Count; i++)
        {
            var entry = pins[i];
            if (!entry.Transform)
                continue;
            float target = entry == hovered ? HoverScale : 1f;
            float next = Mathf.Abs(entry.HoverFactor - target) < 0.002f
                ? target
                : Mathf.Lerp(entry.HoverFactor, target, blend);
            if (entry.HoverFactor != next)
            {
                entry.HoverFactor = next;
                entry.Transform.localScale = entry.BaseScale * next;
            }
        }
    }

    private void ResetHoverScales(bool immediate)
    {
        for (int i = 0; i < pins.Count; i++)
        {
            var entry = pins[i];
            if (!entry.Transform)
                continue;
            if (immediate && entry.HoverFactor != 1f)
            {
                entry.HoverFactor = 1f;
                entry.Transform.localScale = entry.BaseScale;
            }
        }
    }

    private Sprite GetGrayscaleSprite(Sprite original)
    {
        if (!original)
            return null;
        if (grayscaleCache.TryGetValue(original, out var cached) && cached)
            return cached;

        var gray = CreateGrayscaleSprite(original);
        if (gray)
            grayscaleCache[original] = gray;
        return gray ? gray : original;
    }

    private Sprite CreateGrayscaleSprite(Sprite original)
    {
        var tex = original.texture;
        if (!tex)
            return null;

        var verts = original.vertices;
        var uvs = original.uv;
        var tris = original.triangles;
        if (verts == null || uvs == null || verts.Length == 0 || uvs.Length != verts.Length)
            return null;

        float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        for (int i = 0; i < uvs.Length; i++)
        {
            var uv = uvs[i];
            if (uv.x < minU) minU = uv.x;
            if (uv.x > maxU) maxU = uv.x;
            if (uv.y < minV) minV = uv.y;
            if (uv.y > maxV) maxV = uv.y;

            var v = verts[i];
            if (v.x < minX) minX = v.x;
            if (v.x > maxX) maxX = v.x;
            if (v.y < minY) minY = v.y;
            if (v.y > maxY) maxY = v.y;
        }

        float du = maxU - minU;
        float dv = maxV - minV;
        float dx = maxX - minX;
        float dy = maxY - minY;
        if (du <= 0.00001f || dv <= 0.00001f || dx <= 0.00001f || dy <= 0.00001f)
            return null;

        int bw = Mathf.Max(1, Mathf.RoundToInt(du * tex.width));
        int bh = Mathf.Max(1, Mathf.RoundToInt(dv * tex.height));

        var rt = RenderTexture.GetTemporary(bw, bh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var prev = RenderTexture.active;
        Texture2D srcCopy = null;
        try
        {
            Graphics.Blit(tex, rt, new Vector2(du, dv), new Vector2(minU, minV));
            RenderTexture.active = rt;
            srcCopy = new Texture2D(bw, bh, TextureFormat.RGBA32, false);
            srcCopy.ReadPixels(new Rect(0, 0, bw, bh), 0, 0);
            var srcPixels = srcCopy.GetPixels32();

            bool needsMeshRaster = original.packed &&
                (original.packingMode == SpritePackingMode.Tight || original.packingRotation != SpritePackingRotation.None);

            Texture2D grayTex;
            int outW, outH;
            if (!needsMeshRaster || tris == null || tris.Length < 3)
            {
                outW = bw;
                outH = bh;
                for (int i = 0; i < srcPixels.Length; i++)
                    srcPixels[i] = ToGrayscale(srcPixels[i]);
                srcCopy.name = $"{original.name}_Grayscale";
                srcCopy.filterMode = tex.filterMode;
                srcCopy.wrapMode = TextureWrapMode.Clamp;
                srcCopy.SetPixels32(srcPixels);
                srcCopy.Apply(false, true);
                grayTex = srcCopy;
                srcCopy = null;
            }
            else
            {
                float ppuGuess = original.pixelsPerUnit > 0f ? original.pixelsPerUnit : 100f;
                outW = Mathf.Max(1, Mathf.RoundToInt(dx * ppuGuess));
                outH = Mathf.Max(1, Mathf.RoundToInt(dy * ppuGuess));
                var dstPixels = new Color32[outW * outH];
                RasterizeGrayscaleMesh(verts, uvs, tris, minX, maxX, minY, maxY, minU, du, minV, dv,
                    srcPixels, bw, bh, dstPixels, outW, outH);

                grayTex = new Texture2D(outW, outH, TextureFormat.RGBA32, false)
                {
                    name = $"{original.name}_Grayscale",
                    filterMode = tex.filterMode,
                    wrapMode = TextureWrapMode.Clamp
                };
                grayTex.SetPixels32(dstPixels);
                grayTex.Apply(false, true);
            }

            createdTextures.Add(grayTex);
            var normalizedPivot = new Vector2(-minX / dx, -minY / dy);
            float ppu = outW / dx;
            var sprite = Sprite.Create(grayTex, new Rect(0, 0, outW, outH), normalizedPivot, ppu, 0,
                SpriteMeshType.FullRect);
            sprite.name = $"{original.name}_Grayscale";
            return sprite;
        }
        finally
        {
            if (srcCopy)
                UnityEngine.Object.Destroy(srcCopy);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    private static Color32 ToGrayscale(Color32 p)
    {
        if (p.a == 0)
            return p;
        byte lum = (byte)Mathf.Clamp(Mathf.RoundToInt(0.299f * p.r + 0.587f * p.g + 0.114f * p.b), 0, 255);
        return new Color32(lum, lum, lum, p.a);
    }

    private static void RasterizeGrayscaleMesh(
        Vector2[] verts, Vector2[] uvs, ushort[] tris,
        float minX, float maxX, float minY, float maxY,
        float minU, float du, float minV, float dv,
        Color32[] src, int srcW, int srcH,
        Color32[] dst, int dstW, int dstH)
    {
        float dx = maxX - minX;
        float dy = maxY - minY;
        for (int t = 0; t + 2 < tris.Length; t += 3)
        {
            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
            var p0 = new Vector2((verts[i0].x - minX) / dx * dstW, (verts[i0].y - minY) / dy * dstH);
            var p1 = new Vector2((verts[i1].x - minX) / dx * dstW, (verts[i1].y - minY) / dy * dstH);
            var p2 = new Vector2((verts[i2].x - minX) / dx * dstW, (verts[i2].y - minY) / dy * dstH);

            int xMin = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x))));
            int xMax = Mathf.Min(dstW - 1, Mathf.CeilToInt(Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x))));
            int yMin = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y))));
            int yMax = Mathf.Min(dstH - 1, Mathf.CeilToInt(Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y))));

            float denom = (p1.y - p2.y) * (p0.x - p2.x) + (p2.x - p1.x) * (p0.y - p2.y);
            if (Mathf.Abs(denom) < 1e-6f)
                continue;
            float invDenom = 1f / denom;

            var uv0 = uvs[i0];
            var uv1 = uvs[i1];
            var uv2 = uvs[i2];

            for (int y = yMin; y <= yMax; y++)
            {
                float py = y + 0.5f;
                int row = y * dstW;
                for (int x = xMin; x <= xMax; x++)
                {
                    float px = x + 0.5f;
                    float w0 = ((p1.y - p2.y) * (px - p2.x) + (p2.x - p1.x) * (py - p2.y)) * invDenom;
                    float w1 = ((p2.y - p0.y) * (px - p2.x) + (p0.x - p2.x) * (py - p2.y)) * invDenom;
                    float w2 = 1f - w0 - w1;
                    if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f)
                        continue;

                    float u = uv0.x * w0 + uv1.x * w1 + uv2.x * w2;
                    float v = uv0.y * w0 + uv1.y * w1 + uv2.y * w2;
                    int sx = Mathf.Clamp(Mathf.FloorToInt((u - minU) / du * srcW), 0, srcW - 1);
                    int sy = Mathf.Clamp(Mathf.FloorToInt((v - minV) / dv * srcH), 0, srcH - 1);
                    dst[row + x] = ToGrayscale(src[sy * srcW + sx]);
                }
            }
        }
    }

    private void EnsureLoaded()
    {
        if (storeLoaded)
            return;
        storeLoaded = true;
        marksBySlot.Clear();
        if (!File.Exists(storePath))
            return;
        try
        {
            foreach (var raw in File.ReadAllLines(storePath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                int sep = raw.IndexOf('|');
                if (sep <= 0 || sep >= raw.Length - 1)
                    continue;
                if (!int.TryParse(raw.Substring(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot))
                    continue;
                string id = raw.Substring(sep + 1).Trim();
                if (string.IsNullOrEmpty(id))
                    continue;
                if (!marksBySlot.TryGetValue(slot, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    marksBySlot.Add(slot, set);
                }
                set.Add(id);
            }
        }
        catch
        {
            // Ignore malformed file; next toggle will rewrite cleanly.
        }
    }

    private void SaveStore()
    {
        try
        {
            var dir = Path.GetDirectoryName(storePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var lines = new List<string>();
            foreach (var kv in marksBySlot)
                foreach (var id in kv.Value)
                    lines.Add(kv.Key.ToString(CultureInfo.InvariantCulture) + "|" + id);
            File.WriteAllLines(storePath, lines, Encoding.UTF8);
        }
        catch
        {
            // Keep runtime state intact even if config disk write fails.
        }
    }

    public void Dispose()
    {
        ResetHoverAndCursor();
        shopPreview.Dispose();
        for (int i = 0; i < pins.Count; i++)
        {
            var entry = pins[i];
            if (entry.Renderer && entry.OriginalSprite)
                entry.Renderer.sprite = entry.OriginalSprite;
        }
        pins.Clear();
        foreach (var sprite in grayscaleCache.Values)
            if (sprite)
                UnityEngine.Object.Destroy(sprite);
        grayscaleCache.Clear();
        for (int i = 0; i < createdTextures.Count; i++)
            if (createdTextures[i])
                UnityEngine.Object.Destroy(createdTextures[i]);
        createdTextures.Clear();
    }
}
