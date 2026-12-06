using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private void BuildRail()
    {
        foreach(var destination in PrimaryNav.MenuItems.OfType<NavigationViewItem>())
        {
            var mark=new ModuleMark{Design=ModuleIcon.GetDesign(destination.Icon),Width=22,Height=22};
            var tile=mark.InTile(32);
            var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(tile);
            row.Children.Add(new TextBlock{Text=(string)destination.Content,FontSize=14,VerticalAlignment=VerticalAlignment.Center});
            var item=new ListViewItem{Content=row,Tag=destination};
            AutomationProperties.SetName(item,(string)destination.Content);
            ToolTipService.SetToolTip(item,destination.Content);
            RailList.Items.Add(item);
        }
    }

    private void LayoutRail(NavigationViewPaneDisplayMode mode)
    {
        var top=mode==NavigationViewPaneDisplayMode.Top;
        var compact=mode==NavigationViewPaneDisplayMode.LeftCompact;
        PrimaryNav.IsPaneVisible=top && !chatAreaOpen;
        SideRail.Visibility=top || chatAreaOpen?Visibility.Collapsed:Visibility.Visible;
        SideRail.Width=compact?58:192;
        RailTitle.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        string action=compact?"展开侧栏":"收起侧栏";
        AutomationProperties.SetName(RailToggle,action);
        ToolTipService.SetToolTip(RailToggle,action);
        ModuleIcon.SetDesign((PathIcon)RailToggle.Content,compact?"ToolExpand":"ToolCollapse");
        foreach(ListViewItem item in RailList.Items)
            ((StackPanel)item.Content).Children[1].Visibility=compact?Visibility.Collapsed:Visibility.Visible;
    }

    private void ToggleRail(object sender,RoutedEventArgs e)=>
        LayoutPicker.SelectedIndex=(int)(navigationLayout==NavigationLayout.Compact?NavigationLayout.Left:NavigationLayout.Compact);

    private void RailSelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(RailList.SelectedItem is ListViewItem {Tag:NavigationViewItem destination} && !ReferenceEquals(PrimaryNav.SelectedItem,destination))
            PrimaryNav.SelectedItem=destination;
    }

    private void RailClicked(object sender,ItemClickEventArgs e)
    {
        var entry=e.ClickedItem as ListViewItem ?? RailList.ContainerFromItem(e.ClickedItem) as ListViewItem;
        if(entry?.Tag is NavigationViewItem destination)InvokeDestination(destination);
    }
}
