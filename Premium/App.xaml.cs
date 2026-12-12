using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace QuickType.Premium;

public partial class App : Application
{
    Mutex? single;
    MainWindow main = null!;
    SettingsWindow? settings;
    Preferences preferences = null!;
    Shortcut shortcuts = null!;
    GuidedFlow guided = null!;
    QuickType.TargetTracker tracker = null!;
    OllamaClient client = null!;
    Forms.NotifyIcon? tray;
    System.Drawing.Icon? trayIcon;
    Forms.ContextMenuStrip? menu;
    CancellationTokenSource? operation;
    string? answer, hotkeyIssue;
    string lastError = "", startupWarning = "";
    long? lastMilliseconds;
    bool connected;
    int connectionRequest;

    string L(string fr, string en) => Ui.T(preferences, fr, en);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        single = new Mutex(true, @"Local\ChatGPTQuickType", out bool first);
        if (!first) { single.Dispose(); single = null; Shutdown(); return; }
        preferences = Preferences.Load(out startupWarning);
        client = new OllamaClient();
        shortcuts = new Shortcut();
        tracker = new QuickType.TargetTracker();
        main = new MainWindow(preferences, Generate, Cancel, ShowSettings, RefreshAsync);
        guided = new GuidedFlow(preferences, tracker, () => operation != null, GenerateCaptured, ReportGuided);
#if QUICKTYPE_TEST
        testGuided = Array.IndexOf(e.Args, "--test-guided") >= 0;
#endif
        hotkeyIssue = BindShortcuts(preferences);
        InitTray();
        SystemEvents.UserPreferenceChanged += OnSystemAppearance;
#if QUICKTYPE_TEST
        if (testGuided) return;
#endif
        if (e.Args.Length > 0 && e.Args[0] == "--settings") ShowSettings(e.Args.Length > 1 ? e.Args[1] : "");
        else if (!preferences.StartMinimized || Array.IndexOf(e.Args, "--open") >= 0) ShowMain();
    }

    void OnSystemAppearance(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (preferences.Theme == "system") Theme.Apply(main, preferences);
        if (preferences.Theme == "system") guided.Apply(preferences);
        settings?.RefreshSystemTheme();
    });

    void InitTray()
    {
        menu = new Forms.ContextMenuStrip();
        menu.Items.Add(L("Ouvrir QuickType", "Open QuickType"), null, (_, _) => ShowMain());
        menu.Items.Add(L("Paramètres", "Settings"), null, (_, _) => ShowSettings());
        menu.Items.Add(L("Annuler l’opération", "Cancel operation"), null, (_, _) => Cancel());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L("Quitter", "Quit"), null, (_, _) => Shutdown());
        if (tray == null)
        {
            if (Environment.ProcessPath is string executable)
                trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(executable);
            tray = new Forms.NotifyIcon
            {
                Icon = trayIcon ?? System.Drawing.SystemIcons.Application,
                Text = "QuickType",
                Visible = true
            };
        }
        tray.ContextMenuStrip = menu;
        tray.DoubleClick -= TrayOpen;
        tray.DoubleClick += TrayOpen;
    }
    void TrayOpen(object? sender, EventArgs e) => ShowMain();
    string? BindShortcuts(Preferences p) =>
        shortcuts.Bind(p, _ => ShowMain(), _ => { if (main.IsVisible) main.Hide(); else ShowMain(); }, Confirm);

    void ShowMain()
    {
        if (!main.IsVisible) main.Show();
        main.Activate();
        main.FocusQuestion();
        if (!string.IsNullOrEmpty(startupWarning) || hotkeyIssue != null)
            main.Report(hotkeyIssue ?? startupWarning, true);
        _ = RefreshAsync();
    }
    void ShowSettings() => ShowSettings("");
    void ShowSettings(string page)
    {
        if (settings != null) { settings.Activate(); return; }
        settings = new SettingsWindow(preferences, client, Apply, Diagnostics, Cancel, shortcuts.Conflict, active =>
        {
            shortcuts.CaptureMode(active);
            guided.SuspendGestures(active);
        }, page);
        settings.Closed += (_, _) => settings = null;
        settings.Show();
        settings.Activate();
        _ = RefreshAsync();
    }

    string? Apply(Preferences draft)
    {
        draft = draft.Copy();
        draft.Normalize();
        string? problem = BindShortcuts(draft);
        if (problem != null) return problem;
        bool startupChanged = draft.StartWithWindows != preferences.StartWithWindows;
        try
        {
            if (startupChanged) Preferences.ApplyStartup(draft.StartWithWindows);
            draft.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _ = BindShortcuts(preferences);
            if (startupChanged)
                try { Preferences.ApplyStartup(preferences.StartWithWindows); }
                catch (Exception undo) when (undo is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            return L("Impossible d’enregistrer les réglages. Vérifiez l’espace disponible et les permissions.",
                "Settings could not be saved. Check free disk space and permissions.");
        }
        startupWarning = "";
        hotkeyIssue = null;
        preferences = draft.Copy();
        main.Apply(preferences);
        guided.Apply(preferences);
        menu?.Dispose();
        InitTray();
        _ = RefreshAsync();
        return null;
    }

    async Task RefreshAsync()
    {
        int request = ++connectionRequest;
        Preferences current = preferences;
        try
        {
            _ = await client.ListAsync(current, CancellationToken.None);
            if (request != connectionRequest || current != preferences) return;
            connected = true;
        }
        catch
        {
            if (request != connectionRequest || current != preferences) return;
            connected = false;
        }
        main.Connection(connected);
    }

    async void Generate(string question, PromptProfile profile)
    {
        if (operation != null) return;
        guided.Cancel();
        if (string.IsNullOrWhiteSpace(preferences.Model))
        {
            main.Report(L("Sélectionnez un modèle local dans les paramètres.", "Select a local model in Settings."), true);
            ShowSettings("ollama");
            return;
        }
        answer = null;
        main.ShowAnswer(null);
        using var token = new CancellationTokenSource();
        operation = token;
        Stopwatch clock = Stopwatch.StartNew();
        main.Busy(true, L("Génération en cours", "Generating"));
        try
        {
            string result = await client.GenerateAsync(preferences.Copy(), profile.Prompt, question, token.Token);
            token.Token.ThrowIfCancellationRequested();
            answer = result;
            connected = true;
            main.Connection(true);
            lastMilliseconds = clock.ElapsedMilliseconds;
            lastError = "";
            main.ShowAnswer(answer);
            main.Report(L("Réponse prête. Placez le curseur dans le Bloc-notes, puis confirmez.", "Response ready. Place the caret in Notepad, then confirm."));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            lastError = ex is OllamaException ? ex.Message : L("La génération a échoué.", "Generation failed.");
            main.Report(lastError, true);
        }
        finally { operation = null; main.Busy(false); }
    }

    async void Confirm(int messageTime)
    {
        if (answer == null || operation != null || guided.Active) return;
        var target = tracker.Capture(messageTime);
        if (target.Window == IntPtr.Zero)
        {
            main.Report(L("Placez le curseur dans un Bloc-notes compatible, puis confirmez.",
                "Place the caret in a supported Notepad editor, then confirm."), true);
            return;
        }
        Preferences p = preferences;
        string text = FormatInsertion(answer, p);
        var insert = new QuickType.TextInserter(tracker);
        using var token = new CancellationTokenSource();
        if (p.Progressive && !shortcuts.ArmInsertionCancel(p.CancelShortcut, Cancel))
        {
            main.Report(L("Le raccourci d’annulation est occupé. L’insertion progressive n’a pas démarré.",
                "The cancel shortcut is unavailable. Progressive insertion did not start."), true);
            return;
        }
        operation = token;
        bool wrote = false;
        QuickType.InsertionOutcome result;
        try
        {
            if (p.Progressive)
            {
                main.Busy(true, L("Insertion en cours", "Inserting"));
                var characters = StringInfo.GetTextElementEnumerator(text);
                result = QuickType.InsertionOutcome.UnsupportedText;
                uint? caret = null;
                while (characters.MoveNext())
                {
                    result = insert.Insert(target, characters.GetTextElement(), () =>
                        !token.IsCancellationRequested && (caret == null ||
                        QuickType.Native.TryGetSelection(target.Focus, out uint start, out uint end) &&
                            start == end && end == caret.Value));
                    if (result != QuickType.InsertionOutcome.Inserted) break;
                    wrote = true;
                    if (!QuickType.Native.TryGetSelection(target.Focus, out _, out uint after)) { result = QuickType.InsertionOutcome.Uncertain; break; }
                    caret = after;
                    await Task.Delay(TimeSpan.FromSeconds(1d / p.CharactersPerSecond), token.Token);
                }
            }
            else result = insert.Insert(target, text);
        }
        catch (OperationCanceledException) { result = QuickType.InsertionOutcome.Cancelled; }
        finally { shortcuts.DisarmInsertionCancel(); operation = null; main.Busy(false); }
        if (result == QuickType.InsertionOutcome.Inserted || result == QuickType.InsertionOutcome.Uncertain || wrote)
            answer = null;
        main.Report(result switch
        {
            QuickType.InsertionOutcome.Inserted => L("Réponse insérée.", "Response inserted."),
            QuickType.InsertionOutcome.SelectionNotEmpty => L("Placez le curseur sans sélectionner de texte.", "Place the caret without selecting text."),
            QuickType.InsertionOutcome.ReadOnly => L("Le document est en lecture seule.", "The document is read-only."),
            QuickType.InsertionOutcome.UnsupportedText => L("Le texte ne peut pas être inséré dans ce document.", "This text cannot be inserted in this document."),
            _ when wrote || result == QuickType.InsertionOutcome.Uncertain => L("Vérifiez le document. La réponse a été désarmée.", "Check the document. The response was disarmed."),
            _ => L("Insertion interrompue.", "Insertion stopped.")
        }, result != QuickType.InsertionOutcome.Inserted);
    }

    internal static string FormatInsertion(string text, Preferences p)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!p.PreserveIndent)
            text = string.Join("\n", Array.ConvertAll(text.Split('\n'), line => line.TrimStart(' ', '\t')));
        return p.PreserveNewlines ? text : text.Replace('\n', ' ');
    }
    void Cancel()
    {
        guided.Cancel();
        operation?.Cancel();
        answer = null;
        main.ShowAnswer(null);
        main.Report(L("Opération annulée. Réponse effacée.", "Operation cancelled. Response cleared."));
    }

#if QUICKTYPE_TEST
    bool testGuided;
#endif
    async Task<string> GenerateCaptured(Preferences p, string input, CancellationToken token)
    {
#if QUICKTYPE_TEST
        if (testGuided)
        {
            await Task.Delay(150, token);
            if (input != "test") throw new OllamaException("Texte du test incorrect.");
            return "Espace é\n  suite";
        }
#endif
        return await client.GenerateAsync(p, "", input, token);
    }

    void ReportGuided(long? ms, string? error)
    {
        if (ms.HasValue) { lastMilliseconds = ms; connected = true; main.Connection(true); }
        lastError = error ?? "";
    }

    string Diagnostics() => string.Join(Environment.NewLine,
        "QuickType  " + typeof(App).Assembly.GetName().Version?.ToString(3),
        L("Ollama", "Ollama") + "  ·  " + (connected ? L("Connecté", "Connected") : L("Déconnecté ou non vérifié", "Disconnected or unchecked")),
        L("Modèle", "Model") + "  ·  " + (preferences.Model.Length > 0 ? preferences.Model : "—"),
        L("Raccourcis", "Shortcuts") + "  ·  " + (hotkeyIssue ?? L("Actifs", "Active")),
        "Double Ctrl  ·  " + (guided.Available ? L("Actif", "Active") : L("Indisponible", "Unavailable")),
        L("Dernière génération", "Last generation") + "  ·  " + (lastMilliseconds is long ms ? $"{ms} ms" : "—"),
        L("Dernière erreur", "Last error") + "  ·  " + (lastError.Length > 0 ? lastError : "—"));

    protected override void OnExit(ExitEventArgs e)
    {
        if (single != null)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemAppearance;
            operation?.Cancel();
            if (preferences.RememberPosition && main.HasPosition)
            {
                preferences.Left = main.Left;
                preferences.Top = main.Top;
                preferences.Width = main.Width;
                preferences.Height = main.Height;
                preferences.Normalize();
                try { preferences.Save(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            shortcuts.Dispose();
            guided.Dispose();
            tracker.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            trayIcon?.Dispose();
            menu?.Dispose();
            single.ReleaseMutex();
            single.Dispose();
        }
        base.OnExit(e);
    }
}
