using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    // Batch 2 of the message workbench: quote, forward, star, delete, edit, reactions and multi-select
    // work through the same menu the user sees, and a revoke keeps a placeholder instead of losing the row.
    private async Task CheckChatActions(string docs)
    {
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        const string account="普通 A",peer="+12025550151";
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        async Task Wait(Func<bool> ok,string label){await AwaitCenterState(ok,label);checks.Add(label);}

        store.AllowPrivatePeer(account,peer);
        store.AcceptPrivateText(account,peer,"seed-in","请把报价发我",false,now-300);
        store.BeginOutgoingText(account,peer,"seed-out","好的，我整理一下");
        store.AdvanceMessageStatus(account,peer,"seed-out",ChatStatus.Sent);

        var create=store.Query("SELECT sql FROM sqlite_schema WHERE type='table' AND name='message'")[0][0];
        Check(create.Contains("reply_to") && create.Contains("deleted_at") && create.Contains("deleted_scope") &&
            create.Contains("edited_at") && create.Contains("starred") && create.Contains("forwarded"),"消息表包含引用、删除、编辑、星标与转发字段");
        Check(store.Query("SELECT name FROM sqlite_schema WHERE type='table' AND name='reaction'").Length==1,"表情回应按消息与作者保存");

        store.SetMessageReply(account,peer,"seed-out","seed-in");
        Check(store.PrivateTimeline(account,peer,50).Single(r=>r.Body=="好的，我整理一下").ReplyTo=="WS-CHAT/seed-in","发出的消息记录了引用目标");
        var previews=store.ReplyPreviews(account,peer,new[]{"seed-in"});
        Check(previews.TryGetValue("WS-CHAT/seed-in",out var preview) && preview.Author=="对方" && preview.Text=="请把报价发我","引用预览带作者与原文");

        store.SetMessageStar(account,peer,"seed-out",true);
        Check(store.PrivateTimeline(account,peer,50).Single(r=>r.Body=="好的，我整理一下").Starred,"星标保存到消息");
        store.SetMessageStar(account,peer,"seed-out",false);
        Check(!store.PrivateTimeline(account,peer,50).Single(r=>r.Body=="好的，我整理一下").Starred,"可以取消星标");

        Check(store.ToggleReaction(account,peer,"seed-out","👍"),"添加表情回应");
        var reacted=store.PrivateTimeline(account,peer,50).Single(r=>r.Body=="好的，我整理一下");
        Check(reacted.Reactions.Contains("👍") && reacted.MyReactions.Contains("👍"),"回应出现在消息与我的回应中");
        Check(!store.ToggleReaction(account,peer,"seed-out","👍"),"再次选择同一表情会移除回应");
        store.ToggleReaction(account,peer,"seed-out","😂");
        var swapped=store.PrivateTimeline(account,peer,50).Single(r=>r.Body=="好的，我整理一下");
        Check(!swapped.Reactions.Contains("👍") && swapped.Reactions.Contains("😂"),"同一个人只保留一个表情");

        store.EditMessage(account,peer,"seed-out","好的，报价已经整理好");
        var edited=store.PrivateTimeline(account,peer,50).Single(r=>r.Body=="好的，报价已经整理好");
        Check(edited.Edited,"编辑后留下已编辑标记");
        Check(edited.Reactions.Length==0,"编辑会清空旧回应");
        bool editRefused=false;
        try{store.EditMessage(account,peer,"seed-in","改对方的消息");}catch(InvalidOperationException){editRefused=true;}
        Check(editRefused,"不能编辑对方的消息");

        store.DeleteMessage(account,peer,"seed-out",false);
        Check(store.PrivateTimeline(account,peer,50).All(r=>r.Body!="好的，报价已经整理好"),"本机删除后消息不再显示");
        Check(store.Query("SELECT body FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2",account,peer,"WS-CHAT/seed-out")[0][0]=="好的，报价已经整理好",
            "本机删除只隐藏，不改动原始记录");

        bool revokeRefused=false;
        try{store.DeleteMessage(account,peer,"seed-in",true);}catch(InvalidOperationException){revokeRefused=true;}
        Check(revokeRefused,"只能撤回自己发送的消息");
        store.BeginOutgoingText(account,peer,"seed-out2","这条会撤回");
        store.AdvanceMessageStatus(account,peer,"seed-out2",ChatStatus.Sent);
        store.DeleteMessage(account,peer,"seed-out2",true);
        var revoked=store.PrivateTimeline(account,peer,50).Single(r=>r.Key=="WS-CHAT/seed-out2");
        Check(revoked.Deleted && revoked.DeletedScope=="所有设备","对所有设备删除保留记录与范围");

        // A second outgoing message carries the visible state into the interface.
        store.BeginOutgoingText(account,peer,"ui-out","引用回复示例");
        store.AdvanceMessageStatus(account,peer,"ui-out",ChatStatus.Sent);
        store.SetMessageReply(account,peer,"ui-out","seed-in");
        store.SetMessageStar(account,peer,"ui-out",true);
        store.EditMessage(account,peer,"ui-out","引用回复示例（已改）");
        store.ToggleReaction(account,peer,"ui-out","❤️");

        LocalChatChannel.Forced=true;LocalChatChannel.Speed=0.3;
        try{
            OpenPrivateInbox();
            var desk=Operations.MessageInbox;
            T Ui<T>(string name)=>(T)desk.FindName(name);
            var timeline=Ui<ListView>("Timeline");
            IEnumerable<PrivateDesk.Bubble> Bubbles()=>timeline.Items.OfType<PrivateDesk.Bubble>();
            desk.OpenPeer(account,peer);
            await Wait(()=>Bubbles().Any(b=>b.Body=="引用回复示例（已改）"),"打开含消息级状态的会话");

            var quoted=Bubbles().Single(b=>b.Body=="引用回复示例（已改）");
            Check(quoted.ReplyText=="请把报价发我" && quoted.Starred && quoted.Edited && quoted.Reactions.Contains("❤️"),
                "气泡带上引用、星标、已编辑与表情回应");
            await Wait(()=>Under<Border>(timeline).Any(x=>AutomationProperties.GetName(x)=="引用消息" && x.Visibility==Visibility.Visible),"界面显示引用块");
            await Wait(()=>Under<TextBlock>(timeline).Any(x=>x.Text=="已编辑" && x.Visibility==Visibility.Visible),"界面显示已编辑标记");
            await Wait(()=>Under<TextBlock>(timeline).Any(x=>x.Text.Contains("❤️") && x.Visibility==Visibility.Visible),"界面显示表情回应");
            await Wait(()=>Under<TextBlock>(timeline).Any(x=>x.Text=="你已删除这条消息" && x.Visibility==Visibility.Visible),"撤回消息显示占位文字");

            async Task<T> Popup<T>(Func<T,bool> match,string label) where T:FrameworkElement
            {
                for(int i=0;i<50;i++){
                    var found=VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<T>(p.Child)).FirstOrDefault(match);
                    if(found!=null)return found;
                    await Task.Delay(60);
                }
                throw new InvalidOperationException(label);
            }
            void Choose(MenuFlyoutItem item)
            {
                var peer=FrameworkElementAutomationPeer.CreatePeerForElement(item);
                if(peer?.GetPattern(PatternInterface.Invoke) is not IInvokeProvider action)throw new InvalidOperationException("菜单项不可执行："+item.Text);
                action.Invoke();
            }
            Button More(PrivateDesk.Bubble bubble)=>Under<Button>(timeline).First(b=>
                AutomationProperties.GetName(b)=="更多消息操作" && b.DataContext is PrivateDesk.Bubble row && row.Body==bubble.Body);

            // Reply starts from the real per-message menu and lands as a quote on the next send.
            Invoke(More(quoted));
            Choose(await Popup<MenuFlyoutItem>(x=>x.Text=="回复","消息菜单没有回复入口"));
            await Wait(()=>Ui<FrameworkElement>("ReplyBanner").Visibility==Visibility.Visible,"右键菜单可以开始回复");
            var draft=Ui<TextBox>("Draft");var send=Ui<Button>("Send");
            draft.Text="收到，我马上核对";
            await Wait(()=>send.IsEnabled,"回复时输入框可以发送");
            Invoke(send);
            await Wait(()=>Bubbles().Any(b=>b.Body=="收到，我马上核对" && b.ReplyText=="引用回复示例（已改）"),"发出的消息带上引用");
            Check(Ui<FrameworkElement>("ReplyBanner").Visibility==Visibility.Collapsed,"发送后收起回复条");

            // The same menu enters multi-select, and the toolbar reports and clears the selection.
            var sent=Bubbles().Single(b=>b.Body=="收到，我马上核对");
            Invoke(More(sent));
            Choose(await Popup<MenuFlyoutItem>(x=>x.Text=="选择消息","消息菜单没有多选入口"));
            var multiBar=Ui<FrameworkElement>("MultiBar");
            await Wait(()=>multiBar.Visibility==Visibility.Visible && timeline.SelectionMode==ListViewSelectionMode.Multiple,"进入多选后出现批量工具栏");
            timeline.SelectedItems.Add(sent);
            await Wait(()=>Ui<TextBlock>("MultiCount").Text.Contains("1"),"工具栏显示已选数量");
            Invoke(Under<Button>(multiBar).First(b=>AutomationProperties.GetName(b)=="退出多选"));
            await Wait(()=>multiBar.Visibility==Visibility.Collapsed && timeline.SelectionMode==ListViewSelectionMode.None,"退出多选恢复单条浏览");
            Check(Ui<FrameworkElement>("ReplyBanner").Visibility==Visibility.Collapsed,"退出多选不残留回复条");

            await SaveWindowImage(Path.Combine(docs,"chat-actions-state.png"));
        }
        finally{
            LocalChatChannel.Reset();
            PrivateDesk.OnlineOverride=null;PrivateDesk.SendOverride=null;
        }
        await File.WriteAllLinesAsync(Path.Combine(docs,"chat-actions.txt"),checks);
    }
}
