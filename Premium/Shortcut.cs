using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace QuickType.Premium;

internal sealed class Shortcut : Forms.NativeWindow, IDisposable
{
    const int HotkeyMessage = 0x0312;
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern int GetMessageTime();
    readonly Dictionary<string, int> registered = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<int, Action<int>> actions = new();
    bool capturing;
    const int CancelId = 0xBFFE;
    Action? cancelInsertion;
    int next = 1;

    internal Shortcut() => CreateHandle(new Forms.CreateParams { Parent = new IntPtr(-3) });

    internal static string? Format(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape && modifiers == ModifierKeys.None) return "Esc";
        if (modifiers == ModifierKeys.None || key is < Key.F1 or > Key.F24 or Key.F12) return null;
        string prefix = "";
        if (modifiers.HasFlag(ModifierKeys.Control)) prefix += "Ctrl+";
        if (modifiers.HasFlag(ModifierKeys.Alt)) prefix += "Alt+";
        if (modifiers.HasFlag(ModifierKeys.Shift)) prefix += "Shift+";
        if (modifiers.HasFlag(ModifierKeys.Windows)) prefix += "Win+";
        return prefix + key;
    }
    internal static void Defaults(Preferences p)
    {
        var defaults = new Preferences();
        p.OpenShortcut = defaults.OpenShortcut;
        p.ConfirmShortcut = defaults.ConfirmShortcut;
        p.ToggleShortcut = defaults.ToggleShortcut;
        p.CancelShortcut = defaults.CancelShortcut;
    }
    internal static bool Parse(string text, out uint flags, out uint vk)
    {
        flags = vk = 0;
        if (text.Equals("Esc", StringComparison.OrdinalIgnoreCase)) { vk = 27; return true; }
        string[] parts = text.Split('+');
        foreach (string part in parts.Take(parts.Length - 1))
        {
            uint flag = part.ToLowerInvariant() switch { "alt" => 1, "ctrl" => 2, "shift" => 4, "win" => 8, _ => 0 };
            if (flag == 0 || (flags & flag) != 0) return false;
            flags |= flag;
        }
        if (flags == 0 || !Enum.TryParse(parts[^1], true, out Key key) || key is < Key.F1 or > Key.F24 or Key.F12) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return true;
    }
    internal static bool Matches(string binding, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        return Parse(binding, out uint flags, out uint vk) && Format(key, Keyboard.Modifiers) is string typed &&
            Parse(typed, out uint typedFlags, out uint typedVk) && vk == typedVk && flags == typedFlags;
    }
    static string[] Bindings(Preferences p) => [p.OpenShortcut, p.ToggleShortcut, p.ConfirmShortcut];
    internal string? Conflict(Preferences p) => Update(p, null);
    internal string? Bind(Preferences p, params Action<int>[] callbacks) => Update(p, callbacks);

    internal void CaptureMode(bool enabled)
    {
        if (capturing == enabled) return;
        capturing = enabled;
        foreach (var entry in registered)
        {
            if (enabled) UnregisterHotKey(Handle, entry.Value);
            else if (Parse(entry.Key, out uint modifiers, out uint vk))
                RegisterHotKey(Handle, entry.Value, modifiers | 0x4000, vk);
        }
    }
    internal bool ArmInsertionCancel(string binding, Action cancel)
    {
        if (!Parse(binding, out uint modifiers, out uint vk) ||
            !RegisterHotKey(Handle, CancelId, modifiers | 0x4000, vk)) return false;
        cancelInsertion = cancel;
        return true;
    }
    internal void DisarmInsertionCancel()
    {
        if (cancelInsertion == null) return;
        cancelInsertion = null;
        UnregisterHotKey(Handle, CancelId);
    }

    string? Update(Preferences p, Action<int>[]? callbacks)
    {
        var keys = Bindings(p);
        var used = new HashSet<(uint, uint)>();
        foreach (string key in keys.Append(p.CancelShortcut))
        {
            if (!Parse(key, out uint m, out uint v) || (key != p.CancelShortcut && m == 0)) return "Combinaison de touches invalide / Invalid shortcut.";
            if (!used.Add((m, v))) return "Deux actions utilisent le même raccourci / Duplicate shortcut.";
        }
        var added = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in keys)
        {
            if (registered.ContainsKey(key) && !capturing) continue;
            Parse(key, out uint m, out uint v);
            int id = next++;
            if (!RegisterHotKey(Handle, id, m | 0x4000, v))
            {
                foreach (int temporary in added.Values) UnregisterHotKey(Handle, temporary);
                return $"Raccourci indisponible / Shortcut unavailable · {key}";
            }
            added.Add(key, id);
        }
        if (callbacks == null)
        {
            foreach (int temporary in added.Values) UnregisterHotKey(Handle, temporary);
            return null;
        }
        foreach (string removed in registered.Keys.Except(keys, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            UnregisterHotKey(Handle, registered[removed]);
            registered.Remove(removed);
        }
        foreach (var entry in added) registered.Add(entry.Key, entry.Value);
        actions = keys.Select((key, i) => (Id: registered[key], Action: callbacks[i])).ToDictionary(i => i.Id, i => i.Action);
        return null;
    }
    protected override void WndProc(ref Forms.Message message)
    {
        if (message.Msg == HotkeyMessage && message.WParam.ToInt32() == CancelId) cancelInsertion?.Invoke();
        else if (message.Msg == HotkeyMessage && actions.TryGetValue(message.WParam.ToInt32(), out var run)) run(GetMessageTime());
        else base.WndProc(ref message);
    }
    public void Dispose()
    {
        DisarmInsertionCancel();
        foreach (int id in registered.Values) UnregisterHotKey(Handle, id);
        DestroyHandle();
    }
}
