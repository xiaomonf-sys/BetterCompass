using System;
using GlobalEnums;
using HarmonyLib;
using InControl;
using TMProOld;
using UnityEngine;

namespace BetterCompass;

internal static class QuestJournalUiController
{
    private const float CursorHitWidth = 5.4f;
    private const float CursorHitHeight = 1.65f;
    private const float KeycapHeight = 0.88f;
    private const float KeycapMinWidth = 1.12f;
    private const float KeycapWideWidth = 1.85f;
    private const float KeycapInset = 0.08f;

    private static readonly AccessTools.FieldRef<InventoryItemManager, InventoryCursor> CursorField =
        AccessTools.FieldRefAccess<InventoryItemManager, InventoryCursor>("cursor");
    private static readonly AccessTools.FieldRef<InventoryCursor, Vector2> CursorMinPos =
        AccessTools.FieldRefAccess<InventoryCursor, Vector2>("minPos");
    private static readonly AccessTools.FieldRef<InventoryCursor, Vector2> CursorMaxPos =
        AccessTools.FieldRefAccess<InventoryCursor, Vector2>("maxPos");
    private static readonly AccessTools.FieldRef<QuestItemManager, QuestItemDescription> QuestDescField =
        AccessTools.FieldRefAccess<QuestItemManager, QuestItemDescription>("questItemDescription");
    private static readonly AccessTools.FieldRef<InventoryItemManager, TextMeshPro> DescTextField =
        AccessTools.FieldRefAccess<InventoryItemManager, TextMeshPro>("descriptionText");

    private static readonly QuestJournalAction Action = new();

    private static InventoryItemManager activeManager;
    private static InventoryItemSelectable focusedRow;
    private static string focusedAsset;
    private static bool hasSavedClamp;
    private static Vector2 savedMinPos;
    private static Vector2 savedMaxPos;
    private static bool preferMenuSubmitKey;

    private static bool gourmandVisible, mouseHold;
    private static Vector3 lastMouse;
    private static Transform guideCursorTarget;
    private static Transform uiHostParent;
    private static GameObject uiHost;
    private static GameObject buttonRoot;
    private static Transform keycapGroup;
    private static SpriteRenderer keycapBorder;
    private static SpriteRenderer progressFill;
    private static TextMeshPro holdHeaderLabel;
    private static TextMeshPro keycapText;
    private static TextMeshPro actionText;
    private static TextMeshPro hintLabel;
    private static QuestDescriptionPages pages;
    internal static void FitDescription()
    {
        if (pages == null) return;
        if (!uiHost || !uiHost.activeInHierarchy)
        {
            if (Action.Focused) Reset();
            return;
        }
        if (gourmandVisible) MapCursor.Set(CursorUser.QuestJournal, true);
        pages.Fit();
    }
    private static Sprite leftPivotSprite;
    private static Sprite keycapSprite;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(
            AccessTools.Method(typeof(InventoryPaneInput), "Update"),
            prefix: new HarmonyMethod(typeof(QuestJournalUiController), nameof(PaneInputUpdatePrefix)));
        harmony.Patch(
            AccessTools.Method(typeof(InventoryItemQuestManager), "Update"),
            prefix: new HarmonyMethod(typeof(QuestJournalUiController), nameof(QuestManagerUpdatePrefix)));
    }

    internal static void Reset()
    {
        RestoreCursorToRow(clearState: true);
        activeManager = null;
        focusedRow = null;
        focusedAsset = null;
        preferMenuSubmitKey = false;
        HideAllVisuals();
    }

    private static bool QuestManagerUpdatePrefix(InventoryItemQuestManager __instance)
    {
        if (!__instance || !__instance.isActiveAndEnabled) return true;
        var pane = __instance.GetComponent<InventoryPane>();
        if (pane && !pane.IsPaneActive)
        {
            if (activeManager == __instance) Reset();
            return true;
        }
        if (activeManager == __instance && Action.Focused)
        {
            SyncVisuals(__instance);
            return false;
        }
        SyncVisuals(__instance);
        return true;
    }

    private static InventoryItemManager ResolveSupportedManager(InventoryPaneInput input)
    {
        var qm = input.GetComponent<InventoryItemQuestManager>();
        if (qm && qm.isActiveAndEnabled) return qm;
        var cm = input.GetComponent<InventoryItemCollectableManager>();
        if (cm && cm.isActiveAndEnabled) return cm;
        return null;
    }

    private static bool TryResolveSelection(
        InventoryItemManager manager,
        out InventoryItemSelectable row,
        out string assetKey,
        out QuestTrackingInfo info,
        out bool isKey,
        out BasicQuestBase quest,
        out CollectableItem keyItem)
    {
        row = manager ? manager.CurrentSelected : null;
        assetKey = null;
        info = null;
        isKey = false;
        quest = null;
        keyItem = null;

        if (row is InventoryItemQuest qRow && qRow.Quest)
        {
            quest = qRow.Quest;
            info = QuestTrackingState.GetQuestTrackingInfo(quest);
            assetKey = quest.name;
            return info != null;
        }
        if (row is InventoryItemCollectable cRow && cRow.Item)
        {
            keyItem = cRow.Item;
            info = QuestTrackingState.GetKeyTrackingInfo(keyItem);
            assetKey = "Key:" + keyItem.name;
            isKey = true;
            return info != null;
        }
        return false;
    }

    private static bool PaneInputUpdatePrefix(InventoryPaneInput __instance)
    {
        if (!__instance || !__instance.isActiveAndEnabled) return true;
        if (FishingMapOverlay.ConsumeCancel(__instance)) return false;
        var manager = ResolveSupportedManager(__instance);
        if (!manager)
        {
            if (activeManager != null && (!activeManager || !activeManager.gameObject.activeInHierarchy))
                Reset();
            return true;
        }

        if (activeManager != manager)
        {
            RestoreCursorToRow(clearState: true);
            activeManager = manager;
        }

        if (InventoryPaneInput.IsInputBlocked || CheatManager.IsOpen || manager.IsActionsBlocked)
        {
            if (Action.Focused) RestoreCursorToRow(clearState: true);
            SyncVisuals(manager);
            return true;
        }

        bool hasTarget = TryResolveSelection(manager, out var row, out var assetKey, out var info,
            out bool isKey, out var quest, out var keyItem);

        if (Action.Focused)
        {
            if (!hasTarget || !string.Equals(focusedAsset, assetKey, StringComparison.Ordinal))
            {
                RestoreCursorToRow(clearState: true);
                SyncVisuals(manager);
                return true;
            }
        }

        if (!hasTarget)
        {
            SyncVisuals(manager);
            return true;
        }

        var gm = GameManager.UnsafeInstance;
        var ih = gm ? gm.inputHandler : null;
        var ia = ih?.inputActions;
        if (ia == null)
        {
            SyncVisuals(manager);
            return true;
        }

        var pressAction = Platform.Current.GetMenuAction(ia);
        var heldAction = Platform.Current.GetMenuAction(ia, ignoreAttack: false, isContinuous: true);
        bool press = pressAction == Platform.MenuActions.Submit;
        bool held = heldAction == Platform.MenuActions.Submit;
        bool cancel = pressAction == Platform.MenuActions.Cancel;
        int hover = -1;
        if (info.GourmandGuide)
        {
            var mouse = Input.mousePosition;
            bool click = Input.GetMouseButtonDown(0);
            if (uiHost && uiHost.activeInHierarchy && gourmandVisible && Application.isFocused && (click || mouse != lastMouse))
            {
                var camera = GameCameras.SilentInstance?.hudCamera;
                if (MapScreenProjection.TryScreenToWorldOnPlane(camera, mouse, uiHost.transform, out var world))
                {
                    var local = uiHost.transform.InverseTransformPoint(world);
                    hover = QuestJournalAction.HitRow(local.x, local.y, Action.Details);
                }
            }
            if (mouse != lastMouse && hover != Action.Row) mouseHold = false;
            lastMouse = mouse;
            if (click) mouseHold = hover >= 0;
            mouseHold &= Input.GetMouseButton(0);
            if (click) press = mouseHold;
            held |= mouseHold || Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter);
            press |= Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            cancel |= Input.GetKeyDown(KeyCode.Escape);
        }
        bool dirBack = Action.Focused && !Action.Details && (ia.Up.WasPressed || ia.Left.WasPressed);

        if (press)
            preferMenuSubmitKey = ia.MenuSubmit.WasPressed && !ia.Jump.WasPressed;

        bool hasGuide = !isKey && info.DetailsOnly;
        bool tracked = isKey
            ? QuestTrackingState.IsTrackingKey(keyItem)
            : !hasGuide && QuestTrackingState.IsTracking(quest);

        if (!Action.Focused)
        {
            if (!press)
            {
                SyncVisuals(manager);
                return true;
            }

            if (info.GourmandGuide)
                Action.StepGourmand(info.Ingredients, QuestTrackingState.TrackedRow(info.Asset), 0, -1, true, held, false, 0);
            else if (info.SeaGuide)
                Action.StepSea(QuestTrackingState.TrackedRow(info.Asset), QuestTrackingState.AtReef, 0, true, held, false, 0);
            else
                Action.Step(hasGuide, tracked, press: true, held: held, back: false, delta: Time.unscaledDeltaTime);
            if (Action.Focused)
            {
                focusedRow = row;
                focusedAsset = assetKey;
                EnsureVisuals(manager);
                MoveCursorToButton(manager);
                SyncVisuals(manager);
                return false;
            }

            SyncVisuals(manager);
            return true;
        }

        int move = ia.Up.WasPressed ? -1 : ia.Down.WasPressed ? 1 : 0;
        if (info.GourmandGuide && move == 0)
            move = Input.GetKeyDown(KeyCode.UpArrow) ? -1 : Input.GetKeyDown(KeyCode.DownArrow) ? 1 : 0;
        var cmd = info.GourmandGuide
            ? Action.StepGourmand(info.Ingredients, QuestTrackingState.TrackedRow(info.Asset), move, hover,
                press, held, cancel || dirBack || ia.Left.WasPressed, Time.unscaledDeltaTime)
            : info.SeaGuide
            ? Action.StepSea(QuestTrackingState.TrackedRow(info.Asset), QuestTrackingState.AtReef, move,
                press, held, cancel || dirBack || ia.Left.WasPressed, Time.unscaledDeltaTime)
            : Action.Step(hasGuide, tracked, press, held, cancel || dirBack, Time.unscaledDeltaTime);
        if (info.SeaGuide && cmd == JournalCommand.Reject) pages?.Shake(Action.Row);
        if (!Action.Focused)
        {
            RestoreCursorToRow(clearState: false);
            SyncVisuals(manager);
            return false;
        }

        if (cmd == JournalCommand.Start)
        {
            bool started = isKey
                ? QuestTrackingState.StartTrackingKey(keyItem)
                : QuestTrackingState.StartTracking(quest, info.SeaGuide || info.GourmandGuide ? Action.Row : -1);
            RestoreCursorToRow(clearState: true);
            SyncVisuals(manager);
            if (started)
                QuestMapOverlay.JumpToTrackedQuestOnMap();
            return false;
        }

        if (cmd == JournalCommand.Stop)
        {
            QuestTrackingState.StopTracking();
        }

        SyncVisuals(manager);
        return false;
    }

    private static void MoveCursorToButton(InventoryItemManager manager)
    {
        if (!manager || !buttonRoot) return;
        var cursor = CursorField(manager);
        if (!cursor) return;
        if (!hasSavedClamp)
        {
            savedMinPos = CursorMinPos(cursor);
            savedMaxPos = CursorMaxPos(cursor);
            hasSavedClamp = true;
        }
        cursor.ResetClampedPos();
        cursor.ActivateIfNotActive();
        if (!Action.Details) cursor.SetTarget(buttonRoot.transform);
    }

    private static void RestoreCursorToRow(bool clearState)
    {
        mouseHold = false;
        if (clearState)
            Action.Reset();

        if (activeManager)
        {
            var cursor = CursorField(activeManager);
            if (cursor)
            {
                if (hasSavedClamp)
                {
                    cursor.SetClampedPos(savedMinPos, savedMaxPos);
                    hasSavedClamp = false;
                }
                var target = focusedRow && focusedRow.gameObject.activeInHierarchy
                    ? focusedRow.transform
                    : activeManager.CurrentSelected
                        ? activeManager.CurrentSelected.transform
                        : null;
                if (target)
                    cursor.SetTarget(target);
            }
        }
        else
        {
            hasSavedClamp = false;
        }

        guideCursorTarget = null;
        focusedRow = null;
        focusedAsset = null;
    }

    private static void SyncVisuals(InventoryItemManager manager)
    {
        if (!manager || !manager.gameObject.activeInHierarchy)
        {
            HideAllVisuals();
            return;
        }

        if (!TryResolveSelection(manager, out _, out var assetKey, out var info, out bool isKey, out var quest, out var keyItem))
        {
            if (Action.Focused) RestoreCursorToRow(clearState: true);
            HideAllVisuals();
            return;
        }

        if (Action.Focused && focusedAsset != assetKey)
            RestoreCursorToRow(clearState: true);

        if (!EnsureVisuals(manager))
            return;

        if (uiHost && !uiHost.activeSelf)
            uiHost.SetActive(true);
        if (buttonRoot && !buttonRoot.activeSelf)
            buttonRoot.SetActive(true);

        bool hasGuide = !isKey && info.DetailsOnly;
        bool tracked = isKey
            ? QuestTrackingState.IsTrackingKey(keyItem)
            : !hasGuide && QuestTrackingState.IsTracking(quest);
        gourmandVisible = info.GourmandGuide;
        string key = ResolveConfirmKeyName();

        float keyW = key.Length <= 2 ? KeycapMinWidth : Mathf.Max(KeycapWideWidth, 0.55f + key.Length * 0.28f);
        string verb = Action.Details ? "返回"
            : info.GourmandGuide ? "来查看任务详情"
            : hasGuide ? "查看详情"
            : tracked ? "取消追踪"
            : isKey ? "追踪使用地点"
            : "追踪";
        float verbW = verb.Length * (info.GourmandGuide ? .54f : .68f);
        if (info.GourmandGuide) keyW = Mathf.Min(keyW, 2.35f);
        float gap = 0.40f;
        float totalW = keyW + gap + verbW;
        float keyCenterX = -totalW * 0.5f + keyW * 0.5f;
        float verbCenterX = keyCenterX + keyW * 0.5f + gap + verbW * 0.5f;

        if (keycapGroup)
            keycapGroup.localPosition = new Vector3(keyCenterX, -0.18f, 0f);

        if (keycapBorder)
        {
            keycapBorder.size = new Vector2(keyW, KeycapHeight);
            keycapBorder.color = Action.Focused
                ? Color.white
                : new Color(0.86f, 0.86f, 0.88f, 0.88f);
        }

        if (holdHeaderLabel)
        {
            bool showHold = info.GourmandGuide || (info.SeaGuide || !hasGuide && !tracked) && !Action.Details;
            holdHeaderLabel.gameObject.SetActive(showHold);
            if (showHold)
            {
                holdHeaderLabel.text = info.SeaGuide || info.GourmandGuide ? "按" : "按住";
                holdHeaderLabel.color = Action.Focused
                    ? Color.white
                    : new Color(0.85f, 0.85f, 0.88f, 0.88f);
            }
        }

        if (keycapText)
        {
            keycapText.text = key;
            keycapText.fontSize = key.Length <= 2 ? 5.0f : key.Length <= 5 ? 4.3f : 3.5f;
            float p = (!hasGuide && !tracked && Action.Focused) ? Mathf.Clamp01(Action.Progress) : 0f;
            keycapText.color = p > 0.45f ? new Color(0.08f, 0.08f, 0.1f, 1f) : Color.white;
        }

        if (progressFill)
        {
            float p = (!hasGuide && !tracked && Action.Focused) ? Mathf.Clamp01(Action.Progress) : 0f;
            float fillMaxW = Mathf.Max(0.1f, keyW - KeycapInset * 2f);
            progressFill.gameObject.SetActive(p > 0.001f);
            progressFill.transform.localPosition = new Vector3(-keyW * 0.5f + KeycapInset, 0f, -0.005f);
            progressFill.transform.localScale = new Vector3(fillMaxW * p, KeycapHeight - KeycapInset * 2f, 1f);
        }

        if (actionText)
        {
            actionText.text = verb;
            actionText.fontSize = info.GourmandGuide ? 5.0f : verb.Length >= 5 ? 5.4f : 6.4f;
            actionText.transform.localPosition = new Vector3(verbCenterX, -0.18f, -0.02f);
            actionText.color = Action.Focused
                ? Color.white
                : new Color(0.86f, 0.86f, 0.88f, 0.88f);
        }

        if (hintLabel)
        {
            string hint = Action.Hint(info);
            bool showHint = !string.IsNullOrEmpty(hint);
            hintLabel.gameObject.SetActive(showHint);
            if (showHint)
            {
                hintLabel.text = hint;
                var color = new Color(.68f, .68f, .72f, .95f);
                if (info.GourmandGuide)
                {
                    color = Action.ShowingRejection ? Color.white : new Color(1f, .86f, .66f);
                }
                hintLabel.color = color;
            }
        }

        if (pages != null)
        {
            pages.Show(hasGuide && Action.Details, info, uiHost.transform, DescTextField(manager));
            if ((info.SeaGuide || info.GourmandGuide) && Action.Focused)
            {
                var cursor = CursorField(manager);
                var target = Action.Details && info.GourmandGuide
                    ? pages.UpdateFood(Action, info.Ingredients, key, QuestTrackingState.TrackedRow(info.Asset))
                    : Action.Details ? pages.UpdateBells(Action, key, QuestTrackingState.AtReef, QuestTrackingState.TrackedRow(info.Asset))
                    : null;
                if (!target) target = buttonRoot.transform;
                if (cursor && guideCursorTarget != target)
                {
                    guideCursorTarget = target;
                    cursor.SetTarget(target);
                }
            }
        }
    }

    private static void HideAllVisuals()
    {
        gourmandVisible = mouseHold = false;
        if (!uiHost || !uiHost.activeSelf) return;
        pages?.Restore();
        uiHost.SetActive(false);
    }

    private static bool EnsureVisuals(InventoryItemManager manager)
    {
        var descPane = ResolveDescriptionPane(manager);
        if (!descPane) return false;
        if (uiHost && buttonRoot && uiHostParent == descPane) return true;
        if (uiHost)
        {
            HideAllVisuals();
            UnityEngine.Object.Destroy(uiHost);
        }
        bool journal = manager is InventoryItemQuestManager;
        pages = journal ? new QuestDescriptionPages(descPane) : null;
        var templateText = DescTextField(manager);
        var confirmTemplate = FindConfirmActionTemplate(manager);

        uiHostParent = descPane;
        uiHost = new GameObject("BetterCompassQuestTrackUI");
        uiHost.transform.SetParent(journal ? descPane.parent : descPane, worldPositionStays: false);
        uiHost.transform.localPosition = journal ? descPane.localPosition : Vector3.zero;
        uiHost.transform.localScale = journal ? descPane.localScale : Vector3.one;
        uiHost.layer = descPane.gameObject.layer;

        int sortingLayerId = 0;
        int baseOrder = 20;
        if (templateText)
        {
            var mr = templateText.GetComponent<MeshRenderer>();
            if (mr)
            {
                sortingLayerId = mr.sortingLayerID;
                baseOrder = mr.sortingOrder + 2;
            }
        }

        float buttonY = manager is InventoryItemCollectableManager ? -6.4f : QuestJournalAction.ButtonY;

        buttonRoot = new GameObject("QuestTrackButton");
        buttonRoot.transform.SetParent(uiHost.transform, worldPositionStays: false);
        buttonRoot.transform.localPosition = new Vector3(0f, buttonY, -0.05f);
        buttonRoot.layer = uiHost.layer;

        var box = buttonRoot.AddComponent<BoxCollider2D>();
        box.size = new Vector2(CursorHitWidth, CursorHitHeight);
        box.isTrigger = true;
        TryAttachCursorTarget(buttonRoot);

        var kgObj = new GameObject("KeycapGroup");
        kgObj.transform.SetParent(buttonRoot.transform, worldPositionStays: false);
        kgObj.transform.localPosition = new Vector3(-1.1f, -0.18f, 0f);
        kgObj.layer = uiHost.layer;
        keycapGroup = kgObj.transform;

        var borderObj = new GameObject("KeycapOutline");
        borderObj.transform.SetParent(keycapGroup, worldPositionStays: false);
        borderObj.transform.localPosition = Vector3.zero;
        borderObj.layer = uiHost.layer;
        keycapBorder = borderObj.AddComponent<SpriteRenderer>();
        keycapBorder.sprite = GetRoundedKeycapSprite();
        keycapBorder.drawMode = SpriteDrawMode.Sliced;
        keycapBorder.size = new Vector2(KeycapWideWidth, KeycapHeight);
        keycapBorder.sortingLayerID = sortingLayerId;
        keycapBorder.sortingOrder = baseOrder;

        var fillObj = new GameObject("ProgressFill");
        fillObj.transform.SetParent(keycapGroup, worldPositionStays: false);
        fillObj.transform.localPosition = new Vector3(-KeycapWideWidth * 0.5f + KeycapInset, 0f, -0.005f);
        fillObj.transform.localScale = new Vector3(0f, KeycapHeight - KeycapInset * 2f, 1f);
        fillObj.layer = uiHost.layer;
        progressFill = fillObj.AddComponent<SpriteRenderer>();
        progressFill.sprite = GetLeftPivotSprite();
        progressFill.color = new Color(1f, 1f, 1f, 0.92f);
        progressFill.sortingLayerID = sortingLayerId;
        progressFill.sortingOrder = baseOrder + 1;
        fillObj.SetActive(false);

        var nativeKeyTmp = confirmTemplate ? confirmTemplate.Find("ActionButtonIcon/Label")?.GetComponent<TextMeshPro>() : null;
        var nativeVerbTmp = confirmTemplate ? confirmTemplate.Find("Text")?.GetComponent<TextMeshPro>() : null;

        holdHeaderLabel = CreateNativeLabel("HoldHeader", keycapGroup, new Vector3(0f, 0.72f, -0.02f),
            nativeVerbTmp ? nativeVerbTmp : templateText, 3.8f, Color.white,
            TextAlignmentOptions.Center, 3.0f, 0.7f, sortingLayerId, baseOrder + 2);
        holdHeaderLabel.text = "按住";

        keycapText = CreateNativeLabel("KeyLabel", keycapGroup, new Vector3(0f, 0f, -0.02f),
            nativeKeyTmp ? nativeKeyTmp : templateText, 4.3f, Color.white,
            TextAlignmentOptions.Center, 3.2f, KeycapHeight, sortingLayerId, baseOrder + 2);

        actionText = CreateNativeLabel("ActionVerb", buttonRoot.transform, new Vector3(0.8f, -0.18f, -0.02f),
            nativeVerbTmp ? nativeVerbTmp : templateText, 6.4f, Color.white,
            TextAlignmentOptions.Center, 5.4f, 1.1f, sortingLayerId, baseOrder + 2);

        hintLabel = CreateNativeLabel("AbilityHint", uiHost.transform, new Vector3(0f, buttonY - 0.96f, -0.05f),
            templateText, 3.5f, new Color(0.68f, 0.68f, 0.72f, 0.95f),
            TextAlignmentOptions.Center, 8.8f, 0.7f, sortingLayerId, baseOrder + 2);
        hintLabel.gameObject.SetActive(false);

        return true;
    }

    private static Transform ResolveDescriptionPane(InventoryItemManager manager)
    {
        if (manager is QuestItemManager qm)
        {
            var qd = QuestDescField(qm);
            if (qd) return qd.transform;
        }
        var t = manager.transform.Find("Description Pane");
        if (t) return t;
        var dt = DescTextField(manager);
        return dt ? dt.transform.parent : manager.transform;
    }

    private static Transform FindConfirmActionTemplate(InventoryItemManager manager)
    {
        var paneList = manager.GetComponentInParent<InventoryPaneList>();
        if (!paneList) return null;
        return paneList.transform.Find("Map/World Map/Confirm Action");
    }

    internal static void TryAttachCursorTarget(GameObject go)
    {
        var t = AccessTools.TypeByName("InventoryCursorTarget");
        if (t != null && typeof(Component).IsAssignableFrom(t) && !go.GetComponent(t))
            go.AddComponent(t);
    }

    internal static TextMeshPro CreateNativeLabel(
        string name, Transform parent, Vector3 localPos, TextMeshPro template,
        float fontSize, Color color, TextAlignmentOptions align,
        float width, float height, int sortingLayerId, int sortingOrder)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, worldPositionStays: false);
        obj.transform.localPosition = localPos;
        obj.layer = parent.gameObject.layer;

        var tmp = obj.AddComponent<TextMeshPro>();
        if (template)
        {
            tmp.font = template.font;
            tmp.fontSharedMaterial = template.fontSharedMaterial;
        }
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = align;
        tmp.enableWordWrapping = false;

        var container = tmp.textContainer;
        if (container != null)
        {
            container.width = width;
            container.height = height;
        }

        var mr = obj.GetComponent<MeshRenderer>();
        if (mr)
        {
            mr.sortingLayerID = sortingLayerId;
            mr.sortingOrder = sortingOrder;
        }
        return tmp;
    }

    internal static string ResolveConfirmKeyName(bool? menu = null)
    {
        var gm = GameManager.UnsafeInstance;
        var ih = gm ? gm.inputHandler : null;
        var ia = ih?.inputActions;
        if (ih == null || ia == null) return "Z";

        var action = (menu ?? preferMenuSubmitKey) ? ia.MenuSubmit : ia.Jump;
        try
        {
            if (ih.lastActiveController == BindingSourceType.DeviceBindingSource)
            {
                var ui = UIManager.instance;
                var skin = ui && ui.uiButtonSkins ? ui.uiButtonSkins.GetButtonSkinFor(action) : null;
                if (skin != null && !string.IsNullOrWhiteSpace(skin.symbol))
                    return skin.symbol.Trim();
                var pad = ih.GetButtonBindingForAction(action);
                if (pad != InputControlType.None)
                    return pad.ToString();
            }
            var key = ih.GetKeyBindingForAction(action);
            if (!InputHandler.KeyOrMouseBinding.IsNone(key))
                return QuestJournalAction.Key(key.ToString());
            if (action != ia.MenuSubmit)
            {
                var fallback = ih.GetKeyBindingForAction(ia.MenuSubmit);
                if (!InputHandler.KeyOrMouseBinding.IsNone(fallback))
                    return QuestJournalAction.Key(fallback.ToString());
            }
        }
        catch
        {
            // Fall through to safe default
        }
        return "Z";
    }

    internal static Sprite GetRoundedKeycapSprite()
    {
        if (keycapSprite) return keycapSprite;
        const int size = 64;
        const float radius = 12f;
        const float border = 3.5f;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color[size * size];
        float half = size * 0.5f;
        float innerHalf = half - radius;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(Mathf.Abs(x + 0.5f - half) - innerHalf, 0f);
                float dy = Mathf.Max(Mathf.Abs(y + 0.5f - half) - innerHalf, 0f);
                float dist = Mathf.Sqrt(dx * dx + dy * dy) - radius;

                if (dist > 0.75f)
                    pixels[y * size + x] = Color.clear;
                else if (dist > -border)
                {
                    float outerAa = Mathf.Clamp01(0.75f - dist);
                    float innerAa = Mathf.Clamp01(dist + border + 0.75f);
                    float a = Mathf.Min(outerAa, innerAa);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
                else
                {
                    pixels[y * size + x] = new Color(0.06f, 0.06f, 0.08f, 0.75f);
                }
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        keycapSprite = Sprite.Create(
            tex,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            64f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(16f, 16f, 16f, 16f));
        return keycapSprite;
    }

    internal static Sprite GetLeftPivotSprite()
    {
        if (leftPivotSprite) return leftPivotSprite;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply();
        leftPivotSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0f, 0.5f), 2f);
        return leftPivotSprite;
    }
}
