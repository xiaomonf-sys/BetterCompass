using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BetterCompass;

internal sealed class UiKit : IDisposable
{
    internal static readonly Color Frame = Rgb(0x17171B), Panel = Rgb(0x201F24), Row = Rgb(0x29282E),
        Field = Rgb(0x141419), Line = Rgb(0x494044), Bright = Rgb(0xF3E9D9), Muted = Rgb(0xC7B9AE),
        Brass = Rgb(0xE3B884), Accent = Rgb(0x71503D), Error = Rgb(0xF5B0A4), Green = Rgb(0xB5D3BD);
    internal readonly Font Font;

    internal UiKit()
    {
        Font = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft YaHei", "Microsoft YaHei UI", "DengXian", "SimHei", "Noto Sans CJK SC", "Arial" }, 24);
    }

    internal static Color Rgb(int v, float a = 1f) =>
        new Color((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f, a);

    internal static RectTransform Rect(Transform parent, string name)
    {
        var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        r.SetParent(parent, false);
        return r;
    }

    internal static void Place(RectTransform r, float x0, float y0, float x1, float y1,
        float left, float bottom, float right, float top)
    {
        r.anchorMin = new Vector2(x0, y0);
        r.anchorMax = new Vector2(x1, y1);
        r.offsetMin = new Vector2(left, bottom);
        r.offsetMax = new Vector2(right, top);
    }

    internal static void Fill(RectTransform r, float l = 0, float b = 0, float rr = 0, float t = 0) =>
        Place(r, 0, 0, 1, 1, l, b, -rr, -t);

    internal static Image Tint(RectTransform r, Color color, bool raycast = false)
    {
        var image = r.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    internal static RectTransform Inset(RectTransform outer, Color border, Color background, bool hit = false)
    {
        Tint(outer, border, hit);
        var inner = Rect(outer, "Surface");
        Fill(inner, 1, 1, 1, 1);
        Tint(inner, background);
        return inner;
    }

    internal Text Label(Transform parent, string value, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft,
        bool wrap = false, bool bold = false)
    {
        var r = Rect(parent, "Label");
        var t = r.gameObject.AddComponent<Text>();
        t.font = Font;
        t.fontSize = size;
        t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        t.text = value;
        t.color = color;
        t.alignment = align;
        t.supportRichText = false;
        t.raycastTarget = false;
        t.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.lineSpacing = 1.12f;
        return t;
    }

    internal Text Caption(Transform parent, string value, int size, Color color,
        TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
    {
        var label = Label(parent, value, size, color, align, wrap: true, bold: bold);
        Fill(label.rectTransform);
        return label;
    }

    internal (Button control, Text label) Action(Transform parent, string value, Action action, int size = 21,
        Color? bg = null, Color? ink = null)
    {
        var r = Rect(parent, value);
        var hit = Tint(r, bg ?? Row, true);
        var b = r.gameObject.AddComponent<Button>();
        Setup(b, hit, bg ?? Row);
        b.onClick.AddListener(() => action());
        var label = Caption(r, value, size, ink ?? Bright, TextAnchor.MiddleCenter);
        Fill(label.rectTransform, 6, 0, 6);
        return (b, label);
    }

    internal InputField TextField(Transform parent, string placeholder, int size, bool multiline = false)
    {
        var r = Rect(parent, "Input");
        var hit = Tint(r, Field, true);
        var area = Rect(r, "Text area");
        Fill(area, 12, 5, 12, 5);
        area.gameObject.AddComponent<RectMask2D>();
        var hint = Caption(area, placeholder, size, Muted);
        var value = Caption(area, "", size, Bright);
        var input = r.gameObject.AddComponent<InputField>();
        Setup(input, hit, Field, Navigation.Mode.None);
        input.textComponent = value;
        input.placeholder = hint;
        input.lineType = multiline ? InputField.LineType.MultiLineSubmit : InputField.LineType.SingleLine;
        input.customCaretColor = true;
        input.caretColor = Brass;
        input.selectionColor = Rgb(0x785944, 0.76f);
        return input;
    }

    internal static void Setup(Selectable control, Graphic graphic, Color background,
        Navigation.Mode navigation = Navigation.Mode.None)
    {
        control.targetGraphic = graphic;
        control.navigation = new Navigation { mode = navigation };
        control.transition = Selectable.Transition.ColorTint;
        control.colors = new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color(1.24f, 1.19f, 1.13f),
            selectedColor = control is Slider ? Color.white : new Color(1.18f, 1.15f, 1.12f),
            pressedColor = Rgb(0xC7AB94),
            disabledColor = Rgb(0x8F8A85),
            colorMultiplier = 1f,
            fadeDuration = 0.09f,
        };
    }

    internal static Slider Range(Transform parent, Action commit)
    {
        var root = Rect(parent, "Slider");
        Tint(root, Color.clear, true);
        var track = Rect(root, "Track");
        Place(track, 0, .5f, 1, .5f, 8, -4, -8, 4);
        Tint(track, Frame);
        var progress = Rect(track, "Progress");
        Fill(progress);
        Tint(progress, Accent);
        var span = Rect(root, "Handle span");
        Fill(span, 10, 0, 10);
        var handle = Rect(span, "Thumb");
        // Slider drives the thumb's anchors; center its visible face inside the hit area.
        Place(handle, 0, 0, 0, 1, -11, 0, 11, 0);
        var face = Rect(handle, "Thumb face");
        Place(face, 0, .5f, 1, .5f, 2, -13, -2, 13);
        var hit = Tint(face, Brass, true);
        var slider = root.gameObject.AddComponent<Slider>();
        Setup(slider, hit, Brass);
        slider.fillRect = progress;
        slider.handleRect = handle;
        slider.maxValue = 1;
        root.gameObject.AddComponent<SaveOnRelease>().Callback = commit;
        return slider;
    }

    internal static (MenuScroll view, RectTransform content) Scroll(Transform parent, string name, int spacing, float step)
    {
        var root = Rect(parent, name);
        Tint(root, Color.clear, true);
        var viewport = Rect(root, "Viewport");
        Fill(viewport, 0, 0, 17);
        viewport.gameObject.AddComponent<RectMask2D>();
        var content = Rect(viewport, "Content");
        Place(content, 0, 1, 1, 1, 0, 0, 0, 0);
        content.pivot = new Vector2(.5f, 1f);
        Stack(content, spacing);
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var rail = Rect(root, "Scrollbar");
        Place(rail, 1, 0, 1, 1, -8, 0, 0, 0);
        Tint(rail, Frame, true);
        var area = Rect(rail, "Thumb area");
        Fill(area);
        var thumb = Rect(area, "Thumb");
        Fill(thumb);
        var handle = Tint(thumb, Rgb(0x8D746A), true);
        var bar = rail.gameObject.AddComponent<Scrollbar>();
        Setup(bar, handle, Rgb(0x8D746A));
        bar.handleRect = thumb;
        bar.direction = Scrollbar.Direction.BottomToTop;

        var view = root.gameObject.AddComponent<MenuScroll>();
        view.viewport = viewport;
        view.content = content;
        view.horizontal = false;
        view.movementType = ScrollRect.MovementType.Clamped;
        view.WheelStep = step;
        view.verticalScrollbar = bar;
        view.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        rail.gameObject.AddComponent<PointerDownAction>().Callback = view.CancelWheel;
        return (view, content);
    }

    internal static VerticalLayoutGroup Stack(RectTransform rect, int spacing, RectOffset padding = null)
    {
        var layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = spacing;
        layout.padding = padding ?? new RectOffset();
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;
        return layout;
    }

    internal static void Height(RectTransform r, float height)
    {
        var layout = r.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = height;
        layout.preferredHeight = height;
    }

    public void Dispose()
    {
        if (Font) UnityEngine.Object.Destroy(Font);
    }

    private sealed class SaveOnRelease : MonoBehaviour, IPointerUpHandler
    {
        internal Action Callback;
        public void OnPointerUp(PointerEventData eventData) => Callback?.Invoke();
    }

    private sealed class PointerDownAction : MonoBehaviour, IPointerDownHandler
    {
        internal Action Callback;
        public void OnPointerDown(PointerEventData eventData) => Callback?.Invoke();
    }
}

// Mark the window and modal backdrop as real UI surfaces; BetterCompass checks these interfaces.
internal sealed class MenuPointerShield : MonoBehaviour, IPointerDownHandler, IScrollHandler
{
    public void OnPointerDown(PointerEventData eventData) { }
    public void OnScroll(PointerEventData eventData) { }
}

internal sealed class MenuScroll : ScrollRect
{
    internal float WheelStep;
    private bool wheeling;
    private float target, speed;

    private float MaxOffset => Mathf.Max(0, content.rect.height - viewport.rect.height);

    public override void OnScroll(PointerEventData eventData)
    {
        if (!IsActive() || Mathf.Approximately(eventData.scrollDelta.y, 0)) return;
        StopMovement();
        var y = content.anchoredPosition.y;
        // Reset the queue on direction changes; a quick correction shouldn't fight old momentum.
        float delta = -eventData.scrollDelta.y * WheelStep;
        if (!wheeling || (target - y) * delta < 0)
        {
            target = y;
            speed = 0;
        }
        target = Mathf.Clamp(target + delta, 0, MaxOffset);
        wheeling = true;
    }

    protected override void LateUpdate()
    {
        if (wheeling && Time.unscaledDeltaTime > 0)
        {
            var position = content.anchoredPosition;
            target = Mathf.Clamp(target, 0, MaxOffset);
            position.y = Mathf.SmoothDamp(position.y, target, ref speed, .075f,
                Mathf.Infinity, Time.unscaledDeltaTime);
            if (Mathf.Abs(position.y - target) < .5f)
            {
                position.y = target;
                CancelWheel();
            }
            SetContentAnchoredPosition(position);
        }
        base.LateUpdate();
    }

    public override void OnBeginDrag(PointerEventData eventData)
    {
        CancelWheel();
        base.OnBeginDrag(eventData);
    }

    protected override void OnDisable()
    {
        CancelWheel();
        base.OnDisable();
    }

    internal void CancelWheel()
    {
        wheeling = false;
        speed = 0;
        StopMovement();
    }

    internal void Top()
    {
        CancelWheel();
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        verticalNormalizedPosition = 1f;
    }
}
