using System;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickType
{
    internal struct Target
    {
        internal IntPtr Window, Focus, Document;
        internal uint Thread, FocusThread, DocumentThread, Pid;
        internal long FocusVersion, ProcessCreated;

        internal static Target Current()
        {
            IntPtr window = Native.GetForegroundWindow();
            if (window == IntPtr.Zero) return new Target();

            uint pid;
            uint thread = Native.GetWindowThreadProcessId(window, out pid);
            Native.GuiInfo info = new Native.GuiInfo { Size = Marshal.SizeOf(typeof(Native.GuiInfo)) };
            if (thread == 0 || pid == 0 || !Native.GetGUIThreadInfo(thread, ref info) || info.Focus == IntPtr.Zero ||
                info.Active != window || (info.Flags & Native.BusyGui) != 0)
                return new Target();

            uint focusPid;
            uint focusThread = Native.GetWindowThreadProcessId(info.Focus, out focusPid);
            if (focusThread == 0 || focusPid != pid)
                return new Target();

            IntPtr document = Native.GetParent(info.Focus);
            uint documentPid;
            uint documentThread = Native.GetWindowThreadProcessId(document, out documentPid);
            if (Native.GetForegroundWindow() != window) return new Target();
            return new Target
            {
                Window = window, Focus = info.Focus, Document = document, Pid = pid,
                Thread = thread, FocusThread = focusThread,
                DocumentThread = documentPid == pid ? documentThread : 0
            };
        }

        internal bool IsCurrent()
        {
            return Window != IntPtr.Zero && SameFocus(Current());
        }

        internal bool SameFocus(Target other)
        {
            return Window == other.Window && Focus == other.Focus && Document == other.Document &&
                Thread == other.Thread && FocusThread == other.FocusThread &&
                DocumentThread == other.DocumentThread && Pid == other.Pid;
        }
    }

    // All callbacks and confirmation run on the WinForms thread. A capture belongs
    // to one focus epoch, even when Windows brings the previous editor back later.
    internal sealed class TargetTracker : IDisposable
    {
        const string VerifiedPackage = "Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe";
        const uint ProcessQueryLimitedInformation = 0x1000;
        const int ConfirmationMaxAgeMs = 750;
        readonly Native.EventProc callback;
        IntPtr foregroundHook, objectHook;
        Target observed;
        long version = 1;
        int lastChange;

        internal TargetTracker()
        {
            callback = OnEvent;
            observed = Target.Current();
            lastChange = Environment.TickCount;
            foregroundHook = Native.SetWinEventHook(Native.ForegroundEvent, Native.ForegroundEvent,
                IntPtr.Zero, callback, 0, 0, 0);
            objectHook = Native.SetWinEventHook(Native.DestroyEvent, Native.SelectionEvent,
                IntPtr.Zero, callback, 0, 0, 0);
            if (!Available) Dispose();
        }

        internal bool Available { get { return foregroundHook != IntPtr.Zero && objectHook != IntPtr.Zero; } }
        internal event Action FocusObserved = delegate { };

        internal Target Capture()
        {
            if (!Available) return new Target();

            Target target = Target.Current();
            if (!target.SameFocus(observed) || !HasVerifiedEditor(target) || !TryGetProcessCreation(target.Pid, out target.ProcessCreated))
                return new Target();

            target.FocusVersion = version;
            return IsCurrent(target) ? target : new Target();
        }

        internal Target Capture(int confirmationTime)
        {
            int age = unchecked(Environment.TickCount - confirmationTime);
            if (age < 0 || age > ConfirmationMaxAgeMs || unchecked(confirmationTime - lastChange) <= 0)
                return new Target();

            return Capture();
        }

        internal bool IsCurrent(Target target)
        {
            long created;
            return Available && target.FocusVersion == version && target.SameFocus(observed) &&
                HasVerifiedEditor(target) && TryGetProcessCreation(target.Pid, out created) &&
                created == target.ProcessCreated && target.IsCurrent();
        }

        static bool HasVerifiedEditor(Target target)
        {
            if (target.Window == IntPtr.Zero || target.Document == IntPtr.Zero ||
                Native.ClassName(target.Window) != "Notepad" ||
                Native.ClassName(target.Document) != "NotepadTextBox" ||
                Native.ClassName(target.Focus) != "RichEditD2DPT" ||
                !Native.IsWindowUnicode(target.Focus) ||
                Native.GetParent(target.Focus) != target.Document ||
                Native.GetAncestor(target.Document, 2) != target.Window)
                return false;

            uint documentPid;
            // The tested package uses a distinct document host and editor HWND per tab.
            return target.DocumentThread != 0 &&
                Native.GetWindowThreadProcessId(target.Document, out documentPid) == target.DocumentThread &&
                documentPid == target.Pid && Native.IsWindowVisible(target.Focus) && Native.IsWindowEnabled(target.Focus);
        }

        static bool TryGetProcessCreation(uint pid, out long created)
        {
            created = 0;
            IntPtr process = Native.OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                StringBuilder package = new StringBuilder(128);
                uint size = (uint)package.Capacity;
                if (Native.GetPackageFullName(process, ref size, package) != 0 || package.ToString() != VerifiedPackage)
                    return false;

                StringBuilder path = new StringBuilder(1024);
                size = (uint)path.Capacity;
                if (!Native.QueryFullProcessImageName(process, 0, path, ref size) ||
                    !path.ToString().EndsWith("\\notepad.exe", StringComparison.OrdinalIgnoreCase))
                    return false;

                long exited, kernel, user;
                return Native.GetProcessTimes(process, out created, out exited, out kernel, out user) && created != 0;
            }
            finally { Native.CloseHandle(process); }
        }

        void OnEvent(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time)
        {
            if (kind != Native.ForegroundEvent && kind != Native.FocusEvent)
            {
                bool invalidatesWindow = (kind == Native.DestroyEvent || kind == Native.HideEvent) && obj == 0 &&
                    (window == observed.Window || window == observed.Document || window == observed.Focus);
                bool selectionInWindow = kind == Native.SelectionEvent && window != IntPtr.Zero &&
                    observed.Window != IntPtr.Zero && Native.GetAncestor(window, 2) == observed.Window;
                if (!invalidatesWindow && !selectionInWindow) return;
            }

            version++;
            Target current = Target.Current();
            // Delayed WinEvents can observe a newer foreground than the event's HWND.
            // Date the new snapshot by observation time when its focus tuple changed.
            int changedAt = current.SameFocus(observed) ? unchecked((int)time) : Environment.TickCount;
            if (unchecked(changedAt - lastChange) > 0) lastChange = changedAt;
            observed = current;
            FocusObserved();
        }

        public void Dispose()
        {
            if (foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(foregroundHook);
            if (objectHook != IntPtr.Zero) Native.UnhookWinEvent(objectHook);
            foregroundHook = objectHook = IntPtr.Zero;
        }
    }
}
