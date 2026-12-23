using System;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using TeamCherry.SharedUtils;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace BetterCompass;

internal sealed class CollectibleMapOverlay : IDisposable
{
    private const float TargetRingWorldSize = 0.42f * 0.92f; // Outer ring strictly <= vanilla vendor pin size
    private const float IconInsideRingRatio = 0.68f;
    private const float RefreshIntervalSeconds = 0.5f;

    private delegate Vector2 GetMapPositionDelegate(GameMap map, Vector2 posInScene, GameMapScene room,
        GameObject roomObj, Vector2 roomPos, Vector2 roomSize);

    private static readonly GetMapPositionDelegate ProjectToMap =
        (GetMapPositionDelegate)(AccessTools.Method(typeof(GameMap), "GetMapPosition")
            ?? throw new MissingMethodException(typeof(GameMap).FullName, "GetMapPosition"))
        .CreateDelegate(typeof(GetMapPositionDelegate));

    private static readonly AccessTools.FieldRef<GameMap, object[]> MapZones =
        AccessTools.FieldRefAccess<GameMap, object[]>("mapZoneInfo");
    private static readonly AccessTools.FieldRef<object, object[]> ZoneParents =
        AccessTools.FieldRefAccess<object[]>(AccessTools.Inner(typeof(GameMap), "ZoneInfo"), "Parents");
    private static readonly AccessTools.FieldRef<object, GameObject> ParentObject =
        AccessTools.FieldRefAccess<GameObject>(AccessTools.Inner(typeof(GameMap), "ParentInfo"), "Parent");
    private static readonly MethodInfo ParentUnlockedGetter =
        AccessTools.PropertyGetter(AccessTools.Inner(typeof(GameMap), "ParentInfo"), "IsUnlocked");
    private static readonly AccessTools.FieldRef<GameMap, Transform[]> FleaPinParents =
        AccessTools.FieldRefAccess<GameMap, Transform[]>("fleaPinParents");
    private static readonly AccessTools.FieldRef<GameMap, Transform> MarkerParent =
        AccessTools.FieldRefAccess<GameMap, Transform>("markerParent");
    private static readonly AccessTools.FieldRef<GameMap, GameObject[]> MarkerTemplates =
        AccessTools.FieldRefAccess<GameMap, GameObject[]>("mapMarkerTemplates");
    private static readonly AccessTools.FieldRef<GameMap, bool> GameMapZoomed =
        AccessTools.FieldRefAccess<GameMap, bool>("isZoomed");
    private static readonly AccessTools.FieldRef<GameMap, InventoryMapManager> GameMapManager =
        AccessTools.FieldRefAccess<GameMap, InventoryMapManager>("mapManager");
    private static readonly AccessTools.FieldRef<InventoryMapManager, bool> ManagerZoomed =
        AccessTools.FieldRefAccess<InventoryMapManager, bool>("isZoomed");
    private static readonly AccessTools.FieldRef<InventoryMapManager, Camera> ManagerCamera =
        AccessTools.FieldRefAccess<InventoryMapManager, Camera>("mapCamera");
    private static readonly AccessTools.FieldRef<GameMapScene, PlayerDataTest> HideRoom =
        AccessTools.FieldRefAccess<GameMapScene, PlayerDataTest>("hideCondition");

    private readonly struct ParentEntranceFallback
    {
        internal readonly string ParentScene;
        internal readonly float DoorX;
        internal readonly float DoorY;
        internal readonly float ParentW;
        internal readonly float ParentH;

        internal ParentEntranceFallback(string parentScene, float doorX, float doorY, float parentW, float parentH)
        {
            ParentScene = parentScene;
            DoorX = doorX;
            DoorY = doorY;
            ParentW = parentW;
            ParentH = parentH;
        }
    }

    // Entrance anchors for interiors with no map node or no bounds sprite.
    private static readonly Dictionary<string, ParentEntranceFallback> HiddenRoomParentEntrances =
        new Dictionary<string, ParentEntranceFallback>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ant_Merchant"] = new ParentEntranceFallback("Ant_14", 0.5f, 93.0f, 29f, 130f),
            ["Bay_Mansion_Basement"] = new ParentEntranceFallback("Bay_Mansion_Interior", 402.0f, 0.5f, 420f, 63f),
            ["Belltown_Room_shellwood"] = new ParentEntranceFallback("Shellwood_01", 129.0f, 37.0f, 132f, 98f),
            ["Bone_East_LavaChallenge"] = new ParentEntranceFallback("Bone_East_14b", 187.53f, 23.60f, 309f, 75f),
            ["Bone_East_Weavehome"] = new ParentEntranceFallback("Bone_East_14b", 306.5f, 12.0f, 309f, 75f),
            ["Chapel_Wanderer"] = new ParentEntranceFallback("Bonegrave", 197.97f, 6.73f, 315f, 82f),
            ["Cradle_03_Destroyed"] = new ParentEntranceFallback("Cradle_01_Destroyed", 45.5f, 89.5f, 80f, 89f),
            ["Dust_Barb"] = new ParentEntranceFallback("Dust_03", 132.0f, 0.5f, 145f, 40f),
            ["Dust_Chef"] = new ParentEntranceFallback("Dust_03", 126.5f, 39.5f, 145f, 40f),
            ["Dust_Shack"] = new ParentEntranceFallback("Dust_04", 85.43f, 69.83f, 110f, 90f),
            ["Halfway_01"] = new ParentEntranceFallback("Greymoor_03", 71.5f, 15.0f, 120f, 140f),
            ["Hang_06_bank"] = new ParentEntranceFallback("Hang_06", 16.29f, 17.69f, 86f, 30f),
            ["Room_Forge"] = new ParentEntranceFallback("Dock_02", 0.5f, 82.0f, 125f, 101f),
            ["Tut_05"] = new ParentEntranceFallback("Tut_04", 87f, 29f, 87f, 36f),
            ["Bay_Island_Lab"] = new ParentEntranceFallback("Bay_Island", 323.01f, 131.22f, 630f, 198f),
        };

    private static readonly Dictionary<string, string> FleaSubRoomParents =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Bone_East_10_Church"] = "Bone_East_10",
            ["Slab_Cell"] = "Slab_13",
            ["Under_23"] = "Wisp_09",
        };

    // A single distinct neighbour in the TransitionPoint graph. Never follow parents recursively.
    private static readonly Dictionary<string, string> DeadEndSideRoomParents =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Abyss_04"] = "Abyss_01",
            ["Ant_08"] = "Halfway_01",
            ["Ant_19"] = "Ant_20",
            ["Ant_21"] = "Ant_14",
            ["Ant_Merchant"] = "Ant_14",
            ["Arborium_09"] = "Arborium_01",
            ["Arborium_10"] = "Arborium_03",
            ["Bay_06"] = "Bay_02",
            ["Bay_Cave_07"] = "Bay_Cave_12",
            ["Bay_Cave_10"] = "Bay_Cave_12",
            ["Bay_Cave_11"] = "Bay_Cave_02",
            ["Bay_Island_Lab"] = "Bay_Island",
            ["Bay_Mansion_Basement"] = "Bay_Mansion_Interior",
            ["Bellshrine_Coral"] = "Coral_38",
            ["Belltown_08"] = "Wisp_02",
            ["Belltown_Room_shellwood"] = "Shellwood_01",
            ["Bellway_Peak_02"] = "Bellway_Peak",
            ["Bone_12"] = "Bone_08",
            ["Bone_17"] = "Bone_03",
            ["Bone_18"] = "Bone_06",
            ["Bone_East_13"] = "Dock_04",
            ["Bone_East_20"] = "Bone_East_09",
            ["Bone_East_22"] = "Bone_East_07",
            ["Bone_East_LavaChallenge"] = "Bone_East_14b",
            ["Bone_East_Weavehome"] = "Bone_East_14b",
            ["Chapel_Wanderer"] = "Bonegrave",
            ["Cog_07"] = "Cog_04",
            ["Cog_10"] = "Cog_05",
            ["Coral_19b"] = "Coral_19",
            ["Coral_29"] = "Coral_35b",
            ["Coral_33"] = "Coral_43",
            ["Coral_36"] = "Coral_35",
            ["Coral_41"] = "Coral_35b",
            ["Coral_Tower_01"] = "Coral_28",
            ["Crawl_05"] = "Crawl_03",
            ["Crawl_06"] = "Crawl_02",
            ["Dock_03d"] = "Dock_03c",
            ["Dock_13"] = "Dock_15",
            ["Dock_16"] = "Bellway_02",
            ["Dust_12"] = "Dust_06",
            ["Dust_Barb"] = "Dust_03",
            ["Dust_Shack"] = "Dust_04",
            ["Greymoor_20c"] = "Greymoor_20b",
            ["Greymoor_21"] = "Greymoor_13",
            ["Greymoor_22"] = "Greymoor_15b",
            ["Greymoor_24"] = "Greymoor_03",
            ["Hang_03_top"] = "Hang_03",
            ["Hang_06_bank"] = "Hang_06",
            ["Hang_09"] = "Hang_08",
            ["Hang_12"] = "Hang_04",
            ["Library_16"] = "Library_04",
            ["Peak_04c"] = "Bellway_Peak",
            ["Peak_06"] = "Peak_06b",
            ["Room_CrowCourt_02"] = "Room_CrowCourt",
            ["Shadow_13"] = "Shadow_11",
            ["Shadow_28"] = "Shadow_09",
            ["Shadow_Bilehaven_Room"] = "Shadow_18",
            ["Shadow_Weavehome"] = "Shadow_09",
            ["Shellwood_14"] = "Shellwood_03",
            ["Slab_10b"] = "Slab_10c",
            ["Slab_12"] = "Slab_03",
            ["Slab_16b"] = "Slab_16",
            ["Slab_17"] = "Slab_03",
            ["Slab_Cell"] = "Slab_13",
            ["Song_07"] = "Song_05",
            ["Song_14"] = "Song_12",
            ["Song_26"] = "Song_12",
            ["Song_Tower_01"] = "Tube_Hub",
            ["Tut_02"] = "Tut_01",
            ["Tut_05"] = "Tut_04",
            ["Under_03"] = "Under_03c",
            ["Under_12"] = "Under_05",
            ["Under_14"] = "Under_02",
            ["Under_16"] = "Under_02",
            ["Under_19b"] = "Under_19c",
            ["Under_20"] = "Under_17",
            ["Under_21"] = "Under_13",
            ["Ward_05"] = "Ward_01",
            ["Ward_07"] = "Ward_03",
            ["Weave_03"] = "Weave_07",
            ["Weave_05b"] = "Weave_08",
            ["Weave_14"] = "Weave_11",
            ["Wisp_06"] = "Wisp_03",
            ["Wisp_07"] = "Wisp_08",
        };

    // Only allow direct approaches. A return transition can sit behind a one-way wall
    // or an inside lever; never infer access from adjacency or a different zone's map.
    private static readonly Dictionary<string, string[]> DirectBranchParents =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ant_20"] = new[] { "Ant_14" },
            ["Arborium_07"] = new[] { "Arborium_01" },
            ["Arborium_08"] = new[] { "Arborium_07" },
            ["Bay_Mansion_Interior_top"] = new[] { "Bay_Mansion" },
            ["Bellway_City"] = new[] { "Song_20" },
            ["Bone_11b"] = new[] { "Bone_01b", "Bone_11" },
            ["Bone_East_17b"] = new[] { "Bone_East_17" },
            ["Bone_East_25"] = new[] { "Bone_East_27" },
            ["Cradle_03_Destroyed"] = new[] { "Cradle_01_Destroyed" },
            ["Crawl_09"] = new[] { "Crawl_07" },
            ["Dock_03c"] = new[] { "Dock_03" },
            ["Dust_Chef"] = new[] { "Dust_03" },
            ["Halfway_01"] = new[] { "Greymoor_03" },
            ["Hang_10"] = new[] { "Hang_08" },
            ["Hang_16"] = new[] { "Hang_08" },
            ["Shadow_11"] = new[] { "Shadow_26" },
            ["Shellwood_25"] = new[] { "Mosstown_03" },
            ["Slab_18"] = new[] { "Slab_21" },
            ["Slab_Cell_Quiet"] = new[] { "Slab_08" },
            ["Song_09b"] = new[] { "Song_09" },
            ["Weave_08"] = new[] { "Weave_13" },
            ["Weave_11"] = new[] { "Weave_02" },
            ["Wisp_08"] = new[] { "Wisp_04" },
        };

    // Collectibles sitting in a physically disconnected sub-section of a room that can only be entered
    // from another room/zone: require that access room to be explored & its zone map unlocked before showing.
    private static readonly Dictionary<(string Scene, string Item), string> SplitSectionRequiredAccessRooms =
        new Dictionary<(string Scene, string Item), string>
        {
            [("Under_08", "R Psalm Cylinder")] = "Ward_02",
            [("Bonetown", "R Weaver Totem")] = "Bonegrave",
            [("Bone_East_04b", "Rosary_Set_Frayed")] = "Ant_05b",
        };

    private sealed class RoomRef
    {
        internal GameMapScene Room;
        internal GameObject RoomObj;
        internal Func<bool> IsZoneUnlocked;
        internal Vector2 RoomPosInMap;
        internal Rect BoundsInMap;
        internal MapZone Zone;
        internal GameMapIsolatedSceneGroup Group;
    }

    private sealed class FleaPinRef
    {
        internal Transform PinTransform;
        internal string PlayerDataBool;
        internal Vector2 MapLocalPos;
        internal RoomRef OwningRoom;
        internal RoomRef AccessRoom;
    }

    private sealed class PinVisual
    {
        internal GameObject Root;
        internal Transform Transform;
        internal SpriteRenderer RingRenderer;
        internal SpriteRenderer IconRenderer;
        internal SpriteRenderer ZoneRenderer;
        internal bool Active;
        internal bool PrerequisiteMet;
        internal bool IsAbilityOnly;
        internal bool IsNoteOnly;
        internal string PinKey;
        internal string ItemTitle;
        internal string PrerequisiteDesc;
    }

    private readonly BepInEx.Logging.ManualLogSource log;
    private readonly Dictionary<string, RoomRef> roomsByName = new Dictionary<string, RoomRef>(StringComparer.OrdinalIgnoreCase);
    private readonly List<RoomRef> allRooms = new List<RoomRef>();
    private readonly List<FleaPinRef> fleaPins = new List<FleaPinRef>();
    private readonly List<PinVisual> pool = new List<PinVisual>();
    private readonly Dictionary<string, Sprite> itemIcons = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<CollectibleCategory, Sprite> categoryFallbackIcons = new Dictionary<CollectibleCategory, Sprite>();
    private readonly Dictionary<string, BasicQuestBase> questCache = new Dictionary<string, BasicQuestBase>(StringComparer.OrdinalIgnoreCase);
    private readonly List<AsyncOperationHandle> assetHandles = new List<AsyncOperationHandle>();

    private GameMap trackedMap;
    private Transform trackedMarkerParent;
    private GameObject container;
    private int templateLayer;
    private int templateSortingLayerId;
    private int templateSortingOrder = 0;
    private float pinLocalZ = -0.35f;
    private float baseRingWorldSize = TargetRingWorldSize;

    private Texture2D ringTexture;
    private Sprite ringSprite;
    private Texture2D ringTextureRed;
    private Sprite ringSpriteRed;
    private Texture2D ringTextureGreen;
    private Sprite ringSpriteGreen;
    private Texture2D zoneTexture;
    private Sprite zoneSprite;
    private Sprite fleaSprite;
    private CollectiblePrereqTooltip prereqTooltip;
    private string selectedPrereqPinKey;

    private bool fakeCollectablesStarted;
    private bool questsIndexed;
    private int lastConfigSig = -1;
    private int lastExploredCount = -1;
    private bool lastFullMapVisible;
    private int lastActivePinCount = -1;
    private float nextRefreshTime;
    private bool forceRefresh;
    private GameMapIsolatedSceneGroup displayedGroup;
    private string liveCollectedScene;
    private readonly Dictionary<(string scene, string item), (float X, float Y)> livePickupPositions = new();
    private readonly Dictionary<bool, bool> liveCrawlWorms = new();
    private readonly HashSet<string> liveSceneCollected = new HashSet<string>(StringComparer.Ordinal);
    private static Dictionary<string, HashSet<string>> catalogPersistIdsByScene;

    internal CollectibleMapOverlay(BepInEx.Logging.ManualLogSource log)
    {
        this.log = log;
    }

    internal void RequestRefresh() => forceRefresh = true;

    internal void OnSceneChanged()
    {
        liveSceneCollected.Clear();
        liveCollectedScene = null;
        forceRefresh = true;
    }

    internal void MarkPickedUpInScene(string sceneName, string objectId)
    {
        if (string.IsNullOrEmpty(objectId))
            return;
        string baseScene = string.IsNullOrEmpty(sceneName)
            ? GameManager.GetBaseSceneName(SceneManager.GetActiveScene().name)
            : GameManager.GetBaseSceneName(sceneName);
        if (string.IsNullOrEmpty(baseScene))
            return;
        if (!string.Equals(baseScene, liveCollectedScene, StringComparison.Ordinal))
        {
            liveSceneCollected.Clear();
            liveCollectedScene = baseScene;
        }
        if (liveSceneCollected.Add(baseScene + "|" + objectId))
            forceRefresh = true;
    }

    internal bool Update(GameManager gm, GameMap map, Settings settings, bool inventoryOpen, bool quickMapOpen)
    {
        if (!gm || !map || settings == null)
            return false;

        var save = gm.playerData;
        if (save == null)
            return false;

        int sig = settings.CollectibleConfigSignature();
        bool enabled = settings.ShowCollectibles.Value;

        if (!enabled)
        {
            bool changed = lastActivePinCount > 0 || (container && container.activeSelf);
            HideAll();
            ClosePrereqTooltip();
            lastConfigSig = sig;
            lastActivePinCount = 0;
            return changed;
        }

        EnsureRingSprites();
        EnsureFakeCollectablesLoaded();
        EnsureMapIndexed(map);
        EnsureContainer(map);

        bool configChanged = sig != lastConfigSig;
        bool fullMapZoomed = inventoryOpen && IsFullMapZoomed(map);
        bool fullMapVisible = fullMapZoomed || quickMapOpen;
        int exploredCount = (save.scenesMapped?.Count ?? 0) + (save.scenesVisited?.Count ?? 0);
        var group = MapData.CurrentGroup(map);
        bool needRefresh = configChanged || group != displayedGroup
            || forceRefresh
            || exploredCount != lastExploredCount
            || fullMapVisible != lastFullMapVisible
            || Time.unscaledTime >= nextRefreshTime;

        if (container && container.activeSelf != fullMapVisible)
            container.SetActive(fullMapVisible);

        bool dirty = false;
        if (needRefresh)
        {
            bool wasForced = forceRefresh || displayedGroup != group;
            displayedGroup = group;
            forceRefresh = false;
            lastConfigSig = sig;
            lastExploredCount = exploredCount;
            lastFullMapVisible = fullMapVisible;
            nextRefreshTime = Time.unscaledTime + RefreshIntervalSeconds;

            int activeCount = RebuildVisiblePins(map, save, settings);
            dirty = activeCount != lastActivePinCount || configChanged || wasForced;
            lastActivePinCount = activeCount;
        }

        UpdatePrereqTooltipInteraction(map, settings, fullMapZoomed);
        return dirty;
    }

    internal void CollectMinimapSprites(GameMap map, Settings settings, List<MapSprite> target)
    {
        if (!map || settings == null || !settings.ShowCollectibles.Value || !container || displayedGroup != MapData.CurrentGroup(map))
            return;

        var root = map.transform;
        var containerMatrix = MapSprite.ToMap(container.transform, root);
        for (int i = 0; i < pool.Count; i++)
        {
            var pin = pool[i];
            if (!pin.Active || !pin.Transform)
                continue;

            var pinMatrix = containerMatrix * MapSprite.LocalMatrix(pin.Transform);
            if (pin.ZoneRenderer && pin.ZoneRenderer.enabled && pin.ZoneRenderer.sprite)
            {
                var zoneMatrix = pinMatrix * MapSprite.LocalMatrix(pin.ZoneRenderer.transform);
                target.Add(new MapSprite(pin.ZoneRenderer, pin.ZoneRenderer.sprite, pin.ZoneRenderer.color, zoneMatrix, 1));
            }
            if (pin.RingRenderer && pin.RingRenderer.sprite)
            {
                var ringMatrix = pinMatrix * MapSprite.LocalMatrix(pin.RingRenderer.transform);
                target.Add(new MapSprite(pin.RingRenderer, pin.RingRenderer.sprite, pin.RingRenderer.color, ringMatrix, 1));
            }
            if (pin.IconRenderer && pin.IconRenderer.sprite)
            {
                var iconMatrix = pinMatrix * MapSprite.LocalMatrix(pin.IconRenderer.transform);
                target.Add(new MapSprite(pin.IconRenderer, pin.IconRenderer.sprite, pin.IconRenderer.color, iconMatrix, 1));
            }
        }
    }

    public void Dispose()
    {
        if (container)
        {
            UnityEngine.Object.Destroy(container);
            container = null;
        }
        pool.Clear();
        roomsByName.Clear();
        allRooms.Clear();
        fleaPins.Clear();
        for (int i = 0; i < assetHandles.Count; i++)
        {
            if (assetHandles[i].IsValid())
                Addressables.Release(assetHandles[i]);
        }
        assetHandles.Clear();
        prereqTooltip?.Dispose();
        prereqTooltip = null;
        DestroyRing(ref ringSprite, ref ringTexture);
        DestroyRing(ref ringSpriteRed, ref ringTextureRed);
        DestroyRing(ref ringSpriteGreen, ref ringTextureGreen);
        DestroyRing(ref zoneSprite, ref zoneTexture);
    }

    private static void DestroyRing(ref Sprite sp, ref Texture2D tex)
    {
        if (sp)
        {
            UnityEngine.Object.Destroy(sp);
            sp = null;
        }
        if (tex)
        {
            UnityEngine.Object.Destroy(tex);
            tex = null;
        }
    }

    private void HideAll()
    {
        for (int i = 0; i < pool.Count; i++)
        {
            pool[i].Active = false;
            if (pool[i].Root && pool[i].Root.activeSelf)
                pool[i].Root.SetActive(false);
        }
        if (container && container.activeSelf)
            container.SetActive(false);
    }

    private int RebuildVisiblePins(GameMap map, PlayerData save, Settings settings)
    {
        int used = 0;
        var mapRoot = map.transform;
        var parentT = container ? container.transform : null;
        if (!parentT)
            return 0;

        // 0. Sync live PersistentBoolItem states in the active scene so pickups vanish immediately before leaving the room
        RefreshLiveScenePersistentBools();

        // 1. World catalog entries
        bool showAll = settings.ShowAllCollectibles.Value;
        bool showPrereq = settings.ShowPrerequisiteItems.Value;
        var entries = CollectibleCatalog.WorldEntries;
        for (int i = 0; i < entries.Length; i++)
        {
            ref readonly var entry = ref entries[i];
            if (!settings.IsCategoryEnabled(entry.Category))
                continue;

            bool hasPrereq = !string.IsNullOrEmpty(entry.RequiredQuest) || !string.IsNullOrEmpty(entry.RequiredPlayerDataBool);
            bool pdMet = string.IsNullOrEmpty(entry.RequiredPlayerDataBool) || SafeGetBool(save, entry.RequiredPlayerDataBool);
            bool questMet = IsQuestSatisfied(entry);
            bool prereqMet = pdMet && questMet;

            // If this is a quest-target collectible and its quest is already completed, do not show.
            if (!string.IsNullOrEmpty(entry.RequiredQuest) && EndsWithQuest(entry) && IsQuestCompleted(entry.RequiredQuest))
                continue;

            if (hasPrereq && !prereqMet && !showPrereq && !showAll)
                continue;
            if (IsCollected(entry, save))
                continue;
            bool activeTarget = !showAll && prereqMet && IsActiveCollectionTarget(entry);
            if (!TryResolvePinRoom(entry, save, out var roomRef, out var anchor, showAll, activeTarget))
                continue;

            if (roomRef.Group != displayedGroup)
                continue;
            bool usingParentEntrance = anchor.HasValue;
            float projW = anchor?.ParentW ?? entry.SceneWidth;
            float projH = anchor?.ParentH ?? entry.SceneHeight;
            var pickup = PickupPosition(entry, save);
            float clampedX = Mathf.Clamp(anchor?.DoorX ?? pickup.X, 0f, projW);
            float clampedY = Mathf.Clamp(anchor?.DoorY ?? pickup.Y, 0f, projH);
            Vector2 mapPos = ProjectToMap(map, new Vector2(clampedX, clampedY),
                roomRef.Room, roomRef.RoomObj, roomRef.RoomPosInMap,
                new Vector2(projW, projH));
            if (float.IsNaN(mapPos.x) || float.IsNaN(mapPos.y) || mapPos.x < -900f)
                continue;
            var sprite = ResolveIcon(entry.Category, entry.ItemName);
            if (!sprite)
                continue;

            string tools = SpeedTrialTools(entry, save, out bool toolsMet);
            hasPrereq |= tools != null;
            prereqMet &= toolsMet;
            // The key gates access, not visibility. Apply it after the map filters.
            bool bedroomAccess = entry.ItemName != "Mansion Locket" || HasBedroomAccess(save);
            prereqMet &= bedroomAccess;
            Sprite chosenRing = (hasPrereq && showPrereq)
                ? (prereqMet ? ringSpriteGreen : ringSpriteRed)
                : ringSprite;
            bool isDropZone = IsDropZoneEntry(entry);
            bool hasAbility = TryGetAbilityRequirement(entry, save, out bool abilityMet, out string abilityDesc);
            string acquireNote = GetAcquisitionNote(entry, out bool includesPrerequisite, bedroomAccess, questMet);
            bool hasNote = !string.IsNullOrEmpty(acquireNote);
            bool hasDetails = hasPrereq || hasAbility || isDropZone || usingParentEntrance || hasNote;
            bool isNoteOnly = !hasPrereq && !hasAbility && (hasNote || usingParentEntrance);
            bool isAbilityOnly = !hasPrereq && hasAbility;
            bool tooltipMet = isNoteOnly ? true : (isAbilityOnly ? abilityMet : (prereqMet && (!hasAbility || abilityMet)));

            string pinKey = $"{entry.Category}:{entry.SceneName}:{entry.ItemName}:{i}";
            string title = ItemBubbleTitle(entry);
            string desc = string.Empty;
            if (hasDetails)
            {
                var descParts = new List<string>(4);
                if (tools != null)
                    descParts.Add(tools);
                else if (hasPrereq)
                    descParts.Add(includesPrerequisite ? acquireNote : DescribePrerequisite(entry));
                if (!string.IsNullOrEmpty(abilityDesc))
                    descParts.Add(abilityDesc);
                if (hasNote && !includesPrerequisite)
                    descParts.Add(acquireNote);
                if (usingParentEntrance)
                    descParts.Add(entry.PersistId == "BayFortMemoryLocket" ? "从此处进入潜艇" : "从此处进入支路");
                desc = string.Join("\n", descParts);
            }

            float zoneWorldRadius = isDropZone ? ComputeDropZoneWorldSize(roomRef) : 0f;
            PlacePin(used++, mapRoot, parentT, mapPos, sprite, chosenRing, tooltipMet, isAbilityOnly, isNoteOnly, zoneWorldRadius, pinKey, title, desc);
        }

        // 2. Native Fleas from GameMap.fleaPinParents
        if (settings.IsCategoryEnabled(CollectibleCategory.Flea) && fleaSprite)
        {
            for (int i = 0; i < fleaPins.Count; i++)
            {
                var fp = fleaPins[i];
                if (fp.OwningRoom == null || fp.OwningRoom.Group != displayedGroup || !ShouldShowFlea(fp.PlayerDataBool, fp.OwningRoom, fp.AccessRoom, save, showAll))
                    continue;
                // Avoid double-drawing if vanilla Vog flea pin is already visibly active
                if (fp.PinTransform && fp.PinTransform.gameObject.activeInHierarchy)
                    continue;

                PlacePin(used++, mapRoot, parentT, fp.MapLocalPos, fleaSprite, ringSprite, true, false, true, 0f,
                    $"Flea:{fp.PlayerDataBool}", BubbleTitle("跳蚤", fp.OwningRoom), FleaHint(fp.PlayerDataBool));
            }
        }

        for (int i = used; i < pool.Count; i++)
        {
            pool[i].Active = false;
            if (pool[i].Root && pool[i].Root.activeSelf)
                pool[i].Root.SetActive(false);
        }

        return used;
    }

    private void PlacePin(int index, Transform mapRoot, Transform containerTransform, Vector2 mapLocalPos, Sprite icon,
        Sprite chosenRing, bool prerequisiteMet, bool isAbilityOnly, bool isNoteOnly, float zoneWorldSize, string pinKey, string itemTitle, string prereqDesc)
    {
        PinVisual pin = GetOrCreatePin(index, containerTransform);
        pin.PrerequisiteMet = prerequisiteMet;
        pin.IsAbilityOnly = isAbilityOnly;
        pin.IsNoteOnly = isNoteOnly;
        pin.PinKey = pinKey;
        pin.ItemTitle = itemTitle;
        pin.PrerequisiteDesc = prereqDesc;
        pin.Transform.localPosition = new Vector3(mapLocalPos.x, mapLocalPos.y, pinLocalZ);
        pin.Transform.localRotation = Quaternion.identity;
        pin.Transform.localScale = Vector3.one;

        if (pin.ZoneRenderer)
        {
            if (zoneWorldSize > 0.05f && zoneSprite)
            {
                if (pin.ZoneRenderer.sprite != zoneSprite)
                    pin.ZoneRenderer.sprite = zoneSprite;
                float zMaxDim = Mathf.Max(zoneSprite.bounds.size.x, zoneSprite.bounds.size.y, 0.01f);
                float zScale = zoneWorldSize / zMaxDim;
                pin.ZoneRenderer.transform.localScale = new Vector3(zScale, zScale, 1f);
                pin.ZoneRenderer.color = prerequisiteMet
                    ? new Color(0.55f, 0.92f, 0.72f, 0.85f)
                    : new Color(0.92f, 0.78f, 0.48f, 0.80f);
                pin.ZoneRenderer.enabled = true;
            }
            else
            {
                pin.ZoneRenderer.enabled = false;
            }
        }

        if (pin.IconRenderer.sprite != icon)
            pin.IconRenderer.sprite = icon;

        float iconWorldSize = baseRingWorldSize * IconInsideRingRatio;
        Vector2 sz = icon.bounds.size;
        float maxDim = Mathf.Max(sz.x, sz.y, 0.01f);
        float iconScale = iconWorldSize / maxDim;
        pin.IconRenderer.transform.localScale = new Vector3(iconScale, iconScale, 1f);
        // Compensate non-centered sprite pivots so the icon is centered inside the ring and on the exact coordinate.
        Vector3 bc = icon.bounds.center;
        pin.IconRenderer.transform.localPosition = new Vector3(-bc.x * iconScale, -bc.y * iconScale, 0f);

        var ringToUse = chosenRing ? chosenRing : ringSprite;
        if (ringToUse)
        {
            if (pin.RingRenderer.sprite != ringToUse)
                pin.RingRenderer.sprite = ringToUse;
            // Outer ring diameter is strictly <= 92% of vanilla vendor pin size.
            float ringMaxDim = Mathf.Max(ringToUse.bounds.size.x, ringToUse.bounds.size.y, 0.01f);
            float ringScale = baseRingWorldSize / ringMaxDim;
            pin.RingRenderer.transform.localScale = new Vector3(ringScale, ringScale, 1f);
        }

        pin.Active = true;
        if (!pin.Root.activeSelf)
            pin.Root.SetActive(true);
    }

    private PinVisual GetOrCreatePin(int index, Transform parent)
    {
        while (pool.Count <= index)
        {
            var root = new GameObject($"CollectiblePin_{pool.Count}");
            root.layer = templateLayer;
            root.transform.SetParent(parent, false);

            var zoneGo = new GameObject("DropZoneArea");
            zoneGo.layer = templateLayer;
            zoneGo.transform.SetParent(root.transform, false);
            zoneGo.transform.localPosition = new Vector3(0f, 0f, 0.012f);
            var zoneSr = zoneGo.AddComponent<SpriteRenderer>();
            zoneSr.sortingLayerID = templateSortingLayerId;
            zoneSr.sortingOrder = templateSortingOrder;
            zoneSr.color = Color.white;
            zoneSr.enabled = false;

            var ringGo = new GameObject("BellhartRing");
            ringGo.layer = templateLayer;
            ringGo.transform.SetParent(root.transform, false);
            ringGo.transform.localPosition = new Vector3(0f, 0f, 0.005f);
            var ringSr = ringGo.AddComponent<SpriteRenderer>();
            ringSr.sortingLayerID = templateSortingLayerId;
            ringSr.sortingOrder = templateSortingOrder;
            ringSr.color = Color.white;

            var iconGo = new GameObject("Icon");
            iconGo.layer = templateLayer;
            iconGo.transform.SetParent(root.transform, false);
            iconGo.transform.localPosition = Vector3.zero;
            var iconSr = iconGo.AddComponent<SpriteRenderer>();
            iconSr.sortingLayerID = templateSortingLayerId;
            iconSr.sortingOrder = templateSortingOrder;
            iconSr.color = Color.white;

            pool.Add(new PinVisual
            {
                Root = root,
                Transform = root.transform,
                ZoneRenderer = zoneSr,
                RingRenderer = ringSr,
                IconRenderer = iconSr,
                Active = false,
            });
        }
        return pool[index];
    }

    private bool ShouldShowFlea(string flag, RoomRef owner, RoomRef access, PlayerData save, bool showAll)
    {
        if (!string.IsNullOrEmpty(flag) && SafeGetBool(save, flag))
            return false;
        // Under_23 owns the pin, but only Wisp_09 reaches its disconnected chamber.
        if (string.Equals(flag, "SavedFlea_Under_23", StringComparison.OrdinalIgnoreCase))
            return showAll || IsRoomExploredAndUnlocked(access, save);
        // Native flea pins already carry their own map coordinates.
        return showAll || IsRoomRevealed(owner, save) || IsRoomExploredAndUnlocked(access, save);
    }

    // Called after the quest, story and completion filters. Berries stay collectible
    // outside the quest; acceptance only adds the outline preview.
    private bool IsActiveCollectionTarget(in CollectibleEntry entry)
    {
        if (entry.Category == CollectibleCategory.Mossberry)
            return ResolveQuest("Mossberry Collection 1") is FullQuestBase quest && quest.IsAccepted && !quest.IsCompleted;
        return IsQuestTargetCategory(entry.Category) && !string.IsNullOrEmpty(entry.RequiredQuest);
    }

    private bool HasTargetOutline(in CollectibleEntry entry)
    {
        // Only the left side has an outline; the berry is in the hidden right section.
        // This exception affects preview only, never the existing exploration rules.
        if (entry.SceneName == "Bone_05b" && entry.Category == CollectibleCategory.Mossberry)
            return false;
        return HasQuestOutline(entry.MappedFragment ?? entry.SceneName)
            || (entry.AlternateFragment != null && HasQuestOutline(entry.AlternateFragment));
    }

    private bool HasQuestOutline(string name)
    {
        return roomsByName.TryGetValue(name, out var part) && part.Room
            && part.Room.InitialState == GameMapScene.States.Rough && IsFragmentDrawn(name);
    }

    private bool TryResolvePinRoom(in CollectibleEntry entry, PlayerData save, out RoomRef room,
        out ParentEntranceFallback? anchor, bool showAll = false, bool activeTarget = false)
    {
        anchor = null;
        roomsByName.TryGetValue(entry.SceneName, out room);
        if (!showAll && SplitSectionRequiredAccessRooms.TryGetValue((entry.SceneName, entry.ItemName), out var access)
            && (!roomsByName.TryGetValue(access, out var accessRoom) || !IsRoomExploredAndUnlocked(accessRoom, save)))
            return false;

        if (HiddenRoomParentEntrances.TryGetValue(entry.SceneName, out var door)
            && (room == null || !room.Room || !room.Room.BoundsSprite)
            && roomsByName.TryGetValue(door.ParentScene, out var approach)
            && (showAll ? IsRoomVisibleByStory(approach) : IsRoomExploredAndUnlocked(approach, save)))
        {
            room = approach;
            anchor = door;
            return true;
        }
        // Armada Vehicles switches between Present and Departed on quest acceptance.
        // Both pickups use the same persistent ID. The submarine has no map sprite.
        if (entry.PersistId == "BayFortMemoryLocket")
        {
            var departure = ResolveQuest("Bay Final Treasure Final");
            if (!departure || !departure.IsAccepted)
                anchor = new ParentEntranceFallback(entry.SceneName, 111.83f, 11.81f, entry.SceneWidth, entry.SceneHeight);
        }
        if (showAll) return IsRoomVisibleByStory(room);

        // Only a visible native outline in a purchased area may replace exploration.
        // Never promote a hidden entrance, a blank projection root or a reward.
        if (activeTarget && IsRoomVisibleByStory(room) && room.IsZoneUnlocked() && room.Room.BoundsSprite
            && !HiddenRoomParentEntrances.ContainsKey(entry.SceneName)
            && HasTargetOutline(entry))
            return true;

        if (!IsRoomRevealed(room, save, entry.ItemName)) return false;

        // A root can be blank or draw just one side. Keep its coordinates, but don't
        // use its visibility to reveal a pickup on a separate rough outline.
        if (entry.MappedFragment == null || IsFragmentDrawn(entry.MappedFragment, requireMapped: true)
            || (entry.AlternateFragment != null && IsFragmentDrawn(entry.AlternateFragment, requireMapped: true)))
            return true;

        // Buying the Peak map must not hide the already drawn Slab approach.
        return entry.SceneName == "Peak_01" && entry.ItemName == "Silk Spool"
            && save.scenesVisited?.Contains(entry.SceneName) == true && room.Room.BoundsSprite
            && IsFragmentDrawn("Peak_01_right_mid");
    }

    private bool IsRoomRevealed(RoomRef roomRef, PlayerData save, string itemName = null)
    {
        if (!IsRoomVisibleByStory(roomRef))
            return false;
        string sceneName = roomRef.Room.Name;
        // BoundsSprite supplies projection geometry even when the map parent is off.
        // The arch is drawn exclusively by Song/Library_03_left, not Song_20.
        bool archOil = sceneName == "Library_03" && itemName == "Pale_Oil";
        if (archOil || !roomRef.IsZoneUnlocked())
        {
            if (save.scenesVisited?.Contains(sceneName) != true || !roomRef.Room.BoundsSprite)
                return false;
            // Match the pickup's projected location, never just a shared scene prefix.
            return (sceneName, itemName) switch
            {
                ("Library_03", "Pale_Oil") => IsFragmentDrawn("Library_03_left"),
                ("Peak_01", "Silk Spool") => IsFragmentDrawn("Peak_01_right_mid"),
                _ => false,
            };
        }
        if (WasExplored(sceneName, save))
            return true;
        if (DeadEndSideRoomParents.TryGetValue(sceneName, out var parent))
            return ParentExplored(parent);
        if (DirectBranchParents.TryGetValue(sceneName, out var approaches))
        {
            foreach (string approach in approaches)
                if (ParentExplored(approach))
                    return true;
        }
        return false;

        bool ParentExplored(string scene) => roomsByName.TryGetValue(scene, out var room)
            && IsRoomExploredAndUnlocked(room, save);
    }

    private bool IsFragmentDrawn(string name, bool requireMapped = false)
    {
        if (!roomsByName.TryGetValue(name, out var fragment) || !IsRoomVisibleByStory(fragment)
            || !fragment.IsZoneUnlocked() || (requireMapped && !fragment.Room.IsMapped))
            return false;

        // MapData renders the minimap from activeSelf even while the map root is closed.
        var node = fragment.RoomObj;
        return (lastFullMapVisible ? node.activeInHierarchy : node.activeSelf)
            && node.TryGetComponent<SpriteRenderer>(out var renderer)
            && renderer.enabled && renderer.sprite && renderer.color.a > 0f;
    }

    // A visit can precede the next map update. The current sprite can be blank or cropped to
    // just one side of a gate, so its renderer and vertices are not evidence of exploration.
    private static bool WasExplored(string scene, PlayerData save) =>
        save.scenesMapped?.Contains(scene) == true || save.scenesVisited?.Contains(scene) == true;

    private static bool IsRoomExploredAndUnlocked(RoomRef roomRef, PlayerData save) =>
        IsRoomVisibleByStory(roomRef) && roomRef.IsZoneUnlocked() && WasExplored(roomRef.Room.Name, save);

    private static bool IsRoomVisibleByStory(RoomRef roomRef)
    {
        if (roomRef == null || !roomRef.Room || !roomRef.RoomObj)
            return false;
        var hideCond = HideRoom(roomRef.Room);
        return hideCond.TestGroups == null || hideCond.TestGroups.Length == 0 || !hideCond.IsFulfilled;
    }

    // The live drop can be on a corpse or still falling. On return the game
    // places the same reward at a fixed point. Neither case grants visibility.
    private (float X, float Y) PickupPosition(in CollectibleEntry entry, PlayerData save)
    {
        var key = (entry.SceneName, entry.ItemName);
        if (livePickupPositions.TryGetValue(key, out var position))
            return position;
        return key switch
        {
            ("Bone_15", "Skull King Fragment") when SafeGetBool(save, "skullKingDefeated") => (98.58f, 13.64f),
            ("Bone_East_08", "Beastfly Remains") when SafeGetBool(save, "defeatedBoneFlyerGiantGolemScene") => (80.94f, 7.07f),
            ("Coral_29", "Zap Imbuement") when SafeGetBool(save, "defeatedZapCoreEnemy") => (175.79f, 23.21f),
            ("Slab_16", "Slab Key B") when SafeGetBool(save, "slab_cloak_battle_completed") => (25.45f, 18.2f),
            ("Ward_07", "Ward Boss Key") when PersistentFlag("Ward_07", "Junk Hatch") => (12.93f, 7.16f),
            ("Weave_03", "White Ring") when PersistentFlag("Weave_03", "Boss Scene") => (14.42f, 19.34f),
            _ => (entry.WorldX, entry.WorldY)
        };
    }

    private static bool PersistentFlag(string scene, string id) =>
        SceneData.instance?.PersistentBools?.GetValueOrDefault(scene, id) == true;

    private bool IsCollected(in CollectibleEntry entry, PlayerData save)
    {
        if (entry.SceneName == "Slab_16" && entry.ItemName == "Slab Key B" &&
            (PersistentFlag("Slab_16", "Collectable Item Pickup Return") ||
             liveSceneCollected.Contains("Slab_16|Collectable Item Pickup Return")))
            return true;

        // Both worms share a persistent name but occupy different tunnels.
        if (entry.SceneName == "Crawl_03" && entry.PersistId == "Bone Worm BlueBlood" &&
            liveCrawlWorms.TryGetValue(entry.WorldY > 25f, out bool extracted))
            return extracted;

        if (entry.Category == CollectibleCategory.SilkHeart && save.silkRegenMax >= 3)
            return true;

        if (!string.IsNullOrEmpty(entry.RelicId) && save.Relics != null)
        {
            var rd = save.Relics.GetData(entry.RelicId);
            if (rd.IsCollected || rd.IsDeposited)
                return true;
        }

        if (!string.IsNullOrEmpty(entry.ToolId) && IsToolUnlocked(entry.ToolId, save))
            return true;
        if (entry.ToolId == "Curve Claws" && IsToolUnlocked("Curve Claws Upgraded", save))
            return true;

        if (!string.IsNullOrEmpty(entry.CrestId))
        {
            var crest = ToolItemManager.GetCrestByName(entry.CrestId);
            if (crest && crest.IsUnlocked)
                return true;
            if (save.ToolEquips != null && save.ToolEquips.GetData(entry.CrestId).IsUnlocked)
                return true;
        }

        // Bone_10 Act 3 fallback Memory Locket does not spawn if Rock Rollers quest was already completed.
        if (entry.Category == CollectibleCategory.MemoryLocket
            && string.Equals(entry.SceneName, "Bone_10", StringComparison.Ordinal)
            && IsQuestCompleted("Rock Rollers"))
            return true;

        // Unique single-target quest collectibles: if already held in inventory, treat as collected.
        if (entry.Category == CollectibleCategory.QuestCollectible
            && IsUniqueQuestItem(entry.ItemName)
            && save.Collectables != null
            && save.Collectables.GetData(entry.ItemName).Amount > 0)
            return true;

        // Song_Enclave White Key: if already bought from Jubilana in Act 3, treat as collected.
        if (entry.Category == CollectibleCategory.Key
            && string.Equals(entry.SceneName, "Song_Enclave", StringComparison.Ordinal)
            && SafeGetBool(save, "MerchantEnclaveWardKey"))
            return true;

        if (!string.IsNullOrEmpty(entry.PlayerDataBool) && SafeGetBool(save, entry.PlayerDataBool))
            return true;

        if (!string.IsNullOrEmpty(entry.PersistId))
        {
            var sd = SceneData.instance;
            var bools = sd != null ? sd.PersistentBools : null;
            if (bools != null)
            {
                if (!string.IsNullOrEmpty(entry.PersistScene)
                    && bools.TryGetValue(entry.PersistScene, entry.PersistId, out var d1) && d1 != null && d1.Value)
                    return true;
                if (!string.Equals(entry.PersistScene, entry.SceneName, StringComparison.Ordinal)
                    && bools.TryGetValue(entry.SceneName, entry.PersistId, out var d2) && d2 != null && d2.Value)
                    return true;
            }

            if (liveSceneCollected.Count > 0)
            {
                if (!string.IsNullOrEmpty(entry.PersistScene)
                    && liveSceneCollected.Contains(entry.PersistScene + "|" + entry.PersistId))
                    return true;
                if (!string.Equals(entry.PersistScene, entry.SceneName, StringComparison.Ordinal)
                    && liveSceneCollected.Contains(entry.SceneName + "|" + entry.PersistId))
                    return true;
            }
        }

        return false;
    }

    private static bool IsToolUnlocked(string id, PlayerData save)
    {
        var tool = ToolItemManager.GetToolByName(id);
        return (tool && tool.IsUnlocked) || (save.Tools != null && save.Tools.GetData(id).IsUnlocked);
    }

    private void RefreshLiveScenePersistentBools()
    {
        livePickupPositions.Clear();
        liveCrawlWorms.Clear();
        var activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid() || string.IsNullOrEmpty(activeScene.name))
            return;

        string baseScene = GameManager.GetBaseSceneName(activeScene.name);
        if (!string.Equals(baseScene, liveCollectedScene, StringComparison.Ordinal))
        {
            liveSceneCollected.Clear();
            liveCollectedScene = baseScene;
        }

        if (baseScene is "Bone_15" or "Bone_East_08" or "Coral_29" or "Slab_16" or "Ward_07" or "Weave_03"
            or "Library_13" or "Coral_Tower_01")
        {
            foreach (var pickup in UnityEngine.Object.FindObjectsByType<CollectableItemPickup>(FindObjectsSortMode.None))
            {
                if (!pickup || !pickup.isActiveAndEnabled || !pickup.Item ||
                    GameManager.GetBaseSceneName(pickup.gameObject.scene.name) != baseScene)
                    continue;
                string itemName = pickup.Item.name;
                if (itemName is not ("Skull King Fragment" or "Beastfly Remains" or "Zap Imbuement" or
                    "Slab Key B" or "Ward Boss Key" or "White Ring" or "Dazzle Bind" or
                    "Dazzle Bind Upgraded" or "Conch Drill"))
                    continue;
                var position = pickup.transform.position;
                livePickupPositions[(baseScene, itemName)] = (position.x, position.y);
            }
        }

        EnsureCatalogPersistIndex();
        if (!catalogPersistIdsByScene.TryGetValue(baseScene, out var targetIds) || targetIds.Count == 0)
            return;

        var items = UnityEngine.Object.FindObjectsByType<PersistentBoolItem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (!item)
                continue;
            try
            {
                var data = item.ItemData;
                string id = data != null && !string.IsNullOrEmpty(data.ID) ? data.ID : item.name;
                if (string.IsNullOrEmpty(id) || !targetIds.Contains(id))
                    continue;
                string itemScene = data != null && !string.IsNullOrEmpty(data.SceneName)
                    ? GameManager.GetBaseSceneName(data.SceneName)
                    : baseScene;
                if (!string.Equals(itemScene, baseScene, StringComparison.Ordinal))
                    continue;
                if (baseScene == "Crawl_03" && id == "Bone Worm BlueBlood" && item.gameObject.activeInHierarchy)
                    liveCrawlWorms[item.transform.position.y > 25f] = item.GetCurrentValue();
                else if (item.GetCurrentValue())
                {
                    liveSceneCollected.Add(itemScene + "|" + id);
                    if (!string.Equals(item.name, id, StringComparison.Ordinal))
                        liveSceneCollected.Add(itemScene + "|" + item.name);
                }
            }
            catch
            {
                // Ignore uninitialized scene objects during transitions
            }
        }
    }

    private static void EnsureCatalogPersistIndex()
    {
        if (catalogPersistIdsByScene != null)
            return;

        catalogPersistIdsByScene = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var entries = CollectibleCatalog.WorldEntries;
        for (int i = 0; i < entries.Length; i++)
        {
            ref readonly var e = ref entries[i];
            if (string.IsNullOrEmpty(e.PersistId))
                continue;
            AddIndex(e.SceneName, e.PersistId);
            if (!string.IsNullOrEmpty(e.PersistScene) && !string.Equals(e.PersistScene, e.SceneName, StringComparison.Ordinal))
                AddIndex(e.PersistScene, e.PersistId);
        }

        AddIndex("Slab_16", "Collectable Item Pickup Return");

        static void AddIndex(string scene, string id)
        {
            if (string.IsNullOrEmpty(scene) || string.IsNullOrEmpty(id))
                return;
            if (!catalogPersistIdsByScene.TryGetValue(scene, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                catalogPersistIdsByScene[scene] = set;
            }
            set.Add(id);
        }
    }

    private static bool IsQuestTargetCategory(CollectibleCategory category) =>
        category == CollectibleCategory.QuestCollectible
        || category == CollectibleCategory.PolypHeart
        || category == CollectibleCategory.Plasmium;

    // The wish ends at 12 species, but the bedroom reward is still ahead.
    private static bool EndsWithQuest(in CollectibleEntry entry) =>
        IsQuestTargetCategory(entry.Category) && entry.ItemName != "Mansion Locket";

    internal static bool HasBedroomAccess(PlayerData save) =>
        SafeGetBool(save, "BayMansionAttendantGaveKey") ||
        save.Collectables?.GetData("Mansion Bedroom Key").Amount > 0;

    private static bool IsUniqueQuestItem(string itemName) => itemName switch
    {
        "Vintage Nectar" => true,
        "Coral Ingredient" => true,
        "Pickled Roach Egg" => true,
        "Skull King Fragment" => true,
        "Beastfly Remains" => true,
        "Broodmother Remains" => true,
        "Giant Gull Remains" => true,
        "Ant Trapper Item" => true,
        "Wood Witch Item" => true,
        "Bay Wayfinder Stone" => true,
        "Crawbell" => true,
        "Extractor Machine Pins" => true,
        "Snare Soul Swamp Bug" => true,
        "Broken SilkShot" => true,
        "Materium" => true,
        _ => false,
    };

    private bool IsQuestSatisfied(in CollectibleEntry entry)
    {
        if (string.IsNullOrEmpty(entry.RequiredQuest))
            return true;

        var q = ResolveQuest(entry.RequiredQuest);
        if (!q)
            return false;
        if (q is FullQuestBase fq)
        {
            // The restaurant's QuestRewardHolder opens only after turn-in, unlike quest targets.
            if (entry.SceneName == "Song_09b" && entry.ItemName == "Pale_Oil")
                return fq.IsCompleted;
            return EndsWithQuest(entry)
                ? (fq.IsAccepted && !fq.IsCompleted)
                : (fq.IsAccepted || fq.IsCompleted);
        }
        return q.IsAccepted;
    }

    private BasicQuestBase ResolveQuest(string questName)
    {
        if (questCache.TryGetValue(questName, out var cached) && cached)
            return cached;

        var full = QuestManager.GetQuest(questName);
        if (full)
        {
            questCache[questName] = full;
            return full;
        }

        if (!questsIndexed)
        {
            questsIndexed = true;
            var all = QuestManager.GetAllQuests();
            if (all != null)
            {
                foreach (var q in all)
                {
                    if (q && !string.IsNullOrEmpty(q.name))
                        questCache[q.name] = q;
                }
            }
        }

        return questCache.TryGetValue(questName, out var found) ? found : null;
    }

    private static bool SafeGetBool(PlayerData save, string boolName)
    {
        try
        {
            return save.GetVariable<bool>(boolName);
        }
        catch
        {
            return false;
        }
    }

    private void EnsureMapIndexed(GameMap map)
    {
        if (trackedMap == map && allRooms.Count > 0)
            return;

        trackedMap = map;
        roomsByName.Clear();
        allRooms.Clear();
        fleaPins.Clear();
        fleaSprite = null;

        var root = map.transform;
        var allZones = MapZones(map);
        if (allZones != null)
        {
            for (int z = 1; z < allZones.Length; z++)
            {
                foreach (object parent in ZoneParents(allZones[z]))
                {
                    var area = ParentObject(parent);
                    if (!area)
                        continue;
                    var isUnlocked = (Func<bool>)ParentUnlockedGetter.CreateDelegate(typeof(Func<bool>), parent);
                    IndexAreaChildren(area.transform, area.transform.localPosition, isUnlocked, (MapZone)z, null);
                }
            }
        }

        // Index native Flea pins from GameMap.fleaPinParents
        var parents = FleaPinParents(map);
        if (parents != null)
        {
            for (int i = 0; i < parents.Length; i++)
            {
                var p = parents[i];
                if (!p)
                    continue;
                for (int c = 0; c < p.childCount; c++)
                {
                    var child = p.GetChild(c);
                    if (!child)
                        continue;
                    if (!fleaSprite)
                    {
                        var sr = child.GetComponentInChildren<SpriteRenderer>(true);
                        if (sr && sr.sprite)
                            fleaSprite = sr.sprite;
                    }

                    Vector3 localInMap = root.InverseTransformPoint(child.position);
                    var mapPos = new Vector2(localInMap.x, localInMap.y);
                    RoomRef owningRoom = ResolveFleaOwningRoom(child.name, out var accessRoom);
                    fleaPins.Add(new FleaPinRef
                    {
                        PinTransform = child,
                        PlayerDataBool = child.name,
                        MapLocalPos = mapPos,
                        OwningRoom = owningRoom,
                        AccessRoom = accessRoom,
                    });
                }
            }
        }
        if (!fleaSprite)
            fleaSprite = FindFleaSpriteFallback(map);

        // Measure room Z vs vanilla MapPin Z so collectibles ALWAYS draw above all map rooms
        // and below all vanilla pins (Bench, Bellway, Vendor, Compass).
        float minRoomZ = 0f;
        bool hasRoomZ = false;
        for (int i = 0; i < allRooms.Count; i++)
        {
            var rObj = allRooms[i].RoomObj;
            if (!rObj)
                continue;
            float z = root.InverseTransformPoint(rObj.transform.position).z;
            if (!hasRoomZ || z < minRoomZ)
            {
                minRoomZ = z;
                hasRoomZ = true;
            }
        }

        float maxPinZ = -1f;
        bool hasPinZ = false;
        var mapPins = map.GetComponentsInChildren<MapPin>(true);
        for (int i = 0; i < mapPins.Length; i++)
        {
            var mp = mapPins[i];
            if (!mp)
                continue;
            float z = root.InverseTransformPoint(mp.transform.position).z;
            if (!hasPinZ || z > maxPinZ)
            {
                maxPinZ = z;
                hasPinZ = true;
            }
        }

        if (hasRoomZ && hasPinZ && maxPinZ < minRoomZ - 0.02f)
            pinLocalZ = (minRoomZ + maxPinZ) * 0.5f;
        else if (hasRoomZ)
            pinLocalZ = minRoomZ - 0.25f;
        else
            pinLocalZ = -0.35f;

        // Calibrate outer ring size so it never exceeds vanilla vendor pin size (<= 92%)
        var shopRenderers = map.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < shopRenderers.Length; i++)
        {
            var sr = shopRenderers[i];
            if (!sr || !sr.sprite)
                continue;
            if (sr.gameObject.name.IndexOf("Shop Pin", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Vector3 sz = sr.sprite.bounds.size;
                Vector3 ls = sr.transform.localScale;
                float nativePinSize = Mathf.Max(sz.x * Mathf.Abs(ls.x), sz.y * Mathf.Abs(ls.y));
                if (nativePinSize > 0.05f && nativePinSize < 3f)
                    baseRingWorldSize = nativePinSize * 0.92f;
                break;
            }
        }
    }

    private void IndexAreaChildren(Transform parent, Vector3 accumulatedLocalOffset, Func<bool> isUnlocked,
        MapZone zone, GameMapIsolatedSceneGroup group)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (!child)
                continue;
            // Matches GameMap.GetSceneInfo exactly: areaParent.localPosition + [group.localPosition +] room.localPosition
            Vector3 roomPos = accumulatedLocalOffset + child.localPosition;
            if (child.TryGetComponent<GameMapScene>(out var room))
            {
                Rect boundsRect;
                if (room.BoundsSprite)
                {
                    Vector2 size = (Vector2)room.BoundsSprite.bounds.size * (Vector2)child.localScale;
                    boundsRect = new Rect(roomPos.x - size.x * 0.5f, roomPos.y - size.y * 0.5f, size.x, size.y);
                }
                else
                {
                    boundsRect = new Rect(roomPos.x - 0.5f, roomPos.y - 0.5f, 1f, 1f);
                }

                var rr = new RoomRef
                {
                    Room = room,
                    Zone = zone,
                    Group = group,
                    RoomObj = child.gameObject,
                    IsZoneUnlocked = isUnlocked,
                    RoomPosInMap = new Vector2(roomPos.x, roomPos.y),
                    BoundsInMap = boundsRect,
                };
                allRooms.Add(rr);
                if (!roomsByName.ContainsKey(child.name))
                    roomsByName[child.name] = rr;
            }
            else if (child.TryGetComponent<GameMapIsolatedSceneGroup>(out var island))
            {
                IndexAreaChildren(child, roomPos, isUnlocked, zone, island);
            }
        }
    }

    private RoomRef ResolveFleaOwningRoom(string pinName, out RoomRef accessRoom)
    {
        accessRoom = null;
        const string prefix = "SavedFlea_";
        // These two native pins use quest flags rather than SavedFlea_<scene>.
        string sceneName = pinName switch
        {
            "CaravanLechSaved" => "Greymoor_24",
            "tamedGiantFlea" => "Arborium_08",
            _ when pinName?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true
                => pinName.Substring(prefix.Length),
            _ => null,
        };
        if (sceneName != null)
        {
            if (FleaSubRoomParents.TryGetValue(sceneName, out var parentScene))
                roomsByName.TryGetValue(parentScene, out accessRoom);
            if (roomsByName.TryGetValue(sceneName, out var exact))
                return exact;
        }
        // Adjacent rooms can overlap. Never guess ownership from the nearest centre.
        return null;
    }

    private static string FleaHint(string flag) => flag switch
    {
        "SavedFlea_Bone_06" => "从大厅中央爬到右上角，跳下砍断藤蔓。",
        "SavedFlea_Dock_16" => "打破钟道站左墙，越过熔岩瀑布，敲醒跳蚤。",
        "SavedFlea_Bone_East_17b" => "借气流进左上暗洞，避开蚂蚁伏击，打破右侧笼子。",
        "SavedFlea_Ant_03" => "下劈红花弹起，在岔路左转，往上跳到笼子旁。",
        "SavedFlea_Crawl_06" => "在无沙虫的竖井底部打破右墙，击落抓着跳蚤的飞虫。",
        "SavedFlea_Bone_East_10_Church" => "从远野钟道站左侧平台下方进入，越过尖刺走到最右边。",
        "SavedFlea_Dock_03d" => "用简易钥匙打开锻造处下方的门。穿过活板门，沿钩环向上再右转。",
        "SavedFlea_Bone_East_05" => "从左侧入口绕上高台，向左冲刺，打破木桶。",
        "SavedFlea_Belltown_04" => "从壳木林进入，敲破挂钟的墙，踩着钟往左上跳。",
        "SavedFlea_Greymoor_15b" => "在鸦虫屋外踩气球，半途向右跳下。拉动拉杆，打破木桶。",
        "SavedFlea_Greymoor_06" => "建议先拿到雪灵披风。爬上中途酒馆左边第一座塔，走高处左门。开两台风扇，借风越过左塔顶，落进圆顶。敲醒拉杆右侧的跳蚤。",
        "SavedFlea_Shellwood_03" => "在荆棘房踩花苞往上跳，从中央平台右侧跳下，砍断藤蔓。",
        "CaravanLechSaved" => "爬到中途酒馆上方，在罪途出口下打破右墙，走到底砍断吊丝。",
        "SavedFlea_Coral_35" => "从钟道站往左进窄井，爬到左上角敲醒跳蚤。",
        "SavedFlea_Coral_24" => "沿树根和珊瑚上爬，向左钩荡越过尖刺柱。",
        "SavedFlea_Under_23" => "从火灵竹丛木屋左上角打破天花板，爬进工厂。向左避开锯齿，开活板门，打破木桶。",
        "SavedFlea_Song_14" => "沿竖井往罪石牢狱走，进右侧从下数第二扇门。越过尖刺，打破笼子。",
        "SavedFlea_Library_09" => "从书库右下房间的右上角进暗道。避开锯片，开风扇借风上升，出去后沿右墙爬到顶。",
        "SavedFlea_Library_01" => "从书库大厅左下绕入，沿轨道推箱上去，打破右上角的笼子。",
        "SavedFlea_Song_11" => "打破竖井右墙，到锯片下方开风扇，借风穿过锯片升到顶。",
        "SavedFlea_Under_21" => "从白愈厅借气流进熔岩房，落到底向左走，击败守卫后打破木桶。",
        "tamedGiantFlea" => "从忆廊高处穿过带电房间，爬上通风道左转。破笼后持续攻击，直到大跳蚤平静下来。",
        "SavedFlea_Slab_Cell" => "从竖井左下暗门进牢房，向右打破吊笼。",
        "SavedFlea_Slab_06" => "到钟道站右侧长椅旁，从天花板透光处跳上去，敲醒跳蚤。",
        "SavedFlea_Peak_05c" => "从冰水大厅左上角进暗室，敲碎裹住跳蚤的冰块。",
        "SavedFlea_Dust_09" => "从废鸣管风琴内部左上角的暗道出去，向左越过上层尖刺，砍断藤蔓。",
        "SavedFlea_Dust_12" => "沿罪途东侧竖井右墙下落，半途进右门。击败蟑螂，从背面打破笼子。",
        "SavedFlea_Shadow_10" => "触发长矛机关，跳进左侧暗道，避开陷阱，砍断藤蔓。",
        "SavedFlea_Shadow_28" => "从罪途进腐汁泽，在第一座竖井向左进小屋，赶走偷念珠的飞虫。",
        _ => string.Empty,
    };

    private void EnsureContainer(GameMap map)
    {
        // Parent directly under map.transform — exact same local space as compassIcon & shadeMarker.
        var mp = map.transform;
        if (container && trackedMarkerParent == mp)
            return;

        if (container)
        {
            UnityEngine.Object.Destroy(container);
            container = null;
        }
        pool.Clear();

        trackedMarkerParent = mp;
        templateLayer = mp.gameObject.layer;
        templateSortingLayerId = 0;
        templateSortingOrder = 0;
        // Match the map room / vanilla pin sorting layer (depth order controlled by pinLocalZ)
        var anyPin = map.GetComponentInChildren<MapPin>(true);
        if (anyPin && anyPin.TryGetComponent<SpriteRenderer>(out var pinSr))
        {
            templateLayer = anyPin.gameObject.layer;
            templateSortingLayerId = pinSr.sortingLayerID;
            templateSortingOrder = pinSr.sortingOrder;
        }
        else
        {
            var templates = MarkerTemplates(map);
            if (templates != null)
            {
                for (int i = 0; i < templates.Length; i++)
                {
                    if (templates[i] && templates[i].TryGetComponent<SpriteRenderer>(out var sr))
                    {
                        templateLayer = templates[i].layer;
                        templateSortingLayerId = sr.sortingLayerID;
                        templateSortingOrder = sr.sortingOrder;
                        break;
                    }
                }
            }
        }

        container = new GameObject("BetterCompass_Collectibles");
        container.layer = templateLayer;
        container.transform.SetParent(mp, false);
        container.transform.localPosition = Vector3.zero;
        container.transform.localRotation = Quaternion.identity;
        container.transform.localScale = Vector3.one;
        container.SetActive(false);
    }

    private static bool IsFullMapZoomed(GameMap map)
    {
        if (GameMapZoomed(map))
            return true;
        var mgr = GameMapManager(map);
        return mgr && ManagerZoomed(mgr);
    }

    internal Sprite GetCategoryIcon(CollectibleCategory category, GameMap map)
    {
        EnsureFakeCollectablesLoaded();
        if (map)
            EnsureMapIndexed(map);

        if (category == CollectibleCategory.Flea)
        {
            if (!fleaSprite && map)
                fleaSprite = FindFleaSpriteFallback(map);
            if (!fleaSprite)
            {
                var sprites = Resources.FindObjectsOfTypeAll<Sprite>();
                for (int i = 0; i < sprites.Length; i++)
                {
                    var s = sprites[i];
                    if (s && s.name.IndexOf("pin_grub_location", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        fleaSprite = s;
                        break;
                    }
                }
            }
            return fleaSprite;
        }

        string primaryItem = category switch
        {
            CollectibleCategory.MaskShard => "Heart Piece",
            CollectibleCategory.SpoolFragment => "Silk Spool",
            CollectibleCategory.MemoryLocket => "Crest Socket Unlocker",
            CollectibleCategory.PaleOil => "Pale_Oil",
            CollectibleCategory.Craftmetal => "Tool Metal",
            CollectibleCategory.SilkHeart => "Silk Heart",
            CollectibleCategory.Mossberry => "Mossberry",
            CollectibleCategory.PolypHeart => "Shell Flower",
            CollectibleCategory.Plasmium => "Plasmium",
            CollectibleCategory.QuestCollectible => "Silver Bellclapper",
            CollectibleCategory.BoneScroll => "R Bone Record",
            CollectibleCategory.WeaverEffigy => "R Weaver Totem",
            CollectibleCategory.ChoralCommandment => "R Seal Chit",
            CollectibleCategory.RuneHarp => "R Weaver Record",
            CollectibleCategory.ArcaneEgg => "R Ancient Egg",
            CollectibleCategory.PsalmCylinder => "R Psalm Cylinder",
            CollectibleCategory.Tool => "Straight Pin",
            CollectibleCategory.Crest => "Reaper",
            CollectibleCategory.SilkSkill => "Silk Spear",
            CollectibleCategory.RosaryBundle => "Rosary_Set_Medium",
            CollectibleCategory.ShardBundle => "Shard Pouch",
            CollectibleCategory.Key => "Simple Key",
            _ => "",
        };

        return ResolveIcon(category, primaryItem);
    }

    private Sprite ResolveIcon(CollectibleCategory category, string itemName)
    {
        if (!string.IsNullOrEmpty(itemName) && itemIcons.TryGetValue(itemName, out var cached) && cached)
            return cached;

        if ((category == CollectibleCategory.Tool || category == CollectibleCategory.SilkSkill)
            && !string.IsNullOrEmpty(itemName))
        {
            var ti = ToolItemManager.GetToolByName(itemName);
            if (ti)
            {
                var sp = ti.InventorySpriteBase ?? ti.HudSpriteBase;
                if (sp)
                {
                    itemIcons[itemName] = sp;
                    if (!categoryFallbackIcons.ContainsKey(category))
                        categoryFallbackIcons[category] = sp;
                    return sp;
                }
            }
        }

        if (category == CollectibleCategory.Crest && !string.IsNullOrEmpty(itemName))
        {
            var crest = ToolItemManager.GetCrestByName(itemName);
            if (crest && crest.CrestSprite)
            {
                itemIcons[itemName] = crest.CrestSprite;
                if (!categoryFallbackIcons.ContainsKey(category))
                    categoryFallbackIcons[category] = crest.CrestSprite;
                return crest.CrestSprite;
            }
        }

        if (!string.IsNullOrEmpty(itemName))
        {
            var ci = CollectableItemManager.GetItemByName(itemName);
            if (ci)
            {
                var sp = ci.GetIcon(CollectableItem.ReadSource.Inventory);
                if (sp)
                {
                    itemIcons[itemName] = sp;
                    if (!categoryFallbackIcons.ContainsKey(category))
                        categoryFallbackIcons[category] = sp;
                    return sp;
                }
            }
        }

        // Check FakeCollectables / ShopItems already loaded in memory
        if (category == CollectibleCategory.MaskShard
            || category == CollectibleCategory.SpoolFragment
            || category == CollectibleCategory.SilkHeart
            || category == CollectibleCategory.Key
            || itemName == "Mansion Locket")
        {
            var fakes = Resources.FindObjectsOfTypeAll<FakeCollectable>();
            for (int i = 0; i < fakes.Length; i++)
            {
                var fc = fakes[i];
                if (!fc)
                    continue;
                if (string.Equals(fc.name, itemName, StringComparison.OrdinalIgnoreCase))
                {
                    var sp = fc.GetPopupIcon();
                    if (sp)
                    {
                        itemIcons[itemName] = sp;
                        categoryFallbackIcons[category] = sp;
                        return sp;
                    }
                }
            }

            // ShopItem fallback for Mask Shard & Spool Fragment
            if (category == CollectibleCategory.MaskShard || category == CollectibleCategory.SpoolFragment)
            {
                string shopHint = category == CollectibleCategory.MaskShard ? "Mask Shard" : "Spool";
                var shops = Resources.FindObjectsOfTypeAll<ShopItem>();
                for (int i = 0; i < shops.Length; i++)
                {
                    var si = shops[i];
                    if (si && si.name.IndexOf(shopHint, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var sp = si.ItemSprite;
                        if (sp)
                        {
                            itemIcons[itemName] = sp;
                            categoryFallbackIcons[category] = sp;
                            return sp;
                        }
                    }
                }
            }
        }

        if (categoryFallbackIcons.TryGetValue(category, out var fb) && fb)
            return fb;
        return null;
    }

    private static Sprite FindFleaSpriteFallback(GameMap map)
    {
        if (!map)
            return null;
        var renderers = map.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            var sr = renderers[i];
            if (!sr || !sr.sprite)
                continue;
            string n = sr.gameObject.name;
            if (n.StartsWith("SavedFlea_", StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, "tamedGiantFlea", StringComparison.OrdinalIgnoreCase)
                || sr.sprite.name.IndexOf("pin_grub_location", StringComparison.OrdinalIgnoreCase) >= 0)
                return sr.sprite;
        }
        return null;
    }

    private void EnsureFakeCollectablesLoaded()
    {
        if (fakeCollectablesStarted)
            return;
        fakeCollectablesStarted = true;

        try
        {
            var bundleLoc = FindFakeCollectablesBundleLocation();
            if (bundleLoc != null)
            {
                var handle = Addressables.LoadAssetAsync<IAssetBundleResource>(bundleLoc);
                assetHandles.Add(handle);
                var res = handle.WaitForCompletion();
                var bundle = res?.GetAssetBundle();
                if (bundle != null)
                {
                    var all = bundle.LoadAllAssets<FakeCollectable>();
                    for (int i = 0; i < all.Length; i++)
                    {
                        var fc = all[i];
                        if (!fc)
                            continue;
                        var sp = fc.GetPopupIcon();
                        if (!sp)
                            continue;
                        itemIcons[fc.name] = sp;
                        if (fc.name.Equals("Heart Piece", StringComparison.OrdinalIgnoreCase))
                            categoryFallbackIcons[CollectibleCategory.MaskShard] = sp;
                        else if (fc.name.Equals("Silk Spool", StringComparison.OrdinalIgnoreCase))
                            categoryFallbackIcons[CollectibleCategory.SpoolFragment] = sp;
                        else if (fc.name.Equals("Silk Heart", StringComparison.OrdinalIgnoreCase))
                            categoryFallbackIcons[CollectibleCategory.SilkHeart] = sp;
                    }
                    nextRefreshTime = 0f;
                }
            }
        }
        catch (Exception e)
        {
            log?.LogWarning($"CollectibleMapOverlay: could not preload FakeCollectables: {e.Message}");
        }
    }

    private static IResourceLocation FindFakeCollectablesBundleLocation()
    {
        string[] probeKeys = { "Bone_East_20", "Bone_05", "Greymoor_02", "Bonetown", "Ward_02", "fakecollectables" };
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
                        var found = MatchFakeCollectablesBundle(locs[i], 0);
                        if (found != null)
                            return found;
                    }
                }
            }
        }
        return null;
    }

    private static IResourceLocation MatchFakeCollectablesBundle(IResourceLocation loc, int depth)
    {
        if (loc == null || depth > 3)
            return null;
        if (!string.IsNullOrEmpty(loc.InternalId)
            && loc.InternalId.IndexOf("fakecollectables", StringComparison.OrdinalIgnoreCase) >= 0
            && loc.ResourceType == typeof(IAssetBundleResource))
            return loc;
        if (loc.HasDependencies && loc.Dependencies != null)
        {
            var deps = loc.Dependencies;
            for (int i = 0; i < deps.Count; i++)
            {
                var found = MatchFakeCollectablesBundle(deps[i], depth + 1);
                if (found != null)
                    return found;
            }
        }
        return null;
    }

    private bool IsQuestCompleted(string questName)
    {
        var q = ResolveQuest(questName);
        return q is FullQuestBase fq && fq.IsCompleted;
    }

    private void ClosePrereqTooltip()
    {
        selectedPrereqPinKey = null;
        prereqTooltip?.Hide();
    }

    private void UpdatePrereqTooltipInteraction(GameMap map, Settings settings, bool fullMapZoomed)
    {
        if (!fullMapZoomed || !settings.ShowCollectibles.Value)
        {
            ClosePrereqTooltip();
            return;
        }

        var mgr = GameMapManager(map);
        var cam = mgr ? ManagerCamera(mgr) : null;
        if (!cam || !cam.isActiveAndEnabled)
            cam = GameCameras.SilentInstance?.hudCamera;
        if (!cam)
        {
            ClosePrereqTooltip();
            return;
        }

        // Left-click toggles details for any visible pin.
        if (GamepadMapCursor.IsActive && !GamepadMapCursor.WheelOpen)
        {
            for (int i = 0; i < pool.Count; i++)
            {
                var p = pool[i];
                if (p.Active && p.Transform && p.Root && p.Root.activeInHierarchy &&
                    MapScreenProjection.TryWorldToScreen(cam, p.Transform.position, out var ps))
                    GamepadMapCursor.OfferSnap(ps);
            }
        }
        var padHit = GamepadMapCursor.IsActive && !GamepadMapCursor.WheelOpen
            ? FindHoveredPin(cam, GamepadMapCursor.Position) : null;
        if (padHit != null) GamepadMapCursor.Hovering = true;
        bool inspect = GamepadMapCursor.InspectPressed;
        if (inspect || !FishingMapOverlay.Consumed && MapCursor.Ready && Input.GetMouseButtonDown(0))
        {
            PinVisual hit = inspect ? padHit : FindHoveredPin(cam, Input.mousePosition);
            if (inspect && (hit == null || !GamepadMapCursor.ClaimInspect()))
            {
                ClosePrereqTooltip();
                return;
            }
            if (hit != null)
            {
                if (string.Equals(selectedPrereqPinKey, hit.PinKey, StringComparison.Ordinal))
                {
                    ClosePrereqTooltip();
                }
                else if (MapScreenProjection.TryWorldToScreen(cam, hit.Transform.position, out var pinScreen))
                {
                    MapScreenProjection.TryGetDisplayRect(cam, out var mapRect);
                    selectedPrereqPinKey = hit.PinKey;
                    prereqTooltip ??= new CollectiblePrereqTooltip();
                    ShowPinsTooltip(hit, pinScreen, mapRect);
                }
                return;
            }
        }

        if (!string.IsNullOrEmpty(selectedPrereqPinKey) && prereqTooltip != null && prereqTooltip.IsVisible)
        {
            PinVisual active = FindPinByKey(selectedPrereqPinKey);
            if (active == null
                || !MapScreenProjection.TryWorldToScreen(cam, active.Transform.position, out var pinScreen))
            {
                ClosePrereqTooltip();
            }
            else
            {
                MapScreenProjection.TryGetDisplayRect(cam, out var mapRect);
                ShowPinsTooltip(active, pinScreen, mapRect);
            }
        }
    }

    private void ShowPinsTooltip(PinVisual anchor, Vector2 pinScreen, Rect mapRect)
    {
        var group = new List<(string Title, bool Met, bool IsAbilityOnly, bool IsNoteOnly, string Desc)>();
        const float overlapDistSq = 0.04f; // ~0.2 map units catches identical entrance anchors cleanly
        for (int i = 0; i < pool.Count; i++)
        {
            var p = pool[i];
            if (!p.Active || !p.Transform || !anchor.Transform) continue;
            if (p == anchor || ((Vector2)p.Transform.localPosition - (Vector2)anchor.Transform.localPosition).sqrMagnitude <= overlapDistSq)
                group.Add((p.ItemTitle, p.PrerequisiteMet, p.IsAbilityOnly, p.IsNoteOnly, p.PrerequisiteDesc));
        }
        if (group.Count <= 1)
            prereqTooltip.Show(anchor.ItemTitle, anchor.PrerequisiteMet, anchor.IsAbilityOnly, anchor.IsNoteOnly, anchor.PrerequisiteDesc, pinScreen, mapRect);
        else
            prereqTooltip.ShowGroup(group, pinScreen, mapRect);
    }

    private PinVisual FindPinByKey(string key)
    {
        for (int i = 0; i < pool.Count; i++)
        {
            if (pool[i].Active && string.Equals(pool[i].PinKey, key, StringComparison.Ordinal))
                return pool[i];
        }
        return null;
    }

    private PinVisual FindHoveredPin(Camera cam, Vector2 mouseScreen)
    {
        PinVisual best = null;
        float bestDistSq = float.MaxValue;
        float minRadius = 18f * Mathf.Clamp(Screen.height / 1080f, 0.7f, 2f);

        for (int i = 0; i < pool.Count; i++)
        {
            var p = pool[i];
            if (!p.Active || !p.RingRenderer)
                continue;
            var b = p.RingRenderer.bounds;
            if (!MapScreenProjection.TryWorldToScreen(cam, b.min, out var minS)
                || !MapScreenProjection.TryWorldToScreen(cam, b.max, out var maxS))
                continue;
            Vector2 center = (minS + maxS) * 0.5f;
            float radius = Mathf.Max(minRadius, Mathf.Max(Mathf.Abs(maxS.x - minS.x), Mathf.Abs(maxS.y - minS.y)) * 0.62f);
            float dSq = (mouseScreen - center).sqrMagnitude;
            if (dSq <= radius * radius && dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = p;
            }
        }
        return best;
    }

    // Simplified Chinese Map Zones, with the same overrides as GameMap.TryOpenQuickMap.
    // Several isolated maps share UNDERSEA; their AreaNameOverride takes precedence.
    private static string AreaName(MapZone zone, string group) => group switch
    {
        "Bay_Island_Twins" => "双子岛",
        "Kelp_Forest" => "溺亡海渊",
        "Bay_Island_Pillars" => "大石柱群",
        "Bay_Mansion" => "盐沫庄园",
        "Bay_Island_Clam" => "蛤咬湾",
        "Bay_Island" => "加莫加",
        "Bay_Fort" => "劫掠者堡垒",
        "Bay_Island_Tavern" => "咸壳酒馆",
        "Galleon" => "无畏号",
        "Bay_Island_Test" => "尖滩礁",
        _ => zone switch
        {
            MapZone.PATH_OF_BONE => "髓骨洞窟",
            MapZone.GREYMOOR => "灰沼",
            MapZone.SHELLWOOD_THICKET => "壳木林",
            MapZone.RED_CORAL_GORGE => "卡拉卡沙川",
            MapZone.CITY_OF_SONG => "圣咏殿",
            MapZone.THE_SLAB => "罪石牢狱",
            MapZone.DUSTPENS => "罪途",
            MapZone.BELLTOWN => "钟心镇",
            MapZone.HUNTERS_NEST => "猎者小径",
            MapZone.BONETOWN => "骸底镇",
            MapZone.MOSS_CAVE => "苔藓洞穴",
            MapZone.PHARLOOM_BAY => "纺络湾",
            MapZone.DOCKS => "深坞",
            MapZone.WILDS => "远野",
            MapZone.WEAVER_SHRINE => "阿特拉织巢",
            MapZone.BONECHURCH => "颓败教堂",
            MapZone.MOSSTOWN => "苔栖乡",
            MapZone.LIBRARY => "低语书库",
            MapZone.CLOVER => "翠庭",
            MapZone.UNDERSTORE => "圣堡工厂",
            MapZone.COG_CORE => "机枢核心",
            MapZone.PEAK => "雪灵山",
            MapZone.DUST_MAZE => "迷瘴",
            MapZone.WARD => "白愈厅",
            MapZone.HANG => "高庭",
            MapZone.ARBORIUM => "忆廊",
            MapZone.CRADLE => "摇篮圣所",
            MapZone.PILGRIMS_REST => "朝圣者憩所",
            MapZone.HALFWAY_HOUSE => "中途酒馆",
            MapZone.JUDGE_STEPS => "风蚀长阶",
            MapZone.MEMORY => "忆境",
            MapZone.CRAWLSPACE => "沙噬虫道",
            MapZone.WISP => "火灵竹丛",
            MapZone.SWAMP => "腐汁泽",
            MapZone.ABYSS => "深渊",
            MapZone.AQUEDUCT => "腐殖渠",
            MapZone.SURFACE => "地表",
            MapZone.FRONT_GATE => "巨扉圣门",
            MapZone.KELP_FOREST => "溺亡海渊",
            MapZone.BAY_FORT => "劫掠者堡垒",
            MapZone.UNDERSEA => "地下海",
            _ => "未知区域",
        },
    };

    // Use the scene's own quick-map node, never the entrance or the visible fragment.
    private string ItemBubbleTitle(in CollectibleEntry entry)
    {
        string name = DescribeItemTitle(entry);
        if (roomsByName.TryGetValue(entry.SceneName, out var owner))
            return BubbleTitle(name, owner);
        // Tut_05 has no GameMapScene. Its scene manager specifies MOSS_CAVE.
        return entry.SceneName == "Tut_05" ? $"{name}（{AreaName(MapZone.MOSS_CAVE, null)}）" : name;
    }

    private static string BubbleTitle(string name, RoomRef owner) =>
        $"{name}（{AreaName(owner.Zone, owner.Group ? owner.Group.name : null)}）";

    private static string DescribeItemTitle(in CollectibleEntry entry) => entry.ItemName switch
    {
        "Weighted Anklet" => "负重环带",
        "Fractured Mask" => "裂痕面具",
        "Extractor Machine Pins" => "钢棘",
        "Curve Claws" => "弧爪",
        "Tack" => "钉刺",
        "Dazzle Bind Upgraded" => "双生爪镜",
        "Curve Claws Upgraded" => "曲镰",
        "Crest Socket Unlocker" => "忆境纪念盒",
        "Mossberry" => "苔莓",
        "R Weaver Record" => "符文竖琴",
        "Silk Boss Needle" => "苍白之爪",
        "Shell Flower" => "花芯",
        "Plasmium" => "生质液",
        "Plasmium Blood" => "生质血",
        "Silver Bellclapper" => "银光铃铛",
        "Skull King Fragment" => "王冠碎片",
        "Beastfly Remains" => "兽角碎片",
        "Broodmother Remains" => "育母之眼",
        "Giant Gull Remains" => "格罗尔翎羽",
        "Ant Trapper Item" => "草娃娃",
        "Bay Gull Egg" => "格罗尔蛋",
        "Bay Wayfinder Stone" => "磁石",
        "Mansion Locket" => "蓝血饵",
        "Crawbell" => "鸦虫钟巢",
        "Snare Soul Swamp Bug" => "追寻者之魂",
        "Broken SilkShot" => "损坏的工具",
        "Materium" => "物质库",
        "Fishing Hook" => "斯奎布拟饵",
        "Linecaster Lures" => "投线器饵具与网具",
        "Coral Ingredient" => "硬壳果",
        "Pickled Roach Egg" => "腌淤秽蛆",
        "Vintage Nectar" => "陈年蜜露",
        "Wood Witch Item" => "畸芽",
        "Heart Piece" => "面具碎片",
        "Silk Spool" => "灵丝轴碎片",
        "Pale_Oil" => "苍白油",
        "Great Shard" => "兽甲碎片",
        "Rosary_Set_Huge_Pearl" => "珍珠簇",
        "Rosary_Set_Huge_White" => "苍白念珠项链",
        "Rosary_Set_Medium" => "念珠项链",
        "Rosary_Set_Small" => "念珠串",
        "Shard Pouch" => "碎片包",
        "Rosary_Set_Large" => "沉甸甸的念珠项链",
        "Rosary_Set_Frayed" => "朽损念珠串",
        "Tool Metal" => "制造金属",
        "Silk Heart" => "丝之心",
        "R Bone Record" => "骨卷轴",
        "R Weaver Totem" => "编织者雕像",
        "R Seal Chit" => "圣咏诫律",
        "R Ancient Egg" => "神秘蛋",
        "R Psalm Cylinder" => "圣咏音筒",
        "R Librarian Melody Cylinder" => "圣歌音筒",
        "Cog Heart Pieces" => "机心部件",
        "Barbed Wire" => "棘刺手环",
        "Bell Bind" => "护佑钟",
        "Bone Necklace" => "碎壳挂坠",
        "Cogwork Flier" => "齿轮蜂",
        "Reserve Bind" => "储备缚丝",
        "Conch Drill" => "螺切刃",
        "Dazzle Bind" => "爪镜",
        "Dead Mans Purse" => "亡虫囊",
        "Deep Pearl" => "深海珍珠",
        "Dustpilo" => "盐爆弹",
        "Flintstone" => "燧石板",
        "Harpoon" => "长针",
        "Lightning Rod" => "电枢球",
        "Maggot Charm" => "纯净花环",
        "Magnetite Dice" => "磁石骰",
        "Pimpilo" => "爆燃囊",
        "Quick Sling" => "速射索",
        "Quickbind" => "注丝套针",
        "Revenge Crystal" => "记忆晶石",
        "Rosary Cannon" => "念珠炮",
        "Screw Attack" => "掘洞钻",
        "Silk Snare" => "陷阱设置器",
        "Sprintmaster" => "丝速脚环",
        "Straight Pin" => "直针",
        "Tri Pin" => "三重镖",
        "White Ring" => "织光仪",
        "Wisp Lantern" => "灵火提灯",
        "Zap Imbuement" => "伏特丝",
        "Silk Spear" => "丝之矛",
        "Thread Sphere" => "灵丝风暴",
        "Silk Charge" => "丝刃冲刺",
        "Silk Bomb" => "符文之怒",
        "Reaper" => "收割者",
        "Wanderer" => "漫游者",
        "Warrior" => "野兽",
        "Toolmaster" => "建筑师",
        "Spell" => "萨满",
        "Seafarer" => "远航者",
        "Simple Key" => "简易钥匙",
        "Ward Key" => "白愈钥匙",
        "Ward Boss Key" => "医师钥匙",
        "Slab Key A" => "怠惰之钥",
        "Slab Key B" => "异端之钥",
        "Slab Key C" => "叛教之钥",
        "Bay Island Lab Key" => "研究者钥匙",
        _ => entry.Category switch
        {
            CollectibleCategory.Tool => "工具",
            CollectibleCategory.RosaryBundle => "念珠串",
            CollectibleCategory.ShardBundle => "碎片包",
            CollectibleCategory.Key => "钥匙",
            _ => "收集品",
        },
    };

    private static string SpeedTrialTools(in CollectibleEntry entry, PlayerData save, out bool met)
    {
        met = true;
        if (entry.SceneName != "Bone_East_Weavehome" || entry.ItemName != "R Weaver Record")
            return null;
        bool brew = IsToolUnlocked("Flea Brew", save);
        bool anklet = IsToolUnlocked("Sprintmaster", save);
        met = brew && anklet;
        return $"跳蚤秘酿：{(brew ? "已有" : "未得")}　丝速脚环：{(anklet ? "已有" : "未得")}";
    }

    private static string GetAcquisitionNote(in CollectibleEntry entry, out bool includesPrerequisite,
        bool bedroomAccess = false, bool questMet = false)
    {
        if (entry.ItemName == "Mansion Locket")
        {
            includesPrerequisite = true;
            string quest = questMet ? "已接「捕捞者仪式」" : DescribePrerequisite(entry);
            string key = bedroomAccess
                ? "已交付36种水生虫，已领取卧室钥匙"
                : "缺少卧室钥匙，累计捕获并交付36种水生虫后领取";
            return $"{quest}\n{key}\n前往盐沫庄园宅邸上层闸门后获取";
        }

        // These notes describe the pickup gate as well as the earlier source.
        string fallback = (entry.SceneName, entry.ItemName) switch
        {
            ("Bone_East_07", "Weighted Anklet") => "前两幕在朝圣者憩所购买\n若错过，第三幕到憩所外拾取",
            ("Ant_Merchant", "Fractured Mask") => "在猎者小径购买\n若错过，商贩死后回原摊位拾取",
            ("Ant_21", "Curve Claws") => "在猎者小径购买\n若错过，商贩死后在此打完连战拾取",
            ("Dust_Shack", "Extractor Machine Pins") => "先接「寄生手术」\n前两幕向克鲁尔和班金购买\n若错过，第三幕到小屋内拾取",
            ("Dust_Shack", "Tack") => "前两幕用蟑螂内脏换取\n若错过，第三幕到小屋内拾取",
            _ => null,
        };
        includesPrerequisite = fallback != null;
        if (includesPrerequisite)
            return fallback;

        return (entry.SceneName, entry.ItemName) switch
        {
            ("Bone_05", "Silk Heart") => "击败钟道兽",
            ("Ward_02", "Silk Heart") => "击败白愈厅首领",
            ("Song_Tower_01", "Silk Heart") => "在圣堡塔击败蕾丝",
            ("Library_13", "Dazzle Bind") => "在大舞台击败特罗比奥",
            ("Library_13", "Dazzle Bind Upgraded") => "在大舞台击败痛苦的特罗比奥",
            ("Belltown_08", "Wisp Lantern") => "击败炽焰之父",
            ("Coral_29", "Zap Imbuement") => "击败伏特维姆",
            ("Slab_10b", "Silk Bomb") => "用叛教之钥开门，击败原初罪者",
            ("Weave_03", "White Ring") => "击败苔藓之母双子",
            ("Bay_Cave_10", "Deep Pearl") => "击败房间内的首领",
            ("Bone_15", "Skull King Fragment") => "击败颅骨暴君",
            ("Bone_East_08", "Beastfly Remains") => "击败残暴的兽蝇",
            ("Slab_16b", "Broodmother Remains") => "击败育母",
            ("Bay_Island_Pillars", "Giant Gull Remains") => "击败贪食者阿伯沙姆",
            ("Arborium_07", "Lightning Rod") => "打完小怪连战",
            ("Ant_08", "Vintage Nectar") => "打完小怪连战",
            ("Ant_19", "Warrior") => "在野兽礼拜堂击败残暴的兽蝇",
            ("Bone_East_25", "Crest Socket Unlocker") => "打完小怪连战",
            ("Cog_07", "Silk Spool") => "打完小怪连战",
            ("Dock_03c", "Silk Spool") => "打完小怪连战",
            ("Dock_08", "Heart Piece") => "打完连战，到右侧拉杆旁拾取",
            ("Under_10", "Silk Spool") => "打完连战，到左侧拉杆旁拾取",
            ("Greymoor_20c", "Reaper") => "打完收割者礼拜堂的连战",
            ("Chapel_Wanderer", "Wanderer") => "在虫道用简易钥匙进入礼拜堂，打完连战",
            ("Under_20", "Toolmaster") => "买建筑师钥匙，进入礼拜堂",
            ("Dust_Chef", "Pickled Roach Egg") => "击败主厨",
            ("Bay_Fort_08", "Seafarer") => "用简易钥匙进入礼拜堂，打完连战",
            ("Bone_East_LavaChallenge", "Heart Piece") => "通过岩浆追逐挑战",
            ("Bone_East_20", "Heart Piece") => "滑翔上去，打破爆炸岩",
            ("Bone_East_Weavehome", "Sprintmaster") => "完成织巢竞速挑战",
            ("Bone_East_Weavehome", "R Weaver Record") => "戴上丝速脚环，喝下跳蚤秘酿，冲过测速仪",
            ("Coral_33", "Magnetite Dice") => "赢下骰子游戏，或等对方倒下后拾取",
            ("Ward_02b", "R Seal Chit") => "击败病床旁的伏兵",
            ("Ward_01", "Silk Spool") => "白愈厅电梯井下方，需白愈钥匙",
            ("Library_03", "Pale_Oil") => "需从低语书库推箱解谜进入",
            ("Song_04", "Rosary_Set_Large") => "从圣堡温泉向左走，沿吊牌上方的窄井爬到顶。穿过蛛网，跳上左侧平台",
            ("Arborium_07", "Materium") => "在可破坏墙壁的左下方拾取",
            ("Room_CrowCourt_02", "Crawbell") => "鸦庭下层拾取",
            ("Shadow_Weavehome", "Broken SilkShot") => "织巢内拾取",
            ("Hang_06_bank", "Rosary Cannon") => "用简易钥匙开高庭金库",
            ("Peak_06", "Heart Piece") => "第三幕进入明脉，爬到顶端敲碎晶体",
            ("Shellwood_25", "R Weaver Totem") => "沿女巫纹章路线打破壳木林的暗墙",
            ("Slab_12", "R Weaver Totem") => "沿牢狱底层向右打破两道珊瑚墙",
            ("Slab_Cell_Quiet", "Crest Socket Unlocker") => "打破暗墙进入",
            ("Shadow_27", "Crest Socket Unlocker") => "打破高处的布袋",
            ("Slab_16", "Slab Key B") => "打完罪石牢狱的连战",
            ("Dust_06", "Simple Key") => "击败牢狱守卫",
            ("Ward_07", "Ward Boss Key") => "拉动白愈厅上方暗道里的拉环",
            ("Aqueduct_04", "Slab Key C") => "打破牢笼",
            ("Bonetown", "R Weaver Totem") => "从沙噬虫道下到骸底镇上层，沿升降台左侧的平台跳到尽头",
            ("Bone_07", "Tool Metal") => "炸开岩墙，再敲开金属矿床",
            ("Ward_03", "Quickbind") => "白愈厅内，需白愈钥匙",
            ("Under_08", "R Psalm Cylinder") => "从白愈厅底部竖井上去，打破上层暗墙",
            ("Bellway_City", "Crest Socket Unlocker") => "需从低语书库绕行进入上层通道",
            ("Bellway_Peak_02", "Revenge Crystal") => "打破长椅右墙，穿过冰晶群，击碎单向晶墙后再敲碎右下角的晶体",
            ("Peak_04c", "Heart Piece") => "扳动长椅左上方的拉杆，从上层往左走，越过飞虫跳进顶壁凹槽",
            ("Bone_11b", "Silk Spool") => "从沙噬虫道下到骸底镇上层，往右进洞，避开尖刺打破左上角的墙",
            ("Aspid_01", "R Seal Chit") => "在大竖井右壁，找通往苔藓区的出口左下方的平台",
            ("Peak_01", "Silk Spool") => "从罪石牢狱一侧的下方入口进山，借吊环跳上右壁平台",
            ("Bone_East_14", "R Bone Record") => "引爆上层岩墙，进入左侧凹室",
            ("Greymoor_21", "R Bone Record") => "从上方落到积水通道，沿下层向右走到底",
            ("Under_16", "R Bone Record") => "从右上入口向左打破墙，沿竖井下去再向右走",
            ("Bay_Mansion_Basement", "R Seal Chit") => "进入庄园地下室，沿最下层通道走到右端",
            ("Ward_05", "R Seal Chit") => "沿底层通道向右打破墙，走到尽头",
            ("Aqueduct_05", "Tool Metal") => "在右侧出口旁打破墙，敲开金属矿床",
            ("Coral_32", "Tool Metal") => "在下层凹室敲开金属矿床",
            ("Dock_03", "Tool Metal") => "打开左侧的碎片宝箱",
            ("Under_19b", "Tool Metal") => "沿通道向左走到底，敲开金属矿床",
            ("Wisp_05", "Tool Metal") => "打破左侧入口的墙，敲开矿车上的金属矿床",
            ("Crawl_02", "Heart Piece") => "下到竖井底部，打破右侧墙壁",
            ("Library_05", "Heart Piece") => "爬到阁楼左上角，敲碎玻璃吊灯",
            ("Shellwood_14", "Heart Piece") => "沿下层通道向右，打破尽头的树枝墙",
            ("Slab_17", "Heart Piece") => "打破左上角悬链上的小笼子",
            ("Song_09", "Heart Piece") => "从右侧通道进入，在踏板右边的凹室里拾取",
            ("Wisp_07", "Heart Piece") => "在下层向右打破窄道口的墙",
            ("Ant_20", "Crest Socket Unlocker") => "在下层右端打破吊笼，拾取遗骸旁的纪念盒",
            ("Belltown", "Crest Socket Unlocker") => "沿镇中央的竖井升到屋顶，向左进凹室",
            ("Bone_10", "Crest Socket Unlocker") => "在长椅左侧找纪念盒",
            ("Coral_02", "Crest Socket Unlocker") => "从右上入口绕到平台下方的斜坡",
            ("Crawl_09", "Crest Socket Unlocker") => "沿右侧竖井下到底，在最下层向右走到尽头",
            ("Halfway_01", "Crest Socket Unlocker") => "在左门上方找隐蔽的小隔间",
            ("Under_08", "Crest Socket Unlocker") => "从收费长椅往左走，在吊灯下拾取",
            ("Bone_05b", "Mossberry") => "到右上方的洞穴，击败带着苔莓的飞虫",
            ("Bonegrave", "Mossberry") => "击败带着苔莓的飞虫",
            (_, "Plasmium Blood") => "击败钻出地面的蓝血蠕虫",
            (_, "Plasmium") => "打破生质茧",
            (_, "Shell Flower") => "击打紫色大花，捡起掉落的花芯",
            ("Library_09", "R Psalm Cylinder") => "在左侧滑门的拉杆右下方拾取",
            ("Library_10", "R Librarian Melody Cylinder") => "踩下底层踏板，穿过左侧滑门",
            (_, "Cog Heart Pieces") => "踩下踏板，按顺序敲响乐钟",
            ("Bone_East_18b", "Ant Trapper Item") => "打断悬挂物品的绳子",
            ("Ant_04_left", "Rosary_Set_Medium") => "打断悬挂物品的绳子",
            ("Bone_East_24", "Rosary_Set_Huge_White") => "打断悬挂物品的绳子",
            ("Coral_41", "Coral Ingredient") => "穿过珊瑚墙群，走到左端的凹室",
            ("Bay_Cave_05", "Rosary_Set_Huge_Pearl") => "打破右侧的珊瑚壁，进入左上角的小室",
            ("Bone_10", "Rosary_Set_Frayed") => "从右侧闸门旁的拉杆上方爬进夹层",
            ("Bone_East_04b", "Rosary_Set_Frayed") => "从上方入口落下，往左找高处的小平台",
            ("Bone_East_14", "Rosary_Set_Small") => "从左侧下方入口进入，在爆炸岩前拾取",
            ("Hang_06_bank", "Rosary_Set_Huge_White") => "在金库拉杆旁打开宝箱",
            ("Mosstown_02", "Rosary_Set_Frayed") => "跳上骨质拉杆右上方的藤蔓平台",
            ("Slab_02", "Rosary_Set_Frayed") => "敲碎悬链上的小笼子",
            ("Slab_04", "Shard Pouch") => "敲碎悬链上的小笼子",
            ("Song_09", "Rosary_Set_Medium") => "在底层右侧闸门后的小室里拾取",
            ("Wisp_02", "Rosary_Set_Medium") => "打破顶部入口正下方的吊袋",
            ("Coral_36", "Great Shard") => "敲碎上层凹室里的兽甲化石",
            ("Dust_06", "Shard Pouch") => "在右上方出口旁打破墙壁",
            ("Under_03", "Shard Pouch") => "从右侧入口往左打破墙，走到通道尽头",
            ("Arborium_09", "Silk Spool") => "穿过藤蔓封住的窄道，向左进小室",
            ("Library_11b", "Silk Spool") => "下到升降台底部，打破左侧的金属挡板",
            ("Dock_03b", "Bell Bind") => "从深坞一侧打破入口的墙，再向右上方走",
            ("Under_14", "Screw Attack") => "沿下层通道向右，在可破坏的墙前拾取",
            ("Bellshrine_Coral", "Simple Key") => "打破长椅左侧的珊瑚墙，在长椅右边拾取",
            ("Slab_14", "Slab Key A") => "敲碎左下方铁链末端的容器",
            ("Library_08", "Crest Socket Unlocker") => "从右侧入口向上绕进顶层靠右的小室",
            ("Library_08", "R Psalm Cylinder") => "在顶层隔墙左侧的平台拾取",
            ("Dust_01", "Rosary_Set_Frayed") => "在底层可破坏墙壁的左侧拾取",
            ("Greymoor_15b", "Rosary_Set_Frayed") => "打破高处的鸦巢",
            ("Hang_16", "Rosary_Set_Frayed") => "到下层左端的洗衣篮里找",
            ("Song_07", "Rosary_Set_Medium") => "从上层通道向左绕到尽头，再落进小室",
            ("Under_07c", "Rosary_Set_Frayed") => "沿右侧竖井向上，在顶端小平台拾取",
            ("Arborium_11", "Shard Pouch") => "从腐殖渠一侧的入口打破墙，向下找右壁平台",
            ("Library_12", "Shard Pouch") => "沿竖井落到底部拾取",
            ("Shellwood_13", "Shard Pouch") => "沿竖井向上，钻进右上方的隐蔽隔间",
            ("Mosstown_02", "Silk Spear") => "爬到上层中央的平台，调查织者神龛",
            ("Dust_Barb", "Barbed Wire") => "落到竖井底部的浮台上拾取",
            ("Shadow_11", "Quick Sling") => "沿右侧竖井打破挡板，转进左侧凹室",
            _ => null,
        };
    }

    private static bool TryGetAbilityRequirement(in CollectibleEntry entry, PlayerData save, out bool met, out string desc)
    {
        string[] requiredBools = ResolveRequiredAbilities(entry);
        if (requiredBools == null || requiredBools.Length == 0)
        {
            met = true;
            desc = null;
            return false;
        }

        met = true;
        var parts = new string[requiredBools.Length];
        for (int i = 0; i < requiredBools.Length; i++)
        {
            bool has = SafeGetBool(save, requiredBools[i]);
            if (!has)
                met = false;
            string label = requiredBools[i] switch
            {
                "hasWalljump" => "蛛攀术",
                "hasBrolly" => "飘泊者披风",
                "hasDoubleJump" => "雪灵披风",
                "hasHarpoonDash" => "飞针冲刺",
                "hasSuperJump" => "灵丝升腾",
                "hasNeedolin" => "织忆弦针",
                "hasDash" => "疾风步",
                _ => "特殊能力",
            };
            parts[i] = has ? $"{label}（已有）" : $"{label}（未得）";
        }
        desc = "所需能力：" + string.Join("、", parts);
        return true;
    }

    private static string[] ResolveRequiredAbilities(in CollectibleEntry entry)
    {
        string sc = entry.SceneName;
        // Needolin-gated Weavenests
        if (sc.StartsWith("Weave_", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Bone_East_Weavehome", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasNeedolin" };

        // Silk Soar (Act 3 vertical shafts, Brightvein, Bellhart ceiling, Whiteward secret & Bone Bottom alcove)
        if (string.Equals(sc, "Cradle_03_Destroyed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Tut_05", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Peak_06", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Ward_05", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(sc, "Belltown", StringComparison.OrdinalIgnoreCase) && entry.Category == CollectibleCategory.MemoryLocket)
            || sc.StartsWith("Abyss_", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasSuperJump" };

        // Combined ability requirements
        if (string.Equals(sc, "Coral_29", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasHarpoonDash", "hasSuperJump" };

        if (string.Equals(sc, "Bone_East_LavaChallenge", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasWalljump", "hasBrolly", "hasHarpoonDash" };

        if (string.Equals(sc, "Peak_01", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Peak_04c", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Coral_19b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Coral_Tower_01", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Aqueduct_05", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasHarpoonDash", "hasDoubleJump" };

        if (string.Equals(sc, "Greymoor_02", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Greymoor_04", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Bone_East_15", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasWalljump", "hasBrolly" };

        if (string.Equals(sc, "Crawl_05", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasNeedolin", "hasHarpoonDash" };

        // Clawline / Harpoon Dash ring-grapple areas & snag pickups
        if (string.Equals(sc, "Bay_Cave_07", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Bay_Fort_07", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Bellshrine_Coral", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Coral_23", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Coral_35b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Dock_13", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Hang_03_top", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Hang_10", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Ward_07", StringComparison.OrdinalIgnoreCase))
            return new[] { "hasHarpoonDash" };

        // Faydown Cloak (Double Jump) high-altitude zones
        if (sc.StartsWith("Peak_", StringComparison.OrdinalIgnoreCase)
            || sc.StartsWith("Arborium_", StringComparison.OrdinalIgnoreCase)
            || sc.StartsWith("Aqueduct_", StringComparison.OrdinalIgnoreCase)
            || sc.StartsWith("Wisp_", StringComparison.OrdinalIgnoreCase)
            || sc.StartsWith("Cog_", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Belltown_08", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Slab_10b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Slab_17", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Hang_04", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Hang_09", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Library_05", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Library_08", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Shadow_09", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Shadow_11", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Shadow_13", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Song_19_entrance", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(sc, "Under_08", StringComparison.OrdinalIgnoreCase) && entry.Category == CollectibleCategory.PsalmCylinder))
            return new[] { "hasDoubleJump" };

        // Drifter's Cloak (Float / Updraft)
        if (string.Equals(sc, "Bone_East_07", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(sc, "Bone_East_14", StringComparison.OrdinalIgnoreCase) && entry.Category == CollectibleCategory.BoneScroll)
            || string.Equals(sc, "Bone_East_20", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Coral_32", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Ant_19", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Ant_20", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Greymoor_22", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(sc, "Greymoor_15b", StringComparison.OrdinalIgnoreCase) && entry.Category == CollectibleCategory.Tool))
            return new[] { "hasBrolly" };

        // Cling Grip (Wall Jump) high ledges & rafters
        if (string.Equals(sc, "Bone_East_13", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Greymoor_16", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Greymoor_20c", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Halfway_01", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Belltown_Room_shellwood", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Shellwood_11", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Shellwood_14", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Shellwood_25", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Bone_04", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Bone_12", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(sc, "Bonetown", StringComparison.OrdinalIgnoreCase) && entry.Category == CollectibleCategory.WeaverEffigy)
            || string.Equals(sc, "Dock_02b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Dock_03", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Dock_03b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Dock_03c", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Dock_08", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Crawl_02", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Ant_04", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Ant_21", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Bay_Fort_08", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Chapel_Wanderer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Library_09", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Library_11b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Under_05", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Under_10", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Under_19b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sc, "Under_20", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(sc, "Dust_06", StringComparison.OrdinalIgnoreCase) && entry.Category == CollectibleCategory.Key))
            return new[] { "hasWalljump" };

        return null;
    }

    private static string DescribePrerequisite(in CollectibleEntry entry)
    {
        string pdDesc = null;
        if (!string.IsNullOrEmpty(entry.RequiredPlayerDataBool))
        {
            pdDesc = entry.RequiredPlayerDataBool switch
            {
                "blackThreadWorld" => "需进入第三幕",
                "hasWalljump" => "学会蛛攀术后触发连战",
                "MottledChildNewTool" => "把弧爪交给斑驳蚁童升级",
                _ => "需推进剧情",
            };
        }

        string questDesc = null;
        if (!string.IsNullOrEmpty(entry.RequiredQuest))
        {
            questDesc = entry.RequiredQuest switch
            {
                "Shell Flowers" => "先接「花芯仪式」",
                "Extractor Blue" => "先接「炼金助手」",
                "Extractor Blue Worms" => "先接「高阶炼金」",
                "Shiny Bell Goomba" => "先接「银光铃铛」\n此处随机掉落，进出房间可刷新，共8个",
                "Skull King" => "先接「暴君讨伐」",
                "Beastfly Hunt" => "先接「残暴的兽蝇」",
                "Broodmother Hunt" => "先接「哀嚎母体」",
                "Giant Gull Hunt" => "先接「贪食者阿伯沙姆」",
                "Ant Trapper" => "先接「隐秘猎手」",
                "Bay Gull Eggs" => "先接「格罗尔蛋采集」",
                "Retrieve Fishing Hooks" => "先接「取回斯奎布拟饵」",
                "Bay Linecaster" => "先接「捕捞者仪式」",
                "Great Gourmand" when entry.Category == CollectibleCategory.PaleOil => "完成「纺络珍馐」后到餐厅领取",
                "Great Gourmand" => "先接「纺络珍馐」",
                "Soul Snare" => "先接「灵丝与灵魂」",
                "Wood Witch Curse" => "先接「重生仪式」",
                "Bay Final Treasure" or "Bay Final Treasure Final" => "先接「悲恸之海」",
                _ => "先接取相关祈愿",
            };
        }

        if (!string.IsNullOrEmpty(pdDesc) && !string.IsNullOrEmpty(questDesc))
            return $"{pdDesc}\n{questDesc}";
        if (!string.IsNullOrEmpty(pdDesc))
            return pdDesc;
        if (!string.IsNullOrEmpty(questDesc))
            return questDesc;
        return "需先满足前置条件";
    }

    private static bool IsDropZoneEntry(in CollectibleEntry entry) =>
        string.Equals(entry.ItemName, "Silver Bellclapper", StringComparison.OrdinalIgnoreCase);

    private float ComputeDropZoneWorldSize(RoomRef roomRef)
    {
        if (roomRef != null && roomRef.BoundsInMap.width > 0.1f && roomRef.BoundsInMap.height > 0.1f)
        {
            float span = Mathf.Min(roomRef.BoundsInMap.width, roomRef.BoundsInMap.height) * 0.88f;
            return Mathf.Clamp(span, baseRingWorldSize * 1.8f, baseRingWorldSize * 4.2f);
        }
        return baseRingWorldSize * 2.4f;
    }

    private void EnsureRingSprites()
    {
        if (!ringSprite)
            ringSprite = CreateRingSprite("BetterCompass_BellhartRing",
                new Color(0.46f, 0.32f, 0.19f), new Color(0.88f, 0.74f, 0.49f), out ringTexture);
        if (!ringSpriteRed)
            ringSpriteRed = CreateRingSprite("BetterCompass_PrereqRedRing",
                new Color(0.58f, 0.12f, 0.12f), new Color(0.98f, 0.34f, 0.30f), out ringTextureRed);
        if (!ringSpriteGreen)
            ringSpriteGreen = CreateRingSprite("BetterCompass_PrereqGreenRing",
                new Color(0.12f, 0.50f, 0.24f), new Color(0.36f, 0.94f, 0.52f), out ringTextureGreen);
        if (!zoneSprite)
            zoneSprite = CreateDropZoneSprite("BetterCompass_DropZoneHalo", out zoneTexture);
    }

    private static Sprite CreateDropZoneSprite(string spriteName, out Texture2D texture)
    {
        const int size = 192;
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = spriteName,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        var pixels = new Color32[size * size];
        const float outerR = 0.92f;
        const float borderW = 0.032f;
        const float aa = 0.015f;

        for (int y = 0; y < size; y++)
        {
            float ny = ((y + 0.5f) / size) * 2f - 1f;
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                float nx = ((x + 0.5f) / size) * 2f - 1f;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                if (r > outerR + borderW + aa)
                {
                    pixels[row + x] = new Color32(0, 0, 0, 0);
                    continue;
                }
                float fillAlpha = (1f - SmoothStep01(outerR - aa, outerR + aa, r)) * (0.14f + 0.10f * r);
                float d = Mathf.Abs(r - outerR);
                float ang = Mathf.Atan2(ny, nx);
                float dash = SmoothStep01(-0.15f, 0.15f, Mathf.Sin(ang * 16f));
                float borderAlpha = (1f - SmoothStep01(borderW - aa, borderW + aa, d)) * dash * 0.78f;
                float a = Mathf.Clamp01(Mathf.Max(fillAlpha, borderAlpha));
                pixels[row + x] = (Color32)new Color(1f, 1f, 1f, a);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * 0.5f, size, 0, SpriteMeshType.FullRect);
        sprite.name = spriteName;
        return sprite;
    }

    private static Sprite CreateRingSprite(string spriteName, Color darkMetal, Color brightMetal, out Texture2D texture)
    {
        const int size = 128;
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = spriteName,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        var pixels = new Color32[size * size];
        const float ringRadius = 0.87f;
        const float halfWidth = 0.042f;
        const float outlineWidth = 0.024f;
        const float aa = 0.018f;

        for (int y = 0; y < size; y++)
        {
            float ny = ((y + 0.5f) / size) * 2f - 1f;
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                float nx = ((x + 0.5f) / size) * 2f - 1f;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float d = Mathf.Abs(r - ringRadius);
                float fill = 1f - SmoothStep01(halfWidth - aa, halfWidth + aa, d);
                float outline = 1f - SmoothStep01(halfWidth + outlineWidth - aa, halfWidth + outlineWidth + aa, d);
                if (outline <= 0.001f)
                {
                    pixels[row + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float ang = Mathf.Atan2(ny, nx);
                float light = 0.5f + 0.5f * Mathf.Cos(ang - 2.25f);
                float spec = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(ang - 2.25f)), 4f) * 0.22f
                           + Mathf.Pow(Mathf.Max(0f, Mathf.Cos(ang + 0.9f)), 6f) * 0.10f;
                float bevel = 1f - Mathf.Clamp01(d / halfWidth) * 0.28f;
                float grain = 0.96f + 0.04f * Mathf.Sin(ang * 24f + r * 40f);
                float t = Mathf.Clamp01(light * 0.85f + 0.15f);

                float mr = (Mathf.Lerp(darkMetal.r, brightMetal.r, t) + spec) * bevel * grain;
                float mg = (Mathf.Lerp(darkMetal.g, brightMetal.g, t) + spec * 0.92f) * bevel * grain;
                float mb = (Mathf.Lerp(darkMetal.b, brightMetal.b, t) + spec * 0.72f) * bevel * grain;

                const float or_ = 0.10f, og = 0.075f, ob = 0.06f;
                float cr = Mathf.Clamp01(or_ + (mr - or_) * fill);
                float cg = Mathf.Clamp01(og + (mg - og) * fill);
                float cb = Mathf.Clamp01(ob + (mb - ob) * fill);
                pixels[row + x] = (Color32)new Color(cr, cg, cb, outline * (240f / 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * 0.5f, size, 0, SpriteMeshType.FullRect);
        sprite.name = spriteName;
        return sprite;
    }

    private static float SmoothStep01(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }
}
