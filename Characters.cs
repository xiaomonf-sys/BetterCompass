using System;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using GlobalSettings;
using HarmonyLib;
using UnityEngine;

namespace BetterCompass;

internal sealed class Characters
{
    internal const string KisId = "io.github.shownyoung.knightinsilksong";
    internal const string ModMenuId = "org.silksong-modding.modmenu";
    private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private Func<bool> isKnight;
    private Func<object> knightPlayerData;
    private AccessTools.FieldRef<object, bool> knightCompass;
    private Func<Component> knightHero;
    private AccessTools.FieldRef<bool> knightHudVisible;
    private Component kis;
    private AccessTools.FieldRef<Component, GameObject> knightHud;
    private GameObject lastHud;
    private PlayMakerFSM hudFsm;

    internal Characters(ManualLogSource log)
    {
        if (!Chainloader.PluginInfos.TryGetValue(KisId, out var info) || !info.Instance)
            return;

        try
        {
            kis = info.Instance;
            var kisType = kis.GetType().Assembly.GetType("KIS.KnightInSilksong", true);
            isKnight = (Func<bool>)kisType.GetProperty("IsKnight", Static).GetGetMethod(true)
                .CreateDelegate(typeof(Func<bool>));
            if (kisType.GetField("KnightHudVisible", Static) is { } visible && visible.FieldType == typeof(bool))
                knightHudVisible = AccessTools.StaticFieldRefAccess<bool>(visible);
            if (kisType.GetField("hud_instance", Instance) is { } hud &&
                typeof(GameObject).IsAssignableFrom(hud.FieldType))
                knightHud = AccessTools.FieldRefAccess<Component, GameObject>(hud);

            var knight = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Knight")
                ?? kisType.Assembly.GetReferencedAssemblies().Where(a => a.Name == "Knight").Select(Assembly.Load).First();
            var pd = knight.GetType("Knight.PlayerData", true);
            knightPlayerData = (Func<object>)pd.GetProperty("instance", Static)?.GetGetMethod(true)
                ?.CreateDelegate(typeof(Func<object>));
            if (pd.GetField("equippedCharm_2", Instance) is { } equipped && equipped.FieldType == typeof(bool))
                knightCompass = AccessTools.FieldRefAccess<object, bool>(equipped);
            var hero = knight.GetType("Knight.HeroController", true);
            var getHero = (hero.GetProperty("SilentInstance", Static) ?? hero.GetProperty("instance", Static))?.GetGetMethod(true);
            if (getHero != null)
                knightHero = (Func<Component>)getHero.CreateDelegate(typeof(Func<Component>));
            if (knightPlayerData == null || knightCompass == null || knightHero == null)
                log.LogWarning("KIS detected, but its Knight compass or controller API is unavailable.");
            else
                log.LogInfo("KnightInSilkSong compass bridge ready.");
        }
        catch (Exception e)
        {
            log.LogWarning($"KIS compatibility could not bind: {e.GetBaseException().Message}");
        }
    }

    internal bool IsKnight => isKnight?.Invoke() == true;

    internal bool HasCompass(GameMap map, bool knight)
    {
        if (knight)
        {
            object pd = knightPlayerData?.Invoke();
            if (pd == null || knightCompass == null || !knightCompass(pd))
                return false;
        }
        else
        {
            var tool = Gameplay.CompassTool;
            if (!tool || !tool.IsEquipped)
                return false;
        }
        return !map.IsLostInAbyssPreMap();
    }

    internal Transform Hero(bool knight)
    {
        Component hero = knight ? knightHero?.Invoke() : HeroController.SilentInstance;
        return hero && hero.gameObject.activeInHierarchy ? hero.transform : null;
    }

    internal bool IsHudVisible(bool knight, GameCameras cameras)
    {
        if (!knight)
            return cameras.IsHudVisible;

        var hud = knightHud == null ? null : knightHud(kis);
        if (hud && !hud.activeInHierarchy)
            return false;
        // Recent KIS builds explicitly track the replacement HUD; older ones expose its Slide Out FSM.
        if (knightHudVisible != null)
            return knightHudVisible();
        if (lastHud != hud)
        {
            lastHud = hud;
            hudFsm = hud ? hud.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Slide Out") : null;
        }
        return hudFsm ? hudFsm.ActiveStateName != "Out" && hudFsm.ActiveStateName != "Go Out" : cameras.IsHudVisible;
    }
}
