using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace WSNexus;

public sealed partial class GroupWorkspace
{
    private bool loginDialogOpen;
    private void UpdateWatchSummary(){
        WatchCount.Text=catalog.Any(r=>r.CanWatch)?$"已勾选 {catalog.Count(r=>r.Watching)} 个群":"";
    }
    private bool channelDialog;
    private async Task<string?> ChooseGroupChannel(GroupChoice row,bool enabling)
    {
        if(channelDialog)return null;
        channelDialog=true;
        var owner=Account;
        try{
            var field=new TextBox{Header="客户渠道（选填）",Text=row.Channel,MaxLength=96,PlaceholderText="输入渠道名称"};
            var saved=await WorkspaceForms.Form(this,row.Title,enabling?"保存并开启监控":"保存渠道",()=>{
                if(!active || Account!=owner)throw new InvalidOperationException("当前工作账号已改变。");
                if(!enabling)CrmStore.Current.SaveGroupChannel(owner,row.Id,field.Text);
            },field,new TextBlock{Text="新建主档时使用此渠道。已有客户保留原渠道。",TextWrapping=TextWrapping.Wrap});
            return saved?field.Text.Trim():null;
        }finally{channelDialog=false;}
    }
    private async void EditGroupChannel(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {DataContext:GroupChoice row} || !row.CanWatch || !active)return;
        string owner=Account;
        var channel=await ChooseGroupChannel(row,false);
        if(channel!=null && active && Account==owner)
            catalog.FirstOrDefault(r=>r.Id==row.Id)?.SetChannel(channel);
    }
    private async void ToggleWatch(object sender,RoutedEventArgs e){
        if(sender is not CheckBox {DataContext:GroupChoice row} box || !row.CanWatch || !HasMonitor || !active)return;
        var owner=Account;var device=WsDeviceSession.ForMonitor(owner);bool on=box.IsChecked==true;
        string? channel=null;
        if(on){
            box.IsChecked=row.Watching;
            channel=await ChooseGroupChannel(row,true);
            if(channel==null || !active || Account!=owner)return;
        }
        try{
            await device.ApplyWatch(row.Id,on,channel);
            if(active && Account==owner && catalog.FirstOrDefault(r=>r.Id==row.Id) is {} liveRow){
                if(channel!=null)liveRow.SetChannel(channel);
                liveRow.UpdateWatch(on,on?device.GroupWatchStatus(row.Id):"");UpdateWatchSummary();
                if(ReferenceEquals(box.DataContext,liveRow))box.IsChecked=on;
            }
        }
        catch(Exception ex){
            if(!active || Account!=owner || !ReferenceEquals(box.DataContext,row) || !catalog.Contains(row))return;
            bool saved=CrmStore.Current.GroupWatches(owner).Any(r=>r[0]==row.Id);
            row.SetChannel(CrmStore.Current.GroupChannels(Account).FirstOrDefault(r=>r[0]==row.Id)?[1]??"");
            row.UpdateWatch(saved,saved?"等待重连":"");box.IsChecked=saved;UpdateWatchSummary();
            Notice.Text="群监控设置 · "+ex.Message;
        }
    }
    private void UpdateLoginButton()
    {
        var session=WsDeviceSession.ForMonitor(Account);
        LoginDevice.Visibility=HasMonitor?Visibility.Visible:Visibility.Collapsed;
        SwitchMonitor.Visibility=DirectorySetup.Visibility=LoginDevice.Visibility;
        SyncNow.Visibility=LoginDevice.Visibility;
        SyncNow.IsEnabled=LoginDevice.Visibility==Visibility.Visible && session.State=="online" && session.TryDirectoryScope(out var scope) && scope.Mode!="off";
        bool legacy=HasMonitor && CrmStore.Current.Preference("ws.device.binding/"+Account,"")=="legacy/unverified";
        LoginDevice.IsEnabled=!legacy;
        LoginDevice.Content=legacy?"历史账号":session.State=="online"?"WS 已登录":"WS 登录";
        foreach(var row in catalog.Where(r=>r.Watching))row.UpdateWatch(true,session.GroupWatchStatus(row.Id));
        UpdateDirectorySource();
    }
    private void UpdateDirectorySource()
    {
        var device=WsDeviceSession.ForMonitor(Account);
        var live=HasMonitor;
        bool legacy=live && CrmStore.Current.Preference("ws.device.binding/"+Account,"")=="legacy/unverified";
        Origin.Text=legacy?"旧版监控记录 · 新号码请使用独立监控账号" : live && device.State=="online" ? "Baileys 已连接 · "+device.DirectoryStatus :
            live && device.State=="identity-conflict" ? "登录号码与原账号记录无法匹配，请点更换监控号。" :
            live && device.State=="reconnecting" ? "Baileys 正在重新连接" :
            live && Account==WsDeviceSession.Account && WebGroupSession.Current is {} web ? web.Status : live && device.DirectoryStatus.Length>0 ? "当前未连接 · "+device.DirectoryStatus : T(CrmStore.DemoMode?"Source":"Import");
        if(live && device.State=="online" && Group.Length==0 && catalog.Length==0 && GroupSearch.Text.Length==0)
            Notice.Text=device.DirectoryStatus;
    }
    private async void SyncDirectoryNow(object sender,RoutedEventArgs e){
        var owner=Account;
        try{await WsDeviceSession.ForMonitor(owner).RefreshGroups();}
        catch{if(active && Account==owner)Notice.Text="群目录连接中断，请先恢复专用账号登录。";}
    }
    private async void ConfigureDirectory(object sender,RoutedEventArgs e){
        if(loginDialogOpen || !HasMonitor)return;
        string owner=Account;
        loginDialogOpen=true;
        try{
            var session=WsDeviceSession.ForMonitor(Account);
            bool readable=session.TryDirectoryScope(out var scope);
            var mode=new ComboBox{Name="DirectoryMode",Header=owner+" 的群目录",HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemsSource=new[]{"自动识别已加入的群","只同步指定群","暂停同步"}};
            var title=new TextBox{Header="群名称",MaxLength=256,PlaceholderText="与手机上显示的群名一致"};
            var jid=new TextBox{Header="群编号（选填）",PlaceholderText="120363000000000000@g.us"};
            var singleHelp=new TextBlock{Text="只同步这个群的成员和进退群事件。填写群编号后按编号匹配，群名变更也不会跟错群。",TextWrapping=TextWrapping.Wrap};
            var single=new StackPanel{Spacing=8,Visibility=Visibility.Collapsed,Children={title,jid,singleHelp}};
            var help=new TextBlock{TextWrapping=TextWrapping.Wrap,Style=(Style)Application.Current.Resources["WorkspaceCaption"]};
            var error=new TextBlock{TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,
                Foreground=(Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["GlyphRedInk"]};
            var stack=new StackPanel{Spacing=10,MinWidth=340,Children={mode,single,help,error}};
            var dialog=new ContentDialog{Title="群同步设置",XamlRoot=XamlRoot,Content=stack,PrimaryButtonText="保存",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            WsDeviceSession.GroupScope Selected()=>mode.SelectedIndex switch{
                0=>new("all"),1=>new("single",title.Text.Trim(),jid.Text.Trim()),_=>new("off")};
            void ShowMode(){
                single.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
                help.Text=(readable?"":"原设置无法读取。")+(mode.SelectedIndex==1
                    ?"只读取指定群的成员与进退群事件，其余群不会进入同步队列。"
                    :"登录后自动获取当前号码的群目录。勾选群组后才开始同步成员与进退群事件。");
                error.Visibility=Visibility.Collapsed;
            }
            mode.SelectedIndex=scope.Mode=="single"?1:scope.Mode=="off"?2:0;
            if(scope.Mode=="single"){title.Text=scope.Title;jid.Text=scope.Jid;}
            ShowMode();
            mode.SelectionChanged+=(_,_)=>ShowMode();
            dialog.PrimaryButtonClick+=(_,args)=>{
                try{Selected().Validate();}
                catch(Exception ex){args.Cancel=true;error.Text=ex.Message;error.Visibility=Visibility.Visible;}
            };
            if(await dialog.ShowAsync()==ContentDialogResult.Primary && Account==owner){
                await session.ConfigureGroups(Selected());UpdateLoginButton();RefreshWhenReady();
                if(!session.HasSavedSession() && Selected().Mode!="off")Notice.Text="已保存范围。点击 WS 登录，连接后将自动同步。";
            }
        }catch(Exception ex){Notice.Text="群同步设置未完成 · "+ex.Message;}
        finally{loginDialogOpen=false;}
    }
    private async void SwitchMonitorClicked(object sender,RoutedEventArgs args){
        if(loginDialogOpen || !HasMonitor)return;
        try{
            var store=CrmStore.Current;
            string seat=store.BeginMonitorReplacement(Account);
            Accounts.ItemsSource=store.MonitorAccounts();Accounts.SelectedItem=seat;
            await ShowDeviceLogin();
        }catch(Exception ex){Notice.Text=ex.Message;}
    }
    private async void LoginDeviceClicked(object sender,RoutedEventArgs args)=>await ShowDeviceLogin();
    internal async Task ShowDeviceLogin()
    {
        if(loginDialogOpen || !HasMonitor)return;
        string owner=Account;
        loginDialogOpen=true;
        var session=WsDeviceSession.ForMonitor(Account);
        var picture=new Image{Width=272,Height=272,Visibility=Visibility.Collapsed};
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var guidance=new TextBlock{Text="在手机的 WhatsApp 打开「已关联设备 → 关联设备」，扫描这里的二维码。",TextWrapping=TextWrapping.Wrap};
        var content=new StackPanel{Spacing=12,MaxWidth=360};
        content.Children.Add(status);content.Children.Add(picture);content.Children.Add(guidance);
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=owner+" · WhatsApp 登录",Content=content,
            CloseButtonText="关闭",PrimaryButtonText="重新连接"};
        bool newPairing=!session.Busy && !session.HasSavedSession();
        int frame=0;
        async void Refresh()
        {
            int current=++frame;
            if(dialog.IsLoaded && (session.State=="monitor-moved" || (newPairing && session.State=="online"))){dialog.Hide();return;}
            var bytes=session.Image;
            picture.Source=null;picture.Visibility=Visibility.Collapsed;
            guidance.Visibility=session.State=="qr"?Visibility.Visible:Visibility.Collapsed;
            status.Text=session.State switch{
                "qr"=>"请用专用账号扫码。二维码过期后将自动更新。","online"=>"已登录 · 此设备会话已保存到本机",
                "revoked"=>"手机已解除关联。可重新连接并扫码。","session-error"=>"设备会话已被替换或失效，请检查手机的已关联设备。",
                "paired"=>"手机已确认，正在建立连接。","replaced"=>"设备连接已被替代，可重新连接。","reconnecting"=>"正在恢复设备连接…","runtime-missing"=>"本机缺少 Node.js 或登录组件。",
                "busy"=>"该工作区的专用账号已在另一个窗口连接。","offline"=>"WhatsApp 连接已断开。",
                "store-error"=>"本机无法打开此账号的加密会话。","restricted"=>"请选择已启用的监控账号。","identity-conflict"=>"当前登录身份与原账号记录无法匹配。请关闭并选择「更换监控号」。","identity-unknown"=>"暂未能确认登录号码，请重新连接。",
                "failed"=>"登录组件运行失败，请检查本机运行环境。",_=>"正在连接 WhatsApp…"};
            dialog.IsPrimaryButtonEnabled=!session.Busy &&
                session.State is "offline" or "replaced" or "revoked" or "session-error" or "failed" or "busy" or "store-error";
            if(bytes==null)return;
            try{
                using var source=new MemoryStream(bytes);
                using var stream=source.AsRandomAccessStream();
                var bitmap=new BitmapImage();await bitmap.SetSourceAsync(stream);
                if(current==frame && loginDialogOpen){picture.Source=bitmap;picture.Visibility=Visibility.Visible;}
            }catch(Exception){if(current==frame)status.Text="无法显示登录二维码。";}
        }
        dialog.PrimaryButtonClick+=(_,e)=>{e.Cancel=true;session.ConnectInbox();};
        session.Changed+=Refresh;
        try{session.ConnectInbox();Refresh();await dialog.ShowAsync();}
        finally{
            loginDialogOpen=false;++frame;session.Changed-=Refresh;picture.Source=null;
            if(newPairing && session.State is not ("online" or "monitor-moved") && !session.HasSavedSession())session.Stop();
            UpdateLoginButton();
        }
    }
}
