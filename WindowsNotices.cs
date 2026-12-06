using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace WSNexus;

internal sealed class WindowsNotices : IDisposable
{
    private readonly AppNotificationManager manager=AppNotificationManager.Default;
    private bool registered;
    internal event Action<IDictionary<string,string>>? Opened;
    internal void Register()
    {
        manager.NotificationInvoked+=Invoked;
        try{manager.Register("WS Nexus",new Uri(System.IO.Path.Combine(AppContext.BaseDirectory,"Assets","NotificationLogo.png")));registered=true;}
        catch{manager.NotificationInvoked-=Invoked;throw;}
    }
    private void Invoked(AppNotificationManager sender,AppNotificationActivatedEventArgs args)=>Opened?.Invoke(new Dictionary<string,string>(args.Arguments));
    private static string ChatTag(string account,string peer)=>Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(account+"\0"+peer)))[..16];

    internal async Task RemoveReadChats(CrmStore store)
    {
        if(!registered)return;
        var delivered=await manager.GetAllAsync();
        if(!registered || delivered.Count==0)return;
        var unread=store.UnreadCounts().Select(c=>ChatTag(c.Account,c.Peer)).ToHashSet(StringComparer.Ordinal);
        foreach(var notice in delivered){
            if(!registered)return;
            if(notice.Group==store.RuntimeIdentity && notice.Tag is {Length:16} tag && tag.All(Uri.IsHexDigit) && !unread.Contains(tag))
                await manager.RemoveByIdAsync(notice.Id);
        }
    }

    internal uint Show(FeedAlert alert,int unread=0)
    {
        if(!registered)throw new InvalidOperationException("应用未能注册 Windows 通知。");
        if(manager.Setting!=AppNotificationSetting.Enabled)throw new InvalidOperationException("Windows 通知设置为 "+manager.Setting+"。");
        var store=CrmStore.Current;
        bool chat=alert.Kind=="chat";
        var builder=new AppNotificationBuilder().AddArgument("workspace",store.RuntimeIdentity)
            .AddArgument("qa",CrmQaWorkspace.Identity??(CrmStore.DemoMode?"session":"local"))
            .AddArgument("deviceMode",(chat || Array.IndexOf(Environment.GetCommandLineArgs(),"--ws-private")>=0)?"private":"group")
            .AddArgument("scope",CrmStore.DemoMode?"demo":CrmQaWorkspace.Root!=null?"device":"local")
            .AddArgument("kind",alert.Kind).AddArgument("account",alert.Account)
            .AddArgument("record",alert.Record).AddArgument("group",alert.Group)
            .AddText((CrmStore.DemoMode?"合成演示 · ":"")+(alert.Kind switch {"chat"=>alert.Label+" · 新消息","failure"=>"本地接收失败","speech"=>"群发言提醒","cross-join"=>"跨群重复进群",_=>"群组成员提醒"}))
            .AddText(chat?$"{unread} 条未读{(CrmStore.IsGroupInbox(alert.Account)?"群消息":"私聊消息")}，点击打开会话。":alert.Kind=="speech"?alert.Label:alert.Kind=="failure"?alert.Account+" · "+(alert.Label.Length>0?alert.Label:"接收目录")+"，点击查看失败原因。":alert.Account+" · "+alert.Label+"，点击查看成员提醒。");
        if(CrmStore.DemoMode)builder.SetDuration(AppNotificationDuration.Long);
        var notice=builder.BuildNotification();
        if(chat)notice.Tag=ChatTag(alert.Account,alert.Record);
        notice.Group=store.RuntimeIdentity;
        notice.Expiration=DateTimeOffset.Now.AddDays(1);
        manager.Show(notice);
        return notice.Id;
    }
    public void Dispose()
    {
        if(!registered)return;
        manager.NotificationInvoked-=Invoked;
        manager.Unregister();registered=false;
    }
}

public sealed partial class AppShell
{
    private string? windowsNoticeError;
    internal void ConnectWindowsNotices(WindowsNotices notices,Window window,bool register)
    {
        var queue=DispatcherQueue;
        notices.Opened+=args=>queue.TryEnqueue(()=>ActivateWindowsNotice(window,args));
        if(register){
            try{notices.Register();}
            catch(Exception error){windowsNoticeError=error.GetBaseException().Message;}
        }
        var store=CrmStore.Current;
        var taskbar=new UnreadTaskbar();
        var pending=new HashSet<(string Account,string Peer)>();
        var updateTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        bool closed=false,cleanupRunning=false,cleanupRequested=false;
        async void QueueCleanup(){
            cleanupRequested=true;
            if(cleanupRunning)return;
            cleanupRunning=true;
            try{
                while(!closed && cleanupRequested){
                    cleanupRequested=false;
                    await notices.RemoveReadChats(store);
                }
            }catch(Exception error){
                if(!closed){FeedNotice.Message="通知中心尚未更新 · "+error.GetBaseException().Message;FeedNotice.ShowBriefly();}
            }finally{cleanupRunning=false;}
        }
        updateTimer.Tick+=(_,_)=>{
                updateTimer.Stop();
                var arrivals=pending.ToArray();pending.Clear();
                try{
                    var counts=store.UnreadCounts();
                    int total=counts.Sum(c=>c.Count);
                    InboxTotalBadge.Value=total;
                    InboxTotalBadge.Visibility=total>0?Visibility.Visible:Visibility.Collapsed;
                    taskbar.Show(total);
                    var inbox=Operations.MessageInbox;
                    inbox.UpdateUnread(counts);
                    var byPeer=counts.ToDictionary(c=>(c.Account,c.Peer));
                    foreach(var (account,peer) in arrivals){
                        if(inbox.IsReading(account,peer) || !byPeer.TryGetValue((account,peer),out var count))continue;
                        string label=CrmStore.IsGroupInbox(account)?(CrmStore.VipSeat(account)?"VIP 群聊":"客服群聊"):
                            store.AssistantAccounts().FirstOrDefault(a=>a.Key==account)?.Label??account;
                        if(windowsNoticeError!=null)throw new InvalidOperationException(windowsNoticeError);
                        if(notices.Show(new("chat",account,peer,"",label+" · "+store.InboxPeerLabel(account,peer)),count.Count)==0)throw new InvalidOperationException("Windows 未接收提醒。");
                    }
                }catch(Exception error){
                    FeedNotice.Message="消息提醒未更新 · "+error.GetBaseException().Message;FeedNotice.ShowBriefly();
                }
        };
        void UpdateUnread(string account,string peer,bool incoming){
            DispatcherQueue.TryEnqueue(()=>{
                if(closed)return;
                if(incoming)pending.Add((account,peer));
                else if(peer.Length>0)QueueCleanup();
                if(!updateTimer.IsEnabled)updateTimer.Start();
            });
        }
        void SpeechArrived(string account,string group,long seq)=>queue.TryEnqueue(()=>{
            if(closed)return;
            try{
                if(store.SpeechAlert(account,group,seq) is not {} alert)return;
                if(windowsNoticeError!=null)throw new InvalidOperationException(windowsNoticeError);
                if(notices.Show(alert)==0)throw new InvalidOperationException("Windows 未接收提醒。");
            }catch(Exception error){FeedNotice.Message="群发言横幅未显示 · "+error.GetBaseException().Message;FeedNotice.ShowBriefly();}
        });
        store.GroupSpeechReceived+=SpeechArrived;
        store.UnreadChanged+=UpdateUnread;
        window.Activated+=(_,args)=>{
            if(args.WindowActivationState!=WindowActivationState.Deactivated)
                DispatcherQueue.TryEnqueue(()=>{if(!closed){Operations.MessageInbox.ReadVisible();UpdateUnread("","",false);}});
        };
        window.Closed+=(_,_)=>{closed=true;updateTimer.Stop();store.UnreadChanged-=UpdateUnread;store.GroupSpeechReceived-=SpeechArrived;taskbar.Dispose();};
        UpdateUnread("","",false);
        QueueCleanup();
        feed.DesktopAlert+=alert=>{
            try{
                if(windowsNoticeError!=null)throw new InvalidOperationException(windowsNoticeError);
                if(notices.Show(alert)==0)throw new InvalidOperationException("Windows 未接收该通知。");
            }
            catch(Exception error){
                FeedNotice.Message+="\n系统横幅不可用 · "+error.GetBaseException().Message;
                FeedNotice.ShowBriefly();
            }
        };
    }

    internal bool ActivateWindowsNotice(Window window,IDictionary<string,string> args,bool rememberOrigin=true)
    {
        if(!OpenWindowsNotice(args,rememberOrigin))return false;
        WorkspaceTray.Show(window);
        Operations.MessageInbox.ReadVisible();
        return true;
    }

    internal bool OpenWindowsNotice(IDictionary<string,string> args,bool rememberOrigin=true)
    {
        if(!args.TryGetValue("workspace",out var workspace) || workspace!=CrmStore.Current.RuntimeIdentity ||
            !args.TryGetValue("kind",out var kind))return false;
        if(kind=="chat" && args.TryGetValue("account",out var chatAccount) && args.TryGetValue("record",out var peer)){
            if(!CrmStore.Current.CanOpenInboxPeer(chatAccount,peer))return false;
            if(chatExcursion!=null)EndDirectoryChat();
            if(rememberOrigin)CaptureNoticeOrigin();
            App.RoutingChatNotice=true;
            openingNoticeChat=true;
            try{
                OpenPrivateInbox();
                Operations.MessageInbox.OpenPeer(chatAccount,peer);
            }finally{openingNoticeChat=false;App.RoutingChatNotice=false;}
            ShowNoticeOrigin();
            Operations.MessageInbox.ReadVisible();
            return true;
        }
        if(kind=="speech" && args.TryGetValue("account",out var speakerAccount) && args.TryGetValue("group",out var speakerGroup) &&
            args.TryGetValue("record",out var speechId) && long.TryParse(speechId,out var seq) &&
            CrmStore.Current.SpeechAlert(speakerAccount,speakerGroup,seq)!=null){
            NavigateModule("群组监控");_=GroupDesk.OpenSpeech(speakerAccount,speakerGroup,seq);return true;
        }
        if(kind=="failure" && args.TryGetValue("account",out var account) && CrmStore.Current.HasManagedAccount(account)){
            Operations.OpenAccountSection(account,"接收失败");
            if(args.TryGetValue("record",out var id))Operations.FocusNotificationRecord(id);
            return true;
        }
        if(kind=="cross-join" && args.TryGetValue("account",out var ownerAccount) && args.TryGetValue("group",out var joinedGroup) && args.TryGetValue("record",out var join))
            return Operations.OpenCrossJoin(ownerAccount,joinedGroup,join);
        if(kind=="groups"){
            if(args.TryGetValue("group",out var group) && args.TryGetValue("account",out var owner) && args.TryGetValue("record",out var key))
                return Operations.OpenGroupNotification(owner,group,key);
            Operations.OpenPendingNotices();return true;
        }
        return false;
    }
}
