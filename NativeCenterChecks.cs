using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CaptureCenter(string file)
    {
        // Wait for native focus, navigation and selection transitions to settle before recording visual evidence.
        var watch=System.Diagnostics.Stopwatch.StartNew();
        byte[]? previous=null;long stableSince=0;
        while(watch.Elapsed<TimeSpan.FromSeconds(5))
        {
            await NextPaint();
            var image=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await image.RenderAsync(this,300,0);
            var buffer=await image.GetPixelsAsync();var pixels=new byte[buffer.Length];
            using(var reader=Windows.Storage.Streams.DataReader.FromBuffer(buffer))reader.ReadBytes(pixels);
            if(previous==null||!pixels.AsSpan().SequenceEqual(previous))stableSince=watch.ElapsedMilliseconds;
            else if(watch.ElapsedMilliseconds-stableSince>=180){await SaveWindowImage(file);return;}
            previous=pixels;
        }
        throw new TimeoutException("窗口未达到稳定绘制状态 · "+Path.GetFileName(file));
    }
    private async Task VerifyMappedPages(string docs,Action<bool,string> check)
    {
        var folder=Directory.CreateDirectory(Path.Combine(docs,"migration")).FullName;
        var evidence=new List<object>();
        foreach(var page in CenterPage.All)
        {
            string route=page.Center switch {"客户运营"=>"客户运营中心","自动化"=>"自动化中心",_=>page.Center};
            NavigateModule(route);
            var target=page.Destination;
            var entries=PageLinks.Items.OfType<MenuFlyoutItem>().ToArray();
            if(entries.Select(i=>i.Text).Distinct().Count()!=entries.Length)
                throw new InvalidOperationException("中心菜单含有重复入口："+page.Center);
            var link=entries.Single(i=>Equals(i.Tag,target));
            var peer=new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(link);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
            // Automation peers dispatch Invoke to the native UI queue.
            await NextPaint();
            if(GroupDesk.Visibility==Visibility.Visible)await GroupDesk.ContentReady;
            bool scoped=page.Route=="专用 WS" && page.Tab!="身份核对";
            bool shown=scoped?GroupDesk.Visibility==Visibility.Visible && GroupDesk.Tab==(page.Tab=="进退动态"?1:page.Tab=="阅读统计"?2:0)
                :Operations.Visibility==Visibility.Visible && Operations.ActiveRoute==target.Route && Operations.ActiveTab==target.Tab;
            check(shown && LocationText.Text==target.Center+"  /  "+target.Label,"页面入口 · "+page.Route+" / "+page.Tab);
            UpdateLayout();await NextPaint();var file=page.Route+"-"+page.Tab+".png";await CaptureCenter(Path.Combine(folder,file));
            evidence.Add(new {page,component=scoped?"GroupWorkspace":Operations.ActiveTab switch{"工作区设置"=>"WorkspaceSettings","运营问答"=>"AssistantPanel","业务走势"=>"BusinessTrendView","待办总览"=>"QueueBoard",_=>"OperationsPage"},screenshot=file,passed=shown});
        }
        File.WriteAllText(Path.Combine(folder,"pages.json"),JsonSerializer.Serialize(evidence));
    }
    private static async Task ClickDirectoryRow(ListView list,int index)
    {
        var row=list.Items[index];list.ScrollIntoView(row);list.UpdateLayout();
        var item=(ListViewItem)list.ContainerFromItem(row);
        var peer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(item);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
        await NextPaint();
    }

    private async Task VerifyCoverageRoster(string[] group)
    {
        await AwaitCenterState(()=>GroupDesk.Visibility==Visibility.Visible && GroupDesk.Group==group[1] &&
            GroupDesk.Account==group[0] && GroupDesk.Tab==0,"群组覆盖打开指定名册");
        await GroupDesk.ContentReady;
        var expected=CrmStore.Current.Query("SELECT c.id FROM member m JOIN reporting_customer c ON c.id=m.customer_id WHERE m.account=$p0 AND m.group_id=$p1 ORDER BY m.present DESC,c.name,c.id LIMIT 50",group[0],group[1]);
        var rows=(ListView)GroupDesk.FindName("Rows");
        if(!rows.Items.OfType<GroupDetail>().Select(r=>r.CustomerId).Order().SequenceEqual(expected.Select(r=>int.Parse(r[0])).Order()))
            throw new InvalidOperationException("显示的成员与所选群组不符");
    }

    private async Task CheckCenters(string docs,bool actionsOnly)
    {
        var folder=Directory.CreateDirectory(Path.Combine(docs,"centers")).FullName;
        var cases=new List<string>();
        void Check(bool test,string name)
        {
            if(!test)throw new InvalidOperationException(name);
            cases.Add(name);File.WriteAllText(Path.Combine(docs,"center-checks.json"),JsonSerializer.Serialize(cases));
        }
        if(actionsOnly){await CheckCenterActions(folder,Check);return;}
        NavigateModule("群组监控");await GroupDesk.ContentReady;
        var list=(ListView)GroupDesk.FindName("Groups");
        var rows=(ListView)GroupDesk.FindName("Rows");
        Check(list.Items.Count==2 && GroupDesk.Account=="专用 A","合成 A 账号列出两个群组");
        GroupDesk.SelectTab(1);await GroupDesk.ContentReady;
        foreach(var target in list.Items.Cast<GroupChoice>().ToArray())
        {
            list.SelectedItem=target;await GroupDesk.ContentReady;
            var ids=rows.Items.Cast<GroupDetail>().Select(r=>r.CustomerId).Order().ToArray();
            var expected=CrmStore.Current.Query("SELECT customer_id FROM member_event WHERE account=$p0 AND group_id=$p1 ORDER BY customer_id",GroupDesk.Account,target.Id).Select(r=>int.Parse(r[0])).ToArray();
            Check(GroupDesk.Tab==1 && ids.SequenceEqual(expected),"切群保留进退群页签并匹配数据库 · "+target.Id);
        }
        var waiting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        GroupDesk.BeforePublish=async token=>{waiting.TrySetResult();await release.Task;};
        GroupDesk.SelectTab(2);var late=GroupDesk.ContentReady;
        try
        {
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));GroupDesk.BeforePublish=null;
            GroupDesk.SelectAccount("专用 B");await GroupDesk.ContentReady;
            Check(GroupDesk.Group=="" && rows.Items.Count==0 && list.Items.Count==0,"无群组账号清空列表与详情");
        }
        finally{GroupDesk.BeforePublish=null;release.TrySetResult();}
        await late;
        Check(GroupDesk.Account=="专用 B" && rows.Items.Count==0,"A 账号延迟返回不能覆盖 B 账号");
        GroupDesk.SelectAccount("专用 A");await GroupDesk.ContentReady;
        for(int i=0;i<30;i++){list.SelectedIndex=i%2;GroupDesk.SelectTab(i%3);}
        await GroupDesk.ContentReady;
        Check(GroupDesk.Group=="SG-02" && GroupDesk.Tab==2 && rows.Items.Count==0,"快速切换群组与页签三十轮后只展示最终内容");
        list.SelectedIndex=0;await GroupDesk.ContentReady;
        Check(rows.Items.Cast<GroupDetail>().Any(r=>r.Title.Contains("公告-01")&&r.Detail.Contains("已读 1")),"指定消息逐条读取已登记回执");
        var store=CrmStore.Current;
        const string testMessage="QA-追踪变更";
        store.Track(GroupDesk.Account,GroupDesk.Group,testMessage,"等待回执",null);
        store.RecordReceipt(GroupDesk.Account,GroupDesk.Group,testMessage,1,"已读");
        store.Track(GroupDesk.Account,GroupDesk.Group,testMessage,"已取消",null);
        GroupDesk.SelectTab(2);await GroupDesk.ContentReady;
        var canceled=rows.Items.Cast<GroupDetail>().Single(r=>r.Title.Contains(testMessage));
        Check(canceled.Status=="已取消"&&!canceled.Detail.Contains("已读 1"),"取消追踪后的历史回执不进入逐人统计");
        // Exercise the same-group, different-tab race independently of account cancellation.
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        GroupDesk.BeforePublish=async _=>{started.TrySetResult();await finish.Task;};
        GroupDesk.SelectTab(0);var delayedRoster=GroupDesk.ContentReady;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));GroupDesk.BeforePublish=null;
            GroupDesk.SelectTab(1);await GroupDesk.ContentReady;
        }
        finally{GroupDesk.BeforePublish=null;finish.TrySetResult();}
        await delayedRoster;
        Check(GroupDesk.Tab==1&&rows.Items.Cast<GroupDetail>().All(r=>r.Status is "进群" or "退群")&&rows.Items.Count>0,"旧成员名册查询不能覆盖进退群页签");
        var status=(ComboBox)GroupDesk.FindName("StatusPicker");var search=(TextBox)GroupDesk.FindName("Search");
        GroupDesk.SelectTab(0);await GroupDesk.ContentReady;status.SelectedIndex=2;await GroupDesk.ContentReady;
        Check(rows.Items.Count==1 && rows.Items.Cast<GroupDetail>().All(r=>r.Status=="已退群"),"成员状态筛选仅返回本群退出关系");
        search.Text="missing-number";
        var filterClock=System.Diagnostics.Stopwatch.StartNew();
        while(rows.Items.Count!=0 && filterClock.Elapsed.TotalSeconds<3)await NextPaint();
        Check(rows.Items.Count==0,"成员搜索空结果清空行");
        list.SelectedIndex=1;await GroupDesk.ContentReady;
        Check(status.SelectedIndex==0 && search.Text=="" && rows.Items.Count>0,"切群清除上一群的成员筛选");
        var rowProfile=Under<Button>(rows).FirstOrDefault(b=>b.Content as string=="查看主档"&&b.IsLoaded);
        if(rowProfile==null){UpdateLayout();await NextPaint();rowProfile=Under<Button>(rows).First(b=>b.Content as string=="查看主档"&&b.IsLoaded);}
        Invoke(rowProfile);await NextPaint();
        Check(Customers.Visibility==Visibility.Visible && GroupDesk.Visibility==Visibility.Collapsed,"成员行主档按钮打开客户中心");
        NavigateModule("消息工作台");((ComboBox)Operations.FindName("Conversation")).SelectedItem="+14155550101";Operations.SelectDemoQuestion();await NextPaint();
        var inspector=(TextBlock)Operations.FindName("ContactFacts");
        Check(inspector.Text.Contains("+14155550101"),"会话检查器读取当前会话关联主档");
        await VerifyMappedPages(docs,Check);
        if(!CrmStore.DemoMode||CrmStore.PreviewDataFolder==null||
           store.Preference("assistant.provider","local")!="local"||store.Preference("model","").Length!=0)
            throw new InvalidOperationException("画板验收需要隔离的本地演示服务");
        store.AddLocalRule("VIP 客户回访","VIP",1);
        long rule=long.Parse(store.Query("SELECT id FROM local_rule WHERE title=$p0","VIP 客户回访")[0][0]);
        store.EnableLocalRule(rule,true);
        int scheduled=store.RunAutomaticRules(rule);
        Check(scheduled>0 && store.RunAutomaticRules(rule)==0,"自动化画板使用可追溯且不重复的合成执行记录");
        void SelectOperationalTab(string label)
        {
            ((StackPanel)Operations.FindName("Tabs")).Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>()
                .Single(b=>Equals(b.Content,label)).IsChecked=true;
            if(Operations.ActiveTab!=label)throw new InvalidOperationException("画板页签不符 · "+label);
        }
        string[] routes=["运营总览","消息工作台","群组监控","客户运营中心","业务管理","AI 与翻译","数据分析","自动化中心","系统管理"];
        string[] themes=["light","top","dark"];
        foreach(var i in Enumerable.Range(0,3))
        {
            StylePicker.SelectedIndex=i;
            LayoutPicker.SelectedIndex=(int)(i==1?NavigationLayout.Top:NavigationLayout.Left);
            foreach(var route in routes)
            {
                NavigateModule(route);
                if(route=="群组监控"){GroupDesk.SelectTab(0);await GroupDesk.ContentReady;}
                if(route=="消息工作台"){Operations.SelectDemoSlot("A");((ComboBox)Operations.FindName("Conversation")).SelectedItem="+14155550101";Operations.SelectDemoQuestion();}
                if(route=="客户运营中心")
                {
                    Customers.OpenMaster(int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0","+14155550101")[0][0]));
                    await Customers.DirectoryReady;
                    if(Customers.CurrentCategory!="主档案")throw new InvalidOperationException("客户画板必须打开主档案");
                }
                if(route=="数据分析")
                {
                    SelectOperationalTab("业务走势");
                    if(((FrameworkElement)Operations.FindName("WeeklyTrend")).Visibility!=Visibility.Visible)
                        throw new InvalidOperationException("数据分析画板缺少周 K 线");
                }
                if(route=="系统管理"){SelectOperationalTab("工作区设置");Operations.SettingsCenter.SelectSettings("本地存储");}
                if(route=="消息工作台")
                {
                    var copy=(Button)Operations.FindName("CopyTranslation");
                    if(!copy.IsEnabled)
                    {
                        var translate=((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="翻译");
                        Invoke(translate);
                        await AwaitCenterState(()=>copy.IsEnabled,"演示译文");
                    }
                    ((TextBox)Operations.FindName("ReplyDraft")).Text="我会整理周三的安排。";
                }
                if(route=="AI 与翻译")
                {
                    ((TextBox)Operations.FindName("AssistantQuestion")).Text="今日简报";
                    Invoke((Button)Operations.FindName("AskAssistant"));
                    await AwaitCenterState(()=>!string.IsNullOrWhiteSpace(((TextBlock)Operations.FindName("AssistantAnswer")).Text) && ((Button)Operations.FindName("AskAssistant")).IsEnabled,"本地工作区简报");
                }
                UpdateLayout();await NextPaint();await NextPaint();
                await CaptureCenter(Path.Combine(folder,themes[i]+"-"+route+".png"));
            }
            foreach(string detail in new[]{"进退群","指定消息阅读","入金核实","规则执行历史","语言资源","配置与诊断"})
            {
                switch(detail)
                {
                    case "进退群":case "指定消息阅读":
                        NavigateModule("群组监控");GroupDesk.SelectTab(detail=="进退群"?1:2);await GroupDesk.ContentReady;break;
                    case "入金核实":NavigateModule("客户运营中心");Customers.Navigate(Section.Deposit);await Customers.DirectoryReady;break;
                    case "规则执行历史":NavigateModule("自动化中心");VisitPage(CenterPage.All.Single(p=>p.Route=="本地自动化"&&p.Tab=="执行记录"));break;
                    case "语言资源":NavigateModule("系统设置");Operations.SettingsCenter.SelectSettings("翻译引擎");break;
                    case "配置与诊断":NavigateModule("系统管理");VisitPage(CenterPage.All.Single(p=>p.Route=="系统管理"&&p.Tab=="操作记录"));break;
                }
                UpdateLayout();await NextPaint();await NextPaint();
                await CaptureCenter(Path.Combine(folder,themes[i]+"-"+detail+".png"));
            }
            var brush=(Microsoft.UI.Xaml.Media.SolidColorBrush)Application.Current.Resources["NexusAccentBrush"];
            var reference=new ResourceDictionary{Source=new Uri($"ms-appx:///Themes/{(ThemeId)i}.xaml")};
            Check(brush.Color==((Microsoft.UI.Xaml.Media.SolidColorBrush)reference["NexusAccentBrush"]).Color,"主题资源与设计值一致 · "+themes[i]);
        }
        await CheckCenterActions(folder,Check);
    }

    private async Task AwaitCenterState(Func<bool> ready,string label)
    {
        var deadline=System.Diagnostics.Stopwatch.StartNew();
        while(!ready()&&deadline.Elapsed.TotalSeconds<8)await NextPaint();
        if(!ready())throw new InvalidOperationException("画板业务状态不符 · "+label);
    }

    private async Task CheckCenterActions(string folder,Action<bool,string> Check)
    {
        var store=CrmStore.Current;
        NavigateModule("运营总览");
        var tiles=(Grid)Operations.FindName("QueueCards");
        Invoke(tiles.Children.OfType<Button>().Single(b=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("到期跟进，")));
        await AwaitCenterState(()=>Operations.ActiveTab=="已到期" && PrimaryNav.SelectedItem is NavigationViewItem nav && Equals(nav.Tag,"业务管理"),"待办卡片打开业务管理的到期队列");
        var historyPage=CenterPage.Find("本地自动化","执行记录");
        var compactSearch=FindFunctions("系统设置").Single(x=>x.Page!=null);
        Check(compactSearch.Page==CenterPage.Find("系统管理","工作区设置") &&
            FindFunctions("GPT助手").Any(x=>x.Page==CenterPage.Find("GPT 助手","运营问答")),
            "旧称搜索定位中心内唯一功能");

        store.AddLocalRule("群组入群回访验收","进群",1);
        var groupRule=long.Parse(store.Query("SELECT id FROM local_rule WHERE title='群组入群回访验收'").Single()[0]);
        store.EnableLocalRule(groupRule,true);
        var evt=store.QueueSynthetic(new("专用 A","SG-01","qa-linked-followup","进群",DateTimeOffset.UtcNow,"+12025558971"));
        if(store.ProcessGroupEvent(evt)!="已处理")throw new InvalidOperationException("群组跟进夹具未入账");
        string taskId=store.Query("SELECT task_id FROM group_rule_run WHERE rule_id=$p0",groupRule).Single()[0];
        var items=(ListView)Operations.FindName("Items");
        AppBarButton Command(string label)=>((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
        foreach(string expectedTab in new[]{"待跟进","已完成"})
        {
            NavigateModule("自动化中心");
            Invoke(((StackPanel)Operations.FindName("ContextActions")).Children.OfType<Button>().Single(b=>Equals(b.Content,"打开执行历史")));
            await AwaitCenterState(()=>Operations.ActiveRoute==historyPage.Route && Operations.ActiveTab==historyPage.Tab && LocationText.Text==historyPage.Center+"  /  "+historyPage.Label,"从自动化摘要进入执行历史");
            if(((TextBlock)Operations.FindName("ContextMetric")).Text!=items.Items.Count.ToString())throw new InvalidOperationException("规则摘要与执行历史不一致");
            items.SelectedItem=items.Items.Cast<ActivityItem>().Single(x=>x.Key==taskId && x.Detail.Contains("专用 A / SG-01"));
            if(expectedTab=="待跟进")await CaptureCenter(Path.Combine(folder,"自动化跟进来源.png"));
            Invoke(Command("打开跟进任务"));
            await AwaitCenterState(()=>Operations.ActiveTab==expectedTab && (items.SelectedItem as ActivityItem)?.Key==taskId,"定位真实跟进任务");
            if(expectedTab=="待跟进"){Invoke(Command("标记完成"));await AwaitCenterState(()=>store.Query("SELECT done FROM task WHERE id=$p0",taskId)[0][0]=="1" && !Operations.IsWorking,"标记该任务完成");}
        }
        Check(true,"群事件与客户规则统计一致且能定位待办及完成项");
        store.ImportCustomers(Enumerable.Range(0,56).Select(i=>("+1202334"+i.ToString("D4"),"分类验收"+i)).ToArray());
        OpenCenterPage(CenterPage.Find("分类视图","城市"));
        items.SelectedItem=items.Items.Cast<ActivityItem>().Single(x=>x.Key=="未登记");
        Invoke(Command("查看名单"));await AwaitCenterState(()=>Operations.ReportDirectory!=null,"分类名单");
        var report=Operations.ReportDirectory!;
        var directory=(ListView)report.FindName("RowList");
        await report.DirectoryReady;
        if(directory.Items.Count!=50)throw new InvalidOperationException("分类首屏分页");
        var first=((DirectoryRow)((Grid)directory.Items[0]).Tag).Customer.Id;
        Invoke((Button)report.FindName("NextPage"));await AwaitCenterState(()=>directory.Items.Count is >0 and <50,"分类第二页");
        var chosen=((DirectoryRow)((Grid)directory.Items[0]).Tag).Customer.Id;
        await ClickDirectoryRow(directory,0);
        await CaptureCenter(Path.Combine(folder,"分类成员名单.png"));
        Invoke(Command("安排跟进"));
        ContentDialog? TaskDialog()=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,"安排跟进"));
        await AwaitCenterState(()=>TaskDialog()!=null,"分类名单跟进表单");
        var dialog=TaskDialog()!;var content=(DependencyObject)dialog.Content;
        if(WorkspaceForms.Person(Under<WorkspaceForms.CustomerChoice>(content).Single())!=chosen)throw new InvalidOperationException("跟进预选客户不一致");
        Under<TextBox>(content).Single(t=>Equals(t.Header,"跟进事项")).Text="分类名单跟进验收";
        Invoke(Under<Button>(dialog).First(b=>Equals(b.Content,dialog.PrimaryButtonText)));
        await AwaitCenterState(()=>!Operations.IsWorking && store.Query("SELECT customer_id FROM task WHERE title='分类名单跟进验收'").SingleOrDefault()?[0]==chosen.ToString(),"分类跟进保存到所选主档");
        Invoke((Button)report.FindName("PreviousPage"));await AwaitCenterState(()=>directory.Items.Count==50 && ((DirectoryRow)((Grid)directory.Items[0]).Tag).Customer.Id==first,"返回分类首屏");
        await ClickDirectoryRow(directory,0);
        Invoke(Command("打开客户"));
        await AwaitCenterState(()=>Customers.Visibility==Visibility.Visible && ((Border)Customers.FindName("DetailPane")).Visibility==Visibility.Visible &&
            Equals(((PersonPicture)Customers.FindName("DetailAvatar")).Tag,first),"进入所选分类客户主档");
        Check(true,"分类名单分页并为所选客户保存跟进");
        await CheckBusinessDrills(folder,Check);
    }

    private async Task CheckBusinessDrills(string folder,Action<bool,string> check)
    {
        var store=CrmStore.Current;
        var list=(ListView)Operations.FindName("Items");
        AppBarButton Cmd(string name)=>((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==name);
        void Open(string route,string tab)=>OpenCenterPage(CenterPage.Find(route,tab));
        void Select(string key)=>list.SelectedItem=list.Items.Cast<ActivityItem>().Single(r=>r.Key==key);
        Open("数据分析","群组覆盖");
        string[] group=["专用 A","SG-02"];
        Select(System.Text.Json.JsonSerializer.Serialize(group));
        Invoke(Cmd("查看本群成员"));await VerifyCoverageRoster(group);
        await GroupDesk.OpenGroup(group[0],"合成不存在的群组",0);
        check(GroupDesk.Group=="" && ((ListView)GroupDesk.FindName("Rows")).Items.Count==0,"群组覆盖复用原生名册且缺失群组清空");

        Open("数据分析","首次来源");
        var source=list.Items.Cast<ActivityItem>().First(r=>int.Parse(r.Detail.Split(' ')[0])>50);
        list.SelectedItem=source;
        Invoke(Cmd("查看来源明细"));
        await AwaitCenterState(()=>Operations.ActiveTab=="来源明细" && Operations.ReportDirectory!=null,"首次来源名单");
        var report=Operations.ReportDirectory!;
        var sourceRows=(ListView)report.FindName("RowList");
        await report.DirectoryReady;
        if(sourceRows.Items.Count!=50)throw new InvalidOperationException("来源首屏分页");
        var first=sourceRows.Items.Cast<Grid>().Select(x=>((DirectoryRow)x.Tag).Customer.Id).ToHashSet();
        Invoke((Button)report.FindName("NextPage"));
        await AwaitCenterState(()=>sourceRows.Items.Count>0 && sourceRows.Items.Cast<Grid>().All(x=>!first.Contains(((DirectoryRow)x.Tag).Customer.Id)),"来源名单下一页");
        Open("来源管理","来源明细");
        report=Operations.ReportDirectory!;
        await report.DirectoryReady;
        check(report.ReportScope==new DirectoryScope("首次来源",null) && ((ListView)report.FindName("RowList")).Items.Count==50,"首次来源共享名单且独立打开时恢复全部");

        int customer=int.Parse(store.Query("SELECT id FROM reporting_customer ORDER BY id LIMIT 1")[0][0]);
        store.AddTask(customer,"到期日核对",DateTime.Today.AddDays(2));
        store.AddTask(customer,"窗口外任务",DateTime.Today.AddDays(12));
        string day=DateTime.Today.AddDays(2).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        Open("今日工作台","近期跟进");Select(day);
        await CaptureCenter(Path.Combine(folder,"近期跟进日程.png"));
        Invoke(Cmd("查看对应任务"));
        await AwaitCenterState(()=>Operations.ActiveTab=="待跟进" && list.Items.Cast<ActivityItem>().Any(x=>x.Title=="到期日核对"),"日程定位跟进");
        if(list.Items.Cast<ActivityItem>().Any(x=>!x.Detail.StartsWith(day)))throw new InvalidOperationException("日期筛选超出范围");
        Open("数据分析","跟进进度");Select("2");Invoke(Cmd("查看对应任务"));
        await AwaitCenterState(()=>Operations.ActiveTab=="待跟进" && list.Items.Cast<ActivityItem>().Any(x=>x.Title=="窗口外任务"),"后续跟进统计下钻");
        check(list.Items.Cast<ActivityItem>().All(x=>string.CompareOrdinal(x.Detail[..10],DateTime.Today.ToString("yyyy-MM-dd"))>0),"跟进日程和进度统计按日期打开同一任务队列");

        store.Register(customer,Section.Deposit,"流水核实验收","待核实",DateTime.Today,120m,"USD");
        var reference=store.Query("SELECT ref FROM entry WHERE detail='流水核实验收'").Single()[0];
        Open("数据中心","业务流水");Select(reference);Invoke(Cmd("更新此笔业务状态"));
        ContentDialog? StatusDialog()=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,"更新业务状态"));
        await AwaitCenterState(()=>StatusDialog()!=null,"流水打开已有业务状态表单");
        var dialog=StatusDialog()!;
        Under<ComboBox>(dialog).Single(b=>Equals(b.Header,"新状态")).SelectedItem="已核实";
        Under<TextBox>(dialog).Single(b=>Equals(b.Header,"已核实金额")).Text="100";
        Under<TextBox>(dialog).Single(b=>Equals(b.Header,"外部流水号")).Text="QA-100";
        Under<TextBox>(dialog).Single(b=>Equals(b.Header,"差异原因")).Text="部分到账";
        Invoke(Under<Button>(dialog).First(b=>Equals(b.Content,dialog.PrimaryButtonText)));
        await AwaitCenterState(()=>!Operations.IsWorking && store.FindEntry(reference)?.ConfirmedMinor==10000,"保存准确单号的核实金额");
        await CaptureCenter(Path.Combine(folder,"业务流水核实.png"));
        Select(reference);Invoke(Cmd("打开客户"));
        await AwaitCenterState(()=>Customers.Visibility==Visibility.Visible && Equals(((PersonPicture)Customers.FindName("DetailAvatar")).Tag,customer),"流水定位客户主档");
        check(store.FindEntry(reference)?.AmountMinor==12000,"业务流水复用台账核实保留申报金额并定位客户");

        foreach(string account in new[]{"普通 A","普通 B"})
        {
            var input=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Data,"feed-"+account)).FullName;
            var file=Path.Combine(input,"batch.json");
            File.WriteAllText(file,"""[{"id":"qa-same-digest","phone":"+12025558981","body":"合成接收","direction":"收件","at":"2026-12-01T01:00:00Z"}]""");
            store.SetFeed(account,input);store.ProcessFeed(account,"普通 WS",input,file);store.SetFeed(account,"");
        }
        Open("系统管理","账号管理");Select("普通 B");Invoke(Cmd("管理本地接收"));
        await AwaitCenterState(()=>Operations.ActiveTab=="接收范围" && list.Items.Count==1 && ((ActivityItem)list.Items[0]).Key=="普通 B","账号进入自己的接收工作区");
        Invoke(Cmd("查看接收批次"));
        await AwaitCenterState(()=>Operations.ActiveTab=="处理批次" && list.Items.Count>0,"所选账号接收历史");
        var scoped=list.Items.Cast<ActivityItem>().ToArray();
        if(scoped.Any(r=>!r.Title.StartsWith("普通 B ·")))throw new InvalidOperationException("出现其他账号的批次");
        var digest=JsonSerializer.Deserialize<string[]>(scoped[0].Key)![1];
        Invoke(Cmd("全部账号"));
        await AwaitCenterState(()=>list.Items.Cast<ActivityItem>().Count(r=>JsonSerializer.Deserialize<string[]>(r.Key)![1]==digest)==2,"同一文件在不同账号保留独立批次");
        check(list.Items.Cast<ActivityItem>().Select(r=>r.Key).Distinct().Count()==list.Items.Count,"账号管理共用接收工作区且相同批次按账号区分");
    }
}
