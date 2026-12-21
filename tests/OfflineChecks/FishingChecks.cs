using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterCompass;

// Offline stand-in: group membership is identity, independent of room visibility.
internal sealed class GameMapIsolatedSceneGroup { }

internal static class FishingChecks
{
    private static void CheckProgress(Action<bool,string> check, [System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var pane = File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!, "../../FishingPaneController.cs"));
        check(!pane.Contains("counter.text") && !pane.Contains("\"Position\"") &&
            !pane.Contains("/ 144") && !pane.Contains("\" / \" + cells.Count"),
            "Fishing tab: no regional position footer");
        foreach (var (caught, deposited, completed, lure, bedroom, expected) in new[]
        {
            (0, 0, false, false, false, "下阶段　捕捞者仪式（12种）"),
            (11, 0, false, false, false, "下阶段　捕捞者仪式（12种）"),
            (12, 0, false, false, false, "捕捞者仪式　可完成"),
            (22, 22, false, false, false, "捕捞者仪式　可完成"),
            (18, 15, true, false, false, "下阶段　熔岩饵（22种）"),
            (36, 21, true, false, false, "下阶段　熔岩饵（22种）"),
            (36, 22, true, false, false, "熔岩饵　可领取"),
            (36, 36, true, false, false, "熔岩饵　可领取"),
            (36, 35, true, true, false, "下阶段　卧室钥匙（36种）"),
            (36, 36, true, true, false, "卧室钥匙　可领取"),
            (60, 60, true, true, false, "卧室钥匙　可领取"),
            (60, 59, true, true, true, "下阶段　全图鉴（60种）"),
            (60, 60, true, true, true, "全图鉴　已达成")
        })
        {
            var text = FishingJournal.ProgressText(caught, deposited, completed, lure, bedroom);
            check(text == ($"已捕获　{caught} / 60", $"已交付　{deposited} / 60", expected),
                $"Fishing progress: {caught} caught, {deposited} deposited: {expected}");
        }
    }

    internal static void CheckSetting(object entry, Action<bool,string> check)
    {
        var value = entry.GetType().GetProperty("Value")!;
        bool Enabled() => (bool)value.GetValue(entry)!;
        var description = entry.GetType().GetProperty("Description")!.GetValue(entry)!;
        var tag = ((object[])description.GetType().GetProperty("Tags")!.GetValue(description)!).Single();
        check(!Enabled() && (string)tag.GetType().GetField("DispName")!.GetValue(tag)! == "显示全部水域",
            "Fishing: Chinese setting defaults off");
        foreach (bool on in new[] { true, false })
        {
            value.SetValue(entry,on);
            check(Enabled() == on && FishingJournal.Full.MapWaters(Enabled(),null!,"").Any() == on,
                $"Fishing: untracked visibility follows setting {on}");
        }
    }

    private static void CheckWaters(Action<bool,string> check)
    {
        var journal = FishingJournal.Full;
        var all = journal.MapWaters(true,null!,"").ToArray();
        var groups = new Dictionary<string,(GameMapIsolatedSceneGroup Group,int Count)>
        {
            ["Bay_Mansion"] = (new(),3), ["Bay_Island_Twins"] = (new(),1),
            ["Kelp_Forest"] = (new(),25), ["Bay_Island_Clam"] = (new(),1),
            ["Bay_Island_Pillars"] = (new(),1), ["Bay_Island"] = (new(),6),
            ["Bay_Fort"] = (new(),3), ["Bay_Island_Tavern"] = (new(),1),
            ["Galleon"] = (new(),0), ["Bay_Island_Test"] = (new(),3)
        };
        GameMapIsolatedSceneGroup? Owner(FishingSpot spot) =>
            MapScope.IslandGroup(spot.Scene) is string name ? groups[name].Group : null;
        FishingSpot[] Visible(MapScope scope) => all.Where(s => scope.IncludesWater(Owner(s),s)).ToArray();
        check(MapScope.IslandGroup("Bay_Island_Tavern_Interior") == "Bay_Island_Tavern" &&
            MapScope.IslandGroup("Bay_Island_Twins_Right") == "Bay_Island_Twins" &&
            MapScope.IslandGroup("Bay_Island_Lab") == "Bay_Island" &&
            MapScope.IslandGroup("Bay_Ship_08") == "Galleon", "Fishing all: island subrooms");
        var main = new MapScope(null,false);
        var mainland = Visible(main);
        var unique = mainland.ToHashSet();
        check(mainland.Length == 221 && mainland.All(s => Owner(s) == null && s.Id != "258" &&
            s.Scene != MapScope.SpaScene && s.Scene != "Bay_Open_Sea"), "Fishing all: mainland only");
        foreach (var (name,(group,count)) in groups)
        {
            var visible = Visible(new(group,false));
            check(visible.Length == count && visible.All(s => unique.Add(s) && !main.IncludesWater(null,s)),
                $"Fishing all: isolated {name}, {count} waters");
        }
        var spa = Visible(new(null,false,spa:true));
        check(Visible(new(null,true)).Single().Id == "258" && spa.Single().Id == "附010" &&
            unique.Count + 2 == all.Length, "Fishing all: detached insets are mutually exclusive");
        var junk = mainland.Concat(spa).Where(s => !s.Catches.OfType<FishInfo>().Any()).ToArray();
        check(junk.Length == 8 && junk.All(s => {
            var (cols,rows) = s.PopupGrid();
            return cols > 0 && rows*cols >= s.Catches.Count && s.Catches.All(c => c.Name.Length > 0);
        }), "Fishing all: eight junk-only popups have named catches and nonempty grids");
        check(all.Length == 267 && all.Single(s => s.Id is "220" or "222").Id == "222" &&
            journal.MapWaters(true,null!,"Clover_01").Single(s => s.Id is "220" or "222").Id == "220",
            "Fishing all: shared Clover pool drawn once");
        foreach (var fish in FishingCatalog.Fish)
        {
            var tracked = journal.MapWaters(false,fish.Asset,"").ToArray();
            var combined = journal.MapWaters(true,fish.Asset,"").ToArray();
            check(tracked.SequenceEqual(fish.Spots) && combined.SequenceEqual(all) &&
                mainland.Where(s => FishingJournal.CenterCandidate(s,fish.Asset))
                    .SequenceEqual(mainland.Where(s => tracked.Contains(s))) &&
                groups.Values.All(g => Visible(new(g.Group,false)).All(s =>
                    FishingJournal.CenterCandidate(s,fish.Asset) == tracked.Contains(s))),
                $"Fishing all: only same-map tracked waters eligible for centering {fish.Asset}");
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        CheckProgress(check);
        CheckWaters(check);
        var all = FishingCatalog.Spots;
        var waters = all.Where(s => s.Catches.Any(c => c is FishInfo)).ToDictionary(s => s.Id);
        var seen = new HashSet<string>();
        bool Send(string state, string message, string lure = "Reeling", bool hooked = true,
            string asset = "Junk Bay 1") => FishingCatalog.IsLanding(state, message) &&
                FishingCatalog.RecordLanding(seen, lure, hooked, asset);
        const string success = "Linecaster Catch Small";
        check(!Send("Interest Score", "FINISHED") && !Send("Get Params", "FINISHED") &&
            !Send("Hook Fail", "HOOK FAIL") && !Send("End Linecaster", "REEL CANCEL") &&
            !Send("Catch", "CATCH") && !Send(success, "REEL CANCEL") &&
            !Send(success, "CATCH", "Init") && !Send(success, "CATCH", hooked:false) &&
            !Send(success, "CATCH", asset:"unknown") && seen.Count == 0,
            "Fishing history: draws, enemy setup, failures, cancellations, forwarded CATCH and empty reels ignored");
        var bay = all.First(s => s.Scene == "Bay_Mansion" && s.Catches.Any(c => c.Asset == "Junk Bay 1"));
        var pair = bay.Catches.Where(c => c.Asset == "Junk Bay 1" || c.Asset == "Junk Bay 2").ToArray();
        check(pair.Length == 2 && !pair.Any(c => seen.Contains(c.Asset)) && Send(success,"CATCH") &&
            !Send(success,"CATCH") && seen.SetEquals(new[]{"Junk Bay 1"}) &&
            Send(success,"CATCH",asset:"Junk Bay 2") && pair.All(c => seen.Contains(c.Asset)),
            "Fishing history: mansion junk lights independently on landing, without a pickup or duplicates");
        seen.Clear();
        var extras = all.SelectMany(s => s.Catches).Where(c => c is not FishInfo).Select(c => c.Asset).Distinct().ToArray();
        check(extras.Length == 47 && extras.Count(a => a.StartsWith("Junk ")) == 36 &&
            extras.All(a => Send(success,"CATCH",asset:a)) && seen.Count == 47 &&
            FishingCatalog.Fish.Count == 60 && FishingCatalog.Fish.All(f => !Send(success,"CATCH",asset:f.Asset)) &&
            !seen.Overlaps(FishingCatalog.ByAsset.Keys),
            "Fishing history: all 47 extras including 36 junk, separate from the 60 species");
        var mansion = new GameMapIsolatedSceneGroup();
        var reef = new GameMapIsolatedSceneGroup();
        var sample = new[] { waters["154"], waters["012"], waters["258"], waters["009"], waters["010"] };
        GameMapIsolatedSceneGroup? Owner(FishingSpot s) => s.Scene switch
        {
            "Bay_Mansion" or "Bay_Mansion_Basement" => mansion,
            "Bay_Island_Test" => reef,
            "Dust_09" or MapScope.ReturnScene => null,
            _ => throw new InvalidOperationException(s.Scene)
        };
        string Visible(MapScope scope) => string.Join(",", sample.Where(s => scope.IncludesWater(Owner(s), s)).Select(s => s.Id));
        check(Visible(new(mansion,false)) == "009,010", "Fishing: mansion excludes swamp, reef and return island");
        check(Visible(new(null,false)) == "154", "Fishing: mainland excludes all islands");
        check(Visible(new(null,true)) == "258", "Fishing: detached return island only");
        check(Visible(new(new GameMapIsolatedSceneGroup(),false)) == "", "Fishing: no cross-group centering candidate");
        check(Visible(new(mansion,false,unavailable:true)) == "", "Fishing: locked island never falls back to mainland");
        var excluded = new[]{74,259,262,263,264};
        check(waters.Keys.Order().SequenceEqual(Enumerable.Range(1,265).Except(excluded).Select(i=>i.ToString("000"))) &&
            all.Count == 268 && all.All(s=>s.Left>=0 && s.Right<=s.Width && s.Left<s.Right && s.Y>0 && s.Y<=s.Height),
            "Fishing: 260 valid segments plus eight junk-only waters, clipped endpoints");
        check(waters["265"].Left==0 && waters["265"].Right==60 && waters["265"].Y>338 &&
            all.Count(s=>s.Special!=null)==11 && waters["131"].Special.Name=="纯净核心" &&
            waters["040"].Catches.Any(c=>c.Asset=="Bay Kelp Psalm Cylinder") && waters["054"].Threshold==20 && all.All(s=>s.Catches.Any(c=>c is not FishInfo)),
            "Fishing: dynamic lava, persistent thresholds and native junk pools");
        var fish = FishingCatalog.Fish;
        check(fish.Count==60 && fish.All(f=>f.Spots.Count>0 && FishingCatalog.ByAsset[f.Asset]==f) &&
            fish.Count(f=>f.Lures.Contains("蓝血饵"))==5 && fish.Count(f=>f.Lures.Contains("熔岩饵"))==9,
            "Fishing: all 60 assets and exclusive lure sets");
        check(fish.All(f=>f.Regions.Order().SequenceEqual(waters.Values.Where(s=>s.Catches.Contains(f))
            .Select(s=>s.Region).Distinct().Order()) && f.Regions.All(r=>FishingCatalog.ByRegion[r].Count(x=>x==f)==1))
            && FishingCatalog.ByAsset["Reelbug Cloverleaf"].Regions.Count==2,
            "Fishing: every species indexed exactly once in every native region");
        var flags = new HashSet<string>();
        check(FishingJournal.Quest == "Bay Linecaster" && !FishingJournal.Available(false,true)
            && !FishingJournal.Available(true,false) && FishingJournal.Available(true,true) && FishingJournal.Available(true,false,true),
            "Fishing tab: only the accepted quest in a live save (completion does not hide it)");
        var entries = FishingJournal.Full.Entries;
        var expected = waters.Values.SelectMany(s => s.Catches.OfType<FishInfo>()
            .Select(f => (s.Region, f.Asset))).Distinct().ToHashSet();
        check(entries.Count == expected.Count && expected.SetEquals(entries.Select(e => (e.Region,e.Fish.Asset)))
            && entries.GroupBy(e => e.Region).All(g => g.First().Heading && g.Count(e => e.Heading)==1)
            && entries.GroupBy(e => e.Row).All(g => g.Select(e=>e.Column).SequenceEqual(Enumerable.Range(0,g.Count()))
                && g.Count() <= FishingJournal.Columns && g.Select(e => e.Region).Distinct().Count()==1),
            $"Fishing tab: 60 species, {entries.Count} entries in {FishingCatalog.ByRegion.Count} regions");
        check(entries.Select((e,i) => FishingJournal.Full.Find(e.Fish.Asset,e.Region)==i &&
            new[]{0,entries[^1].Row}.All(top => e.Row-FishingJournal.Full.Scroll(i,top) is >=0 and < FishingJournal.VisibleRows))
            .All(x=>x) && FishingJournal.Full.Find("missing","")==-1
            && FishingJournal.Full.Find("Reelbug Cloverleaf","missing")==entries.FindIndex(e=>e.Fish.Asset=="Reelbug Cloverleaf"),
            "Fishing tab: exact regional return and in-view selection from either end; unknown region fallback");
        check(entries.Select((e,i) => new[]{-4,-1,1,4}.All(step =>
            entries[FishingJournal.Full.Move(i,0,step)].Row==Math.Clamp(e.Row+step,0,entries[^1].Row))
            && (e.Column == 0 ? FishingJournal.Full.Move(i,-1,0)==-1 : FishingJournal.Full.Move(i,-1,0)==i-1)
            && (FishingJournal.Full.Move(i,1,0)==(i+1<entries.Count && entries[i+1].Row==e.Row ? i+1 : -1))).All(x=>x),
            "Fishing tab: four-way moves, short rows, page stride and native pane edges");
        var raftFish = waters["260"].Catches.OfType<FishInfo>().ToArray();
        foreach (var (visited, won, open, here, hidden) in new[]
        {
            (false,false,false,false,false), (false,true,false,false,false),
            (true,false,false,false,false), (true,true,true,false,false),
            (true,true,false,true,false), (true,true,false,false,true),
            (false,false,false,false,false)
        })
        {
            var view = FishingJournal.ForSave(visited,won,open,here);
            var grid = view.Entries;
            check(view.MapWaters(true,null!,"").Any(s => s.Id == "260") == !hidden,
                $"Fishing all: raft hidden={hidden}");
            check(raftFish.Length == 2 && raftFish.All(f =>
                grid.Any(e => e.Fish == f && e.Region == "地下海") == !hidden &&
                view.Regions(f).Contains("地下海") == !hidden &&
                view.Spots(f).Any(s => s.Id == "260") == !hidden &&
                view.Spots(f).Any(s => s.Id != "260") &&
                grid[view.Find(f.Asset,"地下海")].Fish == f) &&
                grid.Select(e => e.Fish).Distinct().Count() == 60 && FishingCatalog.Fish.Count == 60,
                $"Raft: visited={visited} won={won} route={open} here={here}: hidden={hidden}, 60 species");
            if (!hidden) continue;
            check(string.Join("、",view.Regions(FishingCatalog.ByAsset["Reelbug Flit"])) == "盐沫庄园、劫掠者堡垒、孵育崖" &&
                grid.Count == entries.Count - 2 && grid.All(e => e.Region != "地下海") &&
                grid.Select(e => e.Row).Distinct().SequenceEqual(Enumerable.Range(0,grid[^1].Row+1)) &&
                grid.Select((e,i) => view.Find(e.Fish.Asset,e.Region) == i &&
                    new[]{-4,-1,1,4}.All(d => grid[view.Move(i,0,d)].Row == Math.Clamp(e.Row+d,0,grid[^1].Row)) &&
                    new[]{0,entries[^1].Row}.All(top => e.Row-view.Scroll(i,top) is >=0 and < FishingJournal.VisibleRows
                        && view.Scroll(i,top)+FishingJournal.VisibleRows <= grid[^1].Row+1)).All(ok => ok),
                "Raft: exact Flit regions, compact rows, valid cursor and bounded scroll after slot change");
        }
        var hold = new FishingHold();
        hold.Begin(0);
        check(hold.Tick(.25,true)==FishingHold.Phase.Shake && Math.Abs(hold.Radius-.175)<.00001
            && hold.Tick(.499,false)==FishingHold.Phase.Idle && hold.Radius==0 && hold.Progress==0,
            "Fishing tab: radial jitter curve and early release reset");
        hold.Begin(1);
        check(hold.Tick(1.499,true)==FishingHold.Phase.Shake && hold.Radius>.299
            && hold.Tick(1.5,true)==FishingHold.Phase.Flash && hold.Radius==0
            && hold.Tick(1.57,false)==FishingHold.Phase.Flash && hold.Tick(1.833,false)==FishingHold.Phase.Flash
            && hold.Tick(1.834,false)==FishingHold.Phase.Commit,
            "Fishing tab: flash on threshold frame, release cannot interrupt, commit only after 10/30 s");
        hold.Begin(2);
        check(hold.Tick(2.57,true)==FishingHold.Phase.Flash && hold.Tick(2.87,false)==FishingHold.Phase.Flash,
            "Fishing tab: a dropped frame does not shorten playback");
        hold.Begin(3);
        check(hold.Tick(3.5,false)==FishingHold.Phase.Flash,
            "Fishing tab: release on the threshold frame still starts the flash");
        bool Locked(string id, string? lure=null)
        {
            var s=waters[id];
            var f=s.Catches.OfType<FishInfo>().First(f=>lure==null || s.LureFor(f)==lure);
            return FishingCatalog.Evaluate(f,s,flags.Contains).IsLocked;
        }
        check(Locked("001") && FishingCatalog.Caught(true,0) && FishingCatalog.Caught(false,1)
            && !FishingCatalog.Caught(false,0),"Fishing: linecaster, inventory and deposited state");
        string Hint(string id,string lure){
            var spot=waters[id];
            return FishingCatalog.Evaluate(spot.Catches.OfType<FishInfo>().First(f=>spot.LureFor(f)==lure),spot,flags.Contains).Condition;
        }
        check(Hint("009","蓝血饵").Contains("捕捞者仪式"),"Fishing: accept the wish first");
        flags.Add("Linecaster");
        check(Hint("055","熔岩饵").Contains("22种") && Hint("009","蓝血饵").Contains("36种"),"Fishing: delivery thresholds");
        flags.Add("BedroomAccess");
        check(Hint("009","蓝血饵").Contains("已领取卧室钥匙"),"Fishing: bedroom unlocked");
        check(!Locked("001") && Locked("055") && Locked("009","蓝血饵") && Locked("190") &&
            Locked("258") && Locked("260") && Locked("124") &&
            !FishingCatalog.Evaluate(FishingCatalog.ByAsset["Reelbug Bone Worm Tiny"],null!,flags.Contains).IsLocked,
            "Fishing: local chains, alternative ordinary water, story, boss and ability gates");
        var chusk = FishingCatalog.ByAsset["Reelbug Bone Worm Tiny"];
        check(FishingCatalog.Evaluate(chusk, null!, flags.Contains, "深坞").IsLocked
            && FishingCatalog.Evaluate(chusk, null!, flags.Contains, "深坞").Condition.Contains("22种")
            && FishingCatalog.Evaluate(chusk, null!, flags.Contains, "远野").IsLocked
            && FishingCatalog.Evaluate(chusk, null!, flags.Contains, "深渊").IsLocked
            && !FishingCatalog.Evaluate(chusk, null!, flags.Contains, "苔藓洞穴").IsLocked
            && string.Join(",", FishingCatalog.LuresForRegion(chusk, "深坞")) == "熔岩饵"
            && string.Join(",", FishingCatalog.LuresForRegion(chusk, "苔藓洞穴")) == "普通饵",
            "Fishing: region cells evaluate local lock state and regional lures");
        flags.UnionWith(new[]{"hasLavaLure","HasLocketLure","defeatedPhantom","upgradedSeafarerCrest",
            "DiscoveredLocation_Raft","hasHarpoonDash"});
        check(!Locked("055") && !Locked("009","蓝血饵") && !Locked("190") && !Locked("258") && !Locked("260")
            && !Locked("124") && Locked("265"),"Fishing: lock transitions and abyss act gate");
        check(FishingCatalog.DistanceSquared(5,2,16)==4 && FishingCatalog.DistanceSquared(-10,2,16)==8,
            "Fishing: distance to segment, not midpoint");
        var multiFish = FishingCatalog.Fish.First(f => f.Regions.Count >= 2 && f.Spots.Select(s => s.Region).Distinct().Count() >= 2);
        var regionA = multiFish.Regions[0];
        var regionB = multiFish.Regions[1];
        var spotA = multiFish.Spots.First(s => s.Region == regionA);
        var spotB = multiFish.Spots.First(s => s.Region == regionB);
        check(FishingJournal.CenterCandidate(spotA, multiFish.Asset, regionA)
            && !FishingJournal.CenterCandidate(spotA, multiFish.Asset, regionB)
            && FishingJournal.CenterCandidate(spotB, multiFish.Asset, regionB)
            && FishingJournal.CenterCandidate(spotA, multiFish.Asset, null)
            && FishingJournal.CenterCandidate(spotB, multiFish.Asset, null),
            "Fishing: targeted region restricts center candidates without hiding null-region fallback");
        var normal=FishingOverlayArt.Rectangle(240,48,false);
        var hot=FishingOverlayArt.Rectangle(240,48,true);
        var chains=FishingOverlayArt.Chains(192);
        check(normal[0].a==0 && normal[24*240+120].a==64 && normal.All(c=>c.r==255 && c.g==255 && c.b==255)
            && normal.Skip(490).Take(220).Count(c=>c.a>200) is >70 and <200 &&
            hot.Max(c=>c.a)>normal.Max(c=>c.a) && hot[24*240+120].a>64,
            "Fishing: rounded dashes, white quarter fill and highlight");
        check(chains[0].a==0 && chains.Count(c=>c.a>200 && c.r<55)>500 &&
            chains.Count(c=>c.a>200 && c.b>180)>500,"Fishing: open silver links and dark rims");
        if (Environment.GetEnvironmentVariable("FISH_ART") is string path)
            System.IO.File.WriteAllBytes(path,normal.Concat(hot).Concat(chains)
                .SelectMany(c=>new[]{c.r,c.g,c.b,c.a}).ToArray());
    }
}
