using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private static IEnumerable<T> Under<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T match)yield return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Under<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    private static void Invoke(Button button)
    {
        var peer=FrameworkElementAutomationPeer.CreatePeerForElement(button);
        if(peer?.GetPattern(PatternInterface.Invoke) is not IInvokeProvider action)throw new InvalidOperationException("控件未提供 Invoke 模式："+button.Content);
        action.Invoke();
    }
    internal async Task CheckWorkflows(string docs)
    {
        if(Environment.GetCommandLineArgs().Contains("--private-category-check")){await CheckPrivateCategory(docs);return;}
        if(Environment.GetCommandLineArgs().Any(a=>a is "--third-media-check" or "--private-media-ui")){await CheckPrivateMedia(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--chat-notice-check")){await CheckChatNotices(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--private-desk-ui")){await CheckPrivateDesk(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--group-handling-check")){await GroupHandlingCheck(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--reading-links-check")){await ReadingLinksCheck(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--group-links-check")){await GroupLinksCheck(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--group-check")){await GroupControls(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--catalog-dialog-ui")){await CheckCatalogDialogue(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--directory-chat-check")){await CheckDirectoryChat(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--list-links-check")){await CheckListLinks(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--task-desk-check")){await CheckTaskDesk(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--due-visit-check")){await CheckDueVisit(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--first-customer-check")){await CheckFirstCustomer(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--ux-paths")){await CheckUxPaths(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--visual-check")){await CheckVisualSystem(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--sidebar-check")){await CheckSidebar(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--desktop-check")){await CheckDesktop(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--system-flow-check")){await CheckSystemFlow(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--ai-review-check")){await CheckAiReview(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--overview-check")){await CheckOverview(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--automation-links-check")){await CheckAutomationLinks(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--chat-live-check")){await CheckChatLive(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--chat-actions-check")){await CheckChatActions(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--bridge-contract-check")){await CheckBridgeContract(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--waha-check")){await CheckWahaBridge(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--monitor-login-check")){await CheckMonitorLogin(docs);return;}
    if(Environment.GetCommandLineArgs().Contains("--inbox-isolation-check")){await CheckInboxIsolation(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--workbench-check")){await CheckWorkbench(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--group-workbench-check")){await CheckGroupWorkbench(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--private-roles-check")){await CheckPrivateRoles(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--group-speech-check")){await CheckGroupSpeech(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--group-deposit-check")){await CheckGroupDeposits(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--analysis-links-check")){await CheckAnalysisLinks(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--business-flow-check")){await CheckBusinessFlow(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--customer-records-check")){await CheckCustomerRecords(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--customer-operations-check")){await CheckCustomerOperations(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--reader-layout-check")){await CheckReaderLayout(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--chat-workbench-check")){await CheckChatWorkbench(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--inbox-flow-check")){await CheckInboxFlow(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--workspace-actions-check")){await CheckWorkspaceActions(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--ledger-check")){await CheckLedgerRecords(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--table-actions-check")){await CheckTableActions(docs);return;}
        bool actionsOnly=Environment.GetCommandLineArgs().Contains("--check-center-actions");
        if(actionsOnly || Environment.GetCommandLineArgs().Contains("--check-centers")){await CheckCenters(docs,actionsOnly);return;}
        if(Environment.GetCommandLineArgs().Contains("--native-soak")){await Soak(docs);return;}
        if(Environment.GetCommandLineArgs().Contains("--directory-benchmark")){await BenchmarkDirectory(docs);return;}
        var log=new List<string>{"# 原生操作验收","","环境为当前 Windows x64 的独立临时演示库。操作经 WinUI 控件和对话框提交。",""};
        var cases=new List<object>();var elapsed=System.Diagnostics.Stopwatch.StartNew();
        Exception? failure=null;
        void Record(string name,bool passed,string actual,string exception="")
        {
            cases.Add(new{name,status=passed?"passed":"failed",elapsedMs=elapsed.ElapsedMilliseconds,
                expected=name,actual,reason=passed?"":actual,exception});elapsed.Restart();
        }
        void Assert(bool ok,string label){if(!ok)throw new InvalidOperationException(label);Record(label,true,"断言为真");log.Add("- 通过　"+label);}
        void Navigate(string name)=>NavigateModule(name);
        AppBarButton Command(string label)=>((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
        async Task Wait(Func<bool> complete,string label)
        {
            for(int i=0;i<60;i++){if(complete())return;await Task.Delay(50);}
            string details=OpenDialog() is ContentDialog active?string.Join(" / ",Under<TextBlock>((DependencyObject)active.Content).Select(x=>x.Text).Where(x=>x.Length>0)):"";
            throw new TimeoutException(label+" / "+((InfoBar)Operations.FindName("Feedback")).Message+" / "+details);
        }
        // The window's XamlRoot is briefly null while a dialog closes or the page swaps; treat that as "no dialog".
        ContentDialog? OpenDialog()=>XamlRoot==null?null:VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child))
            .FirstOrDefault(d=>Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
        async Task CheckImportAccount(string from,string to,bool confirm,string fixtureId)
        {
            var store=CrmStore.Current;
            var csv=Path.Combine(Path.GetDirectoryName(store.DatabasePath)!,fixtureId+".csv");
            File.WriteAllLines(csv,[
                "id,phone,body,direction,at",
                $"{fixtureId}-1,+14155550188,演示消息一,收件,2026-12-04T09:00:00Z",
                $"{fixtureId}-2,+14155550188,演示消息二,收件,2026-12-04T09:01:00Z"]);
            var accounts=(ComboBox)Operations.FindName("AccountPicker");
            accounts.SelectedItem=from;
            var firstRow=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var originalReader=Operations.ReadMessageHistoryFile;
            // Use the real parser, holding its enumerator between CSV records until the UI switches accounts.
            Operations.ReadMessageHistoryFile=async ()=>await Task.Run(()=>WorkspaceFiles.ReadRows(csv).Select((row,index)=>{
                if(index==0)
                {
                    firstRow.SetResult();
                    resume.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                }
                return row;
            }).ToList());
            try
            {
                if(!Equals(accounts.SelectedItem,from))throw new InvalidOperationException("发起账号选择失败");
                Invoke(Command("导入历史"));
                await firstRow.Task.WaitAsync(TimeSpan.FromSeconds(10));
                if(!accounts.IsEnabled)throw new InvalidOperationException("解析期间账号选择器被禁用");
                accounts.SelectedItem=to;
                if(!Equals(accounts.SelectedItem,to))throw new InvalidOperationException("解析期间切号失败");
                resume.SetResult();
                await Wait(()=>OpenDialog()!=null,"等待历史消息导入确认");
                var dialog=OpenDialog()!;
                var summary=Under<TextBlock>((DependencyObject)dialog.Content).Single(t=>t.Text.Contains("条私聊记录")).Text;
                var choice=confirm?dialog.PrimaryButtonText:dialog.CloseButtonText;
                Invoke(Under<Button>(dialog).First(b=>Equals(b.Content,choice)));
                await Wait(()=>OpenDialog()==null&&!Operations.IsWorking,"等待导入确认或取消完成");
                int Rows(string account)=>int.Parse(store.Query(
                    "SELECT COUNT(*) FROM message WHERE account=$p0 AND source_id IN ($p1,$p2)",
                    account,fixtureId+"-1",fixtureId+"-2").Single()[0]);
                var a=Rows("普通 A");var b=Rows("普通 B");
                var observation=$"{from} → {to}，{choice}；确认框「{summary}」；入库 普通 A={a}，普通 B={b}";
                bool correct=summary.StartsWith(from+" / 2 条",StringComparison.Ordinal)
                    && a==(confirm && from=="普通 A"?2:0) && b==(confirm && from=="普通 B"?2:0)
                    && Equals(accounts.SelectedItem,to);
                Assert(correct,observation);
            }
            finally
            {
                resume.TrySetResult();
                Operations.ReadMessageHistoryFile=originalReader;
            }
        }
        async Task SubmitMember()
        {
            await Wait(()=>Command("登记成员事件").IsEnabled,"等待成员操作恢复");
            Invoke(Command("登记成员事件"));
            await Wait(()=>OpenDialog()!=null,"等待成员录入框");
            var dialog=OpenDialog()!;
            var fields=Under<TextBox>((DependencyObject)dialog.Content).ToArray();
            foreach(var field in fields)field.Text=field.Header?.ToString() switch {
                "群组标识"=>"QA-G","可靠原始号码（国际格式）"=>"+1 (415) 555-0199","来源事件编号"=>"QA-event",_=>"QA-identity"};
            Invoke(Under<Button>(dialog).First(b=>b.Content as string==dialog.PrimaryButtonText));
            await Wait(()=>OpenDialog()==null&&!Operations.IsWorking,"等待事件提交");
            await Task.Delay(300);
        }
        try
        {
            await CheckMasterDirectory(docs);
            Assert(true,"主题默认导航正确，行末皇冠和火焰可添加和取消，相应分类同步增减");
            Assert(true,"打开详情时无需横向滚动即可点击两列标记，横滚后标记位置固定，纵滚后行号对齐");
            Assert(true,"主档姓名、资料、行末标记与本地 SQLCipher 一致，16 列 CSV 导出通过");
            Navigate("专用 WS");await Task.Delay(250);
            Invoke(Command("模拟成员与头像"));
            for (int retry=0;retry<150 && CrmStore.Current.Query("SELECT 1 FROM avatar a JOIN customer c ON c.id=a.customer_id WHERE c.phone=$p0","+14155550198").Length==0;retry++)
                await Task.Delay(100);
            var demoCustomer=CrmStore.Current.Customers().Single(c=>c.Number=="+14155550198");
            Navigate("客户运营中心");
            Customers.ShowProfile(demoCustomer.Id);
            Invoke((Button)Customers.FindName("DetailPhotoButton"));
            await Wait(()=>Customers.ActiveAvatarViewer?.Content is Grid viewerRoot &&
                ((TextBlock)viewerRoot.FindName("Dimensions")).Text.Contains("512 × 512"),"等待原图解码");
            var portraitRoot=(Grid)Customers.ActiveAvatarViewer!.Content;
            var originalButton=Under<Button>(portraitRoot).Single(b=>Equals(b.Content,"原始尺寸"));
            Invoke(originalButton);
            await Wait(()=>Math.Abs(((ScrollViewer)portraitRoot.FindName("Viewport")).ZoomFactor-1)<0.01,"切换至原始尺寸");
            var fullButton=(Button)portraitRoot.FindName("Full");
            Invoke(fullButton);
            await Wait(()=>Customers.ActiveAvatarViewer!.AppWindow.Presenter.Kind==Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen,"打开原图全屏");
            Invoke(Under<Button>(portraitRoot).Single(b=>Equals(b.Content,"关闭")));
            await Wait(()=>Customers.ActiveAvatarViewer==null,"关闭原图窗口");
            Assert(((PersonPicture)Customers.FindName("DetailAvatar")).Tag is int selected && selected==demoCustomer.Id,
                "模拟进群、后台头像任务、客户头像按钮、512 像素原图、原始尺寸、全屏和关闭后原客户上下文");
            Navigate("专用 WS");await Task.Delay(150);
            await SubmitMember();await SubmitMember();
            var store=CrmStore.Current;
            int Count(string table)=>int.Parse(store.Query("SELECT COUNT(*) FROM "+table+" WHERE account='专用 A' AND group_id='QA-G'")[0][0]);
            Assert(Count("member")==1&&Count("member_event")==1&&Count("member_notice")==1,"连续通过界面提交同一进群事件，两次投递只产生一条关系、事件和提醒");
            Assert(store.Customers().Count(c=>c.Number=="+14155550199")==1,"带区号的格式化号码只建立一份主档");
            Navigate("通知");await Task.Delay(120);
            var list=(ListView)Operations.FindName("Items");
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Detail.Contains("QA-G"));
            Invoke(Command("标记处理"));await Wait(()=>store.Query("SELECT handled FROM member_notice WHERE group_id='QA-G'")[0][0]=="1","标记处理");
            Assert(true,"通知中心提交已处理状态");
            Navigate("普通 WS");Operations.SelectDemoQuestion();await Task.Delay(120);
            var draft=(TextBox)Operations.FindName("ReplyDraft");draft.Text="周三联系 ✓";
            await Wait(()=>store.Query("SELECT body FROM draft WHERE account='普通 A' AND phone='+14155550101'").FirstOrDefault()?[0]=="周三联系 ✓","草稿写入当前会话");
            Invoke(Command("翻译"));
            var result=(TextBlock)Operations.FindName("ResultText");
            await Wait(()=>result.Text.Contains("周三的安排"),"对照译文");
            for(int i=0;i<3;i++)
            {
                Invoke(StyleStrip.Children.OfType<Button>().Single(b=>b.Tag.ToString()==i.ToString()));
                await Wait(()=>theme==i,"确认风格");
                if(draft.Text!="周三联系 ✓"||!result.Text.Contains("周三的安排"))throw new InvalidOperationException("风格切换后选择状态："+((ListView)Operations.FindName("Items")).SelectedItem+" / "+draft.Text+" / "+result.Text);
                for (int layout = 0; layout < 3; layout++)
                {
                    LayoutPicker.SelectedIndex = layout;
                    await Task.Delay(60);
                    var expected = layout switch { 0 => NavigationViewPaneDisplayMode.Top, 1 => NavigationViewPaneDisplayMode.Left, _ => NavigationViewPaneDisplayMode.LeftCompact };
                    Assert(theme == i && RenderedNavigationMode == expected && draft.Text == "周三联系 ✓" &&
                        result.Text.Contains("周三的安排") &&
                        ReadSetting("shell.theme", ThemeId.ChromaticPro) == (ThemeId)i &&
                        PreferredLayout((ThemeId)i) == (NavigationLayout)layout,
                        $"外观 {(ThemeId)i} 和导航 {(NavigationLayout)layout} 独立生效，保留草稿、译文和偏好");
                }
                LayoutPicker.SelectedIndex=(int)NavigationLayout.Top;
                Assert(true,"风格 "+i+" 保留当前消息、译文和草稿");
            }
            Navigate("客户运营中心");
            foreach(var b in ((Grid)Customers.FindName("CategoryTabs")).Children.OfType<Button>())
            {
                Invoke(b);await Task.Delay(50);
            }
            Assert(((TextBlock)Customers.FindName("SectionTitle")).Text=="入金台账","依次操作客户运营中心的七个内部分类");
            Navigate("普通 WS");Operations.SelectDemoQuestion();await Task.Delay(100);
            Assert(draft.Text=="周三联系 ✓","跨模块返回时恢复原会话草稿");
            await CheckImportAccount("普通 A","普通 B",true,"QA-import-A");
            await CheckImportAccount("普通 B","普通 A",true,"QA-import-B");
            await CheckImportAccount("普通 A","普通 B",false,"QA-import-cancel");
            Navigate("AI 智能中心");await Task.Delay(100);
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Title.StartsWith("职业")&&x.Title.Contains("摄影师"));
            Invoke(Command("修改后采纳"));await Wait(()=>OpenDialog()!=null,"等待修订建议");
            var review=OpenDialog()!;Under<TextBox>((DependencyObject)review.Content).First().Text="摄影记者";
            Invoke(Under<Button>(review).First(b=>b.Content as string==review.PrimaryButtonText));
            await Wait(()=>store.Customers().Single(c=>c.Id==6).Profession=="摄影记者","应用修订建议");
            await Wait(()=>OpenDialog()==null&&!Operations.IsWorking,"关闭审核框并完成列表刷新");
            Assert(store.History(6).Any(r=>r[1].Contains("人工修订")),"通过 AI 审核修改建议，补入空字段并留下来源");
            Navigate("跟进任务");await Task.Delay(150);
            Invoke(Command("安排跟进"));await Wait(()=>OpenDialog()!=null,"等待跟进任务表单");
            var task=OpenDialog()!;Under<TextBox>((DependencyObject)task.Content).Single(b=>Equals(b.Header,"跟进事项")).Text="验收回访";
            Invoke(Under<Button>(task).First(b=>b.Content as string==task.PrimaryButtonText));
            await Wait(()=>OpenDialog()==null&&!Operations.IsWorking,"关闭跟进表单");
            await Wait(()=>list.Items.OfType<ActivityItem>().Any(x=>x.Title=="验收回访"),"任务刷新");
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Title=="验收回访");Invoke(Command("标记完成"));
            await Wait(()=>store.Query("SELECT done FROM task WHERE title='验收回访'").Single()[0]=="1","完成任务");
            Assert(true,"跟进任务可从表单创建并标记完成");
            void SelectTab(string caption)
            {
                var b=((StackPanel)Operations.FindName("Tabs")).Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>().Single(x=>Equals(x.Content,caption));
                if(b.IsChecked!=true)((IToggleProvider)FrameworkElementAutomationPeer.CreatePeerForElement(b).GetPattern(PatternInterface.Toggle)).Toggle();
            }
            bool HasCommand(string caption)=>((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Any(b=>b.Label==caption);
            SelectTab("已完成");
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Title=="验收回访");
            Invoke(Command("重新打开"));
            await Wait(()=>store.Query("SELECT done FROM task WHERE title='验收回访'").Single()[0]=="0","重新打开任务");
            Navigate("今日工作台");
            await Wait(()=>((Grid)Operations.FindName("QueueCards")).Children.Count==4,"工作台待办卡");
            await Task.Delay(300);UpdateLayout();
            await SaveWindowImage(Path.Combine(docs,"module-workbench.png"));
            Invoke((Button)((Grid)Operations.FindName("QueueCards")).Children[0]);
            await Wait(()=>HasCommand("调整日期") && list.Items.OfType<ActivityItem>().Any(x=>x.Title=="验收回访"),"从工作台到到期任务");
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Title=="验收回访");
            Invoke(Command("调整日期"));await Wait(()=>OpenDialog()!=null,"跟进改期表单");
            var changeDate=OpenDialog()!;
            Under<CalendarDatePicker>(changeDate).Single().Date=DateTimeOffset.Now.AddDays(2);
            Invoke(Under<Button>(changeDate).First(b=>Equals(b.Content,changeDate.PrimaryButtonText)));
            await Wait(()=>OpenDialog()==null && !Operations.IsWorking && list.Items.OfType<ActivityItem>().All(x=>x.Title!="验收回访"),"改期后移出到期队列");
            Assert(true,"工作台待办卡进入到期队列，已完成任务可重新打开，改期后队列同步更新");
            Navigate("普通 WS");SelectTab("会话总览");
            await Wait(()=>HasCommand("打开会话") && list.Items.Count>0,"会话汇总");
            var phone=list.Items.OfType<ActivityItem>().First().Key;
            Assert(list.Items.OfType<ActivityItem>().Select(x=>x.Key).Distinct().Count()==list.Items.Count,"会话按当前账号和对方号码合并");
            Invoke(Command("打开会话"));
            await Wait(()=>Equals(((ComboBox)Operations.FindName("Conversation")).SelectedItem,phone)&&HasCommand("翻译"),"打开所选会话");
            Navigate("数据分析");SelectTab("群组覆盖");
            var coverage=list.Items.OfType<ActivityItem>().First();
            var groupKey=System.Text.Json.JsonSerializer.Deserialize<string[]>(coverage.Key)!;
            list.SelectedItem=coverage;Invoke(Command("查看本群成员"));
            await VerifyCoverageRoster(groupKey);
            Assert(true,"群组覆盖下钻仅显示选定账号和群的成员");
            Navigate("来源管理");SelectTab("首次来源");
            var source=list.Items.OfType<ActivityItem>().First();
            list.SelectedItem=source;Invoke(Command("查看来源明细"));
            await Wait(()=>HasCommand("全部来源") && Operations.ReportDirectory?.ReportScope?.Bucket==source.Key && ((ListView)Operations.ReportDirectory.FindName("RowList")).Items.Count>0,"首次来源明细");
            Assert(Under<TextBlock>((StackPanel)Operations.ReportDirectory!.FindName("FilterSummary")).Any(t=>t.Text.Contains(source.Key)),"首次来源统计定位对应归属明细");
            Navigate("数据分析");SelectTab("跟进进度");
            Assert(list.Items.OfType<ActivityItem>().Any(x=>x.Title=="后续跟进"),"跟进改期同步反映在数据分析");
            var modules=PrimaryNav.MenuItems.OfType<NavigationViewItem>().ToArray();
            Assert(modules.Length==9 && modules.Select(item=>ModuleIcon.GetDesign(item.Icon)).Distinct().Count()==9
                && modules.All(item=>item.Icon is PathIcon {Data:not null}),"九个业务中心各有可辨识的原生矢量图标");
            SelectTab("业务走势");
            var trend=(BusinessTrendView)Operations.FindName("WeeklyTrend");
            var monday=DateTime.Today.AddDays(-((int)DateTime.Today.DayOfWeek+6)%7);
            for(int week=1;week<=7;week++)
                foreach(int day in new[]{0,2,4,6})
                    for(int n=0;n<(week+day*week)%5;n++)
                        store.Register(1,Section.Stock,"图表验收","跟进中",monday.AddDays(-7*week+day),null,"");
            trend.Refresh();await Task.Delay(200);UpdateLayout();
            var plot=(Canvas)trend.FindName("Plot");
            var candles=plot.Children.OfType<Button>().ToArray();
            Assert(trend.Visibility==Visibility.Visible && candles.Length==8,"业务走势按周绘制八根可选择的 K 线");
            Invoke(candles[3]);await Task.Delay(80);
            var weekTitle=(TextBlock)trend.FindName("WeekTitle");
            Assert(weekTitle.Text.StartsWith(monday.AddDays(-28).ToString("MM.dd")),"点击 K 线可查看对应周的开高低收");
            var period=(ComboBox)trend.FindName("Period");period.SelectedIndex=0;
            ((ComboBox)trend.FindName("Kind")).SelectedIndex=1;
            Assert(plot.Children.OfType<Button>().Count()==4,"周期及登记类型筛选可刷新图表");
            period.SelectedIndex=1;
            ((ComboBox)trend.FindName("Kind")).SelectedIndex=0;
            await Task.Delay(300);UpdateLayout();
            await SaveWindowImage(Path.Combine(docs,"weekly-business-chart.png"));
            Navigate("数据中心");SelectTab("业务流水");await Wait(()=>HasCommand("筛选流水"),"打开业务流水");
            Invoke(Command("筛选流水"));await Wait(()=>OpenDialog()!=null,"流水筛选框");
            var journalFilter=OpenDialog()!;
            Under<ComboBox>(journalFilter).First(b=>Equals(b.Header,"业务类型")).SelectedItem="入金";
            Invoke(Under<Button>(journalFilter).First(b=>Equals(b.Content,journalFilter.PrimaryButtonText)));
            await Wait(()=>OpenDialog()==null && HasCommand("清除筛选"),"入金流水筛选");
            Assert(list.Items.Count>0 && list.Items.OfType<ActivityItem>().All(x=>x.Title.StartsWith("入金")),"数据中心业务流水按类型筛选");
            var csv=Path.Combine(docs,"journal-check.csv");
            var pick=Operations.JournalDestination;
            try
            {
                Operations.JournalDestination=_=>Task.FromResult<string?>(csv);
                Invoke(Command("导出当前流水"));await Wait(()=>File.Exists(csv)&&!Operations.IsWorking,"导出当前流水");
                var exported=WorkspaceFiles.Read(csv);
                Assert(exported.Count==list.Items.Count && exported.All(row=>row["类型"]=="入金" && row.ContainsKey("已核实金额")),"流水导出与当前筛选一致，申报与已核实金额独立");
            }
            finally{Operations.JournalDestination=pick;}
            Navigate("今日工作台");await Task.Delay(60);
            var cards=(Grid)Operations.FindName("QueueCards");
            Invoke((Button)cards.Children[2]);await Wait(()=>HasCommand("标记处理"),"群组通知入口");
            Assert(list.Items.Count==int.Parse(store.Query("SELECT count(*) FROM member_notice n JOIN member_event e USING(account,group_id,event_id) JOIN current_customer c ON c.id=e.customer_id WHERE n.handled=0").Single()[0]),"工作台打开全部未处理群通知");
            // The synthetic workspace has no failed source by default; give one account a real malformed batch to recover.
            var failedFeed=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Data,"接收失败验收")).FullName;
            store.SetFeed("普通 B",failedFeed);
            File.WriteAllText(Path.Combine(failedFeed,"broken.json"),"[");
            store.FailFeed("普通 B","broken.json · JSON 格式错误。",Path.Combine(failedFeed,"broken.json"),failedFeed);
            Navigate("今日工作台");await Task.Delay(60);
            Invoke((Button)cards.Children[3]);await Wait(()=>HasCommand("恢复或重试"),"失败接收来源");
            Assert(list.Items.Count==int.Parse(store.Query("SELECT count(*) FROM feed_state WHERE state='失败'").Single()[0]),"失败接收来源与实际失败账号数量一致");
            Navigate("今日工作台");await Task.Delay(60);
            Invoke((Button)cards.Children[1]);await Wait(()=>HasCommand("安排人工跟进"),"审核与人工跟进");
            var linked=store.Query("SELECT s.id,c.id FROM suggestion s JOIN message m ON m.id=s.message_id JOIN reporting_customer c ON c.phone=m.phone WHERE s.status='待审核' ORDER BY s.id LIMIT 1").Single();
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key==linked[0]);
            Invoke(Command("安排人工跟进"));await Wait(()=>OpenDialog()!=null,"建议跟进表单");
            var followForm=OpenDialog()!;
            var person=(ComboBoxItem)Under<ComboBox>(followForm).First(b=>Equals(b.Header,"关联主档")).SelectedItem;
            Assert(person.Tag.ToString()==linked[1],"从待审核建议安排跟进时自动选择来源客户");
            Invoke(Under<Button>(followForm).First(b=>Equals(b.Content,followForm.CloseButtonText)));
            await Wait(()=>OpenDialog()==null&&!Operations.IsWorking,"关闭建议跟进");
            var db=new CrmStore(Path.GetDirectoryName(store.DatabasePath)!);
            Assert(db.Query("SELECT body FROM draft WHERE account='普通 A' AND phone='+14155550101'")[0][0]=="周三联系 ✓","重新打开资料库后可读取原账号草稿");
            foreach(string n in new[]{"今日工作台","数据分析","数据中心","采集任务","系统管理","AI 智能中心","跟进任务"})
            // 采集任务 is a page of the 自动化 center and carries the center's title.
            { Navigate(n);await Task.Delay(60);var shown=((TextBlock)Operations.FindName("Heading")).Text;var title=n=="采集任务"?"自动化":n;
              Assert(shown==title,shown==title?n+" 正常打开":n+" 正常打开（实际标题「"+shown+"」）");}
            Navigate("客户运营中心");
            var windowId=Microsoft.UI.Win32Interop.GetWindowIdFromWindow(App.WindowHandle);
            var window=Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
            var categories=(Grid)Customers.FindName("CategoryTabs");
            var buttons=categories.Children.OfType<Button>().ToArray();
            async Task ResizeClient(int width,int height)
            {
                var size=new Windows.Graphics.SizeInt32((int)Math.Ceiling(width*XamlRoot.RasterizationScale),
                    (int)Math.Ceiling(height*XamlRoot.RasterizationScale));
                window.Show(false);
                if(window.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter && presenter.State!=Microsoft.UI.Windowing.OverlappedPresenterState.Restored)presenter.Restore(false);
                for(int attempt=0;attempt<3;attempt++){window.ResizeClient(size);await Task.Delay(150);if(Math.Abs(ActualWidth-width)<20)break;}
                UpdateLayout();
            }
            bool FillsRow(Button[] row)
            {
                double occupied=row.Sum(b=>b.ActualWidth)+(row.Length-1)*categories.ColumnSpacing;
                return Math.Abs(occupied-categories.ActualWidth)<=row.Length &&
                    row.Max(b=>b.ActualWidth)-row.Min(b=>b.ActualWidth)<=2;
            }
            await ResizeClient(1280,850);
            for(int style=0;style<3;style++)
            {
                StylePicker.SelectedIndex=style;
                await Wait(()=>categories.ColumnDefinitions.Count==7 && FillsRow(buttons),"七分类等宽");
                Assert(((ComboBox)Customers.FindName("CompactCategories")).SelectedIndex==6,"风格 "+style+" 在宽内容区七项等宽铺满，保留当前入金分类");
            }
            StylePicker.SelectedIndex=1;await ResizeClient(820,740);
            await Task.Delay(200);
            UpdateLayout();
            await Wait(()=>categories.RowDefinitions.Count==2 && FillsRow(buttons[..4]) && FillsRow(buttons[4..]),
                $"四加三布局 {categories.ActualWidth} / {categories.RowDefinitions.Count} / {string.Join(",",buttons.Select(b=>b.ActualWidth))}");
            Assert(buttons.Take(4).All(b=>Grid.GetRow(b)==0) && buttons.Skip(4).All(b=>Grid.GetRow(b)==1),"中等宽度分两排，四项和三项分别铺满");
            await ResizeClient(600,640);await Wait(()=>StylePicker.Visibility==Visibility.Visible,"窄窗口布局");
            Assert(((ComboBox)Customers.FindName("CompactCategories")).Visibility==Visibility.Visible,"窄窗口可使用紧凑风格和客户分类选择器");
            var compact=(ComboBox)Customers.FindName("CompactCategories");compact.SelectedIndex=0;
            await Wait(()=>((TextBlock)Customers.FindName("SectionTitle")).Text=="客户名册","紧凑选择器切换分类");
            Customers.OpenMaster(1);
            var oldBanner=(FeedNotice.IsOpen,FeedNotice.Message);
            FeedNotice.Message="合成退群提醒 1\n合成退群提醒 2\n合成退群提醒 3";
            FeedNotice.IsOpen=true;
            await WaitForFlagLayout(1);
            var pane=(Border)Customers.FindName("DetailPane");
            var narrowFlag=VisibleFlag(1,Section.Vip);
            var narrowHot=VisibleFlag(1,Section.Active);
            var note=(TextBox)Customers.FindName("DetailNotes");
            var oldNote=note.Text;
            note.Text="未保存的跟进备注";
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(narrowFlag);
            var toggle=(IToggleProvider)peer.GetPattern(PatternInterface.Toggle);
            bool wasVip=narrowFlag.IsChecked==true;
            toggle.Toggle();
            await Task.Delay(60);
            Assert(pane.Visibility==Visibility.Visible && Grid.GetRow(pane)==1 && narrowFlag.IsChecked!=wasVip &&
                note.Text=="未保存的跟进备注" && narrowHot.IsLoaded,"窄窗口详情在列表下方，标记可点击并保留备注草稿");
            toggle.Toggle();
            note.Text=oldNote;
            await SaveWindowImage(Path.Combine(docs,"master-sample","compact-details.png"));
            FeedNotice.Message=oldBanner.Message;
            FeedNotice.IsOpen=oldBanner.IsOpen;
            await ResizeClient(1360,900);await Wait(()=>StyleStrip.Visibility==Visibility.Visible && categories.ColumnDefinitions.Count==7,"宽窗口布局");
            Navigate("系统管理");await Task.Delay(90);
            var settings=Operations.SettingsCenter;
            var filter=(TextBox)settings.FindName("Filter");
            filter.Text="布局";
            var groups=(ListView)settings.FindName("Groups");
            await Wait(()=>groups.Items.Count==1 && ((TextBlock)settings.FindName("Title")).Text=="外观与导航","等待设置搜索结果");
            Assert(groups.Items.Count==1 && ((TextBlock)settings.FindName("Title")).Text=="外观与导航","设置搜索定位真实导航配置");
            ((ComboBox)settings.FindName("Modes")).SelectedIndex=(int)NavigationLayout.Compact;
            Assert(RenderedNavigationMode==NavigationViewPaneDisplayMode.LeftCompact && theme==1,"设置中心的布局选择立即作用于原生导航");
            ((ComboBox)settings.FindName("Themes")).SelectedIndex=(int)ThemeId.FluentAurora;
            Assert(theme==0 && RenderedNavigationMode==NavigationViewPaneDisplayMode.Top,"设置中心切换外观恢复该主题已选导航");
            filter.Text="";
            LayoutPicker.SelectedIndex=(int)NavigationLayout.Top;
            StylePicker.SelectedIndex=(int)ThemeId.ChromaticPro;
            var extra=Enumerable.Range(0,65).Select(i=>("+12025552"+i.ToString("000"),"分页验收"+i.ToString("00"))).ToArray();
            store.ImportCustomers(extra);
            Navigate("客户运营中心");
            Customers.RefreshDirectory();
            var search=(TextBox)Customers.FindName("SearchBox");
            search.Text="分页验收";
            var directory=(ListView)Customers.FindName("RowList");
            await Wait(()=>directory.Items.Count==50 && ((TextBlock)Customers.FindName("CountText")).Text.Contains("65"),"等待 65 位合成客户筛选");
            Assert(directory.Items.Count==50,"筛选结果只创建当前页 50 行");
            Invoke((Button)Customers.FindName("NextPage"));
            await Wait(()=>directory.Items.Count==15,"末页 15 行");
            StylePicker.SelectedIndex=(int)ThemeId.FluentAurora;
            Assert(directory.Items.Count==15 && search.Text=="分页验收","主题切换保留客户页码与筛选");
            search.Text="";StylePicker.SelectedIndex=(int)ThemeId.ChromaticPro;
            StylePicker.SelectedIndex=(int)ThemeId.FluentAurora;
            LayoutPicker.SelectedIndex=(int)NavigationLayout.Left;
            var links=PrimaryNav.MenuItems.OfType<NavigationViewItem>().ToArray();
            void Sidebar(string name)=>NavigateModule(name);
            Assert(links.Length==9 && PrimaryNav.FooterMenuItems.Count==0 && links.All(x=>x.Visibility==Visibility.Visible),"九个中心在同一列，所有旧快捷地址均可通过所属中心访问");
            Sidebar("分类视图");await Wait(()=>HasCommand("查看名单"),"客户分类");
            SelectTab("身份标签");
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key=="VIP");
            Invoke(Command("查看名单"));
            await Wait(()=>HasCommand("返回分类") && Operations.ReportDirectory is {} report && ((ListView)report.FindName("RowList")).Items.Count>0,"分类下钻");
            Assert(((ListView)Operations.ReportDirectory!.FindName("RowList")).Items.Count==int.Parse(store.Query("SELECT count(*) FROM reporting_customer WHERE vip=1").Single()[0]),"分类视图 VIP 名单与实际标记一致");
            Sidebar("GPT 助手");await Wait(()=>((ScrollViewer)Operations.FindName("AssistantPanel")).Visibility==Visibility.Visible,"运营问答");
            ((TextBox)Operations.FindName("AssistantQuestion")).Text="今天的运营简报";
            Invoke((Button)Operations.FindName("AskAssistant"));
            await Wait(()=>((TextBlock)Operations.FindName("AssistantAnswer")).Text.Contains("工作区简报"),"生成本地简报");
            Assert(((Button)Operations.FindName("CopyAnswer")).IsEnabled,"运营助手从当前数据生成可复制答复");
            Sidebar("系统设置");await Wait(()=>Operations.SettingsCenter.Visibility==Visibility.Visible,"侧栏系统设置");
            filter.Text="启动";await Wait(()=>groups.Items.Count==1,"启动配置");
            var start=(ComboBox)settings.FindName("StartupPage");
            start.SelectedItem="本地自动化";((ToggleSwitch)settings.FindName("BackgroundRules")).IsOn=false;
            Invoke((Button)settings.FindName("SaveStartupOptions"));await Wait(()=>store.Preference("shell.start","")=="本地自动化","保存启动与后台策略");
            Assert(store.Preference("automation.background","")=="off","系统设置可保存启动页并暂停后台规则");
            Sidebar("本地自动化");await Wait(()=>HasCommand("新建规则"),"自动化规则");
            Assert(((ScrollViewer)Operations.FindName("RecordEmpty")).Visibility==Visibility.Visible &&
                ((TextBlock)Operations.FindName("RecordEmptyTitle")).Text=="还没有本地规则","规则为空时给出新建说明");
            Invoke(Command("新建规则"));await Wait(()=>OpenDialog()!=null,"规则表单");
            var rule=OpenDialog()!;Under<TextBox>(rule).Single(x=>Equals(x.Header,"跟进事项")).Text="侧栏验收规则";
            Invoke(Under<Button>(rule).First(b=>Equals(b.Content,rule.PrimaryButtonText)));
            await Wait(()=>OpenDialog()==null&&!Operations.IsWorking&&HasCommand("预览命中"),"保存规则");
            Assert(((ScrollViewer)Operations.FindName("RecordEmpty")).Visibility==Visibility.Collapsed,"新建规则后收起空态");
            Invoke(Command("预览命中"));await Wait(()=>OpenDialog()!=null || VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(),"预览命中");
            await Task.Delay(150);
            var preview=VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).First(d=>Equals(d.CloseButtonText,"关闭"));
            Invoke(Under<Button>(preview).First(b=>Equals(b.Content,"关闭")));await Wait(()=>!Operations.IsWorking,"关闭预览");
            Invoke(Command("启用"));await Wait(()=>!Operations.IsWorking&&store.Query("SELECT enabled FROM local_rule WHERE title='侧栏验收规则'").Single()[0]=="1","启用规则");
            Invoke(Command("立即执行"));await Wait(()=>!Operations.IsWorking && store.Query("SELECT id FROM task WHERE title='侧栏验收规则'").Length>0,"生成跟进");
            SelectTab("执行记录");Assert(list.Items.Count>0 && list.Items.OfType<ActivityItem>().Any(x=>x.Title.Contains("侧栏验收规则")),"规则创建跟进并留下逐条执行记录");
            LayoutPicker.SelectedIndex=(int)NavigationLayout.Compact;
            Assert(links.All(x=>x.Visibility==Visibility.Visible),"紧凑侧栏保留全部中心入口");
            LayoutPicker.SelectedIndex=(int)NavigationLayout.Left;
            Sidebar("分类视图");await Task.Delay(200);UpdateLayout();
            await SaveWindowImage(Path.Combine(docs,"sidebar-functions.png"));
            StylePicker.SelectedIndex=(int)ThemeId.ChromaticPro;LayoutPicker.SelectedIndex=(int)NavigationLayout.Top;
            Assert(true,"恢复宽窗口后显示三套风格入口");
            await CheckBackupScreen(Assert);
            await CheckRoutes(docs,Assert);
            Navigate("客户运营中心");
            var flagLog=Path.Combine(docs,"flag-rounds.txt");
            for(int round=1;round<=10;round++){
                try{await CheckCustomerFlags();File.AppendAllText(flagLog,round+" PASS"+Environment.NewLine);}
                catch(Exception error){File.AppendAllText(flagLog,round+" FAIL "+error+Environment.NewLine);throw;}
            }
            Assert(true,"十轮热聊与 VIP 双向操作、命中及数据库一致");
        }
        catch(Exception e){failure=e;Record(e.TargetSite?.Name??"原生套件",false,e.Message,e.ToString());log.Add("- 失败　"+e);throw;}
        finally{
            File.WriteAllLines(Path.Combine(docs,"native-ui-results.md"),log);
            var result=new{schema=1,complete=failure==null,processExitCode=failure==null?0:1,errorFile=failure==null?"":"design/preview-error.txt",
                summary=new{total=cases.Count,passed=cases.Count-(failure==null?0:1),failed=failure==null?0:1},cases};
            var path=Path.Combine(docs,"native-result.json");
            File.WriteAllText(path+".tmp",System.Text.Json.JsonSerializer.Serialize(result));File.Move(path+".tmp",path,true);
        }
    }
}
