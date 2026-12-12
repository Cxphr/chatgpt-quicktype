using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace QuickType.Premium;

internal sealed class GuidedCapture : Window
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);

    readonly TextBox input = new() { AcceptsReturn = true };
    bool receiving;

    internal GuidedCapture(Preferences p, Action<string> submit, Action cancel)
    {
        Ui.NoClipboard(this);
        // Keep a real keyboard focus target without drawing or capturing mouse clicks.
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        Opacity = 0;
        IsHitTestVisible = false;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Width = Height = 1;
        Content = input;
        FocusManager.SetFocusedElement(this, input);
        Update(p);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; cancel(); }
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            if (!string.IsNullOrWhiteSpace(input.Text)) submit(input.Text);
        };
        Deactivated += (_, _) => { if (receiving && IsVisible) cancel(); };
        _ = new WindowInteropHelper(this).EnsureHandle();
    }

    internal void Update(Preferences p)
    {
        Title = Ui.T(p, "QuickType · Capture", "QuickType · Capture");
        AutomationProperties.SetName(input, Ui.T(p, "Texte à envoyer", "Text to send"));
    }

    internal IntPtr Handle => new WindowInteropHelper(this).Handle;

    internal void Open()
    {
        receiving = false;
        Show();
    }

    internal bool TryFocus()
    {
        var handle = new WindowInteropHelper(this).Handle;
        Activate();
        if (QuickType.Native.GetForegroundWindow() != handle)
        {
            uint destination = QuickType.Native.GetWindowThreadProcessId(handle, out _);
            uint foreground = QuickType.Native.GetWindowThreadProcessId(QuickType.Native.GetForegroundWindow(), out _);
            if (destination != 0 && foreground != 0 && destination != foreground && AttachThreadInput(destination, foreground, true))
            {
                try { SetForegroundWindow(handle); } finally { AttachThreadInput(destination, foreground, false); }
            }
        }
        if (QuickType.Native.GetForegroundWindow() != handle) return false;
        Keyboard.Focus(input);
        receiving = input.IsKeyboardFocusWithin;
        return receiving;
    }

    internal void Clear()
    {
        receiving = false;
        if (IsVisible) Hide();
        input.IsUndoEnabled = false;
        input.Clear();
        input.IsUndoEnabled = true;
    }
}

internal sealed class GuidedBadge : Window
{
    readonly TextBlock dot, label;

    internal GuidedBadge(Preferences p)
    {
        Ui.Frame(this, p);
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = double.NaN;
        dot = Ui.Text("●", 15, "Accent");
        dot.Margin = new Thickness(0, 0, 9, 0);
        dot.VerticalAlignment = VerticalAlignment.Center;
        label = Ui.Text("", 13, "Text", true);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(dot);
        line.Children.Add(label);
        Content = Ui.Card(line, padding: 10);
        SizeChanged += (_, _) => Place();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000080);
        };
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr window, int index, int flags);

    void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 22;
        Top = area.Bottom - ActualHeight - 22;
    }

    internal void Status(string text, string color)
    {
        label.Text = text;
        Title = "QuickType · " + text;
        Ui.Bind(dot, TextBlock.ForegroundProperty, color);
        if (!IsVisible) Show();
        Place();
    }
}
