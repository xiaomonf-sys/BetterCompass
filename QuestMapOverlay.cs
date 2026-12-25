using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Layer = BetterCompass.QuestMarkerArt.Layer;

namespace BetterCompass;

public static class QuestMapOverlay
{
    internal static readonly AccessTools.FieldRef<GameMap, InventoryMapManager> Manager =
        AccessTools.FieldRefAccess<GameMap, InventoryMapManager>("mapManager");
    internal static readonly AccessTools.FieldRef<GameMap, bool> PlacingPin =
        AccessTools.FieldRefAccess<GameMap, bool>("isMarkerZoom");
    internal static readonly AccessTools.FieldRef<InventoryMapManager, bool> Zoomed =
        AccessTools.FieldRefAccess<InventoryMapManager, bool>("isZoomed");
    internal static readonly AccessTools.FieldRef<InventoryMapManager, Coroutine> ZoomRoutine =
        AccessTools.FieldRefAccess<InventoryMapManager, Coroutine>("zoomRoutine");
    private static readonly AccessTools.FieldRef<InventoryMapManager, PlayMakerFSM> Control =
        AccessTools.FieldRefAccess<InventoryMapManager, PlayMakerFSM>("controlFSM");
    internal static readonly AccessTools.FieldRef<InventoryMapManager, Camera> CameraOf =
        AccessTools.FieldRefAccess<InventoryMapManager, Camera>("mapCamera");
    private static readonly AccessTools.FieldRef<InventoryMapManager, MapMarkerMenu> Menu =
        AccessTools.FieldRefAccess<InventoryMapManager, MapMarkerMenu>("mapMarkerMenu");
    internal static readonly AccessTools.FieldRef<InventoryMapManager, InventoryWideMap> Wide =
        AccessTools.FieldRefAccess<InventoryMapManager, InventoryWideMap>("wideMap");
    private static readonly AccessTools.FieldRef<GameMapScene, Sprite> Initial =
        AccessTools.FieldRefAccess<GameMapScene, Sprite>("initialSprite");
    private static readonly AccessTools.FieldRef<GameMapScene, Sprite> Full =
        AccessTools.FieldRefAccess<GameMapScene, Sprite>("fullSprite");
    private static readonly Func<GameMap, Vector2, MapZone, Vector2> Normalize =
        AccessTools.MethodDelegate<Func<GameMap, Vector2, MapZone, Vector2>>(AccessTools.Method(typeof(GameMap), "GetPositionLocalBounds"));

    private static readonly Dictionary<string, GameMapScene> Rooms = new();
    private static readonly Dictionary<GameMapScene, MapZone> Zones = new();
    private static GameMap indexed;
    private static Preview preview;
    private static Marker marker;
    private static QuestResolvedTarget target;
    private static QuestFamily family;
    private static float nextRead;
    private static int questVersion, itemVersion;
    private static bool installed;
    private static Texture2D miniPointTex, miniHaloTex, miniZoneTex;
    private static Vector2? lastPlayerMapPos;

    internal static bool TryGetMinimapMarker(
        GameMap map, GameMapIsolatedSceneGroup group, Vector2 playerMapPos, out Vector2 mapPos, out bool isZone, out float zoneRadius,
        out Texture2D pointTex, out Texture2D haloTex, out Texture2D zoneTex)
    {
        lastPlayerMapPos = playerMapPos;
        mapPos = default;
        isZone = false;
        zoneRadius = 0f;
        pointTex = haloTex = zoneTex = null;

        if (!installed || !map || QuestTrackingState.Current == null || target == null || target.Kind == QuestMarkerKind.Native)
            return false;
        if ((target.Kind == QuestMarkerKind.Zone || target.Stage == "寻找线索") && QuestTrackingState.NativeTrailVisible())
            return false;

        if (indexed != map)
        {
            Rooms.Clear();
            Zones.Clear();
            foreach (var room in map.GetComponentsInChildren<GameMapScene>(true))
                Rooms.TryAdd(room.name, room);
            indexed = map;
        }

        var scope = new MapScope(group, GameManager.UnsafeInstance.sceneName == MapScope.ReturnScene);
        if (!ProjectNearest(map, target, playerMapPos, out mapPos, out _, out _, out _, scope, true))
            return false;

        EnsureMinimapTextures();
        isZone = target.Kind == QuestMarkerKind.Zone;
        zoneRadius = isZone ? 1.35f : 0f;
        pointTex = miniPointTex;
        haloTex = miniHaloTex;
        zoneTex = miniZoneTex;
        return true;
    }

    private static bool ProjectNearest(
        GameMap map, QuestResolvedTarget t, Vector2? playerMapPos,
        out Vector2 pos, out MapZone zone, out string caption, out Vector2 frame,
        MapScope scope, bool minimap = false)
    {
        pos = default;
        zone = MapZone.NONE;
        caption = "";
        frame = default;

        var list = t.Candidates;
        if (list == null || list.Count <= 1)
            return Project(map, t.Location, out pos, out zone, out caption, out frame, scope, minimap);

        bool found = false;
        float bestDistSq = float.MaxValue;
        for (int i = 0; i < list.Count; i++)
        {
            if (!Project(map, list[i], out var cp, out var cz, out var cc, out var cf, scope, minimap))
                continue;
            float d = playerMapPos.HasValue ? (cp - playerMapPos.Value).sqrMagnitude : i;
            if (!found || d < bestDistSq)
            {
                found = true;
                bestDistSq = d;
                pos = cp;
                zone = cz;
                caption = cc;
                frame = cf;
            }
        }
        return found;
    }

    private static void EnsureMinimapTextures()
    {
        if (miniPointTex && miniHaloTex && miniZoneTex) return;
        miniPointTex = BuildMiniTex(Layer.Point);
        miniHaloTex = BuildMiniTex(Layer.Halo);
        miniZoneTex = BuildMiniTex(Layer.Zone);
    }

    private static Texture2D BuildMiniTex(Layer layer)
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        tex.SetPixels32(QuestMarkerArt.Raster(layer, size));
        tex.Apply(true, true);
        return tex;
    }

    internal static void Install(Harmony harmony)
    {
        void After(Type type, string method, string hook) =>
            harmony.Patch(AccessTools.Method(type, method), postfix: new HarmonyMethod(typeof(QuestMapOverlay), hook));
        After(typeof(InventoryPane), "get_IsAvailable", nameof(AllowPane));
        After(typeof(InventoryMapManager), "HasNoMap", nameof(AllowPreview));
        After(typeof(GameMap), "GetCurrentBounds", nameof(ExpandBounds));
        installed = true;
    }

    private static void AllowPane(InventoryPane __instance, ref bool __result)
    {
        if (preview != null && preview.Pane == __instance) __result = true;
    }

    private static void AllowPreview(InventoryMapManager __instance, ref bool __result)
    {
        if (preview != null && preview.Manager == __instance) __result = false;
    }

    private static void ExpandBounds(GameMap __instance, ref Bounds __result)
    {
        if (preview != null && preview.Map == __instance && preview.Manager &&
            Zoomed(preview.Manager) && !PlacingPin(__instance))
            __result = QuestMapMath.PreviewBounds(__result, preview.Limit);
        if (!PlacingPin(__instance) &&
            FishingMapOverlay.BoundsFor(__instance) is { } water) __result.Encapsulate(water);
    }

    private sealed class Preview
    {
        internal GameMap Map;
        internal InventoryMapManager Manager;
        internal InventoryPane Pane;
        internal InventoryPaneList List;
        internal QuestFamily Family;
        internal string Fish;
        internal float Deadline;
        internal int Started = -1;
        internal Vector2? Limit;
        internal MapScope Scope;
        internal GameObject Symbol, Content;
        internal bool WasSymbol, WasContent;
        internal void Ready() => Started = Time.frameCount;
    }

    // Called by the quest panel after StartTracking succeeds. The native inventory FSM
    // owns input, fades and pane history, including the normal zoom-out/cancel path.
    public static bool JumpToTrackedQuestOnMap()
    {
        if (!installed || !QuestTrackingState.TryGetActiveTarget(out var resolved)) return false;
        return Jump(resolved);
    }

    internal static bool JumpToFishing() => installed && Jump(null);
    internal static bool NeedsCenter => preview != null && !preview.Limit.HasValue;
    private static bool Jump(QuestResolvedTarget resolved)
    {
        var gm = GameManager.UnsafeInstance;
        if (!gm || !gm.playerData.isInventoryOpen || CheatManager.IsInventoryPaneHidden(InventoryPaneList.PaneTypes.Map))
            return false;
        var list = AccessTools.StaticFieldRefAccess<InventoryPaneList, InventoryPaneList>("_instance");
        if (!list || !list.isActiveAndEnabled) return false;
        var pane = list.GetPane(InventoryPaneList.PaneTypes.Map);
        var mgr = pane ? pane.GetComponent<InventoryMapManager>() : null;
        var fsm = PlayMakerFSM.FindFsmOnGameObject(list.gameObject, "Inventory Control");
        var index = fsm ? fsm.FsmVariables.FindFsmInt("Target Pane Index") : null;
        if (!mgr || index == null) return false;
        EndPreview();
        mgr.EnsureMapsSpawned();
        var map = gm.gameMap;
        if (!map || Manager(map) != mgr) return false;
        var symbol = AccessTools.FieldRefAccess<InventoryMapManager, GameObject>(mgr, "noMapSymbol");
        var content = AccessTools.FieldRefAccess<InventoryMapManager, GameObject>(mgr, "hasMapParent");
        preview = new Preview
        {
            Map = map, Manager = mgr, Pane = pane, List = list, Family = QuestTrackingState.Current, Fish = FishingTrackingState.TrackedFishAsset,
            Symbol = symbol, Content = content, WasSymbol = symbol.activeSelf, WasContent = content.activeSelf,
            Deadline = Time.unscaledTime + 4f
        };
        pane.OnPostPaneStart += preview.Ready;
        pane.OnPrePaneEnd += EndPreview;
        list.ClosingInventory += EndPreview;
        target = resolved;
        nextRead = 0;
        try
        {
            if (pane.IsPaneActive)
            {
                symbol.SetActive(false);
                content.SetActive(true);
                preview.Ready();
            }
            else
            {
                index.Value = (int)InventoryPaneList.PaneTypes.Map;
                fsm.SendEvent("MOVE PANE TO");
            }
            return true;
        }
        catch
        {
            EndPreview();
            throw;
        }
    }

    internal static void EndPreview()
    {
        var old = preview;
        preview = null;
        if (old == null) return;
        marker?.Hide();
        if (old.List) old.List.ClosingInventory -= EndPreview;
        if (old.Pane)
        {
            old.Pane.OnPostPaneStart -= old.Ready;
            old.Pane.OnPrePaneEnd -= EndPreview;
        }
        if (old.Symbol) old.Symbol.SetActive(old.WasSymbol);
        if (old.Content) old.Content.SetActive(old.WasContent);
        if (old.Limit.HasValue && old.Map) old.Map.KeepWithinBounds(old.Map.transform.localScale);
    }

    internal static void SceneChanged()
    {
        EndPreview();
        marker?.Hide();
        lastPlayerMapPos = null;
        NativeQuestPins.Clear();
        indexed = null;
        Rooms.Clear();
        Zones.Clear();
        target = null;
        nextRead = 0;
    }

    internal static void Dispose()
    {
        installed = false;
        SceneChanged();
        marker?.Dispose();
        marker = null;
        if (miniPointTex) { Object.Destroy(miniPointTex); miniPointTex = null; }
        if (miniHaloTex) { Object.Destroy(miniHaloTex); miniHaloTex = null; }
        if (miniZoneTex) { Object.Destroy(miniZoneTex); miniZoneTex = null; }
        QuestTrackingState.StopTracking();
    }

    internal static void Update(GameManager gm)
    {
        if (!installed) return;
        QuestTrackingState.Sync(gm);
        var map = gm ? gm.gameMap : null;
        bool inventory = gm && gm.playerData != null && gm.playerData.isInventoryOpen;
        if (preview != null && (!inventory || !map || preview.Map != map || preview.Family != QuestTrackingState.Current ||
            preview.Fish != FishingTrackingState.TrackedFishAsset ||
            preview.Limit.HasValue && !preview.Scope.SameMap(MapData.DisplayedScope(map, gm)) ||
            !preview.Limit.HasValue && Time.unscaledTime > preview.Deadline))
            EndPreview();

        if (QuestTrackingState.Current == null)
        {
            marker?.Hide();
            target = null;
            family = null;
            return;
        }
        if (family != QuestTrackingState.Current || Time.unscaledTime >= nextRead || target == null ||
            questVersion != QuestManager.Version || itemVersion != CollectableItemManager.Version)
        {
            family = QuestTrackingState.Current;
            questVersion = QuestManager.Version;
            itemVersion = CollectableItemManager.Version;
            QuestTrackingState.TryGetActiveTarget(out target);
            nextRead = Time.unscaledTime + (inventory ? .1f : .35f);
        }
        if (!inventory || !map || target == null)
        {
            marker?.Hide();
            return;
        }
        var mgr = Manager(map);
        var pane = mgr ? mgr.GetComponent<InventoryPane>() : null;
        if (!pane || !pane.IsPaneActive || !mgr.isActiveAndEnabled ||
            (preview == null && !pane.IsAvailable) || ZoomRoutine(mgr) != null)
        {
            marker?.Hide();
            return;
        }
        if (indexed != map)
        {
            Rooms.Clear();
            Zones.Clear();
            foreach (var room in map.GetComponentsInChildren<GameMapScene>(true))
                Rooms.TryAdd(room.name, room);
            indexed = map;
        }
        if (NeedsCenter) map.UpdateCurrentScene();
        var scope = MapData.DisplayedScope(map, gm);
        if (target.Kind == QuestMarkerKind.Native)
        {
            marker?.Hide();
            if (NeedsCenter && NativeQuestPins.Position(map, target.Stage, scope, out var anchor, out var nativeZone))
            {
                var cam = CameraOf(mgr);
                if (!cam || !cam.isActiveAndEnabled) cam = GameCameras.SilentInstance?.hudCamera;
                if (cam) CenterPreview(map, mgr, cam, nativeZone, anchor, scope);
            }
            return;
        }
        if (!ProjectNearest(map, target, lastPlayerMapPos, out var pos, out var zone, out var caption, out var frame, scope))
        {
            EndPreview();
            marker?.Hide();
            return;
        }

        var camera = CameraOf(mgr);
        if (!camera || !camera.isActiveAndEnabled) camera = GameCameras.SilentInstance?.hudCamera;
        if (!camera) { marker?.Hide(); return; }
        if (!CenterPreview(map, mgr, camera, zone, pos, scope)) { marker?.Hide(); return; }

        bool detail = Zoomed(mgr);
        if (family?.Assets[0] == QuestTrackingCatalog.Gourmand && target.Location.Scene == "Song_09b" &&
            NativeQuestPins.RestaurantVisible(detail ? map : Wide(mgr)))
        {
            marker?.Hide();
            return;
        }
        if (detail && caption.Length == 0 && !map.HasAnyMapForZone(zone))
            caption = target.Stage;
        if ((target.Kind == QuestMarkerKind.Zone || target.Stage == "寻找线索") && QuestTrackingState.NativeTrailVisible())
        {
            marker?.Hide();
            return;
        }
        Vector3 world;
        if (detail) world = map.transform.TransformPoint(pos);
        else if (scope.ReturnIsland || !TryWidePosition(map, Wide(mgr), zone, pos, out world))
        {
            marker?.Hide();
            return;
        }
        if (!MapScreenProjection.TryWorldToScreen(camera, world, out var screen))
        {
            marker?.Hide();
            return;
        }
        MapScreenProjection.TryGetDisplayRect(camera, out var rect);
        if (marker == null) marker = new Marker();
        Vector2 frameSize = default;
        if (detail && frame != Vector2.zero)
        {
            MapScreenProjection.TryWorldToScreen(camera, map.transform.TransformPoint(pos + frame), out var corner);
            frameSize = corner - screen;
        }
        marker.Draw(target, screen, rect, detail, caption, frameSize);
    }

    internal static bool CenterPreview(GameMap map, InventoryMapManager mgr, Camera camera, MapZone zone, Vector2 pos, MapScope scope)
    {
        if (preview != null && !preview.Limit.HasValue && preview.Started >= 0 && Time.frameCount > preview.Started)
        {
            if (!Zoomed(mgr))
            {
                // Wait for native SETUP/ACTIVATE. Only ZoomInRoutine sends MAP ZOOM
                // from Wide Map; AutoZoomIn(false) is reserved for the FSM's Do Zoom state.
                if (Control(mgr).ActiveStateName == "Wide Map") mgr.ZoomIn(zone, true);
                return false;
            }
            Menu(mgr).GetViewMinMax(out var min, out var max);
            var viewport = (min + max) * .5f;
            var t = map.transform;
            viewport.z = camera.WorldToViewportPoint(t.position).z;
            var center = camera.ViewportToWorldPoint(viewport);
            var parent = t.parent;
            var desired = QuestMapMath.Center(t.localPosition, parent.InverseTransformPoint(center),
                parent.InverseTransformPoint(t.TransformPoint(pos)), t.localScale, out var limit);
            preview.Scope = scope;
            preview.Limit = limit;
            map.UpdateMapPosition(desired);
        }

        return true;
    }

    internal static bool TryWidePosition(GameMap map, InventoryWideMap wide, MapZone zone, Vector2 pos, out Vector3 world,
        Dictionary<MapZone, InventoryItemWideMapZone> pieces = null)
    {
        // The overview is stylised, not a uniformly scaled copy. Use the same nodes as its compass.
        world = default;
        if (!wide) return false;
        InventoryItemWideMapZone piece;
        if (pieces == null || !pieces.TryGetValue(zone, out piece))
        {
            piece = null;
            foreach (var candidate in wide.DefaultSelectables)
            {
                if (!candidate.gameObject.activeInHierarchy || !candidate.EnumerateMapZones().Contains(zone) || !candidate.IsUnlocked) continue;
                piece = candidate;
                break;
            }
            if (pieces != null) pieces[zone] = piece;
        }
        if (!piece) return false;
        world = piece.transform.TransformPoint(piece.GetClosestNodePosLocalBounds(Normalize(map,pos,zone)));
        return true;
    }

    private static bool Project(GameMap map, QuestLocation loc, out Vector2 pos, out MapZone zone,
        out string caption, out Vector2 frame,
        MapScope scope, bool minimap)
    {
        pos = frame = default;
        caption = "";
        zone = MapZone.PHARLOOM_BAY;
        // No mainland geometry exists for this island. Keep its labelled diagram
        // separate from the mainland rather than inventing an explored room.
        if (loc.Scene == MapScope.ReturnScene)
        {
            if (minimap || !scope.ReturnIsland) return false;
            frame = new Vector2(7.2f,2.4f);
            pos = new Vector2(0,-48) + QuestMapMath.Offset(loc,frame);
            caption = "孵育崖 · 岛内示意";
            return true;
        }
        Rooms.TryGetValue(loc.Scene, out var room);
        var sprite = Geometry(room);
        if (!sprite && QuestTrackingCatalog.Entrances.TryGetValue(loc.Scene, out var door))
        {
            loc = door;
            Rooms.TryGetValue(loc.Scene, out room);
            sprite = Geometry(room);
            caption = "入口";
        }
        if (!room || !scope.Contains(MapData.GroupOf(room.gameObject))) return false;
        if (!Zones.TryGetValue(room, out zone))
            Zones[room] = zone = map.GetMapZoneForScene(room.transform);
        pos = map.transform.InverseTransformPoint(room.transform.position);
        if (sprite)
            pos += QuestMapMath.Offset(loc,(Vector2)sprite.bounds.size * (Vector2)room.transform.localScale);
        else if (loc.Scene == "Cradle_Destroyed_Challenge_01")
        {
            frame = new Vector2(.54f,6.72f);
            pos += QuestMapMath.Offset(loc,frame);
            caption = "挑战长廊 · 室内示意";
        }
        // These separate map nodes have no bounds sprite. GameMap projects every
        // world position in each interior to its own scene transform.
        else if (loc.Scene is "Halfway_01" or "Ant_08")
            caption = loc.Scene == "Halfway_01" ? "中途酒馆" : "酒馆地窖";
        else if (loc.Scene == "Bay_Raft") caption = "木筏";
        else if (caption == "") return false;
        return float.IsFinite(pos.x) && float.IsFinite(pos.y) && pos.x > -900;
    }

    internal static Sprite Geometry(GameMapScene room)
    {
        if (!room) return null;
        if (room.BoundsSprite) return room.BoundsSprite;
        if (Full(room)) return Full(room);
        if (Initial(room)) return Initial(room);
        return room.GetComponent<SpriteRenderer>()?.sprite;
    }

    // Project into a clipped, raycast-free layer after native camera-to-mesh conversion.
    // The glyph therefore stays sharp at both zoom levels and never joins the pin pool.
    private sealed class Marker : IDisposable
    {
        private readonly Canvas canvas;
        private readonly RectTransform clip;
        private readonly RawImage point, halo, zone, frame;
        private readonly Text label;
        private readonly Font font;

        internal Marker()
        {
            var root = new GameObject("BetterCompass Quest", typeof(RectTransform));
            Object.DontDestroyOnLoad(root);
            canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 48;
            clip = new GameObject("Viewport",typeof(RectTransform)).GetComponent<RectTransform>();
            clip.SetParent(root.transform,false);
            clip.anchorMin = clip.anchorMax = clip.pivot = Vector2.zero;
            clip.gameObject.AddComponent<RectMask2D>();
            frame = Image(Layer.Frame);
            halo = Image(Layer.Halo);
            point = Image(Layer.Point);
            zone = Image(Layer.Zone);
            label = Child<Text>("Destination");
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei","SimHei","Noto Sans CJK SC","Arial" },18);
            label.font = font;
            label.alignment = TextAnchor.MiddleCenter;
            label.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1,-1);
        }

        private T Child<T>(string name) where T : Graphic
        {
            var item = new GameObject(name,typeof(RectTransform)).AddComponent<T>();
            item.transform.SetParent(clip,false);
            item.rectTransform.anchorMin = item.rectTransform.anchorMax = Vector2.zero;
            item.raycastTarget = false;
            return item;
        }

        private RawImage Image(Layer layer)
        {
            const int size = 256;
            var tex = new Texture2D(size,size,TextureFormat.RGBA32,true)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            tex.SetPixels32(QuestMarkerArt.Raster(layer,size));
            tex.Apply(true,true);
            var image = Child<RawImage>(layer.ToString());
            image.texture = tex;
            return image;
        }

        internal void Hide() => canvas.enabled = false;
        internal void Draw(QuestResolvedTarget resolved, Vector2 screen, Rect rect, bool detail, string caption, Vector2 frameSize)
        {
            canvas.enabled = true;
            clip.anchoredPosition = rect.min;
            clip.sizeDelta = rect.size;
            Vector2 center = screen - rect.min;
            float scale = Mathf.Clamp(rect.height/900f,.8f,2.5f);
            float pulse = .5f + .5f*Mathf.Sin(Time.unscaledTime * 4.8f);
            bool search = resolved.Kind == QuestMarkerKind.Zone;
            point.enabled = halo.enabled = !search;
            zone.enabled = search;
            frame.enabled = frameSize != Vector2.zero;
            if (frame.enabled)
            {
                frame.rectTransform.sizeDelta = frameSize;
                frame.rectTransform.anchoredPosition = center - QuestMapMath.Offset(resolved.Location,frameSize);
            }
            float diameter = (detail ? 40 : 34)*scale;
            if (search)
            {
                zone.rectTransform.anchoredPosition = center;
                zone.rectTransform.sizeDelta = Vector2.one * (detail ? 112 : 72) * scale;
            }
            else
            {
                point.rectTransform.anchoredPosition = halo.rectTransform.anchoredPosition = center;
                point.rectTransform.sizeDelta = Vector2.one * diameter;
                halo.rectTransform.sizeDelta = Vector2.one * diameter * (2.05f + .3f*pulse);
                halo.color = new Color(1,1,1,.32f+.61f*pulse);
            }
            label.enabled = detail && (caption.Length > 0 || resolved.Stage == "潜航前往孵育崖");
            if (label.enabled)
            {
                label.text = caption == "入口" ? resolved.Stage + " · 入口" : caption.Length > 0 ? caption : resolved.Stage;
                label.fontSize = Mathf.RoundToInt(17*scale);
                label.rectTransform.sizeDelta = new Vector2(320,32)*scale;
                label.rectTransform.anchoredPosition = center - Vector2.up * (search ? 78*scale : diameter);
            }
        }

        public void Dispose()
        {
            foreach (var layer in new[] { point, halo, zone, frame }) Object.Destroy(layer.texture);
            Object.Destroy(font);
            Object.Destroy(canvas.gameObject);
        }
    }
}
