using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BetterCompass;

[BepInPlugin(Id, "BetterCompass", "1.1.1")]
[BepInDependency(Characters.KisId, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Characters.ModMenuId, BepInDependency.DependencyFlags.SoftDependency)]
[DefaultExecutionOrder(10000)]
public sealed class BetterCompassPlugin : BaseUnityPlugin
{
    public const string Id = "io.github.bettercompass";
    private static BetterCompassPlugin plugin;

    private Settings settings;
    private CompassMenu menu;
    private bool refreshedDetached;
    private Characters characters;
    private MapData mapData;
    private MinimapView view;
    private CustomMapMarkerController customMarkers;
    private CollectibleMapOverlay collectibles;
    private CollectibleMenuView collectibleMenu;
    private VendorPinController vendorPins;
    private readonly MinimapInput minimapInput = new MinimapInput();
    private Harmony harmony;
    private Sprite knightIcon, cocoonIcon;
    private SpriteArt knightArt;

    private GameMap quickMap, positionedMap, refreshedMap, setupMap;
    private GameManager classifiedManager;
    private InventoryWideMap wideMap;
    private PlayerData setupSave, followedSave;
    private Transform followedHero;
    private GameObject followedRoom;
    private int setupVisited = -1, setupMapped = -1;
    private int classifiedScene, refreshedScene;
    private MapZone refreshedZone;
    private GameMapIsolatedSceneGroup refreshedGroup;
    private bool restoreHornet, restoreWideHornet, repaint = true, resolveScene = true;
    private bool refreshProjection, gameplayScene, dockChurch, hiddenLast, abyssLast, nativeFailed, minimapFailed;
    private float nextSnapshot;
    private readonly List<MapSprite> sprites = new List<MapSprite>();

    private void Awake()
    {
        settings = new Settings(Config);
        FishingHistory.Config = Config;
        try
        {
            mapData = new MapData();
            customMarkers = new CustomMapMarkerController(Logger);
            collectibles = new CollectibleMapOverlay(Logger);
            collectibleMenu = new CollectibleMenuView(settings);
            settings.OpenCollectiblesMenuRequested += () =>
            {
                var currentGm = GameManager.UnsafeInstance;
                collectibleMenu?.Open(currentGm ? currentGm.gameMap : null, collectibles);
            };
            vendorPins = new VendorPinController(Logger);
            knightIcon = LoadIcon("Knight", "Knight portrait");
            knightArt = new SpriteArt(knightIcon);
            cocoonIcon = LoadIcon("Cocoon", "Death cocoon");
            harmony = new Harmony(Id);
            InstallPatches(harmony);
            plugin = this;
            try
            {
                QuestMapOverlay.Install(harmony);
                SceneManager.activeSceneChanged += OnQuestSceneChanged;
                QuestJournalUiController.Install(harmony);
                FishingHistory.Install(harmony);
                FishingJournalPane.Install(harmony);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Quest tracking initialization failed: {ex}");
            }
        }
        catch (Exception e)
        {
            harmony?.UnpatchSelf();
            Logger.LogError($"BetterCompass could not initialize against this game build: {e}");
        }
    }

    private void Start()
    {
        if (plugin != this)
            return;
        characters = new Characters(Logger);
        if (CompassMenu.UseBuiltInMenu())
        {
            menu = new CompassMenu(settings, collectibleMenu, message => Logger.LogError(message));
            InstallMenuGuards(harmony);
        }
        Logger.LogInfo("BetterCompass ready. Silksong.ModMenu, when installed, reads its BepInEx settings automatically.");
    }

    private static void OnQuestSceneChanged(Scene previous, Scene next)
    {
        plugin?.menu?.Close(false);
        QuestJournalUiController.Reset();
        QuestMapOverlay.SceneChanged();
        FishingMapOverlay.SceneChanged();
        if (next.name == "Menu_Title")
        {
            QuestTrackingState.StopTracking();
            FishingTrackingState.StopTracking();
        }
    }

    internal static void InstallMenuGuards(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(InputHandler), "Update"),
            prefix: new HarmonyMethod(typeof(BetterCompassPlugin), nameof(AllowGameInput)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(InControl.PlayerActionSet), "Update"),
            prefix: new HarmonyMethod(typeof(BetterCompassPlugin), nameof(AllowActions)));
    }

    private static bool AllowGameInput() => plugin?.menu?.IsOpen != true;
    private static bool AllowActions(InControl.PlayerActionSet __instance) =>
        !ReferenceEquals(plugin?.menu?.HeldActions, __instance);

    private void Update() => menu?.ReadShortcut();

    private void LateUpdate()
    {
        if (characters == null)
            return;
        MapCursor.BeginFrame();
        try { UpdateMaps(); GamepadMapCursor.Draw(); }
        finally { MapCursor.EndFrame(); }
    }

    private void OnApplicationFocus(bool focused)
    {
        if (focused || plugin != this) return;
        // Never force a lock while switching windows. InputHandler resumes control.
        MapCursor.LoseFocus();
        GamepadMapCursor.Hide();
        minimapInput.Cancel();
    }

    private void OnDisable()
    {
        if (plugin != this) return;
        menu?.Dispose();
        GamepadMapCursor.Hide();
        MapCursor.BeginFrame();
        MapCursor.EndFrame();
    }

    private void UpdateMaps()
    {
        var gm = GameManager.UnsafeInstance;
        try
        {
            FishingTrackingState.Sync(gm);
            QuestJournalUiController.FitDescription();
            QuestMapOverlay.Update(gm);
        }
        catch (Exception ex)
        {
            QuestMapOverlay.SceneChanged();
            QuestTrackingState.StopTracking();
            Logger.LogError($"Quest tracking stopped: {ex}");
        }
        try { menu?.Tick(gm); }
        catch (Exception ex)
        {
            menu?.Dispose();
            Logger.LogError($"Settings menu reset: {ex}");
        }
        bool preview = menu?.IsOpen == true;
        collectibleMenu?.Update(gm ? gm.gameMap : null, collectibles, !preview);
        GamepadMapCursor.Update(gm, preview || collectibleMenu?.IsOpen == true || quickMap && gm && quickMap == gm.gameMap,
            settings.DragModifier.Value);
        try
        {
            FishingMapOverlay.Update(gm, mapData, FishingTrackingState.TrackedFishAsset == null ? null :
                characters.Hero(characters.IsKnight), collectibleMenu?.IsOpen == true, settings.DragModifier.Value,
                settings.ShowAllFishingWaters.Value);
        }
        catch (Exception ex)
        {
            FishingMapOverlay.SceneChanged();
            FishingTrackingState.StopTracking();
            Logger.LogError($"Fishing tracking stopped: {ex}");
        }
        if (!gm || !gm.gameMap)
        {
            customMarkers?.ResetHoverAndCursor();
            vendorPins?.ResetHoverAndCursor();
            HideMinimap();
            CloseNativeCompass();
            CloseWideCompass();
            quickMap = null;
            return;
        }
        var map = gm.gameMap;
        bool knight = characters.IsKnight;
        var save = gm.playerData;
        bool inventory = save != null && save.isInventoryOpen;
        bool quick = quickMap == map;

        bool suppressVendorInteraction = false;
        if (customMarkers != null)
        {
            try
            {
                if (customMarkers.Update(gm, map, settings.DragModifier.Value, settings.MarkerSize.Value,
                    inventory, quick, out bool consumedRightClick, out bool wheelActive))
                    repaint = true;
                suppressVendorInteraction = consumedRightClick || wheelActive;
            }
            catch (Exception e)
            {
                customMarkers.Dispose();
                customMarkers = null;
                Logger.LogError($"Custom map markers disabled for this session: {e}");
            }
        }

        if (vendorPins != null)
        {
            try
            {
                if (vendorPins.Update(gm, map, settings.DragModifier.Value, inventory, suppressVendorInteraction))
                    repaint = true;
            }
            catch (Exception e)
            {
                vendorPins.Dispose();
                vendorPins = null;
                Logger.LogError($"Vendor pin interaction disabled for this session: {e}");
            }
        }

        if (collectibles != null)
        {
            try
            {
                if (collectibles.Update(gm, map, settings, inventory, quick))
                    repaint = true;
            }
            catch (Exception e)
            {
                collectibles.Dispose();
                collectibles = null;
                Logger.LogError($"Collectible map overlay disabled for this session: {e}");
            }
        }

        // Run after both the vanilla map and KIS have updated for this frame.
        if (positionedMap == map && (inventory || quick))
            UpdateNativeCompass(map, knight);
        else if (positionedMap)
            CloseNativeCompass();
        if (inventory && wideMap && wideMap.isActiveAndEnabled)
            UpdateWideCompass(wideMap, map, knight);
        else if (restoreWideHornet)
            CloseWideCompass();

        if (minimapFailed)
            return;

        try
        {
            var cameras = GameCameras.SilentInstance;
            if (!settings.Enabled.Value || inventory || quick || save == null ||
                (!preview && (gm.GameState != GameState.PLAYING || gm.isPaused)) || gm.IsInSceneTransition ||
                InGameCutsceneInfo.IsInCutscene ||
                !cameras || cameras.IsInCinematic || !cameras.hudCamera ||
                (!preview && (!cameras.hudCamera.isActiveAndEnabled || cameras.hudCamera.cullingMask == 0 ||
                              !characters.IsHudVisible(knight, cameras))) ||
                ((preview || settings.ForceMinimap.Value) ? map.IsLostInAbyssPreMap() : !characters.HasCompass(map, knight)))
            {
                HideMinimap();
                return;
            }

            // The vanilla scene classifiers fetch the active scene name (a managed string).
            // Cache just the scene-based rules; cutscenes are still checked live above.
            int scene = SceneManager.GetActiveScene().handle;
            if (classifiedManager != gm || classifiedScene != scene)
            {
                gameplayScene = gm.IsGameplayScene();
                dockChurch = gm.GetSceneNameString() == "Dock_06_Church";
                classifiedManager = gm;
                classifiedScene = scene;
            }
            var hero = characters.Hero(knight);
            if (!gameplayScene || !hero)
            {
                HideMinimap();
                return;
            }

            bool hidden = CollectableItemManager.IsInHiddenMode();
            bool abyss = save.HasAbyssMap && (dockChurch || gm.GetCurrentMapZoneEnum() == MapZone.ABYSS) &&
                map.IsLostInAbyssPostMap();
            bool setupChanged = setupMap != map || setupSave != save || setupVisited != save.scenesVisited.Count ||
                setupMapped != save.scenesMapped.Count || hiddenLast != hidden || abyssLast != abyss;
            // Never call UpdateGameMap here: the game alone decides when to commit new rooms.
            // SetupMap only resolves the stock display state for the existing visit / map data.
            if (setupChanged)
            {
                map.SetupMap();
                hiddenLast = hidden;
                abyssLast = abyss;
            }

            bool sceneChanged = resolveScene || refreshProjection || map != refreshedMap || scene != refreshedScene;
            if (sceneChanged || map.GetCurrentMapZone() <= MapZone.NONE)
            {
                // Resolve currentSceneObj / currentSceneMapZone before CanDrawZone so fast-travel
                // cutscenes (e.g. Bellway_01) cannot leave a stale MapZone.NONE blocking the minimap.
                map.UpdateCurrentScene();
            }

            var zone = map.GetCurrentMapZone();
            bool detached = FishingMapOverlay.DetachedSpot != null;
            if (!detached && !mapData.CanDrawZone(map, zone, hidden, abyss))
            {
                HideMinimap();
                return;
            }

            var group = MapData.CurrentGroup(map);
            bool newScene = sceneChanged || detached != refreshedDetached || zone != refreshedZone || group != refreshedGroup;
            if (newScene && group && !map.IsOnIslandMap())
            {
                // As in PositionCompassAndCorpse, don't display a locked island as mainland.
                HideMinimap();
                return;
            }
            if (newScene)
            {
                refreshedDetached = detached;
                refreshedScene = scene;
                refreshedMap = map;
                refreshedZone = zone;
                refreshedGroup = group;
                resolveScene = refreshProjection = false;
                repaint = true;
            }

            Vector2 position;
            GameObject room = null;
            if (detached)
            {
                // The native map has no room here. Share the detached inset's local scale.
                position = FishingMapOverlay.DetachedPosition(hero.position);
            }
            else if (!mapData.TryPosition(map, hero, out position, out room))
            {
                HideMinimap();
                return;
            }

            var screen = MinimapLayout.ScreenBounds(Screen.safeArea, cameras.hudCamera.pixelRect);
            if (screen.width <= 0 || screen.height <= 0)
            {
                HideMinimap();
                return;
            }

            view ??= new MinimapView(cocoonIcon);
            float now = Time.unscaledTime;
            bool snap = newScene || room != followedRoom || hero != followedHero || save != followedSave;
            var cocoon = detached ? null : mapData.CocoonPosition(map, zone, group, save, settings.ShowCocoon.Value, snap || repaint);
            if (repaint || now >= nextSnapshot)
            {
                if (detached) sprites.Clear();
                else mapData.Collect(map, group, save, hidden, abyss, sprites, customMarkers, collectibles, settings);
                view.Draw(sprites);
                repaint = false;
                nextSnapshot = now + 1;
            }
            float scale = MinimapLayout.PixelScale(screen);
            int zoomBeforeInput = settings.Zoom.Value;
            var panel = minimapInput.Update(settings, ((IMinimapSettings)settings).Placement(screen, scale), out var drag, preview && !menu.Preview);
            int zoom = settings.Zoom.Value;
            view.Frame(panel, scale, settings.Opacity.Value);
            view.Follow(position, cocoon, zoom, Time.unscaledDeltaTime, snap);
            if (QuestMapOverlay.TryGetMinimapMarker(map, group, position, out var qPos, out var qZone, out var qRadius, out var qPointTex, out var qHaloTex, out var qZoneTex))
                view.SetQuestMarker(qPos, qZone, qRadius, qPointTex, qHaloTex, qZoneTex, now);
            else
                view.SetQuestMarker(null, false, 0f, null, null, null, now);
            FishingMapOverlay.Minimap(view, panel, screen);
            view.Feedback(drag, zoom, zoom != zoomBeforeInput, now);
            view.SetPortrait(knight ? knightArt : mapData.HornetPortrait(map));
            view.SetVisible(true);
            followedRoom = room;
            followedHero = hero;
            followedSave = save;
        }
        catch (Exception e)
        {
            minimapFailed = true;
            HideMinimap();
            Logger.LogError($"Minimap disabled for this session: {e}");
        }
    }

    private void UpdateWideCompass(InventoryWideMap wide, GameMap map, bool knight)
    {
        if (nativeFailed || (!knight && !restoreWideHornet))
            return;
        try
        {
            if (knight)
            {
                mapData.ApplyWideCompass(wide, map, characters.Hero(true), characters.HasCompass(map, true), knightIcon);
                restoreWideHornet = true;
            }
            else
            {
                CloseWideCompass();
                // Reapply the stock visibility and zone/node for Hornet after swapping back.
                wide.UpdatePositions();
            }
        }
        catch (Exception e)
        {
            nativeFailed = true;
            CloseNativeCompass();
            CloseWideCompass();
            Logger.LogError($"Knight compass compatibility for the original maps was disabled: {e}");
        }
    }

    private void HideMinimap()
    {
        FishingMapOverlay.HideMinimap();
        minimapInput.Cancel();
        view?.SetVisible(false);
    }

    private void UpdateNativeCompass(GameMap map, bool knight)
    {
        if (characters == null || nativeFailed || (!knight && !restoreHornet))
            return;
        try
        {
            mapData.ApplyCompass(map, characters.Hero(knight), knight, characters.HasCompass(map, knight), knightIcon);
            restoreHornet = knight;
        }
        catch (Exception e)
        {
            nativeFailed = true;
            CloseNativeCompass();
            CloseWideCompass();
            Logger.LogError($"Knight compass compatibility for the original maps was disabled: {e}");
        }
    }

    private void CloseWideCompass()
    {
        mapData?.RestoreWidePortrait();
        restoreWideHornet = false;
    }

    private void CloseNativeCompass()
    {
        mapData?.RestorePortrait();
        positionedMap = null;
        restoreHornet = false;
    }

    private static readonly FieldInfo PickupPersistentField =
        AccessTools.Field(typeof(CollectableItemPickup), "persistent");

    // Redirect only cursor writes, preserving platform checks, FSM logic and UI events.
    private static IEnumerable<CodeInstruction> RouteCursorWrites(IEnumerable<CodeInstruction> instructions)
    {
        var visibility = AccessTools.PropertySetter(typeof(Cursor), nameof(Cursor.visible));
        var mode = AccessTools.PropertySetter(typeof(Cursor), nameof(Cursor.lockState));
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(visibility))
                instruction.operand = AccessTools.Method(typeof(MapCursor), nameof(MapCursor.GameVisibility));
            else if (instruction.Calls(mode))
                instruction.operand = AccessTools.Method(typeof(MapCursor), nameof(MapCursor.GameLock));
            yield return instruction;
        }
    }

    internal static void InstallPatches(Harmony harmony)
    {
        var cursor = new HarmonyMethod(typeof(BetterCompassPlugin), nameof(RouteCursorWrites));
        harmony.Patch(AccessTools.Method(typeof(InputHandler), "SetCursorEnabled"), transpiler: cursor);
        harmony.Patch(AccessTools.Method(typeof(HutongGames.PlayMaker.Actions.SetMouseCursor), "UpdateCursorState"), transpiler: cursor);
        harmony.Patch(AccessTools.Method(typeof(PlayMakerGUI), "OnGUI"), transpiler: cursor);
        var sticks = AccessTools.Method(typeof(InputHandler), "GetSticksInput", new[] { typeof(bool).MakeByRefType() });
        if (sticks != null)
            harmony.Patch(sticks, postfix: new HarmonyMethod(typeof(BetterCompassPlugin), nameof(FilterMapSticks)));
        Patch(nameof(GameMap.SetupMap), nameof(AfterSetup));
        Patch(nameof(GameMap.UpdateGameMap), nameof(Invalidate));
        Patch(nameof(GameMap.ResetMapped), nameof(Invalidate));
        Patch(nameof(GameMap.LevelReady), nameof(AfterLevelReady));
        Patch(nameof(GameMap.TryOpenQuickMap), nameof(AfterOpenQuickMap));
        Patch(nameof(GameMap.CloseQuickMap), nameof(AfterCloseQuickMap));
        Patch(nameof(GameMap.PositionCompassAndCorpse), nameof(AfterPositionCompass));
        harmony.Patch(AccessTools.Method(typeof(InventoryWideMap), nameof(InventoryWideMap.UpdatePositions)),
            postfix: new HarmonyMethod(typeof(BetterCompassPlugin), nameof(AfterWideMapPositions)));

        // Shop purchases bypass CollectableItemPickup. Refresh after the unlock is saved.
        PatchAcquisition(typeof(ToolItem), "Unlock");
        PatchAcquisition(typeof(FullQuestBase), "Get");

        var pickupMethod = AccessTools.Method(typeof(CollectableItemPickup), "DoPickupAction");
        if (pickupMethod != null)
            harmony.Patch(pickupMethod, postfix: new HarmonyMethod(typeof(BetterCompassPlugin), nameof(AfterCollectablePickup)));

        var overrideMethod = AccessTools.Method(typeof(PersistentItem<bool>), nameof(PersistentItem<bool>.SetValueOverride));
        if (overrideMethod != null)
            harmony.Patch(overrideMethod, postfix: new HarmonyMethod(typeof(BetterCompassPlugin), nameof(AfterPersistentBoolOverride)));

        void PatchAcquisition(Type type, string method)
        {
            var target = AccessTools.DeclaredMethod(type, method);
            if (target != null)
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(BetterCompassPlugin), nameof(AfterAcquisition)));
        }

        void Patch(string original, string postfix) =>
            harmony.Patch(AccessTools.Method(typeof(GameMap), original),
                postfix: new HarmonyMethod(typeof(BetterCompassPlugin), postfix));
    }

    private static void FilterMapSticks(InputHandler __instance, ref Vector2 __result, ref bool isRightStick)
    {
        if (GamepadMapCursor.WheelOpen)
        {
            __result = Vector2.zero;
            isRightStick = false;
        }
        else if (GamepadMapCursor.IsActive)
        {
            __result = __instance && __instance.inputActions != null ? __instance.inputActions.MoveVector.Value : Vector2.zero;
            isRightStick = false;
        }
    }

    private static void AfterSetup(GameMap __instance)
    {
        if (plugin == null)
            return;
        var save = PlayerData.instance;
        plugin.setupMap = __instance;
        plugin.setupSave = save;
        plugin.setupVisited = save.scenesVisited.Count;
        plugin.setupMapped = save.scenesMapped.Count;
        plugin.refreshProjection = plugin.repaint = true;
    }

    private static void Invalidate()
    {
        if (plugin != null)
            plugin.refreshProjection = plugin.repaint = true;
    }

    private static void AfterLevelReady(GameMap __instance)
    {
        if (plugin == null)
            return;
        plugin.resolveScene = plugin.repaint = true;
        plugin.collectibles?.OnSceneChanged();
        if (plugin.quickMap == __instance)
            plugin.quickMap = null;
        if (plugin.positionedMap == __instance)
            plugin.CloseNativeCompass();
        plugin.CloseWideCompass();
    }

    private static void AfterAcquisition()
    {
        if (plugin == null)
            return;
        plugin.collectibles?.RequestRefresh();
        plugin.repaint = true;
    }

    private static void AfterCollectablePickup(CollectableItemPickup __instance, bool __result)
    {
        if (plugin == null || !__result || !__instance)
            return;
        var persistent = PickupPersistentField?.GetValue(__instance) as PersistentBoolItem;
        if (persistent)
        {
            var data = persistent.ItemData;
            string scene = data != null && !string.IsNullOrEmpty(data.SceneName)
                ? data.SceneName
                : __instance.gameObject.scene.name;
            string id = data != null && !string.IsNullOrEmpty(data.ID)
                ? data.ID
                : __instance.gameObject.name;
            plugin.collectibles?.MarkPickedUpInScene(scene, id);
        }
        else
        {
            plugin.collectibles?.MarkPickedUpInScene(__instance.gameObject.scene.name, __instance.gameObject.name);
        }
        plugin.repaint = true;
    }

    private static void AfterPersistentBoolOverride(PersistentItem<bool> __instance, bool value)
    {
        if (plugin == null || !value || !__instance)
            return;
        var data = __instance.ItemData;
        if (data == null)
            return;
        string scene = !string.IsNullOrEmpty(data.SceneName) ? data.SceneName : __instance.gameObject.scene.name;
        string id = !string.IsNullOrEmpty(data.ID) ? data.ID : __instance.gameObject.name;
        plugin.collectibles?.MarkPickedUpInScene(scene, id);
        plugin.repaint = true;
    }

    private static void AfterOpenQuickMap(GameMap __instance, bool __result)
    {
        if (plugin != null && __result)
        {
            plugin.quickMap = __instance;
            plugin.HideMinimap();
            if (plugin.characters != null)
                plugin.UpdateNativeCompass(__instance, plugin.characters.IsKnight);
        }
    }

    private static void AfterCloseQuickMap(GameMap __instance)
    {
        if (plugin == null)
            return;
        if (plugin.quickMap == __instance)
            plugin.quickMap = null;
        if (plugin.positionedMap == __instance)
            plugin.CloseNativeCompass();
    }

    private static void AfterPositionCompass(GameMap __instance)
    {
        if (plugin == null)
            return;
        plugin.positionedMap = __instance;
        if (plugin.characters != null && (plugin.quickMap == __instance || PlayerData.instance?.isInventoryOpen == true))
            plugin.UpdateNativeCompass(__instance, plugin.characters.IsKnight);
    }

    private static void AfterWideMapPositions(InventoryWideMap __instance)
    {
        if (plugin == null)
            return;
        plugin.wideMap = __instance;
        var gm = GameManager.UnsafeInstance;
        if (plugin.characters != null && gm && gm.gameMap && gm.playerData?.isInventoryOpen == true)
            plugin.UpdateWideCompass(__instance, gm.gameMap, plugin.characters.IsKnight);
    }

    internal static Sprite LoadIcon(string resource, string description)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"BetterCompass.{resource}.png");
        using var data = new MemoryStream();
        stream.CopyTo(data);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = $"Better Compass {description}", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
        };
        if (!ImageConversion.LoadImage(texture, data.ToArray(), true))
            throw new IOException($"Could not decode the embedded {description}.");
        return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), Vector2.one * 0.5f,
            texture.width, 0, SpriteMeshType.FullRect);
    }

    private void OnDestroy()
    {
        if (plugin == this)
            plugin = null;
        minimapInput.Cancel();
        SceneManager.activeSceneChanged -= OnQuestSceneChanged;
        QuestJournalUiController.Reset();
        GamepadMapCursor.Dispose();
        FishingMapOverlay.Dispose();
        QuestMapOverlay.Dispose();
        harmony?.UnpatchSelf();
        customMarkers?.Dispose();
        menu?.Dispose();
        collectibleMenu?.Dispose();
        collectibles?.Dispose();
        vendorPins?.Dispose();
        mapData?.Dispose();
        view?.Dispose();
        DestroyIcon(knightIcon);
        DestroyIcon(cocoonIcon);
    }

    private static void DestroyIcon(Sprite icon)
    {
        if (icon)
        {
            Destroy(icon.texture);
            Destroy(icon);
        }
    }
}
