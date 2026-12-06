using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace WSNexus;

public sealed partial class AppShell
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetFocus();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hwnd,uint message,nuint key,nint flags);
    private async Task CheckDesktop(string docs)
    {
        var win=AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(App.WindowHandle));
        var display=DisplayArea.GetFromWindowId(win.Id,DisplayAreaFallback.Primary);
        var presenter=(OverlappedPresenter)win.Presenter;
        var access=new Windows.UI.ViewManagement.AccessibilitySettings();
        var ui=new Windows.UI.ViewManagement.UISettings();
        var results=new List<object>();var folder=Directory.CreateDirectory(Path.Combine(docs,"desktop")).FullName;
        async Task Paint(){UpdateLayout();await NextPaint();await NextPaint();}
        NavigateModule("群组监控");await GroupDesk.ContentReady;
        foreach(var size in new[]{new SizeInt32(1366,768),new SizeInt32(1920,1080),new SizeInt32(2560,1440),new SizeInt32(3840,2160),new SizeInt32(800,640)})
        {
            presenter.Restore(false);win.ResizeClient(size);await Paint();
            var actual=win.ClientSize;
            var realized=(ListView)GroupDesk.FindName("Rows");
            if(realized.ActualHeight<=0 || realized.ActualWidth<=0 || realized.Items.Count==0)throw new InvalidOperationException("成员名册未布局");
            var file=$"{size.Width}x{size.Height}.png";
            await SaveWindowImage(Path.Combine(folder,file));
            results.Add(new{requested=new[]{size.Width,size.Height},client=new[]{actual.Width,actual.Height},dip=new[]{ActualWidth,ActualHeight},scale=XamlRoot.RasterizationScale,display=new[]{display.OuterBounds.Width,display.OuterBounds.Height},memberList=new[]{realized.ActualWidth,realized.ActualHeight},file});
        }
        win.ResizeClient(new SizeInt32(300,250));await Paint();
        var minimum=win.Size;
        var minimumList=(ListView)GroupDesk.FindName("Rows");
        bool reachable=minimum.Width>=Math.Min(display.WorkArea.Width,(int)Math.Ceiling(612*XamlRoot.RasterizationScale)) &&
            minimum.Height>=Math.Min(display.WorkArea.Height,(int)Math.Ceiling(556*XamlRoot.RasterizationScale)) &&
            minimumList.ActualHeight>0 && minimumList.ActualWidth>0;
        await SaveWindowImage(Path.Combine(folder,"minimum.png"));
        if(!reachable)throw new InvalidOperationException("最小窗口无法操作成员名册");
        presenter.Maximize();await Paint();bool maximized=presenter.State==OverlappedPresenterState.Maximized;
        presenter.Restore(false);await Paint();bool restored=presenter.State==OverlappedPresenterState.Restored;
        win.ResizeClient(new SizeInt32(1366,768));await Paint();
        var fold=(Button)GroupDesk.FindName("RailToggle");Invoke(fold);await Paint();
        bool folded=((Border)GroupDesk.FindName("Rail")).Visibility==Visibility.Collapsed;
        Invoke(fold);await Paint();
        var search=(TextBox)GroupDesk.FindName("GroupSearch");search.Focus(FocusState.Keyboard);await Paint();
        var focus=ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot),search);
        var keyboard=GetFocus();GetWindowThreadProcessId(keyboard,out var owner);
        if(owner!=(uint)Environment.ProcessId)throw new InvalidOperationException("焦点不在隔离测试窗口");
        bool moved=PostMessageW(keyboard,0x100,9,0x000f0001) && PostMessageW(keyboard,0x101,9,unchecked((int)0xc00f0001));
        var timer=System.Diagnostics.Stopwatch.StartNew();
        while(ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot),search) && timer.Elapsed.TotalSeconds<3)await NextPaint();
        var next=FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        search.Text="SG-01";await Paint();bool english=((ListView)GroupDesk.FindName("Groups")).Items.Count==1;
        search.Text="周三";await Paint();bool chinese=((ListView)GroupDesk.FindName("Groups")).Items.Count==1;
        var peer=FrameworkElementAutomationPeer.CreatePeerForElement(search);
        var semantic=peer?.GetName();var shortcut=GlobalSearch.KeyboardAccelerators.Single();
        if(!(maximized&&restored&&folded&&focus&&moved&&next!=null&&!ReferenceEquals(next,search)&&english&&chinese&&semantic=="搜索群名或编号"&&shortcut.Key==Windows.System.VirtualKey.K))
            throw new InvalidOperationException($"窗口或键盘辅助功能失败 {maximized}/{restored}/{folded}/{focus}/{next}/{english}/{chinese}/{semantic}/{shortcut.Key}");
        File.WriteAllText(Path.Combine(docs,"desktop.json"),JsonSerializer.Serialize(new{results,minimumOuter=new[]{minimum.Width,minimum.Height},minimumReachable=reachable,maximized,restored,folded,focus,tabNext=next.GetType().Name,english,chinese,semantic,shortcut=shortcut.Key.ToString(),highContrast=access.HighContrast,animations=ui.AnimationsEnabled,environment=Environment.OSVersion.VersionString}));
    }
}
