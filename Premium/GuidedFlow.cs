using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace QuickType.Premium;

internal sealed class GuidedFlow : IDisposable
{
    enum Mode { Idle, Activating, Capturing, Generating, Ready, Inserting }
    readonly Dispatcher dispatcher;
    readonly QuickType.TargetTracker tracker;
    readonly QuickType.TextInserter inserter;
    readonly ControlGesture keys;
    readonly GuidedBadge badge;
    readonly GenerationPulse pulse = new();
    readonly GuidedCapture capture;
    readonly Func<bool> legacyBusy;
    readonly Func<Preferences, string, CancellationToken, Task<string>> generate;
    readonly Action<long?, string?> report;
    readonly DispatcherTimer notice;
    Preferences p;
    Mode mode;
    QuickType.Target target;
    IntPtr captureFrom;
    CancellationTokenSource? generation;
    TextElementEnumerator? response;
    string? prepared;
    bool disposed;

    internal GuidedFlow(Preferences p, QuickType.TargetTracker tracker, Func<bool> legacyBusy,
        Func<Preferences, string, CancellationToken, Task<string>> generate, Action<long?, string?> report)
    {
        this.p = p;
        this.tracker = tracker;
        this.legacyBusy = legacyBusy;
        this.generate = generate;
        this.report = report;
        dispatcher = Dispatcher.CurrentDispatcher;
        inserter = new QuickType.TextInserter(tracker);
        capture = new GuidedCapture(p, Submit, Cancel);
        badge = new GuidedBadge(p);
        notice = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        notice.Tick += (_, _) => { notice.Stop(); if (mode == Mode.Idle) badge.Hide(); };
        keys = new ControlGesture(p.DoubleCtrlWindowMs, DoubleTap, Escape, () => mode == Mode.Activating, CheckTarget, Insert);
        tracker.FocusObserved += FocusChanged;
    }

    internal bool Available => keys.Available;
    internal bool Active => mode != Mode.Idle;
    string L(string fr, string en) => Ui.T(p, fr, en);
    internal void Apply(Preferences preferences)
    {
        p = preferences;
        keys.UpdateTiming(p.DoubleCtrlWindowMs);
        capture.Update(p);
        Theme.Apply(badge, p);
        if (!p.GenerationFlash) pulse.StopReady();
    }
    internal void SuspendGestures(bool suspend)
    {
        keys.Suspended = suspend;
        keys.ResetTaps();
    }

    void DoubleTap()
    {
        if (legacyBusy()) return;
        if (mode == Mode.Idle)
        {
            captureFrom = QuickType.Native.GetForegroundWindow();
            notice.Stop();
            mode = Mode.Activating;
            dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(OpenCapture));
        }
        else if (mode == Mode.Ready)
        {
            target = tracker.Capture();
            if (target.Window == IntPtr.Zero) return;
            response = StringInfo.GetTextElementEnumerator(prepared!);
            mode = Mode.Inserting;
        }
    }

    async void OpenCapture()
    {
        if (mode != Mode.Activating) return;
        badge.Hide();
        if (QuickType.Native.GetForegroundWindow() == captureFrom)
        {
            capture.Open();
            for (int i = 0; i < 8 && mode == Mode.Activating && !disposed; i++)
            {
                IntPtr foreground = QuickType.Native.GetForegroundWindow();
                if (foreground != captureFrom && foreground != capture.Handle) break;
                if (capture.TryFocus()) { mode = Mode.Capturing; return; }
                await Task.Delay(30);
            }
        }
        if (mode != Mode.Activating || disposed) return;
        Cancel();
        Notice(L("Le champ de capture n’a pas reçu le focus.", "The capture field could not receive focus."), "Error");
    }

    async void Submit(string text)
    {
        if (mode != Mode.Capturing) return;
        mode = Mode.Generating;
        capture.Clear();
        using var token = new CancellationTokenSource();
        generation = token;
        try
        {
            // Let the send signal render even if the model returns immediately.
            if (p.SubmitFlashEnabled)
                await pulse.Submitted(captureFrom, p.SubmitFlashColor, p.SubmitFlashFrames, p.SubmitFlashOpacity);
            token.Token.ThrowIfCancellationRequested();
            var clock = Stopwatch.StartNew();
            // This gesture flow submits only the captured text. The existing
            // profile-based path continues to use its selected system prompt.
            string answer = await generate(p.Copy(), text, token.Token);
            if (token.IsCancellationRequested || disposed) return;
            prepared = App.FormatInsertion(answer, p);
            if (string.IsNullOrEmpty(prepared))
                throw new OllamaException(L("La réponse est vide.", "The response is empty."));
            mode = Mode.Ready;
            report(clock.ElapsedMilliseconds, null);
            if (p.GenerationFlash)
            {
                IntPtr foreground = QuickType.Native.GetForegroundWindow();
                pulse.Ready(foreground == IntPtr.Zero ? captureFrom : foreground, p.ReadyFlashColor,
                    p.ReadyFlashFrames, p.ReadyFlashOpacity, p.ReadyFlashAlternates);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || disposed) return;
            Cancel();
            string error = ex is OllamaException ? ex.Message : L("La génération a échoué.", "Generation failed.");
            report(null, error);
            Notice(error, "Error");
        }
        finally { if (generation == token) generation = null; }
    }

    void FocusChanged() { if (mode == Mode.Inserting) CheckTarget(); }

    bool CheckTarget()
    {
        if (mode != Mode.Inserting) return false;
        if (tracker.IsCurrent(target)) return true;
        Cancel();
        return false;
    }

    bool Insert()
    {
        if (mode != Mode.Inserting || response == null || !response.MoveNext()) return false;
        // Use the verified editor HWND, never foreground injection or a paste.
        string next = response.GetTextElement();
        var result = inserter.Insert(target, next, () => mode == Mode.Inserting);
        if (mode != Mode.Inserting) return false;
        if (result != QuickType.InsertionOutcome.Inserted)
        {
            Cancel();
            Notice(result == QuickType.InsertionOutcome.SelectionNotEmpty
                ? L("Placez le curseur sans sélectionner de texte.", "Place the caret without selecting text.")
                : L("Insertion arrêtée. Vérifiez le document.", "Insertion stopped. Check the document."), "Error");
            return false;
        }
        if (response.ElementIndex + next.Length == prepared!.Length) Cancel();
        return true;
    }

    bool Escape()
    {
        bool consumed = mode is Mode.Capturing or Mode.Activating or Mode.Inserting;
        if (mode != Mode.Idle) Cancel();
        return consumed;
    }

    internal void Cancel()
    {
        mode = Mode.Idle;
        generation?.Cancel();
        prepared = null;
        response = null;
        target = default;
        keys.ResetTaps();
        notice.Stop();
        capture.Clear();
        pulse.Stop();
        badge.Hide();
    }

    void Notice(string text, string tone)
    {
        badge.Status(text, tone);
        notice.Start();
    }

    public void Dispose()
    {
        disposed = true;
        tracker.FocusObserved -= FocusChanged;
        keys.Dispose();
        notice.Stop();
        pulse.Stop();
        generation?.Cancel();
        prepared = null;
        response = null;
    }
}
