using System;
using UnityEngine;

namespace BetterCompass;

internal static class MenuShortcut
{
    internal static bool Pressed(KeyCode key, bool listening, Func<KeyCode, bool> keyDown) =>
        !listening && key != KeyCode.None && keyDown(key);

    internal static string ReturnHint(KeyCode key) =>
        key == KeyCode.None ? "Esc 返回" : Name(key) + " / Esc 返回";

    internal static string EntryKeycap(KeyCode key, bool gamepad) =>
        gamepad ? "R3" : Name(key);

    internal static string Name(KeyCode key) => key switch
    {
        KeyCode.None => "",
        >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => (key - KeyCode.Alpha0).ToString(),
        >= KeyCode.Keypad0 and <= KeyCode.Keypad9 => "Num " + (key - KeyCode.Keypad0),
        KeyCode.LeftControl => "L Ctrl", KeyCode.RightControl => "R Ctrl",
        KeyCode.LeftShift => "L Shift", KeyCode.RightShift => "R Shift",
        KeyCode.LeftAlt => "L Alt", KeyCode.RightAlt => "R Alt",
        KeyCode.UpArrow => "↑", KeyCode.DownArrow => "↓",
        KeyCode.LeftArrow => "←", KeyCode.RightArrow => "→",
        KeyCode.PageUp => "PgUp", KeyCode.PageDown => "PgDn",
        KeyCode.Return => "Enter", KeyCode.Backspace => "Bksp",
        KeyCode.Minus => "-", KeyCode.Equals => "=",
        KeyCode.BackQuote => "`", KeyCode.Backslash => "\\",
        KeyCode.LeftBracket => "[", KeyCode.RightBracket => "]",
        KeyCode.Slash => "/", KeyCode.Semicolon => ";", KeyCode.Quote => "'",
        KeyCode.Comma => ",", KeyCode.Period => ".",
        _ => key.ToString()
    };
}
