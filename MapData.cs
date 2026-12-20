using System;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using TeamCherry.SharedUtils;
using UnityEngine;

namespace BetterCompass;

internal sealed class MapData
{
    private delegate Vector2 GetPosition(GameMap map, Vector2 hero, GameMapScene room, GameObject roomObject,
        Vector2 roomPosition, Vector2 roomSize);
    private delegate void GetSceneInfo(GameMap map, string name, MapZone zone,
        out GameMapScene scene, out GameObject room, out Vector2 position);
    private readonly GetSceneInfo findScene = Bind<GetSceneInfo>(typeof(GameMap), "GetSceneInfo");
    private delegate bool IsPinVisible(MapPin pin);
    private delegate Vector2 GetLocalBoundsPosition(GameMap map, Vector2 position, MapZone zone);
    private delegate void PositionWideIcon(InventoryWideMap map, Transform icon, Vector2 at, bool show, MapZone zone);

    private readonly GetPosition project = Bind<GetPosition>(typeof(GameMap), "GetMapPosition");
    private readonly GetLocalBoundsPosition projectWide = Bind<GetLocalBoundsPosition>(typeof(GameMap), "GetPositionLocalBounds");
    private readonly PositionWideIcon positionWideIcon = Bind<PositionWideIcon>(typeof(InventoryWideMap), "PositionIcon");
    private readonly IsPinVisible pinVisible = Bind<IsPinVisible>(typeof(MapPin), "CanBeActive");
    private readonly AccessTools.FieldRef<GameMap, GameMapScene> scene = Ref<GameMapScene>("currentScene");
    private static readonly AccessTools.FieldRef<GameMap, GameObject> sceneObject = Ref<GameObject>("currentSceneObj");
    private readonly AccessTools.FieldRef<GameMap, Vector2> scenePosition = Ref<Vector2>("currentScenePos");
    private readonly AccessTools.FieldRef<GameMap, Vector2> sceneSize = Ref<Vector2>("currentSceneSize");
    private readonly AccessTools.FieldRef<GameMap, MapZone> sceneZone = Ref<MapZone>("currentSceneMapZone");
    private readonly AccessTools.FieldRef<GameMap, GameObject> compass = Ref<GameObject>("compassIcon");
    private readonly AccessTools.FieldRef<InventoryWideMap, Transform> wideCompass =
        AccessTools.FieldRefAccess<InventoryWideMap, Transform>("compassIcon");
    private readonly AccessTools.FieldRef<GameMap, GameObject[,]> markers = Ref<GameObject[,]>("spawnedMapMarkers");
    private readonly AccessTools.FieldRef<GameMap, bool> displayingCompass = Ref<bool>("displayingCompass");
    private readonly AccessTools.FieldRef<GameMapScene, GameMapScene> mappedParent =
        AccessTools.FieldRefAccess<GameMapScene, GameMapScene>("mappedParent");
    private readonly AccessTools.FieldRef<GameMapScene, PlayerDataTest> hideRoom =
        AccessTools.FieldRefAccess<GameMapScene, PlayerDataTest>("hideCondition");
    private readonly AccessTools.FieldRef<MapPinConditional, MapPinConditional.Condition> pinCondition =
        AccessTools.FieldRefAccess<MapPinConditional, MapPinConditional.Condition>("visibleCondition");
    private readonly AccessTools.FieldRef<DeactivatePlayerDataTest, PlayerDataTest> deactivateTest =
        AccessTools.FieldRefAccess<DeactivatePlayerDataTest, PlayerDataTest>("test");
    private readonly List<DeactivateIfPlayerdataFalse> deactivateIfFalse = new List<DeactivateIfPlayerdataFalse>();
    private readonly List<DeactivateIfPlayerdataTrue> deactivateIfTrue = new List<DeactivateIfPlayerdataTrue>();
    private readonly List<DeactivatePlayerDataTest> deactivateTests = new List<DeactivatePlayerDataTest>();

    private readonly AccessTools.FieldRef<GameMap, object[]> zones = Ref<object[]>("mapZoneInfo");
    private readonly AccessTools.FieldRef<object, object[]> parents =
        AccessTools.FieldRefAccess<object[]>(AccessTools.Inner(typeof(GameMap), "ZoneInfo"), "Parents");
    private readonly AccessTools.FieldRef<object, GameObject> parentObject =
        AccessTools.FieldRefAccess<GameObject>(AccessTools.Inner(typeof(GameMap), "ParentInfo"), "Parent");
    private readonly MethodInfo parentUnlocked =
        AccessTools.PropertyGetter(AccessTools.Inner(typeof(GameMap), "ParentInfo"), "IsUnlocked");
    private readonly Dictionary<object, Func<bool>> unlocked = new Dictionary<object, Func<bool>>();
    private static readonly Comparison<MapSprite> SpriteOrder = MapSprite.Compare;

    private GameMap collectedMap, cocoonMap;
    private PlayerData cocoonSave;
    private string cocoonScene;
    private Vector2 deathPosition, deathSize, cocoonPosition;
    private bool cocoonValid;
    private GameObject compassRoot;
    private CompassPortrait portrait, widePortrait;
    private Transform wideRoot;

    internal bool TryPosition(GameMap map, Transform hero, out Vector2 at) =>
        TryPosition(map, hero, out at, out _);

    internal bool TryPosition(GameMap map, Transform hero, out Vector2 at, out GameObject room)
    {
        room = sceneObject(map);
        at = default;
        if (!hero || !room)
            return false;
        at = project(map, hero.position, scene(map), room, scenePosition(map), sceneSize(map));
        return IsFinite(at);
    }

    // Quick map can disable the entire group. Membership is structural, not activeInHierarchy.
    internal static GameMapIsolatedSceneGroup GroupOf(GameObject room) =>
        room && room.transform.parent ? room.transform.parent.GetComponent<GameMapIsolatedSceneGroup>() : null;

    internal static GameMapIsolatedSceneGroup CurrentGroup(GameMap map) => GroupOf(sceneObject(map));

    // WorldMap and wide-map nodes both use the unlocked island group.
    internal static MapScope DisplayedScope(GameMap map, GameManager gm)
    {
        if (gm.sceneName == MapScope.ReturnScene) return new MapScope(null, true);
        var group = CurrentGroup(map);
        // As on the minimap, a locked island must not fall through to mainland.
        return new MapScope(group, false, unavailable: group && !map.IsOnIslandMap());
    }

    internal Vector2? CocoonPosition(GameMap map, MapZone zone, GameMapIsolatedSceneGroup group, PlayerData save, bool enabled, bool refresh)
    {
        var deathScene = save.HeroCorpseScene;
        if (!enabled || string.IsNullOrEmpty(deathScene) || map.GetCorpseMapZone() != zone)
        {
            cocoonScene = null;
            return null;
        }

        // The stock projection searches the map hierarchy. Only resolve it again when the
        // death record or map context changes, not while the player is moving or zooming.
        if (refresh || cocoonMap != map || cocoonSave != save || cocoonScene != deathScene ||
            !deathPosition.Equals(save.HeroDeathScenePos) || !deathSize.Equals(save.HeroDeathSceneSize))
        {
            cocoonMap = map;
            cocoonSave = save;
            cocoonScene = deathScene;
            deathPosition = save.HeroDeathScenePos;
            deathSize = save.HeroDeathSceneSize;
            // Same lookup and projection as GetCorpsePosition, but retain the room identity:
            // islands sharing UNDERSEA can occupy exactly the same map coordinates.
            findScene(map, deathScene, zone, out var room, out var obj, out var origin);
            if (!obj || GroupOf(obj) != group)
            {
                cocoonValid = false;
                return null;
            }
            cocoonPosition = project(map, deathPosition, room, obj, origin, deathSize);
            // GetMapPosition returns this sentinel when there is no mapped room for the corpse.
            cocoonValid = IsFinite(cocoonPosition) && !cocoonPosition.Equals(new Vector2(-1000, -1000));
        }
        return cocoonValid ? cocoonPosition : (Vector2?)null;
    }

    private static bool IsFinite(Vector2 at) =>
        !float.IsNaN(at.x) && !float.IsNaN(at.y) && !float.IsInfinity(at.x) && !float.IsInfinity(at.y);

    internal SpriteArt HornetPortrait(GameMap map)
    {
        CachePortrait(map);
        return portrait?.Artwork;
    }

    private void CachePortrait(GameMap map)
    {
        var root = compass(map);
        if (root == compassRoot && portrait != null)
            return;
        portrait?.Dispose();
        compassRoot = root;
        portrait = root ? new CompassPortrait(root) : null;
    }

    // PositionCompassAndCorpse and the vanilla Update still own the original map and shade.
    internal void ApplyCompass(GameMap map, Transform hero, bool knight, bool equipped, Sprite knightIcon)
    {
        CachePortrait(map);
        if (!compassRoot)
            return;
        if (knight)
            portrait.UseKnight(knightIcon);
        else
            portrait.Restore();
        Vector2 at = default;
        bool show = equipped && TryPosition(map, hero, out at);
        displayingCompass(map) = show;
        if (show)
        {
            var t = compassRoot.transform;
            t.localPosition = new Vector3(at.x, at.y, t.localPosition.z);
        }
        if (compassRoot.activeSelf != show)
            compassRoot.SetActive(show);
    }

    internal void ApplyWideCompass(InventoryWideMap wide, GameMap map, Transform hero, bool equipped, Sprite knightIcon)
    {
        var root = wideCompass(wide);
        if (!root)
            return;
        if (root != wideRoot)
        {
            widePortrait?.Dispose();
            widePortrait = new CompassPortrait(root.gameObject);
            wideRoot = root;
        }
        widePortrait.UseKnight(knightIcon);
        var zone = sceneZone(map);
        Vector2 position = default;
        bool show = equipped && zone > MapZone.NONE && TryPosition(map, hero, out position);
        positionWideIcon(wide, root, show ? projectWide(map, position, zone) : default, show, zone);
    }

    internal void RestorePortrait() => portrait?.Restore();
    internal void RestoreWidePortrait() => widePortrait?.Restore();

    internal void Dispose()
    {
        portrait?.Dispose();
        widePortrait?.Dispose();
    }

    internal bool CanDrawZone(GameMap map, MapZone zone, bool hidden, bool abyss)
    {
        return zone > MapZone.NONE && (int)zone < zones(map).Length &&
            (!hidden || zone == MapZone.THE_SLAB) && (!abyss || zone == MapZone.ABYSS);
    }

    internal void Collect(GameMap map, GameMapIsolatedSceneGroup group, PlayerData save, bool hidden, bool abyss, List<MapSprite> target,
        CustomMapMarkerController customMarkers = null, CollectibleMapOverlay collectibles = null, Settings settings = null)
    {
        target.Clear();
        if (collectedMap != map)
        {
            collectedMap = map;
            unlocked.Clear();
        }
        var root = map.transform;
        var allZones = zones(map);
        for (int z = 1; z < allZones.Length; z++)
        {
            var mapZone = (MapZone)z;
            if (hidden && mapZone != MapZone.THE_SLAB)
                continue;
            if (abyss && mapZone != MapZone.ABYSS)
                continue;

            foreach (object parent in parents(allZones[z]))
            {
                var area = parentObject(parent);
                if (!area)
                    continue;
                if (!unlocked.TryGetValue(parent, out var isUnlocked))
                {
                    isUnlocked = (Func<bool>)parentUnlocked.CreateDelegate(typeof(Func<bool>), parent);
                    unlocked.Add(parent, isUnlocked);
                }
                if (!isUnlocked())
                    continue;
                CollectArea(area.transform, root, group, save, target);
            }
        }

        if (!hidden)
        {
            CollectMarkers(map, save, group, root, target);
            collectibles?.CollectMinimapSprites(map, settings, target);
            if (!group) // Legacy custom pins store mainland coordinates without a group ID.
                customMarkers?.CollectMinimapSprites(map, target);
        }
        target.Sort(SpriteOrder);
    }

    private void CollectArea(Transform area, Transform root, GameMapIsolatedSceneGroup group,
        PlayerData save, List<MapSprite> target)
    {
        var areaTransform = area;
        if (group)
        {
            if (group.transform.parent != areaTransform)
                return;
            areaTransform = group.transform;
        }
        // ToMap includes both the area and optional isolated group offset.
        var areaMatrix = MapSprite.ToMap(areaTransform, root);
        for (int i = 0, count = areaTransform.childCount; i < count; i++)
        {
            var child = areaTransform.GetChild(i);
            if (!child.TryGetComponent<GameMapScene>(out var room) || IsHidden(room))
                continue;
            // SetupMap already applies vanilla visibility (Hidden -> null sprite,
            // Rough -> Shakra's preprinted outline, Mapped/Full -> filled sprite + pins).
            CollectRoom(child, areaMatrix, save, target);
        }
    }

    private bool IsHidden(GameMapScene room)
    {
        var condition = hideRoom(room);
        return condition.TestGroups != null && condition.TestGroups.Length > 0 && condition.IsFulfilled;
    }

    private void CollectRoom(Transform t, Matrix4x4 parentMatrix, PlayerData save, List<MapSprite> target, int pass = 0)
    {
        var go = t.gameObject;
        if (!go.activeSelf || go.TryGetComponent<MapNextAreaDisplay>(out _) || IsDeactivatedByPlayerData(go, save))
            return;
        if (go.TryGetComponent<MapPin>(out var pin))
        {
            // Quick map uses PinsAndKey regardless of the full-map pin filter.
            if (!pinVisible(pin))
                return;
            pass = 2;
        }
        if (go.TryGetComponent<MapPinConditional>(out var conditional) &&
            !(pinCondition(conditional)?.IsFulfilled ?? false))
            return;
        var matrix = parentMatrix * MapSprite.LocalMatrix(t);
        if (go.TryGetComponent<SpriteRenderer>(out var sprite))
            Add(sprite, matrix, pass, target);

        for (int i = 0, count = t.childCount; i < count; i++)
            CollectRoom(t.GetChild(i), matrix, save, target, pass);
    }

    private bool IsDeactivatedByPlayerData(GameObject go, PlayerData save)
    {
        if (save == null)
            return false;

        deactivateIfFalse.Clear();
        go.GetComponents(deactivateIfFalse);
        for (int i = 0; i < deactivateIfFalse.Count; i++)
        {
            var c = deactivateIfFalse[i];
            if (!c || (c.objectToDeactivate && c.objectToDeactivate != go))
                continue;
            if (!string.IsNullOrEmpty(c.boolName) && !save.GetVariable<bool>(c.boolName))
                return true;
        }

        deactivateIfTrue.Clear();
        go.GetComponents(deactivateIfTrue);
        for (int i = 0; i < deactivateIfTrue.Count; i++)
        {
            var c = deactivateIfTrue[i];
            if (!c || (c.objectToDeactivate && c.objectToDeactivate != go))
                continue;
            if (!string.IsNullOrEmpty(c.boolName) && save.GetVariable<bool>(c.boolName))
                return true;
        }

        deactivateTests.Clear();
        go.GetComponents(deactivateTests);
        for (int i = 0; i < deactivateTests.Count; i++)
        {
            var c = deactivateTests[i];
            if (!c)
                continue;
            var test = deactivateTest(c);
            if (test.TestGroups != null && test.TestGroups.Length > 0 && test.IsFulfilled)
                return true;
        }

        return false;
    }

    private void CollectMarkers(GameMap map, PlayerData save, GameMapIsolatedSceneGroup group, Transform root, List<MapSprite> target)
    {
        var nativeMarkers = markers(map);
        var placed = save.GetPlacedMarkers(group ? group.name : null);
        if (nativeMarkers == null || placed == null)
            return;

        for (int type = 0; type < Mathf.Min(placed.Length, nativeMarkers.GetLength(0)); type++)
        {
            var points = placed[type]?.List;
            if (points == null)
                continue;
            for (int index = 0; index < Mathf.Min(points.Count, nativeMarkers.GetLength(1)); index++)
            {
                var marker = nativeMarkers[type, index];
                if (!marker || !marker.TryGetComponent<SpriteRenderer>(out var sprite))
                    continue;
                Vector3 pos = points[index];
                var t = marker.transform;
                var matrix = MapSprite.ToMap(t.parent, root) * Matrix4x4.TRS(pos, t.localRotation, t.localScale);
                Add(sprite, matrix, 3, target);
            }
        }
    }

    private static void Add(SpriteRenderer source, Matrix4x4 matrix, int pass, List<MapSprite> target)
    {
        if (!source.enabled)
            return;
        var sprite = source.sprite;
        var color = source.color;
        if (sprite && color.a > 0.01f)
            target.Add(new MapSprite(source, sprite, color, matrix, pass));
    }

    private static T Bind<T>(Type type, string name) where T : Delegate =>
        (T)(AccessTools.Method(type, name) ?? throw new MissingMethodException(type.FullName, name)).CreateDelegate(typeof(T));
    private static AccessTools.FieldRef<GameMap, T> Ref<T>(string name) => AccessTools.FieldRefAccess<GameMap, T>(name);
}
