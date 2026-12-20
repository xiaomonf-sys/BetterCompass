using System;
using System.Collections;
using System.IO;
using System.Reflection;

static class Probe
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    public static int Main(string[] args)
    {
        try
        {
            var bep = Assembly.Load("BepInEx");
            string simulated = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "Standalone.exe");
            bep.GetType("BepInEx.Paths", true).GetMethod("SetExecutablePath", PrivateStatic)
                .Invoke(null, new object[] { simulated, null, null, null });
            var plugin = Assembly.LoadFrom(args[0]);
            var characters = plugin.GetType("BetterCompass.Characters", true);
            var instance = Activator.CreateInstance(characters, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { null }, null);
            if ((bool)characters.GetProperty("IsKnight", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(instance))
                throw new Exception("Expected Hornet with an empty registry");
            Console.WriteLine("PASS Unity Mono / BepInEx empty registry: Hornet fallback");
            Activator.CreateInstance(plugin.GetType("BetterCompass.MapData", true), true);
            Console.WriteLine("PASS Unity Mono / HarmonyX: all Silksong MapData bindings initialize");
            var chainloader = bep.GetType("BepInEx.Bootstrap.Chainloader", true);
            var plugins = (IDictionary)chainloader.GetProperty("PluginInfos").GetValue(null);
            var configPath = Path.Combine(Path.GetDirectoryName(simulated), "OfflineProbe.cfg");
            var config = Activator.CreateInstance(bep.GetType("BepInEx.Configuration.ConfigFile", true),
                new object[] { configPath, false });
            config.GetType().GetProperty("SaveOnConfigSet").SetValue(config, false);
            var settings = plugin.GetType("BetterCompass.Settings", true);
            Activator.CreateInstance(settings, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { config }, null);
            if (plugins.Count != 0) throw new Exception("Registry changed");
            Console.WriteLine("PASS Unity Mono / native BepInEx config initializes without ModMenu");
            var history = plugin.GetType("BetterCompass.FishingHistory", true);
            var record = history.GetMethod("Record", PrivateStatic);
            var contains = history.GetMethod("Contains", PrivateStatic);
            var historyPath = Path.Combine(Path.GetDirectoryName(simulated), "History-" + Guid.NewGuid() + ".cfg");
            try
            {
                void LoadHistory()
                {
                    history.GetMethod("Reset", PrivateStatic).Invoke(null, null);
                    history.GetField("Config", PrivateStatic).SetValue(null,
                        Activator.CreateInstance(config.GetType(), new object[] { historyPath, false }));
                }
                bool Has(int slot, string asset) => (bool)contains.Invoke(null, new object[] { slot, asset });
                LoadHistory();
                record.Invoke(null, new object[] { 1, "Reeling", true, "Junk Bay 1" });
                record.Invoke(null, new object[] { 1, "Reeling", false, "Junk Bay 2" });
                record.Invoke(null, new object[] { 2, "Reeling", true, "Junk Bay 2" });
                LoadHistory();
                if (!Has(1,"Junk Bay 1") || Has(1,"Junk Bay 2") || !Has(2,"Junk Bay 2") ||
                    Has(2,"Junk Bay 1") || !Has(1,"Junk Bay 1")) throw new Exception("Fishing slot isolation");
                Console.WriteLine("PASS Unity Mono / BepInEx: landed junk survives config reload, isolated by slot");
            }
            finally { File.Delete(historyPath); }
            var harmonyType = Assembly.Load("0Harmony").GetType("HarmonyLib.Harmony", true);
            var harmony = Activator.CreateInstance(harmonyType, new object[] { "bettercompass.offline-probe" });
            try
            {
                plugin.GetType("BetterCompass.BetterCompassPlugin", true)
                    .GetMethod("InstallPatches", PrivateStatic).Invoke(null, new[] { harmony });
                plugin.GetType("BetterCompass.BetterCompassPlugin", true)
                    .GetMethod("InstallMenuGuards", PrivateStatic).Invoke(null, new[] { harmony });
                foreach (var name in new[] { "QuestTrackingState", "QuestMapOverlay", "NativeQuestPins" })
                    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(
                        plugin.GetType("BetterCompass." + name, true).TypeHandle);
                plugin.GetType("BetterCompass.QuestMapOverlay", true)
                    .GetMethod("Install", PrivateStatic).Invoke(null, new[] { harmony });
                plugin.GetType("BetterCompass.QuestJournalUiController", true)
                    .GetMethod("Install", PrivateStatic).Invoke(null, new[] { harmony });
                plugin.GetType("BetterCompass.FishingHistory", true)
                    .GetMethod("Install", PrivateStatic).Invoke(null, new[] { harmony });
                plugin.GetType("BetterCompass.FishingJournalPane", true)
                    .GetMethod("Install", PrivateStatic).Invoke(null, new[] { harmony });
                var expected = new System.Collections.Generic.HashSet<string> {
                    "InputHandler.Update", "PlayerActionSet.Update",
                    "InputHandler.SetCursorEnabled", "SetMouseCursor.UpdateCursorState", "PlayMakerGUI.OnGUI",
                    "InventoryPaneList.Awake", "InventoryPaneList.UpdateDisplay",
                    "GameManager.StartNewGame", "SendEventByName.OnEnter", "InventoryPaneInput.Update", "InventoryItemQuestManager.Update",
                    "GameMap.GetCurrentBounds", "InventoryPane.get_IsAvailable", "InventoryMapManager.HasNoMap",
                    "GameMap.SetupMap", "GameMap.UpdateGameMap", "GameMap.ResetMapped", "GameMap.LevelReady",
                    "GameMap.TryOpenQuickMap", "GameMap.CloseQuickMap", "GameMap.PositionCompassAndCorpse",
                    "InventoryWideMap.UpdatePositions", "CollectableItemPickup.DoPickupAction",
                    "PersistentItem`1.SetValueOverride", "ToolItem.Unlock", "FullQuestBase.Get"
                };
                foreach (MethodBase method in (IEnumerable)harmonyType.GetMethod("GetPatchedMethods").Invoke(harmony, null))
                {
                    string key = method.DeclaringType.Name + "." + method.Name;
                    if (!expected.Remove(key)) throw new Exception("Unexpected hook: " + key);
                }
                if (expected.Count != 0) throw new Exception("Missing hooks: " + string.Join(", ", expected));
                Console.WriteLine("PASS Unity Mono / HarmonyX: 2 settings input, 3 cursor, 8 map, 4 acquisition, 3 quest map, 2 journal and 4 fishing hooks register without optional mods");
                // Run the real false branch (no Platform singleton or Unity window needed).
                var cursor = plugin.GetType("BetterCompass.MapCursor", true);
                var set = cursor.GetMethod("Set", PrivateStatic);
                var users = Enum.GetValues(set.GetParameters()[0].ParameterType);
                var disable = Assembly.Load("Assembly-CSharp").GetType("InputHandler", true)
                    .GetMethod("SetCursorEnabled", PrivateStatic | BindingFlags.Public);
                void Hide() => disable.Invoke(null, new object[] { false });
                void Call(string method, params object[] values) => cursor.GetMethod(method, PrivateStatic).Invoke(null, values);
                Hide();
                for (int i = 0; i < 120; ++i)
                {
                    if (i > 0) Hide();
                    Call("BeginFrame");
                    Call("Set", users.GetValue((i + 3) % 4), false);
                    Call("Set", users.GetValue(i % 4), true);
                    Call("EndFrame");
                }
                Hide();
                Call("BeginFrame");
                Call("EndFrame");
                Console.WriteLine("PASS patched InputHandler and four rotating clients exercised for 120 frames");
                Call("BeginFrame");
                Call("Set", users.GetValue(0), true);
                Call("EndFrame");
                Hide();
                Call("GameVisibility", true);
                Call("GameLock", Enum.Parse(cursor.GetMethod("GameLock", PrivateStatic).GetParameters()[0].ParameterType, "None"));
                Call("BeginFrame");
                Call("EndFrame"); // The latest menu intent must not cause any writes.
                Call("BeginFrame");
                Call("Set", users.GetValue(1), true);
                Call("EndFrame");
                Call("LoseFocus");
                Hide(); // First native update after focus loss must pass through.
                Call("BeginFrame");
                Call("EndFrame");
            }
            finally { harmonyType.GetMethod("UnpatchSelf").Invoke(harmony, null); }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
