using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;

namespace BetterCompass;

internal sealed class CompassEdits
{
    // Settings and SettingChanged are live. Only filesystem writes are batched during a drag or edit.
    private const float SaveInterval = 0.20f;
    private readonly Action<string> log;
    private readonly Action<string> notify;
    private readonly Func<float> clock;
    private readonly HashSet<ConfigFile> pending = new();
    private float nextSave;

    internal CompassEdits(Action<string> log, Action<string> notify, Func<float> clock)
    {
        this.log = log;
        this.notify = notify;
        this.clock = clock;
    }

    internal void Set(ConfigEntryBase entry, object value, bool burst = false)
    {
        var file = entry.ConfigFile;
        try
        {
            if (!SameValue(entry.BoxedValue, value))
            {
                // Reject values a custom converter cannot persist before notifying plugin listeners.
                TomlTypeConverter.ConvertToString(value, entry.SettingType);
                var previous = file.SaveOnConfigSet;
                file.SaveOnConfigSet = false;
                try { entry.BoxedValue = value; }
                finally { file.SaveOnConfigSet = previous; }
                if (pending.Count == 0 || float.IsPositiveInfinity(nextSave))
                    nextSave = clock() + SaveInterval;
                pending.Add(file);
            }
        }
        catch (Exception ex)
        {
            log($"Cannot update {entry.Definition}: {ex}");
            notify($"无法修改「{entry.Definition.Key}」，请查看 BepInEx 日志。");
        }
        if (!burst) Flush();
    }

    internal void Tick()
    {
        if (pending.Count != 0 && clock() >= nextSave)
            Flush();
    }

    internal static bool SameValue(object a, object b)
    {
        try { return Equals(a, b); }
        catch { return ReferenceEquals(a, b); }
    }

    internal static string[] SearchTerms(string query) =>
        query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

    internal static bool MatchesTerms(string text, string[] terms) =>
        terms.All(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);

    internal void Flush()
    {
        if (pending.Count == 0) return;
        var failed = false;
        foreach (var file in pending.ToArray())
        {
            try
            {
                // BepInEx opens the output before serializing the entries. A bad converter
                // must not truncate the existing config or drop the other settings in it.
                foreach (var entry in ((IDictionary<ConfigDefinition, ConfigEntryBase>)file).Values)
                    entry.GetSerializedValue();
                file.Save();
                pending.Remove(file);
            }
            catch (Exception ex)
            {
                if (!float.IsPositiveInfinity(nextSave)) log($"Cannot save {file.ConfigFilePath}: {ex}");
                failed = true;
            }
        }
        if (failed) notify("配置已在本次运行中修改，但写入文件失败。请检查日志和写入权限。");
        nextSave = float.PositiveInfinity;
    }

}
