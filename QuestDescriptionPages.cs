using System.Collections.Generic;
using HarmonyLib;
using TeamCherry.NestedFadeGroup;
using TMProOld;
using UnityEngine;

namespace BetterCompass;

// The vanilla description is an 8 x 11.5 top-pivot layout. Keep the action and
// the guide as siblings, outside both its VerticalLayoutGroup and its fade.
internal sealed class QuestDescriptionPages
{
    private const float FadeSeconds = .15f;
    private readonly Transform pane;
    private readonly Vector3 scale;
    private readonly NestedFadeGroup description;
    private readonly List<Renderer> renderers = new();
    private readonly List<Canvas> canvases = new();
    private readonly Vector3[] corners = new Vector3[4];
    private NestedFadeGroup guide, feastGuide, seaGuide, gourmandGuide;
    private readonly FoodRow[] food = new FoodRow[QuestTrackingCatalog.IngredientCount];
    private readonly BellButton[] bells = new BellButton[QuestTrackingCatalog.Bells.Length];
    private int shaking = -1;
    private float shakeStart;
    private bool showing;
    private string asset;
    private readonly TextMeshPro[] counts = new TextMeshPro[3];
    private TextMeshPro heading;

    internal QuestDescriptionPages(Transform pane)
    {
        this.pane = pane;
        scale = pane.localScale;
        description = pane.GetComponent<NestedFadeGroup>();
    }

    internal void Fit()
    {
        if (!pane || !pane.gameObject.activeInHierarchy) return;
        // Re-read after layout: text wrapping, new counters and progress canvases
        // can all change after the selection event.
        float depth = 0;
        pane.GetComponentsInChildren(false, renderers);
        foreach (var r in renderers)
        {
            if (!r.enabled || !(r is SpriteRenderer || r is MeshRenderer)) continue;
            var b = r.bounds;
            if (b.size.sqrMagnitude > 0)
                depth = Mathf.Max(depth, -pane.InverseTransformPoint(b.min).y);
        }
        pane.GetComponentsInChildren(false, canvases);
        foreach (var canvas in canvases)
        {
            if (!canvas.enabled || !(canvas.transform is RectTransform rect)) continue;
            rect.GetWorldCorners(corners);
            foreach (var v in corners) depth = Mathf.Max(depth, -pane.InverseTransformPoint(v).y);
        }
        float k = QuestJournalAction.ContentScale(depth);
        pane.localScale = new Vector3(scale.x * k, scale.y * k, scale.z);
    }

    internal void Restore()
    {
        if (pane) pane.localScale = scale;
        if (guide) guide.FadeTo(0f, 0f);
        if (description && asset != null) description.FadeTo(1f, 0f);
        shaking = -1;
        showing = false;
        asset = null;
    }

    internal void Show(bool details, QuestTrackingInfo info, Transform host, TextMeshPro template)
    {
        if (asset != null && asset != info.Asset) Restore();
        if (details)
        {
            if (info.GourmandGuide)
            {
                // Retry assets that were not ready on the previous open, never per frame.
                if (!showing && gourmandGuide && System.Array.Exists(food, row => !row.HasIcon))
                {
                    gourmandGuide.gameObject.SetActive(false);
                    Object.Destroy(gourmandGuide.gameObject);
                    gourmandGuide = null;
                }
                if (!gourmandGuide) gourmandGuide = BuildGourmand(host, template, info);
                guide = gourmandGuide;
            }
            else if (info.SeaGuide)
            {
                if (!seaGuide) seaGuide = Build(host, template, true);
                guide = seaGuide;
            }
            else
            {
                if (!feastGuide) feastGuide = Build(host, template, false);
                guide = feastGuide;
            }
            if (asset != info.Asset)
            {
                asset = info.Asset;
                if (!info.SeaGuide && !info.GourmandGuide) heading.text = info.Title;
            }
            for (int i = 0; i < info.Details.Count; i++)
            {
                var row = info.Details[i];
                string text = $"{row.Collected} / {row.Required}";
                if (counts[i].text != text) counts[i].text = text;
            }
        }
        if (!details && showing && info.GourmandGuide)
            foreach (var row in food) row.SetShake(0);
        if (showing == details)
        {
            // A native SetDisplay refresh can re-enable the description during a page change.
            if (details && (info.GourmandGuide ? guide.AlphaSelf >= 1f : guide.AlphaSelf > 0f) && description && description.AlphaSelf > 0f)
                description.AlphaSelf = 0f;
            return;
        }
        showing = details;
        var outgoing = details ? description : guide;
        var incoming = details ? guide : description;
        if (info.GourmandGuide)
        {
            if (outgoing) outgoing.FadeTo(0f, FadeSeconds, null, true);
            if (incoming) incoming.FadeTo(1f, FadeSeconds, null, true);
            return;
        }
        incoming.FadeTo(0f, 0f);
        outgoing.FadeTo(0f, FadeSeconds, null, true, finished =>
        {
            if (finished && incoming && showing == details)
                incoming.FadeTo(1f, FadeSeconds, null, true);
        });
    }

    internal void Shake(int index)
    {
        shaking = index;
        shakeStart = Time.unscaledTime;
    }

    internal Transform UpdateBells(QuestJournalAction action, string key, bool available, int tracked)
    {
        float t = (Time.unscaledTime - shakeStart) / .24f;
        if (t >= 1f) shaking = -1;
        for (int i = 0; i < bells.Length; i++)
        {
            float shake = i == shaking ? .16f * (1f - t) * Mathf.Sin(8f * Mathf.PI * t) : 0f;
            bells[i].Update(key, available, tracked == i, action.Row == i ? action.Progress : 0f, shake);
        }
        return action.OnBell ? bells[action.Row].Root : null;
    }

    private NestedFadeGroup BuildGourmand(Transform host, TextMeshPro template, QuestTrackingInfo info)
    {
        var root = new GameObject("GourmandGuide") { layer = host.gameObject.layer };
        root.transform.SetParent(host, false);
        var group = root.AddComponent<NestedFadeGroup>();
        group.AlphaSelf = 0;
        var mesh = template ? template.GetComponent<MeshRenderer>() : null;
        int layer = mesh ? mesh.sortingLayerID : 0, order = mesh ? mesh.sortingOrder + 2 : 20;
        var title = QuestJournalUiController.CreateNativeLabel("Title", root.transform, new Vector3(0, -.45f, -.03f),
            template, 6.2f, Color.white, TextAlignmentOptions.Center, 8, .82f, layer, order);
        title.text = info.Title;
        title.gameObject.AddComponent<NestedFadeGroupTextMeshPro>();

        // Reuse the journal's actual Quest Silhouette / Cherry-Sprites-Default pair.
        var desc = pane.GetComponent<QuestItemDescription>();
        var counter = desc ? AccessTools.FieldRefAccess<QuestItemDescription, IconCounter>("rangeDisplay")(desc) : null;
        var icon = counter ? AccessTools.FieldRefAccess<IconCounter, IconCounterItem>("templateItem")(counter) : null;
        for (int i = 0; i < food.Length; i++)
            food[i] = new FoodRow(root.transform, template, icon, info.Ingredients[i], i, layer, order);
        return group;
    }

    internal Transform UpdateFood(QuestJournalAction action, IngredientRow[] rows, string key, int tracked)
    {
        for (int i = 0; i < food.Length; i++)
            food[i].Update(rows[i], key, tracked == i, action.Row == i ? action.Progress : 0,
                action.Row == i ? action.ShakeOffset : 0);
        return action.Row < food.Length ? food[action.Row].Button.Root : null;
    }

    private sealed class FoodRow
    {
        internal readonly BellButton Button;
        private readonly Transform root;
        private readonly IconCounterItem icon;
        private readonly SpriteRenderer image;
        private readonly Sprite sprite;
        private readonly NestedFadeGroupSpriteRenderer fade;
        private readonly TextMeshPro status, hint;
        internal bool HasIcon => image && sprite && fade && image.sharedMaterial;
        private bool? silhouette;

        internal FoodRow(Transform parent, TextMeshPro template, IconCounterItem original, IngredientRow row,
            int index, int layer, int order)
        {
            root = new GameObject(row.Item) { layer = parent.gameObject.layer }.transform;
            root.SetParent(parent, false);
            root.localPosition = new Vector3(0, QuestJournalAction.RowY(index), 0);
            TextMeshPro Label(string id, float left, float width, float y, float size, Color color)
            {
                var label = QuestJournalUiController.CreateNativeLabel(id, root,
                    new Vector3(left + width / 2, y, -.03f), template, size, color,
                    TextAlignmentOptions.Left, width, .78f, layer, order);
                label.gameObject.AddComponent<NestedFadeGroupTextMeshPro>();
                return label;
            }
            Label("Name", -2.59f, 2.62f, .39f, 4.15f, Color.white).text = row.Name;
            status = Label("Status", .04f, .95f, .39f, 2.86f, new Color(.94f,.84f,.63f));
            hint = Label("Prerequisite", -2.59f, 6.42f, -.33f, 3.16f, new Color(.79f,.79f,.82f));
            Button = new BellButton(root, template, .39f, layer, order, 2.43f);
            Button.Root.localScale = Vector3.one * .73f;

            // Missing inventory assets must not disable the row or its input.
            var manager = CollectableItemManager.SilentInstance;
            if (!manager || !AccessTools.FieldRefAccess<CollectableItemManager, CollectableItemList>("masterList")(manager)) return;
            var item = CollectableItemManager.GetItemByName(row.Item);
            sprite = item ? item.GetIcon(CollectableItem.ReadSource.Inventory) : null;
            if (!sprite || sprite.bounds.size.sqrMagnitude == 0) return;

            var anchor = new GameObject("Icon") { layer = root.gameObject.layer }.transform;
            anchor.SetParent(root, false);
            anchor.localPosition = new Vector3(-3.32f, 0, -.02f);
            if (original && original.GetComponentInChildren<SpriteRenderer>(true))
            {
                icon = Object.Instantiate(original, anchor, false);
                icon.transform.localPosition = Vector3.zero;
                icon.transform.localScale = Vector3.one;
                icon.gameObject.SetActive(true);
                image = icon.GetComponentInChildren<SpriteRenderer>(true);
            }
            else
            {
                var obj = new GameObject("Sprite") { layer = root.gameObject.layer };
                obj.transform.SetParent(anchor, false);
                image = obj.AddComponent<SpriteRenderer>();
            }
            fade = image.GetComponent<NestedFadeGroupSpriteRenderer>();
            if (!fade) fade = image.gameObject.AddComponent<NestedFadeGroupSpriteRenderer>();
            image.sortingLayerID = layer;
            image.sortingOrder = order;
            var bounds = sprite.bounds;
            float k = 1.06f / Mathf.Max(bounds.size.x, bounds.size.y);
            image.transform.localScale = Vector3.one * k;
            image.transform.localPosition = -bounds.center * k;
        }

        internal void SetShake(float x) => root.localPosition = new Vector3(x, root.localPosition.y, 0);

        internal void Update(IngredientRow row, string key, bool tracked, float progress, float shake)
        {
            SetShake(shake);
            if (status.text != row.Status) status.text = row.Status;
            if (hint.text != row.Hint) hint.text = row.Hint;
            Button.Update(key, row.Available, tracked, progress, 0);
            if (!image || !fade || !sprite || silhouette == row.Silhouette) return;
            silhouette = row.Silhouette;
            // SetFilled leaves the prior material in place if its state has none.
            // Reset to the filled material first; vertex tint alone also works.
            if (icon)
            {
                icon.SetFilled(true);
                if (row.Silhouette) icon.SetFilled(false);
            }
            image.sprite = sprite;
            if (!image.sharedMaterial) { image.gameObject.SetActive(false); return; }
            // SetFilled writes both vertex colour and _FlashColor. Keep the
            // inherited fade alpha, but make the unfilled mask pure black.
            var tint = row.Silhouette ? Color.black : Color.white;
            var block = new MaterialPropertyBlock();
            image.GetPropertyBlock(block);
            block.SetColor("_FlashColor", tint);
            image.SetPropertyBlock(block);
            fade.Color = tint;
        }
    }

    private sealed class BellButton
    {
        internal readonly Transform Root;
        private readonly TextMeshPro prefix, keyLabel, verb;
        private readonly SpriteRenderer fill, outline;
        private readonly Vector3 origin;
        private string lastKey;
        private bool lastTracked;

        internal BellButton(Transform parent, TextMeshPro template, float y, int layer, int order, float x = 2.05f)
        {
            var obj = new GameObject("BellAction") { layer = parent.gameObject.layer };
            Root = obj.transform;
            Root.SetParent(parent, false);
            origin = Root.localPosition = new Vector3(x, y, -.04f);
            var box = obj.AddComponent<BoxCollider2D>();
            box.size = new Vector2(3.85f, 1.04f);
            box.isTrigger = true;
            QuestJournalUiController.TryAttachCursorTarget(obj);
            TextMeshPro Text(string name, float x, float width)
            {
                var label = QuestJournalUiController.CreateNativeLabel(name, Root, new Vector3(x, 0, -.02f),
                    template, 3.85f, Color.white, TextAlignmentOptions.Center, width, .72f, layer, order + 2);
                label.gameObject.AddComponent<NestedFadeGroupTextMeshPro>();
                return label;
            }
            SpriteRenderer SpritePart(string name, Sprite sprite, float x)
            {
                var part = new GameObject(name) { layer = obj.layer };
                part.transform.SetParent(Root, false);
                part.transform.localPosition = new Vector3(x, 0, 0);
                var sr = part.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.sortingLayerID = layer;
                sr.sortingOrder = order;
                part.AddComponent<NestedFadeGroupSpriteRenderer>();
                return sr;
            }
            prefix = Text("Hold", -1.44f, .9f);
            keyLabel = Text("Key", -.22f, 1.4f);
            verb = Text("Action", 1.22f, 1.45f);
            outline = SpritePart("Keycap", QuestJournalUiController.GetRoundedKeycapSprite(), -.22f);
            outline.drawMode = SpriteDrawMode.Sliced;
            outline.size = new Vector2(1.34f, .65f);
            fill = SpritePart("Fill", QuestJournalUiController.GetLeftPivotSprite(), -.83f);
            fill.sortingOrder = order + 1;
            fill.transform.localScale = Vector3.zero;
        }

        internal void Update(string key, bool available, bool tracked, float progress, float shake)
        {
            Root.localPosition = origin + Vector3.right * shake;
            if (key != lastKey || tracked != lastTracked)
            {
                lastKey = key;
                lastTracked = tracked;
                prefix.text = tracked ? "按" : "长按";
                verb.text = tracked ? "取消追踪" : "以追踪";
                verb.fontSize = tracked ? 3.45f : 3.85f;
                keyLabel.text = key;
                keyLabel.fontSize = Mathf.Min(3.85f, 18f / Mathf.Max(1, key.Length));
            }
            // NestedFadeGroup owns alpha throughout the crossfade.
            float shade = available ? 1f : .33f;
            static Color Tint(Color color, float k) => new Color(k, k, k, color.a);
            prefix.color = Tint(prefix.color, shade);
            verb.color = Tint(verb.color, shade);
            outline.color = Tint(outline.color, shade);
            keyLabel.color = Tint(keyLabel.color, progress > .45f ? .08f : shade);
            fill.transform.localScale = new Vector3(1.22f * progress, .53f, 1f);
        }
    }

    private NestedFadeGroup Build(Transform host, TextMeshPro template, bool sea)
    {
        var root = new GameObject(sea ? "SeaGuide" : "FeastGuide") { layer = host.gameObject.layer };
        root.transform.SetParent(host, false);
        var group = root.AddComponent<NestedFadeGroup>();
        group.AlphaSelf = 0f;
        var mesh = template.GetComponent<MeshRenderer>();
        int layer = mesh.sortingLayerID, order = mesh.sortingOrder + 2;
        TextMeshPro Label(string text, float x, float y, float size, float width)
        {
            var label = QuestJournalUiController.CreateNativeLabel("GuideLabel", root.transform,
                new Vector3(x, y, -.03f), template, size, Color.white, TextAlignmentOptions.Center,
                width, .82f, layer, order);
            label.text = text;
            label.gameObject.AddComponent<NestedFadeGroupTextMeshPro>();
            return label;
        }
        void Icon(Sprite sprite, float x, float y, float size, string fallback)
        {
            if (!sprite)
            {
                Label(fallback, x, y, 2.8f, size);
                return;
            }
            var obj = new GameObject(sprite.name) { layer = root.layer };
            obj.transform.SetParent(root.transform, false);
            var sr = obj.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerID = layer;
            sr.sortingOrder = order;
            var bounds = sprite.bounds;
            float k = size / Mathf.Max(bounds.size.x, bounds.size.y);
            obj.transform.localScale = Vector3.one * k;
            obj.transform.localPosition = new Vector3(x, y, -.02f) - bounds.center * k;
            obj.AddComponent<NestedFadeGroupSpriteRenderer>();
        }
        if (sea)
        {
            Label(QuestTrackingCatalog.ByAsset[QuestTrackingCatalog.SeaQuest].Title, 0, -.45f, 6.2f, 8f);
            for (int i = 0; i < bells.Length; i++)
            {
                var bell = QuestTrackingCatalog.Bells[i];
                float y = -2.05f - i * 2.04f;
                Label(bell.Clue, -1.99f, y + .32f, 4.65f, 3.98f).alignment = TextAlignmentOptions.Left;
                var area = Label("尖滩礁 · 敲响" + bell.Count, -1.99f, y - .33f, 3.65f, 3.98f);
                area.alignment = TextAlignmentOptions.Left;
                area.color = new Color(.78f, .78f, .8f, area.color.a);
                bells[i] = new BellButton(root.transform, template, y, layer, order);
            }
            return group;
        }
        heading = Label("", 0, -.45f, 6.2f, 8f);
        Label("任选一种工具，打出最后一击", 0, -1.23f, 4.1f, 8f);
        for (int i = 0; i < 3; i++)
        {
            float y = -2.35f - i * 2.43f;
            var row = QuestJournalAction.Rows[i];
            var item = CollectableItemManager.GetItemByName(row.Item);
            Icon(item ? item.GetIcon(CollectableItem.ReadSource.Inventory) : null, -3.18f, y, 1.17f, row.Name);
            counts[i] = Label("", -3.18f, y - .98f, 3.6f, 1.65f);
            Label("：", -2.29f, y, 4.6f, .5f);
            Label("需要用", -1.36f, y, 4.6f, 1.55f).alignment = TextAlignmentOptions.Left;
            Label("击杀", -1.36f, y - 1.04f, 4.6f, 1.55f).alignment = TextAlignmentOptions.Left;
            for (int j = 0; j < row.Tools.Length; j++)
            {
                var tool = ToolItemManager.GetToolByName(row.Tools[j]);
                Icon(tool ? tool.InventorySpriteBase ?? tool.HudSpriteBase : null,
                    -.02f + j * .89f, y, .84f, row.Labels[j]);
            }
            for (int j = 0; j < row.Enemies.Length; j++)
            {
                var enemy = EnemyJournalManager.GetRecord(row.Enemies[j]);
                Icon(enemy ? enemy.EnemySprite ?? enemy.IconSprite : null, -.02f + j, y - 1.04f, .92f, row.Monsters[j]);
            }
            Label(row.Area, 2.75f, y - 1.04f, 3.7f, 2.3f);
        }
        return group;
    }
}
