using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace WSNexus;

public sealed partial class PrivateDesk
{
    internal event Action<bool>? ChatAreaChanged;
    private double railSize=294,profileSize=284,composerSize=112;
    private bool showProfile=true,compactProfile;
    private const string LayoutPreference="inbox.layout.v1";

    private void ReadDeskLayout()
    {
        var saved=CrmStore.Current.Preference(LayoutPreference,"").Split(',');
        if(saved.Length==4 && int.TryParse(saved[0],out var r) && int.TryParse(saved[1],out var p) && int.TryParse(saved[2],out var c)){
            railSize=Math.Clamp(r,180,640);profileSize=Math.Clamp(p,212,540);composerSize=Math.Clamp(c,90,320);
            showProfile=saved[3]=="1";
        }
        ArrangeDesk();
    }

    private void SaveDeskLayout()
    {
        try{CrmStore.Current.SavePreference(LayoutPreference,FormattableString.Invariant($"{railSize:F0},{profileSize:F0},{composerSize:F0},{(showProfile?1:0)}"));}
        catch(Exception){Error("本次布局已应用，保存布局偏好失败。");}
    }

    private void ArrangeDesk()
    {
        if(ProfilePane==null || Shell.ActualWidth<=0)return;
        double width=Shell.ActualWidth;
        bool compact=width<860;
        bool shown=compact?compactProfile:showProfile;
        var inspector=shown && !compact?Math.Clamp(profileSize,212,Math.Max(212,Math.Min(540,width-600))):0;
        RailWidth.Width=new(Math.Clamp(railSize,Math.Min(155,width*.30),Math.Max(155,Math.Min(640,width-inspector-(compact?310:370)))));
        ProfileWidth.Width=new(inspector);
        ProfileGripWidth.Width=new(inspector>0?8:0);
        ProfileGrip.Visibility=inspector>0?Visibility.Visible:Visibility.Collapsed;
        Grid.SetColumn(ProfilePane,compact?0:4);Grid.SetColumnSpan(ProfilePane,compact?5:1);
        ProfilePane.HorizontalAlignment=compact?HorizontalAlignment.Right:HorizontalAlignment.Stretch;
        ProfilePane.Width=compact?Math.Min(profileSize,width):double.NaN;
        bool opening=shown && ProfilePane.Visibility!=Visibility.Visible;
        ProfilePane.Visibility=shown?Visibility.Visible:Visibility.Collapsed;
        ProfileToggle.IsChecked=shown;
        if(opening && active)RefreshProfile();
        ComposerHeight.Height=new(Math.Clamp(composerSize,90,Math.Max(90,Math.Min(320,Shell.ActualHeight*.42))));
    }

    private void ToggleProfile(object sender,RoutedEventArgs args)=>SetProfileVisible(ProfileToggle.IsChecked==true);
    private void CloseProfile(object sender,RoutedEventArgs args)=>SetProfileVisible(false);
    private void SetProfileVisible(bool visible)
    {
        if(Shell.ActualWidth<860)compactProfile=visible;else showProfile=visible;
        ArrangeDesk();SaveDeskLayout();
        if(!visible)profileGeneration++;
    }

    private void AdjustPane(object sender,double x,double y)
    {
        if(ReferenceEquals(sender,RailGrip))railSize=Math.Clamp(RailWidth.ActualWidth+x,180,640);
        else if(ReferenceEquals(sender,ProfileGrip))profileSize=Math.Clamp(ProfileWidth.ActualWidth-x,212,540);
        else composerSize=Math.Clamp(ComposerHeight.ActualHeight-y,90,320);
        ArrangeDesk();
    }
    private void ResizeDeskPane(object sender,DragDeltaEventArgs args)=>AdjustPane(sender,args.HorizontalChange,args.VerticalChange);
    private void FinishResize(object sender,DragCompletedEventArgs args)=>SaveDeskLayout();
    private void DividerKey(object sender,KeyRoutedEventArgs args)
    {
        int step=args.Key switch{VirtualKey.Left or VirtualKey.Up=>-12,VirtualKey.Right or VirtualKey.Down=>12,_=>0};
        if(step==0 || (ReferenceEquals(sender,ComposerGrip))!=(args.Key is VirtualKey.Up or VirtualKey.Down))return;
        AdjustPane(sender,step,step);SaveDeskLayout();args.Handled=true;
    }
}
