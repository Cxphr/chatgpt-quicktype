using System;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickType
{
    internal static class Native
    {
        internal const uint ForegroundEvent = 0x0003;
        internal const uint DestroyEvent = 0x8001;
        internal const uint HideEvent = 0x8003;
        internal const uint FocusEvent = 0x8005;
        internal const uint SelectionEvent = 0x8006;
        internal const int BusyGui = 0x1E; // Move/size, system menu, menu or popup menu.
        internal const int EditReadOnly = 0x0800;
        internal const int EditMultiline = 0x0004;
        internal const int EditPassword = 0x0020;
        internal const uint EmGetSelection = 0x00B0;
        internal const uint EmReplaceSelection = 0x00C2;
        internal const uint EmGetLimit = 0x00D5;
        internal const uint EmGetOptions = 0x044E;
        internal const uint WmGetTextLength = 0x000E;
        internal const uint EditMessageFlags = 0x23; // BLOCK, ABORTIFHUNG, ERRORONEXIT.
        internal const uint EditTimeoutMs = 100;

        internal delegate void EventProc(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)]
        internal struct GuiInfo
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        internal static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, EventProc callback, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")]
        internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")]
        internal static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetAncestor(IntPtr window, uint flag);
        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        internal static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")]
        internal static extern bool IsWindowUnicode(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr window, StringBuilder name, int size);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
        static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", ExactSpelling = true)]
        static extern IntPtr GetEditSelection(IntPtr window, uint message, ref uint start, ref uint end, uint flags, uint timeout, out UIntPtr result);
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", ExactSpelling = true)]
        static extern IntPtr GetEditValue(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out UIntPtr result);
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern IntPtr ReplaceEditSelection(IntPtr window, uint message, IntPtr wParam, string text, uint flags, uint timeout, out UIntPtr result);

        [DllImport("kernel32.dll")]
        internal static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint pid);
        [DllImport("kernel32.dll")]
        internal static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")]
        internal static extern bool GetProcessTimes(IntPtr handle, out long created, out long exited, out long kernelTime, out long userTime);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        internal static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);
        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int GetPackageFullName(IntPtr process, ref uint size, StringBuilder name);

        internal static string ClassName(IntPtr window)
        {
            StringBuilder name = new StringBuilder(128);
            return GetClassName(window, name, name.Capacity) > 0 ? name.ToString() : string.Empty;
        }

        internal static int Style(IntPtr window)
        {
            return GetWindowLong(window, -16); // GWL_STYLE.
        }

        internal static bool TryGetSelection(IntPtr window, out uint start, out uint end)
        {
            start = end = uint.MaxValue;
            UIntPtr result;
            if (GetEditSelection(window, EmGetSelection, ref start, ref end, EditMessageFlags, EditTimeoutMs, out result) == IntPtr.Zero ||
                start > end || end == uint.MaxValue)
                return false;
            // The return value also contains both offsets when they fit in 16 bits.
            uint packed = end > ushort.MaxValue ? uint.MaxValue : start | (end << 16);
            return (uint)result.ToUInt64() == packed;
        }

        internal static bool TryGetEditValue(IntPtr window, uint message, out ulong value)
        {
            UIntPtr result;
            bool success = GetEditValue(window, message, IntPtr.Zero, IntPtr.Zero,
                EditMessageFlags, EditTimeoutMs, out result) != IntPtr.Zero;
            value = result.ToUInt64();
            return success;
        }
    }
}
