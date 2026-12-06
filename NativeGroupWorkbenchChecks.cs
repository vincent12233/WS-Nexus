using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

// Group workbench walk-through on synthetic data: a customer message keeps its saved translation under the
// original, a send is left unconfirmed while the user reads another group, and the stored echo settles it
// without resending. A refused send is repeated once from the notice.
public sealed partial class AppShell
{
    private async Task CheckGroupWorkbench(string docs)
    {
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        async Task Wait(Func<bool> ok,string label){await AwaitCenterState(ok,label);checks.Add(label);}
        const string seat=CrmStore.SupportInbox,first="120363000000000001@g.us",second="120363000000000002@g.us",member="2001@lid";
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        store.EnsureGroupInbox(seat);
        store.ReceiveGroupDirectory(seat,DateTimeOffset.UtcNow,[new(first,"新加坡投资群"),new(second,"马来西亚报名群")]);
        store.SetGroupWatch(seat,first,true);store.SetGroupWatch(seat,second,true);
        var watches=store.GroupWatches(seat);
        string Token(string group)=>watches.Single(r=>r[0]==group)[1];
        var token=Token(first);
        store.StoreGroupText(seat,first,token,"g1",member,"Where is the venue?",now-600,false,false);
        store.StoreGroupText(seat,second,Token(second),"g2",member,"报名什么时候截止？",now-600,false,false);
        store.SaveGroupTranslation(seat,first,"g1",member,"简体中文","本地模型","活动地点在哪里？","Where is the venue?");
        bool sent=false;
        GroupInboxDesk.OnlineOverride=true;
        GroupInboxDesk.SendOverride=(account,group,body)=>{
            if(sent)throw new SendNotDeliveredException("连接已改变");
            sent=true;
            var id="0123456789ABCDEF0123456789ABCDEF";
            store.StoreGroupText(account,group,token,id,member,body,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true,false);
            throw new SendUnconfirmedException(id,new TimeoutException());
        };
        try{
            NavigateModule("消息工作台");
            var desk=Operations.MessageInbox;
            var groups=(GroupInboxDesk)desk.FindName("GroupDesk");
            var messages=(ListView)groups.FindName("Messages");
            var rooms=(ListView)groups.FindName("Rooms");
            var draft=(TextBox)groups.FindName("Draft");
            var send=(Button)groups.FindName("Send");
            var notice=(InfoBar)groups.FindName("Feedback");
            IEnumerable<GroupInboxDesk.Line> Lines()=>messages.Items.OfType<GroupInboxDesk.Line>();

            desk.OpenPeer(seat,first);
            await Wait(()=>Lines().Any(x=>x.Text=="Where is the venue?"),"打开群聊会话");
            Check(Lines().Single(x=>x.Text=="Where is the venue?").Translation.Contains("活动地点"),"已保存的群译文随原消息读取");
            await Wait(()=>Under<TextBlock>(messages).Any(t=>t.Text.Contains("活动地点在哪里")),"群译文显示在原文下方");
            Check(((SolidColorBrush)((Border)groups.FindName("SeatDot")).Background).Color==AccountTone.For(seat).Color,"群聊输入区标明发送身份色");

            // The translation survives leaving the group and coming back.
            desk.OpenPeer(seat,second);
            await Wait(()=>Lines().Any(x=>x.Text=="报名什么时候截止？"),"切换到第二个群");
            desk.OpenPeer(seat,first);
            await Wait(()=>Under<TextBlock>(messages).Any(t=>t.Text.Contains("活动地点在哪里")),"返回后译文仍在原文下方");

            // An unconfirmed group send must stay with its group while the user reads another one.
            const string reply="周三下午三点在会场门口见。";
            draft.Text=reply;
            await Wait(()=>send.IsEnabled,"群草稿可发送");
            await Task.Delay(700);
            Check(store.GroupDraft(seat,first)==reply,"群草稿自动保存到本地库");
            Invoke(send);
            await Wait(()=>sent && notice.IsOpen && notice.Message.Contains("未确认"),"群发送未确认时给出提示");
            Check(store.GroupDraft(seat,first)==reply,"发送未确认时草稿已存入本地库");
            desk.OpenPeer(seat,second);
            await Wait(()=>Lines().Any(x=>x.Text=="报名什么时候截止？"),"发送未确认时切到另一个群");
            Check(store.GroupDraft(seat,first)==reply,"切到另一个群后原群草稿仍在本地库");
            Check(groups.RowWarning(first) && !groups.RowWarning(second),"会话行只在发送未确认的群上标记待核对");
            Check(!notice.IsOpen && draft.Text=="","另一个群不显示该群的发送问题");
            desk.OpenPeer(seat,first);
            try{await Wait(()=>notice.IsOpen && notice.Message.Contains("新加坡投资群") && draft.Text==reply,"回到原群看到待核对提示和原草稿");}
            catch(InvalidOperationException){
                var saved=store.Query("SELECT body FROM group_chat_draft WHERE account=$p0 AND group_id=$p1",seat,first).FirstOrDefault()?[0]??"无";
                throw new InvalidOperationException($"回到原群看到待核对提示和原草稿：提示 {notice.IsOpen} / {notice.Message}，草稿 {draft.Text.Length} 字，库内草稿 {saved.Length} 字「{saved}」，标记 {groups.RowWarning(first)}");
            }

            // The stored echo carries the id the client generated: settle it without resending.
            Invoke((Button)notice.ActionButton!);
            await Wait(()=>!notice.Message.Contains("未确认") && notice.Message.Contains("核对到") && draft.Text.Length==0 && !groups.RowWarning(first),"按群消息核对后清除提示和草稿");
            Check(store.Query("SELECT count(*) FROM inbox_group_text WHERE account=$p0 AND group_id=$p1 AND outgoing=1 AND body=$p2",seat,first,reply)[0][0]=="1","核对后只有一条群发件记录");

            // A send the bridge refused before handing it to WhatsApp can be repeated from the notice.
            const string retry="周四上午十点见。";
            int attempts=0;
            GroupInboxDesk.SendOverride=(account,group,body)=>{
                if(++attempts==1)throw new SendNotDeliveredException("连接已改变");
                const string id="RESENT0123456789ABCDEF0123456789";
                store.StoreGroupText(account,group,token,id,member,body,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true,false);
                return Task.FromResult(id);
            };
            draft.Text=retry;
            await Wait(()=>send.IsEnabled,"新群草稿可发送");
            Invoke(send);
            await Wait(()=>notice.IsOpen && notice.Message.Contains("未发出") && Equals(((Button)notice.ActionButton!).Content,"重新发送") && draft.Text==retry,"确定未发出时保留草稿并提供重新发送");
            Invoke((Button)notice.ActionButton!);
            await Wait(()=>!notice.Message.Contains("未发出") && draft.Text.Length==0 && !groups.RowWarning(first),"从提示重新发送一次后清除提示");
            Check(store.Query("SELECT count(*) FROM inbox_group_text WHERE account=$p0 AND group_id=$p1 AND outgoing=1 AND body=$p2",seat,first,retry)[0][0]=="1","重新发送只产生一条群发件记录");

            await NextPaint();
            await CaptureCenter(Path.Combine(docs,"群聊工作台.png"));
            File.WriteAllText(Path.Combine(docs,"group-workbench.json"),JsonSerializer.Serialize(checks));
        }finally{
            GroupInboxDesk.SendOverride=null;GroupInboxDesk.OnlineOverride=null;
        }
    }
}
