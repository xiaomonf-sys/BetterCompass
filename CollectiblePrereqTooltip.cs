using System;
using UnityEngine;
using UnityEngine.UI;

namespace BetterCompass;

internal sealed class CollectiblePrereqTooltip : IDisposable
{
    private static readonly Color BgCol = new Color(0.09f, 0.085f, 0.105f, 0.96f);
    private static readonly Color BorderRed = new Color(0.86f, 0.26f, 0.24f, 0.95f);
    private static readonly Color BorderGreen = new Color(0.24f, 0.78f, 0.42f, 0.95f);
    private static readonly Color BorderAmber = new Color(0.90f, 0.66f, 0.24f, 0.95f);
    private static readonly Color TextBright = new Color(0.96f, 0.93f, 0.87f, 1f);
    private static readonly Color TextMuted = new Color(0.80f, 0.77f, 0.72f, 1f);
    private static readonly Color StatusRed = new Color(0.96f, 0.42f, 0.38f, 1f);
    private static readonly Color StatusGreen = new Color(0.42f, 0.92f, 0.56f, 1f);
    private static readonly Color StatusAmber = new Color(0.98f, 0.76f, 0.34f, 1f);

    private const float PanelWidth = 404f;
    private const float PanelHeight = 128f;
    private const float CompactHeight = 42f;
    private const float PinGap = 24f;
    private const float EdgeMargin = 14f;

    private readonly GameObject host;
    private readonly Canvas canvas;
    private readonly RectTransform outerRect;
    private readonly Image borderImg;
    private readonly Text titleText;
    private readonly Text statusText;
    private readonly Text descText;
    private readonly Image divider;

    internal bool IsVisible => canvas && canvas.enabled;

    internal CollectiblePrereqTooltip()
    {
        var font = FindFont();

        host = new GameObject("BetterCompass_PrereqTooltip", typeof(RectTransform));
        UnityEngine.Object.DontDestroyOnLoad(host);
        canvas = host.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;
        canvas.enabled = false;

        outerRect = CreateRect(host.transform, "OuterBorder");
        outerRect.anchorMin = Vector2.zero;
        outerRect.anchorMax = Vector2.zero;
        outerRect.pivot = new Vector2(0f, 0.5f);
        outerRect.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        borderImg = outerRect.gameObject.AddComponent<Image>();
        borderImg.color = BorderRed;
        borderImg.raycastTarget = false;

        var inner = CreateRect(outerRect, "InnerBg");
        inner.anchorMin = Vector2.zero;
        inner.anchorMax = Vector2.one;
        inner.offsetMin = new Vector2(2f, 2f);
        inner.offsetMax = new Vector2(-2f, -2f);
        var bg = inner.gameObject.AddComponent<Image>();
        bg.color = BgCol;
        bg.raycastTarget = false;

        titleText = CreateText(inner, font, 17, TextBright, TextAnchor.MiddleLeft, bold: true);
        titleText.resizeTextForBestFit = true;
        titleText.resizeTextMinSize = 13;
        titleText.resizeTextMaxSize = 17;
        titleText.rectTransform.anchorMin = new Vector2(0f, 1f);
        titleText.rectTransform.anchorMax = new Vector2(1f, 1f);
        titleText.rectTransform.offsetMin = new Vector2(12f, -32f);
        titleText.rectTransform.offsetMax = new Vector2(-110f, -6f);

        statusText = CreateText(inner, font, 14, StatusRed, TextAnchor.MiddleRight, bold: true);
        statusText.rectTransform.anchorMin = new Vector2(1f, 1f);
        statusText.rectTransform.anchorMax = new Vector2(1f, 1f);
        statusText.rectTransform.offsetMin = new Vector2(-118f, -32f);
        statusText.rectTransform.offsetMax = new Vector2(-12f, -6f);

        var div = CreateRect(inner, "Divider");
        div.anchorMin = new Vector2(0f, 1f);
        div.anchorMax = new Vector2(1f, 1f);
        div.offsetMin = new Vector2(10f, -36f);
        div.offsetMax = new Vector2(-10f, -35f);
        divider = div.gameObject.AddComponent<Image>();
        divider.color = new Color(1f, 1f, 1f, 0.14f);
        divider.raycastTarget = false;

        descText = CreateText(inner, font, 14, TextMuted, TextAnchor.UpperLeft, bold: false);
        descText.rectTransform.anchorMin = new Vector2(0f, 0f);
        descText.rectTransform.anchorMax = new Vector2(1f, 1f);
        descText.rectTransform.offsetMin = new Vector2(12f, 10f);
        descText.rectTransform.offsetMax = new Vector2(-12f, -42f);
    }

    internal void Show(string itemTitle, bool met, bool isAbilityOnly, bool isNoteOnly, string prerequisiteDescription, Vector2 pinScreenPos, Rect mapRect)
    {
        titleText.text = itemTitle;
        bool compact = string.IsNullOrEmpty(prerequisiteDescription);
        outerRect.sizeDelta = new Vector2(PanelWidth, compact ? CompactHeight : PanelHeight);
        divider.enabled = !compact;
        descText.enabled = !compact;
        if (compact || isNoteOnly)
        {
            statusText.text = compact ? "● 可直接获取" : "● 获取提示";
            statusText.color = StatusGreen;
            borderImg.color = BorderGreen;
        }
        else if (isAbilityOnly)
        {
            statusText.text = met ? "● 能力已具备" : "● 需特殊能力";
            statusText.color = met ? StatusGreen : StatusAmber;
            borderImg.color = met ? BorderGreen : BorderAmber;
        }
        else
        {
            statusText.text = met ? "● 可获取" : "● 前置未满足";
            statusText.color = met ? StatusGreen : StatusRed;
            borderImg.color = met ? BorderGreen : BorderRed;
        }
        descText.text = prerequisiteDescription;

        UpdatePosition(pinScreenPos, mapRect);
        canvas.enabled = true;
    }

    internal void ShowGroup(System.Collections.Generic.IReadOnlyList<(string Title, bool Met, bool IsAbilityOnly, bool IsNoteOnly, string Desc)> items, Vector2 pinScreenPos, Rect mapRect)
    {
        if (items == null || items.Count == 0)
        {
            Hide();
            return;
        }
        if (items.Count == 1)
        {
            var single = items[0];
            Show(single.Title, single.Met, single.IsAbilityOnly, single.IsNoteOnly, single.Desc, pinScreenPos, mapRect);
            return;
        }

        bool anyBlocked = false;
        bool anyAbilityMissing = false;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (i > 0)
                sb.Append('\n');

            string badge;
            if (string.IsNullOrEmpty(it.Desc) || it.IsNoteOnly)
            {
                badge = string.IsNullOrEmpty(it.Desc) ? "<color=#6BEA8F>可直接获取</color>" : "<color=#6BEA8F>获取提示</color>";
            }
            else if (it.IsAbilityOnly)
            {
                if (!it.Met) anyAbilityMissing = true;
                badge = it.Met ? "<color=#6BEA8F>能力已具备</color>" : "<color=#FAC257>需特殊能力</color>";
            }
            else
            {
                if (!it.Met) anyBlocked = true;
                badge = it.Met ? "<color=#6BEA8F>可获取</color>" : "<color=#F56B61>前置未满足</color>";
            }

            sb.Append("<b>").Append(it.Title).Append("</b>　").Append(badge);
            if (!string.IsNullOrEmpty(it.Desc))
                sb.Append('\n').Append(it.Desc);
        }

        titleText.text = $"此处共有 {items.Count} 项";
        if (anyBlocked)
        {
            statusText.text = "● 部分未满足";
            statusText.color = StatusRed;
            borderImg.color = BorderRed;
        }
        else if (anyAbilityMissing)
        {
            statusText.text = "● 需特殊能力";
            statusText.color = StatusAmber;
            borderImg.color = BorderAmber;
        }
        else
        {
            statusText.text = "● 可获取";
            statusText.color = StatusGreen;
            borderImg.color = BorderGreen;
        }

        descText.text = sb.ToString();
        descText.supportRichText = true;
        divider.enabled = true;
        descText.enabled = true;

        int lines = 0;
        string body = sb.ToString();
        for (int i = 0; i < body.Length; i++)
            if (body[i] == '\n') lines++;
        float h = Mathf.Clamp(58f + (lines + 1) * 20f, PanelHeight, 320f);
        outerRect.sizeDelta = new Vector2(PanelWidth, h);

        UpdatePosition(pinScreenPos, mapRect);
        canvas.enabled = true;
    }

    internal void UpdatePosition(Vector2 pinScreenPos, Rect mapRect)
    {
        if (mapRect.width <= 1f || mapRect.height <= 1f)
            mapRect = new Rect(0f, 0f, Screen.width, Screen.height);

        float scale = Mathf.Clamp(Screen.height / 1080f, 0.7f, 2f);
        float w = PanelWidth * scale;
        float h = outerRect.sizeDelta.y * scale;
        outerRect.localScale = new Vector3(scale, scale, 1f);

        bool placeRight = pinScreenPos.x <= mapRect.center.x;
        float gap = PinGap * scale;
        float margin = EdgeMargin * scale;
        float x = placeRight ? pinScreenPos.x + gap : pinScreenPos.x - gap - w;
        x = Mathf.Clamp(x, margin, Mathf.Max(margin, Screen.width - w - margin));
        float y = Mathf.Clamp(pinScreenPos.y, h * 0.5f + margin, Mathf.Max(h * 0.5f + margin, Screen.height - h * 0.5f - margin));

        outerRect.anchoredPosition = new Vector2(x, y);
    }

    internal void Hide()
    {
        if (canvas)
            canvas.enabled = false;
    }

    public void Dispose()
    {
        if (host)
            UnityEngine.Object.Destroy(host);
    }

    private static RectTransform CreateRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    private static Text CreateText(Transform parent, Font font, int fontSize, Color color, TextAnchor align, bool bold)
    {
        var rt = CreateRect(parent, "Text");
        var txt = rt.gameObject.AddComponent<Text>();
        txt.font = font;
        txt.fontSize = fontSize;
        txt.color = color;
        txt.alignment = align;
        txt.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        txt.horizontalOverflow = HorizontalWrapMode.Wrap;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.raycastTarget = false;
        return txt;
    }

    private static Font FindFont()
    {
        try
        {
            var f = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial" }, 16);
            if (f)
                return f;
        }
        catch { }
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
    }
}
