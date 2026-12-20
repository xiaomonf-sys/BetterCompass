using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace BetterCompass;

internal sealed class Settings : IMinimapSettings
{
    private sealed class ConfigurationManagerAttributes
    {
        public string DispName;
        public string ButtonText;
        public int? Order;
        public bool? ReadOnly;
        public bool? HideDefaultButton;
        public Action ActionButton;
        public Func<bool> VisibleWhen;
    }

    private readonly ConfigFile config;
    private readonly string filterStorePath;
    private readonly HashSet<CollectibleCategory> hiddenCategories = new HashSet<CollectibleCategory>();
    private int filterRevision;

    internal readonly ConfigEntry<bool> Enabled, ForceMinimap, Snap, ShowCocoon;
    internal readonly ConfigEntry<int> Width, Height, X, Y, SnapDistance, Zoom, Opacity, MarkerSize;
    internal readonly ConfigEntry<KeyCode> MenuKey, ZoomIn, ZoomOut, DragModifier;

    internal readonly ConfigEntry<bool> ShowAllFishingWaters;
    internal readonly ConfigEntry<bool> ShowCollectibles, ShowAllCollectibles;
    internal readonly ConfigEntry<bool> ShowPrerequisiteItems;
    internal readonly ConfigEntry<string> CollectiblesMenu;
    internal event Action OpenCollectiblesMenuRequested;

    internal Settings(ConfigFile config)
    {
        this.config = config;
        filterStorePath = Path.Combine(Paths.ConfigPath, "BetterCompass.CollectibleFilters.txt");

        MenuKey = config.Bind("Menu", "Menu Key", KeyCode.F6,
            new ConfigDescription("设置打开或关闭配置菜单的按键，在主菜单、暂停菜单或游玩时均可使用。",
                null, new ConfigurationManagerAttributes
                {
                    DispName = "打开菜单快捷键",
                    VisibleWhen = CompassMenu.UseBuiltInMenu
                }));

        // Both supported ModMenu versions generate controls from these ordinary BepInEx entries.
        Enabled = config.Bind("Minimap", "Enabled", true,
            new ConfigDescription("Show the minimap when the active character wears their compass.",
                null, new ConfigurationManagerAttributes { Order = 2 }));
        ForceMinimap = config.Bind("Minimap", "Force Minimap", false,
            new ConfigDescription(
                "无需装备指南针，探索时始终显示小地图和当前位置。",
                null,
                new ConfigurationManagerAttributes
                {
                    DispName = "　强制开启小地图",
                    Order = 1,
                    VisibleWhen = () => Enabled.Value,
                }));
        Opacity = Int(config, "Opacity", MinimapLayout.OpacityDefault, MinimapLayout.OpacityMin, MinimapLayout.OpacityMax, "Opacity of the entire minimap HUD (%).");
        ShowCocoon = config.Bind("Minimap", "Show Cocoon", true, "Mark the death cocoon when it is in the current map region.");
        Width = Int(config, "Width", MinimapLayout.WidthDefault, MinimapLayout.WidthMin, MinimapLayout.WidthMax, "Panel width in pixels at 1080p.");
        Height = Int(config, "Height", MinimapLayout.HeightDefault, MinimapLayout.HeightMin, MinimapLayout.HeightMax, "Panel height in pixels at 1080p.");
        X = Int(config, "Position X", 100, 0, 100, "Horizontal position: 0 = left, 100 = right.");
        Y = Int(config, "Position Y", 0, 0, 100, "Vertical position: 0 = top, 100 = bottom.");
        Snap = config.Bind("Minimap", "Snap to Edges", true, "Snap near an edge, keeping a screen margin.");
        SnapDistance = Int(config, "Snap Distance", MinimapLayout.SnapDefault, 0, MinimapLayout.SnapMax, "Distance from an inset edge that triggers snap, in pixels at 1080p.");
        Zoom = Int(config, "Zoom", MinimapLayout.ZoomDefault, MinimapLayout.ZoomMin, MinimapLayout.ZoomMax, "Map magnification (%). The character portrait keeps its size.");
        MarkerSize = Int(config, "Custom Marker Size", 80, 40, 160, "Size of custom map markers (% of vanilla vendor pin size).");
        ZoomIn = config.Bind("Minimap", "Zoom In Key", KeyCode.Equals, "Increase map zoom by 15 percentage points.");
        ZoomOut = config.Bind("Minimap", "Zoom Out Key", KeyCode.Minus, "Decrease map zoom by 15 percentage points.");
        DragModifier = config.Bind("Minimap", "Drag Modifier Key", KeyCode.LeftAlt,
            "Hold to reveal/unlock the pointer in gameplay. With a visible pointer, left-drag the minimap to move it.");

        ShowAllFishingWaters = config.Bind("钓鱼", "Show All Fishing Waters", false,
            new ConfigDescription("在大地图和小地图上显示当前区域的全部可钓水域。",
                null, new ConfigurationManagerAttributes { DispName = "显示全部水域", Order = 20 }));

        ShowCollectibles = config.Bind("Collectibles", "Show Collectibles", false,
            new ConfigDescription(
                "显示已探索区域的未收集物品。已接取任务的收集目标也会显示在已购地图的虚线区域。",
                null,
                new ConfigurationManagerAttributes
                {
                    DispName = "收集品显示",
                    Order = 20,
                }));

        ShowAllCollectibles = config.Bind("Collectibles", "Show All Collectibles", false,
            new ConfigDescription(
                "无需开图或探索即可显示未收集物品和未救出的跳蚤。包含前置未满足的物品，仍按分类筛选。",
                null,
                new ConfigurationManagerAttributes
                {
                    DispName = "　显示所有收集品",
                    Order = 19,
                    VisibleWhen = () => ShowCollectibles.Value,
                }));

        ShowPrerequisiteItems = config.Bind("Collectibles", "Show Prerequisite Items", false,
            new ConfigDescription(
                "已探索区域内，未满足任务或剧情前置的物品也会显示。红圈表示前置未满足，绿圈表示已满足。仍按分类筛选。",
                null,
                new ConfigurationManagerAttributes
                {
                    DispName = "显示已探索区域的所有物品",
                    Order = 15,
                    VisibleWhen = () => ShowCollectibles.Value,
                }));

        CollectiblesMenu = config.Bind("Collectibles", "Collectibles Menu", "",
            new ConfigDescription(
                "打开双栏收集品筛选菜单，自由选择哪些收集品在地图上显示或隐藏。",
                null,
                new ConfigurationManagerAttributes
                {
                    DispName = "收集品菜单",
                    ButtonText = "打开收集品菜单",
                    Order = 10,
                    ReadOnly = true,
                    HideDefaultButton = true,
                    VisibleWhen = () => ShowCollectibles.Value,
                    ActionButton = () => OpenCollectiblesMenuRequested?.Invoke(),
                }));

        LoadFilters();
    }

    internal sealed class MenuItem
    {
        internal readonly ConfigEntryBase Entry;
        internal readonly string Label, Group, Help;
        internal readonly Func<bool> VisibleWhen;
        internal readonly Action Click;
        internal bool Visible => VisibleWhen == null || VisibleWhen();

        internal MenuItem(ConfigEntryBase entry, string label, string group = null)
        {
            Help = entry.Definition.Key switch
            {
                "Enabled" => "当前角色装备指南针时，显示小地图。",
                "Width" => "小地图面板的横向尺寸，以 1080p 下的像素计。",
                "Height" => "小地图面板的纵向尺寸，以 1080p 下的像素计。",
                "Position X" => "0 为左边缘，100 为右边缘。",
                "Position Y" => "0 为上边缘，100 为下边缘。",
                "Zoom" => "按百分比缩放地图内容，角色图标保持原大小。",
                "Zoom In Key" => "每次将地图放大 15 个百分点。",
                "Zoom Out Key" => "每次将地图缩小 15 个百分点。",
                "Drag Modifier Key" => "正常游玩时按住此键显示鼠标，再左键拖动小地图；游戏预览中可直接拖动。",
                "Snap to Edges" => "靠近屏幕边缘时吸附，并保留一段边距。",
                "Snap Distance" => "离面板可达边缘多近时触发吸附，以 1080p 下的像素计。",
                "Opacity" => "调整整张小地图的不透明度，数值越大越清晰。",
                "Show Cocoon" => "当死亡茧位于当前地图区域时，在小地图上显示其位置。",
                "Custom Marker Size" => "按原版商贩图标大小的百分比调整自定义标记。",
                _ => entry.Description.Description
            };
            Entry = entry;
            Group = group;
            Label = label;
            foreach (var tag in entry.Description.Tags)
                if (tag is ConfigurationManagerAttributes attributes)
                {
                    VisibleWhen = attributes.VisibleWhen;
                    Click = attributes.ActionButton;
                    Label = attributes.ButtonText ?? attributes.DispName?.Trim() ?? label;
                }
        }
    }

    internal MenuItem[] MenuItems() => new MenuItem[]
    {
        new(MenuKey, null, "菜单"),
        new(ShowCollectibles, null, "收集品"),
        new(ShowAllCollectibles, null),
        new(ShowPrerequisiteItems, null),
        new(CollectiblesMenu, null),
        new(ShowAllFishingWaters, null, "钓鱼"),
        new(Enabled, "启用小地图", "小地图"),
        new(ForceMinimap, null),
        new(Width, "宽度"),
        new(Height, "高度"),
        new(Zoom, "缩放倍率"),
        new(X, "水平位置"),
        new(Y, "垂直位置"),
        new(MarkerSize, "自定义标记大小"),
        new(DragModifier, "拖动修饰键"),
        new(Opacity, "不透明度"),
        new(ShowCocoon, "显示死亡茧"),
        new(SnapDistance, "吸附距离"),
        new(Snap, "边缘吸附"),
        new(ZoomIn, "放大快捷键"),
        new(ZoomOut, "缩小快捷键")
    };

    internal void Set<T>(ConfigEntry<T> entry, T value)
    {
        if (EqualityComparer<T>.Default.Equals(entry.Value, value)) return;
        entry.Value = value;
        if (!config.SaveOnConfigSet) config.Save();
    }

    internal void ToggleCollectibleSwitch(ConfigEntry<bool> entry) => Set(entry, !entry.Value);

    internal bool IsCategoryEnabled(CollectibleCategory category) => !hiddenCategories.Contains(category);

    internal void SetCategoryEnabled(CollectibleCategory category, bool enabled)
    {
        bool changed = enabled ? hiddenCategories.Remove(category) : hiddenCategories.Add(category);
        if (changed)
        {
            filterRevision++;
            SaveFilters();
        }
    }

    internal void SetAllCategoriesEnabled(bool enabled)
    {
        bool changed;
        if (enabled)
        {
            changed = hiddenCategories.Count > 0;
            hiddenCategories.Clear();
        }
        else
        {
            changed = false;
            foreach (CollectibleCategory cat in Enum.GetValues(typeof(CollectibleCategory)))
            {
                if (hiddenCategories.Add(cat))
                    changed = true;
            }
        }
        if (changed)
        {
            filterRevision++;
            SaveFilters();
        }
    }

    internal int CollectibleConfigSignature()
    {
        int mask = ShowCollectibles.Value ? 1 : 0;
        if (ShowPrerequisiteItems.Value) mask |= 1 << 1;
        if (ShowAllCollectibles.Value) mask |= 1 << 2;
        int bit = 3;
        foreach (CollectibleCategory cat in Enum.GetValues(typeof(CollectibleCategory)))
        {
            if (!hiddenCategories.Contains(cat))
                mask |= 1 << bit;
            bit++;
        }
        return mask ^ (filterRevision << 26);
    }

    private void LoadFilters()
    {
        hiddenCategories.Clear();
        try
        {
            if (!File.Exists(filterStorePath))
                return;
            foreach (var raw in File.ReadAllLines(filterStorePath, Encoding.UTF8))
            {
                var line = raw?.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#"))
                    continue;
                if (Enum.TryParse<CollectibleCategory>(line, ignoreCase: true, out var cat))
                    hiddenCategories.Add(cat);
            }
        }
        catch
        {
            // Ignore malformed filter file; default to showing all categories.
        }
    }

    private void SaveFilters()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("# BetterCompass hidden collectible categories (one per line)");
            foreach (CollectibleCategory cat in Enum.GetValues(typeof(CollectibleCategory)))
            {
                if (hiddenCategories.Contains(cat))
                    sb.AppendLine(cat.ToString());
            }
            File.WriteAllText(filterStorePath, sb.ToString(), Encoding.UTF8);
        }
        catch
        {
            // Non-fatal if config directory is read-only.
        }
    }

    private static ConfigEntry<int> Int(ConfigFile config, string key, int value, int min, int max, string help) =>
        config.Bind("Minimap", key, value, new ConfigDescription(help, new AcceptableValueRange<int>(min, max)));

    int IMinimapSettings.Width => Width.Value;
    int IMinimapSettings.Height => Height.Value;
    int IMinimapSettings.X => X.Value;
    int IMinimapSettings.Y => Y.Value;
    int IMinimapSettings.Zoom => Zoom.Value;
    int IMinimapSettings.Opacity => Opacity.Value;
    int IMinimapSettings.SnapDistance => SnapDistance.Value;
    bool IMinimapSettings.Snap => Snap.Value;
    KeyCode IMinimapSettings.ZoomIn => ZoomIn.Value;
    KeyCode IMinimapSettings.ZoomOut => ZoomOut.Value;
    KeyCode IMinimapSettings.DragModifier => DragModifier.Value;

    void IMinimapSettings.SaveZoom(int zoom)
    {
        Zoom.Value = zoom;
        if (!config.SaveOnConfigSet)
            config.Save();
    }

    void IMinimapSettings.SavePosition(Vector2Int position)
    {
        if (position.x == X.Value && position.y == Y.Value)
            return;
        bool automatic = config.SaveOnConfigSet;
        config.SaveOnConfigSet = false;
        try
        {
            X.Value = position.x;
            Y.Value = position.y;
        }
        finally { config.SaveOnConfigSet = automatic; }
        config.Save();
    }
}
