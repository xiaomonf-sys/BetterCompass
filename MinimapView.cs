using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace BetterCompass;

internal sealed class MinimapView
{
    private readonly Canvas canvas;
    private readonly CanvasGroup panelAlpha, zoomAlpha;
    private readonly RectTransform panel, viewport, content, cursor, cocoon, zoomBadge;
    private readonly RawImage questZone, questHalo, questPoint;
    private readonly FrameStroke shadow, rim, bezel;
    private readonly RectMask2D clip;
    private readonly CanvasRenderer rimTint;
    private readonly Text zoomText;
    private readonly MapInk portrait;
    private readonly List<MapInk> ink = new List<MapInk>();
    private readonly Dictionary<Sprite, SpriteArt> artwork = new Dictionary<Sprite, SpriteArt>();
    private MinimapMotion motion;
    private Vector2 panelSize;
    private Vector2 lastCenter;
    private float pixelScale, mapScale;
    private SpriteArt icon;
    private float snapUntil, zoomUntil;
    private int shownZoom;
    private static readonly Color32 RimColor = new Color32(166, 133, 105, 224);
    private static readonly Color32 DragRim = new Color32(229, 179, 111, 248);
    private static readonly Color32 SnapRim = new Color32(255, 211, 138, 255);

    internal MinimapView(Sprite deathIcon)
    {
        var root = RectNode(null, "Better Compass HUD");
        Object.DontDestroyOnLoad(root.gameObject);
        canvas = root.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 45;
        panel = RectNode(root, "Minimap");
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.zero;
        panelAlpha = FadeGroup(panel, 1);

        shadow = Stroke(panel, "Shadow edge", new Color32(0, 0, 0, 82));
        rim = Stroke(panel, "Warm metal rim", Color.white);
        rimTint = rim.canvasRenderer;
        rimTint.SetColor(RimColor);
        bezel = Stroke(panel, "Dark inner bevel", new Color32(22, 15, 18, 246));
        viewport = Box(panel, "Clipped map", new Color32(30, 22, 25, 235));
        clip = viewport.gameObject.AddComponent<RectMask2D>();
        content = RectNode(viewport, "Map artwork");
        content.sizeDelta = Vector2.zero;

        questZone = OverlayImage(viewport, "Quest zone");
        questHalo = OverlayImage(viewport, "Quest halo");
        questPoint = OverlayImage(viewport, "Quest point");

        cocoon = Box(viewport, "Death cocoon", Color.white);
        cocoon.pivot = new Vector2(0.5f, 1f / 35);
        cocoon.sizeDelta = new Vector2(24, 35);
        cocoon.GetComponent<Image>().sprite = deathIcon;
        cocoon.gameObject.SetActive(false);
        cursor = RectNode(viewport, "Current character");
        portrait = Graphic(cursor);
        cursor.gameObject.SetActive(false);

        zoomBadge = Box(panel, "Zoom feedback", new Color32(22, 15, 18, 226));
        zoomBadge.anchorMin = zoomBadge.anchorMax = zoomBadge.pivot = new Vector2(1, 0);
        zoomAlpha = FadeGroup(zoomBadge, 0);
        var label = RectNode(zoomBadge, "Percentage");
        label.anchorMin = Vector2.zero;
        label.anchorMax = Vector2.one;
        label.sizeDelta = Vector2.zero;
        zoomText = label.gameObject.AddComponent<Text>();
        zoomText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        zoomText.fontStyle = FontStyle.Bold;
        zoomText.alignment = TextAnchor.MiddleCenter;
        zoomText.color = new Color32(255, 226, 177, 255);
        zoomText.raycastTarget = false;
        SetVisible(false);
    }

    internal void SetVisible(bool value)
    {
        if (canvas.enabled == value)
            return;
        // Disable the canvas, not its GameObjects: the pooled UI geometry stays intact.
        canvas.enabled = value;
        clip.enabled = value;
        if (!value)
        {
            motion = default;
            snapUntil = zoomUntil = 0;
            zoomAlpha.alpha = 0;
        }
    }

    internal void Frame(Rect rect, float scale, int opacity)
    {
        float alpha = opacity / 100f;
        if (panelAlpha.alpha != alpha)
            panelAlpha.alpha = alpha;
        Move(panel, rect.position);
        if (panelSize.Equals(rect.size) && pixelScale == scale)
            return;

        panelSize = rect.size;
        pixelScale = scale;
        panel.sizeDelta = panelSize;
        shadow.Size(panelSize + Vector2.one * (3 * scale), 1.5f * scale);
        rim.Size(panelSize, 1.3f * scale);
        bezel.Size(panelSize - Vector2.one * (2.6f * scale), 2.2f * scale);
        viewport.sizeDelta = panelSize - Vector2.one * (7 * scale);
        cursor.localScale = cocoon.localScale = new Vector3(scale, scale, 1);
        zoomBadge.anchoredPosition = new Vector2(-9, 9) * scale;
        zoomBadge.sizeDelta = new Vector2(52, 23) * scale;
        zoomText.fontSize = Mathf.Max(1, Mathf.RoundToInt(13 * scale));
    }

    internal void Follow(Vector2 position, Vector2? cocoonPosition, int zoom, float deltaTime, bool snap)
    {
        float scale = 27 * pixelScale * (zoom / 100f);
        if (mapScale != scale)
        {
            mapScale = scale;
            content.localScale = new Vector3(mapScale, mapScale, 1);
        }
        var center = motion.Step(position, mapScale, deltaTime, snap);
        lastCenter = center;
        Move(content, -center * mapScale);
        Move(cursor, (position - center) * mapScale);
        if (cocoonPosition.HasValue)
            Move(cocoon, (cocoonPosition.Value - center) * mapScale);
        if (cocoon.gameObject.activeSelf != cocoonPosition.HasValue)
            cocoon.gameObject.SetActive(cocoonPosition.HasValue);
    }

    internal RectTransform OverlayParent => viewport;
    internal Vector2 OverlayCenter => lastCenter;
    internal float OverlayScale => mapScale;

    internal void SetQuestMarker(
        Vector2? mapPos, bool isZone, float zoneRadiusUnits,
        Texture2D pointTex, Texture2D haloTex, Texture2D zoneTex, float now)
    {
        if (!mapPos.HasValue || mapScale <= 0.001f)
        {
            if (questZone.gameObject.activeSelf) questZone.gameObject.SetActive(false);
            if (questHalo.gameObject.activeSelf) questHalo.gameObject.SetActive(false);
            if (questPoint.gameObject.activeSelf) questPoint.gameObject.SetActive(false);
            return;
        }

        var offset = (mapPos.Value - lastCenter) * mapScale;
        float pulse = 0.5f + 0.5f * Mathf.Sin(now * 5.2f);
        if (isZone)
        {
            if (questHalo.gameObject.activeSelf) questHalo.gameObject.SetActive(false);
            if (questPoint.gameObject.activeSelf) questPoint.gameObject.SetActive(false);
            if (questZone.texture != zoneTex) questZone.texture = zoneTex;
            float diameter = Mathf.Max(34f * pixelScale, zoneRadiusUnits * 2f * mapScale);
            questZone.rectTransform.sizeDelta = new Vector2(diameter, diameter);
            Move(questZone.rectTransform, offset);
            questZone.color = new Color(1f, 1f, 1f, 0.85f + 0.15f * pulse);
            if (!questZone.gameObject.activeSelf) questZone.gameObject.SetActive(true);
        }
        else
        {
            if (questZone.gameObject.activeSelf) questZone.gameObject.SetActive(false);
            if (questHalo.texture != haloTex) questHalo.texture = haloTex;
            if (questPoint.texture != pointTex) questPoint.texture = pointTex;
            float haloSize = (36f + 10f * pulse) * pixelScale;
            float pointSize = 24f * pixelScale;
            questHalo.rectTransform.sizeDelta = new Vector2(haloSize, haloSize);
            questPoint.rectTransform.sizeDelta = new Vector2(pointSize, pointSize);
            Move(questHalo.rectTransform, offset);
            Move(questPoint.rectTransform, offset);
            questHalo.color = new Color(1f, 1f, 1f, 0.35f + 0.65f * pulse);
            questPoint.color = Color.white;
            if (!questHalo.gameObject.activeSelf) questHalo.gameObject.SetActive(true);
            if (!questPoint.gameObject.activeSelf) questPoint.gameObject.SetActive(true);
        }
    }

    internal void Feedback(DragFeedback drag, int zoom, bool zoomChanged, float now)
    {
        if (drag == DragFeedback.SnappedDrop)
            snapUntil = now + 0.4f;
        float flash = snapUntil > 0 ? Mathf.Clamp01((snapUntil - now) / 0.26f) : 0;
        Color tint = drag is DragFeedback.Snapped or DragFeedback.SnappedDrop ? SnapRim
            : drag == DragFeedback.Dragging ? DragRim : Color.Lerp(RimColor, SnapRim, flash);
        if (!rimTint.GetColor().Equals(tint))
            rimTint.SetColor(tint);

        const float fade = 0.2f;
        if (zoomChanged)
        {
            zoomUntil = now + 0.8f + fade;
            if (shownZoom != zoom)
            {
                shownZoom = zoom;
                zoomText.text = zoom.ToString(CultureInfo.InvariantCulture) + "%";
            }
        }
        float alpha = zoomUntil > 0 ? Mathf.Clamp01((zoomUntil - now) / fade) : 0;
        if (zoomAlpha.alpha != alpha)
            zoomAlpha.alpha = alpha;
    }

    internal void SetPortrait(SpriteArt art)
    {
        if (icon == art)
            return;
        icon = art;
        if (art == null)
        {
            cursor.gameObject.SetActive(false);
            return;
        }

        var bounds = art.Bounds;
        float fit = 27 / Mathf.Max(bounds.size.x, bounds.size.y);
        var matrix = Matrix4x4.TRS(-bounds.center * fit, Quaternion.identity, new Vector3(fit, fit, 1));
        portrait.Bind(art, matrix, Color.white);
        cursor.gameObject.SetActive(true);
    }

    internal void Draw(List<MapSprite> sprites)
    {
        for (int i = 0; i < sprites.Count; i++)
        {
            if (i == ink.Count)
                ink.Add(Graphic(content));
            var entry = sprites[i];
            if (!artwork.TryGetValue(entry.Sprite, out var art))
            {
                art = new SpriteArt(entry.Sprite);
                artwork.Add(entry.Sprite, art);
            }
            var graphic = ink[i];
            graphic.Bind(art, entry.Matrix, entry.Color);
            if (!graphic.gameObject.activeSelf)
                graphic.gameObject.SetActive(true);
        }
        for (int i = sprites.Count; i < ink.Count; i++)
            if (ink[i].gameObject.activeSelf)
                ink[i].gameObject.SetActive(false);
    }

    private static void Move(RectTransform node, Vector2 position)
    {
        if (!node.anchoredPosition.Equals(position))
            node.anchoredPosition = position;
    }

    private static RectTransform RectNode(Transform parent, string name)
    {
        var node = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)node.transform;
        if (parent)
            rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * 0.5f;
        rect.anchoredPosition = Vector2.zero;
        return rect;
    }

    private static RectTransform Box(Transform parent, string name, Color color)
    {
        var rect = RectNode(parent, name);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }

    private static CanvasGroup FadeGroup(RectTransform rect, float alpha)
    {
        var group = rect.gameObject.AddComponent<CanvasGroup>();
        group.alpha = alpha;
        group.interactable = false;
        group.blocksRaycasts = false;
        return group;
    }

    private static FrameStroke Stroke(Transform parent, string name, Color color)
    {
        var stroke = RectNode(parent, name).gameObject.AddComponent<FrameStroke>();
        stroke.color = color;
        stroke.raycastTarget = false;
        return stroke;
    }

    private static RawImage OverlayImage(Transform parent, string name)
    {
        var img = RectNode(parent, name).gameObject.AddComponent<RawImage>();
        img.raycastTarget = false;
        img.gameObject.SetActive(false);
        return img;
    }

    private static MapInk Graphic(Transform parent)
    {
        var graphic = RectNode(parent, "Sprite").gameObject.AddComponent<MapInk>();
        graphic.raycastTarget = false;
        return graphic;
    }

    internal void Dispose() => Object.Destroy(canvas.gameObject);
}

// Hollow bands leave only one background fill over the playfield, even at low opacity.
internal sealed class FrameStroke : MaskableGraphic
{
    private float width;

    internal void Size(Vector2 size, float thickness)
    {
        rectTransform.sizeDelta = size;
        if (width != thickness)
        {
            width = thickness;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var r = rectTransform.rect;
        var tint = (Color32)color;
        mesh.AddVert(new Vector2(r.xMin, r.yMin), tint, Vector2.zero);
        mesh.AddVert(new Vector2(r.xMin, r.yMax), tint, Vector2.zero);
        mesh.AddVert(new Vector2(r.xMax, r.yMax), tint, Vector2.zero);
        mesh.AddVert(new Vector2(r.xMax, r.yMin), tint, Vector2.zero);
        mesh.AddVert(new Vector2(r.xMin + width, r.yMin + width), tint, Vector2.zero);
        mesh.AddVert(new Vector2(r.xMin + width, r.yMax - width), tint, Vector2.zero);
        mesh.AddVert(new Vector2(r.xMax - width, r.yMax - width), tint, Vector2.zero);
        mesh.AddVert(new Vector2(r.xMax - width, r.yMin + width), tint, Vector2.zero);
        for (int i = 0; i < 4; i++)
        {
            int next = (i + 1) % 4;
            mesh.AddTriangle(i, next, next + 4);
            mesh.AddTriangle(i, next + 4, i + 4);
        }
    }
}

// Use the exact sprite mesh/atlas UVs; moving a sprite does not change its local mesh.
internal sealed class MapInk : MaskableGraphic
{
    private SpriteArt artwork;
    private Vector2 horizontal, vertical, origin;

    public override Texture mainTexture => artwork?.Texture ?? base.mainTexture;

    internal void Bind(SpriteArt art, Matrix4x4 matrix, Color tint)
    {
        var x = new Vector2(matrix.m00, matrix.m10);
        var y = new Vector2(matrix.m01, matrix.m11);
        if (artwork != art || !horizontal.Equals(x) || !vertical.Equals(y))
        {
            if (artwork?.Texture != art.Texture || artwork?.AlphaTexture != art.AlphaTexture)
                SetMaterialDirty();
            artwork = art;
            horizontal = x;
            vertical = y;
            Vector2 min = Vector2.one * float.MaxValue, max = -min;
            foreach (var v in art.Vertices)
            {
                var point = TransformVertex(v);
                min = Vector2.Min(point, min);
                max = Vector2.Max(point, max);
            }
            origin = (min + max) * 0.5f;
            rectTransform.sizeDelta = max - min;
            SetVerticesDirty();
        }
        if (!color.Equals(tint))
            color = tint;
        var at = new Vector2(matrix.m03, matrix.m13) + origin;
        if (!rectTransform.anchoredPosition.Equals(at))
            rectTransform.anchoredPosition = at;
    }

    private Vector2 TransformVertex(Vector2 point) => horizontal * point.x + vertical * point.y;

    // Unlike a normal Image, this mesh neither stretches nor tessellates to fill its rect.
    protected override void OnRectTransformDimensionsChange() { }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        if (artwork == null)
            return;
        var tint = (Color32)color;
        var vertices = artwork.Vertices;
        var uv = artwork.UV;
        var indices = artwork.Triangles;
        for (int i = 0; i < vertices.Length; i++)
            mesh.AddVert(TransformVertex(vertices[i]) - origin, tint, uv[i]);
        for (int i = 0; i < indices.Length; i += 3)
            mesh.AddTriangle(indices[i], indices[i + 1], indices[i + 2]);
    }

    protected override void UpdateMaterial()
    {
        base.UpdateMaterial();
        canvasRenderer.SetAlphaTexture(artwork?.AlphaTexture);
    }
}
