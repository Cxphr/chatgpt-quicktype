using System;
using System.Runtime.InteropServices;

namespace QuickType.Premium;

internal sealed class ControlGesture : IDisposable
{
    const uint Injected = 0x12, KeyUp = 0x80;
    readonly KeyboardProc callback;
    readonly Action doubleTap;
    readonly Func<bool> cancel, guardingInput;
    readonly Func<bool> checkTarget;
    readonly Func<bool> insertCharacter;
    readonly bool[] suppressed = new bool[256];
    readonly byte[] keyboard = new byte[256];
    readonly char[] translated = new char[8];
    uint doubleTapMs;
    IntPtr hook, firstWindow;
    uint ctrl, downTime, firstRelease;
    bool clean, pending;
    internal bool Available => hook != IntPtr.Zero;
    internal bool Suspended { get; set; }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyEvent { public uint Key, Scan, Flags, Time; public nuint Extra; }
    delegate IntPtr KeyboardProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, KeyboardProc method, IntPtr library, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? module);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint scan,
        byte[] state, [Out] char[] text, int size, uint flags, IntPtr layout);

    internal ControlGesture(int doubleTapMs, Action doubleTap, Func<bool> cancel, Func<bool> guardingInput,
        Func<bool> checkTarget, Func<bool> insertCharacter)
    {
        this.doubleTapMs = (uint)doubleTapMs;
        this.doubleTap = doubleTap;
        this.cancel = cancel;
        this.guardingInput = guardingInput;
        this.checkTarget = checkTarget;
        this.insertCharacter = insertCharacter;
        callback = OnKey;
        hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0);
    }

    internal void ResetTaps() { ctrl = 0; pending = clean = false; }
    internal void UpdateTiming(int milliseconds)
    {
        if (doubleTapMs == (uint)milliseconds) return;
        doubleTapMs = (uint)milliseconds;
        ResetTaps();
    }
    static bool Held(int key) => QuickType.Native.GetAsyncKeyState(key) < 0;
    static uint Since(uint time, uint start) => unchecked(time - start);

    IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code == 0)
        {
            var e = Marshal.PtrToStructure<KeyEvent>(data);
            bool injected = (e.Flags & Injected) != 0;
#if QUICKTYPE_TEST
            if (e.Extra == 0x51544744u) injected = false;
#endif
            try
            {
                if (!injected && e.Key < 256 && Handle(e)) return new IntPtr(1);
            }
            catch (Exception) { ResetTaps(); cancel(); }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    bool Handle(KeyEvent e)
    {
        bool up = (e.Flags & KeyUp) != 0;
        if (suppressed[e.Key])
        {
            if (up) suppressed[e.Key] = false;
            return true;
        }
        if (Suspended) return false;
        if (e.Key is 0x11 or 0xA2 or 0xA3)
        {
            Control(e, up);
            return false;
        }
        if (up) return false;
        clean = pending = false;
        if (e.Key == 0x1B)
        {
            bool swallowed = cancel();
            suppressed[e.Key] = swallowed;
            return swallowed;
        }
        bool activating = guardingInput();
        if (!activating && !checkTarget()) return false;
        int printable = Printable(e);
        if (printable == 0) return false;
        suppressed[e.Key] = true;
        if (!activating && printable > 0) insertCharacter();
        return true;
    }

    void Control(KeyEvent e, bool up)
    {
        if (!up)
        {
            if (ctrl == e.Key) return;
            if (ctrl != 0) { pending = clean = false; return; }
            ctrl = e.Key;
            downTime = e.Time;
            clean = true;
            for (int key = 1; key < 255; key++)
            {
                if (key == 0x11 || key == e.Key || (!Held(key) && !suppressed[key])) continue;
                pending = clean = false;
                break;
            }
            return;
        }
        if (ctrl != e.Key) return;
        ctrl = 0;
        bool tap = clean && Since(e.Time, downTime) <= doubleTapMs;
        clean = false;
        if (!tap) { pending = false; return; }
        IntPtr window = QuickType.Native.GetForegroundWindow();
        if (pending && Since(e.Time, firstRelease) <= doubleTapMs && window == firstWindow)
        {
            pending = false;
            doubleTap();
        }
        else
        {
            pending = window != IntPtr.Zero;
            firstRelease = e.Time;
            firstWindow = window;
        }
    }

    int Printable(KeyEvent e)
    {
        bool ctrlHeld = Held(0x11), alt = Held(0x12);
        bool altGr = ctrlHeld && Held(0xA5) && !Held(0xA4);
        if (((ctrlHeld || alt) && !altGr) || Held(0x5B) || Held(0x5C)) return 0;
        keyboard[0x10] = Held(0x10) ? (byte)128 : (byte)0;
        keyboard[0x11] = ctrlHeld ? (byte)128 : (byte)0;
        keyboard[0x12] = alt ? (byte)128 : (byte)0;
        keyboard[0x14] = (byte)(GetKeyState(0x14) & 1);
        var foreground = QuickType.Native.GetForegroundWindow();
        uint thread = QuickType.Native.GetWindowThreadProcessId(foreground, out _);
        // Flag 4 queries the layout without updating the OS dead-key composition state.
        int count = ToUnicodeEx(e.Key, e.Scan, keyboard, translated, translated.Length, 4, GetKeyboardLayout(thread));
        bool printable = count > 0 && !char.IsControl(translated[0]);
        Array.Clear(translated);
        return count < 0 ? -1 : printable ? 1 : 0;
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }
}
