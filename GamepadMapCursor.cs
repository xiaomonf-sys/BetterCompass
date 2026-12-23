using InControl;
using UnityEngine;
using UnityEngine.UI;
using static BetterCompass.QuestMapOverlay;

namespace BetterCompass;

internal static class GamepadMapCursor
{
    private static readonly GamepadMapCursorState state = new();
    private static RectTransform root, sight;
    private static InventoryMapManager currentMap;
    private static GamepadMapPrompts prompts;
    private static bool leftPanning;
    internal static bool WaterVisible { private get; set; }
    private static Vector2 right, left;
    private static readonly Image[] facets = new Image[4];
    private static bool bestSnap;
    private static float bestSnapDistSq = float.MaxValue;
    private static Vector2 bestSnapPos;
    internal static float SnapRadius => 22f * Mathf.Clamp(Screen.height / 1080f, .7f, 2f);
    internal static bool Hovering { private get; set; }
    internal static bool IsActive => state.IsActive;
    internal static Vector2 Position => new(state.X, state.Y);
    internal static bool InspectPressed => state.InspectPressed;
    internal static bool WheelOpen => state.WheelOpen;
    internal static bool ClaimInspect() => state.ClaimInspect();

    internal static void OfferSnap(Vector2 screenPos, float maxRadius = -1f)
    {
        if (!IsActive || WheelOpen || leftPanning) return;
        float r = maxRadius > 0f ? maxRadius : SnapRadius;
        float d2 = (screenPos - Position).sqrMagnitude;
        if (d2 <= r * r && (!bestSnap || d2 < bestSnapDistSq))
        {
            bestSnap = true;
            bestSnapDistSq = d2;
            bestSnapPos = screenPos;
        }
    }

    internal static GamepadMapCursorState Marker(bool hover, int count)
    {
        state.Marker(hover, Time.unscaledTime, right.x, right.y, left.x, left.y, count);
        return state;
    }

    internal static bool MarkerInProgress => state.MarkerInProgress;
    internal static void CancelMarker() => state.CancelMarker();

    internal static void Update(GameManager gm, bool suppressInput, KeyCode modifier)
    {
        Hovering = WaterVisible = false;
        var map = gm && gm.playerData?.isInventoryOpen == true ? gm.gameMap : null;
        var manager = map ? Manager(map) : null;
        var pane = manager ? manager.GetComponent<InventoryPane>() : null;
        if (!pane || !pane.IsPaneActive || !manager.isActiveAndEnabled || !Application.isFocused)
        {
            Hide();
            return;
        }
        var d = InControl.InputManager.ActiveDevice;
        if (d == null || d == InputDevice.Null)
        {
            Hide();
            return;
        }
        right = new Vector2(d?.RightStick?.X ?? 0, d?.RightStick?.Y ?? 0);
        left = new Vector2(d?.LeftStick?.X ?? 0, d?.LeftStick?.Y ?? 0);
        currentMap = manager;
        leftPanning = left.sqrMagnitude > .15f * .15f ||
            (gm.inputHandler?.inputActions != null &&
             gm.inputHandler.inputActions.MoveVector.Value.sqrMagnitude > .15f * .15f);
        bool blocked = suppressInput || PlacingPin(map) || ZoomRoutine(manager) != null ||
            MapCursor.ModifierHeld(modifier) || Input.GetMouseButton(0) || Input.GetMouseButton(1) ||
            Input.GetMouseButton(2) || Input.GetMouseButton(3) || Input.GetMouseButton(4) ||
            Input.GetMouseButton(5) || Input.GetMouseButton(6) || KeyboardDown();
        state.SetSnap(bestSnap && !leftPanning, bestSnapPos.x, bestSnapPos.y);
        bestSnap = false;
        bestSnapDistSq = float.MaxValue;
        state.Update(true, gm.inputHandler && gm.inputHandler.lastActiveController == BindingSourceType.DeviceBindingSource,
            blocked, Screen.width, Screen.height, Time.unscaledDeltaTime, right.x, right.y,
            d?.RightStickButton?.IsPressed == true, d?.LeftStickButton?.IsPressed == true, leftPanning);
    }

    private static bool KeyboardDown()
    {
        // Input.anyKeyDown alone includes joystick buttons.
        if (!Input.anyKeyDown) return false;
        foreach (var key in CompassMenuView.Keys)
            if (Input.GetKeyDown(key)) return true;
        return false;
    }

    internal static void Hide()
    {
        bestSnap = false;
        bestSnapDistSq = float.MaxValue;
        state.SetSnap(false, 0, 0);
        state.Update(false, false, false, 0, 0, 0, 0, 0, false, false);
        prompts?.Hide();
        if (root) root.gameObject.SetActive(false);
    }

    internal static void Draw()
    {
        if (!IsActive)
        {
            prompts?.Hide();
            if (root && root.gameObject.activeSelf) root.gameObject.SetActive(false);
            return;
        }
        if (!root) Create();
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        sight.anchoredPosition = new Vector2(Mathf.Round(state.X), Mathf.Round(state.Y));
        bool lit = (Hovering || bestSnap) && !WheelOpen;
        foreach (var facet in facets) facet.color = lit ? UiKit.Brass : UiKit.Bright;
        if (prompts == null || !prompts.Matches(currentMap))
        {
            prompts?.Destroy();
            prompts = new GamepadMapPrompts(currentMap);
        }
        prompts.Draw(Zoomed(currentMap), WheelOpen, WaterVisible);
    }

    private static void Create()
    {
        root = UiKit.Rect(null, "BetterCompass.Gamepad");
        Object.DontDestroyOnLoad(root.gameObject);
        var canvas = root.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30500;
        sight = UiKit.Rect(root, "Sight");
        UiKit.Place(sight, 0, 0, 0, 0, 0, 0, 0, 0);
        // Hollow diamond leaves small pins visible. Draw the ink layer first.
        for (int layer = 0; layer < 2; layer++)
        for (int i = 0; i < 4; i++)
        {
            var axis = UiKit.Rect(sight, "Axis");
            UiKit.Fill(axis);
            axis.localRotation = Quaternion.Euler(0, 0, i * 90);
            float w = layer == 0 ? 2 : 1;
            var color = layer == 0 ? UiKit.Rgb(0x080911, .84f) : UiKit.Bright;
            var tick = UiKit.Rect(axis, "Tick");
            UiKit.Place(tick, 0, 0, 0, 0, -w, 11-w, w, 16+w);
            UiKit.Tint(tick, color);
            var edge = UiKit.Rect(axis, "Facet");
            UiKit.Place(edge, 0, 0, 0, 0, -1-w, 5-w, 11+w, 5+w);
            edge.localRotation = Quaternion.Euler(0, 0, -45);
            var face = UiKit.Tint(edge, color);
            if (layer == 1) facets[i] = face;
        }
    }

    internal static void Dispose()
    {
        Hide();
        if (root) Object.Destroy(root.gameObject);
        prompts?.Destroy();
        prompts = null;
    }
}
