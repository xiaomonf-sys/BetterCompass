#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterCompass;

public class FishingCatch
{
    public readonly string Name, Asset;
    internal FishingCatch(string name, string asset) => (Name, Asset) = (name, asset);
}

public sealed partial class FishInfo : FishingCatch
{
    internal FishInfo(string name, string asset) : base(name, asset) { }
    public IReadOnlyList<FishingSpot> Spots { get; internal set; }
    public IReadOnlyList<string> Regions { get; internal set; }
    public IReadOnlyList<string> Lures { get; internal set; }
}

internal sealed class CatchPool
{
    internal readonly Dictionary<string,string> Lures = new();
    internal readonly string[] Extras;
    internal CatchPool(string basic, string lava, string blue, string others)
    {
        void Add(string names, string lure)
        {
            if (names.Length > 0)
                foreach (string name in names.Split('|')) Lures.Add(name, lure);
        }
        Add(basic, "普通饵");
        Add(lava, "熔岩饵");
        Add(blue, "蓝血饵");
        Extras = others.Split(new[]{'|'}, StringSplitOptions.RemoveEmptyEntries);
    }
}

public sealed class FishingSpot
{
    public readonly string Id, Region, Scene, PersistentId;
    public readonly float Width, Height, Left, Right, Y;
    public readonly int Threshold;
    public FishingCatch Special { get; internal set; }
    public IReadOnlyList<FishingCatch> Catches { get; internal set; }
    internal readonly CatchPool Pool;
    internal readonly string SpecialAsset;
    internal FishingSpot(string id, string region, string scene, float width, float height,
        float left, float right, float y, CatchPool pool, string special = null, string key = null, int threshold = 0)
    {
        (Id, Region, Scene, Width, Height) = (id, region, scene, width, height);
        (Left, Right, Y, Pool) = (left, right, y, pool);
        (SpecialAsset, PersistentId, Threshold) = (special, key, threshold);
    }
    internal (int Columns, int Rows) PopupGrid()
    {
        int count = Catches.Count;
        int columns = Math.Min(count, count > 8 ? 5 : 4);
        return (columns, (count + columns - 1) / columns);
    }

    public string LureFor(FishInfo fish) => Pool.Lures[fish.Name];
}

public readonly struct FishingAvailability
{
    public readonly string Condition;
    public bool IsLocked => !string.IsNullOrEmpty(Condition);
    internal FishingAvailability(string condition) => Condition = condition;
}

public static partial class FishingCatalog
{
    public static IReadOnlyList<FishingSpot> Spots => Waters;
    public static IReadOnlyList<FishInfo> Fish => Species;
    public static readonly IReadOnlyDictionary<string,FishInfo> ByAsset;
    public static readonly IReadOnlyDictionary<string,FishInfo[]> ByRegion;

    private static readonly Dictionary<string,FishingCatch> OtherByAsset;

    // Empty reels also send CATCH. Cancellation can reach the lure's Catch state
    // without sending CATCH from the linecaster at all.
    internal static bool IsLanding(string state, string message) =>
        state == "Linecaster Catch Small" && message == "CATCH";

    internal static bool RecordLanding(HashSet<string> seen, string lureState, bool hooked, string asset) =>
        hooked && lureState == "Reeling" && asset != null && OtherByAsset.ContainsKey(asset) && seen.Add(asset);

    static FishingCatalog()
    {
        ByAsset = Species.ToDictionary(f => f.Asset);
        var names = Species.ToDictionary(f => f.Name);
        OtherByAsset = Other.ToDictionary(c => c.Asset);
        foreach (var spot in Waters)
        {
            var list = spot.Pool.Lures.Keys.Select(n => (FishingCatch)names[n])
                .Concat(spot.Pool.Extras.Select(a => OtherByAsset[a])).ToList();
            if (spot.SpecialAsset != null)
            {
                spot.Special = OtherByAsset[spot.SpecialAsset];
                if (!list.Contains(spot.Special)) list.Add(spot.Special);
            }
            spot.Catches = list.ToArray();
        }
        foreach (var fish in Species)
        {
            fish.Spots = Waters.Where(s => s.Pool.Lures.ContainsKey(fish.Name)).ToArray();
            fish.Regions = fish.Spots.Select(s => s.Region).Distinct().ToArray();
            fish.Lures = fish.Spots.Select(s => s.LureFor(fish)).Distinct().ToArray();
        }
        ByRegion = Species.SelectMany(f => f.Regions).Distinct()
            .ToDictionary(r => r, r => Species.Where(f => f.Regions.Contains(r)).ToArray());
    }

    internal static float DistanceSquared(float x, float y, float width)
    {
        x = Math.Max(0,Math.Abs(x)-width*.5f);
        return x*x+y*y;
    }

    internal static bool Caught(bool deposited, int amount) => deposited || amount > 0;

    internal static IReadOnlyList<string> LuresForRegion(FishInfo fish, string region) =>
        string.IsNullOrEmpty(region) ? fish.Lures
        : fish.Spots.Where(s => s.Region == region).Select(s => s.LureFor(fish)).Distinct().ToArray();

    // A species is available if any route in the requested scope works.
    internal static FishingAvailability Evaluate(FishInfo fish, FishingSpot spot, Func<string,bool> flag, string region = null)
    {
        if (!flag("Linecaster")) return new("在盐沫庄园接取「捕捞者仪式」，领取投线器和基础饵具");
        string first = null;
        foreach (var s in fish.Spots)
        {
            if (spot != null ? s != spot : region != null && s.Region != region) continue;
            string reason = Requirement(s, s.LureFor(fish), flag);
            if (reason == null) return new("");
            first ??= reason;
        }
        return new(first ?? "请换一处水域");
    }

    private static string Requirement(FishingSpot s, string lure, Func<string,bool> has)
    {
        if (lure == "熔岩饵" && !has("hasLavaLure")) return "捕获并交付22种水生虫后领取熔岩饵";
        if (lure == "蓝血饵" && !has("HasLocketLure")) return has("BedroomAccess")
            ? "已领取卧室钥匙，去盐沫庄园宅邸上层闸门后取蓝血饵"
            : "捕获并交付36种水生虫领取卧室钥匙，再去盐沫庄园宅邸上层闸门后取蓝血饵";
        if (s.Id == "190" && !has("defeatedPhantom")) return "击败幽影";
        if (s.Id == "258" && !has("upgradedSeafarerCrest")) return "进化远航者纹章后返回孵育崖";
        if (s.Id == "260" && !has("DiscoveredLocation_Raft")) return "解锁木筏航线";
        if (s.Id == "043" && has("BlueAngelActive")) return "击败生质迪娅";
        if (s.Id == "211" && has("FestivalGame")) return "结束跳蚤节小游戏";
        if (s.Region == "翠庭" && !has("InClover"))
            return has("CollectedHeartClover") ? "改去忆廊的水池" : "进入翠庭回忆";
        if (s.Region == "深渊" && !has("blackThreadWorld")) return "进入第三幕";
        if (has("Visited:" + s.Scene)) return null;
        return s.Region switch
        {
            "溺亡海渊" when !has("UnlockedBaySubmersible") => "解锁泅海号",
            "尖滩礁" when !has("DiscoveredLocation_Reef") => "解锁尖滩礁航线",
            "加莫加" when !has("DiscoveredLocation_Blue") => "解锁加莫加航线",
            "大石柱群" when !has("DiscoveredLocation_Pillars") => "解锁大石柱群航线",
            "劫掠者堡垒" when !has("DiscoveredLocation_Fort") => "解锁劫掠者堡垒航线",
            "雪灵山" when !has("hasHarpoonDash") => "学会飞针冲刺",
            "忆廊" when !has("hasDoubleJump") => "获得雪灵披风",
            _ => null
        };
    }
}
