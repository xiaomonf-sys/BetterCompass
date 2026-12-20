using System;
using System.Collections;
using HarmonyLib;
using TeamCherry.NestedFadeGroup;
using TMProOld;
using UnityEngine;

namespace BetterCompass;

internal sealed class FishingJournalPane : InventoryPane
{
    private static Sprite tab;
    private InventoryPaneList list;
    private PlayMakerFSM control;
    private InventoryPaneInput input;
    private FishingPaneController manager;
    private Coroutine jump;

    public override bool IsAvailable
    {
        get
        {
            var gm = GameManager.UnsafeInstance;
            bool playing = gm && gm.playerData != null && gm.sceneName != "Menu_Title";
            if (!playing) return false;
            var quest = gm.playerData.QuestCompletionData.GetData(FishingJournal.Quest);
            return FishingJournal.Available(playing, quest.IsAccepted, quest.IsCompleted);
        }
    }

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(InventoryPaneList), "Awake"),
            postfix: new HarmonyMethod(typeof(FishingJournalPane), nameof(Append)));
        harmony.Patch(AccessTools.Method(typeof(InventoryPaneList), "UpdateDisplay"),
            postfix: new HarmonyMethod(typeof(FishingJournalPane), nameof(Title)));
    }

    private static void Title(InventoryPane displayPane, TextMeshPro ___currentPaneText)
    {
        if (displayPane is FishingJournalPane && ___currentPaneText) ___currentPaneText.text = "钓鱼";
    }

    // After OnValidate resized the vanilla array, but before Start warms each fade group.
    private static void Append(InventoryPaneList __instance, ref InventoryPane[] ___panes)
    {
        var quests = __instance.GetPane(InventoryPaneList.PaneTypes.Quests);
        if (!quests || Array.Exists(___panes, p => p is FishingJournalPane)) return;
        var root = new GameObject("BetterCompass Fishing") { layer = quests.gameObject.layer };
        root.SetActive(false);
        root.transform.SetParent(quests.transform.parent, false);
        try
        {
            root.AddComponent<NestedFadeGroup>();
            var pane = root.AddComponent<FishingJournalPane>();
            pane.list = __instance;
            // PlayMaker's global lookup only includes enabled FSMs. Quests is
            // still inactive here, and Control's OnEnable may not have run yet.
            pane.control = Array.Find(__instance.GetComponents<PlayMakerFSM>(), f => f.FsmName == "Inventory Control");
            if (!tab) tab = BetterCompassPlugin.LoadIcon("fishing_tab_icon", "Fishing");
            AccessTools.Field(typeof(InventoryPane), "listIcon").SetValue(pane, tab);
            var label = AccessTools.Field(typeof(InventoryPane), "displayName");
            label.SetValue(pane, label.GetValue(quests));

            pane.input = root.AddComponent<InventoryPaneInput>();
            pane.input.enabled = false;
            foreach (var key in new[] { "allowHorizontalSelection", "allowVerticalSelection", "allowRepeat" })
                AccessTools.Field(typeof(InventoryPaneInput), key).SetValue(pane.input, true);
            pane.manager = root.AddComponent<FishingPaneController>();
            var prefab = AccessTools.Field(typeof(InventoryItemManager), "cursorPrefab");
            prefab.SetValue(pane.manager, prefab.GetValue(quests.GetComponent<InventoryItemManager>()));
            var proxy = root.AddComponent<PlayMakerFSM>();
            proxy.Reset();
            var original = Array.Find(quests.GetComponents<PlayMakerFSM>(), f => f.FsmName == "Inventory Proxy");
            proxy.SetFsmTemplate(original.FsmTemplate);
            proxy.FsmName = "Inventory Proxy";
            proxy.FsmVariables.FindFsmBool("Do Select Start").Value = true;
            Array.Resize(ref ___panes, ___panes.Length + 1);
            ___panes[^1] = pane;
            FishingTrackingState.JumpRequested += pane.Request;
            __instance.ClosingInventory += pane.Close;
        }
        catch (Exception ex)
        {
            Destroy(root);
            Debug.LogException(ex);
        }
    }

    public override void PaneStart()
    {
        // TMProOld needs its renderer initialized by Awake before assigning the CJK font.
        gameObject.SetActive(true);
        manager.Prepare(list);
        base.PaneStart();
    }

    public override void PaneEnd()
    {
        Close();
        base.PaneEnd();
    }

    private void Close()
    {
        input.enabled = false;
        manager.StopAction();
        if (jump != null && list) list.StopCoroutine(jump);
        jump = null;
        FishingTrackingState.ClearJumpRequest();
    }

    private void OnDestroy()
    {
        FishingTrackingState.JumpRequested -= Request;
        if (list) list.ClosingInventory -= Close;
    }

    // Vanilla UI Quests toggles its input on ACTIVATE/PANE RESET. Only enable ours
    // once Inventory Control has finished sliding and the proxy has selected a row.
    private void LateUpdate()
    {
        bool ready = IsPaneActive && control && control.ActiveStateName == "Opened";
        if (input.enabled == ready) return;
        input.enabled = ready;
        if (ready) manager.Focus();
    }

    private void Request(string asset, string region)
    {
        if (!list || !list.isActiveAndEnabled || !IsAvailable || !control) return;
        if (jump != null) list.StopCoroutine(jump);
        jump = list.StartCoroutine(ReturnFromMap(asset));
    }

    private IEnumerator ReturnFromMap(string asset)
    {
        var map = list.GetPane(InventoryPaneList.PaneTypes.Map);
        var mgr = map.GetComponent<InventoryMapManager>();
        double deadline = Time.unscaledTimeAsDouble + 2;
        bool exited = false, sent = false;
        while (FishingTrackingState.PendingFishAsset == asset && IsAvailable &&
               Time.unscaledTimeAsDouble < deadline)
        {
            if (IsPaneActive)
            {
                if (input.enabled)
                {
                    manager.Focus();
                    break;
                }
            }
            else if (!map.IsPaneActive && !sent) break;
            else if (!sent && !InventoryPaneInput.IsInputBlocked && !CheatManager.IsOpen &&
                     QuestMapOverlay.ZoomRoutine(mgr) == null)
            {
                if (QuestMapOverlay.Zoomed(mgr) && !exited)
                {
                    exited = true;
                    mgr.PaneMovePrevented();
                }
                else if (!QuestMapOverlay.Zoomed(mgr) && control.ActiveStateName == "Opened" &&
                         list.CanSwitchPanes && !control.FsmVariables.FindFsmBool("In Sub Menu").Value)
                {
                    int index = list.GetPaneIndex(this);
                    if (index < 0 || CheatManager.IsInventoryPaneHidden((InventoryPaneList.PaneTypes)index)) break;
                    sent = true;
                    control.FsmVariables.FindFsmInt("Target Pane Index").Value = index;
                    control.SendEvent("MOVE PANE TO");
                }
            }
            yield return null;
        }
        jump = null;
        FishingTrackingState.ClearJumpRequest();
    }
}
