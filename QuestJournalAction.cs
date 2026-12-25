using System;

namespace BetterCompass;

internal enum JournalCommand { None, Start, Stop, Reject }

internal sealed class QuestJournalAction
{
    internal const float HoldSeconds = .65f;
    internal const float ButtonY = -10.3f, HintY = ButtonY - .84f;
    internal bool Focused { get; private set; }
    internal bool Details { get; private set; }
    internal float Progress { get; private set; }
    private bool waitRelease, holding, stopping;
    internal int Row { get; private set; }
    internal bool OnBell => Details && Row < QuestTrackingCatalog.Bells.Length;

    internal const float ShakeSeconds = .24f;
    internal float RejectionTime { get; private set; } = float.PositiveInfinity;
    internal float ShakeOffset => RejectionTime < ShakeSeconds
        ? .14f * (1 - RejectionTime / ShakeSeconds) * MathF.Sin(8 * MathF.PI * RejectionTime / ShakeSeconds) : 0;
    internal static float RowY(int i) => -1.8f - i * 1.68f;
    internal static int HitRow(float x, float y, bool details)
    {
        if (Math.Abs(x) <= 3.9f && Math.Abs(y - ButtonY + .18f) <= .6f)
            return QuestTrackingCatalog.IngredientCount;
        if (details && Math.Abs(x) <= 4)
            for (int i = 0; i < QuestTrackingCatalog.IngredientCount; i++)
                if (Math.Abs(y - RowY(i)) < .82f) return i;
        return -1;
    }

    internal JournalCommand StepGourmand(IngredientRow[] rows, int trackedRow, int move, int hover,
        bool press, bool held, bool back, float delta)
    {
        RejectionTime += delta;
        if (Details && hover >= 0 && hover <= rows.Length && hover != Row)
        {
            Row = hover;
            holding = false;
            Progress = 0;
            RejectionTime = float.PositiveInfinity;
        }
        int before = Row;
        bool delivered = Row < rows.Length && rows[Row].Delivered;
        var cmd = StepRows(rows.Length, trackedRow, Row < rows.Length && rows[Row].Available, move,
            press, held, back, delta);
        if (!Details || before != Row) RejectionTime = float.PositiveInfinity;
        if (cmd == JournalCommand.Reject)
        {
            if (delivered) return JournalCommand.None;
            RejectionTime = 0;
        }
        return cmd;
    }

    internal JournalCommand StepSea(int trackedRow, bool available, int move,
        bool press, bool held, bool back, float delta)
        => StepRows(QuestTrackingCatalog.Bells.Length, trackedRow, available, move, press, held, back, delta);

    private JournalCommand StepRows(int count, int trackedRow, bool available, int move,
        bool press, bool held, bool back, float delta)
    {
        if (!Details)
        {
            if (press && !back && !waitRelease)
            {
                Focused = Details = waitRelease = true;
                Row = trackedRow >= 0 ? trackedRow : 0;
                return JournalCommand.None;
            }
            return Step(true, false, press, held, back, delta);
        }
        if (back || (move != 0 && !waitRelease))
        {
            if (back) Details = false;
            else Row = Math.Clamp(Row + move, 0, count);
            waitRelease = held;
            Progress = 0;
            holding = false;
            return JournalCommand.None;
        }
        if (Row < count && !available)
        {
            bool reject = press && !waitRelease;
            waitRelease = held;
            holding = false;
            Progress = 0;
            return reject ? JournalCommand.Reject : JournalCommand.None;
        }
        return Step(Row == count, Row == trackedRow, press, held, false, delta);
    }

    internal void Reset()
    {
        RejectionTime = float.PositiveInfinity;
        Row = 0;
        Focused = Details = waitRelease = holding = false;
        Progress = 0;
    }

    internal JournalCommand Step(bool feast, bool tracked, bool press, bool held, bool back, float delta)
    {
        if (back)
        {
            if (!Details) Reset();
            else { Details = false; waitRelease = held; }
        }
        else if (!Focused)
        {
            if (press) Focused = waitRelease = true;
        }
        else if (waitRelease || !held && !press)
        {
            waitRelease = held;
            holding = false;
            Progress = 0;
        }
        else if (feast)
        {
            if (press) { Details = !Details; waitRelease = true; }
        }
        else if (tracked)
        {
            if (press) { holding = false; Progress = 0; waitRelease = true; return JournalCommand.Stop; }
        }
        else
        {
            if (press) { holding = true; stopping = false; Progress = 0; }
            if (holding && stopping != tracked) Reset();
            if (holding && held)
            {
                Progress = Math.Min(1, Progress + Math.Min(.05f, delta) / HoldSeconds);
                if (Progress >= 1)
                {
                    holding = false;
                    waitRelease = true;
                    return JournalCommand.Start;
                }
            }
        }
        return JournalCommand.None;
    }

    internal static string Key(string name) => name switch
    {
        "Return" or "KeypadEnter" => "Enter",
        _ => name
    };

    internal static string Prompt(string key, bool feast, bool tracked, bool details = false)
        => details ? $"按（{Key(key)}）返回" : feast ? $"按（{Key(key)}）来查看任务详情"
            : tracked ? $"按（{Key(key)}）来取消追踪此任务" : $"长按（{Key(key)}）来追踪此任务";

    internal bool ShowingRejection => Details && RejectionTime < 1.6f;

    internal string Hint(QuestTrackingInfo info)
        => info.GourmandGuide ? ShowingRejection ? "前置不满足" : info.Instructions
            : Focused && !Details && info.Target?.RequiredAbilities.Count > 0
            ? "需要：" + string.Join("、", info.Target.RequiredAbilities) : "";

    internal static float ContentScale(float depth)
        => depth > 8.7f ? 8.7f / depth : 1f;

    internal static readonly (string Item, string Name, string[] Tools, string[] Labels,
        string[] Enemies, string[] Monsters, string Area)[] Rows =
    {
        ("Enemy Morsel Seared", "烤焦", new[] { "Pimpilo", "Flintstone", "Wisp Lantern", "Lightning Rod", "Zap Imbuement" },
            new[] { "爆燃囊", "燧石板", "灵火提灯", "电枢球", "伏特丝" },
            new[] { "Bone Goomba" }, new[] { "颅潜虫" }, "髓骨洞窟"),
        ("Enemy Morsel Shredded", "切碎", new[] { "Cogwork Saw", "Brolly Spike", "Conch Drill", "Screw Attack" },
            new[] { "机轮刃", "锯齿环", "螺切刃", "掘洞钻" },
            new[] { "Bone Goomba", "Bone Goomba Large" }, new[] { "颅潜虫", "颅蛮虫" }, "髓骨洞窟"),
        ("Enemy Morsel Speared", "穿透", new[] { "Harpoon", "Sting Shard", "Extractor" },
            new[] { "长针", "蜇刺碎片", "储液针管" },
            new[] { "Mitefly" }, new[] { "飞蚀螨" }, "灰沼")
    };
}
