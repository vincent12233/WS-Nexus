using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckPrivateCategory(string docs)
    {
        const string shared="+12025550131",filed="+12025550132";
        var store=CrmStore.Current;
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach(string account in new[]{"普通 A","普通 B"}){
            store.AllowPrivatePeer(account,shared);
            store.AcceptPrivateText(account,shared,"shared","合成私聊",false,now);
        }
        store.AddCustomer(filed,"已建档");
        store.AllowPrivatePeer("普通 A",filed);
        store.AcceptPrivateText("普通 A",filed,"filed","已有主档",true,now);

        OpenPrivateInbox();
        var desk=Operations.MessageInbox;
        var filters=(GridView)desk.FindName("CategoryFilter");
        var threads=(ListView)desk.FindName("Threads");
        var option=filters.Items.Cast<PrivateDesk.ChatCategory>().Single(c=>c.Key=="未进群");
        filters.SelectedItem=option;
        await AwaitCenterState(()=>option.Count==2 && threads.Items.Count==2 &&
            threads.Items.Cast<CrmStore.DeskThread>().All(t=>t.Phone==shared) &&
            threads.Items.Cast<CrmStore.DeskThread>().Select(t=>t.Account).Distinct().Count()==2,"未建档的同号私聊分账号计数，排除已建档会话");
        var search=(TextBox)desk.FindName("Search");
        search.Text=filed;
        await AwaitCenterState(()=>option.Count==0 && threads.Items.Count==0,"搜索和分类交集");
        search.Text="";
        await AwaitCenterState(()=>option.Count==2,"清除搜索恢复数量");

        store.AddCustomer(shared,"刚建档");
        await AwaitCenterState(()=>filters.SelectedItem==option && threads.Items.Count==0 && option.Count==0,"建档后原筛选自动移除两个会话");
        filters.SelectedIndex=0;
        await AwaitCenterState(()=>threads.Items.Count==3 && threads.Items.Cast<CrmStore.DeskThread>().All(t=>t.CustomerId>0),"全部会话和档案关联保留");
        const string group="123456789@g.us",owner="专用 A",peer="+12025550133";
        store.ReceiveTargetDirectory(owner,"合成分类群",group,"合成目录");
        store.ChangeGroupExclusions(owner,[peer],true);
        var pin=new CrmStore.MemberScopePin(owner,group,"合成分类群");
        var person=new CrmStore.DeviceMember(peer[1..]+"@s.whatsapp.net",peer);
        var at=DateTimeOffset.FromUnixTimeSeconds(now);
        store.AllowPrivatePeer("普通 A",peer);
        store.AcceptPrivateText("普通 A",peer,"roster","白名单私聊",false,now);
        async Task ExpectGroup(string label,bool filedPeer=false)
        {
            var filter=filters.Items.Cast<PrivateDesk.ChatCategory>().Single(c=>c.Key==label);
            filters.SelectedItem=filter;
            await AwaitCenterState(()=>option.Count==(label=="未进群"?1:0) && filter.Count==1 &&
                threads.Items.Cast<CrmStore.DeskThread>().SingleOrDefault() is { } row &&
                row.Phone==peer && (row.CustomerId>0)==filedPeer && row.Categories.SequenceEqual(new[]{label}),
                "私聊分类与群关系一致："+label);
        }
        await ExpectGroup("未进群");
        store.ReceiveDeviceMember(pin,group,person,at,"join","进群");
        await ExpectGroup("在群");
        store.ReceiveDeviceMember(pin,group,person,at.AddSeconds(1),"leave","退群");
        await ExpectGroup("退群");
        store.ReceiveDeviceMember(pin,group,person,at.AddSeconds(2),"rejoin","进群");
        await ExpectGroup("在群");
        store.ReceiveDeviceMember(pin,group,person,at.AddSeconds(3),"remove","退群",removed:true);
        await ExpectGroup("移除");
        store.AddCustomer(peer,"补建主档");
        await ExpectGroup("移除",true);
        File.WriteAllText(Path.Combine(docs,"private-category.json"),JsonSerializer.Serialize(new {
            passed=true,beforeFiling=2,afterFiling=0,groupSequence=new[]{"未进群","在群","退群","在群","移除"},keptAfterFiling=true}));
    }

    private async Task CheckPrivateDesk(string docs)
    {
        const string a="普通 A",b="普通 B",phone="+12025550121";
        var store=CrmStore.Current;
        store.AllowPrivatePeer(a,phone);store.AllowPrivatePeer(b,phone);
        var t=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach(var owner in new[]{a,b}){
            store.EnableAccountHistory(owner);
            store.AcceptPrivateHistory(owner,[new(phone,"林澈",t)],[]);
        }
        store.AcceptPrivateText(a,phone,"shared","A 的测试收件",false,t);
        store.AcceptPrivateText(a,phone,"answer","A 的测试答复",true,t+1);
        store.AcceptPrivateText(b,phone,"shared","B 的测试收件",false,t,true);
        OpenCenterPage(CenterPage.Find("普通 WS","私聊记录"));
        Invoke((Button)Operations.FindName("PrivateEntry"));
        var desk=(PrivateDesk)Operations.FindName("LiveChats");
        var threads=(ListView)desk.FindName("Threads");
        var timeline=(ListView)desk.FindName("Timeline");
        var accounts=(ComboBox)desk.FindName("Accounts");
        var input=(TextBox)desk.FindName("Draft");
        var checks=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);checks.Add(name);}
        try{await AwaitCenterState(()=>desk.Visibility==Microsoft.UI.Xaml.Visibility.Visible && threads.Items.Count==2,"统一私聊入口");}
        catch(InvalidOperationException){
            string cache;try{cache=store.PrivateThreads(false).Length.ToString();}catch(Exception ex){cache=ex.GetType().Name;}
            throw new InvalidOperationException("统一私聊入口：desk="+desk.Visibility+" threads="+threads.Items.Count+
                " accounts="+accounts.Items.Count+" cache="+cache+" lane="+desk.InboxTitle);
        }
        var rail=threads.Items.Cast<CrmStore.DeskThread>().ToList();
        Check(rail.Single(x=>x.Account==a) is {Outgoing:true,Summary:"A 的测试答复",PreviewPrefix:"你："} &&
            rail.Single(x=>x.Account==b) is {NeedsReply:true,PreviewPrefix:""},
            "列表最后一条区分本人发送与客户来信");
        Check(store.UnreadCounts().Any(u=>u.Account==b && u.Peer==phone && u.Count==1),"新来信在列表显示未读数量");
        Check(threads.Items.Cast<CrmStore.DeskThread>().Single(x=>x.Account==b).Unread==1,"会话行绑定未读数字");
        Check(threads.Items.Cast<CrmStore.DeskThread>().Select(x=>x.Account).Distinct().Count()==2,"同号联系人分列 A、B 两条会话");
        await AwaitCenterState(()=>Under<TextBlock>(timeline).Any(x=>x.Text=="A 的测试答复"),"A 的聊天气泡实际绘制");
        await AwaitCenterState(()=>((TextBlock)desk.FindName("DialogueState")).Text.Contains("本机模型"),"未配置模型时说明自动补档条件");
        Check(timeline.Items.Cast<PrivateDesk.Bubble>().Select(x=>x.Alignment).SequenceEqual(new[]{HorizontalAlignment.Left,HorizontalAlignment.Right}),"收件和发件分别显示在左、右侧");
        input.Text="A 的草稿";
        // The window may have lost the foreground to the launching console; a background window must
        // not report a conversation as read, so the shared helper takes the foreground back.
        void OwnForeground()=>ClaimChatForeground();
        OwnForeground();
        threads.SelectedItem=threads.Items.Cast<CrmStore.DeskThread>().Single(x=>x.Account==b);
        await AwaitCenterState(()=>Under<TextBlock>(timeline).Any(x=>x.Text=="B 的测试收件"),"B 的聊天气泡实际绘制");
        Check(((CrmStore.AssistantAccount)accounts.SelectedItem).Key==b && timeline.Items.Count==1 && input.Text=="","点击会话同时切换发送账号、记录和草稿");
        var readWatch=System.Diagnostics.Stopwatch.StartNew();
        while(store.UnreadCounts().Any(u=>u.Account==b && u.Peer==phone) && readWatch.Elapsed.TotalSeconds<8){
            if(!App.ChatWindowActive)OwnForeground();
            await NextPaint();
        }
        try{await AwaitCenterState(()=>!store.UnreadCounts().Any(u=>u.Account==b && u.Peer==phone),"打开会话后清除该会话未读数量");}
        catch(InvalidOperationException){
            throw new InvalidOperationException("打开会话后清除该会话未读数量：unread="+
                string.Join(",",store.UnreadCounts().Select(u=>u.Account+"/"+u.Peer+"/"+u.Count))+
                " threads="+threads.Items.Count+" atEnd="+desk.IsReading(b,phone)+" list="+timeline.Items.Count+
                " view="+desk.ReadDebug);
        }
        Check(((Button)desk.FindName("DialogueProfile")).Visibility==Microsoft.UI.Xaml.Visibility.Visible,"客户资料提供 AI 分析对话补档入口");
        // 已采集但从未打开的会话也自动补档：结果进入现有补档审核，且不改变当前打开的会话。
        store.SavePreference("model","qa-sweep");
        int analyses=0;
        PrivateDesk.AnalysisOverride=(prompt,token)=>{
            Interlocked.Increment(ref analyses);
            var last=Regex.Matches(prompt,"#(\\d+) 客户 ").Cast<Match>().LastOrDefault();
            return Task.FromResult(last==null? "{\"建议\":[]}":
                "{\"建议\":[{\"id\":"+last.Groups[1].Value+",\"field\":\"城市\",\"value\":\"合成市\"}]}");
        };
        try{
            desk.StartDialogueSweep();
            await AwaitCenterState(()=>store.Query("""
                SELECT count(*) FROM suggestion s JOIN message m ON m.id=s.message_id
                WHERE m.account=$p0 AND m.phone=$p1 AND s.field='城市'
                """,a,phone)[0][0]!="0","已采集但未打开的会话自动生成补档建议");
        }
        finally{PrivateDesk.AnalysisOverride=null;}
        Check(((CrmStore.DeskThread)threads.SelectedItem).Account==b,"后台补档不改变当前打开的会话");
        Check(analyses==1,"后台补档对每个会话只分析一次");
        // 自动补档：客户明确回答且主档字段为空时直接写入；已有资料不被覆盖，冲突保留待核对。
        const string autoPhone="+12025550122";
        store.AllowPrivatePeer(a,autoPhone);
        store.AcceptPrivateText(a,autoPhone,"auto-q","你住在哪个城市？",true,t,true);
        store.AcceptPrivateText(a,autoPhone,"auto-a","我住杭州",false,t+1,true);
        long autoId=long.Parse(store.Query("SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND body='我住杭州'",a,autoPhone)[0][0]);
        int autoCustomer=store.AddCustomer(autoPhone,"自动补档客户");
        Check(store.AddDialogueSuggestions(a,autoPhone,
            "{\"建议\":[{\"id\":"+autoId+",\"field\":\"城市\",\"value\":\"杭州\"}]}")==1,"对话分析生成城市建议");
        Check(store.AutoApplyDialogue(a,autoPhone).Applied==1 && store.FindCustomer(autoCustomer)!.City=="杭州",
            "空字段的客户回答自动写入主档");
        Check(store.ReviewEvidence(true,a,autoPhone).Length==0,"自动写入后不再出现在人工审核队列");
        store.AcceptPrivateText(a,autoPhone,"auto-c","我其实住上海",false,t+2,true);
        long conflictId=long.Parse(store.Query("SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND body='我其实住上海'",a,autoPhone)[0][0]);
        store.AddDialogueSuggestions(a,autoPhone,
            "{\"建议\":[{\"id\":"+conflictId+",\"field\":\"城市\",\"value\":\"上海\"}]}");
        var held=store.AutoApplyDialogue(a,autoPhone);
        Check(held.Applied==0 && store.FindCustomer(autoCustomer)!.City=="杭州" && store.ReviewEvidence(true,a,autoPhone).Length==1,
            "与已有资料不一致的建议保留待核对，不覆盖人工值");
        accounts.SelectedItem=accounts.Items.Cast<CrmStore.AssistantAccount>().Single(x=>x.Key==a);
        await AwaitCenterState(()=>input.Text=="A 的草稿" && timeline.Items.Count==2,"返回 A 恢复 A 的记录和草稿");checks.Add("返回 A 恢复 A 的记录和草稿");
        Check(!((Button)desk.FindName("Send")).IsEnabled,"未连接的账号不能发送");
        var search=(TextBox)desk.FindName("Search");
        search.Text="没有这个联系人";await NextPaint();
        await AwaitCenterState(()=>threads.Items.Count==0,"搜索无结果");
        Check(threads.Items.Count==0 && ((Grid)desk.FindName("ChatArea")).Visibility==Microsoft.UI.Xaml.Visibility.Collapsed &&
              ((StackPanel)desk.FindName("Welcome")).Visibility==Microsoft.UI.Xaml.Visibility.Visible,"空列表显示可操作状态并收起输入区");
        search.Text=accounts.Items.Cast<CrmStore.AssistantAccount>().Single(x=>x.Key==a).Label;
        try{await AwaitCenterState(()=>threads.Items.Count==1 && timeline.Items.Count==2,"搜索可按账号恢复正确会话");}
        catch(InvalidOperationException){
            throw new InvalidOperationException($"搜索可按账号恢复正确会话：会话 {threads.Items.Count} 条（{string.Join("、",threads.Items.Cast<CrmStore.DeskThread>().Select(x=>x.Assistant+"/"+x.Account))}），记录 {timeline.Items.Count} 条");
        }
        checks.Add("搜索可按账号恢复正确会话");
        search.Text="";await NextPaint();
        var view=(ListView)desk.FindName("InboxView");
        view.SelectedIndex=1;
        Check(threads.Items.Count==1 && ((CrmStore.DeskThread)threads.Items[0]).Account==b,"待回复按同账号的最近来信筛选");
        view.SelectedIndex=2;
        Check(threads.Items.Count==1 && ((CrmStore.DeskThread)threads.Items[0]).Account==a,"草稿筛选只出现有草稿的账号会话");
        threads.SelectedIndex=0;
        var find=(Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)desk.FindName("FindToggle");
        var provider=(Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(find).GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle);
        provider.Toggle();
        var term=(TextBox)desk.FindName("FindTerm");term.Text="答复";
        Invoke((Button)desk.FindName("RunFind"));
        await AwaitCenterState(()=>timeline.Items.Count==1 && timeline.Items.Cast<PrivateDesk.Bubble>().Single().Body=="A 的测试答复","本地搜索返回实际消息");
        Check(input.Text=="A 的草稿","搜索历史保留草稿");
        term.Text="B 的测试收件";Invoke((Button)desk.FindName("RunFind"));
        await AwaitCenterState(()=>((TextBlock)desk.FindName("EmptyTimelineLabel")).Text.Contains("关键词"),"跨账号文字未进入结果");
        Check(timeline.Items.Count==0,"无匹配记录显示空状态");
        provider.Toggle();
        await AwaitCenterState(()=>timeline.Items.Count==2,"退出搜索回到完整会话");checks.Add("退出搜索回到完整会话");
        store.AddReplyPhrase(a,"稍后联系");
        var phrases=(Button)desk.FindName("Phrases");Invoke(phrases);
        var phraseMenu=(MenuFlyout)Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase.GetAttachedFlyout(phrases);
        await AwaitCenterState(()=>phraseMenu.IsOpen,"常用回复菜单");
        var insert=(MenuFlyoutItem)phraseMenu.Items[0];
        var invoke=(Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(insert).GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
        invoke.Invoke();
        await AwaitCenterState(()=>input.Text.Contains("稍后联系"),"短语进入当前草稿");
        Check(!((Button)desk.FindName("Send")).IsEnabled && timeline.Items.Count==2,"常用回复只写入草稿");
        view.SelectedIndex=0;
        await NextPaint();
        // 自动补档失败后同一会话仍可重试：失败释放去重键，重新打开会话会再发起一次分析。
        store.SavePreference("model","qa-missing-"+Guid.NewGuid().ToString("N"));
        var dialogue=(TextBlock)desk.FindName("DialogueState");
        threads.SelectedItem=threads.Items.Cast<CrmStore.DeskThread>().Single(x=>x.Account==b);
        await AwaitCenterState(()=>dialogue.Text.Contains("自动补档未完成"),"自动补档失败提示可重试");
        threads.SelectedItem=threads.Items.Cast<CrmStore.DeskThread>().Single(x=>x.Account==a && x.Phone==phone);
        await AwaitCenterState(()=>threads.SelectedItem is CrmStore.DeskThread {Account: var owner} && owner==a,"切换到另一账号");
        threads.SelectedItem=threads.Items.Cast<CrmStore.DeskThread>().Single(x=>x.Account==b);
        dialogue.Text="";
        await AwaitCenterState(()=>dialogue.Text.Contains("自动补档未完成"),"重新打开同一会话再次自动补档");
        Check(true,"同一会话失败后可再次分析并如实报告");
        await CaptureCenter(Path.Combine(docs,"私聊工作台.png"));
        File.WriteAllText(Path.Combine(docs,"private-desk.json"),JsonSerializer.Serialize(checks));
    }
}
