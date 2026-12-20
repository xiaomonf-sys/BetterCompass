#nullable enable
using System;

namespace BetterCompass;

// The detached return-island diagram has no GameMapScene, but is not mainland.
internal readonly struct MapScope
{
    internal const string ReturnScene = "Bay_Treasure_Island";
    private readonly GameMapIsolatedSceneGroup? group;
    internal readonly bool ReturnIsland;
    internal const string SpaScene = "Room_Caravan_Spa";
    private readonly bool spa;
    private readonly bool unavailable;

    internal MapScope(GameMapIsolatedSceneGroup? group, bool returnIsland, bool unavailable = false, bool spa = false)
    {
        this.group = group;
        ReturnIsland = returnIsland;
        this.unavailable = unavailable;
        this.spa = spa;
    }

    internal bool Contains(GameMapIsolatedSceneGroup? owner, bool detached = false) =>
        !unavailable && ReturnIsland == detached && (detached || owner == group);

    internal bool SameMap(MapScope other) => spa == other.spa && !other.unavailable && Contains(other.group, other.ReturnIsland);

    internal bool IncludesWater(GameMapIsolatedSceneGroup? owner, FishingSpot spot) =>
        !unavailable && (spa || spot.Scene == SpaScene
            ? spa && spot.Scene == SpaScene
            : Contains(owner, spot.Id == "258") && (owner != null || IslandGroup(spot.Scene) == null));

    // A missing group must never turn an island room into a mainland room.
    internal static string? IslandGroup(string scene)
    {
        if (!scene.StartsWith("Bay_", StringComparison.Ordinal)) return null;
        if (scene.StartsWith("Bay_Cave_", StringComparison.Ordinal)) return "Kelp_Forest";
        if (scene.StartsWith("Bay_Fort_", StringComparison.Ordinal)) return "Bay_Fort";
        if (scene.StartsWith("Bay_Ship_", StringComparison.Ordinal)) return "Galleon";
        if (scene.StartsWith("Bay_Mansion", StringComparison.Ordinal)) return "Bay_Mansion";
        if (!scene.StartsWith("Bay_Island", StringComparison.Ordinal)) return null;
        if (scene.StartsWith("Bay_Island_Twins", StringComparison.Ordinal)) return "Bay_Island_Twins";
        if (scene.StartsWith("Bay_Island_Clam", StringComparison.Ordinal)) return "Bay_Island_Clam";
        if (scene.StartsWith("Bay_Island_Pillars", StringComparison.Ordinal)) return "Bay_Island_Pillars";
        if (scene.StartsWith("Bay_Island_Test", StringComparison.Ordinal)) return "Bay_Island_Test";
        if (scene.StartsWith("Bay_Island_Tavern", StringComparison.Ordinal)) return "Bay_Island_Tavern";
        return "Bay_Island";
    }
}
