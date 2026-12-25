using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BetterCompass;

public static class QuestTrackingState
{
    private static readonly QuestSelection Selection = new();
    internal static QuestFamily Current => Selection.Current;

    internal static void Sync(GameManager gm)
    {
        if (Current == null) return;
        if (!gm || gm.sceneName == "Menu_Title") StopTracking();
        else Selection.Sync(gm.playerData, gm.profileID);
    }

    internal static int TrackedRow(string asset) => Current?.Assets[0] == asset ? Selection.GuideIndex : -1;
    private static string Island(GameManager gm)
    {
        // UNDERSEA is shared by multiple destinations. Use the ship's map group.
        var group = gm.gameMap ? MapData.CurrentGroup(gm.gameMap) : null;
        if (group) return group.name;
        if (gm.sceneName == "Bay_Submersible")
            return gm.playerData.BaySubEnteredFromScene ?? FastTravelScenes.GetSceneName(gm.playerData.BaySubmersibleLocation);
        return gm.sceneName;
    }
    internal static bool AtReef => GameManager.UnsafeInstance &&
        Island(GameManager.UnsafeInstance) == QuestTrackingCatalog.Reef;

    public static bool StartTracking(BasicQuestBase quest) => StartTracking(quest, -1);

    internal static bool StartTracking(BasicQuestBase quest, int guideIndex)
    {
        var gm = GameManager.UnsafeInstance;
        Sync(gm);
        if (!gm || gm.playerData == null || gm.sceneName == "Menu_Title" || !quest || !quest.IsMapMarkerVisible)
            return false;
        var info = quest.name is QuestTrackingCatalog.SeaQuest or QuestTrackingCatalog.Gourmand
            ? Read(QuestTrackingCatalog.ByAsset[quest.name], guideIndex)
            : GetQuestTrackingInfo(quest);
        if (!Selection.Start(info, gm.playerData, gm.profileID)) return false;
        FishingTrackingState.StopTracking();
        return true;
    }

    public static void StopTracking() => Selection.Stop();

    public static bool IsTracking(BasicQuestBase quest)
        => quest && Current != null && (Current.Native ? Current.Assets[0] == quest.name
            : QuestTrackingCatalog.ByAsset.TryGetValue(quest.name, out var family) && family == Current)
            && TryGetActiveTarget(out _);

    public static bool StartTrackingKey(CollectableItem item)
    {
        var gm = GameManager.UnsafeInstance;
        Sync(gm);
        if (!gm || gm.playerData == null || gm.sceneName == "Menu_Title" || !item || item.CollectedAmount <= 0)
            return false;
        if (!Selection.Start(GetKeyTrackingInfo(item), gm.playerData, gm.profileID)) return false;
        FishingTrackingState.StopTracking();
        return true;
    }

    public static bool IsTrackingKey(CollectableItem item)
        => item && QuestTrackingCatalog.KeyByItem.TryGetValue(item.name, out var family)
            && family == Current && TryGetActiveTarget(out _);

    public static QuestTrackingInfo GetKeyTrackingInfo(CollectableItem item)
        => item && item.CollectedAmount > 0 && QuestTrackingCatalog.KeyByItem.TryGetValue(item.name, out var family)
            ? Read(family) : null;

    public static bool TryGetActiveTarget(out QuestResolvedTarget target)
    {
        Sync(GameManager.UnsafeInstance);
        target = Selection.Refresh(Time.frameCount, ReadTracked)?.Target;
        return target != null;
    }

    // Null means no action for this row. DetailsOnly never changes the selected family.
    public static QuestTrackingInfo GetQuestTrackingInfo(BasicQuestBase quest)
        => !quest ? null : QuestTrackingCatalog.ByAsset.TryGetValue(quest.name, out var family)
            ? Read(family) : quest.IsMapMarkerVisible ? NativeQuestPins.Read(quest.name) : null;

    private static bool Active(string asset)
    {
        if (asset.StartsWith("Key:", System.StringComparison.Ordinal))
        {
            var key = CollectableItemManager.GetItemByName(asset.Substring(4));
            return key && key.CollectedAmount > 0;
        }
        var quest = QuestManager.GetQuest(asset);
        return quest && (quest.IsMapMarkerVisible ||
            asset == QuestTrackingCatalog.Gourmand && quest.IsCompleted && !GameManager.UnsafeInstance.playerData.GotGourmandReward);
    }

    private static QuestTrackingInfo ReadTracked(QuestFamily family) => Read(family, Selection.GuideIndex);

    private static QuestTrackingInfo Read(QuestFamily family, int guideIndex = -1)
    {
        var gm = GameManager.UnsafeInstance;
        if (!gm || gm.playerData == null || gm.sceneName == "Menu_Title") return null;
        if (family.Native) return NativeQuestPins.Read(family.Assets[0]);
        string asset = family.Active(Active);
        if (asset == null) return null;
        var save = gm.playerData;
        var p = new QuestProgress
        {
            Scene = gm.sceneName,
            Island = asset == QuestTrackingCatalog.SeaQuest ? Island(gm) : "",
            Flag = save.GetBool,
            Number = save.GetInt,
            SailingToRaft = save.BayBoatbugTargetScene == "Bay_Raft",
            PirateDefeated = gm.sceneName == "Bay_Treasure_Island" && GameObject.Find("Crest Get Shrine Return"),
            Working = gm.sceneName == "Bay_Fort_12" && GameObject.Find("Bay Smeebug (Working)"),
            RaftRescued = gm.sceneName == "Bay_Raft" && GameObject.Find("Complete Inspect Region"),
            SkullChunk = gm.sceneName == "Bone_15" && save.skullKingDefeated &&
                GameObject.Find("Boss Scene/Corpse/Chunk/Collectable Item Pickup"),
            CrystalTaken = room => SceneData.instance.PersistentBools.GetValueOrDefault(room, "Rock Roller_item_Rock Rollers"),
            Beckoning = asset == "Garmond Black Threaded" && GameObject.Find("Zaza Beckon NPC"),
            Learned = skill => skill switch
            {
                "雪灵披风" => save.hasDoubleJump,
                "蛛攀术" => save.hasWalljump,
                "飘泊者披风" => save.hasBrolly,
                "飞针冲刺" => save.hasHarpoonDash,
                "灵丝升腾" => save.hasSuperJump,
                "演奏" => save.hasNeedolin,
                "泅海号" => save.UnlockedBaySubmersible,
                "爪镜" => ToolItemManager.GetToolByName("Dazzle Bind")?.IsUnlocked == true,
                _ => false
            }
        };
        if (asset != QuestTrackingCatalog.Gourmand && !asset.StartsWith("Key:", System.StringComparison.Ordinal))
        {
            var q = QuestManager.GetQuest(asset);
            if (q)
            {
                foreach (var (target, amount) in q.TargetsAndCountersNotHidden)
                    if (target.Counter) p.Items[target.Counter.name] = amount;
            }
        }
        if (asset == QuestTrackingCatalog.Gourmand)
        {
            // Quest counters may credit delivered items and omit hidden targets.
            p.InventoryCount = item => save.Collectables?.GetData(item).Amount ?? 0;
            var crow = QuestManager.GetQuest("Crow Feathers");
            p.CrowStarted = crow && (crow.IsAccepted || crow.IsCompleted);
            p.CrowReady = crow && crow.GetIsReadyToTurnIn(atQuestBoard: false);
            p.ShortSaved = QuestManager.GetQuest("Save Courier Short")?.IsCompleted == true;
            p.TallSaved = QuestManager.GetQuest("Save Courier Tall")?.IsCompleted == true;
            p.Cursed = save.IsAnyCursed;
            // Belltown's SimpleQuestsShopOwner tests accepted, unfinished orders,
            // not the number of remaining hits. The custom meat item is handled by Carrying.
            foreach (var order in QuestManager.GetActiveQuests())
                if (order && order.name.StartsWith("Courier Delivery ", System.StringComparison.Ordinal))
                {
                    p.Delivering = true;
                    break;
                }
        }
        return QuestTrackingCatalog.Resolve(asset, p, guideIndex);
    }

    // The clue FSM does not save an "inspected" bit. Yield whenever any live or cross-scene vanilla trail is running.
    private static readonly AccessTools.FieldRef<TrackingTrail, IList> Fades =
        AccessTools.FieldRefAccess<TrackingTrail, IList>("runningFades");
    private static readonly AccessTools.FieldRef<TrackingTrail, bool> Refading =
        AccessTools.FieldRefAccess<TrackingTrail, bool>("refading");
    private static readonly System.Reflection.FieldInfo ActiveTrails =
        AccessTools.Field(typeof(TrackingTrail), "_activeTrails");
    private static readonly System.Reflection.FieldInfo CrossSceneFades =
        AccessTools.Field(typeof(TrackingTrail), "_crossSceneFades");
    internal static bool NativeTrailVisible()
    {
        if (CrossSceneFades?.GetValue(null) is IList cross && cross.Count > 0)
            return true;
        if (ActiveTrails?.GetValue(null) is not List<TrackingTrail> trails)
            return false;
        foreach (var trail in trails)
        {
            if (!trail || !trail.isActiveAndEnabled) continue;
            if (Refading(trail) || Fades(trail)?.Count is > 0)
                return true;
        }
        return false;
    }
}
