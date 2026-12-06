using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

internal static class DesktopUpdateDialog
{
    private static bool open,checking;
    private static Version? reminded;
    private static Window? updateWindow;
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]
    private static extern IntPtr SetOwner(IntPtr hwnd,int index,IntPtr owner);
    internal static void Watch(Window window)
    {
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        var life=new CancellationTokenSource();
        timer.Tick+=async (_,_)=>{
            timer.Interval=TimeSpan.FromHours(4);
            if(open || checking || !window.AppWindow.IsVisible || (!DesktopReleaseFeed.Connected && !DesktopReleaseFeed.HasMirror))return;
            checking=true;
            try{
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var release=await DesktopReleaseFeed.LatestAsync(timeout.Token);
                if(release.Version>DesktopReleaseFeed.Current && release.Version!=reminded && !open && window.AppWindow.IsVisible &&
                    window.Content?.XamlRoot is {} root && VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count==0){
                    await Show(root,release);
                }
            }catch(Exception e){System.Diagnostics.Trace.TraceInformation("Update check: {0}",e.GetType().Name);}
            finally{checking=false;}
        };
        window.Closed+=(_,_)=>{timer.Stop();life.Cancel();};
        timer.Start();
    }

    internal static async Task Show(XamlRoot root,DesktopRelease? offer=null)
    {
        if(open){updateWindow?.Activate();return;}
        open=true;
        try{await ShowCore(root,offer);}
        finally{open=false;updateWindow=null;}
    }
    private static async Task ShowCore(XamlRoot root,DesktopRelease? offer)
    {
        using var life=new CancellationTokenSource();
        var window=new Window{Title="WS Nexus · 软件更新"};
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heading=new TextBlock{Text="软件更新",FontSize=24,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
        var primary=new Button{Content="检查更新",Style=(Style)Application.Current.Resources["AccentButtonStyle"]};
        var close=new Button{Content="关闭"};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Right};
        actions.Children.Add(primary);actions.Children.Add(close);
        var panel=new StackPanel{Spacing=14,Padding=new Thickness(24)};
        var current=new TextBlock{Text="当前版本  "+DesktopReleaseFeed.Current};
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};
        var bar=new ProgressBar{Minimum=0,Maximum=100,Visibility=Visibility.Collapsed};
        var access=new PasswordBox{Header="仅限 WS-Nexus 仓库、Contents 只读的 GitHub 令牌",MaxLength=512};
        var save=new Button{Content="保存并检查"};
        var forget=new Button{Content="断开 GitHub 更新源",Visibility=DesktopReleaseFeed.Connected?Visibility.Visible:Visibility.Collapsed};
        var controls=new StackPanel{Spacing=8};controls.Children.Add(access);controls.Children.Add(save);controls.Children.Add(forget);
        var source=new Expander{Header="私有仓库访问设置",Content=controls,HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var element in new FrameworkElement[]{heading,current,status,bar,source,actions})panel.Children.Add(element);
        var surface=new ScrollViewer{Content=panel,RequestedTheme=(root.Content as FrameworkElement)?.ActualTheme??ElementTheme.Default};
        window.Content=surface;
        SetOwner(WinRT.Interop.WindowNative.GetWindowHandle(window),-8,App.WindowHandle);
        var native=window.AppWindow;
        native.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory,"Assets","WSNexus.ico"));
        var appWindow=Microsoft.UI.Windowing.AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(App.WindowHandle));
        var area=Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(appWindow.Id,Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        int width=Math.Min(area.Width,(int)(460*root.RasterizationScale)),height=Math.Min(area.Height,(int)(390*root.RasterizationScale));
        int left=Math.Clamp(appWindow.Position.X+(appWindow.Size.Width-width)/2,area.X,area.X+area.Width-width);
        int top=Math.Clamp(appWindow.Position.Y+(appWindow.Size.Height-height)/2,area.Y,area.Y+area.Height-height);
        native.MoveAndResize(new Windows.Graphics.RectInt32(left,top,width,height));
        updateWindow=window;
        bool busy=false,installing=false,installed=false,restart=false;
        DesktopRelease? available=null;
        void SetOffer(DesktopRelease release){
            available=release.Version>DesktopReleaseFeed.Current?release:null;
            var channel=release.LocalFile==null?"GitHub 私有发行版":"本机发行目录";
            status.Text=available==null?$"已是最新版本 · {channel}":$"可更新至 {release.Version} · {release.Size/1048576.0:F1} MiB · {channel}";
            heading.Text=available==null?"软件更新":"发现新版本";
            primary.Content=available==null?"重新检查":"下载并安装";
            close.Content=available==null?"关闭":"稍后";
        }
        async Task Check(){
            if(busy)return;
            busy=true;source.IsEnabled=false;primary.IsEnabled=false;available=null;
            status.Text="正在检查发行版本…";primary.Content="检查更新";
            try{
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                SetOffer(await DesktopReleaseFeed.LatestAsync(timeout.Token));
            }catch(OperationCanceledException){status.Text="检查已取消或超时。";}
            catch(Exception e){status.Text=e.Message;source.IsExpanded=!DesktopReleaseFeed.Connected && !DesktopReleaseFeed.HasMirror;}
            finally{busy=false;primary.IsEnabled=true;source.IsEnabled=true;}
        }
        save.Click+=async (_,_)=>{
            if(busy)return;
            try{
                if(string.IsNullOrWhiteSpace(access.Password)){status.Text="请输入此仓库的只读令牌。";return;}
                DesktopReleaseFeed.SetToken(access.Password.Trim());access.Password="";
                forget.Visibility=Visibility.Visible;source.IsExpanded=false;
                await Check();
            }catch(Exception e){status.Text=e.Message;}
        };
        forget.Click+=async (_,_)=>{
            if(busy)return;
            try{DesktopReleaseFeed.SetToken("");forget.Visibility=Visibility.Collapsed;await Check();}
            catch(Exception e){status.Text=e.Message;}
        };
        native.Closing+=(_,args)=>{if(installing)args.Cancel=true;};
        window.Closed+=(_,_)=>{life.Cancel();closed.TrySetResult();};
        close.Click+=(_,_)=>window.Close();
        primary.Click+=async (_,_)=>{
            if(installed){restart=true;window.Close();return;}
            if(busy)return;
            if(available==null){await Check();return;}
            busy=true;primary.IsEnabled=false;source.IsEnabled=false;
            var release=available;
            try{
                status.Text="正在获取并校验安装包…";bar.Visibility=Visibility.Visible;
                close.Content="取消下载";
                await DesktopReleaseFeed.InstallAsync(release,new Progress<int>(n=>bar.Value=n),life.Token,()=>{
                    installing=true;close.IsEnabled=false;status.Text="正在安装 "+release.Version+"…";
                });
                installed=true;available=release;
                status.Text="新版已安装。请保存正在编辑的内容，再重启使用。";
                primary.Content="重启使用新版";source.Visibility=Visibility.Collapsed;
            }catch(OperationCanceledException){status.Text="下载已取消。";}
            catch(Exception e){status.Text="更新未完成。"+e.Message;}
            finally{
                busy=false;installing=false;close.IsEnabled=true;primary.IsEnabled=true;source.IsEnabled=true;
                bar.Visibility=Visibility.Collapsed;close.Content=installed?"稍后重启":"关闭";
            }
        };
        window.Activate();
        if(offer!=null){SetOffer(offer);reminded=offer.Version;}
        else await Check();
        await closed.Task;
        if(restart && available!=null)((App)Application.Current).RestartUpdated(available.Version);
    }
}
