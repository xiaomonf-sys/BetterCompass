using System;
using BetterCompass;
using UnityEngine;

internal static class GamepadChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var s = new GamepadMapCursorState();
        void Frame(float now = 0, float x = 0, float y = 0, bool l = false, bool r = false,
            bool hover = false, float lx = 0, float ly = 0, bool device = false,
            bool mouse = false, bool open = true, float dt = .1f, bool pan = false)
        {
            s.Update(open, device, mouse, 1600, 1000, dt, x, y, r, l, pan);
            s.Marker(hover, now, x, y, lx, ly, 8);
        }

        Frame();
        check(!s.IsActive, "mouse map starts without reticle");
        Frame(device: true);
        check(s.IsActive && s.X == 800 && s.Y == 500, "device activation centers sight");
        Frame(x: .18f);
        check(s.X == 800, "deadzone boundary");
        Frame(x: .59f);
        check(Math.Abs(s.X - 812.825f) < .001f, "precision curve scales with height and unscaled time");
        Frame(x: 1, y: -1, dt: 10);
        check(s.X == 1582 && s.Y == 18, "lower right clamp");
        Frame(x: -1, y: 1, dt: 10);
        check(s.X == 18 && s.Y == 982, "upper left clamp");
        Frame(open: false, device: true);
        check(!s.IsActive, "closed map hides sight");
        Frame(device: true);
        check(s.X == 800 && s.Y == 500, "reopen resets position");
        Frame(mouse: true, device: true, r: true, l: true);
        check(!s.IsActive && !s.InspectPressed && !s.WheelOpen, "mouse or modal wins simultaneous input");
        Frame(device: true, r: true, l: true);
        check(!s.IsActive, "stale device and held buttons cannot replay after suppression");
        Frame();
        Frame(r: true);
        check(s.IsActive && s.InspectPressed, "R3 activates and inspects");
        check(s.ClaimInspect() && !s.ClaimInspect() && !s.ClaimInspect(), "only first overlapping popup claims R3");
        Frame(r: true);
        check(!s.InspectPressed, "held R3 does not retrigger");
        Frame();
        Frame(r: true);
        check(s.InspectPressed && s.ClaimInspect(), "R3 rearms after release");
        Frame(1, l: true, hover: true);
        check(!s.WheelOpen && !s.Delete, "marker waits for tap or hold");
        Frame(1.249f);
        check(s.Delete && s.Placement < 0, "short release deletes original target");
        Frame(2, l: true, hover: true);
        Frame(2.25f, l: true, y: 1);
        check(!s.Delete && s.WheelOpen && s.Sector == 0, "quarter-second boundary opens wheel");
        Frame(2.4f, x: 1);
        check(s.Placement == 2 && !s.Delete && !s.WheelOpen, "release samples current stick");
        Frame(3, l: true, x: -1, ly: 1);
        check(s.WheelOpen && s.Sector == 6, "empty L3 opens immediately; right stick wins");
        Frame(3.1f, l: true, x: .24f, ly: -.35f);
        check(s.Sector == 4, "left fallback at selection threshold");
        Frame(3.2f, l: true, x: .25f, ly: 1);
        check(s.Sector == -1, "fallback boundary and neutral band");
        Frame(3.3f, l: true, x: .7f, y: .7f, r: true);
        check(s.Sector == 1 && !s.InspectPressed, "clockwise diagonal, no inspect during wheel");
        Frame(3.4f);
        check(s.Placement < 0 && !s.Delete && !s.WheelOpen, "neutral release cancels");
        check(s.X == 800 && s.Y == 500, "sight frozen through wheel release");
        Frame(4, x: 1);
        check(Math.Abs(s.X - 838f) < .001f, "motion resumes after wheel");
        s.SetSnap(true, 850, 500);
        Frame(4.1f, x: 1);
        float aimed = 838f + 38f * .78f;
        check(Math.Abs(s.X - aimed) < .001f, "right-stick assist retains 78% speed");
        s.SetSnap(true, 870, 510);
        Frame();
        float k = 1f - MathF.Exp(-.8f);
        check(Math.Abs(s.X - (aimed + (870 - aimed) * k)) < .001f &&
            Math.Abs(s.Y - (500 + 10 * k)) < .001f, "release uses exponential damping at 8/s");
        for (int i = 0; i < 10; i++) Frame();
        check(s.X == 870 && s.Y == 510, "settles exactly");
        s.SetSnap(true, 875, 510);
        Frame();
        check(s.X == 870, "settled sight ignores later targets");
        s.SetSnap(false, 0, 0);
        Frame(x: 1);
        s.SetSnap(true, 913, 510);
        Frame(pan: true);
        s.SetSnap(true, 913, 510);
        Frame();
        check(s.X == 908, "pan prevents pull and disarms settling after pan");
        Frame(x: 1, pan: true);
        check(s.X == 946, "simultaneous sticks get full speed");
        Frame(x: 1);
        s.SetSnap(true, 1001, 510);
        Frame();
        check(s.X == 984, "17px outside scaled settle radius at 1000p");
        s.SetSnap(false, 0, 0);
        Frame(x: 1);
        s.SetSnap(true, 1027, 510);
        Frame(6, l: true);
        s.SetSnap(true, 1027, 510);
        Frame(6.05f, l: true);
        check(s.WheelOpen && s.X == 1022 && s.Y == 510, "wheel freezes aimed sight");
        Frame(6.1f);
        Frame(x: 1);
        s.SetSnap(true, 1065, 510);
        Frame(mouse: true);
        check(!s.IsActive && s.X == 1060, "inactive sight ignores nearby snap");
        Frame(5, l: true);
        Frame(5.1f, mouse: true, x: 1);
        check(!s.WheelOpen && !s.Delete && s.Placement < 0, "handover cancels without edits");
        Frame(6, l: true, hover: true);
        Frame(6.25f, y: -1);
        check(s.Placement == 4 && !s.Delete, "hold threshold crossed on release never deletes");

        check(MenuShortcut.EntryKeycap(KeyCode.F6, false) == "F6", "keyboard entry keycap uses bound key");
        check(MenuShortcut.EntryKeycap(KeyCode.F6, true) == "R3", "gamepad entry keycap shows R3");
        check(MenuShortcut.EntryKeycap(KeyCode.None, true) == "R3", "gamepad entry keycap shows R3 even when keyboard key is unbound");
        check(MenuShortcut.EntryKeycap(KeyCode.None, false) == "", "unbound keyboard entry keycap is empty");
    }
}
