using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;

namespace QuickType.Premium;

internal static class Theme
{
    internal static void Apply(Window window, Preferences p)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool dark = p.Theme == "dark" || p.Theme == "system" && !Equals(key?.GetValue("AppsUseLightTheme"), 1);
        void Set(string name, string value)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            window.Resources[name + "Brush"] = brush;
        }
        Set("Background", dark ? "#14151A" : "#F1F2F7");
        Set("Surface", dark ? "#1D1F27" : "#FFFFFF");
        Set("Raised", dark ? "#262933" : "#F8F8FC");
        Set("Border", dark ? "#373B4B" : "#D4D7E4");
        Set("Text", dark ? "#F3F2F8" : "#171922");
        Set("Muted", dark ? "#AAAFC0" : "#555D72");
        Set("Error", dark ? "#FFA9AC" : "#A21B37");
        Set("Success", dark ? "#73E1AD" : "#087747");
        Set("Accent", p.Accent);
        var accent = (Color)ColorConverter.ConvertFromString(p.Accent);
        Set("OnAccent", .2126 * accent.R + .7152 * accent.G + .0722 * accent.B > 150 ? "#11121A" : "#FFFFFF");
        window.FontSize = p.FontSize;
        window.Opacity = p.Opacity;
    }
}

internal static class Ui
{
    static readonly BitmapImage Logo = new(new Uri("pack://application:,,,/Assets/quicktype-logo.png"));
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    internal static void Bind(FrameworkElement e, DependencyProperty property, string resource) =>
        e.SetResourceReference(property, resource + "Brush");
    internal static string T(Preferences p, string fr, string en) => p.Language == "en" ? en : fr;
    internal static TextBlock Text(string text, double size = 0, string color = "Text", bool strong = false)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (size > 0) block.FontSize = size;
        if (strong) block.FontWeight = FontWeights.SemiBold;
        Bind(block, TextBlock.ForegroundProperty, color);
        return block;
    }
    internal static Button Button(string title, Action run, bool primary = false)
    {
        var button = new Button { Content = title, MinHeight = 34 };
        button.Click += (_, _) => run();
        if (primary)
        {
            Bind(button, Control.BackgroundProperty, "Accent");
            Bind(button, Control.BorderBrushProperty, "Accent");
            Bind(button, Control.ForegroundProperty, "OnAccent");
        }
        return button;
    }
    internal static Border Card(UIElement child, string tone = "Surface", double padding = 16)
    {
        var card = new Border { Child = child, CornerRadius = new CornerRadius(12), Padding = new Thickness(padding), BorderThickness = new Thickness(1) };
        Bind(card, Border.BackgroundProperty, tone);
        Bind(card, Border.BorderBrushProperty, "Border");
        return card;
    }
    internal static void Frame(Window window, Preferences p)
    {
        window.FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.CanResize;
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Bind(window, Control.BackgroundProperty, "Background");
        Bind(window, Control.ForegroundProperty, "Text");
        Theme.Apply(window, p);
        WindowChrome.SetWindowChrome(window, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(12) });
        window.SourceInitialized += (_, _) =>
        {
            int round = 2;
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 33, ref round, sizeof(int));
        };
    }
    internal static DockPanel Bar(Window window, string title, Action close)
    {
        var bar = new DockPanel { LastChildFill = true, Margin = new Thickness(18, 10, 12, 8) };
        var button = Button("×", close);
        button.Padding = new Thickness(10, 3, 10, 3);
        button.MinHeight = 30;
        button.ToolTip = "Fermer / Close";
        DockPanel.SetDock(button, Dock.Right);
        bar.Children.Add(button);
        var label = Text(title, 15, "Text", true);
        label.VerticalAlignment = VerticalAlignment.Center;
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(new Image { Source = Logo, Height = 22, Margin = new Thickness(0, 0, 7, 0) });
        brand.Children.Add(label);
        var grip = new Border { Background = Brushes.Transparent, Child = brand };
        grip.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) window.DragMove(); };
        bar.Children.Add(grip);
        return bar;
    }
    internal static void Enter(UIElement e, bool enabled)
    {
        if (enabled)
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.78, 1, TimeSpan.FromMilliseconds(135)) { FillBehavior = FillBehavior.Stop });
    }
    internal static void NoClipboard(Window window)
    {
        foreach (RoutedUICommand command in new[] { ApplicationCommands.Copy, ApplicationCommands.Cut, ApplicationCommands.Paste })
            CommandManager.AddPreviewCanExecuteHandler(window, (_, e) =>
            {
                if (e.Command != command) return;
                e.CanExecute = false;
                e.Handled = true;
            });
    }
}
