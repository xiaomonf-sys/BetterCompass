using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static BetterCompass.UiKit;

namespace BetterCompass;

internal sealed class CompassMenuView : IDisposable
{
    private static readonly Color Dim = Rgb(0x080709, .64f);
    private static readonly Color PreviewDim = Rgb(0x080709, .025f);
    private readonly UiKit ui;
    private readonly CompassEdits edits;
    private readonly Settings settings;
    private readonly Settings.MenuItem[] items;
    private readonly RectTransform root, window, detailPanel, detailBody;
    private readonly Image dimmer, badgeSurface;
    private readonly Text badge, footer, previewCaption;
    private readonly InputField configSearch;
    private readonly Button previewButton, clearConfigSearch;
    private readonly MenuScroll detailScroll;
    private readonly List<(RectTransform heading, List<SettingRow> rows)> groups = new();
    private readonly RectTransform noMatches;
    private RectTransform prompt;
    private KeyCode footerKey;
    private float noticeUntil, nextRefresh;
    private bool preview;
    private Rect windowRect;
    private ConfigEntryBase capture;
    private int captureFrame;
    internal static readonly KeyCode[] Keys = Enum.GetValues(typeof(KeyCode)).Cast<KeyCode>()
        .Where(k => (k > KeyCode.None && k < KeyCode.Mouse0) || k is >= KeyCode.F16 and <= KeyCode.F24)
        .Distinct().ToArray();

    internal bool Listening => capture != null;
    internal bool HasPrompt => prompt;
    internal bool Preview => preview && !prompt;

    private sealed class SettingRow(RectTransform rect, string searchText, Action repaint, Settings.MenuItem item)
    {
        internal readonly RectTransform Rect = rect;
        internal readonly string SearchText = searchText;
        internal readonly Action Repaint = repaint;
        internal readonly Settings.MenuItem Item = item;
    }

    internal CompassMenuView(RectTransform parent, UiKit ui, Settings settings, Action close, Action<string> error)
    {
        this.ui = ui;
        this.settings = settings;
        items = settings.MenuItems();
        edits = new CompassEdits(error, Notify, () => Time.unscaledTime);
        root = Rect(parent, "模组菜单");
        root.gameObject.SetActive(false);
        Fill(root);
        var scrim = Rect(root, "Background");
        Fill(scrim);
        dimmer = Tint(scrim, Dim, true);
        scrim.gameObject.AddComponent<MenuPointerShield>();

        window = Rect(root, "Window border");
        window.gameObject.AddComponent<MenuPointerShield>();
        var frame = Inset(window, Rgb(0x85695B), Frame, hit: true);

        var brand = Rect(frame, "Diamond");
        Place(brand, 0, 1, 0, 1, 36, -61, 59, -38);
        brand.localRotation = Quaternion.Euler(0, 0, 45);
        Tint(brand, Brass);
        var diamondCenter = Rect(brand, "Diamond inset");
        Fill(diamondCenter, 3, 3, 3, 3);
        Tint(diamondCenter, Frame);
        Put(frame, "MOD MENU", 16, Brass, 80, -38, 285, -17, bold: true);
        Put(frame, CompassMenu.Title, 34, Bright, 78, -80, 321, -38, bold: true);

        (previewButton, previewCaption) = ui.Action(frame, "", TogglePreview, 20, Rgb(0x3D302A), Brass);
        Place((RectTransform)previewButton.transform, 1, 1, 1, 1, -343, -72, -164, -27);
        var (dismiss, _) = ui.Action(frame, "关闭 / Esc", close, 20);
        Place((RectTransform)dismiss.transform, 1, 1, 1, 1, -151, -72, -22, -27);

        Rule(frame, 20, 20, -91);
        Rule(frame, 20, 20, 48, fromBottom: true);

        detailPanel = Rect(frame, "模组详情");
        Tint(detailPanel, Panel);
        var detailIcon = Rect(detailPanel, "详情图标");
        Place(detailIcon, 0, 1, 0, 1, 18, -71, 74, -15);
        var detailName = ui.Label(detailPanel, "", 29, Bright, wrap: true, bold: true);
        Place(detailName.rectTransform, 0, 1, 1, 1, 86, -49, -18, -10);
        var detailSub = ui.Label(detailPanel, "", 17, Brass, wrap: true);
        Place(detailSub.rectTransform, 0, 1, 1, 1, 87, -74, -18, -48);
        (var folderButton, _) = ui.Action(detailPanel, "配置文件夹", OpenSelectedPath, 17);
        Place((RectTransform)folderButton.transform, 0, 1, 0, 1, 18, -115, 146, -81);
        (var resetAllButton, _) = ui.Action(detailPanel, "恢复全部默认", ConfirmReset, 18, Rgb(0x482F2D), Error);
        Place((RectTransform)resetAllButton.transform, 1, 1, 1, 1, -145, -115, -16, -81);

        configSearch = ui.TextField(detailPanel, "筛选配置：名称、键名或说明", 19);
        Place((RectTransform)configSearch.transform, 0, 1, 1, 1, 18, -167, -198, -125);
        configSearch.onValueChanged.AddListener(_ => FilterSettings());
        (clearConfigSearch, _) = ui.Action(detailPanel, "×", () =>
        {
            configSearch.SetTextWithoutNotify("");
            FilterSettings();
            configSearch.ActivateInputField();
        }, 23);
        Place((RectTransform)clearConfigSearch.transform, 1, 1, 1, 1, -197, -167, -157, -125);

        var badgeArea = Rect(detailPanel, "已修改配置统计");
        Place(badgeArea, 1, 1, 1, 1, -146, -167, -16, -125);
        badgeSurface = Tint(badgeArea, Field);
        badge = ui.Caption(badgeArea, "", 17, Muted, TextAnchor.MiddleCenter, bold: true);
        Rule(detailPanel, 18, 16, -177);

        (detailScroll, detailBody) = Scroll(detailPanel, "配置滚动区", 8, step: 114);
        Fill((RectTransform)detailScroll.transform, 18, 14, 13, 188);

        footer = ui.Label(frame, "", 17, Muted, wrap: true);
        Place(footer.rectTransform, 0, 0, 1, 0, 22, 7, -22, 43);

        detailName.text = "BetterCompass";
        detailSub.text = "已加载  ·  v" + typeof(BetterCompassPlugin).Assembly.GetName().Version.ToString(3);
        var inner = Inset(detailIcon, Line, Field);
        var seal = Rect(inner, "Mod seal");
        Place(seal, .25f, .25f, .75f, .75f, 0, 0, 0, 0);
        seal.localRotation = Quaternion.Euler(0, 0, 45);
        var face = Inset(seal, Brass, Rgb(0x30292D));
        face.SetAsFirstSibling();
        {
            var core = Rect(seal, "Inlaid diamond");
            Place(core, .32f, .32f, .68f, .68f, 0, 0, 0, 0);
            Tint(core, Brass);
        }

        foreach (var item in items)
        {
            if (item.Group != null) groups.Add((Heading(item.Group, Brass), new List<SettingRow>()));
            groups[groups.Count - 1].rows.Add(AddEntry(detailBody, item));
        }
        noMatches = Message(detailBody, "没有找到匹配的配置项。");
    }

    internal void Show()
    {
        root.gameObject.SetActive(true);
        configSearch.SetTextWithoutNotify("");
        SetPreview(false);
        SetFooterDefault();
        FilterSettings();
    }

    internal void Hide()
    {
        DismissPrompt();
        root.gameObject.SetActive(false);
        edits.Flush();
    }

    public void Dispose()
    {
        Hide();
        UnityEngine.Object.Destroy(root.gameObject);
    }

    internal void Tick(bool child)
    {
        edits.Tick();
        if (root.gameObject.activeSelf == child) root.gameObject.SetActive(!child);
        if (child) return;
        if (Listening && Time.frameCount != captureFrame && Application.isFocused && Input.anyKeyDown)
            foreach (var key in Keys)
                if (key != KeyCode.Escape && Input.GetKeyDown(key))
                {
                    edits.Set(capture, key);
                    DismissPrompt();
                    RefreshSettings();
                    break;
                }
        LayoutWindow();
        var now = Time.unscaledTime;
        if (noticeUntil > 0 && now >= noticeUntil) SetFooterDefault();
        if (now < nextRefresh) return;
        nextRefresh = now + .10f;
        RefreshSettings();
    }

    internal void Notify(string text)
    {
        noticeUntil = Time.unscaledTime + 6;
        footer.text = text;
        footer.color = Error;
    }

    private void SetFooterDefault()
    {
        noticeUntil = 0;
        footerKey = settings.MenuKey.Value;
        footer.text = (preview ? "在窗口外左键拖动小地图，滚轮缩放" : "修改自动保存")
            + "    ·    " + MenuShortcut.ReturnHint(footerKey);
        footer.color = Muted;
    }

    private RectTransform Heading(string title, Color ink)
    {
        var heading = Rect(detailBody, "分组：" + title);
        Height(heading, 35);
        Rule(heading, 0, 0, 0, fromBottom: true);
        var label = ui.Label(heading, title, 20, ink, bold: true, wrap: true);
        Fill(label.rectTransform, 3, 2);
        return heading;
    }


    private SettingRow selected;
    private Image highlight;

    internal void Navigate(int move, int adjust, bool submit, bool first)
    {
        var rows = groups.SelectMany(g => g.rows).Where(r => r.Rect.gameObject.activeSelf).ToList();
        if (rows.Count == 0) return;
        int index = rows.IndexOf(selected);
        selected = rows[Mathf.Clamp(index < 0 ? 0 : index + move, 0, rows.Count - 1)];
        var item = selected.Item;
        if (item.Click != null)
        {
            if (submit) item.Click();
        }
        else if (item.Entry is ConfigEntry<bool> toggle && (submit || adjust != 0 && first))
            edits.Set(toggle, !toggle.Value);
        else if (item.Entry is ConfigEntry<int> range && adjust != 0)
        {
            var limits = (AcceptableValueRange<int>)range.Description.AcceptableValues;
            edits.Set(range, Mathf.Clamp(range.Value + adjust, limits.MinValue, limits.MaxValue), burst: true);
        }
        else if (item.Entry is ConfigEntry<KeyCode> && submit) RequestCapture(item);
        RefreshSettings();
        if (highlight) highlight.color = Row;
        highlight = selected.Rect.GetComponentInChildren<Image>();
        highlight.color = Rgb(0x574332);
        Reveal(detailScroll, selected.Rect);
    }

    internal static void Reveal(ScrollRect scroll, RectTransform row)
    {
        if (scroll is MenuScroll menu) menu.CancelWheel();
        scroll.StopMovement();
        Canvas.ForceUpdateCanvases();
        var viewport = scroll.viewport;
        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, row);
        var pos = scroll.content.anchoredPosition;
        pos.y += Mathf.Max(0, viewport.rect.yMin - bounds.min.y) - Mathf.Max(0, bounds.max.y - viewport.rect.yMax);
        pos.y = Mathf.Clamp(pos.y, 0, Mathf.Max(0, scroll.content.rect.height - viewport.rect.height));
        scroll.content.anchoredPosition = pos;
    }

    private void FilterSettings()
    {
        if (highlight) highlight.color = Row;
        selected = null;
        clearConfigSearch.gameObject.SetActive(configSearch.text.Length > 0);
        RefreshSettings();
        detailScroll.Top();
    }

    private void RefreshSettings()
    {
        if (noticeUntil == 0 && footerKey != settings.MenuKey.Value) SetFooterDefault();
        int changed = items.Count(i => i.Click == null && !Equals(i.Entry.BoxedValue, i.Entry.DefaultValue));
        badge.text = $"已修改  {changed} / {items.Length}";
        badge.color = changed > 0 ? Brass : Muted;
        badgeSurface.color = changed > 0 ? Rgb(0x3D302A) : Field;
        var terms = CompassEdits.SearchTerms(configSearch.text);
        bool any = false;
        foreach (var (heading, rows) in groups)
        {
            bool visible = false;
            foreach (var row in rows)
            {
                bool show = row.Item.Visible && CompassEdits.MatchesTerms(row.SearchText, terms);
                if (row.Rect.gameObject.activeSelf != show) row.Rect.gameObject.SetActive(show);
                if (!show) continue;
                visible = true;
                row.Repaint();
            }
            heading.gameObject.SetActive(visible);
            any |= visible;
        }
        noMatches.gameObject.SetActive(!any);
    }

    private void OpenSelectedPath()
    {
        try
        {
            using var explorer = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(Paths.ConfigPath) { UseShellExecute = true });
        }
        catch (Exception ex) { Notify("无法打开路径：" + ex.Message); }
    }

    private void ConfirmReset()
    {
        ShowPrompt("恢复全部默认", "将本模组的所有设置恢复为默认值。收集品分类筛选不会改变。",
            DismissPrompt, "恢复默认", () =>
            {
                DismissPrompt();
                foreach (var item in items)
                    if (item.Click == null) edits.Set(item.Entry, item.Entry.DefaultValue, burst: true);
                edits.Flush();
                RefreshSettings();
            });
    }

    private void RequestCapture(Settings.MenuItem item)
    {
        ShowPrompt("等待按键", $"按下要绑定到「{item.Label}」的键。按 Esc 取消。",
            DismissPrompt, "清除绑定", () =>
            {
                edits.Set(item.Entry, KeyCode.None);
                DismissPrompt();
                RefreshSettings();
            });
        capture = item.Entry;
        captureFrame = Time.frameCount;
    }

    private void ShowPrompt(string heading, string message, Action cancel, string primary, Action confirm)
    {
        var body = OpenModal(heading, width: 588, height: 252);
        Put(body, heading, 31, Bright, 24, -69, 555, -19, bold: true);
        var detail = Put(body, message, 21, Muted, 26, -170, 555, -80);
        detail.alignment = TextAnchor.UpperLeft;
        var (back, _) = ui.Action(body, "取消", cancel, 21);
        Place((RectTransform)back.transform, 1, 0, 1, 0, primary == null ? -151 : -307, 23,
            primary == null ? -24 : -180, 68);
        if (primary != null)
        {
            var (button, _) = ui.Action(body, primary, confirm, 21, Accent, Bright);
            Place((RectTransform)button.transform, 1, 0, 1, 0, -170, 23, -24, 68);
        }
    }

    private RectTransform OpenModal(string name, float width, float height)
    {
        DismissPrompt();
        var eventSystem = EventSystem.current;
        if (eventSystem) eventSystem.SetSelectedGameObject(null);
        prompt = Rect(root, name);
        Fill(prompt);
        Tint(prompt, Rgb(0x09080A, .76f), true);
        prompt.gameObject.AddComponent<MenuPointerShield>();
        var container = Rect(prompt, "Dialog");
        Place(container, .5f, .5f, .5f, .5f, -width / 2, -height / 2, width / 2, height / 2);
        return Inset(container, Rgb(0x88695B), Frame, hit: true);
    }

    internal void DismissPrompt()
    {
        capture = null;
        if (!prompt) return;
        prompt.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(prompt.gameObject);
        prompt = null;
    }

    private void TogglePreview() => SetPreview(!preview);

    private void SetPreview(bool show)
    {
        preview = show;
        previewCaption.text = show ? "●  游戏预览" : "○  游戏预览";
        previewCaption.fontStyle = FontStyle.Bold;
        previewCaption.color = show ? Bright : Brass;
        ((Image)previewButton.targetGraphic).color = show ? Accent : Rgb(0x3D302A);
        dimmer.color = show ? PreviewDim : Dim;
        dimmer.raycastTarget = !show;
        LayoutWindow();
        if (noticeUntil == 0) SetFooterDefault();
    }

    private void LayoutWindow()
    {
        var canvas = root.rect.size;
        if (canvas.x <= 0 || canvas.y <= 0 || Screen.width <= 0) return;
        var hud = Screen.safeArea;
        if (preview && GameCameras.SilentInstance is GameCameras cameras && cameras && cameras.hudCamera)
        {
            var pixels = cameras.hudCamera.pixelRect;
            var visible = UnityEngine.Rect.MinMaxRect(Mathf.Max(hud.xMin, pixels.xMin), Mathf.Max(hud.yMin, pixels.yMin),
                Mathf.Min(hud.xMax, pixels.xMax), Mathf.Min(hud.yMax, pixels.yMax));
            if (visible.width > 0 && visible.height > 0) hud = visible;
        }
        var bounds = WindowBounds(canvas, preview, hud, canvas.x / Screen.width);
        // Mirror the preview dock for a left-aligned HUD, but never move a slider under a held pointer.
        if (preview && bounds.x == Edge && bounds.width + MapWidth + Gap + 2 * Edge <= canvas.x)
        {
            if (Input.GetMouseButton(0) && windowRect.width == bounds.width) bounds.x = windowRect.x;
            else if (settings.X.Value < 50) bounds.x = canvas.x - Edge - bounds.width;
        }
        if (bounds == windowRect) return;
        windowRect = bounds;
        Place(window, 0, 0, 0, 0, bounds.xMin, bounds.yMin, bounds.xMax, bounds.yMax);
        Fill(detailPanel, 20, 59, 20, 104);
    }

    // BetterCompass's full size-slider range, plus its inset from the HUD edge.
    private const float MapWidth = 680 + 22, MapHeight = 560 + 22;
    private const float Edge = 24, Gap = 24;

    internal static Rect WindowBounds(Vector2 canvas, bool preview, Rect hud, float pixelsToCanvas)
    {
        // Subtract the list column and gutter from the original 1160 / 1480 frames.
        float width = Mathf.Min(preview ? 899 : 1141, canvas.x - 2 * Edge);
        float height = Mathf.Min(842, canvas.y - 2 * Edge);
        if (!preview)
            return new Rect((canvas.x - width) / 2, (canvas.y - height) / 2, width, height);

        float mapScale = Mathf.Min(hud.height / 1080, hud.width / 720) * pixelsToCanvas;
        float mapLeft = hud.xMax * pixelsToCanvas - MapWidth * mapScale;
        float mapBottom = hud.yMax * pixelsToCanvas - MapHeight * mapScale;
        float leftWidth = mapLeft - Edge - Gap;
        if (leftWidth >= 899)
            return new Rect(Edge, (canvas.y - height) / 2, Mathf.Min(width, leftWidth), height);

        // In narrower aspect ratios keep the right-hand HUD clear by docking below it.
        height = Mathf.Min(height, mapBottom - Edge - Gap);
        return new Rect(Edge, mapBottom - Gap - height, width, height);
    }

    private SettingRow AddEntry(RectTransform parent, Settings.MenuItem item)
    {
        var entry = item.Entry;
        var key = entry.Definition.Key;
        var name = item.Click == null ? item.Label : "收集品菜单";
        var description = item.Help;
        var row = Rect(parent, "配置：" + key);
        var card = row;
        if (item.Group == null && item.VisibleWhen != null)
        {
            // Hide the entire layout slot with its card when the parent is off.
            Stack(row, 0, new RectOffset(32, 0, 0, 0));
            card = Rect(row, "Child setting");
        }
        Tint(card, Row);
        Stack(card, 6, new RectOffset(14, 14, 10, 11));

        var line = Rect(card, "Control row");
        Height(line, 50);
        var title = ui.Label(line, name, 21, Bright, wrap: true, bold: true);
        Place(title.rectTransform, 0, .47f, .36f, 1, 0, 0, -10, 0);
        var original = ui.Label(line, key, 16, Muted, wrap: true);
        Place(original.rectTransform, 0, 0, .36f, .47f, 0, 0, -10, 0);
        var body = Rect(line, "Editor");
        Place(body, .36f, 0, 1, 1, 0, 4, item.Click == null ? -112 : 0, -4);
        Action repaint;
        if (item.Click != null)
        {
            var (button, _) = ui.Action(body, item.Label, item.Click, 19, Rgb(0x4A3A2E), Bright);
            Place((RectTransform)button.transform, 0, 0, 0, 1, 0, 0, 220, 0);
            repaint = () => { };
        }
        else if (entry is ConfigEntry<bool>) repaint = AddSwitch(body, entry);
        else if (entry is ConfigEntry<KeyCode> keyEntry)
        {
            var (button, label) = ui.Action(body, "", () => RequestCapture(item), 20, Field, Brass);
            Fill((RectTransform)button.transform);
            repaint = () => label.text = keyEntry.Value == KeyCode.None ? "未绑定  /  点击绑定" : keyEntry.Value.ToString();
        }
        else repaint = AddRange(body, (ConfigEntry<int>)entry);

        Button reset = null;
        if (item.Click == null)
        {
            (reset, _) = ui.Action(line, "恢复默认", () =>
            {
                edits.Set(entry, entry.DefaultValue);
                RefreshSettings();
            }, 17, Field, Muted);
            Place((RectTransform)reset.transform, 1, 0, 1, 1, -100, 4, 0, -4);
        }
        void RefreshRow()
        {
            repaint();
            if (reset) reset.interactable = !Equals(entry.BoxedValue, entry.DefaultValue);
        }
        var desc = ui.Label(card, description, 17, Muted, TextAnchor.UpperLeft, wrap: true);
        desc.verticalOverflow = VerticalWrapMode.Overflow;
        return new SettingRow(row, string.Join("\n", key, item.Label, entry.Definition.Section,
            groups[groups.Count - 1].heading.name, description), RefreshRow, item);
    }

    private Action AddSwitch(RectTransform parent, ConfigEntryBase entry)
    {
        var (button, label) = ui.Action(parent, "", () => edits.Set(entry, !(bool)entry.BoxedValue), 20, Field);
        Place((RectTransform)button.transform, 0, 0, 0, 1, 0, 0, 158, 0);
        Place(label.rectTransform, 0, 0, 1, 1, 70, 0, -12, 0);
        var track = Rect(button.transform, "Switch track");
        Place(track, 0, .5f, 0, .5f, 13, -10, 59, 10);
        var background = Tint(track, Line);
        var knob = Rect(track, "Switch thumb");
        Tint(knob, Bright);
        bool? displayed = null;
        button.onClick.AddListener(RefreshSettings);

        void Paint()
        {
            var on = (bool)entry.BoxedValue;
            if (displayed == on) return;
            displayed = on;
            label.text = on ? "开启" : "关闭";
            label.color = on ? Green : Muted;
            background.color = on ? Rgb(0x4E6B5A) : Line;
            var x = on ? 1 : 0;
            Place(knob, x, 0, x, 1, on ? -17 : 2, 2, on ? -2 : 17, -2);
        }
        return Paint;
    }

    private Action AddRange(RectTransform parent, ConfigEntry<int> entry)
    {
        var limits = (AcceptableValueRange<int>)entry.Description.AcceptableValues;
        var slider = Range(parent, edits.Flush);
        slider.minValue = limits.MinValue;
        slider.maxValue = limits.MaxValue;
        slider.wholeNumbers = true;
        Place((RectTransform)slider.transform, 0, 0, .64f, 1, 0, 0, -12, 0);
        var input = ui.TextField(parent, "输入数值", 17);
        input.contentType = InputField.ContentType.IntegerNumber;
        Place((RectTransform)input.transform, .64f, 0, 1, 1, 0, 0, 0, 0);

        void Paint()
        {
            slider.SetValueWithoutNotify(entry.Value);
            if (!input.isFocused) input.SetTextWithoutNotify(entry.Value.ToString());
        }
        slider.onValueChanged.AddListener(value =>
        {
            edits.Set(entry, (int)value, burst: true);
            Paint();
        });
        input.onValueChanged.AddListener(text =>
        {
            if (!int.TryParse(text, out int value)) return;
            edits.Set(entry, value, burst: true);
            slider.SetValueWithoutNotify(entry.Value);
        });
        input.onEndEdit.AddListener(text =>
        {
            if (int.TryParse(text, out int value)) edits.Set(entry, value);
            else edits.Flush();
            input.SetTextWithoutNotify(entry.Value.ToString());
            RefreshSettings();
        });
        return Paint;
    }

    private Text Put(Transform parent, string text, int size, Color color, int l, int b, int r, int t, bool bold = false)
    {
        var label = ui.Label(parent, text, size, color, wrap: true, bold: bold);
        Place(label.rectTransform, 0, 1, 0, 1, l, b, r, t);
        return label;
    }

    private RectTransform Message(RectTransform parent, string message)
    {
        var container = Rect(parent, "Message");
        Height(container, 57);
        var label = ui.Label(container, message, 20, Muted, wrap: true);
        Fill(label.rectTransform, 12, 3, 12, 3);
        return container;
    }

    private static void Rule(Transform parent, int left, int right, int y, bool fromBottom = false)
    {
        var line = Rect(parent, "Rule");
        var anchor = fromBottom ? 0 : 1;
        Place(line, 0, anchor, 1, anchor, left, y, -right, y + 1);
        Tint(line, Line);
    }
}
