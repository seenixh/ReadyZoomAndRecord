using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>A key plus modifiers, stored in settings as text such as "Ctrl+Alt+1".</summary>
internal readonly record struct Hotkey(uint Modifiers, uint Vk)
{
    public bool IsEmpty => Vk == 0;

    static readonly Dictionary<Key, string> names = new()
    {
        [Key.OemPlus] = "=", [Key.OemMinus] = "-", [Key.OemComma] = ",", [Key.OemPeriod] = ".",
        [Key.OemQuestion] = "/", [Key.OemSemicolon] = ";", [Key.OemTilde] = "`", [Key.OemOpenBrackets] = "[",
        [Key.OemCloseBrackets] = "]", [Key.OemPipe] = "\\", [Key.OemQuotes] = "'", [Key.OemBackslash] = "<>",
        [Key.Add] = "Num Plus", [Key.Subtract] = "Num Minus", [Key.Multiply] = "Num *", [Key.Divide] = "Num /",
        [Key.Decimal] = "Num .", [Key.Prior] = "PageUp", [Key.Next] = "PageDown", [Key.Snapshot] = "PrintScreen",
        [Key.Return] = "Enter", [Key.Back] = "Backspace", [Key.Capital] = "CapsLock", [Key.Escape] = "Esc",
        [Key.Scroll] = "ScrollLock", [Key.Insert] = "Ins", [Key.Delete] = "Del",
    };

    public static string KeyName(Key key)
    {
        if (names.TryGetValue(key, out var n)) return n;
        if (key >= Key.D0 && key <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return "Num " + (key - Key.NumPad0);
        return key.ToString();
    }

    public override string ToString()
    {
        if (IsEmpty) return "";
        var parts = new List<string>();
        if ((Modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((Modifiers & MOD_ALT) != 0) parts.Add("Alt");
        if ((Modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((Modifiers & MOD_WIN) != 0) parts.Add("Win");
        parts.Add(KeyName(KeyInterop.KeyFromVirtualKey((int)Vk)));
        return string.Join("+", parts);
    }

    public static Hotkey Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return default;
        uint mods = 0; Key key = Key.None;
        foreach (var raw in text.Split('+'))
        {
            var t = raw.Trim();
            switch (t.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= MOD_CONTROL; continue;
                case "alt": mods |= MOD_ALT; continue;
                case "shift": mods |= MOD_SHIFT; continue;
                case "win": case "windows": mods |= MOD_WIN; continue;
            }
            var named = names.FirstOrDefault(kv => string.Equals(kv.Value, t, StringComparison.OrdinalIgnoreCase));
            if (named.Value != null) key = named.Key;
            else if (t.Length == 1 && char.IsDigit(t[0])) key = Key.D0 + (t[0] - '0');
            else if (t.StartsWith("Num ", StringComparison.OrdinalIgnoreCase) && t.Length == 5 && char.IsDigit(t[4])) key = Key.NumPad0 + (t[4] - '0');
            else if (Enum.TryParse(t, true, out Key k)) key = k;
        }
        if (key == Key.None) return default;
        return new Hotkey(mods, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    public static uint ModsFrom(ModifierKeys m) =>
        ((m & ModifierKeys.Control) != 0 ? MOD_CONTROL : 0) | ((m & ModifierKeys.Alt) != 0 ? MOD_ALT : 0) |
        ((m & ModifierKeys.Shift) != 0 ? MOD_SHIFT : 0) | ((m & ModifierKeys.Windows) != 0 ? MOD_WIN : 0);

    /// <summary>Keys that are fine on their own (no Ctrl/Alt/Shift/Win needed).</summary>
    public static bool StandsAlone(Key k) => (k >= Key.F1 && k <= Key.F24) || k is Key.Pause or Key.Scroll or Key.Snapshot;
}

/// <summary>Global hotkeys through RegisterHotKey on one message window (no keyboard hooks).</summary>
internal sealed class HotkeyManager
{
    readonly IntPtr hwnd;
    readonly Dictionary<int, Action> actions = new();

    public HotkeyManager(IntPtr hwnd) { this.hwnd = hwnd; }

    /// <returns>null when registered, otherwise why it could not be.</returns>
    public string? Register(int id, Hotkey hk, bool repeat, Action action)
    {
        Unregister(id);
        if (hk.IsEmpty) return null;
        uint mods = hk.Modifiers | (repeat ? 0 : MOD_NOREPEAT);
        if (!RegisterHotKey(hwnd, id, mods, hk.Vk))
        {
            int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            return err == ERROR_HOTKEY_ALREADY_REGISTERED ? "Another app is already using this shortcut." : $"Windows refused this shortcut (error {err}).";
        }
        actions[id] = action;
        return null;
    }

    public void Unregister(int id)
    {
        if (actions.Remove(id)) UnregisterHotKey(hwnd, id);
    }

    public bool IsRegistered(int id) => actions.ContainsKey(id);

    public void UnregisterAll()
    {
        foreach (var id in actions.Keys.ToList()) Unregister(id);
    }

    public bool Handle(int msg, IntPtr wParam)
    {
        if (msg != WM_HOTKEY) return false;
        if (actions.TryGetValue(wParam.ToInt32(), out var a))
        {
            try { a(); } catch (Exception ex) { Log.Error("hotkey", ex); }
        }
        return true;
    }
}
