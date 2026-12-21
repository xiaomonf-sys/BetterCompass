using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace BetterCompass;

public sealed partial class FishInfo
{
    public Sprite Icon => FishingCatalog.GetIcon(Asset);
    public FishingAvailability Availability => FishingCatalog.EvaluateAvailability(Asset);
}

public static partial class FishingCatalog
{
    private static readonly Dictionary<string, Reelbug> References = new();
    private static Reelbug Find(string asset)
    {
        if (References.TryGetValue(asset, out var found) && found) return found;
        foreach (var bug in GlobalSettings.Reelbugs.GetAllReelbugs())
        {
            if (!bug || !bug.ShowInCollection) continue;
            var fish = bug.GetCollectibleReelbug();
            References[fish ? fish.name : bug.name] = bug;
        }
        return References.TryGetValue(asset, out found) ? found : null;
    }

    public static Sprite GetIcon(string asset)
    {
        if (asset == "Bay Kelp Psalm Cylinder")
            return CollectableItemManager.GetItemByName("R Psalm Cylinder")?.GetIcon(CollectableItem.ReadSource.Inventory);
        var item = Find(asset)?.GetCollectibleItem();
        return item is CollectableItemReelbug fish ? fish.GetCollectionIcon() :
            item ? item.GetIcon(CollectableItem.ReadSource.Shop) : null;
    }

    public static bool IsFishCaught(string fishAsset)
    {
        var pd = GameManager.UnsafeInstance?.playerData;
        return pd != null && ByAsset.ContainsKey(fishAsset) &&
            Caught(pd.ReelbugsDeposited.GetData(fishAsset).IsDeposited,
                Find(fishAsset)?.GetCollectibleReelbug()?.CollectedAmount ?? 0);
    }

    public static bool IsCatchObtained(FishingSpot spot, FishingCatch item)
    {
        var gm = GameManager.UnsafeInstance;
        if (!gm || gm.playerData == null) return false;
        if (item is FishInfo) return IsFishCaught(item.Asset);
        if (item == spot.Special)
        {
            if (SceneData.instance.PersistentBools.GetValueOrDefault(spot.Scene, spot.PersistentId)) return true;
            if (gm.sceneName == spot.Scene)
                foreach (var p in UnityEngine.Object.FindObjectsByType<PersistentBoolItem>(FindObjectsSortMode.None))
                    if (p.name == spot.PersistentId && p.GetComponent<ReelbugSource>() && p.GetCurrentValue()) return true;
            if (!spot.Pool.Extras.Contains(item.Asset)) return false;
        }
        if (item.Asset == "Bay Kelp Psalm Cylinder")
            return gm.playerData.collectedBayKelpPsalmCylinder ||
                SceneData.instance.PersistentBools.GetValueOrDefault("Bay_Cave_07", "Collectable Item Pickup Snag");
        if (item.Asset == "Boss Blue Angel") return gm.playerData.defeatedBlueAngel;
        return Find(item.Asset)?.GetCollectibleItem()?.CollectedAmount > 0 ||
            FishingHistory.Contains(gm.profileID, item.Asset);
    }

    public static FishingAvailability EvaluateAvailability(string fishAsset, FishingSpot spot = null, string region = null)
    {
        var gm = GameManager.UnsafeInstance;
        var pd = gm?.playerData;
        if (pd == null || !ByAsset.TryGetValue(fishAsset, out var fish)) return new("请先进入游戏");
        return Evaluate(fish, spot, key => key switch
        {
            "BedroomAccess" => CollectibleMapOverlay.HasBedroomAccess(pd),
            "Linecaster" => ToolItemManager.GetToolByName("Linecaster")?.IsUnlocked == true,
            "BlueAngelActive" => !pd.defeatedBlueAngel && gm.sceneName == "Bay_Cave_10" &&
                GameObject.Find("Boss Scene/Surface Water Region Control/Surface Water Region Boss") != null,
            "FestivalGame" => gm.sceneName == "Aqueduct_05_Festival" && pd.FleaGamesStarted && !pd.FleaGamesEnded,
            "InClover" => gm.sceneName?.StartsWith("Clover_", StringComparison.Ordinal) == true,
            _ when key.StartsWith("Visited:", StringComparison.Ordinal) => pd.scenesVisited.Contains(key.Substring(8)),
            _ => pd.GetBool(key)
        }, region);
    }

    // Junk has no inventory sprite. Read the same first atlas frame the lure animates.
    internal static SpriteArt CatchArt(FishingCatch item)
    {
        var sprite = GetIcon(item.Asset);
        if (sprite) return new SpriteArt(sprite);
        string clipName = Find(item.Asset)?.GetAnimationReel();
        if (string.IsNullOrEmpty(clipName)) return null;
        foreach (var lib in Resources.FindObjectsOfTypeAll<tk2dSpriteAnimation>())
        {
            var clip = lib.GetClipByName(clipName);
            if (clip?.frames is not { Length: > 0 }) continue;
            foreach (var frame in clip.frames)
            {
                if (frame == null || !frame.spriteCollection) continue;
                var collection = frame.spriteCollection.inst;
                if (!collection || collection.spriteDefinitions == null ||
                    (uint)frame.spriteId >= (uint)collection.spriteDefinitions.Length) continue;
                var d = collection.spriteDefinitions[frame.spriteId];
                if (d?.positions is not { Length: > 0 } || d.uvs?.Length != d.positions.Length ||
                    d.indices is not { Length: > 0 }) continue;
                var texture = d.materialInst ? d.materialInst.mainTexture : null;
                if (!texture && d.material) texture = d.material.mainTexture;
                if (texture)
                    return new SpriteArt(texture, Array.ConvertAll(d.positions, p => (Vector2)p), d.uvs, d.indices);
            }
        }
        return null;
    }
}

// No native per-junk journal. Observe the lure's successful CATCH, never the random draw.
internal static class FishingHistory
{
    internal static ConfigFile Config;
    private static ConfigEntry<string> entry;
    private static int profile;
    private static readonly HashSet<string> Seen = new();

    // Inspect the actual target before synchronous dispatch changes its state.
    // GetReelbugData runs on BOTH the lure and the spawned enemy, before success.
    private static void OnSend(SendEventByName __instance)
    {
        try
        {
            if (!FishingCatalog.IsLanding(__instance.State?.Name, __instance.sendEvent?.Value)) return;
            var target = __instance.eventTarget.gameObject.GameObject.Value;
            var gm = GameManager.UnsafeInstance;
            if (!target || !gm || gm.playerData == null) return;
            foreach (var lure in target.GetComponents<PlayMakerFSM>())
            {
                if (!lure.isActiveAndEnabled || lure.FsmName != "Control") continue;
                var vars = lure.FsmVariables;
                if (vars.FindFsmObject("Reelbug Reference")?.Value is not Reelbug bug || !bug) continue;
                Record(gm.profileID, lure.ActiveStateName,
                    vars.FindFsmBool("Reelbug Hooked")?.Value == true, bug.name);
                return;
            }
        }
        catch (Exception ex) { Debug.LogException(ex); }
    }

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(SendEventByName), "OnEnter"),
            prefix: new HarmonyMethod(typeof(FishingHistory), nameof(OnSend)));
        harmony.Patch(AccessTools.Method(typeof(GameManager), "StartNewGame"),
            postfix: new HarmonyMethod(typeof(FishingHistory), nameof(NewGame)));
    }

    private static void NewGame(GameManager __instance)
    {
        Reset();
        Config.Bind("FishingHistory", "Slot" + __instance.profileID, "", "本存档成功收线的非图鉴渔获").Value = "";
    }

    internal static void Reset() { entry = null; Seen.Clear(); }

    private static void Record(int slot, string state, bool hooked, string asset)
    {
        if (FishingCatalog.RecordLanding(ForSlot(slot), state, hooked, asset))
            entry.Value = string.Join("|", Seen);
    }

    internal static bool Contains(int slot, string asset) => ForSlot(slot).Contains(asset);

    private static HashSet<string> ForSlot(int slot)
    {
        if (entry == null || profile != slot)
        {
            profile = slot;
            entry = Config.Bind("FishingHistory", "Slot" + profile, "", "本存档成功收线的非图鉴渔获");
            Seen.Clear();
            Seen.UnionWith(entry.Value.Split(new[]{'|'}, StringSplitOptions.RemoveEmptyEntries));
        }
        return Seen;
    }
}
