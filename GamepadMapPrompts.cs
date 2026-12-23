using HarmonyLib;
using InControl;
using TMProOld;
using UnityEngine;

namespace BetterCompass;

// Stay in the same HUD plane as the legend and zoom actions. Their camera, scaling
// and viewport then apply to our rows too, including on non-16:9 displays.
internal sealed class GamepadMapPrompts
{
    private static readonly AccessTools.FieldRef<InventoryMapManager, GameObject> KeyPrompt =
        AccessTools.FieldRefAccess<InventoryMapManager, GameObject>("keyPrompt");
    private static readonly AccessTools.FieldRef<InventoryMapManager, TMP_Text> KeyText =
        AccessTools.FieldRefAccess<InventoryMapManager, TMP_Text>("keyText");
    private delegate ButtonSkin Lookup(UIButtonSkins skins, InputControlType control);
    private static readonly Lookup SkinFor = AccessTools.MethodDelegate<Lookup>(
        AccessTools.Method(typeof(UIButtonSkins), "GetButtonSkinFor", new[] { typeof(InputControlType) }));

    private readonly InventoryMapManager owner;
    private readonly GameObject host;
    private readonly TextMeshPro template;
    private readonly SpriteRenderer anchor;
    private readonly SpriteRenderer confirm;
    private readonly MeshRenderer keyLabel, confirmLabel;
    private InputDevice device;
    private readonly Sprite[] sprites = new Sprite[5];
    private readonly Row[] rows;

    private readonly struct Row
    {
        internal readonly TextMeshPro Label, Symbol;
        internal readonly SpriteRenderer Icon;
        internal readonly InputControlType Control;

        internal Row(Transform parent, TextMeshPro template, ActionButtonIconBase button,
            string label, string key, InputControlType control)
        {
            Control = control;
            var renderer = template.GetComponent<MeshRenderer>();
            int layer = renderer.sortingLayerID, order = renderer.sortingOrder + 1;

            Label = QuestJournalUiController.CreateNativeLabel(label, parent, Vector3.zero,
                template, template.fontSize, template.color, TextAlignmentOptions.MidlineRight, 24, 2, layer, order);
            Label.raycastTarget = false;
            Label.text = label;
            Label.fontStyle = template.fontStyle;
            Label.characterSpacing = template.characterSpacing;
            Label.enableWordWrapping = false;
            Label.margin = Vector4.zero;
            Label.rectTransform.pivot = new Vector2(1f, 0.5f);

            var obj = new GameObject(key) { layer = parent.gameObject.layer };
            obj.transform.SetParent(parent, false);
            Icon = obj.AddComponent<SpriteRenderer>();
            Icon.sortingLayerID = layer;
            Icon.sortingOrder = order;

            var font = button.label ? button.label : template;
            Symbol = QuestJournalUiController.CreateNativeLabel("Label", parent, Vector3.zero,
                font, template.fontSize * 0.68f, Color.white, TextAlignmentOptions.Midline, 4, 2, layer, order + 1);
            Symbol.raycastTarget = false;
            Symbol.text = key;
            Symbol.enableWordWrapping = false;
            Symbol.margin = Vector4.zero;
            Symbol.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            Symbol.transform.localScale = Vector3.one;
        }

        internal void Place(Vector3 center, float height, float gap, Sprite sprite, bool fallback)
        {
            Icon.sprite = sprite;
            Icon.enabled = sprite;
            float halfW = height * 0.5f;
            if (sprite && sprite.bounds.size.y > 0f)
            {
                float parentScaleY = Mathf.Max(0.0001f, Icon.transform.parent.lossyScale.y);
                Icon.transform.localScale = Vector3.one * (height / sprite.bounds.size.y / parentScaleY);
                Icon.transform.position = center - Icon.transform.TransformVector(sprite.bounds.center);
                halfW = height * (sprite.bounds.size.x / sprite.bounds.size.y) * 0.5f;
            }
            Symbol.gameObject.SetActive(fallback);
            if (fallback)
            {
                Symbol.transform.localScale = Vector3.one;
                Symbol.rectTransform.position = center;
                Symbol.ForceMeshUpdate();
                Vector2 rendered = Symbol.GetRenderedValues();
                float symH = rendered.y * Symbol.transform.lossyScale.y;
                if (symH > 0.0001f)
                {
                    float targetH = height * 0.44f;
                    float factor = targetH / symH;
                    var ls = Symbol.transform.localScale * factor;
                    float maxW = halfW * 1.48f;
                    float symW = rendered.x * Symbol.transform.lossyScale.x * factor;
                    if (symW > maxW && symW > 0.0001f) ls *= (maxW / symW);
                    Symbol.transform.localScale = ls;
                }
                Symbol.rectTransform.position = center;
            }
            // Pivot is (1, 0.5) with MidlineRight alignment, so position.x is the exact right edge of the text.
            Label.rectTransform.position = new Vector3(center.x - halfW - gap, center.y, center.z);
        }
    }

    internal GamepadMapPrompts(InventoryMapManager manager)
    {
        owner = manager;
        var prompt = KeyPrompt(manager);
        template = KeyText(manager) as TextMeshPro;
        var button = prompt.GetComponentInChildren<ActionButtonIconBase>(true);
        if (!button || !template) return;
        anchor = button.GetComponent<SpriteRenderer>();
        keyLabel = template.GetComponent<MeshRenderer>();
        var zoom = prompt.transform.parent.Find("Confirm Action");
        confirm = zoom.Find("ActionButtonIcon").GetComponent<SpriteRenderer>();
        confirmLabel = zoom.Find("Text").GetComponent<MeshRenderer>();
        host = new GameObject("BetterCompass.MapActions") { layer = template.gameObject.layer };
        host.transform.SetParent(prompt.transform.parent, false);
        float parentScaleY = Mathf.Max(0.0001f, host.transform.parent.lossyScale.y);
        host.transform.localScale = Vector3.one * (template.transform.lossyScale.y / parentScaleY);
        rows = new[]
        {
            new Row(host.transform, template, button, "移动准星", "RS", InputControlType.RightStickX),
            new Row(host.transform, template, button, "查看详情", "R3", InputControlType.RightStickButton),
            new Row(host.transform, template, button, "标点 / 删标点", "L3", InputControlType.LeftStickButton),
            new Row(host.transform, template, button, "选择图标", "RS", InputControlType.RightStickX),
            new Row(host.transform, template, button, "松开放置", "L3", InputControlType.LeftStickButton)
        };
        foreach (var row in rows) row.Label.ForceMeshUpdate();
    }

    internal bool Matches(InventoryMapManager manager) => owner == manager && host;
    internal void Hide() { if (host && host.activeSelf) host.SetActive(false); }
    internal void Destroy() { Hide(); if (host) Object.Destroy(host); }

    internal void Draw(bool detail, bool wheel, bool water)
    {
        if (!host) return;
        if (!host.activeSelf) host.SetActive(true);
        var skins = UIManager.instance.uiButtonSkins;
        if (device != InControl.InputManager.ActiveDevice)
        {
            device = InControl.InputManager.ActiveDevice;
            // No composite RightStick enum. Both axes and clicks resolve to blankKey
            // on this build; don't substitute an unrelated face button or D-pad.
            for (int i = 0; i < rows.Length; i++)
            {
                var sprite = SkinFor(skins, rows[i].Control)?.sprite;
                sprites[i] = sprite == skins.blankKey ? null : sprite;
            }
        }

        // Key Action is hidden in overview. Its transform still gives the native
        // row pitch (0.83 in World Map space); stack strictly above the topmost visible native row.
        bool keyShown = anchor.gameObject.activeInHierarchy && anchor.sprite;
        bool confirmShown = confirm.gameObject.activeInHierarchy && confirm.sprite;
        var icon = keyShown ? anchor : confirmShown ? confirm : anchor;
        var text = keyShown ? keyLabel : confirmLabel;

        float height = (keyShown || confirmShown)
            ? icon.bounds.size.y
            : skins.squareKey.bounds.size.y * icon.transform.lossyScale.y;
        float nativePitch = Mathf.Abs(anchor.transform.position.y - confirm.transform.position.y);
        float pitch = Mathf.Max(height * 1.18f, nativePitch);
        float gap = (keyShown || confirmShown)
            ? Mathf.Clamp(icon.bounds.min.x - text.bounds.max.x, height * 0.28f, height * 0.8f)
            : height * 0.35f;

        Vector3 baseCenter = (keyShown || confirmShown) ? icon.bounds.center : icon.transform.position;
        if (keyShown && confirmShown && confirm.bounds.center.y > baseCenter.y)
            baseCenter.y = confirm.bounds.center.y;

        int first = wheel ? 3 : 0;
        int count = wheel ? 2 : detail ? 3 : water ? 2 : 1;
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            bool show = i >= first && i < first + count;
            if (show) row.Label.color = keyShown ? template.color : Color.white;
            row.Label.gameObject.SetActive(show);
            row.Icon.gameObject.SetActive(show);
            if (!show) { row.Symbol.gameObject.SetActive(false); continue; }
            var sprite = sprites[i];
            bool fallback = !sprite;
            var pos = baseCenter;
            pos.y = baseCenter.y + (first + count - i) * pitch;
            row.Place(pos, height, gap, fallback ? skins.squareKey : sprite, fallback);
        }
    }
}
