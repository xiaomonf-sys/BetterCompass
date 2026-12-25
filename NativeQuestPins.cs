using System;
using System.Collections.Generic;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace BetterCompass;

// Use the detailed map, not the stylised wide-map duplicate. Vanilla moves off-screen
// icons to the viewport rim, so the visible transform is not the destination.
internal static class NativeQuestPins
{
    private static readonly AccessTools.FieldRef<QuestMapMarker, BasicQuestBase> Quest =
        AccessTools.FieldRefAccess<QuestMapMarker, BasicQuestBase>("quest");
    private static readonly AccessTools.FieldRef<QuestMapMarker, CollectableItem> Item =
        AccessTools.FieldRefAccess<QuestMapMarker, CollectableItem>("collectableItem");
    private static readonly AccessTools.FieldRef<QuestMapMarker, MapZone> Zone =
        AccessTools.FieldRefAccess<QuestMapMarker, MapZone>("quickMapZone");
    private static readonly AccessTools.FieldRef<MapMarkerArrow, Vector2> Anchor =
        AccessTools.FieldRefAccess<MapMarkerArrow, Vector2>("initialPos");
    private static readonly Func<QuestMapMarker, bool, MapZone, bool> Visible =
        AccessTools.MethodDelegate<Func<QuestMapMarker, bool, MapZone, bool>>(
            AccessTools.DeclaredMethod(typeof(QuestMapMarker), "IsActive"));
    private static readonly Dictionary<string, List<QuestMapMarker>> Pins = new();
    private static GameMap indexed;

    // The game activates the delivery marker independently of our quest index.
    // Yield only on the displayed map; the minimap still needs our exact point.
    private static Component deliveryMap;
    private static readonly List<QuestMapMarker> deliveryPins = new();

    internal static bool RestaurantVisible(Component map)
    {
        if (!map) return false;
        if (deliveryMap != map)
        {
            deliveryMap = map;
            map.GetComponentsInChildren(true, deliveryPins);
            deliveryPins.RemoveAll(pin => !Item(pin) || Item(pin).name != "Courier Supplies Gourmand");
        }
        foreach (var pin in deliveryPins)
            if (pin && pin.gameObject.activeInHierarchy) return true;
        return false;
    }

    internal static void Clear()
    {
        deliveryMap = null;
        deliveryPins.Clear();
        indexed = null;
        Pins.Clear();
    }

    private static QuestMapMarker Find(GameMap map, string asset)
    {
        if (!map) return null;
        if (map != indexed)
        {
            Clear();
            foreach (var pin in map.GetComponentsInChildren<QuestMapMarker>(true))
            {
                var item = Item(pin);
                var q = Quest(pin);
                string key = !item && q ? q.name : null;
                if (key == null) continue;
                if (!Pins.TryGetValue(key, out var group)) Pins.Add(key, group = new());
                group.Add(pin);
            }
            indexed = map;
        }
        if (!Pins.TryGetValue(asset, out var markers)) return null;
        foreach (var pin in markers)
            if (pin && Visible(pin, false, MapZone.NONE)) return pin;
        return null;
    }

    internal static QuestTrackingInfo Read(string asset)
    {
        var gm = GameManager.UnsafeInstance;
        if (!gm || gm.playerData == null || gm.sceneName == "Menu_Title") return null;
        if (!gm.gameMap && gm.playerData.isInventoryOpen)
        {
            var list = AccessTools.StaticFieldRefAccess<InventoryPaneList, InventoryPaneList>("_instance");
            var pane = list ? list.GetPane(InventoryPaneList.PaneTypes.Map) : null;
            if (pane) pane.GetComponent<InventoryMapManager>()?.EnsureMapsSpawned();
        }
        var pin = Find(gm.gameMap, asset);
        if (!pin) return null;
        if (asset.StartsWith("Courier Delivery ", StringComparison.Ordinal) && Quest(pin) is FullQuestBase delivery)
        {
            bool carrying = false;
            foreach (var (_, count) in delivery.TargetsAndCountersNotHidden) carrying |= count > 0;
            if (!carrying) return null;
        }
        return new QuestTrackingInfo(asset, asset, new QuestResolvedTarget(asset));
    }

    internal static bool Position(GameMap map, string asset, MapScope scope, out Vector2 pos, out MapZone zone)
    {
        var pin = Find(map, asset);
        pos = default;
        zone = MapZone.NONE;
        if (!pin || !scope.Contains(pin.GetComponentInParent<GameMapIsolatedSceneGroup>(true))) return false;
        var t = pin.transform;
        Vector2 anchor = Anchor(pin);
        if (anchor == Vector2.zero && !pin.gameObject.activeInHierarchy) anchor = t.localPosition;
        pos = map.transform.InverseTransformPoint(t.parent.TransformPoint(anchor));
        zone = Zone(pin);
        return true;
    }
}
