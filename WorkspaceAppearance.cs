using System;
using System.IO;
using Microsoft.UI.Xaml;

namespace WSNexus;

internal static class WorkspaceAppearance
{
    // The entry screen can read this small preference before opening the encrypted database.
    private static string PreferenceFile => Path.Combine(CrmStore.PreviewDataFolder ?? CrmStore.LocalFolder, "appearance.txt");

    internal static ThemeId Read()
    {
        try
        {
            if (File.Exists(PreferenceFile) && Enum.TryParse<ThemeId>(File.ReadAllText(PreferenceFile), out var theme) && Enum.IsDefined(theme))
                return theme;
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
        var approved = new ResourceDictionary { Source = new Uri($"ms-appx:///Themes/{theme}.xaml") };
        var resources = Application.Current.Resources;
        var system=new Windows.UI.ViewManagement.UISettings();
        foreach (var item in approved)
            if (item.Value is Microsoft.UI.Xaml.Media.SolidColorBrush source &&
                resources[item.Key] is Microsoft.UI.Xaml.Media.SolidColorBrush active)
                {
                    string key=item.Key.ToString()!;
                    var role=key.Contains("Surface")||key.Contains("Canvas")||key.Contains("Navigation")
                        ?Windows.UI.ViewManagement.UIColorType.Background:Windows.UI.ViewManagement.UIColorType.Foreground;
                    active.Color=highContrast?system.GetColorValue(role):source.Color;
                }
        view.RequestedTheme = theme == ThemeId.MidnightIntelligence ? ElementTheme.Dark : ElementTheme.Light;
    }
}
