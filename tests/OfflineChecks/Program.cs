using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using BetterCompass;
using UnityEngine;

if (args.Length != 2)
    throw new ArgumentException("Usage: OfflineChecks <SS DLL> <Silksong directory>");

void Check(bool truth, string name)
{
    if (!truth)
        throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}
static bool Near(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 0.0001f;

GamepadChecks.Run(Check);
var cursorState = new MapCursorState();
bool cursorVisible = false;
var cursorMode = CursorLockMode.Locked;
void Request(CursorUser user, bool held) => cursorState.Set(user, held, ref cursorVisible, ref cursorMode);
void Finish() => cursorState.Finish(ref cursorVisible, ref cursorMode);
Request(CursorUser.Fishing, false);
Finish();
Check(!cursorVisible && cursorMode == CursorLockMode.Locked &&
    !cursorState.CanInteract(false, true, false, CursorLockMode.None) &&
    !cursorState.CanInteract(true, true, true, CursorLockMode.Locked) &&
    !cursorState.CanInteract(true, false, true, CursorLockMode.None), "hidden, locked or unfocused map cannot hit water");
Request(CursorUser.Minimap, true);
Request(CursorUser.Fishing, true);
Request(CursorUser.Vendor, true);
Request(CursorUser.Markers, true);
Request(CursorUser.Minimap, false);
Request(CursorUser.Markers, false);
Request(CursorUser.Vendor, false);
Request(CursorUser.Fishing, true);
Check(cursorState.CanInteract(true, true, cursorVisible, cursorMode) &&
    !cursorState.CanInteract(false, true, cursorVisible, cursorMode), "popup retains shared cursor without leaking stale hover");
Request(CursorUser.Fishing, false);
Finish();
Check(!cursorVisible && cursorMode == CursorLockMode.Locked, "last release restores original cursor");
cursorVisible = true;
cursorMode = CursorLockMode.Confined;
Request(CursorUser.Fishing, true);
Request(CursorUser.Fishing, false);
Finish();
Check(cursorMode == CursorLockMode.Confined && cursorState.CanInteract(false, true, cursorVisible, cursorMode),
    "external visible cursor remains usable without takeover");
cursorVisible = false;
Request(CursorUser.Fishing, true);
cursorMode = CursorLockMode.Locked;
Request(CursorUser.Fishing, false);
Finish();
Check(cursorMode == CursorLockMode.Locked, "external relock wins over snapshot");

cursorVisible = false;
Request(CursorUser.Minimap, true);
Finish();
Check(cursorState.CaptureVisibility(false) && cursorState.CaptureLock(CursorLockMode.Locked),
    "vanilla Update cannot hide or relock the leased cursor");
cursorState.BeginFrame();
Request(CursorUser.Minimap, false);
Check(cursorVisible && cursorMode == CursorLockMode.None && cursorState.Held &&
    !cursorState.CanInteract(true, true, cursorVisible, cursorMode), "handoff gap neither relocks nor accepts stale clicks");
Request(CursorUser.Markers, true);
Finish();
Check(cursorVisible && cursorMode == CursorLockMode.None && cursorState.Held, "map wheel inherits minimap cursor");
Check(cursorState.CaptureVisibility(true) && cursorState.CaptureLock(CursorLockMode.None), "pause menu intent captured");
cursorState.BeginFrame();
Finish();
Check(!cursorState.Held && cursorVisible && cursorMode == CursorLockMode.None, "release honors latest menu intent");
Request(CursorUser.Vendor, true);
cursorState.CaptureLock(CursorLockMode.Locked);
cursorState.CaptureVisibility(false);
cursorState.BeginFrame();
Finish();
Check(!cursorVisible && cursorMode == CursorLockMode.Locked, "controller switch overrides visible initial snapshot");
Request(CursorUser.Fishing, true);
cursorState.LoseFocus();
Check(!cursorState.Held && !cursorState.CaptureVisibility(false) && !cursorState.CaptureLock(CursorLockMode.Locked),
    "Alt-Tab drops all leases and immediately returns control to the game");
cursorVisible = false;
cursorMode = CursorLockMode.Locked;
cursorState.BeginFrame();
Finish();
Check(!cursorVisible && cursorMode == CursorLockMode.Locked && !cursorState.Held, "focus return without Alt cannot summon cursor");
Request(CursorUser.Minimap, true);
Check(cursorVisible && cursorMode == CursorLockMode.None, "fresh Alt after refocus reacquires cursor");

var screen = MinimapLayout.ScreenBounds(new Rect(0, 0, 1920, 1080), new Rect(160, 0, 1600, 1080));
float scale = MinimapLayout.PixelScale(screen);
var panel = new PanelPlacement(screen, new Vector2(300, 218), scale, 36);
var topRight = panel.FromSettings(100, 0);
var bottomLeft = panel.FromSettings(0, 100);
Check(Near(topRight.position, new Vector2(1438, 840)) && Near(bottomLeft.position, new Vector2(182, 22)),
    "1080p panel size and safe/camera inset");
foreach (var test in new[]
{
    (new Vector2(10, 300), new Vector2(0, 300)),
    (new Vector2(1240, 300), new Vector2(1256, 300)),
    (new Vector2(400, 20), new Vector2(400, 0)),
    (new Vector2(400, 800), new Vector2(400, 818))
})
{
    var rect = panel.At(bottomLeft.position + test.Item1, out bool snapped);
    Check(snapped && Near(rect.position, bottomLeft.position + test.Item2), $"snap on axis at {test.Item2}");
    var saved = panel.ToSettings(rect, 50, 50);
    Check(Near(panel.FromSettings(saved.x, saved.y).position, rect.position) ||
        (panel.FromSettings(saved.x, saved.y).position - rect.position).sqrMagnitude < 49, "drag round-trip");
}
var unsnapped = new PanelPlacement(screen, new Vector2(300, 218), scale, 0);
Check(Near(unsnapped.At(bottomLeft.position + new Vector2(5, 10), out bool magnet).position,
    bottomLeft.position + new Vector2(5, 10)) && !magnet, "snap disabled");
var settings = new ZoomProbe();
settings.StepZoom(1);
Check(settings.Zoom == 115, "zoom advances 15 points");
settings.StepZoom(100);
Check(settings.Zoom == 250, "zoom upper clamp");
settings.StepZoom(-100);
Check(settings.Zoom == 50, "zoom lower clamp");
settings.StepZoom(-1);
Check(settings.Writes == 3, "clamped zoom does not save unchanged settings");

var motion = new MinimapMotion();
motion.Step(Vector2.zero, 27, 1f / 60, false);
var target = new Vector2(10, 0);
var step = motion.Step(target, 27, 1f / 60, false);
Check(step.x > 0 && step.x < target.x, "same-room follow interpolates");
Check(Near(motion.Step(target, 27, 1f / 60, true), target), "room change snaps instantly");

var ssRoot = Path.GetFullPath(args[1]);
var ssContext = new GameContext(Path.Combine(ssRoot, "BepInEx", "core"),
    Path.Combine(ssRoot, "Hollow Knight Silksong_Data", "Managed"));
var ss = ssContext.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
QuestChecks.Run(ss, Check);
FishingChecks.Run(Check);
var refs = ss.GetReferencedAssemblies();
Check(refs.All(r => ssContext.LoadFromAssemblyName(r) != null), $"{ss.GetName().Name}: resolve direct assembly references");
Check(!refs.Any(r => r.Name!.Contains("ModMenu") || r.Name!.Contains("KnightInSilkSong") || r.Name == "Knight"),
    $"{ss.GetName().Name}: no integration assembly references");

var plugin = ss.GetType("BetterCompass.BetterCompassPlugin", true)!;
var deps = plugin.GetCustomAttributesData().Where(a => a.AttributeType.FullName == "BepInEx.BepInDependency").ToArray();
Check(deps.Length == 2 && deps.All(a => Convert.ToInt32(a.ConstructorArguments[1].Value) == 2),
    "Silksong: both BepInEx dependencies are SoftDependency");
Check(ss.GetManifestResourceNames().Order(StringComparer.Ordinal).SequenceEqual(new[] { "BetterCompass.Cocoon.png", "BetterCompass.Knight.png", "BetterCompass.fishing_tab_icon.png" }),
    "Silksong: portrait, cocoon and fishing tab are embedded");
var scratch = Directory.CreateTempSubdirectory("BetterCompass-");
try
{
    var loader = ssContext.LoadFromAssemblyName(new AssemblyName("BepInEx"));
    loader.GetType("BepInEx.Paths")!.GetMethod("SetExecutablePath", BindingFlags.Static | BindingFlags.NonPublic)!
        .Invoke(null, new object?[] { Path.Combine(scratch.FullName, "Fixture.exe"), null, null, null });
    var configType = loader.GetType("BepInEx.Configuration.ConfigFile")!;
    var modelType = ss.GetType("BetterCompass.Settings")!;
    const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
    object LoadSettings()
    {
        var file = Activator.CreateInstance(configType, Path.Combine(scratch.FullName, "test.cfg"), false)!;
        return Activator.CreateInstance(modelType, members, null, new[] { file }, null)!;
    }
    var model = LoadSettings();
    object Entry(string name) => modelType.GetField(name, members)!.GetValue(model)!;
    FishingChecks.CheckSetting(Entry("ShowAllFishingWaters"), Check);
    var master = Entry("ShowCollectibles");
    var all = Entry("ShowAllCollectibles");
    bool Value(object entry) => (bool)entry.GetType().GetProperty("Value")!.GetValue(entry)!;
    int Signature() => (int)modelType.GetMethod("CollectibleConfigSignature", members)!.Invoke(model, null)!;
    void Toggle(object entry) => modelType.GetMethod("ToggleCollectibleSwitch", members)!.Invoke(model, new[] { entry });
    Func<bool> Visibility(object entry)
    {
        var description = entry.GetType().GetProperty("Description")!.GetValue(entry)!;
        var tag = ((object[])description.GetType().GetProperty("Tags")!.GetValue(description)!).Single();
        return (Func<bool>)tag.GetType().GetField("VisibleWhen")!.GetValue(tag)!;
    }
    var standalone = ss.GetType("BetterCompass.CompassMenu", true)!;
    const BindingFlags statics = BindingFlags.NonPublic | BindingFlags.Static;
    bool Needed(params string[] ids) => (bool)standalone.GetMethod("Needed", statics)!
        .Invoke(null, new object[] { new Func<string, bool>(ids.Contains) })!;
    Check(!Needed("local.silksong.modmenu", "org.silksong-modding.modmenu") && Needed() && Needed("unrelated") && !Needed("org.silksong-modding.modmenu") &&
        !Needed("local.silksong.modmenu"), "standalone only without either ModMenu");
    bool OpenRequest(bool focused, bool transition, bool key, bool click) =>
        (bool)standalone.GetMethod("ShouldOpen", statics)!.Invoke(null, new object[] { focused, transition, key, click })!;
    Check(OpenRequest(true, false, true, false) && OpenRequest(true, false, false, true) &&
        OpenRequest(true, false, true, true) && !OpenRequest(true, false, false, false) &&
        !OpenRequest(false, false, true, true) && !OpenRequest(true, true, true, true),
        "shortcut independent of pause, entry and alpha; click shares focus/transition gate");
    bool F9Down(KeyCode key) => key == KeyCode.F9;
    Check(!MenuShortcut.Pressed(KeyCode.F6, false, F9Down) &&
        !MenuShortcut.Pressed(KeyCode.F9, true, F9Down) &&
        !MenuShortcut.Pressed(KeyCode.F9, false, _ => false) &&
        MenuShortcut.Pressed(KeyCode.F9, false, F9Down),
        "capture consumes the binding press; only a fresh custom key-down toggles");
    Check(!MenuShortcut.Pressed(KeyCode.None, false, _ => throw new Exception("polled None")) &&
        OpenRequest(true, false, false, true) && MenuShortcut.Name(KeyCode.None) == "" &&
        MenuShortcut.ReturnHint(KeyCode.None) == "Esc 返回" &&
        MenuShortcut.ReturnHint(KeyCode.F6) == "F6 / Esc 返回" &&
        MenuShortcut.ReturnHint(KeyCode.LeftControl) == "L Ctrl / Esc 返回",
        "None leaves click and Esc; hints track the compact keycap");
    string Back(bool binding, bool child) => standalone.GetMethod("Back", statics)!
        .Invoke(null, new object[] { binding, child })!.ToString()!;
    Check(Back(true, true) == "CancelBinding" && Back(true, false) == "CancelBinding" &&
        Back(false, true) == "CloseCollectibles" && Back(false, false) == "ReturnToPause",
        "Escape cancels capture before child before settings");
    var items = (object[])modelType.GetMethod("MenuItems", members)!.Invoke(model, null)!;
    object? ItemField(object item, string field) => item.GetType().GetField(field, members)!.GetValue(item);
    var bindings = items.ToDictionary(i => ItemField(i, "Entry")!);
    var fields = modelType.GetFields(members).Where(f => f.FieldType.IsGenericType &&
        f.FieldType.GetGenericTypeDefinition().FullName == "BepInEx.Configuration.ConfigEntry`1").ToArray();
    Check(items.Length == 21 && fields.Length == items.Length && fields.All(f => bindings.ContainsKey(f.GetValue(model)!)),
        "one standalone row per Settings entry");
    Check(items.Select(i => ItemField(i, "Group")).OfType<string>().SequenceEqual(new[] { "菜单", "收集品", "钓鱼", "小地图" }) &&
        items.All(i => ItemField(i, "Label") is string s && s.Any(c => c >= '一' && c <= '龥') && !s.Contains('(') && !s.Contains('（')),
        "standalone groups and Chinese labels");
    Check(items.All(i => ItemField(i, "Help") is string help && help.Any(c => c >= '一' && c <= '龥') &&
        !System.Text.RegularExpressions.Regex.IsMatch(help, @"[（(][a-zA-Z]")), "Chinese inline help for every row");
    Check(items.Count(i => ItemField(i, "Click") is Action) == 1 &&
        items.Skip(1).Count(i => ItemField(i, "VisibleWhen") is Func<bool>) == 4, "one action and four linked rows");
    var requested = 0;
    Action onCollectibles = () => requested++;
    modelType.GetEvent("OpenCollectiblesMenuRequested", members)!.GetAddMethod(true)!.Invoke(model, new object[] { onCollectibles });
    ((Action)ItemField(bindings[Entry("CollectiblesMenu")], "Click")!)();
    Check(requested == 1, "action dispatches exactly one collectible menu request");
    bool Shown(string name)
    {
        var item = bindings[Entry(name)];
        return (bool)item.GetType().GetProperty("Visible", members)!.GetValue(item)!;
    }
    string[] children = { "ShowAllCollectibles", "ShowPrerequisiteItems", "CollectiblesMenu" };
    Check(children.All(n => !Shown(n)) && Shown("ForceMinimap"), "standalone default dependencies");
    Toggle(master);
    Check(children.All(Shown) && ItemField(bindings[Entry("CollectiblesMenu")], "Click") is Action,
        "collectible toggles and action follow master");
    Toggle(master);
    Check(children.All(n => !Shown(n)), "all collectible children hide again");
    var enabled = Entry("Enabled");
    var force = Entry("ForceMinimap");
    var forceVisible = Visibility(force);
    var actual = items.Select(i => ItemField(i, "Entry")!).ToArray();
    var expected = new[] { "ShowCollectibles", "ShowAllCollectibles", "ShowPrerequisiteItems", "CollectiblesMenu",
        "ShowAllFishingWaters", "Enabled", "ForceMinimap", "Width", "Height", "Zoom", "X", "Y", "MarkerSize",
        "DragModifier", "Opacity", "ShowCocoon", "SnapDistance", "Snap", "ZoomIn", "ZoomOut" };
    var menuKey = Entry("MenuKey");
    var keyValue = menuKey.GetType().GetProperty("Value")!;
    var defaultKey = menuKey.GetType().GetProperty("DefaultValue")!.GetValue(menuKey)!;
    Check(actual[0] == menuKey && keyValue.PropertyType.FullName == "UnityEngine.KeyCode" &&
        defaultKey.ToString() == "F6" && Equals(keyValue.GetValue(menuKey), defaultKey) &&
        ItemField(items[0], "Label") as string == "打开菜单快捷键" &&
        ItemField(items[0], "Help") as string == "设置打开或关闭配置菜单的按键，在主菜单、暂停菜单或游玩时均可使用。" &&
        Shown("MenuKey"), "first row: MenuKey defaults to F6 with Chinese help");
    foreach (var value in new[] { "F9", "None", "F6" })
    {
        keyValue.SetValue(menuKey, value == "F6" ? defaultKey : Enum.Parse(keyValue.PropertyType, value));
        var reloaded = modelType.GetField("MenuKey", members)!.GetValue(LoadSettings());
        Check(keyValue.GetValue(reloaded)!.ToString() == value, "MenuKey saved and reloaded: " + value);
    }
    var registry = (System.Collections.IDictionary)loader.GetType("BepInEx.Bootstrap.Chainloader")!
        .GetProperty("PluginInfos")!.GetValue(null)!;
    foreach (var id in new[] { "org.silksong-modding.modmenu", "local.silksong.modmenu" })
    {
        registry.Add(id, null);
        try { Check(!Visibility(menuKey)() && !Shown("MenuKey"), "MenuKey hidden with " + id); }
        finally { registry.Remove(id); }
    }
    Check(actual.Skip(1).SequenceEqual(expected.Select(Entry)) &&
        items.Select((item, index) => (item, index)).Where(x => ItemField(x.item, "Group") != null)
            .Select(x => x.index).SequenceEqual(new[] { 0, 1, 5, 6 }), "standalone exact order and section boundaries");
    var menuPath = Path.Combine(ssRoot, "BepInEx", "plugins", "ModMenu", "ModMenu.dll");
    if (File.Exists(menuPath + ".disabled")) menuPath += ".disabled";
    if (File.Exists(menuPath))
    {
        using var stream = File.OpenRead(menuPath);
        var menu = ssContext.LoadFromStream(stream);
        var spec = menu.GetType("ModMenu.SettingSpec", true)!;
        var rank = menu.GetType("ModMenu.MenuView", true)!.GetMethod("CompassOrder", BindingFlags.Static | BindingFlags.NonPublic)!;
        var rows = modelType.GetFields(members).Where(f => f.FieldType.IsGenericType &&
            f.FieldType.GetGenericTypeDefinition().FullName == "BepInEx.Configuration.ConfigEntry`1")
            .Select(f => f.GetValue(model)!).Select(entry =>
            {
                var row = Activator.CreateInstance(spec, members, null, new[] { entry }, null)!;
                object? Field(string name) => spec.GetField(name, members)!.GetValue(row);
                var definition = entry.GetType().GetProperty("Definition")!.GetValue(entry)!;
                string Key(string field) => (string)definition.GetType().GetProperty(field)!.GetValue(definition)!;
                return new { Entry = entry, Section = Key("Section"), Key = Key("Key"), Name = (string?)Field("Name"),
                    Order = (int)Field("Order")!, Rank = (int)rank.Invoke(null, new[] { entry })!,
                    Visible = (Func<bool>?)Field("VisibleWhen") };
            }).OrderByDescending(r => r.Order).ThenBy(r => r.Rank)
            .ThenBy(r => r.Name ?? r.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        Check(rows.Single(r => r.Entry == menuKey).Visible == Visibility(menuKey), "ModMenu reads MenuKey visibility");
        var ordered = rows.Where(r => r.Entry != menuKey).GroupBy(r => r.Section).SelectMany(g => g).ToArray();
        Check(ordered.Select(r => r.Entry).SequenceEqual(actual.Skip(1)) && ordered[6].Visible == forceVisible,
            "ModMenu 20 native rows: " + string.Join(" > ", ordered.Select(r => r.Key)));
    }
    Check(Value(enabled) && !Value(force) && forceVisible(), "Force Minimap defaults off under Enabled");
    var valueProperty = force.GetType().GetProperty("Value")!;
    valueProperty.SetValue(force, true);
    valueProperty.SetValue(enabled, false);
    Check(!forceVisible() && !Shown("ForceMinimap") && Value(force), "disabling the minimap hides but retains Force Minimap");
    valueProperty.SetValue(enabled, true);
    Check(forceVisible() && Shown("ForceMinimap"), "re-enabling the minimap restores the child control");
    var visible = Visibility(all);
    Check(!Value(all) && !visible(), "Show All Collectibles defaults off and follows master visibility");
    Toggle(master);
    int normal = Signature();
    Toggle(all);
    Check(visible() && Value(all) && Signature() != normal, "global mode invalidates overlay immediately");
    Toggle(all);
    Check(Signature() == normal, "switching off restores exploration signature");
    Toggle(all);
    Toggle(master);
    Check(!visible() && Value(all), "master off hides child without clearing it");
    model = LoadSettings();
    Check(Value(Entry("ForceMinimap")) && Value(Entry("Enabled")), "Force Minimap survives config reload");
    Check(!Value(Entry("ShowCollectibles")) && Value(Entry("ShowAllCollectibles")) &&
        File.ReadAllText(Path.Combine(scratch.FullName, "test.cfg")).Contains("Show All Collectibles = true"),
        "BepInEx saves and reloads both switches independently");
}
finally { scratch.Delete(true); }

sealed class GameContext(params string[] roots) : AssemblyLoadContext
{
    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name == "mscorlib" || name.Name == "netstandard" || name.Name == "System" ||
            name.Name!.StartsWith("System.", StringComparison.Ordinal))
            return null;
        foreach (var root in roots)
        {
            var path = Path.GetFullPath(Path.Combine(root, name.Name + ".dll"));
            if (File.Exists(path))
                return LoadFromAssemblyPath(path);
        }
        throw new FileNotFoundException("Assembly is not in the base game or loader directories", name.FullName);
    }
}

sealed class ZoomProbe : IMinimapSettings
{
    public int Width => 300;
    public int Height => 218;
    public int X => 100;
    public int Y => 0;
    public int Zoom { get; private set; } = 100;
    public int Opacity => 92;
    public bool Snap => true;
    public int SnapDistance => 36;
    public KeyCode ZoomIn => KeyCode.Equals;
    public KeyCode ZoomOut => KeyCode.Minus;
    public KeyCode DragModifier => KeyCode.LeftAlt;
    public int Writes { get; private set; }
    public void SavePosition(Vector2Int position) => throw new NotSupportedException();
    public void SaveZoom(int zoom) { Zoom = zoom; Writes++; }
}
