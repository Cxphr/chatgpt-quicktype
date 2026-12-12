using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Win32;

namespace QuickType.Premium;

internal sealed class PromptProfile
{
    public string Name { get; set; } = "";
    public string Prompt { get; set; } = "";
    public override string ToString() => Name;
}

internal sealed class Preferences
{
    internal const double Centered = -100000;
    internal const int DefaultDoubleCtrlMs = 350, MinDoubleCtrlMs = 150, MaxDoubleCtrlMs = 750, MaxFlashFrames = 12;
    private const string DefaultSubmitColor = "#2F6FFF", DefaultReadyColor = "#FF2A39";
    private const double DefaultFlashOpacity = .24;
    private const string DefaultServer = "http://127.0.0.1:11434";
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValue = "QuickType";
    private static readonly object SaveLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool Topmost { get; set; }
    public bool RememberPosition { get; set; } = true;
    public bool Animations { get; set; } = true;
    public bool SubmitFlashEnabled { get; set; } = true;
    public string SubmitFlashColor { get; set; } = DefaultSubmitColor;
    public int SubmitFlashFrames { get; set; } = 1;
    public double SubmitFlashOpacity { get; set; } = DefaultFlashOpacity;
    public bool GenerationFlash { get; set; } = true;
    public string ReadyFlashColor { get; set; } = DefaultReadyColor;
    public int ReadyFlashFrames { get; set; } = 4;
    public double ReadyFlashOpacity { get; set; } = DefaultFlashOpacity;
    public bool ReadyFlashAlternates { get; set; } = true;
    public int DoubleCtrlWindowMs { get; set; } = DefaultDoubleCtrlMs;
    public bool Compact { get; set; }
    public bool Progressive { get; set; }
    public bool PreserveNewlines { get; set; } = true;
    public bool PreserveIndent { get; set; } = true;
    public double Left { get; set; } = Centered;
    public double Top { get; set; } = Centered;
    public double Width { get; set; } = 680;
    public double Height { get; set; } = 500;
    public double FontSize { get; set; } = 14;
    public double Opacity { get; set; } = 1;
    public double Temperature { get; set; } = .7;
    public double TopP { get; set; } = .9;
    public double RepeatPenalty { get; set; } = 1.1;
    public int CharactersPerSecond { get; set; } = 35;
    public int MaxTokens { get; set; } = 2048;
    public int Context { get; set; } = 8192;
    public int TimeoutSeconds { get; set; } = 120;
    public int KeepAliveMinutes { get; set; } = 5;
    public string Language { get; set; } = "fr";
    public string Theme { get; set; } = "dark";
    public string Accent { get; set; } = "#A18BFA";
    public string Server { get; set; } = DefaultServer;
    public string Model { get; set; } = "";
    public string OpenShortcut { get; set; } = "Ctrl+F8";
    public string ToggleShortcut { get; set; } = "Ctrl+F10";
    public string ConfirmShortcut { get; set; } = "Ctrl+F9";
    public string CancelShortcut { get; set; } = "Esc";
    public string DefaultProfile { get; set; } = "Assistant général";
    public List<PromptProfile> Profiles { get; set; } = StockProfiles();

    internal static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickType", "settings.json");

    internal static Preferences Load(out string warning)
    {
        warning = "";
        try
        {
            using FileStream source = File.OpenRead(SettingsPath);
            Preferences? settings = JsonSerializer.Deserialize<Preferences>(source, JsonOptions);
            if (settings is null) throw new JsonException();
            settings.Normalize();
            return settings;
        }
        catch (FileNotFoundException) { return MigrateShortcuts(); }
        catch (DirectoryNotFoundException) { return MigrateShortcuts(); }
        catch (JsonException)
        {
            warning = "Le fichier de paramètres est illisible. Les valeurs par défaut sont utilisées.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warning = "Impossible de lire les paramètres. Les valeurs par défaut sont utilisées.";
        }
        return new Preferences();
    }

    internal void Save()
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
        lock (SaveLock)
        {
            string directory = Path.GetDirectoryName(SettingsPath)!;
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, $"settings-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(data);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporary, SettingsPath, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    internal Preferences Copy()
    {
        var copy = (Preferences)MemberwiseClone();
        copy.Profiles = Profiles.Select(profile => new PromptProfile { Name = profile.Name, Prompt = profile.Prompt }).ToList();
        return copy;
    }

    internal void Normalize()
    {
        Left = Coordinate(Left);
        Top = Coordinate(Top);
        Width = Bound(Width, 480, 1920, 680);
        Height = Bound(Height, 340, 1200, 500);
        FontSize = Bound(FontSize, 12, 24, 14);
        Opacity = Bound(Opacity, .65, 1, 1);
        Temperature = Bound(Temperature, 0, 2, .7);
        TopP = Bound(TopP, 0, 1, .9);
        RepeatPenalty = Bound(RepeatPenalty, .5, 2, 1.1);
        CharactersPerSecond = Math.Clamp(CharactersPerSecond, 1, 120);
        MaxTokens = Math.Clamp(MaxTokens, 1, 32768);
        Context = Math.Clamp(Context, 256, 131072);
        TimeoutSeconds = Math.Clamp(TimeoutSeconds, 5, 600);
        KeepAliveMinutes = Math.Clamp(KeepAliveMinutes, -1, 1440);
        Language = Language == "en" ? "en" : "fr";
        if (Theme is not ("dark" or "light" or "system")) Theme = "dark";
        Accent = NormalizeColor(Accent, "#A18BFA");
        SubmitFlashColor = NormalizeColor(SubmitFlashColor, DefaultSubmitColor);
        SubmitFlashFrames = Math.Clamp(SubmitFlashFrames, 1, MaxFlashFrames);
        SubmitFlashOpacity = Bound(SubmitFlashOpacity, 0, 1, DefaultFlashOpacity);
        ReadyFlashColor = NormalizeColor(ReadyFlashColor, DefaultReadyColor);
        ReadyFlashFrames = Math.Clamp(ReadyFlashFrames, 1, MaxFlashFrames);
        ReadyFlashOpacity = Bound(ReadyFlashOpacity, 0, 1, DefaultFlashOpacity);
        DoubleCtrlWindowMs = Math.Clamp(DoubleCtrlWindowMs, MinDoubleCtrlMs, MaxDoubleCtrlMs);
        Server = Server?.Trim() ?? DefaultServer;
        if (!OllamaClient.IsLocalAddress(Server)) Server = DefaultServer;
        Model = Model?.Trim() ?? "";
        OpenShortcut = ShortcutOrDefault(OpenShortcut, "Ctrl+F8");
        ToggleShortcut = ShortcutOrDefault(ToggleShortcut, "Ctrl+F10");
        ConfirmShortcut = ShortcutOrDefault(ConfirmShortcut, "Ctrl+F9");
        CancelShortcut = ShortcutOrDefault(CancelShortcut, "Esc", allowEscape: true);
        if (!ShortcutsAreDistinct()) Shortcut.Defaults(this);
        NormalizeProfiles();
    }

    internal void ResetOllama()
    {
        Temperature = .7;
        TopP = .9;
        RepeatPenalty = 1.1;
        MaxTokens = 2048;
        Context = 8192;
        TimeoutSeconds = 120;
        KeepAliveMinutes = 5;
    }

    internal static bool IsStartupEnabled()
    {
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(StartupKey);
        return run?.GetValue(StartupValue) is string value &&
            value.Equals(StartupCommand, StringComparison.OrdinalIgnoreCase);
    }

    internal static void ApplyStartup(bool enabled)
    {
        if (enabled)
        {
            using RegistryKey run = Registry.CurrentUser.CreateSubKey(StartupKey);
            run.SetValue(StartupValue, StartupCommand, RegistryValueKind.String);
        }
        else
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(StartupKey, writable: true);
            run?.DeleteValue(StartupValue, throwOnMissingValue: false);
        }
    }

    private static string StartupCommand => "\"" +
        (Environment.ProcessPath ?? throw new InvalidOperationException()) + "\"";

    private void NormalizeProfiles()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usable = new List<PromptProfile>();
        foreach (PromptProfile? profile in Profiles ?? [])
        {
            string? name = profile?.Name?.Trim();
            if (profile is null || string.IsNullOrEmpty(name) || !names.Add(name)) continue;
            profile.Name = name;
            profile.Prompt ??= "";
            usable.Add(profile);
        }
        Profiles = usable.Count == 0 ? StockProfiles() : usable;
        DefaultProfile = Profiles.Find(profile => profile.Name.Equals(DefaultProfile, StringComparison.OrdinalIgnoreCase))?.Name
            ?? Profiles[0].Name;
    }

    private bool ShortcutsAreDistinct()
    {
        var seen = new HashSet<(uint, uint)>();
        foreach (string key in new[] { OpenShortcut, ToggleShortcut, ConfirmShortcut, CancelShortcut })
        {
            if (!Shortcut.Parse(key, out uint modifiers, out uint code) || !seen.Add((modifiers, code))) return false;
        }
        return true;
    }

    private static string ShortcutOrDefault(string? value, string fallback, bool allowEscape = false)
    {
        string trimmed = value?.Trim() ?? "";
        if (allowEscape && trimmed.Equals("Esc", StringComparison.OrdinalIgnoreCase)) return "Esc";
        return TryLegacyShortcut(trimmed, out string formatted) ? formatted : fallback;
    }

    private static double Bound(double value, double lower, double upper, double fallback)
        => double.IsFinite(value) ? Math.Clamp(value, lower, upper) : fallback;

    internal static bool IsHexColor(string? value)
        => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    private static string NormalizeColor(string value, string fallback)
        => IsHexColor(value) ? value.ToUpperInvariant() : fallback;

    private static double Coordinate(double value)
        => double.IsFinite(value) && Math.Abs(value) < 100000 ? value : Centered;

    private static Preferences MigrateShortcuts()
    {
        var settings = new Preferences();
        // Keep compatible shortcuts from the tray version when no JSON preferences exist.
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "QuickType.ini");
            foreach (string line in File.ReadLines(path))
            {
                string[] parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (parts.Length != 2 || !TryLegacyShortcut(parts[1], out string shortcut)) continue;
                if (parts[0].Equals("OpenHotkey", StringComparison.OrdinalIgnoreCase)) settings.OpenShortcut = shortcut;
                if (parts[0].Equals("InsertHotkey", StringComparison.OrdinalIgnoreCase)) settings.ConfirmShortcut = shortcut;
            }
            if (!settings.ShortcutsAreDistinct()) return new Preferences();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new Preferences();
        }
        return settings;
    }

    private static bool TryLegacyShortcut(string value, out string shortcut)
    {
        shortcut = "";
        string[] parts = value.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;
        string key = parts[^1].ToUpperInvariant();
        if (key.Length is < 2 or > 3 || key[0] != 'F' || !int.TryParse(key.AsSpan(1), out int fn) ||
            fn is < 1 or > 24 or 12 || key != $"F{fn}") return false;
        var modifiers = new HashSet<string>(parts[..^1], StringComparer.OrdinalIgnoreCase);
        string[] ordered = ["Ctrl", "Alt", "Shift", "Win"];
        string[] used = ordered.Where(modifiers.Contains).ToArray();
        if (used.Length != parts.Length - 1) return false;
        shortcut = string.Join("+", used.Append(key));
        return true;
    }

    private static List<PromptProfile> StockProfiles() =>
    [
        new() { Name = "Assistant général", Prompt = "Réponds clairement et dans la langue de la demande. Si une information manque, signale-le." },
        new() { Name = "Réponse courte", Prompt = "Donne une réponse directe, en quelques phrases, dans la langue de la demande." },
        new() { Name = "Correction orthographique", Prompt = "Corrige l’orthographe, la grammaire et la ponctuation. Préserve le sens et la mise en forme. Renvoie uniquement le texte corrigé." },
        new() { Name = "Reformulation naturelle", Prompt = "Reformule le texte pour le rendre naturel et fluide dans sa langue d’origine. Préserve le sens et le ton. Renvoie uniquement la reformulation." },
        new() { Name = "Traduction", Prompt = "Traduis fidèlement dans la langue demandée. Si elle n’est pas précisée, traduis en français. Préserve la mise en forme." },
        new() { Name = "Français professionnel", Prompt = "Réécris le texte en français professionnel et clair. Garde son intention et évite les formules convenues." },
        new() { Name = "Programmation", Prompt = "Aide à résoudre le problème de programmation. Donne un exemple concis lorsque c’est pertinent et indique les hypothèses nécessaires." }
    ];
}
