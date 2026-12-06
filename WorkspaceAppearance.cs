using System;
using System.IO;
using Microsoft.UI.Xaml;

namespace WSNexus;

internal static class WorkspaceAppearance
{
    // The entry screen can read this small preference before opening the encrypted database.
    private static string PreferenceFile => Path.Combine(CrmStore.PreviewDataFolder ?? CrmStore.LocalFolder, "appearance.txt");

    // Gradient Theme keeps a light and a dark variant; the moon button flips this flag and the
    // rest of the app keeps the same page instances.
    internal static bool Dark { get; set; }
    internal static bool IsDark(ThemeId theme) => theme == ThemeId.GradientTheme && Dark;

    internal static ThemeId Read()
    {
        try
        {
            if (File.Exists(PreferenceFile))
            {
                // Appearances written before the rename keep their choice instead of falling back.
                var saved = File.ReadAllText(PreferenceFile).Trim();
                if (saved == "MidnightIntelligence") return ThemeId.GradientTheme;
                if (Enum.TryParse<ThemeId>(saved, out var theme) && Enum.IsDefined(theme)) return theme;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return ThemeId.ChromaticPro;
    }

    internal static void Remember(ThemeId theme)
    {
        if (CrmStore.DemoMode) return;
        try
        {
            if (File.Exists(PreferenceFile) && File.ReadAllText(PreferenceFile)==theme.ToString()) return;
            File.WriteAllText(PreferenceFile, theme.ToString());
        }
        catch (IOException ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
    }

    internal static void Apply(FrameworkElement view, ThemeId theme)
    {
        bool highContrast = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        bool dark = IsDark(theme);
        string dictionary = dark ? theme + "Dark" : theme.ToString();
        var approved = new ResourceDictionary { Source = new Uri($"ms-appx:///Themes/{dictionary}.xaml") };
        var resources = Application.Current.Resources;
        var system=new Windows.UI.ViewManagement.UISettings();
        foreach (var item in approved)
        {
            string key=item.Key.ToString()!;
            var role=key.Contains("Surface")||key.Contains("Canvas")||key.Contains("Navigation")||key.Contains("Glass")
                ?Windows.UI.ViewManagement.UIColorType.Background:Windows.UI.ViewManagement.UIColorType.Foreground;
            // Brushes are mutated in place: pages and controls already hold these instances.
            if (item.Value is Microsoft.UI.Xaml.Media.SolidColorBrush source &&
                resources[item.Key] is Microsoft.UI.Xaml.Media.SolidColorBrush active)
                active.Color=highContrast?system.GetColorValue(role):source.Color;
            else if (item.Value is Microsoft.UI.Xaml.Media.LinearGradientBrush sourceGradient &&
                     resources[item.Key] is Microsoft.UI.Xaml.Media.LinearGradientBrush activeGradient)
                for (int i=0;i<activeGradient.GradientStops.Count && i<sourceGradient.GradientStops.Count;i++)
                    activeGradient.GradientStops[i].Color=highContrast?system.GetColorValue(role):sourceGradient.GradientStops[i].Color;
        }
        view.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
    }
}
