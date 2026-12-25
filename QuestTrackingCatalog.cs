#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterCompass;

public enum QuestMarkerKind { Point, Zone, Native }

public readonly struct QuestLocation
{
    public readonly string Scene;
    public readonly float X, Y, Width, Height;
    internal QuestLocation(string scene, float x, float y, float width, float height)
        => (Scene, X, Y, Width, Height) = (scene, x, y, width, height);
}

public sealed class QuestResolvedTarget
{
    public readonly QuestLocation Location;
    public readonly IReadOnlyList<QuestLocation> Candidates;
    public readonly QuestMarkerKind Kind;
    public readonly string Stage;
    public readonly IReadOnlyList<string> RequiredAbilities, MissingAbilities;
    internal QuestResolvedTarget(string nativeAsset)
    {
        Kind = QuestMarkerKind.Native;
        Stage = nativeAsset;
        Candidates = Array.Empty<QuestLocation>();
        RequiredAbilities = MissingAbilities = Array.Empty<string>();
    }

    internal QuestResolvedTarget(QuestLocation location, string stage, QuestMarkerKind kind,
        Func<string, bool> learned, params string[] abilities)
        : this(new[] { location }, stage, kind, learned, abilities) { }

    internal QuestResolvedTarget(QuestLocation[] candidates, string stage, QuestMarkerKind kind,
        Func<string, bool> learned, params string[] abilities)
    {
        Location = candidates[0];
        Candidates = Array.AsReadOnly(candidates);
        Stage = stage;
        Kind = kind;
        RequiredAbilities = Array.AsReadOnly(abilities);
        MissingAbilities = Array.AsReadOnly(Array.FindAll(abilities, a => !learned(a)));
    }
}

public sealed class FeastRequirement
{
    public readonly string Name, Tools, Method;
    public readonly int Required, Collected;
    public readonly (int Small, int Regular, int Large) Drops;
    public bool Complete => Collected >= Required;

    internal FeastRequirement(string name, int required, int collected, string tools,
        string method, (int, int, int) drops)
        => (Name, Required, Collected, Tools, Method, Drops) = (name, required, collected, tools, method, drops);
}

public sealed class QuestTrackingInfo
{
    public readonly string Title, Asset;
    public readonly QuestResolvedTarget? Target;
    public readonly IReadOnlyList<FeastRequirement> Details;
    public readonly string Instructions;
    internal bool SeaGuide => Asset == QuestTrackingCatalog.SeaQuest;
    internal bool GourmandGuide => Asset == QuestTrackingCatalog.Gourmand;
    internal IngredientRow[] Ingredients { get; set; } = Array.Empty<IngredientRow>();
    public bool DetailsOnly => Details.Count != 0 || ((SeaGuide || GourmandGuide) && Target == null);
    internal int GuideIndex { get; set; } = -1;
    internal QuestTrackingInfo(string title, string asset, QuestResolvedTarget? target,
        string instructions = "", params FeastRequirement[] details)
        => (Title, Asset, Target, Instructions, Details) = (title, asset, target, instructions, Array.AsReadOnly(details));
}

// A snapshot of the active asset's effective counters, not lifetime pickup totals.
internal sealed class QuestProgress
{
    internal string Scene = "", Island = "";
    internal Func<string, bool> Flag = _ => false, Learned = _ => false;
    internal Func<string, int> Number = _ => 0;
    internal readonly Dictionary<string, int> Items = new();
    internal int Count(string key) => Items.TryGetValue(key, out int n) ? n : 0;
    internal Func<string, int>? InventoryCount;
    internal bool CrowStarted, CrowReady, ShortSaved, TallSaved, Cursed, Delivering;
    internal bool SailingToRaft, Beckoning, PirateDefeated, RaftRescued, Working, SkullChunk;
    internal Func<string,bool> CrystalTaken = _ => true;
}

internal sealed class QuestFamily
{
    internal readonly string Title;
    internal readonly string[] Assets;
    internal bool Native { get; set; }
    internal QuestFamily(string title, params string[] assets) => (Title, Assets) = (title, assets);
    internal string? Active(Func<string, bool> active) => Array.FindLast(Assets, a => active(a));
}

internal readonly struct IngredientRow
{
    internal readonly string Item, Name, Hint;
    internal readonly bool Delivered, Carrying, Available;
    internal readonly QuestLocation Location;
    internal bool Silhouette => !Delivered && !Carrying;
    internal string Status => Delivered ? "已交付" : Carrying ? "已持有" : "";

    internal IngredientRow(QuestProgress p, string item, string name, string given, bool ready,
        QuestLocation source, string hint)
    {
        Item = item;
        Name = name;
        Delivered = p.Flag(given);
        Carrying = !Delivered && (p.InventoryCount?.Invoke(item) ?? p.Count(item)) > 0;
        Available = !Delivered && (Carrying || ready);
        Location = Carrying ? new("Song_09b",109.64f,132.79f,165,146) : source;
        Hint = Delivered ? "已交给梅尔格温" : Carrying ? "送回圣咏殿餐厅交给梅尔格温" : hint;
    }
}

internal static class QuestTrackingCatalog
{
    internal const string Gourmand = "Great Gourmand";
    internal const int IngredientCount = 5;

    private static IngredientRow[] Ingredients(QuestProgress p)
    {
        bool paid = p.Flag("HalfwayNectarPaid");
        bool liberated = p.Flag("spinnerDefeated");
        bool chef = p.Flag("defeatedRoachkeeperChef");
        bool saved = p.ShortSaved && p.TallSaved;
        return new IngredientRow[]
        {
            new(p, "Mossberry Stew", "苔莓浓汤", "GourmandGivenStew", true,
                new("Mosstown_02c",45.71f,5.67f,55,16), "无前置 · 苔栖乡找苔藓德鲁伊领取"),
            new(p, "Vintage Nectar", "陈年蜜露", "GourmandGivenNectar",
                paid || (liberated && p.CrowStarted && !p.CrowReady && !p.Cursed),
                paid ? new("Ant_08",44.85f,24.93f,85,90) : new("Halfway_01",31.29f,6.02f,56,32),
                paid ? "已付款 · 下中途酒馆地窖击退伏兵" :
                p.Cursed ? "先解除受诅咒的纹章，再找克雷吉" :
                !liberated || !p.CrowStarted ? "解放钟心镇，在祈愿墙接《清剿鸦虫》\n找中途酒馆克雷吉推进 · 480念珠" :
                p.CrowReady ? "先找克雷吉交25张破毛皮，再买蜜露" :
                "中途酒馆找克雷吉购买 · 480念珠"),
            new(p, "Coral Ingredient", "硬壳果", "GourmandGivenCoral", p.Learned("飞针冲刺"),
                new("Coral_41",7.12f,36.44f,153,68), "前置：在圣堡工厂的织巢学会飞针冲刺\n前往卡拉卡沙川，建议带雪灵披风"),
            new(p, "Pickled Roach Egg", "腌淤秽蛆", "GourmandGivenEgg", chef || p.Learned("雪灵披风"),
                new("Dust_Chef",41.77f,34.36f,60,74),
                chef ? "已击败卢戈利 · 回罪途厨房拾取" : "前置：登上雪灵山顶取得雪灵披风\n在罪途厨房敲锣，击败卢戈利"),
            new(p, "Courier Supplies Gourmand", "送货员的熏肉", "GourmandGivenMeat",
                saved && !p.Cursed && !p.Delivering, new("Belltown",44.74f,21.34f,109,75),
                !saved ? "钟心镇祈愿墙依次接取并完成\n《失踪送货员》《寻虫启事》" :
                p.Cursed ? "先解除受诅咒的纹章，再找送货员" :
                p.Delivering ? "先结束当前配送，再找送货员" : "钟心镇找蒂普与皮尔领取 · 徒步送达")
        };
    }

    internal const string SeaQuest = "Bay Crest Pt2";
    internal const string Reef = "Bay_Island_Test";
    // The scene's Chime Sequence hitTargets are A, B, C, D, not left to right.
    internal static readonly (string Clue, string Count, float X, float Y)[] Bells =
    {
        ("靠近陆地的岛上", "两声", 308.84f, 64.54f),
        ("最高处的贝壳旁", "三声", 535.74f, 56.96f),
        ("尖壳筑成的巢穴", "一声", 402.17f, 36.98f),
        ("咸浪拍打的岸边", "最后一声", 737.89f, 17.55f)
    };

    internal static readonly QuestFamily[] Families =
    {
        new("纺络珍馐", "Great Gourmand"),
        new("大海的力量", "Bay Crest Pt2"),
        new("针匠秘油", "A Pinsmiths Tools"),
        new("失踪送货员", "Save Courier Short"),
        new("寻虫启事", "Save Courier Tall"),
        new("失落之海", "Courier Bay Access Pre", "Courier Bay Access", "Courier Bay Access Pt2"),
        new("重生仪式", "Wood Witch Curse"),
        new("寄生手术", "Doctor Curse Cure"),
        new("失踪商人", "Save City Merchant"),
        new("再寻商人", "Save City Merchant Bridge"),
        new("愈伤良方", "Save Sherma"),
        new("最终会面", "Song Knight"),
        new("漂流之虫", "Obtain Lightning Shield"),
        new("悲恸之海", "Bay Final Treasure Pre", "Bay Final Treasure", "Bay Final Treasure 2", "Bay Final Treasure Final"),
        new("终迹", "Shakra Final Quest"),
        new("灵丝与灵魂", "Soul Snare Pre", "Soul Snare"),
        new("针锋对决", "Pinstress Battle Pre", "Pinstress Battle"),
        new("英雄的呼唤", "Garmond Black Threaded"),
        new("苦痛巡礼", "Tormented Trobbio"),
        new("终幕狂欢", "Flea Games Pre", "Flea Games"),
        new("爆燃燧甲虫", "Rock Rollers"),
        new("暴君讨伐", "Skull King"),
        new("残暴的兽蝇", "Beastfly Hunt"),
        new("哀嚎母体", "Broodmother Hunt"),
        new("贪食者阿伯沙姆", "Giant Gull Hunt Pre", "Giant Gull Hunt"),
        new("隐秘猎手", "Ant Trapper"),
        new("纺络湾补给", "Courier Delivery Bay"),
        new("时代的终结", "Mr Mushroom"),
        new("纺络竞速冠军", "Sprintmaster Pre", "Sprintmaster Race"),
        new("育巢盛宴", "Huntress Quest"),
        new("遗孤盛宴", "Huntress Quest Runt")
    };
    internal static readonly QuestFamily[] KeyFamilies =
    {
        new("白愈钥匙", "Key:Ward Key"),
        new("医师钥匙", "Key:Ward Boss Key"),
        new("建筑师钥匙", "Key:Architect Key"),
        new("钟居钥匙", "Key:Belltown House Key"),
        new("潜钟钥匙", "Key:Dock Key"),
        new("怠惰之钥", "Key:Slab Key A"),
        new("异端之钥", "Key:Slab Key B"),
        new("叛教之钥", "Key:Slab Key C"),
        new("研究者钥匙", "Key:Bay Island Lab Key"),
        new("牢房钥匙", "Key:Fort Cell Key"),
        new("卧房钥匙", "Key:Mansion Bedroom Key")
    };
    internal static readonly Dictionary<string, QuestFamily> KeyByItem =
        KeyFamilies.ToDictionary(f => f.Assets[0].Substring(4), f => f, StringComparer.OrdinalIgnoreCase);
    internal static readonly Dictionary<string, QuestFamily> ByAsset =
        Families.Concat(KeyFamilies).SelectMany(f => f.Assets.Select(a => (a, f))).ToDictionary(pair => pair.a, pair => pair.f);

    internal static readonly Dictionary<string, QuestLocation> Entrances = new()
    {
        ["Belltown_Room_pinsmith"] = new("Belltown",82.3f,34.74f,109,75),
        ["Belltown_Room_doctor"] = new("Wisp_03",50.79f,5.92f,179,47),
        ["Room_Witch"] = new("Shellwood_Witch",17.63f,6.81f,50,30),
        ["Dust_Shack"] = new("Dust_04",85.43f,69.83f,110,90),
        ["Ward_09"] = new("Ward_03",119.59f,31.79f,240,52),
        ["Slab_16b"] = new("Slab_16",28.55f,18.79f,100,80),
        ["Room_Pinstress"] = new("Coral_34",125,26,222,83),
        ["Belltown_basement_03"] = new("Belltown_basement",81,92,95,135),
        ["Shadow_Bilehaven_Room"] = new("Shadow_18",33.31f,14.72f,117,45),
        ["Weave_14"] = new("Weave_11",96,32.5f,130,32),
        ["Bay_Island_Tavern_Interior"] = new("Bay_Island_Tavern",289.2f,11.49f,600,150),
        ["Sprintmaster_Cave"] = new("Bone_East_18b",312.14f,91.06f,327,108)
    };

    private static readonly QuestLocation[] Mushrooms =
    {
        new("Tut_03",57.457f,18.31f,126,35), new("Bonetown",297.584f,25.347f,315,90),
        new("Bone_East_14b",245.99f,21.42f,309,75), new("Greymoor_06",10.98f,188.334f,40,207),
        new("Slab_10c",6.74f,13.36f,42,65), new("Peak_08b",284.789f,103.4f,336,138),
        new("Cradle_Destroyed_Challenge_01",27.27f,524.307f,45,560)
    };

    internal static QuestTrackingInfo? Resolve(string asset, QuestProgress p, int guideIndex = -1)
    {
        if (!ByAsset.TryGetValue(asset, out var family)) return null;
        if (asset == Gourmand)
        {
            var rows = Ingredients(p);
            if (guideIndex == -1)
                return new QuestTrackingInfo(family.Title, asset, null,
                    rows.All(r => r.Delivered) && !p.Flag("GotGourmandReward") ? "圣咏殿餐厅找梅尔格温领取苍白油" : "")
                    { Ingredients = rows };
            if ((uint)guideIndex >= rows.Length || !rows[guideIndex].Available) return null;
            var row = rows[guideIndex];
            return new QuestTrackingInfo(family.Title, asset,
                new QuestResolvedTarget(row.Location, row.Carrying ? "梅尔格温" : row.Name, QuestMarkerKind.Point, p.Learned))
                { GuideIndex = guideIndex };
        }
        if (asset == SeaQuest)
        {
            if (guideIndex == -1) return new(family.Title, asset, null);
            if ((uint)guideIndex >= Bells.Length || p.Island != Reef) return null;
            var bell = Bells[guideIndex];
            var point = new QuestLocation(Reef, bell.X, bell.Y, 1024, 150);
            return new QuestTrackingInfo(family.Title, asset,
                new QuestResolvedTarget(point, bell.Clue, QuestMarkerKind.Point, p.Learned)) { GuideIndex = guideIndex };
        }
        if (asset is "Huntress Quest" or "Huntress Quest Runt")
        {
            string recipient = asset == "Huntress Quest" ? "女猎手" : "幼兽";
            return new(family.Title, asset, null,
                $"用对应工具打出最后一击，每只敌人只掉一种内脏。掉落数按小型、普通、大型排列。工具可在长椅补充。收齐后交给腐殖渠的{recipient}。",
                new("烤焦",15,p.Count("Enemy Morsel Seared"),"爆燃囊、燧石板、灵火提灯、电枢球、伏特丝",
                    "在髓骨洞窟聚拢颅潜虫，用爆炸或附火攻击收尾。普通体型需15只。",(1,1,2)),
                new("切碎",35,p.Count("Enemy Morsel Shredded"),"机轮刃、锯齿环、螺切刃、掘洞钻",
                    "在髓骨洞窟沿地面放出机轮刃，击杀颅潜虫或颅蛮虫。普通体型需12只。",(2,3,4)),
                new("穿透",10,p.Count("Enemy Morsel Speared"),"长针、蜇刺碎片、储液针管",
                    "在灰沼打伤飞蚀螨，再用长针击杀，普通投针无效。普通体型需10只。",(1,1,2)));
        }
        var target = Next(asset, p);
        return target == null ? null : new(family.Title, asset, target);
    }

    private const string Rise = "灵丝升腾", Jump = "雪灵披风", Sub = "泅海号";
    private static QuestResolvedTarget? Next(string asset, QuestProgress p)
    {
        var flag = p.Flag;
        string here = p.Scene;
        bool Has(string item) => p.Count(item) > 0;
        QuestResolvedTarget Point(string label, string room, float x, float y, int w, int h, params string[] skills)
            => new(new QuestLocation(room,x,y,w,h), label, QuestMarkerKind.Point, p.Learned, skills);
        QuestResolvedTarget Clues(QuestLocation[] list, params string[] skills)
            => new(list, "寻找线索", QuestMarkerKind.Point, p.Learned, skills);
        QuestResolvedTarget Zone(string room, float x, float y, int w, int h, params string[] skills)
            => new(new QuestLocation(room,x,y,w,h), "寻找线索", QuestMarkerKind.Point, p.Learned, skills);
        QuestResolvedTarget Desk() => Point("送货台","Belltown",44.736f,21.337f,109,75);
        QuestResolvedTarget Keeper() => Point("看守者","Song_Enclave",59.92f,7.64f,120,33);
        QuestResolvedTarget BoneWall() => Point("骸底镇祈愿墙","Bonetown",287.351f,9.783f,315,90);
        QuestResolvedTarget BellWall() => Point("钟心镇祈愿墙","Belltown",50.71f,8.44f,109,75);
        QuestResolvedTarget Host() => flag("FleaGamesStarted") ? Games("穆什卡",153.692f,11.407f)
            : Games("穆什卡",123.043f,9.848f);
        QuestResolvedTarget Games(string label, float x, float y) => Point(label,"Aqueduct_05",x,y,332,100,Rise);

        switch (asset)
        {
            case "A Pinsmiths Tools":
                return Has("Pale_Oil") ? Point("交给普林尼","Belltown_Room_pinsmith",25.81f,8.36f,55,26)
                    : Point("拾取苍白油","Library_03",8.18f,41.53f,117,64);
            case "Save Courier Short":
                if (here == "Aspid_01") return Point("救出蒂普","Aspid_01",27.02f,112.16f,80,273);
                return Clues(new QuestLocation[]
                {
                    new("Shellwood_02",55.93f,34.62f,80,102),
                    new("Shellwood_04b",38.27f,7.52f,230,26),
                    new("Shellwood_08c",26.24f,3.81f,42,24),
                    new("Shellwood_16",55.01f,9.59f,85,25),
                    new("Shellgrave",103.59f,3.60f,138,22),
                    new("Aspid_01",66.11f,187.34f,80,273),
                });
            case "Save Courier Tall":
                if (here == "Dust_04") return Point("救出皮尔",here,21.46f,69.48f,110,90);
                return Clues(new QuestLocation[]
                {
                    new("Greymoor_03",35.44f,13.56f,120,140),
                    new("Greymoor_03",31.27f,123.43f,120,140),
                    new("Greymoor_05",15.74f,11.63f,110,75),
                    new("Greymoor_05",99.74f,41.65f,110,75),
                    new("Greymoor_07",52.71f,2.49f,75,100),
                    new("Dust_01",98.27f,14.70f,155,27),
                    new("Dust_02",52.71f,2.49f,40,130),
                    new("Dust_04",34.36f,24.61f,110,90),
                });
            case "Courier Bay Access Pre":
            case "Courier Bay Access Pt2": return Desk();
            case "Courier Bay Access":
                if (flag("bayIntroSequenceCompleted")) return Desk();
                if (here == "Bay_02") return Point("教堂",here,206.06f,168.27f,330,185);
                return here == "Bay_05" ? Point("破墙往下走",here,65.29f,29.89f,130,148)
                    : Point("打通通道","Aqueduct_05",329.71f,17.13f,332,100);
            case "Wood Witch Curse": return Point("灰根","Room_Witch",16.78f,8.36f,33,19);
            case "Doctor Curse Cure":
                if (Has("Extractor Machine Pins")) return here == "Belltown_Room_doctor"
                    ? Point("雅纳碧",here,25.87f,10.321f,55,26) : Point("诊所入口","Wisp_03",50.79f,6.322f,179,47);
                return flag("blackThreadWorld") ? Point("拾取钢棘","Dust_Shack",25.136f,6.331f,38,30)
                    : Point("购买钢棘","Dust_Shack",22.62f,6.262f,38,30);
            case "Save City Merchant":
                if (here == "Song_07" || flag("cityMerchantSaved")) return Point("朱比拉娜","Song_07",43.815f,5.911f,80,24);
                return Clues(new QuestLocation[]
                {
                    new("Song_27",117.49f,14.70f,215,25),
                    new("Song_27",189.97f,3.62f,215,25),
                    new("Song_05",36.26f,62.65f,50,118),
                    new("Song_05",8.43f,103.61f,50,118),
                    new("Song_20",9.07f,94.62f,50,165),
                });
            case "Save City Merchant Bridge":
                if (here == "Arborium_11") return Point("在桥上救人",here,129.82f,12.19f,222,61,Jump);
                return Clues(new QuestLocation[]
                {
                    new("Arborium_01",18.03f,17.93f,29,151),
                    new("Arborium_02",61.26f,7.60f,132,29),
                    new("Arborium_03",5.36f,67.17f,29,110),
                    new("Arborium_11",8.66f,11.27f,222,61),
                }, Jump);
            case "Save Sherma":
                if (here == "Ward_09") return Point("救出谢尔玛",here,60.68f,5.33f,150,18);
                if (here == "Ward_03") return Point("救援入口",here,119.59f,31.79f,240,52);
                return Clues(new QuestLocation[]
                {
                    new("Ward_01",61.44f,20.17f,75,111),
                    new("Ward_03",80.68f,14.24f,240,52),
                });
            case "Song Knight":
                if (here == "Hang_07" || flag("encounteredSongChevalierBoss"))
                    return Point("次席戍卫","Hang_07",81.98f,7.96f,148,28,"飞针冲刺");
                return Clues(new QuestLocation[]
                {
                    new("Hang_07",33.65f,5.43f,148,28),
                    new("Hang_06",79.11f,11.50f,86,30),
                    new("Cog_Dancers",9.70f,7.36f,80,45),
                    new("Song_25",227.11f,5.00f,252,28),
                }, "飞针冲刺");
            case "Obtain Lightning Shield":
                if (p.RaftRescued) return Point("与捕捞者交谈","Bay_Raft",367.87f,9.14f,600,140);
                return here == "Bay_Raft" || p.SailingToRaft ? Point("救出捕捞者","Bay_Raft",370.69f,9.14f,600,140)
                    : Point("搭乘船虫","Bay_01",149.72f,11.88f,300,105);
            case "Bay Final Treasure":
                if (!Has("Bay Wayfinder Stone")) return flag("defeatedKelpPirateCrew")
                    ? Point("取回磁石","Bay_Cave_11",170.37f,51.79f,190,70,Sub)
                    : Point(flag("encounteredKelpPirateCrew") ? "击败海盗" : "调查海盗","Bay_Cave_11",177.13f,53.36f,190,70,Sub);
                goto case "Bay Final Treasure 2";
            case "Bay Final Treasure Pre":
            case "Bay Final Treasure 2": return Point("米戈","Bay_Fort_12",p.Working ? 52.71f : 47.3f,54.82f,66,105,Sub);
            case "Bay Final Treasure Final":
                return here != "Bay_Treasure_Island" ? Point("潜航前往孵育崖","Bay_01",46.28f,7.69f,300,105,Sub)
                    : p.PirateDefeated ? Point("孵育崖祭坛",here,300.126f,57.845f,600,200)
                    : Point("孵育崖海盗",here,295,57.78f,600,200);
            case "Shakra Final Quest":
                if (here == "Shadow_24" || flag("mapperMasterAfterConvo"))
                    return Point("为沙克拉演奏","Shadow_24",273.227f,14.796f,296,34,Jump,"演奏");
                return Clues(new QuestLocation[]
                {
                    new("Shadow_01",30.20f,11.22f,87,177),
                    new("Shadow_02",8.34f,22.74f,70,207),
                    new("Shadow_02",26.77f,130.72f,70,207),
                    new("Shadow_04",41.24f,5.83f,78,89),
                    new("Shadow_04b",71.76f,65.79f,185,74),
                    new("Shadow_10",58.90f,16.74f,210,70),
                    new("Shadow_19",7.56f,8.70f,80,96),
                    new("Shadow_19",8.61f,59.73f,80,96),
                    new("Shadow_26",7.03f,5.08f,29,113),
                }, Jump, "演奏");
            case "Soul Snare Pre": return Keeper();
            case "Soul Snare":
                if (!Has("Snare Soul Churchkeeper")) return Point("侍女之魂","Bonetown",71.979f,8.31f,315,90);
                if (!Has("Snare Soul Bell Hermit")) return Point("隐者之魂","Belltown_basement_03",94.69f,103.89f,150,150);
                if (!Has("Snare Soul Swamp Bug")) return flag("DefeatedSwampShaman")
                    ? Point("追寻者之魂","Shadow_Bilehaven_Room",26.112f,6.517f,40,20)
                    : Point("战场入口","Shadow_18",44.71f,9.47f,117,45,Jump);
                return Has("Silk Snare") ? Keeper() : Point("陷阱设置器","Weave_14",66.53f,6.716f,76,19,Jump);
            case "Pinstress Battle Pre": return Point("接受挑战","Room_Pinstress",25.748f,8.574f,50,26,Rise);
            case "Pinstress Battle": return Point("与针姬对决","Peak_07",38.05f,90.49f,115,150,Rise);
            case "Garmond Black Threaded":
                if (flag("garmondBlackThreadDefeated") || here == "Coral_33" && !p.Beckoning)
                    return Point("失心加蒙德","Coral_33",23.74f,61.99f,58,74);
                if (here == "Coral_33" || here == "Coral_35" && !p.Beckoning)
                    return Point("跟随扎扎","Coral_33",52.8f,63.27f,58,74);
                return here == "Coral_35" || here == "Bellway_08" && !p.Beckoning
                    ? Point("跟随扎扎","Coral_35",22.48f,26.2f,29,153) : Point("回应求救","Bellway_08",70.86f,13.09f,150,33);
            case "Tormented Trobbio": return Point("痛苦的特罗比奥","Library_13",77.06f,16.3f,124,56,Rise,"爪镜");
            case "Flea Games Pre": return Host();
            case "Flea Games":
                if (flag("FleaGamesEnded")) return null;
                if (p.Number("fleaGames_juggling_highscore") <= 30) return Games("跳蚤耍耍",156.01f,11.452f);
                if (p.Number("fleaGames_dodging_highscore") <= 65) return Games("跳蚤溜溜",179.14f,9.02f);
                return p.Number("fleaGames_bouncing_highscore") <= 42 ? Games("跳蚤蹦蹦",200.91f,7.54f) : Host();
            case "Rock Rollers":
                if (p.Count("Rock Roller Item") >= 3) return BoneWall();
                bool first = !flag("rockRollerDefeated_bone01"), middle = !flag("rockRollerDefeated_bone06");
                bool last = !flag("rockRollerDefeated_bone07"), open = flag("bone03_openedTrapdoorForRockRoller");
                // PersistentEnemyItemDrop stores a second bit for the pickup. Use its
                // startedDeadSpawnPoint for a return visit, not the enemy's spawn.
                if (!first && !p.CrystalTaken("Bone_01")) return Point("拾取燧晶","Bone_01",73.589f,73.224f,130,91);
                if (!middle && !p.CrystalTaken("Bone_04") && !p.CrystalTaken("Bone_06"))
                    return open ? Point("拾取燧晶","Bone_06",78.87f,34.92f,112,50)
                        : Point("拾取燧晶","Bone_04",166.219f,15.712f,233,31);
                if (!last && !p.CrystalTaken("Bone_07")) return Point("拾取燧晶","Bone_07",66.05f,23.98f,92,74);
                if (last && here == "Bone_07") return Zone(here,82.11f,3.38f,92,74);
                if (middle && !open && here == "Bone_04") return Zone(here,165.86f,22.31f,233,31);
                if (first && !(middle && here == (open ? "Bone_06" : "Bone_03"))) return Zone("Bone_01",79.8f,24.201f,130,91);
                if (middle) return open ? Zone("Bone_06",13.98f,10.34f,112,50) : Zone("Bone_03",33.4f,59.32f,60,138);
                if (last) return Zone("Bone_07",82.11f,3.38f,92,74);
                return null;
            case "Skull King":
                if (Has("Skull King Fragment")) return BoneWall();
                if (p.SkullChunk) return Point("王冠碎片","Bone_15",66.35f,13.632f,113,29);
                return flag("skullKingDefeated") ? Point("王冠碎片","Bone_15",98.58f,13.64f,113,29)
                    : Point("颅骨暴君","Bone_15",99.57f,15.64f,113,29,"蛛攀术");
            case "Beastfly Hunt":
                if (Has("Beastfly Remains")) return BellWall();
                if (flag("defeatedBoneFlyerGiantGolemScene")) return Point("兽角碎片","Bone_East_08",81.445f,6.349f,150,50);
                if (here == "Bone_East_08") return Point("残暴的兽蝇",here,83.878f,17.483f,150,50);
                return Clues(new QuestLocation[]
                {
                    new("Bone_East_11",33.14f,14.66f,40,278),
                    new("Bone_East_02b",198.03f,22.85f,330,35),
                    new("Bone_East_02b",280.23f,16.73f,330,35),
                    new("Bone_East_07",6.11f,7.67f,40,190),
                    new("Bone_East_07",9.01f,175.67f,40,190),
                    new("Bone_East_08",19.13f,8.85f,150,50),
                    new("Bone_East_16",35.55f,4.80f,57,30),
                    new("Bone_East_17",11.88f,62.68f,115,107),
                    new("Bone_East_17",84.88f,80.68f,115,107),
                    new("Bone_East_17b",27.49f,10.64f,115,64),
                    new("Bone_East_17b",48.58f,44.83f,115,64),
                });
            case "Broodmother Hunt":
                if (Has("Broodmother Remains")) return Point("圣歌盟地祈愿墙","Song_Enclave",73.51f,9.11f,120,33);
                bool dead = flag("defeatedBroodMother");
                if (dead || here == "Slab_16b") return Point(dead ? "育母之眼" : "育母","Slab_16b",61.567f,4.677f,80,32);
                return Clues(new QuestLocation[]
                {
                    new("Slab_03",8.054f,112.06f,29,285),
                    new("Slab_03",13.34f,193.36f,29,285),
                    new("Slab_16",92.77f,18.16f,100,80),
                });
            case "Giant Gull Hunt Pre":
                if (flag("bayHugeGullAttackingTavern") && !flag("bayHugeGullChasedFromTavern"))
                    return Point("赶走巨鸟","Bay_Island_Tavern",283.76f,31.59f,600,150,Sub);
                goto case "Giant Gull Hunt";
            case "Giant Gull Hunt":
                if (asset == "Giant Gull Hunt Pre" || Has("Giant Gull Remains"))
                    return Point("格莉","Bay_Island_Tavern_Interior",29.638f,8.21f,60,45,Sub);
                return flag("defeatedBayGull") ? Point("格罗尔翎羽","Bay_Island_Pillars",110.42f,175.09f,400,220,Sub)
                    : Point("阿伯沙姆","Bay_Island_Pillars",109.85f,175.11f,400,220,Sub);
            case "Ant Trapper":
                if (Has("Ant Trapper Item")) return BellWall();
                if (flag("defeatedAntTrapper")) return Point("草娃娃","Bone_East_18b",107.469f,19.254f,327,108);
                if (here == "Bone_East_18b" || flag("encounteredAntTrapper"))
                    return Point("窃贼","Bone_East_18b",172.21f,8.89f,327,108,Rise);
                return Clues(new QuestLocation[]
                {
                    new("Bone_East_18",105.33f,13.47f,178,62),
                    new("Bone_East_02",71.93f,11.41f,162,35),
                    new("Bone_East_02b",264.17f,3.74f,330,35),
                    new("Bone_East_11",8.22f,2.69f,40,278),
                    new("Bone_East_16",30.85f,4.75f,57,30),
                    new("Bone_East_17",77.06f,80.63f,115,107),
                    new("Bone_East_17b",26.80f,39.39f,115,64),
                    new("Bone_East_18b",30.85f,4.75f,327,108),
                    new("Bone_East_24",35.06f,35.58f,263,76),
                    new("Bone_East_24",210.85f,49.47f,263,76),
                }, Rise);
            case "Courier Delivery Bay": return Has("Courier Supplies") ? Point("交给布拉克","Bay_01",113.18f,10.63f,300,105) : null;
            case "Mr Mushroom":
                for (int i = 1; i <= Mushrooms.Length; ++i)
                    if (!flag("MushroomQuestFound" + i))
                        return new(Mushrooms[i-1], $"蘑菇先生 · {i}/7", QuestMarkerKind.Point, p.Learned,
                            i >= 5 ? new[] { Rise } : Array.Empty<string>());
                return null;
            case "Sprintmaster Pre":
                if (here != "Sprintmaster_Cave") return Point("竞速入口","Bone_East_18b",312.14f,91.06f,327,108,Rise);
                return Point("与斯威夫特交谈",here,63.794f,8.507f,236,51,Rise);
            case "Sprintmaster Race":
                int race = p.Number("SprintMasterCurrentRace");
                return Point(race >= 3 ? "结算竞速" : $"第 {race+1} 场竞速","Sprintmaster_Cave",63.794f,8.507f,236,51,Rise);
            case "Key:Ward Key":
                return Point("白愈厅升降梯锁","Ward_01",35.27f,99.28f,75,111);
            case "Key:Ward Boss Key":
                return Point("手术室活板门锁","Ward_02",41.52f,60.59f,150,90);
            case "Key:Architect Key":
                return Point("建筑师圣殿门","Under_17",26.29f,36.08f,164,48);
            case "Key:Belltown House Key":
                return Point("钟心镇居所门","Belltown",60.78f,40.14f,109,75);
            case "Key:Dock Key":
                return Point("深坞潜钟门锁","Dock_12",30.35f,29.38f,48,67);
            case "Key:Bay Island Lab Key":
                return Point("海湾实验室锁","Bay_Island",327.86f,9.04f,630,198);
            case "Key:Fort Cell Key":
                return Point("堡垒牢房锁","Bay_Fort_11",75.41f,12.26f,132,45);
            case "Key:Mansion Bedroom Key":
                return Point("宅邸卧室门锁","Bay_Mansion_Interior_top",390.51f,84.44f,420,102);
            case "Key:Slab Key A":
                return new(new QuestLocation[]
                {
                    new("Slab_14",82.92f,4.39f,100,29),
                    new("Slab_15",81.61f,4.39f,100,25),
                    new("Slab_23",46.30f,10.31f,102,22),
                }, "用怠惰之钥开门", QuestMarkerKind.Point, p.Learned);
            case "Key:Slab Key B":
                return new(new QuestLocation[]
                {
                    new("Slab_03",27.24f,49.32f,29,285),
                    new("Slab_03",35.53f,92.05f,29,285),
                    new("Slab_03",20.70f,152.20f,29,285),
                    new("Slab_16",82.76f,20.39f,100,80),
                }, "用异端之钥开门", QuestMarkerKind.Point, p.Learned);
            case "Key:Slab Key C":
            {
                var cLocks = new List<QuestLocation>();
                if (!flag("slab_17_openedGateLeft")) cLocks.Add(new("Slab_03",27.03f,245.23f,29,285));
                if (!flag("slab_05_gateOpen"))
                {
                    cLocks.Add(new("Slab_03",1.94f,81.23f,29,285));
                    cLocks.Add(new("Slab_05",97.01f,10.27f,100,36));
                }
                if (cLocks.Count == 0)
                    cLocks.Add(new("Slab_03",27.03f,245.23f,29,285));
                return new(cLocks.ToArray(), "用叛教之钥开门", QuestMarkerKind.Point, p.Learned);
            }
            default: return null;
        }
    }
}

// Selection identity is a family, never a recycled inventory row or a translated name.
internal sealed class QuestSelection
{
    internal QuestFamily? Current { get; private set; }
    internal int GuideIndex { get; private set; } = -1;
    private int? gapFrame;
    private object? owner;
    private int slot;
    internal bool Start(QuestTrackingInfo? info, object save, int profile)
    {
        if (info?.Target == null) return false;
        Current = info.Target.Kind == QuestMarkerKind.Native
            ? new QuestFamily(info.Title, info.Asset) { Native = true }
            : QuestTrackingCatalog.ByAsset[info.Asset];
        GuideIndex = info.GuideIndex;
        owner = save;
        slot = profile;
        gapFrame = null;
        return true;
    }
    internal void Sync(object? save, int profile)
    {
        if (Current != null && (!ReferenceEquals(owner, save) || profile != slot)) Stop();
    }
    internal void Stop()
    {
        GuideIndex = -1;
        owner = null;
        Current = null;
        gapFrame = null;
    }
    internal QuestTrackingInfo? Refresh(int frame, Func<QuestFamily, QuestTrackingInfo?> read)
    {
        if (Current == null) return null;
        var info = read(Current);
        if (info != null) gapFrame = null;
        else if (Current.Assets.Length == 1 || gapFrame < frame) Stop();
        else gapFrame = frame;
        return info;
    }
}
