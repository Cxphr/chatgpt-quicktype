using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace QuickType.Premium;

internal sealed class MainWindow : Window
{
    readonly Action<string, PromptProfile> generate;
    readonly Action cancel, settings;
    readonly Func<Task> refresh;
    readonly TextBox question = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBox response = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly ComboBox profiles = new() { MinWidth = 172 };
    Preferences p = null!;
    TextBlock connection = null!, notice = null!;
    Button submit = null!;
    ProgressBar progress = null!;
    bool busy, online, initialized;
    internal bool HasPosition { get; private set; }

    internal MainWindow(Preferences p, Action<string, PromptProfile> generate, Action cancel, Action settings, Func<Task> refresh)
    {
        this.generate = generate;
        this.cancel = cancel;
        this.settings = settings;
        this.refresh = refresh;
        Title = "QuickType";
        MinWidth = 440;
        MinHeight = 364;
        Ui.Frame(this, p);
        Ui.NoClipboard(this);
        Apply(p);
        Closing += (_, e) => { if (Application.Current.Dispatcher.HasShutdownStarted) return; e.Cancel = true; Hide(); };
        Loaded += (_, _) => HasPosition = true;
        PreviewKeyDown += (_, e) =>
        {
            if (Shortcut.Matches(this.p.CancelShortcut, e)) { e.Handled = true; cancel(); }
            else if (question.IsKeyboardFocusWithin && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            { e.Handled = true; Submit(); }
        };
        IsVisibleChanged += (_, _) => { if (IsVisible && Content is UIElement element) Ui.Enter(element, this.p.Animations); };
    }

    string L(string fr, string en) => Ui.T(p, fr, en);
    internal void Apply(Preferences next)
    {
        var previous = p ?? next;
        string? selected = (profiles.SelectedItem as PromptProfile)?.Name;
        string? oldStatus = notice?.Text;
        p = next;
        Theme.Apply(this, p);
        Topmost = p.Topmost;
        if (!initialized || p.Width != previous!.Width) Width = p.Width;
        if (!initialized || p.Height != previous!.Height) Height = p.Height;
        if (!initialized && p.RememberPosition && p.Left != Preferences.Centered && p.Top != Preferences.Centered &&
            p.Left > SystemParameters.VirtualScreenLeft - 100 && p.Top >= SystemParameters.VirtualScreenTop &&
            p.Left + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
            p.Top + 30 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = p.Left;
            Top = p.Top;
        }
        if (question.Parent is Panel q) q.Children.Remove(question);
        if (response.Parent is Panel r) r.Children.Remove(response);
        if (profiles.Parent is Panel s) s.Children.Remove(profiles);
        Build();
        profiles.ItemsSource = p.Profiles;
        profiles.DisplayMemberPath = nameof(PromptProfile.Name);
        string wanted = !initialized || previous!.DefaultProfile != p.DefaultProfile ? p.DefaultProfile : selected ?? p.DefaultProfile;
        profiles.SelectedItem = p.Profiles.FirstOrDefault(profile => profile.Name == wanted) ?? p.Profiles.FirstOrDefault();
        Connection(online);
        if (!string.IsNullOrEmpty(oldStatus)) notice!.Text = oldStatus;
        Busy(busy);
        initialized = true;
    }

    void Build()
    {
        var root = new DockPanel();
        var head = Ui.Bar(this, "QuickType", Hide);
        var gear = Ui.Button("⚙  " + L("Paramètres", "Settings"), settings);
        gear.Margin = new Thickness(0, 0, 8, 0);
        gear.MinHeight = 30;
        DockPanel.SetDock(gear, Dock.Right);
        head.Children.Insert(1, gear);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var body = new Grid { Margin = new Thickness(22, 3, 22, 16) };
        foreach (var length in new[] { GridLength.Auto, GridLength.Auto, new GridLength(p.Compact ? 67 : 93), GridLength.Auto,
                     GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            body.RowDefinitions.Add(new RowDefinition { Height = length });
        void Add(UIElement element, int row) { Grid.SetRow(element, row); body.Children.Add(element); }
        var metadata = new DockPanel { LastChildFill = true };
        profiles.ToolTip = L("Profil de prompt", "Prompt profile");
        DockPanel.SetDock(profiles, Dock.Right);
        metadata.Children.Add(profiles);
        var left = new StackPanel { Orientation = Orientation.Vertical };
        var model = Ui.Text(p.Model.Length == 0 ? L("Aucun modèle sélectionné", "No model selected") : p.Model, 13, "Text", true);
        left.Children.Add(model);
        connection = Ui.Text("●  Ollama", 12, "Muted");
        connection.Cursor = Cursors.Hand;
        connection.ToolTip = L("Cliquer pour actualiser", "Click to refresh");
        connection.MouseLeftButtonUp += async (_, _) => await refresh();
        left.Children.Add(connection);
        metadata.Children.Add(left);
        Add(Ui.Card(metadata, padding: 11), 0);
        var ask = Ui.Text(L("Votre demande", "Your request"), 13, "Muted", true);
        ask.Margin = new Thickness(0, 12, 0, 5);
        Add(ask, 1);
        Add(question, 2);
        var controls = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 8, 0, 7) };
        submit = Ui.Button(L("Générer", "Generate"), Submit, true);
        var stop = Ui.Button(L("Annuler", "Cancel"), cancel);
        stop.Margin = new Thickness(0, 0, 8, 0);
        foreach (Button button in new[] { submit, stop }) { DockPanel.SetDock(button, Dock.Right); controls.Children.Add(button); }
        notice = Ui.Text("", 12, "Muted");
        notice.VerticalAlignment = VerticalAlignment.Center;
        notice.Margin = new Thickness(0, 0, 8, 0);
        controls.Children.Add(notice);
        Add(controls, 3);
        var answerTitle = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        progress = new ProgressBar { Width = 88, Height = 4, IsIndeterminate = true, Visibility = Visibility.Collapsed };
        Ui.Bind(progress, Control.ForegroundProperty, "Accent");
        DockPanel.SetDock(progress, Dock.Right);
        answerTitle.Children.Add(progress);
        answerTitle.Children.Add(Ui.Text(L("Réponse", "Response"), 13, "Muted", true));
        Add(answerTitle, 4);
        Add(response, 5);
        var keys = Ui.Text($"{p.ConfirmShortcut}  {L("Insérer dans le Bloc-notes", "Insert in Notepad")}    ·    {p.CancelShortcut}  {L("Annuler", "Cancel")}", 11, "Muted");
        keys.Margin = new Thickness(0, 8, 0, 0);
        Add(keys, 6);
        root.Children.Add(body);
        Content = root;
    }

    void Submit()
    {
        if (busy) return;
        if (string.IsNullOrWhiteSpace(question.Text)) { Report(L("Saisissez votre demande.", "Enter a request."), true); return; }
        if (profiles.SelectedItem is PromptProfile profile) generate(question.Text, profile);
    }
    internal void FocusQuestion() => question.Focus();
    internal void ShowAnswer(string? answer) => response.Text = answer ?? "";
    internal void Connection(bool online)
    {
        this.online = online;
        connection.Text = "●  Ollama · " + (online ? L("Connecté", "Connected") : L("Hors ligne", "Offline"));
        Ui.Bind(connection, TextBlock.ForegroundProperty, online ? "Success" : "Muted");
    }
    internal void Busy(bool active, string? text = null)
    {
        busy = active;
        submit.IsEnabled = !active;
        progress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        progress.IsIndeterminate = active && p.Animations;
        progress.Value = active ? 60 : 0;
        if (text != null) Report(text);
    }
    internal void Report(string message, bool error = false)
    {
        notice.Text = message;
        Ui.Bind(notice, TextBlock.ForegroundProperty, error ? "Error" : "Muted");
    }
}
