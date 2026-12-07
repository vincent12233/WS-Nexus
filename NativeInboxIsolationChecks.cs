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

public sealed partial class AppShell
{
    private async Task CheckInboxIsolation(string docs){
        if(CrmQaWorkspace.Root==null)throw new InvalidOperationException("需要隔离工作区");
        var store=CrmStore.Current;
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        const string assistant="普通 A",phone="+12025550124",group="220011135@g.us",member="1001@lid";
        var third=store.SaveAssistantName(null,"协作测试",true);
        var stamp=new string('a',64);var secondStamp=new string('b',64);
        Check(store.ClaimInboxIdentity(assistant,stamp) && store.ClaimInboxIdentity(assistant,stamp) &&
            !store.ClaimInboxIdentity(third,stamp) && store.ClaimInboxIdentity(third,secondStamp),"同一真实私聊登录身份不能在两个账号重复接收，原账号可重连");
        var owner=store.AddCustomer(phone,"合成客户");
        long now=DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds();
        foreach(var a in new[]{assistant,third}){
            store.AllowPrivatePeer(a,phone);
            store.AcceptPrivateText(a,phone,"same","城市："+(a==third?"南京":"苏州"),false,now,true);
            store.SaveDraft(a,phone,"草稿 "+a);
        }
        store.AcceptPrivateText(assistant,phone,"question","你今年几岁？",true,now+1);
        store.AcceptPrivateText(third,phone,"answer","32岁",false,now+2);
        Check(!store.ReviewEvidence(true,third,phone).Any(r=>r[1]=="年龄"),"另一账号的提问不能用于解释三方客户的回答");
        store.AcceptPrivateText(third,phone,"question","你今年几岁？",true,now+1);
        Check(store.ReviewEvidence(true,third,phone).Any(r=>r[1]=="年龄" && r[2]=="32" && r[9]=="你今年几岁？"),"同一三方会话的问答可生成补档建议");
        var suggest=store.ReviewEvidence(true,third,phone).Single(r=>r[1]=="城市");
        foreach(var accept in new[]{false,true}){
            bool denied=false;
            try{store.Review(long.Parse(suggest[0]),accept,account:assistant,phone:phone);}catch(InvalidOperationException){denied=true;}
            Check(denied,"拒绝跨账号"+(accept?"采纳":"驳回")+"同号码客户建议");
        }
        var seats=new[]{CrmStore.SupportInbox,CrmStore.VipInbox};
        int profilesBefore=int.Parse(store.Query("SELECT count(*) FROM customer")[0][0]);
        var tokens=new Dictionary<string,string>();
        foreach(string a in seats){
            store.EnsureGroupInbox(a);store.ReceiveGroupDirectory(a,DateTimeOffset.UtcNow,[new(group,"合成群")]);
            store.SetGroupWatch(a,group,true);tokens[a]=store.GroupWatches(a).Single()[1];
            Check(store.StoreGroupText(a,group,tokens[a],"same",member,"群消息 "+a,now,false,true),"群消息按专席入库 "+a);
            store.SaveGroupDraft(a,group,"草稿 "+a);
        }
        Check(int.Parse(store.Query("SELECT count(*) FROM customer")[0][0])==profilesBefore,"客服与 VIP 专席读群消息不新建客户档案");
        Check(store.ClaimInboxIdentity(seats[0],stamp) && !store.ClaimInboxIdentity(seats[1],stamp),"同一群聊登录身份不能重复绑定客服与 VIP");
        store.ReleaseInboxIdentity(seats[0]);
        Check(store.ClaimInboxIdentity(seats[1],stamp),"解除原关联后群聊身份可以重新绑定");
        Check(!store.StoreGroupText(seats[1],group,tokens[seats[0]],"bad",member,"错误来源",now,false),"同群编号不能跨专席复用接收授权");
        Check(store.UnreadCounts().Length==4,"四个收件箱未读独立");
        store.ReadThrough(assistant,phone,store.UnreadCounts().Single(r=>r.Account==assistant).Through);
        Check(store.UnreadCounts().Select(r=>r.Account).ToHashSet().SetEquals(new[]{third,seats[0],seats[1]}),"读助理会话只清助理账号未读");
        NavigateModule("消息工作台");
        var desk=Operations.MessageInbox;
        var lanes=(ListBox)desk.FindName("InboxMode");var timeline=(ListView)desk.FindName("Timeline");
        var groups=(GroupInboxDesk)desk.FindName("GroupDesk");
        var groupMessages=(ListView)groups.FindName("Messages");
        bool PrivateItems(string a)=>timeline.Items.Count>0 && timeline.Items.OfType<PrivateDesk.Bubble>().All(b=>b.Account==a && b.Phone==phone);
        foreach(string a in seats){
            desk.OpenPeer(a,group);
            await AwaitCenterState(()=>groupMessages.Items.Count==1 && groupMessages.Items[0].ToString()!.Contains("群消息 "+a),"打开独立群历史");
            Check(((TextBox)groups.FindName("Draft")).Text=="草稿 "+a && ((DropDownButton)desk.FindName("PrivateRecordsMenu")).Visibility==Visibility.Collapsed,"群草稿归属准确，群聊没有私聊记录入口 "+a);
        }
        foreach(var role in seats){
            var second=store.NewDeviceSeat(role);
            store.ReceiveGroupDirectory(second,DateTimeOffset.UtcNow,[new(group,"合成新号群")]);
            store.SetGroupWatch(second,group,true);
            store.StoreGroupText(second,group,store.GroupWatches(second).Single()[1],"same",member,"第二账号 "+second,now,false,true);
            store.SaveGroupDraft(second,group,"新草稿 "+second);
            desk.OpenPeer(role,group);desk.OpenPeer(second,group);
            await AwaitCenterState(()=>groupMessages.Items.Count==1 && groupMessages.Items[0].ToString()!.Contains("第二账号 "+second),"通知定位同角色第二账号");
            Check(((TextBox)groups.FindName("Draft")).Text=="新草稿 "+second && store.CurrentGroupSeat(role)==second,"同一群号换账号后显示对应消息与草稿 "+role);
            desk.OpenPeer(role,group);
        }
        desk.OpenPeer(assistant,phone);desk.OpenPeer(seats[0],group);desk.OpenPeer(third,phone);
        await AwaitCenterState(()=>lanes.SelectedIndex==3 && PrivateItems(third),"快速切换后显示三方账号的消息");
        Check(((TextBox)desk.FindName("Draft")).Text=="草稿 "+third && !timeline.Items.OfType<PrivateDesk.Bubble>().Any(b=>b.Body.Contains("苏州")),"同一联系人在助理与三方中的正文及草稿隔离");
        var toggle=(Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)desk.FindName("ProfileToggle");
        if(toggle.IsChecked!=true){
            var peer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(toggle);
            ((Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle)).Toggle();
        }
        Invoke((Button)desk.FindName("ReviewChatProfile"));
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Where(p=>p.Child!=null)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,"审核此会话的补档建议") && Under<Button>(d).Any(b=>Equals(b.Content,d.PrimaryButtonText)));
        await AwaitCenterState(()=>Dialog()!=null,"打开三方审核窗口");
        var dialog=Dialog()!;
        var picker=Under<ComboBox>(dialog).Single();picker.SelectedIndex=Enumerable.Range(0,picker.Items.Count).Single(i=>picker.Items[i].ToString()!.Contains("城市"));
        Check(Under<TextBlock>(dialog).Any(t=>t.Text.Contains("客户原文：城市：南京")) && !Under<TextBlock>(dialog).Any(t=>t.Text.Contains("苏州")),"审核窗口只展示三方原文");
        Invoke(Under<Button>(dialog).First(b=>Equals(b.Content,dialog.PrimaryButtonText)));
        await AwaitCenterState(()=>store.Query("SELECT city FROM customer WHERE id=$p0",owner)[0][0]=="南京","原生采纳后更新主档");
        Check(store.ReviewEvidence(true,assistant,phone).Any(r=>r[2]=="苏州"),"采纳三方建议保留助理账号待审核项");
        Operations.SelectConversationOnOpen(third,phone);
        OpenCenterPage(CenterPage.Find("普通 WS","私聊记录"));
        var accountPicker=(ComboBox)Operations.FindName("AccountPicker");
        Check(accountPicker.Items.Cast<string>().SequenceEqual(new[]{third}),"三方记录页只列三方账号");
        Operations.ShowPrivateDesk();
        Check(lanes.SelectedIndex==3,"从三方历史返回对应收件箱");
        var monitor=store.NewDeviceSeat("群组监控");
        store.SavePreference("ws.groups.scope/"+monitor,JsonSerializer.Serialize(new WsDeviceSession.GroupScope("all")));
        store.ReceiveMonitorDirectory(monitor,DateTimeOffset.UtcNow,[new(group,"新监控号的群")]);
        store.SetGroupWatch(monitor,group,true);
        store.ReceiveDeviceMember(new(monitor,group,"新监控号的群",store.GroupWatches(monitor).Single()[1]),group,
            new("1002@lid","+12025550193"),DateTimeOffset.UtcNow,"isolation","进群");
        Check(store.Query("SELECT 1 FROM customer WHERE phone=$p0","+12025550193").Length==1,"只有群组监控的成员事件新建客户档案");
        NavigateModule("群组监控");
        GroupDesk.SelectAccount(monitor);await GroupDesk.ContentReady;
        var monitorGroups=(ListView)GroupDesk.FindName("Groups");
        Check(monitorGroups.Items.OfType<GroupChoice>().Single().Title=="新监控号的群","群组监控切换账号显示新号目录");
        store.ReceiveMonitorDirectory(monitor,DateTimeOffset.UtcNow.AddSeconds(1),[]);
        await AwaitCenterState(()=>monitorGroups.Items.Count==0,"空目录会清空旧群");
        Check(monitorGroups.SelectedItem==null,"新号没有群时清空已选群");
        File.WriteAllText(Path.Combine(docs,"inbox-isolation.json"),JsonSerializer.Serialize(checks));
    }
}
