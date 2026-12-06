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
        if(open)return;
        open=true;
        try{await ShowCore(root,offer);}
        finally{open=false;}
    }
    private static async Task ShowCore(XamlRoot root,DesktopRelease? offer)
    {
        using var life=new CancellationTokenSource();
        var dialog=new ContentDialog{XamlRoot=root,Title=offer==null?"软件更新":"发现新版本",CloseButtonText="关闭"};
        var panel=new StackPanel{Spacing=12,MinWidth=280};
        var current=new TextBlock{Text="当前版本  "+DesktopReleaseFeed.Current};
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};
        var bar=new ProgressBar{Minimum=0,Maximum=100,Visibility=Visibility.Collapsed};
        var access=new PasswordBox{Header="仅限 WS-Nexus 仓库、Contents 只读的 GitHub 令牌",MaxLength=512};
        var save=new Button{Content="保存并检查"};
        var forget=new Button{Content="断开 GitHub 更新源",Visibility=DesktopReleaseFeed.Connected?Visibility.Visible:Visibility.Collapsed};
        var controls=new StackPanel{Spacing=8};controls.Children.Add(access);controls.Children.Add(save);controls.Children.Add(forget);
        var source=new Expander{Header="私有仓库访问设置",Content=controls,HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var element in new FrameworkElement[]{current,status,bar,source})panel.Children.Add(element);
        dialog.Content=panel;
        bool busy=false,installing=false,installed=false,restart=false;
        DesktopRelease? available=null;
        void SetOffer(DesktopRelease release){
            available=release.Version>DesktopReleaseFeed.Current?release:null;
            var channel=release.LocalFile==null?"GitHub 私有发行版":"本机发行目录";
            status.Text=available==null?$"已是最新版本 · {channel}":$"可更新至 {release.Version} · {release.Size/1048576.0:F1} MiB · {channel}";
            dialog.Title=available==null?"软件更新":"发现新版本";
            dialog.PrimaryButtonText=available==null?"重新检查":"下载并安装";
            dialog.CloseButtonText=available==null?"关闭":"稍后";
        }
        async Task Check(){
            if(busy)return;
            busy=true;source.IsEnabled=false;dialog.IsPrimaryButtonEnabled=false;available=null;
            status.Text="正在检查发行版本…";dialog.PrimaryButtonText="检查更新";
            try{
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                SetOffer(await DesktopReleaseFeed.LatestAsync(timeout.Token));
            }catch(OperationCanceledException){status.Text="检查已取消或超时。";}
            catch(Exception e){status.Text=e.Message;source.IsExpanded=!DesktopReleaseFeed.Connected && !DesktopReleaseFeed.HasMirror;}
            finally{busy=false;dialog.IsPrimaryButtonEnabled=true;source.IsEnabled=true;}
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
        dialog.Opened+=async (_,_)=>{
            if(offer!=null){SetOffer(offer);reminded=offer.Version;}
            else await Check();
        };
        dialog.Closing+=(_,args)=>{if(installing)args.Cancel=true;else life.Cancel();};
        dialog.PrimaryButtonText="检查更新";
        dialog.PrimaryButtonClick+=async (_,args)=>{
            if(installed){restart=true;return;}
            args.Cancel=true;
            if(busy)return;
            if(available==null){await Check();return;}
            busy=true;dialog.IsPrimaryButtonEnabled=false;source.IsEnabled=false;
            var release=available;
            try{
                status.Text="正在获取并校验安装包…";bar.Visibility=Visibility.Visible;
                dialog.CloseButtonText="取消下载";
                await DesktopReleaseFeed.InstallAsync(release,new Progress<int>(n=>bar.Value=n),life.Token,()=>{
                    installing=true;dialog.CloseButtonText="";status.Text="正在安装 "+release.Version+"…";
                });
                installed=true;available=release;
                status.Text="新版已安装。请保存正在编辑的内容，再重启使用。";
                dialog.PrimaryButtonText="重启使用新版";source.Visibility=Visibility.Collapsed;
            }catch(OperationCanceledException){status.Text="下载已取消。";}
            catch(Exception e){status.Text="更新未完成。"+e.Message;}
            finally{
                busy=false;installing=false;dialog.IsPrimaryButtonEnabled=true;source.IsEnabled=true;
                bar.Visibility=Visibility.Collapsed;dialog.CloseButtonText=installed?"稍后重启":"关闭";
            }
        };
        await dialog.ShowAsync();
        if(restart && available!=null)((App)Application.Current).RestartUpdated(available.Version);
    }
}
