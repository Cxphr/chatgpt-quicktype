using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace QuickType.Premium;

internal sealed class GenerationPulse : Window
{
    enum Signal { Submitted, Ready }

    const uint NoActivate = 0x0010;
    readonly DispatcherTimer fallback = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly Border tint;
    TimeSpan lastFrame;
    TaskCompletionSource? submitted;
    Signal signal;
    int framesShown, frameCount;
    double opacity;
    bool running, alternates;

    internal GenerationPulse()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;
        Width = Height = 1;
        tint = new Border { Opacity = 0 };
        Content = tint;
        SourceInitialized += (_, _) =>
        {
            IntPtr window = new WindowInteropHelper(this).Handle;
            SetWindowLong(window, -20, GetWindowLong(window, -20) | 0x080000A0);
        };
        fallback.Tick += (_, _) => Stop();
        Closed += (_, _) => Stop();
    }

    internal Task Submitted(IntPtr origin, string color, int frames, double opacity)
    {
        Start(origin, Signal.Submitted, color, frames, opacity, alternate: false);
        if (!running) return Task.CompletedTask;
        submitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return submitted.Task;
    }

    internal void Ready(IntPtr origin, string color, int frames, double opacity, bool alternate)
        => Start(origin, Signal.Ready, color, frames, opacity, alternate);

    internal void StopReady()
    {
        if (signal == Signal.Ready) Stop();
    }

    void Start(IntPtr origin, Signal next, string color, int frames, double opacity, bool alternate)
    {
        Stop();
        if (opacity == 0) return;
        signal = next;
        frameCount = frames;
        this.opacity = opacity;
        alternates = alternate;
        Title = next == Signal.Submitted ? "QuickType · Signal d’envoi" : "QuickType · Signal de réponse";
        tint.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        var bounds = Forms.Screen.FromHandle(origin).Bounds;
        Show();
        IntPtr window = new WindowInteropHelper(this).Handle;
        if (!SetWindowPos(window, new IntPtr(-1), bounds.Left, bounds.Top, bounds.Width, bounds.Height, NoActivate))
        {
            Hide();
            return;
        }
        framesShown = 0;
        lastFrame = TimeSpan.MinValue;
        running = true;
        CompositionTarget.Rendering += OnFrame;
        fallback.Start();
    }

    void OnFrame(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (lastFrame == time) return;
        lastFrame = time;
        if (framesShown == frameCount) { Stop(); return; }
        tint.Opacity = alternates && framesShown % 2 != 0 ? 0 : opacity;
        framesShown++;
    }

    internal void Stop()
    {
        if (!running) return;
        running = false;
        fallback.Stop();
        CompositionTarget.Rendering -= OnFrame;
        tint.Opacity = 0;
        if (IsVisible) Hide();
        var completed = submitted;
        submitted = null;
        completed?.SetResult();
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr handle, int index, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
