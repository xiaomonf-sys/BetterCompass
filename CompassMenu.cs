using System;
using GlobalEnums;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BetterCompass;

internal sealed class CompassMenu : IDisposable
{
    internal const string Title = "更好的指南针";
    internal static bool UseBuiltInMenu() => Needed(BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey);
    internal static bool Needed(Func<string, bool> installed) =>
        !installed(Characters.ModMenuId) && !installed("local.silksong.modmenu");

    internal enum BackAction { CancelBinding, CloseCollectibles, ReturnToPause }
    internal static BackAction Back(bool listening, bool child) =>
        listening ? BackAction.CancelBinding : child ? BackAction.CloseCollectibles : BackAction.ReturnToPause;

    private readonly Settings settings;
    private readonly CollectibleMenuView child;
    private readonly Action<string> error;
    private MenuScreen screen;
    private CanvasGroup controls;
    private PauseMenuButton options;
    private Button entry;
    private Text keyLabel;
    private string displayedCap;
    private UiKit kit;
    private RectTransform canvasRoot, entryFrame;
    private readonly System.Collections.Generic.List<BaseInputModule> suspended = new();
    private CompassPointerModule pointer;
    private bool requested, submitHeld, cancelHeld, r3Held, lastGamepad;
    private int repeatDirection;
    private float nextRepeat;

    // The game's PlayerActionSet is leased while the menu is visible. Read its
    // device bindings directly, including swapped submit/cancel layouts.
    private static bool Held(InControl.InputDevice device, InControl.PlayerAction action, bool fallback)
    {
        if (device == null || action == null) return fallback;
        bool bound = false;
        foreach (var binding in action.Bindings)
        {
            if (binding is not InControl.DeviceBindingSource source) continue;
            bound = true;
            if (source.GetState(device)) return true;
        }
        return !bound && fallback;
    }

    private void Navigate(InControl.InputDevice device, bool submit)
    {
        float x = device?.DPad?.X ?? 0, y = device?.DPad?.Y ?? 0;
        if (x == 0 && y == 0)
        {
            x = device?.LeftStick?.X ?? 0;
            y = device?.LeftStick?.Y ?? 0;
        }
        int direction = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) < .55f ? 0 :
            Mathf.Abs(y) >= Mathf.Abs(x) ? (y > 0 ? -1 : 1) : (x > 0 ? 2 : -2);
        bool first = direction != repeatDirection;
        repeatDirection = direction;
        if (!submit && (direction == 0 || !first && Time.unscaledTime < nextRepeat)) return;
        nextRepeat = Time.unscaledTime + (first ? .36f : .105f);
        events.SetSelectedGameObject(null);
        int move = !submit && Mathf.Abs(direction) == 1 ? direction : 0;
        int adjust = submit ? 0 : direction / 2;
        if (child.IsOpen) child.Navigate(move, adjust != 0 || submit);
        else view.Navigate(move, adjust, submit, first);
    }
    internal bool Preview => IsOpen && view.Preview && !child.IsOpen;
    private Selectable next;
    private CompassMenuView view;
    internal InControl.PlayerActionSet HeldActions { get; private set; }
    private GameObject fallback, selection;
    private bool shortcut, frozen;
    private float resumeScale;
    private EventSystem events;
    private bool navigation, raycasts, closing;
    private float alpha;
    internal bool IsOpen { get; private set; }

    internal CompassMenu(Settings settings, CollectibleMenuView child, Action<string> error)
    {
        this.settings = settings;
        this.child = child;
        this.error = error;
    }

    // Sample once before Tick commits a binding. Never replay the captured press.
    internal void ReadShortcut() =>
        shortcut = MenuShortcut.Pressed(settings.MenuKey.Value, view?.Listening == true, Input.GetKeyDown);

    internal static bool ShouldOpen(bool focused, bool transition, bool key, bool click) =>
        focused && !transition && (key || click);

    // Consume both sources once, after the native EventSystem has processed clicks.
    private static bool IsGamepad(GameManager gm) =>
        gm && gm.inputHandler && gm.inputHandler.lastActiveController == InControl.BindingSourceType.DeviceBindingSource;

    internal void Tick(GameManager gm)
    {
        var device = InControl.InputManager.ActiveDevice;
        bool r3Down = device != null && device != InControl.InputDevice.Null && device.RightStickButton?.IsPressed == true;
        bool r3Pressed = r3Down && !r3Held;
        r3Held = r3Down;
        lastGamepad = IsGamepad(gm);
        bool entryVisible = entryFrame && entryFrame.gameObject.activeSelf;
        bool key = shortcut, click = requested;
        shortcut = requested = false;
        bool transition = gm && gm.IsInSceneTransition;
        if (transition || (IsOpen && (!events || events != EventSystem.current || !events.isActiveAndEnabled)))
        {
            Detach();
            return;
        }
        if (!IsOpen && !ShouldOpen(Application.isFocused, transition, key, click || (entryVisible && r3Pressed)))
        {
            UpdateEntry(gm);
            return;
        }
        var actions = gm && gm.inputHandler ? gm.inputHandler.inputActions : null;
        bool submit = Held(device, actions?.MenuSubmit, device?.Action1?.IsPressed == true);
        bool cancel = Held(device, actions?.MenuCancel, device?.Action2?.IsPressed == true);
        bool confirm = submit && !submitHeld, back = cancel && !cancelHeld;
        submitHeld = submit;
        cancelHeld = cancel;
        if (!IsOpen)
        {
            repeatDirection = 0;
            Open(gm);
            if (IsOpen && submit) view.Navigate(0, 0, false, true);
        }
        else if (closing)
        {
            if (!Input.GetKey(KeyCode.Escape) && !cancel) Close(true);
        }
        else if (Application.isFocused && (back || Input.GetKeyDown(KeyCode.Escape)))
        {
            switch (Back(view.Listening, child.IsOpen))
            {
                case BackAction.CancelBinding: view.DismissPrompt(); break;
                case BackAction.CloseCollectibles: child.Close(); break;
                default:
                    if (view.HasPrompt) view.DismissPrompt();
                    else closing = true; // Lease input until Back is released.
                    break;
            }
        }
        else if (Application.isFocused && !view.Listening && (key || r3Pressed))
            Close(true);
        else if (Application.isFocused && !view.HasPrompt && !Input.GetMouseButton(0))
            Navigate(device, confirm);
        if (!IsOpen) return;
        if (frozen && Time.timeScale != 0)
        {
            resumeScale = Time.timeScale;
            Time.timeScale = 0;
        }
        MapCursor.Set(CursorUser.Configuration, true);
        view.Tick(child.IsOpen);
    }

    private void UpdateEntry(GameManager gm)
    {
        CanvasGroup group = null;
        MenuScreen pause = null;
        if (gm && (gm.isPaused || gm.IsMenuScene()))
        {
            var ui = UIManager.instance;
            if (ui && !ui.IsFadingMenu)
            {
                if (gm.isPaused && ui.menuState == MainMenuState.PAUSE_MENU && ui.pauseMenuScreen)
                {
                    pause = ui.pauseMenuScreen;
                    group = pause.ScreenCanvasGroup;
                }
                else if (ui.menuState == MainMenuState.MAIN_MENU && gm.IsMenuScene())
                    group = ui.mainMenuScreen;
            }
        }
        bool visible = group && group.isActiveAndEnabled && group.interactable && group.alpha > .85f;
        if (!visible)
        {
            if (entryFrame && entryFrame.gameObject.activeSelf) Detach();
            return;
        }
        if (screen != pause || controls != group) Detach();
        EnsureCanvas();
        UpdateKeycap();
        controls = group;
        entryFrame.gameObject.SetActive(true);
        if (screen != pause)
        {
            screen = pause;
            var source = screen.transform.Find("Container/Controls/OptionsButton");
            options = source ? source.GetComponent<PauseMenuButton>() : null;
        }
        if (options && options.navigation.selectOnDown != entry) Link();
    }

    private void EnsureCanvas()
    {
        if (!canvasRoot)
        {
            kit = new UiKit();
            canvasRoot = UiKit.Rect(null, "BetterCompass.Settings");
            Object.DontDestroyOnLoad(canvasRoot.gameObject);
            var canvas = canvasRoot.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 31000;
            var scaler = canvasRoot.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.referenceResolution = new Vector2(1920, 1080);
            canvasRoot.gameObject.AddComponent<GraphicRaycaster>();
            CreateEntry();
        }
        canvasRoot.gameObject.SetActive(true);
    }

    private void CreateEntry()
    {
        var frame = entryFrame = UiKit.Rect(canvasRoot, "Mods entry");
        UiKit.Place(frame, 0, 0, 0, 0, 36, 64, 328, 132);
        var surface = UiKit.Inset(frame, UiKit.Rgb(0x8B6B56), UiKit.Frame);
        var (button, label) = kit.Action(surface, Title, () => requested = true, 25);
        UiKit.Fill((RectTransform)button.transform);
        UiKit.Place(label.rectTransform, 0, 0, 0, 1, 24, 0, 201, 0);
        label.alignment = TextAnchor.MiddleLeft;
        var rule = UiKit.Rect(surface, "Brass accent");
        UiKit.Place(rule, 0, 0, 0, 1, 0, 0, 4, 0);
        UiKit.Tint(rule, UiKit.Brass);
        var keycap = UiKit.Rect(button.transform, "Shortcut");
        UiKit.Place(keycap, 1, .5f, 1, .5f, -76, -16, -13, 16);
        UiKit.Tint(keycap, UiKit.Field);
        keyLabel = kit.Caption(keycap, "", 17, UiKit.Brass, TextAnchor.MiddleCenter);
        displayedCap = null;
        entry = button;
    }

    private void UpdateKeycap()
    {
        string text = MenuShortcut.EntryKeycap(settings.MenuKey.Value, lastGamepad);
        if (displayedCap == text) return;
        displayedCap = text;
        var cap = (RectTransform)keyLabel.transform.parent;
        bool show = text.Length > 0;
        cap.gameObject.SetActive(show);
        keyLabel.text = text;
        float width = show ? Mathf.Max(63, keyLabel.preferredWidth + 18) : 0;
        if (show) UiKit.Place(cap, 1, .5f, 1, .5f, -13 - width, -16, -13, 16);
        UiKit.Place(entryFrame, 0, 0, 0, 0, 36, 64, 328 + Mathf.Max(0, width - 63), 132);
    }

    private void Link()
    {
        var up = options.navigation;
        next = up.selectOnDown;
        if (!next) return;
        var middle = new Navigation { mode = Navigation.Mode.Explicit };
        middle.selectOnUp = options;
        middle.selectOnDown = next;
        entry.navigation = middle;
        up.selectOnDown = entry;
        options.navigation = up;
        var down = next.navigation;
        down.selectOnUp = entry;
        next.navigation = down;
    }

    private void Open(GameManager gm)
    {
        try
        {
            EnsureCanvas();
            view ??= new CompassMenuView(canvasRoot, kit, settings, () => closing = true, error);
            events = EventSystem.current;
            if (!events || !events.isActiveAndEnabled)
            {
                fallback = new GameObject("BetterCompass.Settings.Events");
                events = fallback.AddComponent<EventSystem>();
            }
            selection = events.currentSelectedGameObject;
            navigation = events.sendNavigationEvents;
            if (controls)
            {
                raycasts = controls.blocksRaycasts;
                alpha = controls.alpha;
            }
            IsOpen = true;
            HeldActions = gm && gm.inputHandler ? gm.inputHandler.inputActions : null;
            HeldActions?.ClearInputState();
            if (gm && (gm.GameState == GameState.PLAYING || gm.GameState == GameState.CUTSCENE))
            {
                resumeScale = Time.timeScale;
                frozen = true;
                Time.timeScale = 0;
            }
            events.sendNavigationEvents = false;
            events.SetSelectedGameObject(null);
            foreach (var module in events.GetComponents<BaseInputModule>())
            {
                if (!module.enabled) continue;
                suspended.Add(module);
                module.enabled = false;
            }
            pointer = events.gameObject.AddComponent<CompassPointerModule>();
            entryFrame.gameObject.SetActive(false);
            if (controls)
            {
                controls.blocksRaycasts = false;
                controls.alpha = 0;
            }
            view.Show();
        }
        catch (Exception ex)
        {
            error($"Cannot open settings: {ex}");
            Dispose();
        }
    }

    internal void Close(bool focus)
    {
        if (!IsOpen) return;
        closing = IsOpen = false;
        if (frozen && Time.timeScale == 0) Time.timeScale = resumeScale;
        frozen = false;
        HeldActions?.ClearInputState();
        HeldActions = null;
        if (events) events.SetSelectedGameObject(null);
        if (pointer)
        {
            pointer.enabled = false;
            Object.Destroy(pointer);
        }
        foreach (var module in suspended)
            if (module) module.enabled = true;
        suspended.Clear();
        if (entry)
        {
            UpdateKeycap();
            entryFrame.gameObject.SetActive(controls && controls.isActiveAndEnabled);
        }
        if (fallback)
        {
            fallback.SetActive(false);
            Object.Destroy(fallback);
            fallback = null;
        }
        if (events) events.sendNavigationEvents = navigation;
        if (controls)
        {
            controls.alpha = alpha;
            controls.blocksRaycasts = raycasts;
        }
        child.Close();
        view.Hide();
        if (focus && events && events.isActiveAndEnabled && selection && selection.activeInHierarchy)
            events.SetSelectedGameObject(selection);
        selection = null;
    }

    private void Detach()
    {
        requested = shortcut = false;
        Close(false);
        if (entryFrame && entryFrame.gameObject.activeSelf) entryFrame.gameObject.SetActive(false);
        if (entry)
        {
            if (options && options.navigation.selectOnDown == entry)
            {
                var up = options.navigation;
                up.selectOnDown = next;
                options.navigation = up;
            }
            if (next && next.navigation.selectOnUp == entry)
            {
                var down = next.navigation;
                down.selectOnUp = options;
                next.navigation = down;
            }
            options = null;
            next = null;
        }
        screen = null;
        controls = null;
    }

    public void Dispose()
    {
        Detach();
        view?.Dispose();
        view = null;
        if (canvasRoot) Object.Destroy(canvasRoot.gameObject);
        canvasRoot = null;
        kit?.Dispose();
        kit = null;
    }
}


internal sealed class CompassPointerModule : StandaloneInputModule
{
    public override bool ShouldActivateModule() => isActiveAndEnabled;
    public override void ActivateModule() { }
    public override void DeactivateModule()
    {
        if (isActiveAndEnabled) base.DeactivateModule();
    }
}
