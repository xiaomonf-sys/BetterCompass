using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace BetterCompass;

internal sealed class CustomMapMarkerController : IDisposable
{
    private const float HoverScale = 1.28f;
    private const float HoverSpeed = 18f;
    private const float MinHitRadiusAt1080p = 18f;
    private const float HitBoundsPadding = 1.18f;
    private const float WheelOuterRadiusAt1080p = 104f;
    private const float WheelInnerRadiusAt1080p = 26f;
    private const float WheelIconRadiusAt1080p = 66f;
    private const float WheelIconSizeAt1080p = 42f;
    private const float WheelDeadzoneAt1080p = 22f;
    private const float TargetMarkerWorldSize = 0.42f;

    private static readonly AccessTools.FieldRef<GameMap, bool> GameMapZoomed =
        AccessTools.FieldRefAccess<GameMap, bool>("isZoomed");
    private static readonly AccessTools.FieldRef<GameMap, InventoryMapManager> GameMapManager =
        AccessTools.FieldRefAccess<GameMap, InventoryMapManager>("mapManager");
    private static readonly AccessTools.FieldRef<GameMap, Transform> GameMapMarkerParent =
        AccessTools.FieldRefAccess<GameMap, Transform>("markerParent");
    private static readonly AccessTools.FieldRef<GameMap, GameObject[]> GameMapMarkerTemplates =
        AccessTools.FieldRefAccess<GameMap, GameObject[]>("mapMarkerTemplates");
    private static readonly AccessTools.FieldRef<InventoryMapManager, bool> ManagerZoomed =
        AccessTools.FieldRefAccess<InventoryMapManager, bool>("isZoomed");
    private static readonly AccessTools.FieldRef<InventoryMapManager, Camera> ManagerCamera =
        AccessTools.FieldRefAccess<InventoryMapManager, Camera>("mapCamera");

    private sealed class MarkerDefinition
    {
        internal readonly string ItemName;
        internal readonly string FallbackLabel;
        internal readonly float CenterAngleDeg;
        internal readonly bool FromFleaPin;
        internal readonly bool IsQuestionMark;
        internal readonly string ShopItemSource;
        internal Sprite Sprite;
        internal string DisplayName;

        internal MarkerDefinition(string itemName, string fallbackLabel, float centerAngleDeg,
            bool fromFleaPin = false, string shopItemSource = null, bool isQuestionMark = false)
        {
            ItemName = itemName;
            FallbackLabel = fallbackLabel;
            CenterAngleDeg = centerAngleDeg;
            FromFleaPin = fromFleaPin;
            ShopItemSource = shopItemSource;
            IsQuestionMark = isQuestionMark;
            DisplayName = fallbackLabel;
        }
    }

    private sealed class MarkerInstance
    {
        internal readonly int TypeIndex;
        internal readonly Vector2 LocalPos;
        internal GameObject Root;
        internal Transform Transform;
        internal SpriteRenderer Renderer;
        internal Vector3 BaseScale;
        internal float HoverFactor = 1f;

        internal MarkerInstance(int typeIndex, Vector2 localPos)
        {
            TypeIndex = typeIndex;
            LocalPos = localPos;
        }
    }

    private readonly MarkerDefinition[] definitions =
    {
        new MarkerDefinition("Tool Metal", "制造金属", 90f - 0f * (360f / 7f)),
        new MarkerDefinition("Simple Key", "简易钥匙", 90f - 1f * (360f / 7f)),
        new MarkerDefinition("Crest Socket Unlocker", "忆境纪念盒", 90f - 2f * (360f / 7f)),
        new MarkerDefinition("Silk Grub", "噬丝虫", 90f - 3f * (360f / 7f)),
        new MarkerDefinition("Flea", "跳蚤", 90f - 4f * (360f / 7f), fromFleaPin: true),
        new MarkerDefinition("Mask Shard", "面具碎片", 90f - 5f * (360f / 7f), shopItemSource: "Bonebottom Mask Shard"),
        new MarkerDefinition("UnknownArea", "未知区域", 90f - 6f * (360f / 7f), isQuestionMark: true),
    };

    private Sprite questionMarkSprite;
    private Texture2D questionMarkTexture;

    private readonly string storePath;
    private readonly BepInEx.Logging.ManualLogSource log;
    private readonly Dictionary<int, List<MarkerInstance>> markersBySlot = new Dictionary<int, List<MarkerInstance>>();
    private readonly RadialWheelView wheelView;

    private GameMap trackedMap;
    private Transform trackedMarkerParent;
    private GameObject markerContainer;
    private int templateLayer;
    private int templateSortingLayerId;
    private int templateSortingOrder = 10;
    private float baseMarkerSize = TargetMarkerWorldSize;
    private int appliedSizePercent = 80;
    private int activeSlot = -1;
    private bool storeLoaded;

    private bool wheelOpen, padWheel;
    private MarkerInstance pressedMarker;
    private bool wheelHandledThisPress;
    private Vector2 wheelCenterScreen;
    private Vector2 pendingMarkerLocalPos;
    private int selectedSector = -1;

    internal CustomMapMarkerController(BepInEx.Logging.ManualLogSource log)
    {
        this.log = log;
        storePath = Path.Combine(Paths.ConfigPath, "BetterCompass.CustomMarkers.txt");
        wheelView = new RadialWheelView(definitions.Length);
    }

    internal bool Update(GameManager gm, GameMap map, KeyCode extraModifier, int markerSizePercent,
        bool inventoryOpen, bool quickMapOpen, out bool consumedRightClick, out bool wheelActive)
    {
        consumedRightClick = false;
        wheelActive = false;

        if (!gm || !map)
        {
            CloseWheel();
            ResetHoverAndCursor();
            return false;
        }

        EnsureLoaded();
        EnsureDefinitionsResolved();

        bool changed = false;
        if (trackedMap != map)
        {
            BindMap(map);
            changed = true;
        }

        int slot = gm.profileID;
        if (slot != activeSlot)
        {
            if (activeSlot >= 0)
                DestroySlotObjects(activeSlot);
            activeSlot = slot;
            appliedSizePercent = Mathf.Clamp(markerSizePercent, 40, 160);
            RebuildSlotObjects(slot);
            changed = true;
        }
        else if (appliedSizePercent != Mathf.Clamp(markerSizePercent, 40, 160))
        {
            appliedSizePercent = Mathf.Clamp(markerSizePercent, 40, 160);
            RefreshSlotScales(slot);
            changed = true;
        }

        bool middleHeld = Input.GetMouseButton(2) || Input.GetKey(KeyCode.Mouse2);
        if (!middleHeld)
            wheelHandledThisPress = false;

        var manager = GameMapManager(map);
        bool onMapPane = inventoryOpen && manager && manager.isActiveAndEnabled;
        bool mapZoomed = onMapPane && map.gameObject.activeInHierarchy && (GameMapZoomed(map) || ManagerZoomed(manager));
        bool showOnGameMap = !CollectableItemManager.IsInHiddenMode() && (mapZoomed || quickMapOpen);

        if (markerContainer && markerContainer.activeSelf != showOnGameMap)
            markerContainer.SetActive(showOnGameMap);

        if (!mapZoomed || !Application.isFocused)
        {
            if (inventoryOpen && Input.GetMouseButtonDown(2))
            {
                log?.LogInfo(
                    $"CustomMarker middle-click ignored: onMapPane={onMapPane}, mapZoomed={mapZoomed}, active={map.gameObject.activeInHierarchy}, gmZoom={GameMapZoomed(map)}, mgrZoom={(manager ? ManagerZoomed(manager) : false)}");
            }
            CloseWheel();
            ResetHoverAndCursor();
            return changed;
        }

        bool altHeld = MapCursor.ModifierHeld(extraModifier);
        if (padWheel && !GamepadMapCursor.WheelOpen) CloseWheel();
        MapCursor.Set(CursorUser.Markers, altHeld || wheelOpen && !padWheel);

        var cam = ManagerCamera(manager);
        if (!cam || !cam.isActiveAndEnabled)
            cam = GameCameras.SilentInstance?.hudCamera;

        if (!cam)
        {
            GamepadMapCursor.CancelMarker();
            if (padWheel) CloseWheel();
        }
        bool pointerReady = MapCursor.Ready && cam != null;

        if (GamepadMapCursor.IsActive && cam && (!wheelOpen || padWheel))
        {
            var point = GamepadMapCursor.Position;
            if (!padWheel && markersBySlot.TryGetValue(slot, out var snapList))
            {
                for (int i = 0; i < snapList.Count; i++)
                {
                    var m = snapList[i];
                    if (m.Root && m.Root.activeInHierarchy &&
                        MapScreenProjection.TryWorldToScreen(cam, m.Root.transform.position, out var ms))
                        GamepadMapCursor.OfferSnap(ms);
                }
            }
            var hit = FindHoveredMarker(slot, cam, point);
            var pad = GamepadMapCursor.Marker(hit != null, definitions.Length);
            if (pad.MarkerPressed) pressedMarker = hit;
            if (pad.Delete && pressedMarker?.Root && markersBySlot[slot].Contains(pressedMarker))
            {
                RemoveMarker(slot, pressedMarker);
                hit = null;
                changed = true;
            }
            if (pad.WheelOpen && !padWheel && TryScreenToMarkerLocal(cam, point, out pendingMarkerLocalPos))
            {
                wheelOpen = padWheel = true;
                SyncWheelSprites();
                wheelView.Show(point, PixelScale(), centered: true);
            }
            wheelActive = padWheel;
            if (padWheel && !pad.WheelOpen)
            {
                CloseWheel();
                if (pad.Placement >= 0)
                {
                    AddMarker(slot, pad.Placement, pendingMarkerLocalPos);
                    changed = true;
                }
            }
            if (padWheel)
                wheelView.UpdateSelection(pad.Sector, pad.Sector < 0 ? "取消" : definitions[pad.Sector].DisplayName,
                    Time.unscaledDeltaTime);
            UpdateHoverScales(slot, padWheel ? null : hit, Time.unscaledDeltaTime);
            return changed;
        }

        // Middle mouse button opens/controls the radial wheel when cursor is summoned.
        if (!wheelOpen)
        {
            if (pointerReady && middleHeld && !wheelHandledThisPress)
            {
                Vector2 mouse = Input.mousePosition;
                if (TryScreenToMarkerLocal(cam, mouse, out var localPos))
                {
                    wheelOpen = true;
                    wheelHandledThisPress = true;
                    wheelCenterScreen = mouse;
                    pendingMarkerLocalPos = localPos;
                    selectedSector = -1;
                    SyncWheelSprites();
                    wheelView.Show(wheelCenterScreen, PixelScale());
                    ResetHoverScales(immediate: false, dt: Time.unscaledDeltaTime);
                    wheelActive = true;
                    return changed;
                }
            }
        }
        else
        {
            wheelActive = true;
            if (!middleHeld)
            {
                int chosen = selectedSector;
                Vector2 placePos = pendingMarkerLocalPos;
                CloseWheel();
                if (chosen >= 0 && chosen < definitions.Length)
                {
                    AddMarker(slot, chosen, placePos);
                    changed = true;
                }
                if (!altHeld)
                    MapCursor.Set(CursorUser.Markers, false);
                return changed;
            }

            float scale = PixelScale();
            selectedSector = ComputeSelectedSector(wheelCenterScreen, Input.mousePosition, WheelDeadzoneAt1080p * scale);
            string label = selectedSector >= 0 ? definitions[selectedSector].DisplayName : "取消";
            wheelView.UpdateSelection(selectedSector, label, Time.unscaledDeltaTime);
            ResetHoverScales(immediate: false, dt: Time.unscaledDeltaTime);
            return changed;
        }

        // Hover feedback & right-click deletion for custom markers (when wheel is closed).
        MarkerInstance hovered = null;
        if (altHeld && pointerReady)
            hovered = FindHoveredMarker(slot, cam, Input.mousePosition);

        if (hovered != null && Input.GetMouseButtonDown(1))
        {
            RemoveMarker(slot, hovered);
            consumedRightClick = true;
            changed = true;
            hovered = null;
        }

        UpdateHoverScales(slot, hovered, Time.unscaledDeltaTime);
        return changed;
    }

    internal void CollectMinimapSprites(GameMap map, List<MapSprite> target)
    {
        if (!map || activeSlot < 0 || !markersBySlot.TryGetValue(activeSlot, out var list) || list.Count == 0)
            return;

        EnsureDefinitionsResolved();
        var root = map.transform;
        var parent = trackedMap == map && trackedMarkerParent ? trackedMarkerParent : root;
        var parentMatrix = MapSprite.ToMap(parent, root);

        for (int i = 0; i < list.Count; i++)
        {
            var marker = list[i];
            if (marker.TypeIndex < 0 || marker.TypeIndex >= definitions.Length)
                continue;
            var sprite = definitions[marker.TypeIndex].Sprite;
            if (!sprite)
                continue;
            if (!marker.Renderer)
                SpawnMarkerObject(marker);
            if (!marker.Renderer)
                continue;
            var scale = marker.BaseScale.sqrMagnitude > 0f ? marker.BaseScale : ComputeMarkerScale(sprite);
            var matrix = parentMatrix * Matrix4x4.TRS(new Vector3(marker.LocalPos.x, marker.LocalPos.y, 0f),
                Quaternion.identity, scale);
            target.Add(new MapSprite(marker.Renderer, sprite, Color.white, matrix, 3));
        }
    }

    internal void ResetHoverAndCursor()
    {
        if (GamepadMapCursor.MarkerInProgress) GamepadMapCursor.CancelMarker();
        if (padWheel) CloseWheel();
        MapCursor.Set(CursorUser.Markers, false);
        ResetHoverScales(immediate: true, dt: 0f);
    }

    private void CloseWheel()
    {
        if (!wheelOpen)
            return;
        padWheel = wheelOpen = false;
        selectedSector = -1;
        wheelView.Hide();
    }

    private void BindMap(GameMap map)
    {
        if (markerContainer)
            UnityEngine.Object.Destroy(markerContainer);
        markerContainer = null;
        trackedMap = map;
        trackedMarkerParent = null;
        baseMarkerSize = TargetMarkerWorldSize;

        if (!map)
            return;

        var parent = GameMapMarkerParent(map);
        var templates = GameMapMarkerTemplates(map);
        if (!parent && templates != null)
        {
            for (int i = 0; i < templates.Length; i++)
            {
                if (templates[i] && templates[i].transform.parent)
                {
                    parent = templates[i].transform.parent;
                    break;
                }
            }
        }
        trackedMarkerParent = parent ? parent : map.transform;

        if (templates != null)
        {
            for (int i = 0; i < templates.Length; i++)
            {
                var tpl = templates[i];
                if (!tpl || !tpl.TryGetComponent<SpriteRenderer>(out var sr))
                    continue;
                templateLayer = tpl.layer;
                templateSortingLayerId = sr.sortingLayerID;
                templateSortingOrder = sr.sortingOrder + 2;
                break;
            }
        }
        else
        {
            templateLayer = trackedMarkerParent.gameObject.layer;
        }

        // Match the exact visual size of a vanilla Shop Pin on the map.
        var allPins = map.GetComponentsInChildren<MapPin>(true);
        for (int i = 0; i < allPins.Length; i++)
        {
            var pin = allPins[i];
            if (!pin || !pin.gameObject.name.StartsWith("Shop Pin", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!pin.TryGetComponent<SpriteRenderer>(out var pinSr) || !pinSr.sprite)
                continue;
            var pinMat = MapSprite.ToMap(pin.transform, map.transform);
            float pinScaleX = new Vector2(pinMat.m00, pinMat.m10).magnitude;
            float pinScaleY = new Vector2(pinMat.m01, pinMat.m11).magnitude;
            var pinSize = pinSr.sprite.bounds.size;
            float pinVisual = Mathf.Max(pinSize.x * pinScaleX, pinSize.y * pinScaleY);
            var parentMat = MapSprite.ToMap(trackedMarkerParent, map.transform);
            float parentScale = Mathf.Max(0.001f, new Vector2(parentMat.m00, parentMat.m10).magnitude);
            float matched = pinVisual / parentScale;
            if (matched > 0.1f && matched < 2f)
            {
                baseMarkerSize = matched;
                break;
            }
        }

        markerContainer = new GameObject("BetterCompass Custom Markers");
        markerContainer.layer = templateLayer;
        markerContainer.transform.SetParent(trackedMarkerParent, false);
        markerContainer.transform.localPosition = new Vector3(0f, 0f, -0.02f);
        markerContainer.transform.localRotation = Quaternion.identity;
        markerContainer.transform.localScale = Vector3.one;
        markerContainer.SetActive(false);

        if (activeSlot >= 0)
            RebuildSlotObjects(activeSlot);
    }

    private void RebuildSlotObjects(int slot)
    {
        if (!markerContainer || !markersBySlot.TryGetValue(slot, out var list))
            return;
        for (int i = 0; i < list.Count; i++)
            SpawnMarkerObject(list[i]);
    }

    private void DestroySlotObjects(int slot)
    {
        if (!markersBySlot.TryGetValue(slot, out var list))
            return;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Root)
                UnityEngine.Object.Destroy(list[i].Root);
            list[i].Root = null;
            list[i].Transform = null;
            list[i].Renderer = null;
            list[i].HoverFactor = 1f;
        }
    }

    private void SpawnMarkerObject(MarkerInstance marker)
    {
        if (!markerContainer || marker.TypeIndex < 0 || marker.TypeIndex >= definitions.Length)
            return;
        var def = definitions[marker.TypeIndex];
        if (!def.Sprite)
            return;

        if (marker.Root)
            UnityEngine.Object.Destroy(marker.Root);

        var go = new GameObject($"BC_Marker_{def.ItemName}");
        go.layer = templateLayer;
        var t = go.transform;
        t.SetParent(markerContainer.transform, false);
        t.localPosition = new Vector3(marker.LocalPos.x, marker.LocalPos.y, 0f);
        t.localRotation = Quaternion.identity;
        marker.BaseScale = ComputeMarkerScale(def.Sprite);
        t.localScale = marker.BaseScale;

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = def.Sprite;
        sr.color = Color.white;
        sr.sortingLayerID = templateSortingLayerId;
        sr.sortingOrder = templateSortingOrder;

        marker.Root = go;
        marker.Transform = t;
        marker.Renderer = sr;
        marker.HoverFactor = 1f;
    }

    private void RefreshSlotScales(int slot)
    {
        if (!markersBySlot.TryGetValue(slot, out var list))
            return;
        for (int i = 0; i < list.Count; i++)
        {
            var entry = list[i];
            if (entry.TypeIndex < 0 || entry.TypeIndex >= definitions.Length)
                continue;
            var sprite = definitions[entry.TypeIndex].Sprite;
            if (!sprite)
                continue;
            entry.BaseScale = ComputeMarkerScale(sprite);
            if (entry.Transform)
                entry.Transform.localScale = entry.BaseScale * entry.HoverFactor;
        }
    }

    private Vector3 ComputeMarkerScale(Sprite sprite)
    {
        if (!sprite)
            return Vector3.one;
        var size = sprite.bounds.size;
        float maxDim = Mathf.Max(size.x, size.y);
        if (maxDim <= 0.0001f)
            return Vector3.one;
        float s = (baseMarkerSize * (appliedSizePercent / 100f)) / maxDim;
        return new Vector3(s, s, 1f);
    }

    private bool TryScreenToMarkerLocal(Camera cam, Vector2 screenPos, out Vector2 localPos)
    {
        localPos = default;
        if (!cam || !trackedMarkerParent)
            return false;
        if (!MapScreenProjection.TryScreenToWorldOnPlane(cam, screenPos, trackedMarkerParent, out var worldPoint))
            return false;
        Vector3 local = trackedMarkerParent.InverseTransformPoint(worldPoint);
        if (float.IsNaN(local.x) || float.IsNaN(local.y) || float.IsInfinity(local.x) || float.IsInfinity(local.y))
            return false;
        localPos = new Vector2(local.x, local.y);
        return true;
    }

    private void AddMarker(int slot, int typeIndex, Vector2 localPos)
    {
        if (!markersBySlot.TryGetValue(slot, out var list))
        {
            list = new List<MarkerInstance>();
            markersBySlot.Add(slot, list);
        }

        var marker = new MarkerInstance(typeIndex, localPos);
        list.Add(marker);
        SpawnMarkerObject(marker);
        SaveStore();
    }

    private void RemoveMarker(int slot, MarkerInstance marker)
    {
        if (marker.Root)
            UnityEngine.Object.Destroy(marker.Root);
        if (markersBySlot.TryGetValue(slot, out var list))
            list.Remove(marker);
        SaveStore();
    }

    private MarkerInstance FindHoveredMarker(int slot, Camera cam, Vector2 mouseScreen)
    {
        if (!markersBySlot.TryGetValue(slot, out var list) || list.Count == 0)
            return null;

        float minRadius = MinHitRadiusAt1080p * PixelScale();
        MarkerInstance best = null;
        float bestDistSq = float.MaxValue;

        for (int i = 0; i < list.Count; i++)
        {
            var entry = list[i];
            if (!entry.Root || !entry.Root.activeInHierarchy || !entry.Renderer || !entry.Renderer.enabled)
                continue;
            var bounds = entry.Renderer.bounds;
            if (!MapScreenProjection.TryWorldToScreen(cam, entry.Transform.position, out var center))
                continue;
            if (!MapScreenProjection.TryWorldToScreen(cam, bounds.min, out var minS) ||
                !MapScreenProjection.TryWorldToScreen(cam, bounds.max, out var maxS))
                continue;

            float halfW = Mathf.Abs(maxS.x - minS.x) * 0.5f;
            float halfH = Mathf.Abs(maxS.y - minS.y) * 0.5f;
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

    private void UpdateHoverScales(int slot, MarkerInstance hovered, float dt)
    {
        if (!markersBySlot.TryGetValue(slot, out var list))
            return;
        float blend = 1f - Mathf.Exp(-HoverSpeed * Mathf.Clamp(dt, 0f, 0.1f));
        for (int i = 0; i < list.Count; i++)
        {
            var entry = list[i];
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

    private void ResetHoverScales(bool immediate, float dt)
    {
        if (activeSlot < 0 || !markersBySlot.TryGetValue(activeSlot, out var list))
            return;
        if (!immediate)
        {
            UpdateHoverScales(activeSlot, null, dt);
            return;
        }
        for (int i = 0; i < list.Count; i++)
        {
            var entry = list[i];
            if (!entry.Transform || entry.HoverFactor == 1f)
                continue;
            entry.HoverFactor = 1f;
            entry.Transform.localScale = entry.BaseScale;
        }
    }

    private void EnsureDefinitionsResolved()
    {
        bool resolvedAny = false;
        bool hasItemManager = ManagerSingleton<CollectableItemManager>.Instance != null;
        for (int i = 0; i < definitions.Length; i++)
        {
            var def = definitions[i];
            if (def.Sprite)
                continue;
            if (def.IsQuestionMark)
            {
                if (!questionMarkSprite)
                    questionMarkSprite = CreateQuestionMarkSprite(out questionMarkTexture);
                if (questionMarkSprite)
                {
                    def.Sprite = questionMarkSprite;
                    resolvedAny = true;
                }
                continue;
            }
            if (def.FromFleaPin)
            {
                if (trackedMap)
                {
                    var fleaSprite = FindFleaPinSprite(trackedMap);
                    if (fleaSprite)
                    {
                        def.Sprite = fleaSprite;
                        resolvedAny = true;
                    }
                }
                continue;
            }
            if (!string.IsNullOrEmpty(def.ShopItemSource))
            {
                if (VendorShopPreview.TryGetShopItemVisual(def.ShopItemSource, out var shopSprite, out var shopName))
                {
                    def.Sprite = shopSprite;
                    if (!string.IsNullOrWhiteSpace(shopName))
                        def.DisplayName = shopName;
                    resolvedAny = true;
                }
                continue;
            }
            if (!hasItemManager)
                continue;
            try
            {
                var item = CollectableItemManager.GetItemByName(def.ItemName);
                if (!item)
                    continue;
                var icon = item.GetIcon(CollectableItem.ReadSource.Inventory);
                if (icon)
                {
                    def.Sprite = icon;
                    resolvedAny = true;
                }
                string name = item.GetDisplayName(CollectableItem.ReadSource.Inventory);
                if (!string.IsNullOrWhiteSpace(name))
                    def.DisplayName = name;
            }
            catch
            {
                // Retry on a later frame if item manager is still initializing.
            }
        }

        if (resolvedAny && activeSlot >= 0 && markerContainer)
            RebuildSlotObjects(activeSlot);
    }

    private static Sprite FindFleaPinSprite(GameMap map)
    {
        var renderers = map.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            var sr = renderers[i];
            if (!sr || !sr.sprite)
                continue;
            string n = sr.gameObject.name;
            if (n.StartsWith("SavedFlea_", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n, "tamedGiantFlea", StringComparison.OrdinalIgnoreCase))
                return sr.sprite;
        }
        return null;
    }

    private static Sprite CreateQuestionMarkSprite(out Texture2D texture)
    {
        const int size = 128;
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "BetterCompass_QuestionMark",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var pixels = new Color32[size * size];
        Vector2 arcCenter = new Vector2(0f, 0.30f);
        const float arcRadius = 0.33f;
        Vector2 arcEnd = arcCenter + new Vector2(Mathf.Cos(-30f * Mathf.Deg2Rad), Mathf.Sin(-30f * Mathf.Deg2Rad)) * arcRadius;
        Vector2 stemTop = new Vector2(0f, -0.04f);
        Vector2 stemBottom = new Vector2(0f, -0.22f);
        Vector2 dotCenter = new Vector2(0f, -0.55f);
        const float strokeHalf = 0.115f;
        const float outlineWidth = 0.095f;
        const float aa = 0.025f;

        for (int y = 0; y < size; y++)
        {
            float ny = ((y + 0.5f) / size) * 2f - 1f;
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                float nx = ((x + 0.5f) / size) * 2f - 1f;
                var p = new Vector2(nx, ny);

                float dArc = DistToArc(p, arcCenter, arcRadius, -30f, 192f);
                float dDiag = DistToSegment(p, arcEnd, stemTop);
                float dStem = DistToSegment(p, stemTop, stemBottom);
                float dDot = Vector2.Distance(p, dotCenter) - 0.02f;
                float d = Mathf.Min(Mathf.Min(dArc, dDiag), Mathf.Min(dStem, dDot));

                float fill = 1f - SmoothStep01(strokeHalf - aa, strokeHalf + aa, d);
                float outline = 1f - SmoothStep01(strokeHalf + outlineWidth - aa, strokeHalf + outlineWidth + aa, d);
                if (outline <= 0.001f)
                {
                    pixels[row + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float shade = Mathf.Lerp(0.86f, 1f, Mathf.Clamp01((ny + 0.8f) / 1.6f));
                Color fillCol = new Color(1f * shade, 0.94f * shade, 0.80f * shade, 1f);
                Color outCol = new Color(0.08f, 0.055f, 0.07f, 1f);
                Color c = Color.Lerp(outCol, fillCol, fill);
                c.a = outline;
                pixels[row + x] = (Color32)c;
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * 0.5f, size, 0, SpriteMeshType.FullRect);
        sprite.name = "BetterCompass_QuestionMark";
        return sprite;
    }

    private static float SmoothStep01(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq <= 1e-6f)
            return Vector2.Distance(p, a);
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
        return Vector2.Distance(p, a + ab * t);
    }

    private static float DistToArc(Vector2 p, Vector2 center, float radius, float startDeg, float endDeg)
    {
        Vector2 rel = p - center;
        float ang = Mathf.Atan2(rel.y, rel.x) * Mathf.Rad2Deg;
        if (ang < startDeg)
        {
            if (ang + 360f <= endDeg)
                ang += 360f;
        }
        if (ang >= startDeg && ang <= endDeg)
            return Mathf.Abs(rel.magnitude - radius);

        Vector2 pStart = center + new Vector2(Mathf.Cos(startDeg * Mathf.Deg2Rad), Mathf.Sin(startDeg * Mathf.Deg2Rad)) * radius;
        Vector2 pEnd = center + new Vector2(Mathf.Cos(endDeg * Mathf.Deg2Rad), Mathf.Sin(endDeg * Mathf.Deg2Rad)) * radius;
        return Mathf.Min(Vector2.Distance(p, pStart), Vector2.Distance(p, pEnd));
    }

    private void SyncWheelSprites()
    {
        for (int i = 0; i < definitions.Length; i++)
            wheelView.SetSlotVisual(i, definitions[i].Sprite, definitions[i].CenterAngleDeg);
    }

    private int ComputeSelectedSector(Vector2 center, Vector2 current, float deadzone)
    {
        Vector2 delta = current - center;
        if (delta.sqrMagnitude < deadzone * deadzone)
            return -1;
        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        float step = 360f / definitions.Length;
        // Sectors start at Top (90 deg) and go clockwise by `step`.
        float rel = Mathf.Repeat(90f - angle + step * 0.5f, 360f);
        return Mathf.Clamp(Mathf.FloorToInt(rel / step), 0, definitions.Length - 1);
    }

    private static float PixelScale() => Mathf.Max(0.5f, Screen.height / 1080f);

    private int FindTypeIndex(string itemName)
    {
        for (int i = 0; i < definitions.Length; i++)
            if (string.Equals(definitions[i].ItemName, itemName, StringComparison.Ordinal))
                return i;
        return -1;
    }

    private void EnsureLoaded()
    {
        if (storeLoaded)
            return;
        storeLoaded = true;
        markersBySlot.Clear();
        if (!File.Exists(storePath))
            return;
        try
        {
            foreach (var raw in File.ReadAllLines(storePath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                var parts = raw.Split('|');
                if (parts.Length != 4)
                    continue;
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot))
                    continue;
                int typeIndex = FindTypeIndex(parts[1].Trim());
                if (typeIndex < 0)
                    continue;
                if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                    !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                    continue;
                if (!markersBySlot.TryGetValue(slot, out var list))
                {
                    list = new List<MarkerInstance>();
                    markersBySlot.Add(slot, list);
                }
                list.Add(new MarkerInstance(typeIndex, new Vector2(x, y)));
            }
        }
        catch
        {
            // Ignore malformed file; next write will rewrite cleanly.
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
            foreach (var kv in markersBySlot)
            {
                string slotText = kv.Key.ToString(CultureInfo.InvariantCulture);
                foreach (var marker in kv.Value)
                {
                    if (marker.TypeIndex < 0 || marker.TypeIndex >= definitions.Length)
                        continue;
                    lines.Add(string.Concat(
                        slotText, "|",
                        definitions[marker.TypeIndex].ItemName, "|",
                        marker.LocalPos.x.ToString("R", CultureInfo.InvariantCulture), "|",
                        marker.LocalPos.y.ToString("R", CultureInfo.InvariantCulture)));
                }
            }
            File.WriteAllLines(storePath, lines, Encoding.UTF8);
        }
        catch
        {
            // Keep runtime state intact even if config disk write fails.
        }
    }

    public void Dispose()
    {
        CloseWheel();
        ResetHoverAndCursor();
        wheelView.Dispose();
        if (markerContainer)
            UnityEngine.Object.Destroy(markerContainer);
        markerContainer = null;
        if (questionMarkSprite)
            UnityEngine.Object.Destroy(questionMarkSprite);
        questionMarkSprite = null;
        if (questionMarkTexture)
            UnityEngine.Object.Destroy(questionMarkTexture);
        questionMarkTexture = null;
        markersBySlot.Clear();
    }

    private sealed class RadialWheelView
    {
        private static readonly Color32 BgSector = new Color32(24, 17, 21, 224);
        private static readonly Color32 HighlightSector = new Color32(198, 152, 92, 168);
        private static readonly Color32 RimNormal = new Color32(166, 133, 105, 228);
        private static readonly Color32 RimHighlight = new Color32(255, 222, 158, 255);
        private static readonly Color32 CenterDisc = new Color32(18, 13, 16, 236);
        private static readonly Color32 CenterDot = new Color32(255, 226, 177, 240);

        private readonly Canvas canvas;
        private readonly RectTransform root;
        private readonly WheelRingGraphic centerBg, centerDot;
        private readonly WheelRingGraphic[] sectorFills, sectorRims;
        private readonly Image[] icons;
        private readonly float[] iconScales;
        private readonly RectTransform labelBg;
        private readonly Text labelText;
        private readonly int count;
        private float currentScale = 1f;

        internal RadialWheelView(int slotCount)
        {
            count = slotCount;
            var host = new GameObject("BetterCompass Radial Wheel", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(host);
            canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;

            root = CreateRect(host.transform, "WheelRoot");
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = Vector2.one * 0.5f;

            sectorFills = new WheelRingGraphic[count];
            sectorRims = new WheelRingGraphic[count];
            icons = new Image[count];
            iconScales = new float[count];

            float sweep = 360f / count;
            for (int i = 0; i < count; i++)
            {
                float center = 90f - i * sweep;
                float start = center - sweep * 0.5f + 2f;
                float end = center + sweep * 0.5f - 2f;

                var fill = CreateRect(root, $"SectorFill_{i}").gameObject.AddComponent<WheelRingGraphic>();
                fill.raycastTarget = false;
                fill.Configure(WheelInnerRadiusAt1080p, WheelOuterRadiusAt1080p, start, end, 24);
                fill.color = BgSector;
                sectorFills[i] = fill;

                var rim = CreateRect(root, $"SectorRim_{i}").gameObject.AddComponent<WheelRingGraphic>();
                rim.raycastTarget = false;
                rim.Configure(WheelOuterRadiusAt1080p - 2.5f, WheelOuterRadiusAt1080p + 1.5f, start, end, 24);
                rim.color = RimNormal;
                sectorRims[i] = rim;

                var iconNode = CreateRect(root, $"SectorIcon_{i}");
                var img = iconNode.gameObject.AddComponent<Image>();
                img.raycastTarget = false;
                img.preserveAspect = true;
                img.useSpriteMesh = true;
                icons[i] = img;
                iconScales[i] = 1f;
            }

            centerBg = CreateRect(root, "CenterDisc").gameObject.AddComponent<WheelRingGraphic>();
            centerBg.raycastTarget = false;
            centerBg.Configure(0f, WheelInnerRadiusAt1080p - 2f, 0f, 360f, 28);
            centerBg.color = CenterDisc;

            centerDot = CreateRect(root, "CenterDot").gameObject.AddComponent<WheelRingGraphic>();
            centerDot.raycastTarget = false;
            centerDot.Configure(0f, 3.5f, 0f, 360f, 16);
            centerDot.color = CenterDot;

            labelBg = CreateRect(root, "LabelBg");
            var lbgImg = labelBg.gameObject.AddComponent<Image>();
            lbgImg.color = new Color32(20, 14, 18, 228);
            lbgImg.raycastTarget = false;

            var labelNode = CreateRect(labelBg, "LabelText");
            labelNode.anchorMin = Vector2.zero;
            labelNode.anchorMax = Vector2.one;
            labelNode.sizeDelta = Vector2.zero;
            labelText = labelNode.gameObject.AddComponent<Text>();
            labelText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            labelText.fontStyle = FontStyle.Bold;
            labelText.alignment = TextAnchor.MiddleCenter;
            labelText.color = new Color32(255, 228, 182, 255);
            labelText.raycastTarget = false;

            canvas.enabled = false;
        }

        internal void SetSlotVisual(int index, Sprite sprite, float centerAngleDeg)
        {
            if (index < 0 || index >= count)
                return;
            icons[index].sprite = sprite;
            icons[index].enabled = sprite != null;
            float rad = centerAngleDeg * Mathf.Deg2Rad;
            icons[index].rectTransform.anchoredPosition =
                new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * WheelIconRadiusAt1080p;
            icons[index].rectTransform.sizeDelta = Vector2.one * WheelIconSizeAt1080p;
        }

        internal void Show(Vector2 screenPos, float scale, bool centered = false)
        {
            currentScale = scale;
            float margin = (WheelOuterRadiusAt1080p + 28f) * scale;
            float x = Mathf.Clamp(screenPos.x, margin, Mathf.Max(margin, Screen.width - margin));
            float y = Mathf.Clamp(screenPos.y, margin + 24f * scale, Mathf.Max(margin + 24f * scale, Screen.height - margin));
            root.anchoredPosition = centered ? screenPos : new Vector2(x, y);
            root.localScale = new Vector3(scale, scale, 1f);

            labelBg.anchoredPosition = new Vector2(0f, -(WheelOuterRadiusAt1080p + 22f));
            labelBg.sizeDelta = new Vector2(138f, 26f);
            labelText.fontSize = 15;

            for (int i = 0; i < count; i++)
            {
                iconScales[i] = 1f;
                icons[i].rectTransform.localScale = Vector3.one;
                sectorFills[i].color = BgSector;
                sectorRims[i].color = RimNormal;
            }
            labelText.text = "取消";
            canvas.enabled = true;
        }

        internal void UpdateSelection(int selected, string label, float dt)
        {
            if (!canvas.enabled)
                return;
            if (labelText.text != label)
                labelText.text = label;

            float blend = 1f - Mathf.Exp(-20f * Mathf.Clamp(dt, 0f, 0.1f));
            for (int i = 0; i < count; i++)
            {
                bool active = i == selected;
                Color32 targetFill = active ? HighlightSector : BgSector;
                Color32 targetRim = active ? RimHighlight : RimNormal;
                if (!sectorFills[i].color.Equals(targetFill))
                    sectorFills[i].color = targetFill;
                if (!sectorRims[i].color.Equals(targetRim))
                    sectorRims[i].color = targetRim;

                float targetScale = active ? 1.26f : 1f;
                iconScales[i] = Mathf.Lerp(iconScales[i], targetScale, blend);
                icons[i].rectTransform.localScale = new Vector3(iconScales[i], iconScales[i], 1f);
            }
        }

        internal void Hide()
        {
            if (canvas)
                canvas.enabled = false;
        }

        internal void Dispose()
        {
            if (canvas)
                UnityEngine.Object.Destroy(canvas.gameObject);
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
    }

    private sealed class WheelRingGraphic : MaskableGraphic
    {
        private float innerRadius, outerRadius, startDeg, endDeg;
        private int segments = 24;

        internal void Configure(float inner, float outer, float startAngleDeg, float endAngleDeg, int segs)
        {
            innerRadius = inner;
            outerRadius = outer;
            startDeg = startAngleDeg;
            endDeg = endAngleDeg;
            segments = Mathf.Max(3, segs);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var tint = (Color32)color;
            float span = endDeg - startDeg;
            if (innerRadius <= 0.01f)
            {
                vh.AddVert(Vector2.zero, tint, Vector2.zero);
                for (int i = 0; i <= segments; i++)
                {
                    float rad = (startDeg + span * i / segments) * Mathf.Deg2Rad;
                    vh.AddVert(new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * outerRadius, tint, Vector2.zero);
                }
                for (int i = 0; i < segments; i++)
                    vh.AddTriangle(0, i + 1, i + 2);
                return;
            }

            for (int i = 0; i <= segments; i++)
            {
                float rad = (startDeg + span * i / segments) * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                vh.AddVert(dir * innerRadius, tint, Vector2.zero);
                vh.AddVert(dir * outerRadius, tint, Vector2.zero);
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                vh.AddTriangle(b, b + 1, b + 3);
                vh.AddTriangle(b, b + 3, b + 2);
            }
        }
    }
}
