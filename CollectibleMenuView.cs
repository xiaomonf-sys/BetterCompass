using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BetterCompass;

internal sealed class CollectibleMenuView : IDisposable
{
    private sealed class ScrollShield : MonoBehaviour, IPointerDownHandler, IScrollHandler
    {
        public void OnPointerDown(PointerEventData eventData) { }
        public void OnScroll(PointerEventData eventData) { }
    }

    private sealed class ColumnScroll : MonoBehaviour, IScrollHandler
    {
        internal ScrollRect Rect;
        internal RectTransform Viewport;
        internal RectTransform Content;
        internal float WheelStep = 110f;

        public void OnScroll(PointerEventData eventData)
        {
            if (Mathf.Approximately(eventData.scrollDelta.y, 0f))
                return;
            ScrollBy(-eventData.scrollDelta.y * WheelStep);
        }

        internal void ScrollBy(float deltaY)
        {
            if (!Content || !Viewport)
                return;
            Rect?.StopMovement();
            float maxOffset = Mathf.Max(0f, Content.rect.height - Viewport.rect.height);
            Vector2 pos = Content.anchoredPosition;
            pos.y = Mathf.Clamp(pos.y + deltaY, 0f, maxOffset);
            Content.anchoredPosition = pos;
        }

        internal void Clamp()
        {
            ScrollBy(0f);
        }
    }
    private readonly struct CategoryMeta
    {
        internal readonly CollectibleCategory Category;
        internal readonly string Label;

        internal CategoryMeta(CollectibleCategory category, string label)
        {
            Category = category;
            Label = label;
        }
    }

    private static readonly CategoryMeta[] Categories =
    {
        new CategoryMeta(CollectibleCategory.MaskShard, "面具碎片"),
        new CategoryMeta(CollectibleCategory.SpoolFragment, "灵丝轴碎片"),
        new CategoryMeta(CollectibleCategory.MemoryLocket, "忆境纪念盒"),
        new CategoryMeta(CollectibleCategory.PaleOil, "苍白油"),
        new CategoryMeta(CollectibleCategory.Craftmetal, "制造金属"),
        new CategoryMeta(CollectibleCategory.SilkHeart, "丝之心"),
        new CategoryMeta(CollectibleCategory.Flea, "跳蚤"),
        new CategoryMeta(CollectibleCategory.Mossberry, "苔莓"),
        new CategoryMeta(CollectibleCategory.PolypHeart, "花芯"),
        new CategoryMeta(CollectibleCategory.Plasmium, "生质液"),
        new CategoryMeta(CollectibleCategory.QuestCollectible, "祈愿收集物"),
        new CategoryMeta(CollectibleCategory.BoneScroll, "骨卷轴"),
        new CategoryMeta(CollectibleCategory.WeaverEffigy, "编织者雕像"),
        new CategoryMeta(CollectibleCategory.ChoralCommandment, "圣咏诫律"),
        new CategoryMeta(CollectibleCategory.RuneHarp, "符文竖琴"),
        new CategoryMeta(CollectibleCategory.ArcaneEgg, "神秘蛋"),
        new CategoryMeta(CollectibleCategory.PsalmCylinder, "圣咏音筒"),
        new CategoryMeta(CollectibleCategory.Tool, "工具（红/蓝/黄）"),
        new CategoryMeta(CollectibleCategory.Crest, "纹章"),
        new CategoryMeta(CollectibleCategory.SilkSkill, "灵丝技能"),
        new CategoryMeta(CollectibleCategory.RosaryBundle, "念珠串 / 念珠项链"),
        new CategoryMeta(CollectibleCategory.ShardBundle, "碎片包"),
        new CategoryMeta(CollectibleCategory.Key, "钥匙"),
    };

    private static readonly Color BackdropCol = new Color(0.03f, 0.03f, 0.04f, 0.72f);
    private static readonly Color BorderBronze = new Color(0.76f, 0.61f, 0.39f, 0.92f);
    private static readonly Color PanelBg = new Color(0.11f, 0.10f, 0.12f, 0.98f);
    private static readonly Color ColumnBg = new Color(0.08f, 0.075f, 0.09f, 0.95f);
    private static readonly Color RowBgShown = new Color(0.16f, 0.15f, 0.17f, 0.96f);
    private static readonly Color RowBgHidden = new Color(0.13f, 0.125f, 0.14f, 0.90f);
    private static readonly Color BtnMinusBg = new Color(0.42f, 0.20f, 0.20f, 0.95f);
    private static readonly Color BtnPlusBg = new Color(0.20f, 0.38f, 0.26f, 0.95f);
    private static readonly Color BtnHeaderBg = new Color(0.24f, 0.21f, 0.20f, 0.95f);
    private static readonly Color TextBright = new Color(0.95f, 0.92f, 0.86f, 1f);
    private static readonly Color TextMuted = new Color(0.68f, 0.65f, 0.62f, 1f);
    private static readonly Color TextBronze = new Color(0.88f, 0.75f, 0.52f, 1f);

    private readonly Settings settings;
    private GameObject canvasGo;
    private RectTransform shownContent;
    private RectTransform hiddenContent;
    private ColumnScroll shownScroll;
    private ColumnScroll hiddenScroll;
    private Text shownHeaderText;
    private Text hiddenHeaderText;
    private Font uiFont;
    private Button masterButton, showAllButton;
    private bool lastMaster, lastShowAll;

    private CollectibleMapOverlay activeOverlay;
    private GameMap activeMap;
    private bool isOpen;
    private float nextIconRetry;
    private readonly List<GameObject> spawnedRows = new List<GameObject>();

    internal bool IsOpen => isOpen;

    internal CollectibleMenuView(Settings settings)
    {
        this.settings = settings;
    }

    private int padIndex = -1;
    private Image padHighlight;
    private Color originalColor;

    internal void Navigate(int move, bool activate)
    {
        // Traverse the two switches, then each column top to bottom.
        padIndex = Mathf.Clamp(padIndex < 0 ? 0 : padIndex + move, 0, spawnedRows.Count + 1);
        Highlight();
        if (!activate) return;
        var button = padIndex == 0 ? masterButton : padIndex == 1 ? showAllButton :
            spawnedRows[padIndex - 2].GetComponentInChildren<Button>();
        if (button.interactable) button.onClick.Invoke();
    }

    private void Highlight()
    {
        if (padHighlight) padHighlight.color = originalColor;
        if (padIndex < 0) return;
        if (padIndex < 2)
            padHighlight = (padIndex == 0 ? masterButton : showAllButton).GetComponent<Image>();
        else
        {
            var row = (RectTransform)spawnedRows[padIndex - 2].transform;
            padHighlight = row.GetComponent<Image>();
            CompassMenuView.Reveal((row.parent == shownContent ? shownScroll : hiddenScroll).Rect, row);
        }
        originalColor = padHighlight.color;
        padHighlight.color = UiKit.Accent;
    }

    internal void Open(GameMap map, CollectibleMapOverlay overlay)
    {
        padIndex = -1;
        activeMap = map;
        activeOverlay = overlay;
        EnsureBuilt();
        isOpen = true;
        SyncSwitches();
        canvasGo.SetActive(true);
        RebuildRows();
        nextIconRetry = Time.unscaledTime + 0.35f;
    }

    internal void Close()
    {
        isOpen = false;
        if (canvasGo)
            canvasGo.SetActive(false);
    }

    internal bool Update(GameMap map, CollectibleMapOverlay overlay, bool handleEscape = true)
    {
        if (!isOpen)
            return false;

        activeMap = map;
        activeOverlay = overlay;

        if (handleEscape && Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
            return false;
        }

        if (lastMaster != settings.ShowCollectibles.Value || lastShowAll != settings.ShowAllCollectibles.Value)
            SyncSwitches();

        // Refresh once after async FakeCollectable icons finish loading
        if (nextIconRetry > 0f && Time.unscaledTime >= nextIconRetry)
        {
            nextIconRetry = 0f;
            RebuildRows();
        }

        return false;
    }

    public void Dispose()
    {
        ClearRows();
        if (canvasGo)
        {
            UnityEngine.Object.Destroy(canvasGo);
            canvasGo = null;
        }
    }

    private void SyncSwitches()
    {
        lastMaster = settings.ShowCollectibles.Value;
        lastShowAll = settings.ShowAllCollectibles.Value;
        showAllButton.interactable = lastMaster;
        if (padIndex is 0 or 1) padHighlight = null;
        UpdateSwitch(masterButton, "收集品显示", lastMaster);
        UpdateSwitch(showAllButton, "显示所有收集品", lastShowAll);
        if (padIndex is 0 or 1) Highlight();
    }

    private static void UpdateSwitch(Button button, string label, bool enabled)
    {
        var text = button.GetComponentInChildren<Text>(true);
        text.text = label + (enabled ? "：开" : "：关");
        text.color = button.interactable ? TextBright : TextMuted;
        button.image.color = enabled && button.interactable ? BtnPlusBg : BtnHeaderBg;
    }

    private void EnsureBuilt()
    {
        if (canvasGo)
            return;

        uiFont = FindFont();

        canvasGo = new GameObject("BetterCompass_CollectibleMenuCanvas");
        UnityEngine.Object.DontDestroyOnLoad(canvasGo);

        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();

        // Backdrop scrim (click outside closes, blocks scroll pass-through to ModMenu)
        var scrim = CreateRect(canvasGo.transform, "Backdrop");
        Fill(scrim);
        var scrimImg = scrim.gameObject.AddComponent<Image>();
        scrimImg.color = BackdropCol;
        scrim.gameObject.AddComponent<ScrollShield>();
        var scrimBtn = scrim.gameObject.AddComponent<Button>();
        scrimBtn.transition = Selectable.Transition.None;
        scrimBtn.onClick.AddListener(Close);

        // Outer bronze border frame
        var outer = CreateRect(canvasGo.transform, "WindowBorder");
        outer.anchorMin = new Vector2(0.5f, 0.5f);
        outer.anchorMax = new Vector2(0.5f, 0.5f);
        outer.pivot = new Vector2(0.5f, 0.5f);
        outer.sizeDelta = new Vector2(920f, 732f);
        var outerImg = outer.gameObject.AddComponent<Image>();
        outerImg.color = BorderBronze;
        outer.gameObject.AddComponent<ScrollShield>();

        // Inner panel
        var panel = CreateRect(outer, "WindowPanel");
        Fill(panel, 2f);
        var panelImg = panel.gameObject.AddComponent<Image>();
        panelImg.color = PanelBg;
        panel.gameObject.AddComponent<ScrollShield>();

        // Header bar (top 72px)
        var header = CreateRect(panel, "Header");
        header.anchorMin = new Vector2(0f, 1f);
        header.anchorMax = new Vector2(1f, 1f);
        header.pivot = new Vector2(0.5f, 1f);
        header.offsetMin = new Vector2(20f, -72f);
        header.offsetMax = new Vector2(-20f, -10f);

        var title = CreateText(header, "收集品显示菜单", 24, TextBronze, TextAnchor.MiddleLeft, bold: true);
        title.rectTransform.anchorMin = new Vector2(0f, 0.42f);
        title.rectTransform.anchorMax = new Vector2(0.55f, 1f);
        title.rectTransform.offsetMin = Vector2.zero;
        title.rectTransform.offsetMax = Vector2.zero;

        var subtitle = CreateText(header, "点击左侧「—」移至不显示，点击右侧「+」恢复显示", 14, TextMuted, TextAnchor.MiddleLeft);
        subtitle.rectTransform.anchorMin = new Vector2(0f, 0f);
        subtitle.rectTransform.anchorMax = new Vector2(0.55f, 0.44f);
        subtitle.rectTransform.offsetMin = Vector2.zero;
        subtitle.rectTransform.offsetMax = Vector2.zero;

        CreateHeaderButton(header, "全选分类", new Vector2(1f, 0.5f), new Vector2(-290f, 0f), new Vector2(104f, 36f), () =>
        {
            settings.SetAllCategoriesEnabled(true);
            RebuildRows();
        });
        CreateHeaderButton(header, "清空分类", new Vector2(1f, 0.5f), new Vector2(-176f, 0f), new Vector2(104f, 36f), () =>
        {
            settings.SetAllCategoriesEnabled(false);
            RebuildRows();
        });
        CreateHeaderButton(header, "关闭", new Vector2(1f, 0.5f), new Vector2(-62f, 0f), new Vector2(96f, 36f), Close);

        // Horizontal divider under header
        var hDiv = CreateRect(panel, "HeaderDivider");
        hDiv.anchorMin = new Vector2(0f, 1f);
        hDiv.anchorMax = new Vector2(1f, 1f);
        hDiv.offsetMin = new Vector2(18f, -78f);
        hDiv.offsetMax = new Vector2(-18f, -76f);
        hDiv.gameObject.AddComponent<Image>().color = new Color(BorderBronze.r, BorderBronze.g, BorderBronze.b, 0.45f);

        var topLeft = new Vector2(0f, 1f);
        masterButton = CreateHeaderButton(panel, "收集品显示", topLeft, new Vector2(112f, -100f),
            new Vector2(184f, 30f), () => settings.ToggleCollectibleSwitch(settings.ShowCollectibles));
        showAllButton = CreateHeaderButton(panel, "显示所有收集品", topLeft, new Vector2(136f, -136f),
            new Vector2(184f, 30f), () => settings.ToggleCollectibleSwitch(settings.ShowAllCollectibles));
        var hint = CreateText(panel, "无需开图或探索，仍按下方分类显示未收集物品。", 15, TextMuted, TextAnchor.MiddleLeft);
        hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = topLeft;
        hint.rectTransform.pivot = new Vector2(0f, 0.5f);
        hint.rectTransform.anchoredPosition = new Vector2(246f, -136f);
        hint.rectTransform.sizeDelta = new Vector2(640f, 30f);

        // Dual columns container
        var body = CreateRect(panel, "Columns");
        body.anchorMin = new Vector2(0f, 0f);
        body.anchorMax = new Vector2(1f, 1f);
        body.offsetMin = new Vector2(18f, 18f);
        body.offsetMax = new Vector2(-18f, -160f);

        // Left column: 显示
        var leftCol = CreateRect(body, "ShownColumn");
        leftCol.anchorMin = new Vector2(0f, 0f);
        leftCol.anchorMax = new Vector2(0.5f, 1f);
        leftCol.offsetMin = new Vector2(0f, 0f);
        leftCol.offsetMax = new Vector2(-8f, 0f);
        BuildColumn(leftCol, "显示", TextBronze, out shownHeaderText, out shownContent, out shownScroll);

        // Center vertical divider
        var vDiv = CreateRect(body, "CenterDivider");
        vDiv.anchorMin = new Vector2(0.5f, 0f);
        vDiv.anchorMax = new Vector2(0.5f, 1f);
        vDiv.offsetMin = new Vector2(-1f, 4f);
        vDiv.offsetMax = new Vector2(1f, -4f);
        vDiv.gameObject.AddComponent<Image>().color = new Color(BorderBronze.r, BorderBronze.g, BorderBronze.b, 0.35f);

        // Right column: 不显示
        var rightCol = CreateRect(body, "HiddenColumn");
        rightCol.anchorMin = new Vector2(0.5f, 0f);
        rightCol.anchorMax = new Vector2(1f, 1f);
        rightCol.offsetMin = new Vector2(8f, 0f);
        rightCol.offsetMax = new Vector2(0f, 0f);
        BuildColumn(rightCol, "不显示", TextMuted, out hiddenHeaderText, out hiddenContent, out hiddenScroll);

        canvasGo.SetActive(false);
    }

    private void BuildColumn(RectTransform colRoot, string headerTitle, Color headerColor,
        out Text headerLabel, out RectTransform content, out ColumnScroll colScroll)
    {
        var bg = colRoot.gameObject.AddComponent<Image>();
        bg.color = ColumnBg;

        var hdr = CreateRect(colRoot, "ColumnHeader");
        hdr.anchorMin = new Vector2(0f, 1f);
        hdr.anchorMax = new Vector2(1f, 1f);
        hdr.offsetMin = new Vector2(12f, -40f);
        hdr.offsetMax = new Vector2(-10f, -4f);
        headerLabel = CreateText(hdr, headerTitle, 18, headerColor, TextAnchor.MiddleLeft, bold: true);
        headerLabel.rectTransform.anchorMin = new Vector2(0f, 0f);
        headerLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
        headerLabel.rectTransform.offsetMin = Vector2.zero;
        headerLabel.rectTransform.offsetMax = new Vector2(-88f, 0f);

        var line = CreateRect(colRoot, "ColumnLine");
        line.anchorMin = new Vector2(0f, 1f);
        line.anchorMax = new Vector2(1f, 1f);
        line.offsetMin = new Vector2(8f, -42f);
        line.offsetMax = new Vector2(-8f, -41f);
        line.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.10f);

        var viewport = CreateRect(colRoot, "Viewport");
        viewport.anchorMin = new Vector2(0f, 0f);
        viewport.anchorMax = new Vector2(1f, 1f);
        viewport.offsetMin = new Vector2(8f, 8f);
        viewport.offsetMax = new Vector2(-8f, -48f);
        // Transparent raycastable graphic ensures mouse wheel works anywhere inside the column
        var vpHit = viewport.gameObject.AddComponent<Image>();
        vpHit.color = Color.clear;
        vpHit.raycastTarget = true;
        viewport.gameObject.AddComponent<RectMask2D>();

        content = CreateRect(viewport, "Content");
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = Vector2.zero;
        content.offsetMax = Vector2.zero;

        var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 6f;
        vlg.padding = new RectOffset(2, 2, 2, 2);
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = content.gameObject.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = colRoot.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.scrollSensitivity = 0f; // Handled directly by ColumnScroll so it works reliably when Time.timeScale == 0
        scroll.inertia = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        colScroll = colRoot.gameObject.AddComponent<ColumnScroll>();
        colScroll.Rect = scroll;
        colScroll.Viewport = viewport;
        colScroll.Content = content;

        var sc = colScroll;
        CreateHeaderButton(hdr, "▲", new Vector2(1f, 0.5f), new Vector2(-58f, 0f), new Vector2(36f, 28f), () => sc.ScrollBy(-156f));
        CreateHeaderButton(hdr, "▼", new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(36f, 28f), () => sc.ScrollBy(156f));
    }

    private void RebuildRows()
    {
        ClearRows();
        int shownCount = 0;
        int hiddenCount = 0;

        for (int i = 0; i < Categories.Length; i++)
        {
            var meta = Categories[i];
            bool enabled = settings.IsCategoryEnabled(meta.Category);
            if (enabled)
            {
                shownCount++;
                CreateItemRow(shownContent, meta, isShown: true);
            }
            else
            {
                hiddenCount++;
                CreateItemRow(hiddenContent, meta, isShown: false);
            }
        }

        if (shownHeaderText)
            shownHeaderText.text = $"显示 ({shownCount})";
        if (hiddenHeaderText)
            hiddenHeaderText.text = $"不显示 ({hiddenCount})";

        LayoutRebuilder.ForceRebuildLayoutImmediate(shownContent);
        LayoutRebuilder.ForceRebuildLayoutImmediate(hiddenContent);
        shownScroll?.Clamp();
        hiddenScroll?.Clamp();
        spawnedRows.Sort((a, b) =>
        {
            if (a.transform.parent != b.transform.parent) return a.transform.parent == shownContent ? -1 : 1;
            return a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex());
        });
        Highlight();
    }

    private void CreateItemRow(RectTransform parent, CategoryMeta meta, bool isShown)
    {
        var row = CreateRect(parent, $"Row_{meta.Category}");
        row.sizeDelta = new Vector2(0f, 46f);
        var le = row.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = 46f;
        le.minHeight = 46f;

        var bg = row.gameObject.AddComponent<Image>();
        bg.color = isShown ? RowBgShown : RowBgHidden;

        // Icon slot (left 46px)
        var iconRect = CreateRect(row, "Icon");
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.anchoredPosition = new Vector2(26f, 0f);
        iconRect.sizeDelta = new Vector2(32f, 32f);
        var iconImg = iconRect.gameObject.AddComponent<Image>();
        iconImg.preserveAspect = true;
        iconImg.useSpriteMesh = false;
        iconImg.raycastTarget = false;
        var sprite = activeOverlay?.GetCategoryIcon(meta.Category, activeMap);
        if (sprite)
        {
            iconImg.sprite = sprite;
            // Handle rotated atlas sprites (e.g. Flea pin_grub_location has Rotate180) without useSpriteMesh
            // so RectMask2D clipping never breaks the icon mesh.
            if (sprite.packed && sprite.packingRotation == SpritePackingRotation.Rotate180)
                iconRect.localEulerAngles = new Vector3(0f, 0f, 180f);
            else if (sprite.packed && sprite.packingRotation == SpritePackingRotation.FlipHorizontal)
                iconRect.localScale = new Vector3(-1f, 1f, 1f);
            else if (sprite.packed && sprite.packingRotation == SpritePackingRotation.FlipVertical)
                iconRect.localScale = new Vector3(1f, -1f, 1f);
            iconImg.color = isShown ? Color.white : new Color(0.65f, 0.65f, 0.65f, 0.78f);
        }
        else
        {
            iconImg.enabled = false;
        }

        // Item name (middle)
        var label = CreateText(row, meta.Label, 17, isShown ? TextBright : TextMuted, TextAnchor.MiddleLeft);
        label.rectTransform.anchorMin = new Vector2(0f, 0f);
        label.rectTransform.anchorMax = new Vector2(1f, 1f);
        label.rectTransform.offsetMin = new Vector2(52f, 0f);
        label.rectTransform.offsetMax = new Vector2(-56f, 0f);

        // Action button on right: "—" (hide) or "+" (show)
        var btnRect = CreateRect(row, isShown ? "MinusBtn" : "PlusBtn");
        btnRect.anchorMin = new Vector2(1f, 0.5f);
        btnRect.anchorMax = new Vector2(1f, 0.5f);
        btnRect.pivot = new Vector2(1f, 0.5f);
        btnRect.anchoredPosition = new Vector2(-8f, 0f);
        btnRect.sizeDelta = new Vector2(38f, 32f);
        var btnImg = btnRect.gameObject.AddComponent<Image>();
        btnImg.color = isShown ? BtnMinusBg : BtnPlusBg;

        var btn = btnRect.gameObject.AddComponent<Button>();
        btn.targetGraphic = btnImg;
        var targetCat = meta.Category;
        bool nextState = !isShown;
        btn.onClick.AddListener(() =>
        {
            settings.SetCategoryEnabled(targetCat, nextState);
            RebuildRows();
        });

        var sym = CreateText(btnRect, isShown ? "—" : "+", 20, TextBright, TextAnchor.MiddleCenter, bold: true);
        Fill(sym.rectTransform);

        spawnedRows.Add(row.gameObject);
    }

    private Button CreateHeaderButton(RectTransform parent, string text, Vector2 anchor, Vector2 pos, Vector2 size, Action onClick)
    {
        var r = CreateRect(parent, $"Btn_{text}");
        r.anchorMin = anchor;
        r.anchorMax = anchor;
        r.pivot = new Vector2(0.5f, 0.5f);
        r.anchoredPosition = pos;
        r.sizeDelta = size;
        var img = r.gameObject.AddComponent<Image>();
        img.color = BtnHeaderBg;
        var btn = r.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(() => onClick?.Invoke());
        var lbl = CreateText(r, text, 15, TextBright, TextAnchor.MiddleCenter);
        Fill(lbl.rectTransform);
        return btn;
    }

    private void ClearRows()
    {
        for (int i = 0; i < spawnedRows.Count; i++)
        {
            if (!spawnedRows[i]) continue;
            spawnedRows[i].SetActive(false);
            UnityEngine.Object.Destroy(spawnedRows[i]);
        }
        spawnedRows.Clear();
    }

    private static RectTransform CreateRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    private static void Fill(RectTransform rt, float inset = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }

    private Text CreateText(Transform parent, string content, int fontSize, Color color, TextAnchor align, bool bold = false)
    {
        var rt = CreateRect(parent, "Text");
        var txt = rt.gameObject.AddComponent<Text>();
        txt.font = uiFont;
        txt.text = content;
        txt.fontSize = fontSize;
        txt.color = color;
        txt.alignment = align;
        txt.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        txt.horizontalOverflow = HorizontalWrapMode.Wrap;
        txt.verticalOverflow = VerticalWrapMode.Truncate;
        txt.raycastTarget = false;
        return txt;
    }

    internal static Font FindFont()
    {
        try
        {
            var f = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial" }, 18);
            if (f)
                return f;
        }
        catch { }
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
    }
}
