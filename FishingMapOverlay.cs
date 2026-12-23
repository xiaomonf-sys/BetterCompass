using System;
using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static BetterCompass.QuestMapOverlay;

namespace BetterCompass;

internal static class FishingMapOverlay
{
    private sealed class Segment
    {
        internal FishingSpot Spot;
        internal Vector2 Center;
        internal float Width;
        internal MapZone Zone;
        internal GameMapIsolatedSceneGroup Group;
        internal Rect Screen;
        internal RawImage Image;
    }

    private static readonly List<Segment> Segments = new();
    private static readonly List<RawImage> Large = new(), Mini = new();
    private static readonly Dictionary<int,Texture2D> Textures = new();
    private static GameMap indexed;
    private static string asset;
    private static string trackedRegion;
    private static FishingJournal indexedJournal;
    private static bool indexedAll;
    private static PlayerData indexedSave;
    private static int indexedSlot;
    private static MapScope boundsScope;
    private static readonly Dictionary<MapZone, InventoryItemWideMapZone> WidePieces = new();
    private static Canvas canvas;
    private static RectTransform viewport;
    private static Font font;
    private static FishingPopup popup;
    private static bool miniPopup;
    private static Vector2? miniPress;
    internal static FishingSpot DetachedSpot { get; private set; }
    private static readonly Vector2 Inset = new(0,-48);
    internal static Vector2 DetachedPosition(Vector2 point) =>
        Inset + (point - new Vector2(DetachedSpot.Width, DetachedSpot.Height)*.5f)*.012f;

    private static MapScope WaterScope(GameMap map, GameManager gm)
    {
        var scene = gm.sceneName;
        if (scene == MapScope.ReturnScene) return new MapScope(null,true);
        if (scene == MapScope.SpaScene) return new MapScope(null,false,spa:true);
        if (string.IsNullOrEmpty(scene) || scene == "Bay_Open_Sea")
            return new MapScope(null,false,unavailable:true);
        var group = MapData.CurrentGroup(map);
        // Fail closed while the native scene pointer still belongs to the previous map.
        bool unavailable = group?.name != MapScope.IslandGroup(scene) ||
            group && (!map.IsOnIslandMap(out var active) || active != group);
        return new MapScope(group,false,unavailable);
    }

    internal static Bounds? BoundsFor(GameMap map)
    {
        var gm = GameManager.UnsafeInstance;
        return ScrollBounds.HasValue && indexed == map && gm && boundsScope.SameMap(WaterScope(map,gm))
            ? ScrollBounds : null;
    }
    private static Collider2D rising;
    private static KeyCode extraModifier;
    internal static bool Consumed { get; private set; }
    internal static Bounds? ScrollBounds { get; private set; }

    internal static Texture2D Texture(int id, int w, int h, Func<Color32[]> pixels)
    {
        if (Textures.TryGetValue(id, out var tex) && tex) return tex;
        tex = new Texture2D(w,h,TextureFormat.RGBA32,true)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        tex.SetPixels32(pixels());
        tex.Apply(true,true);
        return Textures[id] = tex;
    }

    private static Texture2D Border(Vector2 size, bool hot)
    {
        int w = Mathf.Clamp(Mathf.RoundToInt(4*size.x/size.y),4,128)*12;
        int key = hot ? -w : w;
        if (Textures.TryGetValue(key, out var tex) && tex) return tex;
        return Texture(key,w,48,() => FishingOverlayArt.Rectangle(w,48,hot));
    }

    private static void Index(GameMap map, GameManager gm, bool showAllWaters)
    {
        var tracked = FishingTrackingState.TrackedFishAsset;
        var region = FishingTrackingState.TrackedRegion;
        var save = gm ? gm.playerData : null;
        int slot = gm ? gm.profileID : -1;
        var journal = map && save != null && (showAllWaters || tracked != null) && gm.sceneName != "Menu_Title"
            ? FishingTrackingState.Journal(gm) : null;
        if (indexed == map && asset == tracked && trackedRegion == region && indexedAll == showAllWaters &&
            indexedJournal == journal && indexedSave == save && indexedSlot == slot) return;
        indexedSave = save;
        indexedSlot = slot;
        indexedAll = showAllWaters;
        indexedJournal = journal;
        Trim(Mini,0);
        Hide();
        moving = null;
        rising = null;
        indexed = map;
        asset = tracked;
        trackedRegion = region;
        Segments.Clear();
        DetachedSpot = null;
        if (journal == null) return;
        var rooms = new Dictionary<string,GameMapScene>(StringComparer.OrdinalIgnoreCase);
        foreach (var room in map.GetComponentsInChildren<GameMapScene>(true)) rooms.TryAdd(room.name,room);
        // GetMapZoneForScene walks the entire map; siblings share their map parent.
        var zones = new Dictionary<Transform,MapZone>();
        foreach (var spot in journal.MapWaters(showAllWaters,asset,gm.sceneName))
        {
            rooms.TryGetValue(spot.Scene, out var room);
            bool detached = spot.Id == "258" || spot.Scene == MapScope.SpaScene;
            if (detached)
            {
                if (gm.sceneName != spot.Scene) continue;
                DetachedSpot = spot;
                room = null;
            }
            else if (!room) continue;
            var group = room ? MapData.GroupOf(room.gameObject) : null;
            if (group?.name != MapScope.IslandGroup(spot.Scene)) continue;
            var zone = MapZone.PHARLOOM_BAY;
            if (room && !zones.TryGetValue(room.transform.parent,out zone))
                zones[room.transform.parent] = zone = map.GetMapZoneForScene(room.transform);
            var sprite = Geometry(room);
            Vector2 origin = room ? map.transform.InverseTransformPoint(room.transform.position) : Inset;
            Vector2 size = sprite ? (Vector2)sprite.bounds.size * (Vector2)room.transform.localScale :
                new Vector2(spot.Width,spot.Height) * (detached ? .012f : .02f);
            float y = spot.Y;
            if (spot.Id == "261" && gm.playerData.completedLavaChallenge) y = 241.83f;
            if (spot.Id == "265" && gm.playerData.completedAbyssAscent) y = 972.64f;
            var segment = new Segment
            {
                Spot = spot, Zone = zone,
                Center = origin + new Vector2((spot.Left+spot.Right)*.5f/spot.Width-.5f, y/spot.Height-.5f)*size,
                Width = Mathf.Abs(size.x*(spot.Right-spot.Left)/spot.Width),
                Group = group
            };
            Segments.Add(segment);
            if (spot.Scene == gm.sceneName && (spot.Id == "261" || spot.Id == "265"))
            {
                foreach (var lava in Resources.FindObjectsOfTypeAll<LavaBox>())
                    if (lava.gameObject.scene.name == spot.Scene && lava.transform.parent?.name == (spot.Id == "265" ? "Rising Lava Set" : "Rising Lava")
                        && lava.name == "Lava Box") { rising = lava.GetComponent<Collider2D>(); break; }
                moving = segment;
                baseY = origin.y-size.y*.5f;
                slope = size.y/spot.Height;
            }
        }
    }

    private static Segment moving;
    private static float baseY, slope;
    private static void UpdateLava()
    {
        if (rising && rising.enabled && rising.gameObject.activeInHierarchy && moving != null)
            moving.Center.y = baseY + rising.bounds.max.y*slope;
    }

    private static Segment Nearest(GameMap map, MapData data, Transform hero, MapScope scope)
    {
        data.TryPosition(map,hero,out var player);
        float best = float.MaxValue;
        Segment nearest = null;
        foreach (var s in Segments)
        {
            if (!scope.IncludesWater(s.Group, s.Spot)) continue;
            if (!FishingJournal.CenterCandidate(s.Spot,asset,trackedRegion)) continue;
            float d = FishingCatalog.DistanceSquared(player.x-s.Center.x, player.y-s.Center.y, s.Width);
            if (d < best) { best = d; nearest = s; }
        }
        return nearest;
    }

    internal static bool ConsumeCancel(InventoryPaneInput input)
    {
        if (popup == null || !input.GetComponent<InventoryMapManager>()) return false;
        var actions = GameManager.UnsafeInstance?.inputHandler?.inputActions;
        if (actions == null || Platform.Current.GetMenuAction(actions) != Platform.MenuActions.Cancel) return false;
        ClosePopup();
        return true;
    }

    internal static void Update(GameManager gm, MapData data, Transform hero, bool blocked, KeyCode modifier, bool showAllWaters)
    {
        extraModifier = modifier;
        Consumed = false;
        var map = gm ? gm.gameMap : null;
        Index(map,gm,showAllWaters);
        if (miniPopup && gm && gm.playerData?.isInventoryOpen == false && !blocked)
        {
            MapCursor.Set(CursorUser.Fishing, popup != null);
            return;
        }
        if (miniPopup) HideMinimap();
        if (!map || Segments.Count == 0 || gm.playerData?.isInventoryOpen != true || blocked)
        { Hide(); return; }
        var mgr = Manager(map);
        var pane = mgr ? mgr.GetComponent<InventoryPane>() : null;
        if (!pane || !pane.IsPaneActive || !mgr.isActiveAndEnabled || ZoomRoutine(mgr) != null || PlacingPin(map))
        { Hide(); return; }
        var cam = CameraOf(mgr);
        if (!cam || !cam.isActiveAndEnabled) cam = GameCameras.SilentInstance?.hudCamera;
        if (!cam) { Hide(); return; }
        UpdateLava();
        bool centerFish = asset != null && NeedsCenter;
        if (centerFish) map.UpdateCurrentScene();
        var scope = WaterScope(map,gm);
        if (centerFish)
        {
            var s = Nearest(map,data,hero,scope);
            if (s == null) EndPreview();
            else if (!CenterPreview(map,mgr,cam,s.Zone,s.Center,scope)) { Hide(); return; }
        }
        EnsureCanvas();
        bool pad = GamepadMapCursor.IsActive;
        bool requested = !pad && (MapCursor.ModifierHeld(extraModifier) || popup != null);
        MapCursor.Set(CursorUser.Fishing, requested);
        // Other controllers release later in LateUpdate. Their previous frame is not an external pointer.
        bool pointer = pad || MapCursor.CanInteract(requested);
        bool detail = Zoomed(mgr);
        WidePieces.Clear();
        var wide = detail ? null : Wide(mgr);
        var t = map.transform;
        MapScreenProjection.TryGetDisplayRect(cam,out var rect);
        viewport.anchoredPosition = rect.min;
        viewport.sizeDelta = rect.size;
        var mouse = pad ? GamepadMapCursor.Position : (Vector2)Input.mousePosition;
        var scale = Mathf.Clamp(rect.height/900,.65f,2.5f);
        int count = 0;
        Segment hover = null;
        float best = float.MaxValue;
        Bounds? bounds = null;
        bool keepPopup = false;
        foreach (var s in Segments)
        {
            s.Image = null;
            if (!scope.IncludesWater(s.Group, s.Spot)) continue;
            var half = Vector2.right*(s.Width*.5f);
            Vector2 p, right;
            bool inset = s.Spot == DetachedSpot && (!detail || !FishingJournal.CenterCandidate(s.Spot,asset));
            if (inset)
            {
                // An unmapped room has no world node. Show its local strip without moving the camera.
                p = rect.center - Vector2.up*(rect.height*.34f);
                right = p + Vector2.right*(rect.width*(detail ? .1f : .2f));
            }
            else
            {
                Vector3 center;
                if (detail) center = t.TransformPoint(s.Center);
                else if (!TryWidePosition(map,wide,s.Zone,s.Center,out center,WidePieces)) continue;
                if (!MapScreenProjection.TryWorldToScreen(cam,center,rect,out p) ||
                    !MapScreenProjection.TryWorldToScreen(cam,center+t.TransformVector(half),rect,out right)) continue;
            }
            if (detail && !inset)
            {
                var limit = -s.Center;
                var span = bounds ?? new Bounds(limit,Vector3.zero);
                span.Encapsulate(limit-half);
                span.Encapsulate(limit+half);
                bounds = span;
            }
            float h = (detail ? 17 : 12)*scale;
            var size = new Vector2(Mathf.Max(h*1.4f,Mathf.Abs(right.x-p.x)*(detail ? 2f : .78f)),h);
            s.Screen = new Rect(p-size*.5f,size);
            if (!rect.Overlaps(s.Screen)) continue;
            if (popup?.Spot == s.Spot) keepPopup = true;
            s.Image = Draw(Large,count++,viewport,p-rect.center,size);
            if (!pointer || !rect.Contains(mouse) || !s.Screen.Contains(mouse)) continue;
            float d = (mouse-p).sqrMagnitude;
            if (d < best) { best = d; hover = s; }
        }
        if (popup != null && !keepPopup)
        {
            ClosePopup();
            pointer = pad || MapCursor.CanInteract(MapCursor.ModifierHeld(extraModifier));
            if (!pointer) hover = null;
        }
        boundsScope = scope;
        ScrollBounds = bounds;
        Trim(Large,count);
        if (pad && count > 0) GamepadMapCursor.WaterVisible = true;
        if (pad && !GamepadMapCursor.WheelOpen && hover != null)
            GamepadMapCursor.OfferSnap(hover.Screen.center);
        bool inspect = hover != null && GamepadMapCursor.ClaimInspect();
        if (GamepadMapCursor.InspectPressed && !inspect) ClosePopup();
        Interact(gm,hover,mouse,inspect || pointer && Input.GetMouseButtonDown(0),rect,scale);
        if (hover != null && (pad || MapCursor.CanInteract(popup != null || MapCursor.ModifierHeld(extraModifier))))
            hover.Image.texture = Border(hover.Screen.size,true);
    }

    private static void Interact(GameManager gm,Segment hover,Vector2 mouse,bool click,Rect rect,float scale)
    {
        var ia = gm.inputHandler?.inputActions;
        if (popup != null)
        {
            bool cancel = Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1) ||
                ia != null && Platform.Current.GetMenuAction(ia) == Platform.MenuActions.Cancel;
            if (cancel) { ClosePopup(); Consumed = true; return; }
            if ((GamepadMapCursor.IsActive || MapCursor.Ready) && !GamepadMapCursor.InspectPressed &&
                popup.Update(mouse,click,out var jump))
            {
                Consumed = true;
                if (jump != null)
                {
                    var source = popup.Spot;
                    ClosePopup();
                    FishingTrackingState.RequestJumpToFishingTab(jump,source.Region,source);
                }
                return;
            }
        }
        if (!click) return;
        bool same = popup != null && popup.Spot == hover?.Spot;
        Consumed = popup != null || hover != null;
        if (same || hover == null) { ClosePopup(); return; }
        // Switching spots keeps the current cursor until the replacement popup closes.
        popup?.Dispose();
        popup = new FishingPopup(canvas.transform,font,hover.Spot,hover.Screen,rect,scale);
    }

    internal static void HideMinimap()
    {
        miniPress = null;
        if (miniPopup) Hide();
    }

    internal static void Minimap(MinimapView view, Rect panel,Rect screen)
    {
        if (Segments.Count == 0) return;
        var mouse = (Vector2)Input.mousePosition;
        bool pointer = MapCursor.Ready;
        Segment hover = null;
        float best = float.MaxValue;
        int count = 0;
        UpdateLava();
        var gm = GameManager.UnsafeInstance;
        var scope = WaterScope(indexed,gm);
        bool keepPopup = false;
        foreach (var s in Segments)
        {
            if (view.OverlayScale <= 0 || !scope.IncludesWater(s.Group, s.Spot)) continue;
            Vector2 at = (s.Center-view.OverlayCenter)*view.OverlayScale;
            Vector2 size = new(Mathf.Max(12,s.Width*view.OverlayScale),9);
            if (!view.OverlayParent.rect.Overlaps(new Rect(at-size*.5f,size))) continue;
            if (popup?.Spot == s.Spot) keepPopup = true;
            s.Image = Draw(Mini,count++,view.OverlayParent,at,size);
            s.Screen = new Rect(panel.center+at-size*.5f,size);
            if (!pointer || !panel.Contains(mouse) || !s.Screen.Contains(mouse)) continue;
            float d = (mouse-s.Screen.center).sqrMagnitude;
            if (d < best) { best = d; hover = s; }
        }
        Trim(Mini,count);
        if (miniPopup && !keepPopup) HideMinimap();
        if (hover != null) hover.Image.texture = Border(hover.Screen.size,true);
        // The same pointer drags the minimap. Treat only a stationary release as a click.
        if (pointer && Input.GetMouseButtonDown(0)) miniPress = mouse;
        bool click = pointer && Input.GetMouseButtonUp(0) && miniPress.HasValue &&
            (mouse-miniPress.Value).sqrMagnitude < 9;
        if (!Input.GetMouseButton(0)) miniPress = null;
        if (!miniPopup && !(click && hover != null)) return;
        if (!miniPopup)
        {
            EnsureCanvas();
            viewport.gameObject.SetActive(false);
            miniPopup = true;
        }
        Interact(GameManager.UnsafeInstance,hover,mouse,click,screen,Mathf.Clamp(screen.height/900,.7f,2f));
        if (popup == null || !pointer) Hide();
        else MapCursor.Set(CursorUser.Fishing, true);
    }

    private static RawImage Draw(List<RawImage> pool,int i,RectTransform parent,Vector2 at,Vector2 size)
    {
        if (i == pool.Count || !pool[i])
        {
            var image = new GameObject("Fishing water",typeof(RectTransform)).AddComponent<RawImage>();
            image.transform.SetParent(parent,false);
            image.transform.SetSiblingIndex(1);
            image.raycastTarget = false;
            if (i == pool.Count) pool.Add(image); else pool[i] = image;
        }
        var g = pool[i];
        g.enabled = true;
        g.texture = Border(size,false);
        g.rectTransform.anchoredPosition = at;
        g.rectTransform.sizeDelta = size;
        return g;
    }

    private static void Trim(List<RawImage> pool,int used)
    {
        for (int i=used; i<pool.Count; i++) if (pool[i]) pool[i].enabled=false;
    }

    private static void EnsureCanvas()
    {
        if (!canvas)
        {
            var root = new GameObject("BetterCompass Fishing",typeof(RectTransform));
            Object.DontDestroyOnLoad(root);
            canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 49;
            viewport = new GameObject("Water",typeof(RectTransform)).GetComponent<RectTransform>();
            viewport.SetParent(root.transform,false);
            viewport.anchorMin = viewport.anchorMax = viewport.pivot = Vector2.zero;
            viewport.gameObject.AddComponent<RectMask2D>();
            font = Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Noto Sans CJK SC","Arial"},18);
        }
        canvas.enabled = true;
        viewport.gameObject.SetActive(true);
    }

    private static void ClosePopup()
    {
        if (popup == null) return;
        popup.Dispose();
        popup = null;
        if (!miniPopup && !MapCursor.ModifierHeld(extraModifier))
            MapCursor.Set(CursorUser.Fishing, false);
    }

    private static void Hide()
    {
        ScrollBounds = null;
        ClosePopup();
        miniPopup = false;
        if (canvas) canvas.enabled = false;
        MapCursor.Set(CursorUser.Fishing, false);
    }

    internal static void SceneChanged()
    {
        Hide();
        indexed = null;
        indexedSave = null;
        indexedJournal = null;
        WidePieces.Clear();
        asset = null;
        moving = null;
        rising = null;
        Segments.Clear();
        DetachedSpot = null;
        Trim(Mini,0);
        FishingHistory.Reset();
        FishingTrackingState.ClearJumpRequest();
    }

    internal static void Dispose()
    {
        SceneChanged();
        FishingTrackingState.StopTracking();
        if (canvas) Object.Destroy(canvas.gameObject);
        if (font) Object.Destroy(font);
        foreach (var tex in Textures.Values) Object.Destroy(tex);
        Textures.Clear();
        Large.Clear();
        Mini.Clear();
    }
}
