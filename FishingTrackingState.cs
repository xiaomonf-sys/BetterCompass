using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterCompass;

public static class FishingTrackingState
{
    private static PlayerData owner;
    private static int slot;
    public static string TrackedFishAsset { get; private set; }
    public static string TrackedRegion { get; private set; }
    public static string PendingFishAsset { get; private set; }
    public static string PreferredRegion { get; private set; }
    internal static FishingSpot PendingSpot { get; private set; }
    public static event Action<string,string> JumpRequested;

    internal static FishingJournal Journal(GameManager gm)
    {
        if (!gm || gm.playerData == null) return FishingJournal.Full;
        var pd = gm.playerData;
        const string scene = "Bay_Raft";
        return FishingJournal.ForSave(pd.scenesVisited?.Contains(scene) == true,
            SceneData.instance.PersistentBools.GetValueOrDefault(scene, "Battle Scene"),
            pd.DiscoveredLocation_Raft, gm.sceneName == scene);
    }

    public static IReadOnlyList<FishingSpot> GetTrackedSpots() => TrackedFishAsset == null
        ? Array.Empty<FishingSpot>() : Journal(GameManager.UnsafeInstance).Spots(FishingCatalog.ByAsset[TrackedFishAsset]);

    internal static bool IsTracking(string fishAsset, string region) =>
        TrackedFishAsset == fishAsset && (TrackedRegion == null || TrackedRegion == region);

    public static bool StartTrackingFish(string fishAsset, string region = null)
    {
        var gm = GameManager.UnsafeInstance;
        if (!gm || gm.playerData == null || gm.sceneName == "Menu_Title" ||
            fishAsset == null || !FishingCatalog.ByAsset.TryGetValue(fishAsset, out var fish)) return false;
        QuestTrackingState.StopTracking();
        ClearJumpRequest();
        owner = gm.playerData;
        slot = gm.profileID;
        var journal = Journal(gm);
        TrackedFishAsset = fishAsset;
        TrackedRegion = region != null && journal.Regions(fish).Contains(region) ? region : null;
        QuestMapOverlay.JumpToFishing();
        return true;
    }

    public static void StopTracking()
    {
        TrackedFishAsset = null;
        TrackedRegion = null;
        owner = null;
        ClearJumpRequest();
    }

    public static void RequestJumpToFishingTab(string fishAsset, string preferredRegion) =>
        RequestJumpToFishingTab(fishAsset, preferredRegion, null);

    internal static void RequestJumpToFishingTab(string fishAsset, string preferredRegion, FishingSpot spot)
    {
        var gm = GameManager.UnsafeInstance;
        if (!gm || gm.playerData == null || gm.sceneName == "Menu_Title" ||
            fishAsset == null || !FishingCatalog.ByAsset.TryGetValue(fishAsset, out var fish)) return;
        owner = gm.playerData;
        slot = gm.profileID;
        PendingFishAsset = fishAsset;
        var journal = Journal(gm);
        var regions = journal.Regions(fish);
        PreferredRegion = regions.Contains(preferredRegion) ? preferredRegion : regions.First();
        PendingSpot = journal.RaftClosed && spot?.Id == "260" ? null : spot;
        JumpRequested?.Invoke(fishAsset, PreferredRegion);
    }

    public static void ClearJumpRequest()
    {
        PendingFishAsset = PreferredRegion = null;
        PendingSpot = null;
    }

    internal static void Sync(GameManager gm)
    {
        if (owner == null) return;
        if (!gm || gm.sceneName == "Menu_Title" || gm.profileID != slot || owner != gm.playerData) StopTracking();
        else if (!owner.isInventoryOpen) ClearJumpRequest();
    }
}
