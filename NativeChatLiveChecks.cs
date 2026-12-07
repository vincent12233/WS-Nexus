using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    // Batch 1 of the message workbench: a sent text moves through clock, one tick, two ticks and blue
    // ticks, the contact types, answers, and the rail keeps the unread state straight.
    private async Task CheckChatLive(string docs)
    {
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        const string account="普通 A",peer="+12025550141",other="+12025550142";
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        async Task Wait(Func<bool> ok,string label){await AwaitCenterState(ok,label);checks.Add(label);}

        foreach(var phone in new[]{peer,other}){
            store.AllowPrivatePeer(account,phone);
            store.AcceptPrivateText(account,phone,"seed"+phone[^2..],"预置消息",false,now-90);
        }
        Check(store.Query("SELECT sql FROM sqlite_schema WHERE type='table' AND name='message'")[0][0] is {} create &&
            create.Contains("status") && create.Contains("provider_key"),"消息表包含送达状态与设备编号");
        Check(store.Query("SELECT name FROM sqlite_schema WHERE type='index' AND name='message_provider'").Length==1,"消息表按设备编号建立索引");

        // Delivery only moves forward, even when an older receipt arrives late.
        store.BeginOutgoingText(account,peer,"order1","状态顺序");
        store.AdvanceMessageStatus(account,peer,"order1",ChatStatus.Read);
        store.AdvanceMessageStatus(account,peer,"order1",ChatStatus.Delivered);
        Check(store.Query("SELECT status FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2",account,peer,"WS-CHAT/order1")[0][0]=="read",
            "迟到的送达回执不会降低已读状态");

        LocalChatChannel.Forced=true;LocalChatChannel.Speed=0.3;
        try{
            OpenPrivateInbox();
            var desk=Operations.MessageInbox;
            T Ui<T>(string name)=>(T)desk.FindName(name);
            var threads=Ui<ListView>("Threads");var timeline=Ui<ListView>("Timeline");
            var draft=Ui<TextBox>("Draft");var send=Ui<Button>("Send");var typing=Ui<TextBlock>("TypingState");
            IEnumerable<PrivateDesk.Bubble> Bubbles()=>timeline.Items.OfType<PrivateDesk.Bubble>();
            CrmStore.DeskThread Row(string phone)=>threads.Items.OfType<CrmStore.DeskThread>().Single(x=>x.Account==account && x.Phone==phone);

            desk.OpenPeer(account,peer);
            await Wait(()=>Ui<FrameworkElement>("ChatArea").Visibility==Visibility.Visible && Bubbles().Any(b=>b.Body=="预置消息"),"打开本地会话");
            draft.Text="测试发送状态";
            await Wait(()=>send.IsEnabled,"本地会话输入后可以发送");
            // The clock status lives only until the first device receipt, and the automation invoke may
            // land a frame later than the call. Slow the channel down for this step so a busy frame
            // cannot step over the clock; restore the fast cadence once it has been observed.
            LocalChatChannel.Speed=10;
            Invoke(send);
            await Wait(()=>Bubbles().Any(b=>b.Body=="测试发送状态" && b.Status==ChatStatus.Sending),"发送后立即出现带时钟的气泡");
            LocalChatChannel.Speed=0.3;
            await Wait(()=>Bubbles().Any(b=>b.Body=="测试发送状态" && b.Status==ChatStatus.Sent),"设备确认后变成已发送");
            // Leaving the conversation must not stop the incoming answer from reaching the rail.
            desk.OpenPeer(account,other);
            await Wait(()=>Row(peer).Unread>0,"对方回复后列表显示未读");
            // The window has to own the foreground before it may report the conversation as read.
            ClaimChatForeground();
            desk.OpenPeer(account,peer);
            var readWatch=System.Diagnostics.Stopwatch.StartNew();
            while(store.UnreadCounts().Any(u=>u.Account==account && u.Peer==peer && u.Count>0) && readWatch.Elapsed.TotalSeconds<8){
                if(!App.ChatWindowActive)ClaimChatForeground();
                await Task.Delay(50);
            }
            await Wait(()=>store.UnreadCounts().All(u=>!(u.Account==account && u.Peer==peer && u.Count>0)),"打开会话后未读清零");
            await Wait(()=>Bubbles().Any(b=>!b.Outgoing && b.Body!="预置消息" && b.Body.Length>0),"会话里出现对方的本地回复");
            await Wait(()=>Bubbles().Any(b=>b.Body=="测试发送状态" && b.Status==ChatStatus.Read),"对方阅读后气泡显示已读");

            // A failed bubble keeps the text and offers a retry that starts a new delivery cycle.
            store.BeginOutgoingText(account,peer,"retry1","需要重试的消息");
            store.AdvanceMessageStatus(account,peer,"retry1",ChatStatus.Failed);
            await Wait(()=>Bubbles().Any(b=>b.Body=="需要重试的消息" && b.CanRetry),"失败消息保留重试入口");
            var retry=Under<Button>(timeline).First(b=>b.Visibility==Visibility.Visible &&
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b)=="重新发送" &&
                b.DataContext is PrivateDesk.Bubble row && row.Body=="需要重试的消息");
            Invoke(retry);
            await Wait(()=>Bubbles().Any(b=>b.Body=="需要重试的消息" && b.Status==ChatStatus.Sent),"重试后重新发送成功");

            var empty=Ui<InfoBar>("SendNotice");
            Check(!empty.IsOpen,"本地送达后不残留发送失败提示");
            await SaveWindowImage(System.IO.Path.Combine(docs,"chat-live-state.png"));
        }
        finally{
            LocalChatChannel.Reset();
            PrivateDesk.OnlineOverride=null;PrivateDesk.SendOverride=null;
        }
        await File.WriteAllLinesAsync(System.IO.Path.Combine(docs,"chat-live.txt"),checks);
    }
}
