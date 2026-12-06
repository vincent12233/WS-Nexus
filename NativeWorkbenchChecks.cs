using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

// Message workbench walk-through on synthetic data: two assistants share one contact, a send is left unconfirmed
// while the user moves to the other assistant, and the device echo later settles it without a resend.
public sealed partial class AppShell
{
    private async Task CheckWorkbench(string docs)
    {
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        async Task Wait(Func<bool> ok,string label){await AwaitCenterState(ok,label);checks.Add(label);}
        var (a,b,_)=SeedWorkbench(store);
        const string phone=WorkbenchShared;
        Func<string,string,string,Task> transport=(_,_,_)=>Task.CompletedTask;
        PrivateDesk.OnlineOverride=_=>true;
        PrivateDesk.SendOverride=(account,peer,body)=>transport(account,peer,body);
        try{
            NavigateModule("消息工作台");
            var desk=Operations.MessageInbox;
            T Ui<T>(string name)=>(T)desk.FindName(name);
            var threads=Ui<ListView>("Threads");var timeline=Ui<ListView>("Timeline");
            var draft=Ui<TextBox>("Draft");var send=Ui<Button>("Send");
            var notice=Ui<InfoBar>("SendNotice");var noticeAction=Ui<Button>("SendNoticeAction");
            var feedback=Ui<InfoBar>("Feedback");
            IEnumerable<CrmStore.DeskThread> Rows()=>threads.Items.OfType<CrmStore.DeskThread>();
            CrmStore.DeskThread Row(string account)=>Rows().Single(x=>x.Account==account && x.Phone==phone);
            bool Showing(string account)=>timeline.Items.Count>0 && timeline.Items.OfType<PrivateDesk.Bubble>().All(x=>x.Account==account && x.Phone==phone);

            desk.OpenPeer(a,phone);
            await Wait(()=>Showing(a) && timeline.Items.OfType<PrivateDesk.Bubble>().Any(x=>x.Body.StartsWith("Could we talk")),"打开 Ava 助理与顾宁的会话");
            Check(Ui<TextBlock>("OwnerLabel").Text=="Ava 助理" && Ui<TextBlock>("ComposerOwner").Text.StartsWith("Ava 助理 发送给 顾宁"),"聊天头部与输入区都标明发送账号");
            Check(!ReferenceEquals(AccountTone.For(a),AccountTone.For(b)),"两个助理使用不同的身份色");
            await Wait(()=>Under<TextBlock>(timeline).Any(t=>t.Text.Contains("主要是指数基金")),"已保存的译文显示在原文下方");

            // An unconfirmed send must stay with Ava's conversation while the user reads Ben's.
            const string firstReply="Wednesday at 3:30 works, I will call you then.";
            const string echo="0123456789ABCDEF0123456789ABCDEF";
            var gate=new TaskCompletionSource();
            transport=async(_,_,_)=>{await gate.Task;throw new SendUnconfirmedException(echo,new TimeoutException());};
            draft.Text=firstReply;
            await Wait(()=>send.IsEnabled,"已连接账号的草稿可发送");
            Invoke(send);
            await Wait(()=>Ui<TextBlock>("SendLabel").Text=="发送中…" && Ui<TextBlock>("ComposerState").Text.Contains("等待"),"发送中显示等待确认");
            threads.SelectedItem=Row(b);
            await Wait(()=>Showing(b) && draft.Text.StartsWith("清单已发送"),"切到 Ben 助理的同一联系人，显示 Ben 的记录和草稿");
            Check(Ui<TextBlock>("OwnerLabel").Text=="Ben 助理","切换后头部身份随会话改变");
            gate.SetResult();
            await Wait(()=>feedback.IsOpen && feedback.Message.Contains("Ava 助理 → 顾宁") && feedback.Message.Contains("未确认"),"离开原会话后仍提示是哪一个会话发送未确认");
            Check(!notice.IsOpen && draft.Text.StartsWith("清单已发送"),"Ben 的会话不显示 Ava 的发送问题，草稿不受影响");
            await Wait(()=>Row(a).SendWarning && !Row(b).SendWarning,"会话列表只在 Ava 的会话上标记待核对");

            threads.SelectedItem=Row(a);
            await Wait(()=>Showing(a) && notice.IsOpen && notice.Title=="发送结果未确认" && draft.Text==firstReply,"回到 Ava 的会话看到待核对提示和原草稿");

            // The device echo carries the id this client generated: the send is settled without resending.
            store.AcceptPrivateText(a,phone,echo,firstReply,true,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            await Wait(()=>!notice.IsOpen && draft.Text.Length==0 && !Row(a).SendWarning,"设备回传同一消息编号后自动核对，清除提示和草稿");
            Check(store.Query("SELECT count(*) FROM message WHERE account=$p0 AND phone=$p1 AND body=$p2",a,phone,firstReply)[0][0]=="1","核对后只有一条发件记录");
            Check(store.Query("SELECT count(*) FROM draft WHERE account=$p0 AND phone=$p1 AND body<>''",a,phone)[0][0]=="0","已核对的草稿从本地库清除");
            Check(store.Query("SELECT body FROM draft WHERE account=$p0 AND phone=$p1",b,phone).FirstOrDefault()?[0].StartsWith("清单已发送")==true,"Ben 的草稿仍在本地库");

            // A send the bridge refused before handing it to WhatsApp can be repeated from the notice.
            const string secondReply="See you on Wednesday.";
            int calls=0;
            transport=(account,peer,body)=>{
                if(++calls==1)throw new SendNotDeliveredException("连接已改变");
                store.AcceptPrivateText(account,peer,"RESENT0123456789ABCDEF0123456789",body,true,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                return Task.CompletedTask;
            };
            draft.Text=secondReply;
            await Wait(()=>send.IsEnabled,"新草稿可发送");
            Invoke(send);
            await Wait(()=>notice.IsOpen && notice.Title=="消息未发出" && Equals(noticeAction.Content,"重新发送") && draft.Text==secondReply,"确定未发出时保留草稿并提供重新发送");
            Invoke(noticeAction);
            await Wait(()=>calls==2 && !notice.IsOpen && draft.Text.Length==0,"从提示重新发送一次后清除提示");
            await Wait(()=>timeline.Items.OfType<PrivateDesk.Bubble>().Count(x=>x.Body==secondReply)==1,"重新发送只产生一条记录");

            // Category grid folds away and the choice is remembered for the workspace.
            var toggle=Ui<Button>("CategoryToggle");var grid=Ui<GridView>("CategoryFilter");
            Check(Ui<TextBlock>("CategoryToggleLabel").Text=="分类 · 不限 "+Rows().Count(),"分类按钮显示当前筛选与会话数");
            void Toggle()=>Invoke(toggle);
            bool wasOpen=grid.Visibility==Visibility.Visible;
            Toggle();
            await Wait(()=>(grid.Visibility==Visibility.Visible)!=wasOpen && store.Preference("inbox.categories.open","1")==(wasOpen?"0":"1"),"分类面板可收起并保存偏好");
            if(!wasOpen)Toggle();
            if(grid.Visibility!=Visibility.Visible)Toggle();
            await Wait(()=>grid.Visibility==Visibility.Visible,"分类面板可再次展开");

            var search=Ui<TextBox>("Search");
            search.Text="Ben";
            await Wait(()=>Rows().Any() && Rows().All(x=>x.Account==b),"按账号名称搜索只列出该账号的会话");
            search.Text="";
            await Wait(()=>Rows().Any(x=>x.Account==a) && Showing(a),"清除搜索后回到原会话");

            await NextPaint();
            await CaptureCenter(Path.Combine(docs,"消息工作台.png"));
            File.WriteAllText(Path.Combine(docs,"workbench.json"),JsonSerializer.Serialize(checks));
        }finally{
            PrivateDesk.SendOverride=null;PrivateDesk.OnlineOverride=null;
        }
    }
}
