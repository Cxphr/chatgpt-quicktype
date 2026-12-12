using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace QuickType.Premium;

internal sealed partial class SettingsWindow : Window
{
    Preferences draft;
    readonly OllamaClient client;
    readonly Func<Preferences, string?> apply, conflict;
    readonly Func<string> diagnostics;
    readonly Action clearAnswer;
    readonly Action<bool> captureMode;
    readonly CancellationTokenSource lifetime = new();
    readonly string[] ids = ["general", "shortcuts", "ollama", "profiles", "insertion", "appearance", "privacy", "diagnostics"];
    readonly Dictionary<FrameworkElement, Func<bool>> valid = new();
    IReadOnlyList<OllamaModel> models = Array.Empty<OllamaModel>();
    string section;
    string? modelServer;
    bool connected, modelBusy;
    bool newModelConfirmed, resetConfirmed;
    TextBlock feedback = null!;
    ScrollViewer scroll = null!;

    internal SettingsWindow(Preferences p, OllamaClient client, Func<Preferences, string?> apply, Func<string> diagnostics,
        Action clearAnswer, Func<Preferences, string?> conflict, Action<bool> captureMode, string initialPage = "")
    {
        draft = p.Copy();
        this.client = client;
        this.apply = apply;
        this.diagnostics = diagnostics;
        this.clearAnswer = clearAnswer;
        this.conflict = conflict;
        this.captureMode = captureMode;
        section = ids.Contains(initialPage) ? initialPage : "ollama";
        Width = 860;
        Height = 740;
        MinWidth = 660;
        MinHeight = 470;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width - 30);
        Height = Math.Min(Height, work.Height - 30);
        Ui.Frame(this, draft);
        Ui.NoClipboard(this);
        Closed += (_, _) => { captureMode(false); lifetime.Cancel(); lifetime.Dispose(); };
        PreviewKeyDown += (_, e) =>
        {
            if (!e.Handled && Shortcut.Matches(draft.CancelShortcut, e) &&
                (Keyboard.FocusedElement is not TextBox { IsReadOnly: true }))
            { e.Handled = true; Close(); }
        };
        Rebuild();
        Loaded += (_, _) => { if (section == "ollama") _ = RefreshModels(); };
    }

    string L(string fr, string en) => Ui.T(draft, fr, en);
    internal void RefreshSystemTheme() { if (draft.Theme == "system") Theme.Apply(this, draft); }
    string[] Labels() => [L("Général", "General"), L("Raccourcis", "Shortcuts"), "Ollama", L("Prompts et profils", "Prompts and profiles"),
        "Insertion", L("Apparence", "Appearance"), L("Confidentialité", "Privacy"), DiagnosticName()];
    string DiagnosticName() => L("Diagnostic", "Diagnostics");

    void Rebuild()
    {
        double offset = scroll?.VerticalOffset ?? 0;
        Title = L("QuickType · Paramètres", "QuickType · Settings");
        var root = new DockPanel();
        var header = Ui.Bar(this, Title, Close);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var footer = new DockPanel { LastChildFill = true, Margin = new Thickness(20, 10, 20, 14) };
        var save = Ui.Button(L("Appliquer", "Apply"), Apply, true);
        var cancel = Ui.Button(L("Annuler", "Cancel"), Close);
        var reset = Ui.Button(L("Réinitialiser…", "Reset…"), ResetAll);
        foreach (var i in new[] { save, cancel, reset })
        {
            DockPanel.SetDock(i, Dock.Right);
            i.Margin = new Thickness(8, 0, 0, 0);
            footer.Children.Add(i);
        }
        feedback = Ui.Text("", 12, "Muted");
        feedback.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(feedback);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        var sidebar = new StackPanel { Margin = new Thickness(12, 0, 5, 0) };
        string[] labels = Labels();
        string[] icons = ["◇", "⌘", "◈", "▤", "↳", "◐", "⊙", "∿"];
        for (int i = 0; i < ids.Length; i++)
        {
            string id = ids[i];
            var nav = Ui.Button(icons[i] + "   " + labels[i], () =>
            {
                if (valid.Values.Any(check => !check())) { Feedback(L("Corrigez la valeur signalée avant de changer de page.", "Correct the highlighted value before changing pages."), true); return; }
                section = id;
                newModelConfirmed = resetConfirmed = false;
                Rebuild();
                scroll!.ScrollToTop();
                if (section == "ollama" && modelServer != draft.Server) _ = RefreshModels();
            });
            nav.HorizontalContentAlignment = HorizontalAlignment.Left;
            nav.Margin = new Thickness(0, 0, 0, 6);
            if (section == id)
            {
                Ui.Bind(nav, Control.BorderBrushProperty, "Accent");
                Ui.Bind(nav, Control.ForegroundProperty, "Accent");
            }
            else
            {
                nav.Background = System.Windows.Media.Brushes.Transparent;
                nav.BorderBrush = System.Windows.Media.Brushes.Transparent;
            }
            sidebar.Children.Add(nav);
        }
        var navScroll = new ScrollViewer { Content = sidebar, Width = 185, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(navScroll, Dock.Left);
        root.Children.Add(navScroll);
        var page = new StackPanel { Margin = new Thickness(21, 14, 22, 18) };
        int index = Array.IndexOf(ids, section);
        var title = Ui.Text(index == 2 ? L("Modèle Ollama", "Ollama model") : labels[index], 25, "Text", true);
        title.Margin = new Thickness(0, 0, 0, 15);
        page.Children.Add(title);
        valid.Clear();
        switch (section)
        {
            case "general": General(page); break;
            case "shortcuts": Shortcuts(page); break;
            case "ollama": Ollama(page); break;
            case "profiles": Profiles(page); break;
            case "insertion": Insertion(page); break;
            case "appearance": Appearance(page); break;
            case "privacy": Privacy(page); break;
            case "diagnostics": Diagnostics(page); break;
        }
        scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var panel = Ui.Card(scroll, padding: 0);
        panel.Margin = new Thickness(7, 0, 17, 0);
        root.Children.Add(panel);
        Content = root;
        scroll.ScrollToVerticalOffset(offset);
        Ui.Enter(panel, draft.Animations);
    }

    void Feedback(string message, bool error = false)
    {
        feedback.Text = message;
        Ui.Bind(feedback, TextBlock.ForegroundProperty, error ? "Error" : "Muted");
    }
    void Apply()
    {
        if (valid.Values.Any(check => !check())) { Feedback(L("Corrigez les valeurs signalées.", "Correct the highlighted values."), true); return; }
        if (!OllamaClient.IsLocalAddress(draft.Server)) { Feedback(L("Utilisez une adresse Ollama locale valide.", "Enter a valid local Ollama address."), true); return; }
        string? issue = apply(draft);
        Feedback(issue ?? L("Réglages enregistrés.", "Settings saved."), issue != null);
    }
    void ResetAll()
    {
        if (!resetConfirmed)
        {
            resetConfirmed = true;
            Feedback(L("Cliquez de nouveau sur Réinitialiser, puis sur Appliquer.", "Click Reset again, then Apply."));
            return;
        }
        draft = new Preferences();
        resetConfirmed = false;
        modelServer = null;
        Theme.Apply(this, draft);
        Rebuild();
        Feedback(L("Valeurs par défaut restaurées. Cliquez sur Appliquer pour enregistrer.", "Defaults restored. Click Apply to save."));
        if (section == "ollama") _ = RefreshModels();
    }

    void Row(StackPanel page, string label, UIElement control, string help = "")
    {
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 10), LastChildFill = true };
        var text = new StackPanel { Width = 210, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(label, 0, strong: true));
        if (help.Length > 0) text.Children.Add(Ui.Text(help, 11, "Muted"));
        DockPanel.SetDock(text, Dock.Left);
        line.Children.Add(text);
        line.Children.Add(control);
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        page.Children.Add(line);
    }
    TextBox Field(string initial, Action<string> changed)
    {
        var box = new TextBox { Text = initial };
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }
    TextBox Number(int value, int min, int max, Action<int> changed)
    {
        var box = new TextBox { Text = value.ToString(CultureInfo.CurrentCulture) };
        bool Good() => int.TryParse(box.Text, out int n) && n >= min && n <= max;
        valid[box] = Good;
        box.TextChanged += (_, _) =>
        {
            bool ok = Good();
            Ui.Bind(box, Control.BorderBrushProperty, ok ? "Border" : "Error");
            if (ok) changed(int.Parse(box.Text));
        };
        box.ToolTip = $"{min} – {max}";
        return box;
    }
    static ComboBox Choice(string[] options, int selected, Action<int> changed)
    {
        var choice = new ComboBox { ItemsSource = options, SelectedIndex = selected };
        choice.SelectionChanged += (_, _) => { if (choice.SelectedIndex >= 0) changed(choice.SelectedIndex); };
        return choice;
    }
    static CheckBox Toggle(bool initial, Action<bool> changed)
    {
        var check = new CheckBox { IsChecked = initial };
        check.Checked += (_, _) => changed(true);
        check.Unchecked += (_, _) => changed(false);
        return check;
    }
    static Slider Range(double value, double min, double max, double step, Action<double> change)
    {
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true,
            Value = value, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
        slider.ValueChanged += (_, e) => change(e.NewValue);
        return slider;
    }
    static DockPanel Measured(double value, double min, double max, double step, Action<double> change)
    {
        var panel = new DockPanel();
        var display = Ui.Text(value.ToString("0.##"), 12, "Accent", true);
        display.Width = 40;
        display.Margin = new Thickness(10, 0, 0, 0);
        display.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(display, Dock.Right);
        panel.Children.Add(display);
        panel.Children.Add(Range(value, min, max, step, n => { display.Text = n.ToString("0.##"); change(n); }));
        return panel;
    }

    void Ollama(StackPanel page)
    {
        var connectivity = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var refresh = Ui.Button(L("Actualiser", "Refresh"), () => _ = RefreshModels());
        refresh.IsEnabled = !modelBusy;
        DockPanel.SetDock(refresh, Dock.Right);
        connectivity.Children.Add(refresh);
        var state = Ui.Text(modelBusy ? L("Connexion en cours…", "Connecting…") : connected ? L("●  Connecté", "●  Connected") :
            L("●  Déconnecté", "●  Disconnected"), 14, connected ? "Success" : "Muted", true);
        state.VerticalAlignment = VerticalAlignment.Center;
        connectivity.Children.Add(state);
        page.Children.Add(Ui.Card(connectivity, "Raised", 10));
        page.Children.Add(new Border { Height = 12 });
        var server = Field(draft.Server, value => { draft.Server = value.Trim(); newModelConfirmed = false; });
        server.IsEnabled = !modelBusy;
        Row(page, L("Adresse du serveur", "Server address"), server, L("HTTP local uniquement", "Local HTTP only"));
        var options = models.Select(model => model.ToString()).ToList();
        int selected = models.ToList().FindIndex(model => model.Name == draft.Model);
        options.Insert(0, draft.Model.Length > 0 && selected < 0 ? draft.Model : L("Sélectionner un modèle", "Select a model"));
        Row(page, L("Modèle", "Model"), Choice(options.ToArray(), selected + 1, i =>
        {
            draft.Model = i == 0 ? "" : models[i - 1].Name;
            newModelConfirmed = false;
            modelTest.Content = L("Tester le modèle…", "Test model…");
            modelTest.IsEnabled = !modelBusy && draft.Model.Length > 0;
        }), L("Modèles installés localement", "Locally installed models"));
        Row(page, L("Température", "Temperature"), Measured(draft.Temperature, 0, 2, .05, n => draft.Temperature = n),
            L("Une valeur basse donne des réponses plus prévisibles.", "Lower values make responses more predictable."));
        Row(page, "Max tokens", Number(draft.MaxTokens, 1, 32768, n => draft.MaxTokens = n),
            L("Limite la longueur de la réponse.", "Limits the response length."));
        Row(page, L("Contexte", "Context"), Number(draft.Context, 256, 131072, n => draft.Context = n),
            L("Quantité de texte prise en compte. Plus haut utilise plus de mémoire.", "How much text the model considers. More context uses more memory."));
        Row(page, "Top P", Measured(draft.TopP, 0, 1, .01, n => draft.TopP = n),
            L("Limite le choix aux suites les plus probables.", "Limits sampling to more likely options."));
        Row(page, L("Pénalité de répétition", "Repeat penalty"), Measured(draft.RepeatPenalty, .5, 2, .05, n => draft.RepeatPenalty = n),
            L("Une valeur élevée décourage les répétitions.", "Higher values discourage repetition."));
        Row(page, L("Délai maximal", "Timeout"), Number(draft.TimeoutSeconds, 5, 600, n => draft.TimeoutSeconds = n),
            L("Temps maximal d’attente en secondes.", "Maximum wait in seconds."));
        Row(page, L("Maintien en mémoire", "Keep alive"), Number(draft.KeepAliveMinutes, -1, 1440, n => draft.KeepAliveMinutes = n),
            L("Minutes après une réponse. 0 décharge, −1 conserve.", "Minutes after a response. 0 unloads, −1 retains."));
        var actions = new WrapPanel();
        var connection = Ui.Button(L("Tester la connexion", "Test connection"), () => _ = RefreshModels(true));
        connection.IsEnabled = !modelBusy;
        modelTest = Ui.Button(L("Tester le modèle…", "Test model…"), () => _ = TestModel());
        modelTest.IsEnabled = !modelBusy && draft.Model.Length > 0;
        var defaults = Ui.Button(L("Valeurs recommandées", "Recommended values"), () => { draft.ResetOllama(); Rebuild(); _ = RefreshModels(); });
        defaults.IsEnabled = !modelBusy;
        foreach (Button b in new[] { connection, modelTest, defaults }) { b.Margin = new Thickness(0, 0, 7, 7); actions.Children.Add(b); }
        page.Children.Add(actions);
    }
    Button modelTest = null!;
    async Task RefreshModels(bool explicitTest = false)
    {
        if (modelBusy || lifetime.IsCancellationRequested) return;
        if (valid.Values.Any(check => !check())) { Feedback(L("Corrigez les valeurs signalées.", "Correct the highlighted values."), true); return; }
        if (!OllamaClient.IsLocalAddress(draft.Server)) { Feedback(L("L’adresse doit désigner ce PC.", "The address must point to this PC."), true); return; }
        string server = draft.Server;
        modelBusy = true;
        newModelConfirmed = false;
        Rebuild();
        string result = "";
        try
        {
            models = await client.ListAsync(draft.Copy(), lifetime.Token);
            connected = true;
            if (explicitTest) result = L("Connexion locale réussie.", "Local connection succeeded.");
            if (models.Count == 0) result = L("Aucun modèle local installé.", "No local models installed.");
        }
        catch (OperationCanceledException) when (!IsVisible) { return; }
        catch
        {
            connected = false;
            models = Array.Empty<OllamaModel>();
            result = L("Ollama est inaccessible à cette adresse. Démarrez le service local.", "Ollama is unavailable at this address. Start the local service.");
        }
        finally { modelBusy = false; modelServer = server; }
        if (IsVisible && section == "ollama") { Rebuild(); Feedback(result, !connected); }
    }
    async Task TestModel()
    {
        if (valid.Values.Any(check => !check())) { Feedback(L("Corrigez les valeurs signalées.", "Correct the highlighted values."), true); return; }
        if (!newModelConfirmed)
        {
            newModelConfirmed = true;
            modelTest.Content = L("Confirmer le test", "Confirm test");
            Feedback(L("Le test envoie une courte demande d’exemple à Ollama sur ce PC.", "The test sends a short sample request to Ollama on this PC."));
            return;
        }
        newModelConfirmed = false;
        modelBusy = true;
        Rebuild();
        Feedback(L("Test du modèle en cours…", "Testing model…"));
        string result;
        bool failed = false;
        try
        {
            _ = await client.GenerateAsync(draft.Copy(), "", "Réponds uniquement : Bonjour !", lifetime.Token);
            result = L("Le modèle a répondu au test local.", "The model responded to the local test.");
        }
        catch (OperationCanceledException) when (!IsVisible) { return; }
        catch (Exception ex)
        {
            failed = true;
            result = ex is OllamaException ? ex.Message : L("Le test du modèle a échoué.", "The model test failed.");
        }
        finally { modelBusy = false; }
        if (IsVisible && section == "ollama") { Rebuild(); Feedback(result, failed); }
    }

    int profileIndex;
    void Profiles(StackPanel page)
    {
        profileIndex = Math.Clamp(profileIndex, 0, draft.Profiles.Count - 1);
        PromptProfile profile = draft.Profiles[profileIndex];
        var list = Choice(draft.Profiles.Select(p => p.Name).ToArray(), profileIndex, i => { profileIndex = i; Rebuild(); });
        Row(page, L("Profil à modifier", "Profile to edit"), list);
        var name = Field(profile.Name, _ => { });
        Row(page, L("Nom du profil", "Profile name"), name);
        var prompt = Field(profile.Prompt, text => profile.Prompt = text);
        prompt.AcceptsReturn = true;
        prompt.Height = 135;
        prompt.TextWrapping = TextWrapping.Wrap;
        prompt.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Row(page, L("Prompt système", "System prompt"), prompt, L("Instructions réutilisées pour ce profil.", "Instructions reused for this profile."));
        bool ValidName() => name.Text.Trim().Length is > 0 and <= 60 &&
            !draft.Profiles.Any(i => i != profile && i.Name.Equals(name.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        valid[name] = ValidName;
        name.TextChanged += (_, _) =>
        {
            Ui.Bind(name, Control.BorderBrushProperty, ValidName() ? "Border" : "Error");
            if (!ValidName()) return;
            if (draft.DefaultProfile == profile.Name) draft.DefaultProfile = name.Text.Trim();
            profile.Name = name.Text.Trim();
        };
        Row(page, L("Profil par défaut", "Default profile"), Choice(draft.Profiles.Select(p => p.Name).ToArray(),
            draft.Profiles.FindIndex(p => p.Name == draft.DefaultProfile), i => draft.DefaultProfile = draft.Profiles[i].Name));
        void Add(bool duplicate)
        {
            if (draft.Profiles.Count >= 32) { Feedback(L("Limite de 32 profils.", "Limit of 32 profiles."), true); return; }
            string prefix = duplicate ? L("Copie", "Copy") : L("Nouveau profil", "New profile");
            int number = 1;
            while (draft.Profiles.Any(p => p.Name == $"{prefix} {number}")) number++;
            draft.Profiles.Add(new PromptProfile { Name = $"{prefix} {number}", Prompt = duplicate ? profile.Prompt : "" });
            profileIndex = draft.Profiles.Count - 1;
            Rebuild();
        }
        var actions = new WrapPanel();
        var create = Ui.Button(L("Créer", "Create"), () => Add(false));
        var duplicate = Ui.Button(L("Dupliquer", "Duplicate"), () => Add(true));
        bool confirmDelete = false;
        Button delete = null!;
        delete = Ui.Button(L("Supprimer…", "Delete…"), () =>
        {
            if (!confirmDelete) { confirmDelete = true; delete.Content = L("Confirmer la suppression", "Confirm deletion"); return; }
            draft.Profiles.Remove(profile);
            if (draft.DefaultProfile == profile.Name) draft.DefaultProfile = draft.Profiles[0].Name;
            Rebuild();
        });
        delete.IsEnabled = draft.Profiles.Count > 1;
        foreach (var b in new[] { create, duplicate, delete }) { b.Margin = new Thickness(0, 0, 8, 0); actions.Children.Add(b); }
        page.Children.Add(actions);
    }
}
