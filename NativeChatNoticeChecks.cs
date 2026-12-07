using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Windows.AppNotifications;

namespace WSNexus;

public sealed partial class AppShell
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach,uint attachTo,bool on);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    private void ForceForeground(Window window)
    {
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        uint process;var foreground=GetForegroundWindow();
        uint owner=GetWindowThreadProcessId(foreground,out process),mine=GetCurrentThreadId();
        bool attached=owner!=mine && AttachThreadInput(mine,owner,true);
        try{
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            WorkspaceTray.Show(window);
        }finally{if(attached)AttachThreadInput(mine,owner,false);}
    }
    // Checks that assert foreground-only behaviour (read receipts) share one way back to the foreground.
    // Attaching to the current foreground thread makes Windows accept the switch from a check process.
    private static void ClaimChatForeground()
    {
        var hwnd=App.WindowHandle;
        if(hwnd==IntPtr.Zero)return;
        var foreground=GetForegroundWindow();
        uint process;uint owner=foreground==IntPtr.Zero?0:GetWindowThreadProcessId(foreground,out process),mine=GetCurrentThreadId();
        bool attached=owner!=0 && owner!=mine && AttachThreadInput(mine,owner,true);
        try{BringWindowToTop(hwnd);SetForegroundWindow(hwnd);}
        finally{if(attached)AttachThreadInput(mine,owner,false);}
    }
    private async Task CheckChatNotices(string docs)
    {
        var store=CrmStore.Current;
        if(CrmQaWorkspace.Root==null || store.UnreadCounts().Length!=0)
            throw new InvalidOperationException("需要空的隔离验收工作区。");
        const string phone="+12025550139",jid="12345678@g.us";
        string[] owners=["普通 A","普通 B",CrmStore.SupportInbox,CrmStore.VipInbox];
        var desk=Operations.MessageInbox;
        var proof=new List<string>();
        long at=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string Peer(string owner)=>CrmStore.IsGroupInbox(owner)?jid:phone;
        string? coldOwner=Environment.GetEnvironmentVariable("WSNEXUS_QA_COLD_CHAT");
        if(coldOwner!=null && !owners.Contains(coldOwner))throw new InvalidOperationException("未知验收会话");
        var seed=coldOwner==null?store:new CrmStore(CrmQaWorkspace.Data,false,false);
        void Receive(string owner,string key,bool live=true,bool outgoing=false){
            var writer=coldOwner!=null && owner!=coldOwner?seed:store;
            if(CrmStore.IsGroupInbox(owner)){
                string token=store.GroupWatches(owner).Single()[1];
                writer.StoreGroupText(owner,jid,token,key,"合成成员",owner+key,at,outgoing,live);
            }else writer.AcceptPrivateText(owner,phone,key,owner+key,outgoing,at,live);
        }
        void Require(bool ok,string label){if(!ok)throw new InvalidOperationException(label);proof.Add(label);}
        bool Badges(int p,int s,int v)=>InboxTotalBadge.Value==p+s+v &&
            ((InfoBadge)desk.FindName("PrivateUnread")).Value==p &&
            ((InfoBadge)desk.FindName("SupportUnread")).Value==s &&
            ((InfoBadge)desk.FindName("VipUnread")).Value==v;
        static Dictionary<string,string> Arguments(AppNotification n){
            var launch=XDocument.Parse(n.Payload).Root?.Attribute("launch")?.Value??"";
            return launch.Split(';',StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Split('=',2))
                .Where(p=>p.Length==2).ToDictionary(p=>Uri.UnescapeDataString(p[0]),p=>Uri.UnescapeDataString(p[1]));
        }
        async Task<AppNotification[]> Delivered()=> (await AppNotificationManager.Default.GetAllAsync())
            .Where(n=>n.Group==store.WorkspaceId && Arguments(n).GetValueOrDefault("kind")=="chat").ToArray();
        async Task<AppNotification[]> WaitCount(int expected){
            for(int i=0;i<80;i++){
                var rows=await Delivered();
                if(rows.Length==expected)return rows;
                await Task.Delay(100);
            }
            var all=await AppNotificationManager.Default.GetAllAsync();
            var scoped=all.Where(n=>n.Group==store.WorkspaceId).ToArray();
            throw new InvalidOperationException($"Windows 通知中心数量未达到 {expected} · 当前工作区 {scoped.Length} · {FeedNotice.Message}");
        }

        bool clickDesktop=Environment.GetEnvironmentVariable("WSNEXUS_QA_CLICK_CHAT")=="1";
        string sampleId=(Convert.ToUInt32(CrmQaWorkspace.Identity![..6],16)%90000+10000).ToString();
        string TestTitle(string owner)=>sampleId+" "+owner;
        foreach(string owner in owners){
            if(CrmStore.IsGroupInbox(owner)){
                store.EnsureGroupInbox(owner);
                store.ReceiveGroupDirectory(owner,DateTimeOffset.UtcNow,[new(jid,TestTitle(owner))]);
                store.SetGroupWatch(owner,jid,true);
            }else{
                store.SaveAssistantName(owner,"验收"+sampleId+owner[^1]);
                store.AllowPrivatePeer(owner,phone);
                store.EnableAccountHistory(owner);
                store.AcceptPrivateHistory(owner,[new(phone,TestTitle(owner),at)],[]);
            }
            Receive(owner,"历史",false);Receive(owner,"发件",true,true);
            Receive(owner,"未读");Receive(owner,"未读");
        }
        await AwaitCenterState(()=>Badges(2,1,1),"三个入口和总角标");
        Require(store.UnreadCounts().Length==4,"同号码及同群编号均按账号分开；历史、发件和重投不计入");
        if(coldOwner!=null){
            var notice=(await WaitCount(1)).Single();
            Require(Arguments(notice)["account"]==coldOwner,"冷启动提醒属于指定账号");
            File.WriteAllText(Path.Combine(docs,"cold-toast.txt"),XDocument.Parse(notice.Payload).Descendants("text").First().Value);
            return; // The fixture process exits; Windows must start the regular executable from its saved toast.
        }
        var delivered=await WaitCount(4);
        Require(delivered.Select(n=>n.Tag).Distinct().Count()==4,"Windows 收到四个独立会话通知");
        Require(!OpenWindowsNotice(new Dictionary<string,string>{{"workspace","other"},{"kind","chat"},{"account",owners[0]},{"record",phone}}),
            "其他工作区的通知被拒绝");
        int remaining=owners.Length;
        foreach(string owner in owners){
            var args=Arguments(delivered.Single(n=>Arguments(n).GetValueOrDefault("account")==owner));
            Require(args["record"]==Peer(owner),"系统通知保留账号与会话标识 · "+owner);
            if(clickDesktop){
                Receive(owner,"新的提醒");
                var deadline=DateTime.UtcNow.AddSeconds(8);
                AppNotification? replacement=null;
                do{
                    replacement=(await Delivered()).SingleOrDefault(n=>Arguments(n).GetValueOrDefault("account")==owner &&
                        XDocument.Parse(n.Payload).Descendants("text").Any(t=>t.Value.StartsWith("2 条未读",StringComparison.Ordinal)));
                    if(replacement==null)await Task.Delay(100);
                }while(replacement==null && DateTime.UtcNow<deadline);
                Require(replacement!=null,"同会话横幅更新为 2 条未读 · "+owner);
                var marker=Path.Combine(docs,$"click-chat-{owners.Length-remaining+1}.txt");
                File.WriteAllText(marker,XDocument.Parse(replacement!.Payload).Descendants("text").First().Value);
                for(int i=0;i<450 && !desk.IsReading(owner,Peer(owner));i++)await Task.Delay(100);
                Require(desk.IsReading(owner,Peer(owner)),"点击 Windows 桌面横幅后显示对应会话 · "+owner);
            }else{
                ForceForeground(titleWindow!);
                await Task.Delay(200);
                Require(ActivateWindowsNotice(titleWindow!,args),"通知路由恢复窗口并选中会话 · "+owner);
            }
            remaining--;
            // Windows may hand the foreground to another window between two notifications. A read
            // receipt only exists while the chat window owns it, so claim it back while waiting
            // instead of reporting a focus change as a product failure.
            var readWatch=System.Diagnostics.Stopwatch.StartNew();
            while(store.UnreadCounts().Any(r=>r.Account==owner) && readWatch.Elapsed.TotalSeconds<8){
                if(!App.ChatWindowActive)ClaimChatForeground();
                await Task.Delay(50);
            }
            try{await AwaitCenterState(()=>store.UnreadCounts().Length==remaining && !store.UnreadCounts().Any(r=>r.Account==owner),
                "当前会话已显示并销读 · "+owner);}
            catch(InvalidOperationException e){
                var sel=((ListView)desk.FindName("Threads")).SelectedItem as CrmStore.DeskThread;
                throw new InvalidOperationException($"{e.Message} · 前台 {App.ChatWindowActive} · 正在读 {desk.IsReading(owner,Peer(owner))} · 私聊选择 {sel?.Account} · 游标 {sel?.Through} · 库中未读 {string.Join(",",store.UnreadCounts().Select(r=>r.Account+"/"+r.Count))}",e);
            }
            await AwaitCenterState(()=>Badges(Math.Max(0,remaining-2),remaining>=2?1:0,remaining>=1?1:0),"角标刷新 · "+owner);
            await WaitCount(remaining);
            if(!desk.IsReading(owner,Peer(owner))){
                var state=((ListView)desk.FindName("Threads")).SelectedItem as CrmStore.DeskThread;
                throw new InvalidOperationException($"前台显示正确会话且对应系统通知已清理 · {owner} · 前台 {App.ChatWindowActive} · 句柄 {App.WindowHandle}/{GetForegroundWindow()} · 路由 {App.RoutingChatNotice} · 选择 {state?.Account}/{state?.Phone} · 置顶 {((ToggleButton)desk.FindName("PinsView")).IsChecked} · 查找 {((TextBox)desk.FindName("FindTerm")).Text}");
            }
            if(!CrmStore.IsGroupInbox(owner)){
                var accounts=(ComboBox)desk.FindName("Accounts");
                Require((accounts.SelectedItem as CrmStore.AssistantAccount)?.Key==owner,"通知定位到对应助理账号 · "+owner);
            }
            if(remaining==owners.Length-1){
                Require(ReturnNoticeOrigin.Visibility==Visibility.Visible,"通知打开会话后显示返回原位置");
                Require((ReturnNoticeOrigin.Content?.ToString()??"").StartsWith("返回 ",StringComparison.Ordinal),"返回入口标明来源页面");
                ReturnNoticeOriginClick(this,new RoutedEventArgs());
                await AwaitCenterState(()=>LocationText.Text.StartsWith("客户运营中心",StringComparison.Ordinal),"返回原位置恢复来源模块");
                Require(ReturnNoticeOrigin.Visibility==Visibility.Collapsed,"返回后收起原位置入口");
            }
        }
        File.WriteAllText(Path.Combine(docs,"chat-notice-results.json"),JsonSerializer.Serialize(proof));
    }
}
