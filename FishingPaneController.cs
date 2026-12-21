using System;
using System.Collections.Generic;
using HarmonyLib;
using TeamCherry.NestedFadeGroup;
using TMProOld;
using UnityEngine;
using static BetterCompass.FishingJournal;
using static BetterCompass.QuestJournalUiController;
using Direction = InventoryItemManager.SelectionDirection;

namespace BetterCompass;

internal sealed class FishingCell : InventoryItemSelectable
{
    internal FishingPaneController Manager;
    internal int Index;
    internal Entry Data;
    internal FishingPortrait Portrait;
    internal TextMeshPro Label;
    internal FishingAvailability Availability;
    internal bool Caught;
    internal string Caption => Caught ? Data.Fish.Name : "???";

    public override InventoryItemSelectable GetNextSelectable(Direction d) => Manager.Next(Index, d, 1);
    public override InventoryItemSelectable GetNextSelectablePage(InventoryItemSelectable current, Direction d) =>
        Manager.Next(Index, d, VisibleRows);
    public override bool Submit() => Manager.Press(this);
    public override bool SubmitReleased() => Manager.Release();
}

internal sealed class FishingPortrait
{
    internal Transform Pivot;
    internal SpriteRenderer Back, Icon, Chains;

    internal void Bind(FishingCell cell, float size)
    {
        var sprite = cell.Data.Fish.Icon;
        Icon.sprite = sprite;
        Icon.color = cell.Caught ? Color.white : Color.black;
        if (sprite)
        {
            var bounds = sprite.bounds;
            float k = size / Mathf.Max(bounds.size.x, bounds.size.y);
            Icon.transform.localScale = Vector3.one * k;
            Icon.transform.localPosition = -bounds.center * k;
        }
        Back.color = cell.Caught ? new Color(.19f,.21f,.25f) : new Color(.77f,.79f,.81f);
        Chains.gameObject.SetActive(cell.Availability.IsLocked);
    }
}

internal sealed class FishingPaneController : InventoryItemManager
{
    private FishingJournal journal;
    private readonly FishingHold hold = new();
    private readonly List<FishingCell> cells = new();
    private readonly List<NestedFadeGroup> rows = new();
    private readonly List<int> firstCell = new();
    private InventoryPaneList list;
    private InventoryPaneInput input;
    private VibrationDataAsset rumble, finalShake;
    private VibrationEmission vibration;
    private TextMeshPro template, title, body, key, prefix, verb;
    private TextMeshPro caughtLabel, depositedLabel, stageLabel;
    private readonly HashSet<string> caughtAssets = new();
    private SpriteRenderer cap, fill;
    private FishingPortrait large;
    private Sprite chain, inset;
    private GameObject flash;
    private int layerId, selected, top;
    private float scroll, velocity;
    private bool menuKey, locked;
    private double nextSample, nextKey;
    private FishingCell action;
    private Transform settling;
    private const float Pitch = 2.73f;

    private void SetJournal(FishingJournal next)
    {
        if (journal == next) return;
        if (journal != null)
        {
            StopAction();
            var previous = cells[selected].Data;
            selected = Math.Max(0, next.Find(previous.Fish.Asset, previous.Region));
            foreach (var row in rows)
            {
                row.gameObject.SetActive(false);
                Destroy(row.gameObject);
            }
            rows.Clear();
            cells.Clear();
            firstCell.Clear();
        }
        journal = next;
        foreach (var entry in journal.Entries)
        {
            if (entry.Column == 0)
            {
                firstCell.Add(cells.Count);
                rows.Add(Child(transform,entry.Region).AddComponent<NestedFadeGroup>());
            }
            var row = rows[entry.Row].transform;
            var host = Child(row,entry.Fish.Asset,.65f + entry.Column * 3,0);
            var box = host.AddComponent<BoxCollider2D>();
            box.isTrigger = true;
            box.size = Vector2.one * 1.58f;
            var cell = host.AddComponent<FishingCell>();
            cell.Data = entry;
            cell.Index = cells.Count;
            cell.Manager = this;
            cells.Add(cell);
        }
    }

    internal void Prepare(InventoryPaneList owner)
    {
        list = owner;
        if (cells.Count == 0) Build();
        var gm = GameManager.UnsafeInstance;
        SetJournal(FishingTrackingState.Journal(gm));
        var pd = gm.playerData;
        caughtAssets.Clear();
        int deposited = 0;
        foreach (var fish in FishingCatalog.Fish)
        {
            if (FishingCatalog.IsFishCaught(fish.Asset)) caughtAssets.Add(fish.Asset);
            if (pd.ReelbugsDeposited.GetData(fish.Asset).IsDeposited) deposited++;
        }
        var progress = ProgressText(caughtAssets.Count, deposited, pd.QuestCompletionData.GetData(FishingJournal.Quest).IsCompleted,
            pd.hasLavaLure, CollectibleMapOverlay.HasBedroomAccess(pd));
        caughtLabel.text = progress.Caught;
        depositedLabel.text = progress.Deposited;
        stageLabel.text = progress.Stage;
        int requested = journal.Find(FishingTrackingState.PendingFishAsset, FishingTrackingState.PreferredRegion);
        if (requested >= 0) selected = requested;
        foreach (var cell in cells)
        {
            var fish = cell.Data.Fish;
            cell.Caught = caughtAssets.Contains(fish.Asset);
            cell.Availability = cell.Index == requested && FishingTrackingState.PendingSpot != null
                ? FishingCatalog.EvaluateAvailability(fish.Asset, FishingTrackingState.PendingSpot)
                : FishingCatalog.EvaluateAvailability(fish.Asset, null, cell.Data.Region);
        }
        foreach (var row in rows) row.gameObject.SetActive(false);
        top = journal.Scroll(selected, top);
        InstantScroll();
        SetDisplay(cells[selected]);
    }

    protected override InventoryItemSelectable GetStartSelectable() => cells.Count == 0 ? null : cells[selected];

    internal void Focus()
    {
        int target = journal.Find(FishingTrackingState.PendingFishAsset, FishingTrackingState.PreferredRegion);
        if (target >= 0) selected = target;
        var cell = cells[selected];
        top = journal.Scroll(selected, top);
        InstantScroll();
        cursor.Activate(false);
        if (SetSelected(cell, null, false) && CurrentSelected == cell && target >= 0)
            FishingTrackingState.ClearJumpRequest();
    }

    internal FishingCell Next(int index, Direction d, int step)
    {
        int dx = d == Direction.Left ? -1 : d == Direction.Right ? 1 : 0;
        int dy = d == Direction.Up ? -step : d == Direction.Down ? step : 0;
        int next = journal.Move(index, dx, dy);
        return next < 0 ? null : cells[next];
    }

    public override void SetDisplay(InventoryItemSelectable item)
    {
        if (item is not FishingCell cell || cell.Index >= cells.Count || cells[cell.Index] != cell) return;
        selected = cell.Index;
        top = journal.Scroll(selected, top);
        var fish = cell.Data.Fish;
        large.Bind(cell, 2.42f);
        title.text = cell.Caption;
        string condition = cell.Availability.IsLocked ? cell.Availability.Condition : "已解锁，当前可钓";
        body.text = "所在区域　" + string.Join("、",journal.Regions(fish)) +
            "\n\n所需饵具　" + string.Join(" / ",FishingCatalog.LuresForRegion(fish, cell.Data.Region)) + "\n\n解锁条件　" + condition;
        Button();
    }

    public override void InstantScroll()
    {
        velocity = 0;
        scroll = top;
        Layout();
    }

    private void Layout()
    {
        for (int i = 0; i < rows.Count; i++)
        {
            float offset = i - scroll;
            var row = rows[i];
            float alpha = Mathf.Clamp01(Mathf.Min(offset + .55f, VisibleRows - .45f - offset) / .55f);
            // Keep the native cursor's target on the nearest edge during a page move.
            float y = Mathf.Clamp(offset,0,VisibleRows - 1);
            row.transform.localPosition = new Vector3(0,-3.68f - y * Pitch,0);
            if (alpha <= 0)
            {
                if (row.gameObject.activeSelf) row.gameObject.SetActive(false);
                continue;
            }
            if (!row.gameObject.activeSelf)
            {
                row.gameObject.SetActive(true);
                ShowRow(i);
            }
            row.AlphaSelf = alpha;
        }
    }

    // Only materialize artwork and text for rows that have entered the viewport.
    private void ShowRow(int row)
    {
        for (int i = firstCell[row]; i < cells.Count && cells[i].Data.Row == row; i++)
        {
            var cell = cells[i];
            if (cell.Portrait == null)
            {
                if (cell.Data.Heading)
                {
                    var heading = Text(rows[row].transform,"Region",3.65f,1.12f,4.4f,9);
                    heading.text = "—  " + cell.Data.Region + "  —";
                    heading.color = new Color(.87f,.79f,.64f);
                }
                cell.Portrait = Portrait(cell.transform,1.44f);
                cell.Label = Text(cell.transform,"Name",0,-.99f,Mathf.Min(4.2f,26f / cell.Data.Fish.Name.Length),2.98f);
            }
            cell.Label.text = cell.Caption;
            cell.Portrait.Bind(cell,1.28f);
        }
    }

    internal bool Press(FishingCell cell)
    {
        if (action) return true;
        FinishReturn();
        var ia = GameManager.UnsafeInstance.inputHandler.inputActions;
        menuKey = ia.MenuSubmit.WasPressed && !ia.Jump.WasPressed;
        if (FishingTrackingState.IsTracking(cell.Data.Fish.Asset, cell.Data.Region))
            FishingTrackingState.StopTracking();
        else
        {
            if (!cell.isActiveAndEnabled) InstantScroll();
            action = cell;
            nextSample = Time.unscaledTimeAsDouble;
            hold.Begin(nextSample);
            vibration = VibrationManager.PlayVibrationClipOneShot(rumble,null,true,"",true);
            vibration?.SetStrength(0);
        }
        Button();
        return true;
    }

    internal bool Release()
    {
        if (hold.State == FishingHold.Phase.Shake) Advance(Time.unscaledTimeAsDouble,false);
        return true;
    }

    private void CancelHold()
    {
        var pivot = action.Portrait.Pivot;
        action = null;
        StopAction();
        settling = pivot;
    }

    private void FinishReturn()
    {
        if (settling) settling.localPosition = Vector3.zero;
        settling = null;
    }

    internal void StopAction()
    {
        FinishReturn();
        vibration?.Stop();
        vibration = null;
        if (action) action.Portrait.Pivot.localPosition = Vector3.zero;
        action = null;
        hold.Reset();
        if (flash) flash.SetActive(false);
        if (fill) fill.gameObject.SetActive(false);
        if (key) key.color = Color.white;
        if (locked)
        {
            locked = IsActionsBlocked = false;
            list.CloseBlocked = false;
            list.CanSwitchPanes = true;
        }
    }

    private void OnDisable() => StopAction();

    private void Update()
    {
        if (cells.Count == 0) return;
        if (settling)
        {
            settling.localPosition = Vector3.MoveTowards(settling.localPosition,Vector3.zero,5f * Time.unscaledDeltaTime);
            if (settling.localPosition == Vector3.zero) settling = null;
        }
        if (!action && input.isActiveAndEnabled &&
            !InventoryPaneInput.IsInputBlocked && !CheatManager.IsOpen)
        {
            if (Input.GetKeyDown(KeyCode.PageUp)) MoveSelectionPage(Direction.Up);
            if (Input.GetKeyDown(KeyCode.PageDown)) MoveSelectionPage(Direction.Down);
        }
        if (scroll != top)
        {
            scroll = Mathf.SmoothDamp(scroll, top, ref velocity, .065f, Mathf.Infinity, Time.unscaledDeltaTime);
            if (Mathf.Abs(scroll - top) < .002f) InstantScroll();
            else Layout();
        }
        double now = Time.unscaledTimeAsDouble;
        if (now >= nextKey) Button();
        if (!action) return;
        if (hold.State == FishingHold.Phase.Shake &&
            (CurrentSelected != action || InventoryPaneInput.IsInputBlocked || CheatManager.IsOpen))
        {
            StopAction();
            return;
        }
        var ia = GameManager.UnsafeInstance.inputHandler.inputActions;
        bool held = Platform.Current.GetMenuAction(ia, ignoreAttack: false, isContinuous: true) == Platform.MenuActions.Submit;
        Advance(now,held);
    }

    private void Advance(double now, bool held)
    {
        bool shaking = hold.State == FishingHold.Phase.Shake;
        switch (hold.Tick(now, held))
        {
            case FishingHold.Phase.Idle:
                CancelHold();
                break;
            case FishingHold.Phase.Shake:
                if (now < nextSample) break;
                nextSample = now + 1d / 60;
                action.Portrait.Pivot.localPosition = (Vector3)UnityEngine.Random.insideUnitCircle * hold.Radius;
                vibration?.SetStrength(hold.Progress);
                Progress();
                break;
            case FishingHold.Phase.Flash when shaking:
                // Same update as the threshold crossing: no idle state, coroutine or delayed event.
                locked = IsActionsBlocked = true;
                list.CloseBlocked = true;
                list.CanSwitchPanes = false;
                vibration?.Stop();
                vibration = null;
                VibrationManager.PlayVibrationClipOneShot(finalShake,null,false,"",true);
                action.Portrait.Pivot.localPosition = Vector3.zero;
                flash.SetActive(false);
                flash.transform.SetParent(action.transform, false);
                flash.SetActive(true);
                Progress();
                break;
            case FishingHold.Phase.Commit:
                string asset = action.Data.Fish.Asset;
                string region = action.Data.Region;
                StopAction();
                FishingTrackingState.StartTrackingFish(asset, region);
                break;
        }
    }

    private void Progress()
    {
        fill.gameObject.SetActive(hold.Progress > 0);
        fill.transform.localScale = new Vector3((cap.size.x - .16f) * hold.Progress,.72f,1);
        key.color = hold.Progress > .5f ? Color.black : Color.white;
    }

    private void Button()
    {
        nextKey = Time.unscaledTimeAsDouble + .2;
        bool tracked = FishingTrackingState.IsTracking(cells[selected].Data.Fish.Asset, cells[selected].Data.Region);
        key.text = ResolveConfirmKeyName(menuKey);
        float w = key.text.Length <= 2 ? 1.12f : Mathf.Max(1.85f,.55f + key.text.Length * .28f);
        float x = tracked ? 11.8f : 12.48f;
        cap.size = new Vector2(w,.88f);
        cap.transform.localPosition = new Vector3(x,-12.45f,0);
        fill.transform.localPosition = new Vector3(-w * .5f + .08f,0,-.005f);
        prefix.text = tracked ? "" : "按住";
        prefix.transform.localPosition = new Vector3(x - w * .5f - .91f,-12.45f,0);
        verb.text = tracked ? "取消追踪" : "来追踪";
        verb.transform.localPosition = new Vector3(x + w * .5f + (tracked ? 1.52f : 1.22f),-12.45f,0);
        Progress();
    }

    private GameObject Child(Transform parent, string name, float x = 0, float y = 0)
    {
        var go = new GameObject(name) { layer = gameObject.layer };
        go.transform.SetParent(parent,false);
        go.transform.localPosition = new Vector3(x,y,0);
        return go;
    }

    private TextMeshPro Text(Transform parent, string name, float x, float y, float size, float width,
        float height = .7f, TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        var text = CreateNativeLabel(name,parent,new Vector3(x,y,-.02f),template,size,Color.white,
            align,width,height,layerId,25);
        text.gameObject.AddComponent<NestedFadeGroupTextMeshPro>();
        return text;
    }

    private SpriteRenderer Art(Transform parent, string name, Sprite sprite, int order)
    {
        var image = Child(parent,name).AddComponent<SpriteRenderer>();
        image.sprite = sprite;
        image.sortingLayerID = layerId;
        image.sortingOrder = order;
        image.gameObject.AddComponent<NestedFadeGroupSpriteRenderer>();
        return image;
    }

    private FishingPortrait Portrait(Transform parent, float size)
    {
        var pivot = Child(parent,"Jitter").transform;
        var back = Art(parent,"Inset",inset,1);
        back.transform.localScale = Vector3.one * size;
        var icon = Art(pivot,"Fish",null,2);
        var chains = Art(pivot,"Chains",chain,3);
        chains.transform.localScale = Vector3.one * size;
        return new FishingPortrait { Pivot = pivot, Back = back, Icon = icon, Chains = chains };
    }

    private void Build()
    {
        input = GetComponent<InventoryPaneInput>();
        var quests = list.GetPane(InventoryPaneList.PaneTypes.Quests);
        template = quests.transform.Find("Description Pane/Text Desc").GetComponent<TextMeshPro>();
        layerId = template.GetComponent<MeshRenderer>().sortingLayerID;
        Instantiate(quests.transform.Find("Divider").gameObject,transform,false);
        var texture = FishingMapOverlay.Texture(1,192,192,() => FishingOverlayArt.Chains(192));
        chain = Sprite.Create(texture,new Rect(0,0,192,192),Vector2.one * .5f,192,0,SpriteMeshType.FullRect);
        var ground = FishingMapOverlay.Texture(4,128,128,() => FishingOverlayArt.Inset(128));
        inset = Sprite.Create(ground,new Rect(0,0,128,128),Vector2.one * .5f,128,0,SpriteMeshType.FullRect);
        var source = list.GetPane(InventoryPaneList.PaneTypes.Inv).transform.Find("Equipment/Template Collectable Item")
            .GetComponent<InventoryItemCollectable>();
        var effect = AccessTools.FieldRefAccess<InventoryItemCollectable,CaptureAnimationEvent>(source,"consumeEffect");
        rumble = AccessTools.FieldRefAccess<InventoryItemCollectable,VibrationDataAsset>(source,"consumeRumble");
        finalShake = AccessTools.FieldRefAccess<InventoryItemCollectable,VibrationDataAsset>(source,"consumeFinalShake");
        flash = Instantiate(effect.gameObject,transform,false);
        flash.SetActive(false);

        // Journal viewport starts at -8.43; region headings extend left to -0.85.
        var summary = Child(transform,"Fishing Progress",-4.64f,-7.51f).transform;
        caughtLabel = Text(summary,"Caught",0,1.35f,5.4f,7.2f);
        depositedLabel = Text(summary,"Deposited",0,.42f,5.4f,7.2f);
        caughtLabel.color = depositedLabel.color = new Color(.93f,.92f,.89f);
        var rule = Art(summary,"Rule",GetLeftPivotSprite(),20);
        rule.transform.localPosition = new Vector3(-2.65f,-.37f,0);
        rule.transform.localScale = new Vector3(5.3f,.025f,1);
        rule.GetComponent<NestedFadeGroupSpriteRenderer>().Color = new Color(.87f,.79f,.64f,.38f);
        stageLabel = Text(summary,"Next Stage",0,-1.2f,4.6f,7.2f);
        stageLabel.color = new Color(.87f,.79f,.64f);
        large = Portrait(Child(transform,"Portrait",13,-3.87f).transform,2.75f);
        title = Text(transform,"Name",13,-5.85f,7,8.1f,1);
        body = Text(transform,"Description",13,-9.2f,4.9f,7.85f,5.1f,TextAlignmentOptions.TopLeft);
        body.enableWordWrapping = true;
        cap = Art(transform,"Confirm",GetRoundedKeycapSprite(),20);
        cap.drawMode = SpriteDrawMode.Sliced;
        fill = Art(cap.transform,"Progress",GetLeftPivotSprite(),21);
        key = Text(cap.transform,"Key",0,0,4.3f,4);
        prefix = Text(transform,"Hold",0,0,5.7f,2);
        verb = Text(transform,"Action",0,0,5.7f,3);
    }
}
