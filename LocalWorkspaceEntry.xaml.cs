using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class LocalWorkspaceEntry : UserControl
{
    private readonly Func<ThemeId?, Task> open;
    private ThemeId theme;
    private bool selectedByUser;
    private bool opening;

    internal LocalWorkspaceEntry(Func<ThemeId?, Task> open)
    {
        this.open = open;
        InitializeComponent();
        var initial = WorkspaceAppearance.Read();
        foreach (RadioButton option in Appearance.Children)
            if (Equals(option.Tag, initial.ToString())) option.IsChecked = true;
        selectedByUser = false;
    }

    private async void CheckDesktopUpdate(object sender,RoutedEventArgs args)=>await DesktopUpdateDialog.Show(XamlRoot);
    private void PickTheme(object sender, RoutedEventArgs args)
    {
        selectedByUser = true;
        theme = Enum.Parse<ThemeId>((string)((RadioButton)sender).Tag);
        WorkspaceAppearance.Apply(this, theme);
    }

    private async void OpenClicked(object sender, RoutedEventArgs args)
    {
        if (opening) return;
        opening = true;
        Problem.IsOpen = false;
        OpenWorkspace.IsEnabled = false;
        foreach (RadioButton option in Appearance.Children) option.IsEnabled = false;
        Opening.Visibility = Visibility.Visible;
        Progress.IsActive = true;
        try
        {
            await open(selectedByUser ? theme : null);
        }
        catch (Exception ex)
        {
            Problem.Message = ex.GetBaseException().Message;
            Problem.IsOpen = true;
        }
        finally
        {
            Progress.IsActive = false;
            Opening.Visibility = Visibility.Collapsed;
            OpenWorkspace.IsEnabled = true;
            foreach (RadioButton option in Appearance.Children) option.IsEnabled = true;
            opening = false;
        }
    }
}
