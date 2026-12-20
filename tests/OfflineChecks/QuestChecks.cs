using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using BetterCompass;

internal static class QuestChecks
{
    internal static void Run(Assembly ss, Action<bool,string> check)
    {
        // HarmonyX targets Unity Mono. Check the private ABI without installing detours on CoreCLR.
        var native = AssemblyLoadContext.GetLoadContext(ss)!.LoadFromAssemblyName(new AssemblyName("Assembly-CSharp"));
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var (name, fields, methods) in new[]
        {
            ("GameMap", "mapManager isMarkerZoom", "GetPositionLocalBounds GetCurrentBounds"),
            ("GameMapScene", "initialSprite fullSprite", ""),
            ("InventoryMapManager", "controlFSM mapCamera mapMarkerMenu wideMap zoomRoutine isZoomed noMapSymbol hasMapParent", "HasNoMap"),
            ("InventoryPane", "displayName listIcon", "get_IsAvailable"),
            ("InventoryPaneList", "_instance panes currentPaneText", "Awake UpdateDisplay"),
            ("InventoryPaneInput", "allowHorizontalSelection allowVerticalSelection allowRepeat", "Update"),
            ("InventoryItemManager", "cursorPrefab", "GetStartSelectable"),
            ("InventoryItemCollectable", "consumeEffect consumeRumble consumeFinalShake", "ConsumeRoutine"),
            ("QuestMapMarker", "quest collectableItem quickMapZone", "IsActive"),
            ("MapMarkerArrow", "initialPos", "SetPosition"),
            ("QuestItemManager", "descriptionGroup questItemDescription", ""),
            ("TrackingTrail", "_activeTrails runningFades", "")
        })
        {
            var type = native.GetType(name,true)!;
            check(fields.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(f => type.GetField(f,all) != null) &&
                methods.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(m => type.GetMethod(m,all) != null), name + " private ABI");
        }

        var flags = new HashSet<string>();
        var ints = new Dictionary<string,int>();
        var p = new QuestProgress { Flag = flags.Contains, Number = n => ints.GetValueOrDefault(n) };
        QuestTrackingInfo? Resolve(string a) => QuestTrackingCatalog.Resolve(a,p);
        QuestResolvedTarget Next(string a) => Resolve(a)!.Target!;
        string Room(string a) => Next(a).Location.Scene;
        var mansion = new GameMapIsolatedSceneGroup();
        var mansionMap = new MapScope(mansion,false);
        var mainland = new MapScope(null,false);
        var detached = new MapScope(null,true);
        check(Room("Key:Mansion Bedroom Key") == "Bay_Mansion_Interior_top" &&
            mansionMap.Contains(mansion) && !mainland.Contains(mansion) && !mansionMap.Contains(null) &&
            !mansionMap.Contains(new GameMapIsolatedSceneGroup()), "Quest/key: isolate mansion door, mainland and other islands");
        check(!mainland.SameMap(detached) && !mansionMap.SameMap(mainland) && !detached.Contains(null) &&
            detached.Contains(null,true), "Quest: detached diagram and preview limits are separate from mainland");
        p.Items["Courier Supplies"] = 1;
        var families = QuestTrackingCatalog.Families;
        check(families.Length == 30 && families.Count(f => Resolve(f.Assets[0])?.Target != null) == 27,
            "27 direct tracking families, two feast pages and one bell guide");
        foreach (string a in QuestTrackingCatalog.ByAsset.Keys)
        {
            var info = Resolve(a)!;
            var loc = info.Target?.Location;
            check(info.DetailsOnly || loc is { } l && l.Width > 0 && l.Height > 0 &&
                l.X >= 0 && l.X <= l.Width && l.Y >= 0 && l.Y <= l.Height, "asset anchor: " + a);
        }
        foreach (var a in new[] { "Steel Sentinel", "Steel Sentinel Pt2", "Great Gourmand", "Courier Delivery Bonebottom",
            "Courier Delivery Pilgrims Rest", "Courier Delivery Songclave", "Courier Delivery Fleatopia",
            "Courier Delivery Mask Maker", "Courier Delivery Dustpens Slave", "Courier Delivery Fixer" })
        {
            check(Resolve(a) == null, "no additional marker: " + a);
            var pin = new QuestTrackingInfo(a,a,new QuestResolvedTarget(a));
            var nativeSelection = new QuestSelection();
            check(nativeSelection.Start(pin,p,1) && nativeSelection.Current!.Native &&
                nativeSelection.Current.Assets.Single() == a && pin.Target!.Kind == QuestMarkerKind.Native &&
                pin.Target.Candidates.Count == 0, "native pin only: " + a);
            nativeSelection.Refresh(1, _ => null);
            check(nativeSelection.Current == null, "clear hidden marker: " + a);
        }
        foreach (float depth in new[] { 0f, 4f, 8.7f, 9.5f, 11.5f, 14f })
        {
            float scale = QuestJournalAction.ContentScale(depth);
            check(scale > 0 && scale <= 1 && depth * scale <= 8.701f &&
                (depth > 8.7f || scale == 1), "keep content above journal actions");
        }
        var action = new QuestJournalAction();
        action.Step(true,false,true,true,false,0);
        action.Step(true,false,false,false,false,0);
        action.Step(true,false,true,true,false,0);
        check(action.Details && action.Focused, "open feast guide");
        action.Step(true,false,false,false,true,0);
        check(!action.Details && action.Focused, "back restores native page");
        action.Step(true,false,false,false,true,0);
        check(!action.Focused, "back returns to quest row");
        check(QuestJournalAction.Rows.Select(r=>r.Tools.Length).SequenceEqual(new[]{5,4,3}) &&
            QuestJournalAction.Rows.Select(r=>r.Enemies.Length).SequenceEqual(new[]{1,2,1}), "feast icon rows");

        const string sea = "Bay Crest Pt2";
        var bellSelection = new QuestSelection();
        var seaAction = new QuestJournalAction();
        JournalCommand Input(bool press = false, bool held = false, int move = 0, bool back = false)
            => seaAction.StepSea(bellSelection.BellIndex, p.Island == QuestTrackingCatalog.Reef,
                move, press, held, back, .05f);
        p.Island = "Bay_Island_Tavern";
        check(Resolve(sea)!.DetailsOnly && !bellSelection.Start(Resolve(sea), p, 1), "guide is not a destination");
        Input(true, true);
        check(seaAction.Details && seaAction.Row == 0 && Input(false, true) == JournalCommand.None,
            "opening confirm must release before tracking");
        Input();
        check(Input(true, true) == JournalCommand.Reject && Input(false, true) == JournalCommand.None &&
            seaAction.Progress == 0 && seaAction.Details, "disabled row shakes once without closing");
        Input();
        foreach (var island in new[] { "Bay_Island_Tavern", "Bay_Island_Twins", "Bay_Island_Clam", "Bay_Fort", "" })
        {
            p.Island = island;
            check(Enumerable.Range(0,4).All(i => QuestTrackingCatalog.Resolve(sea, p, i) == null),
                "no bell marker outside reef: " + island);
        }
        p.Island = "Bay_Island_Test";
        p.Scene = "Bay_Island_Test_sub";
        var anchors = new[] { (308.84f,64.54f), (535.74f,56.96f), (402.17f,36.98f), (737.89f,17.55f) };
        for (int i = 0; i < anchors.Length; i++)
        {
            Input(true, true);
            Input();
            check(seaAction.Progress == 0 && seaAction.Row == i, "release cancels short hold");
            var command = Input(true, true);
            for (int frame = 0; frame < 16 && command == JournalCommand.None; frame++) command = Input(false, true);
            check(command == JournalCommand.Start && bellSelection.Start(QuestTrackingCatalog.Resolve(sea,p,seaAction.Row),p,1),
                "hold starts selected bell " + i);
            var pin = bellSelection.Refresh(i, _ => QuestTrackingCatalog.Resolve(sea,p,bellSelection.BellIndex))!.Target!;
            var pos = pin.Location;
            check(pin.Kind == QuestMarkerKind.Point && pin.Candidates.Count == 1 && pos.Scene == p.Island &&
                (pos.X,pos.Y) == anchors[i] && pos.Width == 1024 && pos.Height == 150, "bell order and projection " + i);
            Input();
            if (i == 0)
            {
                check(Input(true,true) == JournalCommand.Stop, "cancel selected bell");
                bellSelection.Stop();
                Input();
            }
            Input(move: 1);
        }
        check(!seaAction.OnBell && seaAction.Details, "return row");
        Input(true,true);
        check(!seaAction.Details && seaAction.Focused, "restore description");
        p.Scene = p.Island = "";
        bellSelection.Refresh(10, _ => QuestTrackingCatalog.Resolve(sea,p,bellSelection.BellIndex));
        check(bellSelection.Current == null && bellSelection.BellIndex == -1, "leaving reef clears pin");
        var selection = new QuestSelection();
        object save = new();
        bool Start(string a) => selection.Start(Resolve(a), save, 1);
        check(Start("A Pinsmiths Tools") && Start("Courier Bay Access Pre") &&
            selection.Current == QuestTrackingCatalog.ByAsset["Courier Bay Access Pt2"], "replace tracking by family");
        check(!Start("Huntress Quest") && !Start("Great Gourmand") &&
            selection.Current!.Title == "失落之海", "details and invalid rows preserve tracking");
        var active = new HashSet<string> { "Courier Bay Access Pre", "Courier Bay Access" };
        QuestTrackingInfo? Read(QuestFamily f) => f.Active(active.Contains) is string a ? Resolve(a) : null;
        check(selection.Refresh(1,Read)!.Target!.Location.Scene == "Aqueduct_05", "latest active stage wins overlap");
        p.Scene = "Bay_05";
        check(Room("Courier Bay Access") == "Bay_05", "second wall follows current room");
        active.Clear();
        selection.Refresh(2,Read);
        selection.Refresh(2,Read);
        active.Add("Courier Bay Access Pt2");
        check(selection.Refresh(3,Read)!.Target!.Location.Scene == "Belltown", "one frame handoff to report");
        active.Clear();
        selection.Refresh(4,Read);
        selection.Refresh(5,Read);
        check(selection.Current == null, "family ended");
        check(Start("Courier Delivery Bay"), "damaged delivery still active");
        p.Items.Clear();
        selection.Refresh(6,_ => Resolve("Courier Delivery Bay"));
        check(selection.Current == null, "broken delivery removed");
        Start("Save City Merchant");
        selection.Sync(save,1);
        check(selection.Current != null, "same save after scene change");
        selection.Sync(new object(),1);
        check(selection.Current == null, "reload same slot");
        Start("Save City Merchant");
        selection.Sync(save,2);
        check(selection.Current == null, "profile switch");
        Start("Save City Merchant");
        selection.Stop();
        check(selection.Current == null, "explicit cancellation");
        check(Room("A Pinsmiths Tools") == "Library_03" && Next("A Pinsmiths Tools").Stage == "拾取苍白油", "oil pickup");
        p.SailingToRaft = true;
        check(Room("Obtain Lightning Shield") == "Bay_Raft", "raft destination");
        p.RaftRescued = true;
        check(Next("Obtain Lightning Shield").Location.X == 367.87f, "raft after battle");
        p.Working = true;
        check(Next("Bay Final Treasure 2").Location.X == 52.71f, "working NPC");
        p.SkullChunk = true;
        check(Next("Skull King").Location.X == 66.35f, "skull fragment on corpse");
        p.Scene = "Bay_Treasure_Island";
        p.PirateDefeated = true;
        check(Next("Bay Final Treasure Final").Stage == "孵育崖祭坛", "island altar");
        p.Scene = "Coral_33";
        p.Beckoning = true;
        check(Next("Garmond Black Threaded").Stage == "跟随扎扎", "active guide");
        p.Beckoning = false;
        check(Next("Garmond Black Threaded").Stage == "失心加蒙德", "guide to fight");
        p.Items["Pale_Oil"] = 1;
        check(Room("A Pinsmiths Tools") == "Belltown_Room_pinsmith", "oil from any source");
        foreach (var (a,room) in new[] { ("Save Courier Short","Aspid_01"), ("Save Courier Tall","Dust_04"),
            ("Save City Merchant","Song_07"), ("Save City Merchant Bridge","Arborium_11"), ("Save Sherma","Ward_09"),
            ("Song Knight","Hang_07"), ("Shakra Final Quest","Shadow_24"), ("Broodmother Hunt","Slab_16b"),
            ("Beastfly Hunt","Bone_East_08"), ("Ant Trapper","Bone_East_18b") })
        {
            p.Scene = "";
            bool clue = Next(a).Stage == "寻找线索" && Next(a).Kind == QuestMarkerKind.Point;
            p.Scene = room;
            check(clue && Next(a).Kind == QuestMarkerKind.Point && Room(a) == room, "clue to encounter: " + a);
        }
        flags.Add("defeatedAntTrapper");
        check(Next("Ant Trapper").Stage == "草娃娃", "defeat is not pickup");
        p.Items["Ant Trapper Item"] = 1;
        check(Room("Ant Trapper") == "Belltown", "hunt report after pickup");
        foreach (var (key,room) in new[] { ("Snare Soul Churchkeeper","Bonetown"),
            ("Snare Soul Bell Hermit","Belltown_basement_03"), ("Snare Soul Swamp Bug","Shadow_18"), ("Silk Snare","Weave_14") })
        {
            check(Room("Soul Snare") == room, "soul slot: " + key);
            if (room == "Shadow_18")
            {
                flags.Add("DefeatedSwampShaman");
                check(Room("Soul Snare") == "Shadow_Bilehaven_Room", "soul after battle");
            }
            p.Items[key] = 1;
        }
        check(Room("Soul Snare") == "Song_Enclave", "all components delivered to keeper");
        flags.Add("rockRollerDefeated_bone01");
        p.CrystalTaken = _ => false;
        check(Next("Rock Rollers").Kind == QuestMarkerKind.Point && Room("Rock Rollers") == "Bone_01", "unclaimed crystal");
        p.CrystalTaken = room => room == "Bone_01" || room == "Bone_04";
        check(Room("Rock Rollers") == "Bone_03", "trapdoor clue");
        flags.Add("bone03_openedTrapdoorForRockRoller");
        check(Room("Rock Rollers") == "Bone_06", "opened trapdoor");
        flags.Add("rockRollerDefeated_bone06");
        check(Room("Rock Rollers") == "Bone_07", "shared slot not counted twice");
        p.Items["Rock Roller Item"] = 3;
        check(Room("Rock Rollers") == "Bonetown", "three crystals return to board");
        foreach (var (game,min,label) in new[] { ("juggling",30,"跳蚤耍耍"),("dodging",65,"跳蚤溜溜"),("bouncing",42,"跳蚤蹦蹦") })
        {
            var k = "fleaGames_" + game + "_highscore";
            ints[k] = min;
            check(Next("Flea Games").Stage == label, "strict threshold: " + game);
            ints[k]++;
        }
        check(Next("Flea Games").Stage == "穆什卡", "all champions");
        for (int i = 1; i <= 7; i++)
        {
            check(Next("Mr Mushroom").Stage.EndsWith(i+"/7"), "mushroom " + i);
            flags.Add("MushroomQuestFound" + i);
        }
        check(Resolve("Mr Mushroom") == null, "no eighth mushroom");
        flags.Remove("MushroomQuestFound3");
        check(Room("Mr Mushroom") == "Bone_East_14b", "non-contiguous mushroom flags");
        for (int i=0; i<=3; i++)
        {
            ints["SprintMasterCurrentRace"] = i;
            var race = Next("Sprintmaster Race");
            check(race.Location.Scene == "Sprintmaster_Cave" && race.Stage.Contains(i==3 ? "结算" : (i+1).ToString()), "race " + i);
        }
        p.Learned = s => s == "雪灵披风";
        check(Next("Shakra Final Quest").MissingAbilities.SequenceEqual(new[]{"演奏"}), "only missing abilities");
        p.Items["Enemy Morsel Seared"] = 15;
        foreach (var (a,recipient) in new[] { ("Huntress Quest","女猎手"), ("Huntress Quest Runt","幼兽") })
        {
            var feast = Resolve(a)!;
            check(feast.Instructions.Contains("最后一击") && feast.Details[2].Method.Contains("普通投针无效"), "feast finishing blow");
            check(feast.Instructions.Contains(recipient) && feast.Details.Select(d=>d.Required).SequenceEqual(new[]{15,35,10})
                && feast.Details[0].Complete && !feast.Details[1].Complete && feast.Details[1].Drops == (2,3,4), a);
        }
        const int n = 256;
        var original = new UnityEngine.Bounds(UnityEngine.Vector3.zero,new(2,2,0));
        var expanded = QuestMapMath.PreviewBounds(original,new UnityEngine.Vector2(-12,8));
        check(expanded.min.x == -12 && expanded.max.y == 8 && original.min.x == -1 &&
            QuestMapMath.PreviewBounds(original,null).max.y == 1, "preview extends a copy and restores native bounds");
        var offset = QuestMapMath.Offset(new("room",25,150,100,200),new(8,4));
        check(offset.x == -2 && offset.y == 1, "native room normalization");
        check(QuestMapMath.Offset(QuestTrackingCatalog.Entrances["Weave_14"],new(8,4)).y == 2, "entrance clamps to edge");
        foreach (float zoom in new[] { .39f, 1.15f, 1.4f })
        {
            var pos = new UnityEngine.Vector2(12,-7);
            var center = new UnityEngine.Vector2(-.5f,1.25f);
            var projected = pos + offset * zoom;
            var desired = QuestMapMath.Center(pos,center,projected,new(zoom,zoom),out var limit);
            check((projected + desired - pos - center).sqrMagnitude < 1e-8f &&
                (limit * zoom - desired).sqrMagnitude < 1e-8f, "pan and unscaled clamp at zoom " + zoom);
        }
        var circle = QuestMarkerArt.Raster(QuestMarkerArt.Layer.Zone,n);
        check(circle[128*n+128].a == 64 && circle[0].a == 0 && circle.Any(c=>c.a == 255), "white dashed zone and 25% interior");
        var point = QuestMarkerArt.Raster(QuestMarkerArt.Layer.Point,n);
        check(point[128*n+128].a == 255 && point[50*n+128].a == 255 && point[78*n+128].a == 0, "separate exclamation stem and dot");
    }
}
