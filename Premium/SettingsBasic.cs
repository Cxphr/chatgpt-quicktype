using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace QuickType.Premium;

internal sealed partial class SettingsWindow
{
    private void General(StackPanel page)
    {
        Row(page, L("Lancer avec Windows", "Launch with Windows"),
            Toggle(draft.StartWithWindows, value => draft.StartWithWindows = value),
            L("Ouvre QuickType à la connexion Windows.", "Launches QuickType when you sign in."));
        Row(page, L("Démarrer dans la barre système", "Start in the system tray"),
            Toggle(draft.StartMinimized, value => draft.StartMinimized = value));
        Row(page, L("Toujours au premier plan", "Always on top"),
            Toggle(draft.Topmost, value => draft.Topmost = value));
        Row(page, L("Mémoriser la position", "Remember window position"),
            Toggle(draft.RememberPosition, value => draft.RememberPosition = value),
            L("Rouvre la fenêtre rapide à son dernier emplacement.", "Reopens the quick window in its last position."));
        Row(page, L("Largeur de la fenêtre", "Window width"),
            Range(draft.Width, 480, 1920, 10, value => draft.Width = value));
        Row(page, L("Hauteur de la fenêtre", "Window height"),
            Range(draft.Height, 340, 1200, 10, value => draft.Height = value));
        Row(page, L("Langue", "Language"), Choice(["Français", "English"], draft.Language == "en" ? 1 : 0, selected =>
        {
            draft.Language = selected == 1 ? "en" : "fr";
            Rebuild();
        }));
    }

    private void Shortcuts(StackPanel page)
    {
        var tip = Ui.Text(L("Dans un champ, combinez Ctrl, Alt, Maj ou Windows avec F1 à F24, sauf F12.",
            "In a field, combine Ctrl, Alt, Shift, or Windows with F1–F24, except F12."), 13, "Muted");
        tip.Margin = new Thickness(0, 0, 0, 12);
        page.Children.Add(tip);

        CaptureShortcut(page, L("Ouvrir QuickType", "Open QuickType"), draft.OpenShortcut, value => draft.OpenShortcut = value);
        CaptureShortcut(page, L("Confirmer l’insertion", "Confirm insertion"), draft.ConfirmShortcut, value => draft.ConfirmShortcut = value);
        CaptureShortcut(page, L("Annuler", "Cancel"), draft.CancelShortcut, value => draft.CancelShortcut = value, allowEscape: true);
        CaptureShortcut(page, L("Afficher ou masquer", "Show or hide"), draft.ToggleShortcut, value => draft.ToggleShortcut = value);
        Row(page, L("Délai du double Ctrl (ms)", "Double Ctrl window (ms)"),
            Number(draft.DoubleCtrlWindowMs, Preferences.MinDoubleCtrlMs, Preferences.MaxDoubleCtrlMs,
                value => draft.DoubleCtrlWindowMs = value));
        AddBasicAction(page, L("Rétablir les raccourcis par défaut", "Restore default shortcuts"), () =>
        {
            Shortcut.Defaults(draft);
            draft.DoubleCtrlWindowMs = Preferences.DefaultDoubleCtrlMs;
            Rebuild();
            ReportShortcutConflict();
        });
    }

    private void CaptureShortcut(StackPanel page, string label, string initial, Action<string> set, bool allowEscape = false)
    {
        TextBox capture = Field(initial, _ => { });
        capture.IsReadOnly = true;
        capture.IsReadOnlyCaretVisible = false;
        capture.Cursor = Cursors.Hand;
        capture.ContextMenuOpening += (_, args) => args.Handled = true;
        AutomationProperties.SetName(capture, label);
        capture.GotKeyboardFocus += (_, _) =>
        {
            captureMode(true);
            capture.SelectAll();
        };
        capture.LostKeyboardFocus += (_, _) => captureMode(false);
        capture.Unloaded += (_, _) =>
        {
            if (capture.IsKeyboardFocusWithin) captureMode(false);
        };
        capture.PreviewKeyDown += (_, input) =>
        {
            Key key = input.Key == Key.System ? input.SystemKey : input.Key;
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift) return;
            input.Handled = true;
            if (input.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
                Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            if (modifiers == ModifierKeys.None && (key != Key.Escape || !allowEscape))
            {
                Feedback(L("Ajoutez Ctrl, Alt, Maj ou Windows à la touche.",
                    "Add Ctrl, Alt, Shift, or Windows to the key."), true);
                return;
            }
            string? binding = Shortcut.Format(key, modifiers);
            if (string.IsNullOrEmpty(binding))
            {
                Feedback(L("Cette combinaison ne peut pas être utilisée.", "This key combination is unavailable."), true);
                return;
            }
            set(binding);
            capture.Text = binding;
            capture.SelectAll();
            ReportShortcutConflict();
        };
        Row(page, label, capture, allowEscape
            ? L("Échap peut servir de raccourci sans modificateur.", "Esc can be used without a modifier.")
            : "");
    }

    private void ReportShortcutConflict()
    {
        string? issue = conflict(draft);
        Feedback(issue ?? L("Raccourcis disponibles.", "Shortcuts are available."), !string.IsNullOrEmpty(issue));
    }

    private void Privacy(StackPanel page)
    {
        var guarantees = new StackPanel();
        foreach (string guarantee in new[]
        {
            L("Traitement local par Ollama.", "Local processing through Ollama."),
            L("Aucun accès au presse-papiers.", "No clipboard access."),
            L("Aucun historique de questions ou de réponses.", "No history of questions or answers."),
            L("Aucun enregistrement des frappes.", "No keystroke recording."),
            L("La génération et l’insertion nécessitent votre action.", "Generation and insertion require your action.")
        })
        {
            var line = Ui.Text("✓  " + guarantee);
            line.Margin = new Thickness(0, 3, 0, 3);
            guarantees.Children.Add(line);
        }
        page.Children.Add(Ui.Card(guarantees));
        AddBasicAction(page, L("Effacer la réponse en mémoire", "Clear the response from memory"), () =>
        {
            clearAnswer();
            Feedback(L("Réponse effacée.", "Response cleared."));
        });
    }

    private void Diagnostics(StackPanel page)
    {
        var report = Ui.Text(diagnostics());
        report.LineHeight = 25;
        page.Children.Add(Ui.Card(report));
        AddBasicAction(page, L("Actualiser le diagnostic", "Refresh diagnostics"), () => report.Text = diagnostics());
        AddBasicAction(page, L("Réinitialiser les paramètres", "Reset settings"), ResetAll);
    }

    private void Appearance(StackPanel page)
    {
        var previewTitle = Ui.Text("QuickType", 15, "Text", true);
        var previewDetail = Ui.Text(L("Votre fenêtre rapide", "Your quick window"), 13, "Muted");
        previewDetail.Margin = new Thickness(0, 5, 0, 0);
        previewDetail.Visibility = draft.Compact ? Visibility.Collapsed : Visibility.Visible;
        var previewPanel = new StackPanel();
        previewPanel.Children.Add(previewTitle);
        previewPanel.Children.Add(previewDetail);
        Border preview = Ui.Card(previewPanel, "Raised", draft.Compact ? 10 : 16);
        Ui.Bind(preview, Border.BorderBrushProperty, "Accent");
        preview.Margin = new Thickness(0, 12, 0, 0);

        string[] themes = ["dark", "light", "system"];
        Row(page, L("Thème", "Theme"), Choice(
            [L("Sombre", "Dark"), L("Clair", "Light"), L("Système", "System")],
            Array.IndexOf(themes, draft.Theme), index =>
            {
                if (index < 0) return;
                draft.Theme = themes[index];
                Theme.Apply(this, draft);
            }));
        var accent = ColorField(draft.Accent, value =>
        {
            draft.Accent = value;
            Theme.Apply(this, draft);
        });
        Row(page, L("Couleur d’accent", "Accent color"), accent, L("Code hexadécimal #RRGGBB.", "Hex code #RRGGBB."));
        Row(page, L("Taille de police", "Font size"), Range(draft.FontSize, 12, 24, 1, value =>
        {
            draft.FontSize = value;
            Theme.Apply(this, draft);
        }));
        Row(page, L("Opacité", "Opacity"), Range(draft.Opacity, .65, 1, .05, value =>
        {
            draft.Opacity = value;
            Theme.Apply(this, draft);
        }));
        Row(page, L("Animations", "Animations"), Toggle(draft.Animations, value =>
        {
            draft.Animations = value;
            Ui.Enter(preview, value);
        }));
        Row(page, L("Mode compact", "Compact mode"), Toggle(draft.Compact, value =>
        {
            draft.Compact = value;
            previewDetail.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            preview.Padding = new Thickness(value ? 10 : 16);
        }));
        page.Children.Add(preview);

        var signals = Ui.Text(L("Signaux de capture", "Capture signals"), 18, "Text", true);
        signals.Margin = new Thickness(0, 18, 0, 12);
        page.Children.Add(signals);
        Row(page, L("Flash à l’envoi", "Send flash"),
            Toggle(draft.SubmitFlashEnabled, value => draft.SubmitFlashEnabled = value));
        Row(page, L("Couleur à l’envoi", "Send color"),
            ColorField(draft.SubmitFlashColor, value => draft.SubmitFlashColor = value));
        Row(page, L("Images à l’envoi", "Send frames"),
            Number(draft.SubmitFlashFrames, 1, Preferences.MaxFlashFrames, value => draft.SubmitFlashFrames = value));
        Row(page, L("Opacité à l’envoi", "Send opacity"),
            Measured(draft.SubmitFlashOpacity, 0, 1, .01, value => draft.SubmitFlashOpacity = value));
        Row(page, L("Flash de réponse prête", "Ready flicker"),
            Toggle(draft.GenerationFlash, value => draft.GenerationFlash = value));
        Row(page, L("Couleur de réponse prête", "Ready color"),
            ColorField(draft.ReadyFlashColor, value => draft.ReadyFlashColor = value));
        Row(page, L("Images de réponse prête", "Ready frames"),
            Number(draft.ReadyFlashFrames, 1, Preferences.MaxFlashFrames, value => draft.ReadyFlashFrames = value));
        Row(page, L("Opacité de réponse prête", "Ready opacity"),
            Measured(draft.ReadyFlashOpacity, 0, 1, .01, value => draft.ReadyFlashOpacity = value));
        Row(page, L("Alterner avec des images transparentes", "Alternate with clear frames"),
            Toggle(draft.ReadyFlashAlternates, value => draft.ReadyFlashAlternates = value));
    }

    private TextBox ColorField(string initial, Action<string> changed)
    {
        var field = Field(initial, value =>
        {
            if (Preferences.IsHexColor(value))
            {
                changed(value.ToUpperInvariant());
                Feedback("");
            }
            else Feedback(L("Saisissez une couleur comme #A18BFA.", "Enter a color such as #A18BFA."), true);
        });
        valid[field] = () => Preferences.IsHexColor(field.Text);
        field.ToolTip = "#RRGGBB";
        return field;
    }

    private void Insertion(StackPanel page)
    {
        Slider speed = Range(draft.CharactersPerSecond, 1, 120, 1, value => draft.CharactersPerSecond = (int)value);
        speed.IsEnabled = draft.Progressive;
        Row(page, L("Mode d’insertion", "Insertion mode"),
            Choice([L("Instantanée", "Instant"), L("Progressive", "Progressive")], draft.Progressive ? 1 : 0, value =>
            {
                draft.Progressive = value == 1;
                speed.IsEnabled = draft.Progressive;
            }),
            L("L’insertion commence après votre confirmation.", "Insertion begins when you confirm."));
        Row(page, L("Vitesse", "Speed"), speed, L("Caractères par seconde en mode progressif.", "Characters per second in progressive mode."));
        Row(page, L("Préserver les retours à la ligne", "Preserve line breaks"),
            Toggle(draft.PreserveNewlines, value => draft.PreserveNewlines = value));
        Row(page, L("Préserver l’indentation", "Preserve indentation"),
            Toggle(draft.PreserveIndent, value => draft.PreserveIndent = value));

        TextBox sample = Field(L("Bonjour,\n    Voici une ligne indentée.", "Hello,\n    This line is indented."), _ => { });
        ConfigureMultiline(sample);
        Row(page, L("Texte de test", "Test input"), sample);
        TextBox result = Field("", _ => { });
        ConfigureMultiline(result);
        result.IsReadOnly = true;
        Row(page, L("Aperçu de l’insertion", "Insertion preview"), result);
        var previewTimer = new DispatcherTimer();
        EventHandler? ticks = null;
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var stop = new Button { Content = L("Arrêter l’aperçu", "Stop preview"), IsEnabled = false, MinHeight = 34 };
        stop.Click += (_, _) => Stop();
        var run = Ui.Button(L("Essayer l’insertion", "Try insertion"), () =>
        {
            Stop();
            string text = App.FormatInsertion(sample.Text, draft);
            if (!draft.Progressive)
            {
                result.Text = text;
                return;
            }
            result.Clear();
            if (text.Length == 0) return;
            var elements = StringInfo.GetTextElementEnumerator(text);
            ticks = (_, _) =>
            {
                if (elements.MoveNext()) result.AppendText(elements.GetTextElement());
                else Stop();
            };
            previewTimer.Tick += ticks;
            previewTimer.Interval = TimeSpan.FromSeconds(1.0 / draft.CharactersPerSecond);
            previewTimer.Start();
            stop.IsEnabled = true;
        });
        run.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(run);
        actions.Children.Add(stop);
        page.Children.Add(actions);
        page.Unloaded += (_, _) => Stop();

        void Stop()
        {
            previewTimer.Stop();
            previewTimer.Tick -= ticks;
            ticks = null;
            stop.IsEnabled = false;
        }
    }

    private static void ConfigureMultiline(TextBox box)
    {
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.MinHeight = 62;
        box.MaxHeight = 140;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
    }

    private static void AddBasicAction(StackPanel page, string title, Action action)
    {
        Button button = Ui.Button(title, action);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 12, 0, 0);
        page.Children.Add(button);
    }
}
