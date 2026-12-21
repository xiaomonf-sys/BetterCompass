#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterCompass;

internal sealed class FishingJournal
{
    internal const int Columns = 3, VisibleRows = 4;
    internal const string Quest = "Bay Linecaster";
    internal static bool Available(bool inGame, bool accepted, bool completed = false) => inGame && (accepted || completed);

    internal static (string Caught, string Deposited, string Stage) ProgressText(
        int caught, int deposited, bool completed, bool lavaLure, bool bedroom)
    {
        // Bay Linecaster includes inventory; the attendant's later rewards use the board only.
        string stage;
        if (!completed)
            stage = caught < 12 ? "下阶段　捕捞者仪式（12种）" : "捕捞者仪式　可完成";
        else if (!lavaLure)
            stage = deposited < 22 ? "下阶段　熔岩饵（22种）" : "熔岩饵　可领取";
        else if (!bedroom)
            stage = deposited < 36 ? "下阶段　卧室钥匙（36种）" : "卧室钥匙　可领取";
        else
            stage = deposited < 60 ? "下阶段　全图鉴（60种）" : "全图鉴　已达成";
        return ($"已捕获　{caught} / 60", $"已交付　{deposited} / 60", stage);
    }

    internal sealed class Entry
    {
        internal FishInfo Fish;
        internal string Region;
        internal int Row, Column;
        internal bool Heading;
    }

    internal static readonly FishingJournal Full = new(false);
    private static readonly FishingJournal WithoutRaft = new(true);
    internal readonly List<Entry> Entries = new();
    internal readonly bool RaftClosed;

    // The lookout unlocks the route on quest acceptance. Inspecting the reward
    // clears it, but the water remains usable until the player leaves.
    internal static FishingJournal ForSave(bool visited, bool battleWon, bool routeOpen, bool onRaft) =>
        visited && battleWon && !routeOpen && !onRaft ? WithoutRaft : Full;

    internal IReadOnlyList<FishingSpot> Spots(FishInfo fish) => RaftClosed
        ? fish.Spots.Where(s => s.Id != "260").ToArray() : fish.Spots;

    internal IEnumerable<FishingSpot> MapWaters(bool showAllWaters, string asset, string scene)
    {
        if (!showAllWaters && asset == null) return Array.Empty<FishingSpot>();
        var waters = showAllWaters ? FishingCatalog.Spots : FishingCatalog.ByAsset[asset].Spots;
        // Clover_01 and Clover_01b share one map origin and the same eastern pool.
        string duplicate = scene == "Clover_01" ? "222" : "220";
        return waters.Where(s => !(RaftClosed && s.Id == "260") && (!showAllWaters || s.Id != duplicate));
    }

    internal static bool CenterCandidate(FishingSpot spot, string asset, string region = null) =>
        asset != null && (region == null || spot.Region == region) &&
        spot.Pool.Lures.ContainsKey(FishingCatalog.ByAsset[asset].Name);

    internal IEnumerable<string> Regions(FishInfo fish) => RaftClosed
        ? fish.Regions.Where(r => r != "地下海") : fish.Regions;

    private FishingJournal(bool raftClosed)
    {
        RaftClosed = raftClosed;
        int row = 0;
        foreach (var group in FishingCatalog.ByRegion)
        {
            if (raftClosed && group.Key == "地下海") continue;
            for (int i = 0; i < group.Value.Length; i++)
                Entries.Add(new Entry { Region = group.Key, Fish = group.Value[i],
                    Row = row + i / Columns, Column = i % Columns, Heading = i == 0 });
            row += (group.Value.Length + Columns - 1) / Columns;
        }
    }

    internal int Find(string asset, string region)
    {
        int first = -1;
        for (int i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            if (entry.Fish.Asset != asset) continue;
            if (entry.Region == region) return i;
            if (first < 0) first = i;
        }
        return first;
    }

    internal int Move(int index, int dx, int dy)
    {
        var from = Entries[index];
        int row = Math.Clamp(from.Row + dy, 0, Entries[^1].Row);
        int col = from.Column + dx;
        int target = Entries.FindIndex(e => e.Row == row);
        while (target + 1 < Entries.Count && Entries[target + 1].Row == row && Entries[target].Column < col)
            target++;
        return dx != 0 && Entries[target].Column != col ? -1 : target;
    }

    internal int Scroll(int index, int top) =>
        Math.Clamp(top, Math.Max(0, Entries[index].Row - VisibleRows + 1),
            Math.Min(Entries[index].Row, Math.Max(0, Entries[^1].Row - VisibleRows + 1)));
}

internal sealed class FishingHold
{
    internal enum Phase { Idle, Shake, Flash, Commit }
    internal Phase State { get; private set; }
    internal float Progress { get; private set; }
    internal float Radius => State == Phase.Shake && Progress > 0 ? .05f + .25f * Progress : 0;
    private double start;

    internal void Begin(double now)
    {
        start = now;
        Progress = 0;
        State = Phase.Shake;
    }

    internal Phase Tick(double now, bool held)
    {
        if (State == Phase.Shake)
        {
            if (now - start >= .5)
            {
                Progress = 1;
                start = now;
                State = Phase.Flash;
            }
            else if (!held) Reset();
            else Progress = (float)((now - start) / .5);
        }
        else if (State == Phase.Flash && now - start >= 10d / 30)
            State = Phase.Commit;
        return State;
    }

    internal void Reset()
    {
        Progress = 0;
        State = Phase.Idle;
    }
}
