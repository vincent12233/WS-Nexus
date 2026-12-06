using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckChatWorkbench(string docs)
    {
        const string a="普通 A",b="普通 B",phone="+12025550175",second="+12025550176";
        var store=CrmStore.Current;
        var now=DateTimeOffset.UtcNow;
        store.AddCustomer(phone,"合成联系人");store.AddCustomer(second,"其他客户");
        int Customer(string number)=>int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",number).Single()[0]);
        var customer=Customer(phone);
        store.AddTask(Customer(second),"其他客户的事项",now.Date);
        store.ReceiveMessages([
            new(a,"shared-id",phone,"城市：合成城；职业：设计师","收件",now.AddMinutes(-3)),
            new(a,"reply",phone,"下周再确认","发件",now),
            new(b,"shared-id",phone,"年龄：31","收件",now)]);
        store.SaveDraft(b,phone,"B 私聊草稿");
        var checks=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks.Add(label);}
        T UI<T>(string name) where T:Microsoft.UI.Xaml.FrameworkElement=>(T)Operations.FindName(name);
        var rows=UI<ListView>("Items");
        var metrics=UI<TextBlock>("ChatMetrics");
        var review=UI<Button>("ReviewChat");
        var draft=UI<TextBox>("ReplyDraft");
        var origin=store.Query("SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id='shared-id'",a,phone).Single()[0];
        bool AtSource()=>Operations.ActiveTab=="私聊记录" && Equals(UI<ComboBox>("AccountPicker").SelectedItem,a) &&
            (rows.SelectedItem as ActivityItem)?.Key==origin;
        async Task Click(string label)
        {
            var cmd=UI<CommandBar>("Commands").PrimaryCommands.OfType<AppBarButton>().Single(c=>c.Label==label);
            ((IInvokeProvider)new AppBarButtonAutomationPeer(cmd).GetPattern(PatternInterface.Invoke)).Invoke();
            await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,label);
        }
        OpenCenterPage(CenterPage.Find("普通 WS","私聊记录"));Operations.OpenConversation(a,phone);
        rows.SelectedItem=rows.Items.OfType<ActivityItem>().Single(r=>r.Key==origin);
        draft.Text="A 私聊草稿";await Operations.InsightsReady;
        Check(metrics.Text.Contains("收件 1 · 发件 1") && metrics.Text.Contains("职业") && !metrics.Text.Contains("年龄") &&
            Equals(review.Content,"补档审核 · 待审 2"),"本地分析仅统计当前账号与号码的消息和字段");
        await CaptureCenter(Path.Combine(docs,"私聊分析与客户操作.png"));
        review.StartBringIntoView();
        Check(review.Focus(Microsoft.UI.Xaml.FocusState.Keyboard) && review.AccessKey=="R","原生审核入口可获键盘焦点");
        await NextPaint();
        var keyboard=GetFocus();GetWindowThreadProcessId(keyboard,out var pid);
        if(pid!=(uint)Environment.ProcessId || !PostMessageW(keyboard,0x100,13,0x001c0001) ||
            !PostMessageW(keyboard,0x101,13,unchecked((int)0xc01c0001)))throw new InvalidOperationException("无法向审核入口投递回车");
        await AwaitCenterState(()=>Operations.ActiveTab=="待审核","键盘打开该会话审核");
        Check(rows.Items.Count==2 && rows.Items.OfType<ActivityItem>().All(r=>r.Detail.Contains(a) && r.Detail.Contains("城市：合成城")),"两条建议可核对同一来源私聊");
        var field=rows.Items.OfType<ActivityItem>().Single(r=>r.Title.StartsWith("职业"));rows.SelectedItem=field;
        await Click("打开客户主档");
        Check(Customers.DetailCustomerId==customer && Equals(ReturnToGroup.Content,"返回补档审核"),"审核可打开对应主档");
        Invoke(ReturnToGroup);await NextPaint();
        Check(Operations.ActiveTab=="待审核" && (rows.SelectedItem as ActivityItem)?.Key==field.Key,"返回后保留审核建议");
        await Click("采纳并补档");
        Check(store.Query("SELECT profession FROM customer WHERE id=$p0",customer).Single()[0]=="设计师" &&
            store.ReviewEvidence(true,b,phone).Length==1,"审核后补入空字段，同号码另一账号的建议保持待审");
        await Click("返回此会话");await Operations.InsightsReady;
        Check(AtSource() && draft.Text=="A 私聊草稿" && Equals(review.Content,"补档审核 · 待审 1"),"审核后返回原账号原消息并刷新计数");
        Invoke(UI<Button>("ChatProfile"));await AwaitCenterState(()=>Customers.DetailCustomerId==customer &&
            Equals(ReturnToGroup.Content,"返回来源私聊"),"从私聊打开客户档案");
        Invoke(ReturnToGroup);await AwaitCenterState(AtSource,"返回原消息");
        var follow=UI<Button>("ChatFollow");
        Invoke(follow);
        ContentDialog? Dialog()=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Under<Button>(d).Any(btn=>btn.IsLoaded && Equals(btn.Content,d.PrimaryButtonText)));
        await AwaitCenterState(()=>Dialog()!=null,"会话跟进表单");
        var form=Dialog()!;
        var person=Under<ComboBox>(form).Single(c=>Equals(c.Header,"关联主档"));
        Check(!person.IsEnabled && ((ComboBoxItem)person.SelectedItem).Content.ToString()!.Contains(phone),"会话跟进锁定当前客户");
        Under<TextBox>(form).Single(t=>Equals(t.Header,"跟进事项")).Text="周五核对资料";
        Invoke(Under<Button>(form).First(btn=>Equals(btn.Content,form.PrimaryButtonText)));
        await AwaitCenterState(()=>Dialog()==null && UI<TextBlock>("ContactFacts").Text.Contains("主档待办 1"),"保存后更新主档待办数");
        Invoke(UI<Button>("ChatTasks"));await AwaitCenterState(()=>Operations.ActiveTab=="待跟进","打开客户待办");
        Check(rows.Items.Count==1 && rows.Items[0] is ActivityItem task && task.Title=="周五核对资料","待办列表仅含本客户事项");
        await Click("打开客户");Invoke(ReturnToGroup);await NextPaint();
        Check(Operations.ActiveTab=="待跟进" && (rows.SelectedItem as ActivityItem)?.Title=="周五核对资料","从主档返回所选客户待办");
        await Click("标记完成");
        Check(rows.Items.Count==0 && store.Query("SELECT done FROM task WHERE customer_id=$p0 AND title='周五核对资料'",customer).Single()[0]=="1","完成任务写回既有跟进服务");
        await Click("返回此会话");
        Check(AtSource() && UI<TextBlock>("ContactFacts").Text.Contains("主档待办 0"),"跟进完成后返回原消息并反映最新任务状态");
        Invoke(review);await AwaitCenterState(()=>Operations.ActiveTab=="待审核","来源审核");
        Operations.SelectDemoSlot("B");await NextPaint();
        Check(Operations.ActiveTab=="会话总览" && Equals(UI<ComboBox>("AccountPicker").SelectedItem,b),"在审核中切换账号会退出旧证据范围");
        Operations.OpenConversation(b,phone);await Operations.InsightsReady;
        Check(metrics.Text.Contains("收件 1 · 发件 0") && metrics.Text.Contains("年龄") && !metrics.Text.Contains("合成城") &&
            draft.Text=="B 私聊草稿" && store.Query("SELECT count(*) FROM entry WHERE customer_id=$p0",customer).Single()[0]=="0",
            "同号码切换账号后读取独立统计、建议和草稿，聊天不生成台账");
        const string orphan="+12025550179";
        store.ReceiveMessages([new(a,"new-contact",orphan,"城市：新城","收件",now)]);
        Operations.OpenConversation(a,orphan);await Operations.InsightsReady;
        Invoke(review);await AwaitCenterState(()=>Operations.ActiveTab=="待审核","未关联号码审核");
        async Task<ContentDialog> StartProfile()
        {
            var action=UI<CommandBar>("Commands").PrimaryCommands.OfType<AppBarButton>().Single(c=>c.Label=="为此号码建档");
            ((IInvokeProvider)new AppBarButtonAutomationPeer(action).GetPattern(PatternInterface.Invoke)).Invoke();
            await AwaitCenterState(()=>Dialog()!=null,"从审核打开人工建档");
            return Dialog()!;
        }
        var create=await StartProfile();
        var locked=Under<TextBox>(create).Single(t=>Equals(t.Header,"原始号码（含国际区号）"));
        Check(locked.IsReadOnly && locked.Text==orphan,"人工建档锁定会话来源号码");
        Invoke(Under<Button>(create).Single(btn=>Equals(btn.Content,create.CloseButtonText)));
        await AwaitCenterState(()=>Dialog()==null && !Operations.IsWorking,"取消建档");
        Check(store.Query("SELECT id FROM customer WHERE phone=$p0",orphan).Length==0,"取消建档不创建主档");
        create=await StartProfile();
        Invoke(Under<Button>(create).Single(btn=>Equals(btn.Content,create.PrimaryButtonText)));
        await AwaitCenterState(()=>Dialog()==null && !Operations.IsWorking,"人工建档完成");
        Check(store.Query("SELECT city FROM customer WHERE phone=$p0",orphan).Single()[0]=="" &&
            store.ReviewEvidence(true,a,orphan).Length==1,"人工建档后仍须独立审核字段");
        await Click("采纳并补档");
        Check(store.Query("SELECT city FROM customer WHERE phone=$p0",orphan).Single()[0]=="新城","新客户完成来源审核后写入资料");
        File.WriteAllText(Path.Combine(docs,"chat-workbench.json"),JsonSerializer.Serialize(checks));
    }

    private async Task CheckReaderLayout(string docs)
    {
        var window=Microsoft.UI.Windowing.AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(App.WindowHandle));
        async Task Wait(Func<bool> ready,string label)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!ready()){if(watch.Elapsed.TotalSeconds>5)throw new TimeoutException(label);await NextPaint();}
        }
        T Control<T>(string name) where T:Microsoft.UI.Xaml.FrameworkElement=>(T)Operations.FindName(name);
        const string phone="+14155550101";
        OpenCenterPage(CenterPage.Find("普通 WS","私聊记录"));
        Operations.OpenConversation("普通 A",phone);
        var toggle=Control<Button>("ContactToggle");
        var card=Control<StackPanel>("ContactCard");
        var draft=Control<TextBox>("ReplyDraft");
        draft.Text="窗口切换验收";
        var side=Control<StackPanel>("SideContactHost");
        var inline=Control<StackPanel>("InlineContactHost");
        var scale=XamlRoot.RasterizationScale;
        void Resize(int width)=>window.ResizeClient(new Windows.Graphics.SizeInt32((int)(width*scale),(int)(820*scale)));
        Resize(1250);
        await Wait(()=>card.Parent==side && Control<ScrollViewer>("ContactPane").ActualWidth>0,"宽窗显示客户侧栏");
        Resize(690);
        await Wait(()=>card.Parent==inline && toggle.IsLoaded && toggle.ActualWidth>0,"窄窗提供同一客户卡的入口");
        Invoke(toggle);
        await Wait(()=>Control<Border>("InlineContact").ActualHeight>0 && Control<TextBlock>("ContactFacts").Text.Contains(phone),"在消息内展开当前客户");
        await CaptureCenter(Path.Combine(docs,"窄窗客户资料.png"));
        Invoke(Control<Button>("ChatFollow"));
        ContentDialog? Dialog()=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.CloseButtonText)));
        await Wait(()=>Dialog()!=null,"窄窗安排跟进");
        var dialog=Dialog()!;
        if(Under<ComboBox>(dialog).Single(c=>Equals(c.Header,"关联主档")).SelectedItem is not ComboBoxItem choice ||
            !choice.Content.ToString()!.Contains(phone))throw new InvalidOperationException("跟进对象与会话不符");
        Invoke(Under<Button>(dialog).First(b=>Equals(b.Content,dialog.CloseButtonText)));
        await Wait(()=>Dialog()==null,"取消跟进");
        Resize(1250);
        await Wait(()=>card.Parent==side && Control<ScrollViewer>("ContactPane").ActualWidth>0,"恢复客户侧栏");
        if(draft.Text!="窗口切换验收")throw new InvalidOperationException("切换窗口布局后草稿发生变化");
        await CaptureCenter(Path.Combine(docs,"宽窗客户侧栏.png"));
        File.WriteAllText(Path.Combine(docs,"reader-layout.json"),JsonSerializer.Serialize(new{
            narrowWidthDip=690,wideWidthDip=1250,scale,profilePhone=phone,followUpMatched=true,draftRetained=true}));
    }

    private async Task CheckInboxFlow(string docs)
    {
        var store=CrmStore.Current;
        var results=new List<string>();
        void Check(bool pass,string label)
        {
            if(!pass)throw new InvalidOperationException(label);
            results.Add(label);
            File.WriteAllText(Path.Combine(docs,"inbox-flow.json"),JsonSerializer.Serialize(results));
        }
        static async Task Wait(Func<bool> done,string label,int seconds=6)
        {
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            while(!done()){if(elapsed.Elapsed.TotalSeconds>seconds)throw new TimeoutException(label);await Task.Delay(100);}
        }
        string Batch(string account,object rows)
        {
            var folder=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Data,account)).FullName;
            string path=Path.Combine(folder,"01.json");
            File.WriteAllText(path+".tmp",JsonSerializer.Serialize(rows));
            File.Move(path+".tmp",path);
            store.SetFeed(account,folder);
            return path;
        }
        const string a="普通 A",b="普通 B",g="专用 A",phone="+12025550147";
        var time=DateTimeOffset.UtcNow;
        OpenCenterPage(CenterPage.Find("普通 WS","会话总览"));
        var list=(ListView)Operations.FindName("Items");
        var filter=(ComboBox)Operations.FindName("InboxFilter");
        var accountPicker=(ComboBox)Operations.FindName("AccountPicker");
        var aFile=Batch(a,new[]{new{account=a,id="flow-in",phone,body="城市：新城；职业：教师",direction="收件",at=time}});
        Batch(b,new[]{new{account=b,id="flow-in",phone,body="年龄：35",direction="收件",at=time}});
        Batch(g,new[]{
            new{type="进群",group="SG-01",id="flow-join1",phone,at=time},
            new{type="进群",group="SG-02",id="flow-join2",phone,at=time},
            new{type="退群",group="SG-01",id="flow-leave",phone,at=time.AddSeconds(1)}});
        await Wait(()=>store.Query("SELECT count(*) FROM ingest_file WHERE account IN ($p0,$p1,$p2)",a,b,g)[0][0]=="3","等待后台自动消费三个账号的本地批次",25);
        Check(store.Query("SELECT count(*) FROM message WHERE source_id='flow-in'")[0][0]=="2","两个普通账号自动接收相同消息编号");
        var relations=store.Query("SELECT group_id,present FROM member JOIN customer c ON c.id=customer_id WHERE c.phone=$p0 AND account=$p1 ORDER BY group_id",phone,g);
        Check(relations.Length==2 && relations[0][1]=="0" && relations[1][1]=="1","自动建档后退出一个群保留另一个群的在群状态");
        Check(store.FeedCoverage(a).Contains("已入库 1 批") && store.FeedCoverage(a).Contains("批次内记录"),"来源批次数与时间范围来自本地入库记录");
        Check(store.ProcessFeed(a,"普通 WS",Path.GetDirectoryName(aFile)!,aFile)=="" && store.Query("SELECT count(*) FROM message WHERE account=$p0 AND source_id='flow-in'",a)[0][0]=="1","同一文件重投不重复入库");
        var wrongPath=Path.Combine(Path.GetDirectoryName(aFile)!,"mismatched.json");
        File.WriteAllText(wrongPath,JsonSerializer.Serialize(new[]{new{account=b,id="wrong",phone,body="职业：合成",direction="收件",at=time}}));
        try
        {
            bool rejected=false;
            try{store.ProcessFeed(a,"普通 WS",Path.GetDirectoryName(aFile)!,wrongPath);}catch(InvalidDataException){rejected=true;}
            Check(rejected && !store.Query("SELECT id FROM message WHERE source_id='wrong'").Any(),"显式来源账号与目录不符时整批拒绝");
        }
        finally{File.Move(wrongPath,wrongPath+".rejected");}
        store.ReceiveMessages([new(a,"flow-in",phone,"城市：新城；职业：编辑","收件",time.AddSeconds(2),true)]);
        Check(store.ReviewEvidence(true,a,phone).Select(r=>r[2]).Order().SequenceEqual(new[]{"新城","编辑"}.Order()),"编辑消息后保留仍有依据的候选，撤下失效候选");
        store.SaveDraft(b,phone,"仅属于 B 的草稿");
        Check(store.InboxConversations(b,3,0,50).Single()[0]==phone && !store.InboxConversations(a,3,0,50).Any(r=>r[0]==phone),"草稿筛选隔离同号码的两个账号");
        const string orphan="+12025550148";
        store.ReceiveMessages([new(a,"unmatched",orphan,"合成记录","收件",time)]);
        Check(store.InboxConversations(a,2,0,50).Any(r=>r[0]==orphan) && !store.InboxConversations(a,2,0,50).Any(r=>r[0]==phone),"未关联筛选随群组建档结果更新");
        var first=store.InboxConversations(a,0,0,1);
        var second=store.InboxConversations(a,0,1,1);
        Check(first.Length==2 && second[0][0]==first[1][0] && first[0][0]!=second[0][0],"会话按稳定顺序分页，下一行可继续读取");
        filter.SelectedIndex=1;
        await Wait(()=>list.Items.Cast<ActivityItem>().Any(x=>x.Key==phone && x.Status.Contains("审核 2 项")),"A 的待审核会话");
        accountPicker.SelectedItem=b;
        await Wait(()=>list.Items.Cast<ActivityItem>().Any(x=>x.Key==phone && x.Status.Contains("审核 1 项")),"B 的待审核会话");
        Check(list.Items.Count==1,"会话筛选按当前普通账号独立统计");
        accountPicker.SelectedItem=a;
        list.SelectedItem=list.Items.Cast<ActivityItem>().Single(r=>r.Key==phone);
        var commands=(CommandBar)Operations.FindName("Commands");
        void Click(string label)
        {
            var cmd=commands.PrimaryCommands.OfType<AppBarButton>().Single(c=>c.Label==label);
            ((IInvokeProvider)new AppBarButtonAutomationPeer(cmd).GetPattern(PatternInterface.Invoke)).Invoke();
        }
        filter.SelectedIndex=3;
        await Wait(()=>((Button)Operations.FindName("InboxEmptyAction")).IsLoaded &&
            ((StackPanel)Operations.FindName("InboxEmpty")).Visibility==Microsoft.UI.Xaml.Visibility.Visible,"空列表提供可执行的恢复入口");
        Invoke((Button)Operations.FindName("InboxEmptyAction"));
        await Wait(()=>filter.SelectedIndex==0 && list.Items.Count>0,"从空列表恢复全部会话");
        Check(true,"空筛选可直接恢复并继续操作");
        filter.SelectedIndex=1;
        list.SelectedItem=list.Items.Cast<ActivityItem>().Single(r=>r.Key==phone);
        await CaptureCenter(Path.Combine(docs,"多账号会话总览.png"));
        Click("查看补档建议");
        await Wait(()=>Operations.ActiveTab=="待审核","打开当前会话审核");
        Check(list.Items.Count==2 && list.Items.Cast<ActivityItem>().All(r=>r.Detail.Contains(a) && r.Detail.Contains(phone) && r.Detail.Contains("职业：编辑")),"从会话进入审核仅显示本账号号码的来源原文");
        list.SelectedItem=list.Items.Cast<ActivityItem>().Single(r=>r.Title.StartsWith("职业"));
        Click("采纳并补档");
        await Wait(()=>store.Query("SELECT profession FROM customer WHERE phone=$p0",phone).Single()[0]=="编辑","经既有审核写入空字段");
        Check(store.ReviewEvidence(true,b,phone).Length==1 && store.Query("SELECT count(*) FROM entry JOIN customer ON customer.id=customer_id WHERE phone=$p0",phone)[0][0]=="0","采纳补档不改其他账号候选也不生成台账");
        Click("返回此会话");
        await Wait(()=>Operations.ActiveTab=="私聊记录" && Equals(accountPicker.SelectedItem,a),"返回来源账号");
        Check(Equals(((ComboBox)Operations.FindName("Conversation")).SelectedItem,phone),"返回时恢复来源账号和会话");
        OpenCenterPage(CenterPage.Find("普通 WS","会话总览"));
        filter.SelectedIndex=0;
        var target=list.Items.Cast<ActivityItem>().Single(r=>r.Key==phone);
        list.SelectedItem=target;
        list.ScrollIntoView(target);list.UpdateLayout();
        var container=(ListViewItem)list.ContainerFromItem(target);
        if(!container.Focus(Microsoft.UI.Xaml.FocusState.Keyboard))throw new InvalidOperationException("目标会话未获焦点");
        await NextPaint();
        var keyboard=GetFocus();GetWindowThreadProcessId(keyboard,out var owner);
        if(owner!=(uint)Environment.ProcessId || !PostMessageW(keyboard,0x100,13,0x001c0001) ||
            !PostMessageW(keyboard,0x101,13,unchecked((int)0xc01c0001)))throw new InvalidOperationException("无法向当前测试窗口投递回车");
        await Wait(()=>Operations.ActiveTab=="私聊记录" && Equals(((ComboBox)Operations.FindName("Conversation")).SelectedItem,phone),"回车进入所选会话");
        Check(true,"原生列表键盘回车进入所选账号和会话");
    }
}
