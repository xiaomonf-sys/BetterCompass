using System;
using System.Collections.Generic;
using System.Globalization;
using TeamCherry.SharedUtils;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.UI;

namespace BetterCompass;

internal sealed class VendorShopPreview : IDisposable
{
    private const float PanelWidthAt1080p = 320f;
    private const float HeaderHeightAt1080p = 34f;
    private const float RowHeightAt1080p = 34f;
    private const float PaddingAt1080p = 10f;
    private const float HorizontalGapAt1080p = 28f;
    private const float ScreenMarginAt1080p = 14f;

    private static readonly Color32 BgColor = new Color32(22, 16, 20, 240);
    private static readonly Color32 RimColor = new Color32(174, 140, 108, 238);
    private static readonly Color32 DividerColor = new Color32(142, 112, 86, 130);
    private static readonly Color32 TitleColor = new Color32(255, 228, 182, 255);
    private static readonly Color32 ItemNameColor = new Color32(242, 236, 228, 255);
    private static readonly Color32 MoneyColor = new Color32(255, 208, 128, 255);
    private static readonly Color32 ShardColor = new Color32(204, 222, 238, 255);
    private static readonly Color32 MutedColor = new Color32(170, 158, 148, 230);

    private sealed class VendorSpec
    {
        internal readonly string PinPath;
        internal readonly string Title;
        internal readonly string StockAssetName;
        internal readonly string[] ExplicitItemNames;
        internal readonly string[] MetPlayerDataBools;
        internal readonly string EmptyMessage;

        internal VendorSpec(string pinPath, string title, string stockAssetName, string[] metPlayerDataBools,
            string[] explicitItemNames = null, string emptyMessage = "暂无在售商品（已全部买完）")
        {
            PinPath = pinPath;
            Title = title;
            StockAssetName = stockAssetName;
            MetPlayerDataBools = metPlayerDataBools;
            ExplicitItemNames = explicitItemNames;
            EmptyMessage = emptyMessage;
        }
    }

    private sealed class RowView
    {
        internal readonly RectTransform Root;
        internal readonly Image Icon;
        internal readonly Text NameText;
        internal readonly Text CostText;

        internal RowView(RectTransform root, Image icon, Text nameText, Text costText)
        {
            Root = root;
            Icon = icon;
            NameText = nameText;
            CostText = costText;
        }
    }

    private readonly struct DisplayEntry
    {
        internal readonly Sprite Icon;
        internal readonly string Name;
        internal readonly string CostText;
        internal readonly Color32 CostColor;

        internal DisplayEntry(Sprite icon, string name, string costText, Color32 costColor)
        {
            Icon = icon;
            Name = name;
            CostText = costText;
            CostColor = costColor;
        }
    }

    private static readonly VendorSpec[] Specs =
    {
        new VendorSpec("Ant/Ant_Merchant_left/Shop Pin", "猎手小径商贩", null,
            new[] { "MetAntMerchant" },
            new[] { "Ant Merchant Curve Claws Tool", "Ant Merchant Fractured Mask Tool", "Ant Merchant Shard Pouch" }),
        new VendorSpec("Belltown/Belltown/Pin Layout/Shop Pin", "钟心镇商店", "Bellhart Stock",
            new[] { "MetBelltownShopkeep" }),
        new VendorSpec("Bonetown/Bonetown/Pin Layout/Shop Pin", "骸底镇商贩", "Bonebottom Peddler Stock",
            new[] { "MetBoneBottomShopKeep" }),
        new VendorSpec("Dock/Room_Forge_right/Shop Pin", "锻造之女", "Forgedaughter Stock",
            new[] { "MetForgeDaughter", "MetForgeDaughterAct3" }),
        new VendorSpec("Pharloom_Bay/Bay_01_Main/Pin Layout/Shop Pin", "海湾商贩", "Bay Shopkeeper Stock",
            new[] { "bayShopkeep_met" }),
        new VendorSpec("Song/Song_Enclave/Shop Pin", "圣歌盟地商贩", "City Merchant Stock",
            new[] { "MetCityMerchantEnclave", "MetCityMerchantEnclaveAct3" }),
        new VendorSpec("Under/Under_17_top/Shop Pin", "建筑师", "Architect Stock",
            new[] { "MetArchitect", "MetArchitectAct3" }),
        new VendorSpec("Wilds/Bone_East_10_Room/Pin Layout/Shop Pin", "朝圣者休憩所商贩", "Pilgrims Rest Stock",
            new[] { "MetPilgrimsRestShop" }),
        new VendorSpec("Library/Library_08/Shop Pin (1)", "圣物馆长", null,
            new[] { "LibrarianAskedForRelic", "LibrarianMetAct3" },
            null, "回收圣物（无在售商品）"),
        new VendorSpec("Blasted_Steps/Coral_42_top/Shop Pin Grindle", "格林德尔", "Grindle Stock",
            new[] { "SeenGrindleShop", "metGrindleAct3" }),
    };

    private static VendorShopPreview activeInstance;
    private readonly BepInEx.Logging.ManualLogSource log;
    private readonly Dictionary<string, ShopItemList> stockCache = new Dictionary<string, ShopItemList>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ShopItem> itemCache = new Dictionary<string, ShopItem>(StringComparer.OrdinalIgnoreCase);
    private readonly List<DisplayEntry> entries = new List<DisplayEntry>();
    private readonly List<RowView> rows = new List<RowView>();

    private bool attemptedBundleLoad;
    private AsyncOperationHandle<IAssetBundleResource> bundleHandle;
    private bool hasBundleHandle;

    private readonly Canvas canvas;
    private readonly RectTransform panel;
    private readonly FrameStroke border;
    private readonly Text titleText;
    private readonly RectTransform divider;
    private readonly Text emptyText;
    private readonly Font uiFont;

    private float currentPanelHeight = 90f;

    internal bool IsVisible => canvas && canvas.enabled;

    internal VendorShopPreview(BepInEx.Logging.ManualLogSource log)
    {
        this.log = log;
        activeInstance = this;
        uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        var host = new GameObject("BetterCompass Vendor Preview", typeof(RectTransform));
        UnityEngine.Object.DontDestroyOnLoad(host);
        canvas = host.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 55;

        panel = CreateRect(host.transform, "Panel");
        panel.anchorMin = panel.anchorMax = Vector2.zero;
        panel.pivot = new Vector2(0f, 0.5f);
        var bg = panel.gameObject.AddComponent<Image>();
        bg.color = BgColor;
        bg.raycastTarget = false;

        border = CreateRect(panel, "Border").gameObject.AddComponent<FrameStroke>();
        border.color = RimColor;
        border.raycastTarget = false;

        var titleNode = CreateRect(panel, "Title");
        titleNode.anchorMin = new Vector2(0f, 1f);
        titleNode.anchorMax = new Vector2(1f, 1f);
        titleNode.pivot = new Vector2(0.5f, 1f);
        titleText = titleNode.gameObject.AddComponent<Text>();
        titleText.font = uiFont;
        titleText.fontStyle = FontStyle.Bold;
        titleText.alignment = TextAnchor.MiddleLeft;
        titleText.color = TitleColor;
        titleText.raycastTarget = false;

        divider = CreateRect(panel, "Divider");
        divider.anchorMin = new Vector2(0f, 1f);
        divider.anchorMax = new Vector2(1f, 1f);
        divider.pivot = new Vector2(0.5f, 1f);
        var divImg = divider.gameObject.AddComponent<Image>();
        divImg.color = DividerColor;
        divImg.raycastTarget = false;

        var emptyNode = CreateRect(panel, "Empty");
        emptyNode.anchorMin = new Vector2(0f, 1f);
        emptyNode.anchorMax = new Vector2(1f, 1f);
        emptyNode.pivot = new Vector2(0.5f, 1f);
        emptyText = emptyNode.gameObject.AddComponent<Text>();
        emptyText.font = uiFont;
        emptyText.alignment = TextAnchor.MiddleCenter;
        emptyText.color = MutedColor;
        emptyText.raycastTarget = false;

        canvas.enabled = false;
    }

    internal void ShowForVendor(string pinPath, Vector2 pinScreenPos, Rect mapDisplayRect)
    {
        EnsureAssetsLoaded();

        var spec = FindSpec(pinPath);
        string title = spec != null ? spec.Title : "商贩";
        string emptyMsg;

        entries.Clear();
        if (spec == null)
        {
            emptyMsg = "暂无商店数据";
        }
        else if (!IsVendorMet(spec))
        {
            emptyMsg = "未解锁（需先与商贩对话）";
        }
        else if (string.IsNullOrEmpty(spec.StockAssetName) && spec.ExplicitItemNames == null)
        {
            emptyMsg = spec.EmptyMessage;
        }
        else
        {
            CollectAvailableItems(spec, entries, out int totalItems, out int purchasedItems);
            if (totalItems == 0)
                emptyMsg = "商店数据未加载";
            else if (purchasedItems >= totalItems)
                emptyMsg = "已全部买完";
            else
                emptyMsg = "未解锁";
        }

        float scale = Mathf.Max(0.5f, Screen.height / 1080f);
        float w = PanelWidthAt1080p * scale;
        float pad = PaddingAt1080p * scale;
        float headerH = HeaderHeightAt1080p * scale;
        float rowH = RowHeightAt1080p * scale;

        int rowCount = entries.Count;
        float contentH = rowCount > 0 ? rowCount * rowH : rowH;
        float h = headerH + pad * 2f + contentH + 4f * scale;
        currentPanelHeight = h;

        panel.sizeDelta = new Vector2(w, h);
        border.Size(new Vector2(w, h), 1.5f * scale);

        titleText.text = rowCount > 0 ? $"{title} ({rowCount})" : title;
        titleText.fontSize = Mathf.Max(11, Mathf.RoundToInt(16f * scale));
        var titleRt = titleText.rectTransform;
        titleRt.offsetMin = new Vector2(pad, -(pad + headerH));
        titleRt.offsetMax = new Vector2(-pad, -pad);

        divider.offsetMin = new Vector2(pad, -(pad + headerH + 2f * scale));
        divider.offsetMax = new Vector2(-pad, -(pad + headerH));

        if (rowCount == 0)
        {
            emptyText.text = emptyMsg;
            emptyText.fontSize = Mathf.Max(10, Mathf.RoundToInt(14f * scale));
            var emptyRt = emptyText.rectTransform;
            emptyRt.offsetMin = new Vector2(pad, -(pad + headerH + 4f * scale + rowH));
            emptyRt.offsetMax = new Vector2(-pad, -(pad + headerH + 4f * scale));
            emptyText.gameObject.SetActive(true);
        }
        else
        {
            emptyText.gameObject.SetActive(false);
        }

        for (int i = 0; i < rowCount; i++)
        {
            if (i == rows.Count)
                rows.Add(CreateRow());
            var row = rows[i];
            var item = entries[i];

            float top = pad + headerH + 4f * scale + i * rowH;
            row.Root.offsetMin = new Vector2(pad, -(top + rowH));
            row.Root.offsetMax = new Vector2(-pad, -top);

            float iconSize = 24f * scale;
            var iconRt = row.Icon.rectTransform;
            iconRt.anchoredPosition = new Vector2(iconSize * 0.5f, 0f);
            iconRt.sizeDelta = new Vector2(iconSize, iconSize);
            row.Icon.sprite = item.Icon;
            row.Icon.enabled = item.Icon != null;

            float nameLeft = iconSize + 8f * scale;
            float costWidth = 104f * scale;
            row.NameText.text = item.Name;
            row.NameText.fontSize = Mathf.Max(10, Mathf.RoundToInt(14f * scale));
            row.NameText.rectTransform.offsetMin = new Vector2(nameLeft, 0f);
            row.NameText.rectTransform.offsetMax = new Vector2(-costWidth - 4f * scale, 0f);

            row.CostText.text = item.CostText;
            row.CostText.color = item.CostColor;
            row.CostText.fontSize = Mathf.Max(10, Mathf.RoundToInt(13f * scale));
            row.CostText.rectTransform.offsetMin = new Vector2(w - pad * 2f - costWidth, 0f);
            row.CostText.rectTransform.offsetMax = Vector2.zero;

            if (!row.Root.gameObject.activeSelf)
                row.Root.gameObject.SetActive(true);
        }

        for (int i = rowCount; i < rows.Count; i++)
            if (rows[i].Root.gameObject.activeSelf)
                rows[i].Root.gameObject.SetActive(false);

        UpdatePosition(pinScreenPos, mapDisplayRect);
        canvas.enabled = true;
    }

    internal void UpdatePosition(Vector2 pinScreenPos, Rect mapDisplayRect)
    {
        if (!panel)
            return;
        float scale = Mathf.Max(0.5f, Screen.height / 1080f);
        float w = panel.sizeDelta.x;
        float h = currentPanelHeight;
        float gap = HorizontalGapAt1080p * scale;
        float margin = ScreenMarginAt1080p * scale;

        float mapCenterX = mapDisplayRect.width > 1f
            ? mapDisplayRect.x + mapDisplayRect.width * 0.5f
            : Screen.width * 0.5f;

        // Left half or center -> open to the RIGHT; right half -> open to the LEFT.
        bool placeRight = pinScreenPos.x <= mapCenterX;
        float x = placeRight ? pinScreenPos.x + gap : pinScreenPos.x - gap - w;
        x = Mathf.Clamp(x, margin, Mathf.Max(margin, Screen.width - margin - w));

        float halfH = h * 0.5f;
        float y = Mathf.Clamp(pinScreenPos.y, margin + halfH, Mathf.Max(margin + halfH, Screen.height - margin - halfH));
        panel.anchoredPosition = new Vector2(x, y);
    }

    internal static bool TryGetShopItemVisual(string shopItemName, out Sprite sprite, out string displayName)
    {
        sprite = null;
        displayName = null;
        var inst = activeInstance;
        if (inst == null || string.IsNullOrEmpty(shopItemName))
            return false;
        inst.EnsureAssetsLoaded();
        if (!inst.itemCache.TryGetValue(shopItemName, out var item) || !item)
            return false;
        try
        {
            sprite = item.ItemSprite;
            displayName = item.DisplayName;
            return sprite != null;
        }
        catch
        {
            return false;
        }
    }

    internal void Hide()
    {
        if (canvas)
            canvas.enabled = false;
    }

    private void CollectAvailableItems(VendorSpec spec, List<DisplayEntry> target, out int totalItems, out int purchasedItems)
    {
        target.Clear();
        totalItems = 0;
        purchasedItems = 0;
        if (spec == null)
            return;

        if (!string.IsNullOrEmpty(spec.StockAssetName))
        {
            if (stockCache.TryGetValue(spec.StockAssetName, out var list) && list && list.ShopItems != null)
            {
                var items = list.ShopItems;
                for (int i = 0; i < items.Length; i++)
                    TryAddShopItem(items[i], target, ref totalItems, ref purchasedItems);
            }
            return;
        }

        if (spec.ExplicitItemNames != null)
        {
            for (int i = 0; i < spec.ExplicitItemNames.Length; i++)
            {
                if (itemCache.TryGetValue(spec.ExplicitItemNames[i], out var item))
                    TryAddShopItem(item, target, ref totalItems, ref purchasedItems);
            }
        }
    }

    private static void TryAddShopItem(ShopItem item, List<DisplayEntry> target, ref int totalItems, ref int purchasedItems)
    {
        if (!item)
            return;
        totalItems++;
        try
        {
            if (item.IsPurchased)
            {
                purchasedItems++;
                return;
            }
            if (!item.IsAvailable)
                return;
            string name = item.DisplayName;
            if (string.IsNullOrWhiteSpace(name))
                name = item.name;
            Sprite icon = item.ItemSprite;
            int cost = item.Cost;
            Color32 costColor = item.CurrencyType == CurrencyType.Shard ? ShardColor : MoneyColor;
            string currencyLabel = item.CurrencyType == CurrencyType.Shard ? "碎片" : "念珠";
            string costStr = cost > 0
                ? string.Concat(cost.ToString(CultureInfo.InvariantCulture), " ", currencyLabel)
                : "";
            if (item.RequiredItem && item.RequiredItemAmount > 0)
            {
                string reqName = item.RequiredItem.GetDisplayName(CollectableItem.ReadSource.Inventory);
                if (string.IsNullOrWhiteSpace(reqName))
                    reqName = item.RequiredItem.name;
                string reqPart = $"+{item.RequiredItemAmount} {reqName}";
                costStr = string.IsNullOrEmpty(costStr) ? reqPart : $"{costStr} {reqPart}";
            }
            target.Add(new DisplayEntry(icon, name, costStr, costColor));
        }
        catch
        {
            // Skip any item whose runtime condition throws before PlayerData is ready.
        }
    }

    private void EnsureAssetsLoaded()
    {
        IndexLoadedAssets();
        if (stockCache.Count >= 8 && itemCache.ContainsKey("Ant Merchant Curve Claws Tool"))
            return;
        if (attemptedBundleLoad)
            return;
        attemptedBundleLoad = true;

        try
        {
            // First check if shopitems bundle is already loaded in memory.
            foreach (var b in AssetBundle.GetAllLoadedAssetBundles())
            {
                if (!b || b.name == null || b.name.IndexOf("shopitems", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                IndexBundle(b);
                if (stockCache.Count >= 8)
                    return;
            }

            // Load via Unity's own Addressables ResourceManager so it shares ref-counting with the game.
            IResourceLocation bundleLoc = FindShopItemsBundleLocation();
            if (bundleLoc != null)
            {
                bundleHandle = Addressables.LoadAssetAsync<IAssetBundleResource>(bundleLoc);
                hasBundleHandle = true;
                var res = bundleHandle.WaitForCompletion();
                var bundle = res?.GetAssetBundle();
                if (bundle)
                    IndexBundle(bundle);
            }
            log?.LogInfo($"VendorShopPreview: loaded {stockCache.Count} stocks, {itemCache.Count} items (locFound={bundleLoc != null}).");
        }
        catch (Exception e)
        {
            log?.LogWarning($"VendorShopPreview: failed to load shopitems bundle: {e.Message}");
        }
    }

    private static IResourceLocation FindShopItemsBundleLocation()
    {
        // Pass 1: fast string-key lookup across all IResourceLocator implementations (including Unity 6 ContentCatalogData.ResourceLocator).
        foreach (var locator in Addressables.ResourceLocators)
        {
            if (locator == null)
                continue;
            foreach (var key in locator.Keys)
            {
                if (key is string s && s.IndexOf("shopitems", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (locator.Locate(key, null, out var locs) && locs != null)
                    {
                        for (int i = 0; i < locs.Count; i++)
                        {
                            var found = MatchShopItemsBundle(locs[i], 0);
                            if (found != null)
                                return found;
                        }
                    }
                }
            }
        }

        // Pass 2: probe known shop scene keys whose dependencies include shopitems.bundle.
        string[] probeKeys =
        {
            "Bone_East_10_Room", "Belltown", "Bonetown", "Room_Forge",
            "Song_Enclave", "Under_17", "Coral_42", "Ant_Merchant"
        };
        foreach (var locator in Addressables.ResourceLocators)
        {
            if (locator == null)
                continue;
            foreach (var key in locator.Keys)
            {
                if (key is not string s)
                    continue;
                bool match = false;
                for (int p = 0; p < probeKeys.Length; p++)
                {
                    if (s.IndexOf(probeKeys[p], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        match = true;
                        break;
                    }
                }
                if (!match)
                    continue;
                if (locator.Locate(key, null, out var locs) && locs != null)
                {
                    for (int i = 0; i < locs.Count; i++)
                    {
                        var found = MatchShopItemsBundle(locs[i], 0);
                        if (found != null)
                            return found;
                    }
                }
            }
        }
        return null;
    }

    private static IResourceLocation MatchShopItemsBundle(IResourceLocation loc, int depth)
    {
        if (loc == null || depth > 3)
            return null;
        if (IsShopItemsBundle(loc))
            return loc;
        if (loc.HasDependencies && loc.Dependencies != null)
        {
            var deps = loc.Dependencies;
            for (int i = 0; i < deps.Count; i++)
            {
                var found = MatchShopItemsBundle(deps[i], depth + 1);
                if (found != null)
                    return found;
            }
        }
        return null;
    }

    private static bool IsShopItemsBundle(IResourceLocation loc) =>
        !string.IsNullOrEmpty(loc.InternalId) &&
        loc.InternalId.IndexOf("shopitems", StringComparison.OrdinalIgnoreCase) >= 0 &&
        loc.InternalId.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase) &&
        (loc.ResourceType == typeof(IAssetBundleResource) || loc.ResourceType == typeof(object));

    private void IndexBundle(AssetBundle bundle)
    {
        foreach (var list in bundle.LoadAllAssets<ShopItemList>())
            if (list && !string.IsNullOrEmpty(list.name))
                stockCache[list.name] = list;
        foreach (var item in bundle.LoadAllAssets<ShopItem>())
            if (item && !string.IsNullOrEmpty(item.name))
                itemCache[item.name] = item;
    }

    private void IndexLoadedAssets()
    {
        foreach (var list in Resources.FindObjectsOfTypeAll<ShopItemList>())
            if (list && !string.IsNullOrEmpty(list.name) && !stockCache.ContainsKey(list.name))
                stockCache[list.name] = list;
        foreach (var item in Resources.FindObjectsOfTypeAll<ShopItem>())
            if (item && !string.IsNullOrEmpty(item.name) && !itemCache.ContainsKey(item.name))
                itemCache[item.name] = item;
    }

    private static bool IsVendorMet(VendorSpec spec)
    {
        var pd = PlayerData.instance;
        if (pd == null || spec.MetPlayerDataBools == null || spec.MetPlayerDataBools.Length == 0)
            return true;
        for (int i = 0; i < spec.MetPlayerDataBools.Length; i++)
        {
            try
            {
                if (pd.GetVariable<bool>(spec.MetPlayerDataBools[i]))
                    return true;
            }
            catch
            {
                // Ignore unknown bool names on older/newer game builds.
            }
        }
        return false;
    }

    private static VendorSpec FindSpec(string pinPath)
    {
        if (string.IsNullOrEmpty(pinPath))
            return null;
        for (int i = 0; i < Specs.Length; i++)
            if (string.Equals(Specs[i].PinPath, pinPath, StringComparison.OrdinalIgnoreCase))
                return Specs[i];
        return null;
    }

    private RowView CreateRow()
    {
        var root = CreateRect(panel, "Row");
        root.anchorMin = new Vector2(0f, 1f);
        root.anchorMax = new Vector2(1f, 1f);
        root.pivot = new Vector2(0.5f, 1f);

        var iconNode = CreateRect(root, "Icon");
        iconNode.anchorMin = iconNode.anchorMax = new Vector2(0f, 0.5f);
        iconNode.pivot = new Vector2(0.5f, 0.5f);
        var icon = iconNode.gameObject.AddComponent<Image>();
        icon.preserveAspect = true;
        icon.useSpriteMesh = true;
        icon.raycastTarget = false;

        var nameNode = CreateRect(root, "Name");
        nameNode.anchorMin = Vector2.zero;
        nameNode.anchorMax = Vector2.one;
        var nameText = nameNode.gameObject.AddComponent<Text>();
        nameText.font = uiFont;
        nameText.alignment = TextAnchor.MiddleLeft;
        nameText.color = ItemNameColor;
        nameText.horizontalOverflow = HorizontalWrapMode.Wrap;
        nameText.verticalOverflow = VerticalWrapMode.Truncate;
        nameText.raycastTarget = false;

        var costNode = CreateRect(root, "Cost");
        costNode.anchorMin = Vector2.zero;
        costNode.anchorMax = Vector2.one;
        var costText = costNode.gameObject.AddComponent<Text>();
        costText.font = uiFont;
        costText.alignment = TextAnchor.MiddleRight;
        costText.color = MoneyColor;
        costText.horizontalOverflow = HorizontalWrapMode.Overflow;
        costText.raycastTarget = false;

        return new RowView(root, icon, nameText, costText);
    }

    private static RectTransform CreateRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        if (parent)
            rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.one * 0.5f;
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;
        return rt;
    }

    public void Dispose()
    {
        if (activeInstance == this)
            activeInstance = null;
        Hide();
        if (canvas)
            UnityEngine.Object.Destroy(canvas.gameObject);
        if (hasBundleHandle && bundleHandle.IsValid())
        {
            Addressables.Release(bundleHandle);
            hasBundleHandle = false;
        }
        stockCache.Clear();
        itemCache.Clear();
    }
}
