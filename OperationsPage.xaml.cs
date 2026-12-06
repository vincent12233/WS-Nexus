using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace WSNexus;

public sealed record ActivityItem(string Key,string Title,string Detail)
{
    public string Status {get;init;}="";
    internal string? DueDay {get;init;}
    internal string? EntryReference {get;init;}
    internal string? SourceBody {get;init;}
    internal ChatLocation? ReviewSource {get;init;}
    internal AnalysisSlice? MetricScope {get;init;}
    internal int? OwnerId {get;init;}
    public string PeopleMetric {get;init;}="";
    public string CountMetric {get;init;}="";
    public string AmountMetric {get;init;}="";
    public Visibility AmountVisibility=>AmountMetric.Length>0?Visibility.Visible:Visibility.Collapsed;
}
public sealed partial class OperationsPage : UserControl
{
    private string module="",tab="";
    private bool configuring,busy;
    private readonly Dictionary<string,string> lastTab=new();
    private readonly Dictionary<string,string> lastAccount=new();
    private CrmStore Store=>CrmStore.Current;
    private string Account=>AccountPicker.SelectedItem as string??"";
    internal bool IsWorking=>busy || taskRead!=null;
    internal WorkspaceSettings SettingsCenter => Preferences;
    internal event Action<int,string>? ListProfileRequested;
    internal event Action<int>? CreatedProfileRequested;
    internal event Action<int,string,string,Action>? ProfileWithReturnRequested;
    internal event Action<string>? ModuleRequested;
    internal PrivateDesk MessageInbox=>LiveChats;
    internal string InboxTitle=>LiveChats.InboxTitle;
    internal event Action<bool>? ChatAreaChanged;
    internal event Action? PageChanged;
    internal string CurrentPageTitle=>tab.Length==0 || Heading.Text==tab?Heading.Text:Heading.Text+" / "+tab;
    public OperationsPage()
    {
        InitializeComponent();
        LiveChats.ProfileRequested+=id=>ListProfileRequested?.Invoke(id,"返回当前私聊");
        LiveChats.ChatAreaChanged+=shown=>ChatAreaChanged?.Invoke(shown);
        LiveChats.Back+=()=>{
            if(tab=="多账号收件箱")ModuleRequested?.Invoke("运营总览");
            else{ClosePrivateDesk();RefreshAfterFeed();}
        };
        LiveChats.RecordsRequested+=(page,owner)=>{
            if(owner.Length>0)lastAccount["普通 WS"]=owner;
            CenterPageRequested?.Invoke(page);
        };
        defaultRecordTemplate=Items.ItemTemplate;
        WeeklyTrend.DetailsRequested+=(scope,label)=>OpenAnalysisDetail(scope,false,label);
        WeeklyTrend.WeekReportRequested+=VisitWeeklyReport;
        InboxFilter.SelectedIndex=0;
        JournalScope.SelectedIndex=0;
        SizeChanged+=(_,_)=>{LayoutReader();SizeCenter();};
        Preferences.NavigateRequested+=(route,target)=>{
            lastTab[route]=target;
            if (route==module) Display(route); else ModuleRequested?.Invoke(route);
        };
    }

    private void PrivateEntryClick(object sender,RoutedEventArgs e)=>ShowPrivateDesk();
    internal void ShowPrivateDesk()
    {
        if(module!="普通 WS")return;
        LiveChats.Visibility=Visibility.Visible;WorkSurface.Visibility=ContextPane.Visibility=Visibility.Collapsed;
        bool defaultInbox=tab=="多账号收件箱";
        LiveChats.SetBackLabel(defaultInbox?"返回运营总览":"返回"+tab);
        LiveChats.Enter(defaultInbox?lastAccount.GetValueOrDefault("普通 WS",""):Account,useSourceAccount:!defaultInbox);
    }
    private void ClosePrivateDesk()
    {
        if(LiveChats.Visibility!=Visibility.Visible)return;
        LiveChats.Leave();LiveChats.Visibility=Visibility.Collapsed;WorkSurface.Visibility=Visibility.Visible;
        SizeCenter();
    }
    internal void Display(string name,string? title=null)
    {
        ClearReviewLinks();LeaveWorkspace();analysisLevel=null;analysisKey=null;
        center=title??"";
        adminAccount=requestedAdminAccount;
        module=name;inboxPage=0;sourceFilter=requestedSource;selectedSegment=null;distributionScope=null;
        feedAccount=name=="采集任务"?requestedFeedAccount:null;
        reviewScope=name=="AI 智能中心"?requestedReview:null;
        chatTaskScope=name=="跟进任务"?requestedChatTasks:null;
        InboxPageIcon.Visibility=module=="普通 WS"?Visibility.Visible:Visibility.Collapsed;
        taskView=requestedTaskView??new();resetTaskCursor=true;
        taskScope=name=="跟进任务"?requestedTaskScope:default;
        taskEntry=name=="跟进任务"?requestedTaskEntry:null;
        taskRun=name=="跟进任务"?requestedRun:null;
        sourceRun=name=="本地自动化"?requestedSourceRun:null;
        configuring=true;
        string[] names=module switch {
            "分类视图"=>["运营阶段","渠道","城市","身份标签","自定义名单"],"手机号登记"=>["号码台账"],"GPT 助手"=>["运营问答"],"本地自动化"=>["规则","执行记录","接收范围"],"系统设置"=>["工作区设置"],
            "来源管理"=>["首次来源","来源明细"],"账号管理"=>["账号管理"],"今日工作台"=>["待办总览","工作摘要","近期跟进"],"专用 WS"=>["群目录","成员关系","进退动态","阅读统计","身份核对"],
            "普通 WS"=>["私聊记录","会话总览","待关联"],"跟进任务"=>["待跟进","已到期","已完成"],"采集任务"=>["接收范围","处理批次","接收失败"],"通知"=>["待处理","已处理"],
            "AI 智能中心"=>["待审核","审核历史"],"数据分析"=>["业务走势","客户分布","群组覆盖","首次来源","业务转化","入金汇总","群组入金明细","跟进进度"],
            "数据中心"=>["客户资料","业务流水","封存档案","加密备份","私聊保留"],"系统管理"=>["工作区设置","账号管理","排除号码","操作记录"],_=>[]};
        tab=lastTab.GetValueOrDefault(module,names.FirstOrDefault()??"");
        overviewDetail=requestedOverview is {} queue && OverviewPages[(int)queue].Route==module && (OverviewPages[(int)queue].Tab==tab || queue==OverviewQueue.Notices && tab=="已处理")?queue:null;
        if(overviewDetail==OverviewQueue.Tasks)taskScope=(overview.Period,null);
        if(overviewDetail==OverviewQueue.Feed)feedAccount=overview.FeedAccount;
        PrivateEntry.Visibility=module=="普通 WS"?Visibility.Visible:Visibility.Collapsed;
        Heading.Text=title??(module=="普通 WS"?"消息工作台":module);
        AssistantPageIcon.Visibility=module is "AI 智能中心" or "GPT 助手" ? Visibility.Visible : Visibility.Collapsed;
        AutomationPageIcon.Visibility=module is "采集任务" or "本地自动化" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPageIcon.Visibility=module is "系统管理" or "系统设置" ? Visibility.Visible : Visibility.Collapsed;
        AnalyticsPageIcon.Visibility=module=="数据分析" ? Visibility.Visible : Visibility.Collapsed;
        var privateRecords=module=="普通 WS";
        Grid.SetRow(AccountScope,privateRecords?2:0);
        Grid.SetColumnSpan(AccountScope,privateRecords?1:2);
        AccountScope.HorizontalAlignment=privateRecords?HorizontalAlignment.Left:HorizontalAlignment.Right;
        Grid.SetColumn(RecordTools,privateRecords?1:0);
        Grid.SetColumnSpan(RecordTools,privateRecords?1:2);
        AccountPicker.Header=privateRecords?"记录账号":"本地账号";
        Commands.HorizontalAlignment=privateRecords?HorizontalAlignment.Left:HorizontalAlignment.Stretch;
        AccountPicker.Items.Clear();
        var previous=lastAccount.GetValueOrDefault(module,privateRecords?Store.Preference("inbox.assistant.last",""):"");
        if(privateRecords){
            var third=Store.IsThirdParty(previous);
            ((AssistantNameConverter)Resources["RecordAssistantNames"]).Names=Store.AssistantAccounts().Where(a=>a.ThirdParty==third).ToDictionary(a=>a.Key,a=>a.Label);
            AccountPicker.ItemTemplate=(DataTemplate)Resources["RecordAssistantLabel"];
        }else AccountPicker.ItemTemplate=null;
        AccountPicker.Visibility=module is "普通 WS" or "专用 WS"?Visibility.Visible:Visibility.Collapsed;
        if(AccountPicker.Visibility==Visibility.Visible)
        {
            var accounts=privateRecords?((AssistantNameConverter)Resources["RecordAssistantNames"]).Names.Keys.ToArray():Store.Query("SELECT name FROM account WHERE kind=$p0 AND name NOT IN(SELECT name FROM disabled_account) ORDER BY name",module).Select(r=>r[0]).ToArray();
            foreach(var account in accounts)AccountPicker.Items.Add(account);
            AccountPicker.SelectedItem=accounts.Contains(previous)?previous:accounts.FirstOrDefault();
        }
        if(AccountPicker.Visibility==Visibility.Visible)AccountDisplayed?.Invoke(Account);
        Tabs.Children.Clear();
        bool businessTabs=center=="业务管理" && (module=="跟进任务" || (module=="数据中心" && tab=="业务流水"));
        foreach(string value in businessTabs?new[]{"业务流水","待跟进","已到期","已完成"}:names)
        {
            var b=new ToggleButton{Content=value,IsChecked=tab==value};
            b.Checked+=(_,_)=>{
                if(configuring || tab==value)return;
                if(businessTabs && (module=="数据中心" || value=="业务流水")){
                    if(value=="业务流水" && taskEntry!=null)ReturnToJournal(taskEntry.Reference);
                    else CenterPageRequested?.Invoke(CenterPage.Find(value=="业务流水"?"数据中心":"跟进任务",value));
                    return;
                }
                if(module!="采集任务")adminAccount=null;
                ClearReviewLinks();LeaveWorkspace();overviewDetail=null;analysisLevel=null;analysisKey=null;resetTaskCursor=true;taskView=taskView with{Page=0};taskScope=default;sourceFilter=null;selectedSegment=null;distributionScope=null;tab=value;lastTab[module]=value;
                foreach(var other in Tabs.Children.Cast<ToggleButton>().Where(other=>other!=b))other.IsChecked=false;
                Render();
                PageChanged?.Invoke();
            };
            b.Click+=(_,_)=>b.IsChecked=true;
            Tabs.Children.Add(b);
        }
        SetConversations();
        configuring=false;
        Render();
        PageChanged?.Invoke();
    }

    internal void RefreshAfterFeed()
    {
        if(busy || configuring || LiveChats.Visibility==Visibility.Visible)return;
        if(ReportDirectory is {} list){list.RefreshDirectory();return;}
        if(module=="普通 WS")
        {
            if(Conversation.SelectedItem is string current && Account.Length>0)lastConversation[Account]=current;
            configuring=true;
            try{SetConversations();}finally{configuring=false;}
        }
        Render(false);
    }
    internal void SelectDemoQuestion() { Items.SelectedItem=Items.Items.OfType<ActivityItem>().First(r=>r.Detail.Contains("Could you send")); }
    internal event Action<string>? AccountDisplayed;
    internal void SelectDemoSlot(string slot)
    {
        if(module=="AI 智能中心" && reviewScope==null && overviewDetail==null){
            ClearReviewLinks();
            reviewFilter=reviewFilter with{Account="普通 "+slot};Render();
        }
        SwitchScopedChatAccount(slot);
        foreach(var kind in new[]{"普通 WS","专用 WS"})
        {
            string name=(kind=="普通 WS"?"普通 ":"专用 ")+slot;
            lastAccount[kind]=name;
            if(module==kind && AccountPicker.Items.Contains(name))AccountPicker.SelectedItem=name;
        }
    }
    private void AccountChanged(object sender,SelectionChangedEventArgs e)
    {
        if(configuring||Account.Length==0)return;
        ClearReviewLinks();inboxPage=0;pendingModel?.Cancel();lastAccount[module]=Account;AccountDisplayed?.Invoke(Account);
        configuring=true;SetConversations();configuring=false;Render();
    }
    private readonly Dictionary<string,string> lastConversation=new();
    private string SelectedPhone=>Conversation.SelectedIndex>0?Conversation.SelectedItem?.ToString()??"":"";
    internal void OpenConversation(string account,string phone)
    {
        SelectConversationOnOpen(account,phone);Display("普通 WS");
    }
    internal void SelectConversationOnOpen(string account,string phone)
    {
        lastTab["普通 WS"]="私聊记录";lastAccount["普通 WS"]=account;lastConversation[account]=phone;
    }
    private void SetConversations()
    {
        Conversation.Visibility=module=="普通 WS"?Visibility.Visible:Visibility.Collapsed;
        Conversation.Items.Clear();
        if(module!="普通 WS")return;
        Conversation.Items.Add("所有会话");
        chatChoices=Store.ChatChoices(Account)
            .Select(r=>new ActivityItem(r[0],r[1],"")).ToArray();
        foreach(var row in chatChoices)Conversation.Items.Add(row.Key);
        Conversation.SelectedItem=lastConversation.TryGetValue(Account,out var phone)&&Conversation.Items.Contains(phone)?phone:
            center=="消息工作台" && chatChoices.Length>0?chatChoices[0].Key:"所有会话";
        FilterChats();
    }
    private void ConversationChanged(object sender,SelectionChangedEventArgs e)
    {
        if(configuring||module!="普通 WS"||Conversation.SelectedIndex<0)return;
        pendingModel?.Cancel();
        ClearReviewLinks();lastConversation[Account]=Conversation.SelectedItem.ToString()!;Render();
    }
    // Row commands stay visible but disabled while the list has nothing to act on, instead of failing
    // only after the click with "请先选择一条记录。".
    private readonly List<AppBarButton> rowCommands=new();
    private AppBarButton ActionButton(string label,Symbol icon,Func<Task> action,bool needsRow=false)
    {
        var b=new AppBarButton{Label=label,Icon=ModuleIcon.Command(icon)};
        if(needsRow)rowCommands.Add(b);
        b.Click+=async (_,_)=>{
            if(busy){Notify("正在完成上一项操作，请稍候。");return;}busy=true;b.IsEnabled=false;
            var origin=module;
            try {await action(); if(module==origin && Visibility==Visibility.Visible)Render(false);}
            catch(Exception ex){Notify(ex.GetBaseException().Message,true);}
            finally{busy=false;b.IsEnabled=!rowCommands.Contains(b)||Items.Items.Count>0;}
        };
        Commands.PrimaryCommands.Add(b);
        return b;
    }
    private void Notify(string message,bool error=false)
    {Feedback.Message=message;Feedback.Severity=error?InfoBarSeverity.Error:InfoBarSeverity.Success;Feedback.ShowBriefly();}
    private ActivityItem Selected()=>Items.SelectedItem as ActivityItem??throw new ArgumentException("请先选择一条记录。");
    private Task Done(Action action){action();return Task.CompletedTask;}
    private void Render(bool clearFeedback=true)
    {
        CancelTaskRead();
        TaskPaging.Visibility=module=="跟进任务"?Visibility.Visible:Visibility.Collapsed;
        if(clearFeedback)Feedback.IsOpen=false;
        taskOriginal=taskHistory=linkRunEntry=null;
        Commands.PrimaryCommands.Clear();
        rowCommands.Clear();
        var rows=new List<ActivityItem>();
        Summary.Text="";
        bool inbox=module=="普通 WS" && tab=="会话总览";
        InboxEmpty.Visibility=RecordEmpty.Visibility=Visibility.Collapsed;
        RecordAccountLinks.Children.Clear();
        JournalScope.Visibility=module=="数据中心" && tab=="业务流水"?Visibility.Visible:Visibility.Collapsed;
        InboxFilter.Visibility=inbox?Visibility.Visible:Visibility.Collapsed;
        Items.ItemTemplate=inbox?(DataTemplate)Resources["InboxConversation"]:defaultRecordTemplate;
        RefreshCenter();
        var listScope=module=="来源管理" && tab=="来源明细"?new DirectoryScope("首次来源",sourceFilter):module=="分类视图"?selectedSegment:module=="数据分析" && tab=="客户分布"?distributionScope:null;
        FrameworkElement content=(module,tab) switch {
            ("系统管理" or "系统设置","工作区设置")=>Preferences,
            ("今日工作台","待办总览")=>QueueBoard,
            ("数据分析","群组入金明细")=>GroupReportPanel,
            ("数据分析","业务走势") when analysisLevel==null=>WeeklyTrend,
            ("手机号登记",_)=>RegistryPanel,
            ("GPT 助手",_)=>AssistantPanel,
            _ when listScope!=null=>DirectoryHost,
            _=>ReadingGrid
        };
        foreach(var panel in new FrameworkElement[]{Preferences,QueueBoard,WeeklyTrend,GroupReportPanel,RegistryPanel,AssistantPanel,ReadingGrid,DirectoryHost})
            panel.Visibility=ReferenceEquals(panel,content)?Visibility.Visible:Visibility.Collapsed;
        Commands.Visibility=content==ReadingGrid || content==QueueBoard?Visibility.Visible:Visibility.Collapsed;
        Summary.Visibility=content==ReadingGrid?Visibility.Visible:Visibility.Collapsed;
        Conversation.Visibility=module=="普通 WS" && tab!="会话总览"?Visibility.Visible:Visibility.Collapsed;
        reportRead?.Cancel();
        if(content==RegistryPanel){Brief.Visibility=ContextPane.Visibility=Visibility.Collapsed;RegistryPanel.Refresh();return;}
        if(content==GroupReportPanel){
            Brief.Visibility=ContextPane.Visibility=Visibility.Collapsed;
            AnalysisReady=ReadGroupReport();
            return;
        }
        if(module=="数据分析" && (analysisLevel!=null || tab is "业务转化" or "入金汇总")){
            Brief.Visibility=Visibility.Collapsed;
            AnalysisReady=RenderAnalysis();
            return;
        }
        if(listScope!=null){
            Items.ItemsSource=null;
            Brief.Visibility=ContextPane.Visibility=Visibility.Collapsed;
            Commands.Visibility=Visibility.Visible;
            ShowReportDirectory(listScope);
            return;
        }
        if(content!=ReadingGrid){
            Items.ItemsSource=null;ShowReader();
            if(content==WeeklyTrend)WeeklyTrend.Refresh();
            else if(content==QueueBoard)ShowQueues();
            else if(content==AssistantPanel)
                AssistantEngine.Text=AssistantCaption();
            return;
        }
        switch(module)
        {
            case "分类视图": SegmentRows(rows);break;
            case "本地自动化": AutomationRows(rows);break;
            case "今日工作台":
                ActionButton("快速建档",Symbol.Add,async ()=>{if(await WorkspaceForms.NewCustomer(this) is int id)CreatedProfileRequested?.Invoke(id);});
                ActionButton("业务登记",Symbol.Edit,()=>WorkspaceForms.NewEntry(this,Section.Stock));
                ActionButton("安排跟进",Symbol.Calendar,()=>WorkspaceForms.NewTask(this));
                if(tab=="近期跟进"){TaskAgenda(rows);break;}
                var totals=Store.Query("SELECT (SELECT count(*) FROM current_customer),(SELECT count(*) FROM task JOIN current_customer c ON c.id=customer_id WHERE done=0),(SELECT count(*) FROM suggestion s JOIN message m ON m.id=s.message_id WHERE s.status='待审核' AND m.phone NOT IN(SELECT phone FROM excluded) AND m.phone NOT IN(SELECT phone FROM customer JOIN archived ON id=customer_id)),(SELECT count(*) FROM member JOIN reporting_customer c ON c.id=customer_id WHERE present=1)")[0];
                rows.Add(new("客户运营中心","客户主档案  ·  "+totals[0]+" 人","查看统一客户资料与业务台账"));
                rows.Add(new("跟进任务","待跟进  ·  "+totals[1]+" 项","查看截止日期与任务状态"));
                rows.Add(new("AI 智能中心","待审核补档  ·  "+totals[2]+" 条","核对来源消息后采纳或拒绝"));
                rows.Add(new("群组监控","当前在群关系  ·  "+totals[3]+" 条","按账号和群组查看成员"));
                ActionButton("打开工作区",Symbol.Forward,()=>Done(()=>{
                    var route=Selected().Key;
                    if(route=="跟进任务")OpenTasks(null,null);
                    else if(route=="AI 智能中心")CenterPageRequested?.Invoke(CenterPage.Find(route,"待审核"));
                    else ModuleRequested?.Invoke(route);
                }),true);
                break;
            case "跟进任务":
                TaskListReady=RenderTaskDesk();return;
            case "专用 WS":
                Groups(rows);break;
            case "普通 WS":
                Messages(rows);break;
            case "AI 智能中心": ReviewSuggestions(rows);break;
            case "通知": Notices(rows);break;
            case "采集任务": FeedJobs(rows);break;
            case "来源管理":
            case "数据分析":
                Analytics(rows);break;
            case "数据中心":
                DataCenter(rows);break;
            case "账号管理":
            case "系统管理":
                Settings(rows);break;
        }
        if(overviewDetail is {} currentQueue)Summary.Text="运营总览 · "+QueueScopeText(currentQueue);
        string? previousKey=module=="数据中心" && tab=="业务流水" && journalReturn!=null?journalReturn:(Items.SelectedItem as ActivityItem)?.Key;
        Items.ItemsSource=rows;
        Items.SelectedItem=rows.FirstOrDefault(r=>r.Key==previousKey)??(journalReturn==null?rows.FirstOrDefault():null);
        foreach(var b in rowCommands)b.IsEnabled=rows.Count>0;
        if(journalReturn!=null && Items.SelectedItem==null)Notify("原单已不符合当前流水筛选，可切换处理范围查看。");
        ShowReader();
        Summary.Text=(Summary.Text.Length>0?Summary.Text+"   ·   ":"")+(rows.Count==0?"暂无符合条件的记录":rows.Count+" 条");
    }
    private void TaskCommands(List<ActivityItem> rows,bool finished)
    {
        if(taskRun is {} fromRun){
            Summary.Text="自动化生成 · 任务 #"+fromRun.Task;
            ActionButton("返回执行记录",Symbol.Back,()=>Done(()=>RestoreRun(fromRun)));
        }
        if(taskScope!=default)
        {
            Summary.Text="当前范围 · "+(taskScope.Day??TaskPeriods[taskScope.Period!.Value]);
            ActionButton("清除范围",Symbol.Clear,()=>Done(()=>{taskScope=default;if(overviewDetail==OverviewQueue.Tasks)overview=overview with{Period=null};}));
        }
        if(chatTaskScope is {} origin)
        {
            Summary.Text="客户主档待办 · "+origin.Phone;
            ActionButton("返回此会话",Symbol.Back,()=>Done(()=>RestoreChat(origin)));
        }
        if(taskEntry is {} entry){
            Summary.Text=LedgerCatalog.Name(entry.Section)+" · "+entry.Detail+" · "+entry.Reference;
            ActionButton("返回业务流水",Symbol.Back,()=>Done(()=>ReturnToJournal(entry.Reference)));
            ActionButton("安排本单跟进",Symbol.Calendar,()=>PlanEntryTask(entry));
            ActionButton("查看本单历程",Symbol.Clock,()=>ShowEntryHistory(entry));
        }
        if(rows.Any(r=>r.EntryReference!=null)){
            taskOriginal=ActionButton("打开关联原单",Symbol.OpenFile,()=>WorkspaceForms.EditEntryStatus(this,SelectedTaskEntry()));
            if(taskEntry==null)taskHistory=ActionButton("查看本单历程",Symbol.Clock,()=>ShowEntryHistory(SelectedTaskEntry()));
        }
        if(module!="今日工作台" && chatTaskScope==null && taskEntry==null && taskRun==null)ActionButton("安排跟进",Symbol.Add,()=>WorkspaceForms.NewTask(this));
        if(chatTaskScope is {} taskChat && CustomerFor(taskChat) is int customer)
            ActionButton("安排跟进",Symbol.Add,()=>WorkspaceForms.NewTask(this,customer,fixedCustomer:true));
        if(!finished && rows.Count>0)ActionButton("登记回访",Symbol.Edit,async ()=>{
            long id=long.Parse(Selected().Key);
            var row=Store.Query("SELECT customer_id FROM task WHERE id=$p0 AND done=0",id).SingleOrDefault();
            if(row==null)throw new InvalidOperationException("此待办已变化，请刷新。");
            await WorkspaceForms.FollowUp(this,int.Parse(row[0]),id);
        });
        if(!finished && rows.Count>0)ActionButton("标记完成",Symbol.Accept,()=>Done(()=>Store.FinishTask(long.Parse(Selected().Key))));
        if(finished && rows.Count>0)ActionButton("重新打开",Symbol.Undo,()=>Done(()=>Store.ReopenTask(long.Parse(Selected().Key))));
        else if(!finished && rows.Count>0)ActionButton("调整日期",Symbol.Calendar,RescheduleSelectedTask);
        if(rows.Count==0 && taskEntry is {} scoped){
            ActionButton("打开客户",Symbol.Contact,()=>Done(()=>ListProfileRequested?.Invoke(scoped.CustomerId,"返回本单待办")));
        }
        if(rows.Count>0)ActionButton("打开客户",Symbol.Contact,()=>Done(()=>{
            var selected=Selected();
            var task=Store.Query("SELECT customer_id,title,due,done FROM task JOIN current_customer c ON c.id=task.customer_id WHERE task.id=$p0",selected.Key).SingleOrDefault()
                ?? throw new InvalidOperationException("待办或客户已不可用，请刷新名单。");
            int owner=int.Parse(task[0]);
            if(!finished && task[3]!="0")throw new InvalidOperationException("这项待办已完成，请刷新名单。");
            if((taskRun==null && chatTaskScope==null) || tab=="已到期" || taskView!=new TaskDeskView())
                OpenTaskProfile(new(long.Parse(selected.Key),owner,task[1],task[2]),finished);
            else if(taskRun is {} run)OpenRunProfile(owner,run);
            else if(chatTaskScope is {} chat)RequestChatProfile(owner,chat);
            else ListProfileRequested?.Invoke(owner,"返回跟进名单");}));
    }
    private void Groups(List<ActivityItem> rows)
    {
        if (CrmStore.DemoMode && Account=="专用 A")
            ActionButton("模拟成员与头像",Symbol.Contact,()=>Done(Store.DemoMemberArrival));
        if(tab=="身份核对"){IdentityRows(rows);return;}
        Summary.Text="本地成员事件与回执";
        ActionButton("登记成员事件",Symbol.People,MemberForm);
        ActionButton("登记回执",Symbol.Read,ReceiptForm);
        switch(tab)
        {
            case "群目录":
                foreach(var r in Store.Groups(Account))
                    rows.Add(new(r[0],r[3],r[0]+"   "+r[1]+" 人在群 / 累计 "+r[2]+" 位客户   ·   "+r[4]));
                ActionButton("查看本群成员",Symbol.People,()=>Done(()=>{
                    memberScope[Account]=Selected().Key;
                    OpenSection("专用 WS","成员关系");
                }));
                ActionButton("群组设置",Symbol.Setting,GroupSettings);
                break;
            case "成员关系":
                string groupId=memberScope.GetValueOrDefault(Account,"");
                if(groupId.Length>0)
                {
                    Summary.Text="当前群组 · "+groupId;
                    ActionButton("查看全部群组",Symbol.AllApps,()=>Done(()=>memberScope.Remove(Account)));
                }
                foreach(var r in Store.Query("SELECT c.id,c.phone,m.group_id,m.state,m.at FROM customer_group_state m JOIN reporting_customer c ON c.id=m.customer_id WHERE m.account=$p0 AND ($p1='' OR m.group_id=$p1) ORDER BY m.at DESC,m.group_id,c.id",Account,groupId))
                    rows.Add(new(System.Text.Json.JsonSerializer.Serialize(new[]{r[2],r[0]}),r[1]+"  ·  "+r[2],r[3]+"   "+r[4]){OwnerId=int.Parse(r[0])});
                ActionButton("打开主档",Symbol.Contact,()=>Done(()=>ListProfileRequested?.Invoke(Selected().OwnerId!.Value,"返回"+tab)),true);break;
            case "进退动态":
                foreach(var r in Store.Query("SELECT c.id,c.phone,e.group_id,e.kind,e.at,e.event_id FROM member_event e JOIN current_customer c ON c.id=e.customer_id WHERE account=$p0 ORDER BY at DESC",Account))
                    rows.Add(new(System.Text.Json.JsonSerializer.Serialize(new[]{r[2],r[5]}),r[3]+"  ·  "+r[1],r[2]+"   "+r[4]+"   /   "+r[5]){OwnerId=int.Parse(r[0])});
                ActionButton("打开主档",Symbol.Contact,()=>Done(()=>ListProfileRequested?.Invoke(Selected().OwnerId!.Value,"返回"+tab)));break;
            case "阅读统计":
                ActionButton("指定消息",Symbol.Flag,TrackMessage);
                foreach(var r in Store.Query("""
                    WITH keys AS (SELECT group_id,message_id FROM tracked WHERE account=$p0)
                    SELECT k.group_id,k.message_id,t.state,t.total,SUM(r.status='已读'),SUM(r.status='已送达'),SUM(r.status='明确未读'),COUNT(r.customer_id)
                    FROM keys k LEFT JOIN tracked t ON t.account=$p0 AND t.group_id=k.group_id AND t.message_id=k.message_id
                    LEFT JOIN receipt r ON t.state='等待回执' AND r.customer_id IN (SELECT id FROM reporting_customer) AND r.account=$p0 AND r.group_id=k.group_id AND r.message_id=k.message_id GROUP BY k.group_id,k.message_id
                    ORDER BY k.group_id,k.message_id
                    """,Account))
                    rows.Add(new(r[0]+"\u001f"+r[1],r[0]+" / "+r[1],
                        (r[2]=="仅总数"?"来源已读总数 "+r[3]:r[2])+(r[7]=="0"?"   暂无成员级回执":"   成员回执 · 已读 "+r[4]+"   仅送达 "+r[5]+"   明确未读 "+r[6])));
                Summary.Text="无回执成员的阅读状态未知";break;
        }
    }
    private Task MemberForm()=>GroupRegistration.Member(this,Account,result:changed=>Notify(changed?"已处理成员事件，可查看进退动态或身份核对。":"此事件已处理或号码已排除。"));
    private Task ReceiptForm()=>GroupRegistration.Receipt(this,Account);
    private void Messages(List<ActivityItem> rows)
    {
        if(tab=="会话总览"){ConversationOverview(rows);return;}
        foreach(var r in Store.ChatMessages(Account,SelectedPhone,tab=="待关联"))
        {
            var stamp=DateTimeOffset.TryParse(r[4],out var time)?time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):r[4];
            rows.Add(new(r[0],r[1]+"  ·  "+r[3]+"  ·  "+(r[6]==""?"待关联":r[5]),stamp+"\n"+r[2]));
        }
        Summary.Text=$"{chatChoices.Length} 个会话 · "+(tab=="待关联"?"待关联记录":"本地私聊记录");
        if(rows.Count==0)ShowRecordEmpty();
        if(sourceReturn is {} origin && origin.Source.Account==Account && origin.Source.Phone==SelectedPhone)
            ActionButton("返回补档审核",Symbol.Back,()=>Done(()=>RestoreReview(origin.Place)));
        ActionButton("录入消息",Symbol.Message,MessageForm);
        ActionButton("导入历史",Symbol.Import,ImportMessages);
        if(rows.Count==0){
            ActionButton("目标语言",Symbol.Setting,ChooseLanguage);
            return;
        }
        ActionButton("打开客户",Symbol.Contact,OpenChatProfile);
        ActionButton("翻译",Symbol.World,()=>ModelAction("翻译"));
        ActionButton("目标语言",Symbol.Setting,ChooseLanguage);
        ActionButton("会话摘要",Symbol.Document,()=>ModelAction("会话摘要"));
        ActionButton("回复建议",Symbol.Comment,()=>ModelAction("回复建议"));
        if(SelectedPhone.Length>0)ActionButton("分析本地历史问答",Symbol.Find,async ()=>{
            var account=Account;var phone=SelectedPhone;
            await Task.Run(()=>Store.AnalyzeStoredConversation(account,phone));
            if(module=="普通 WS" && Account==account && SelectedPhone==phone)Notify("已分析此会话，可在补档审核中查看建议。");
        });
        ActionButton("资料提取",Symbol.Edit,()=>ModelAction("资料提取"));
    }
    private async Task MessageForm()
    {
        var raw=WorkspaceForms.Text("对方号码");var key=WorkspaceForms.Text("消息编号",Guid.NewGuid().ToString("N"));
        var direction=WorkspaceForms.Choice("方向","收件","发件");var body=WorkspaceForms.Text("本地消息正文");body.AcceptsReturn=true;
        await WorkspaceForms.Form(this,"本地私聊记录","保存",()=>Store.ReceiveMessages([new(Account,key.Text,raw.Text,body.Text,
            WorkspaceForms.Value(direction),DateTimeOffset.UtcNow)]),raw,direction,body,key);
    }
    internal Func<Task<List<Dictionary<string,string>>?>> ReadMessageHistoryFile { get; set; } = PickAndReadMessageHistory;

    private static async Task<List<Dictionary<string,string>>?> PickAndReadMessageHistory()
    {
        string? path=await WorkspaceFiles.Pick(TabularFiles.InputTypes);
        return path==null ? null : await Task.Run(()=>WorkspaceFiles.Read(path));
    }

    private async Task ImportMessages()
    {
        var account=Account;
        var data=await ReadMessageHistoryFile();if(data==null)return;
        var batch=data.Select((r,i)=>{
            if(!DateTimeOffset.TryParse(WorkspaceFiles.Field(r,"时间","at"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var at))
                throw new ArgumentException($"第 {i+2} 行缺少有效时间。");
            return new CrmStore.PrivateMessage(account,WorkspaceFiles.Field(r,"消息编号","id"),WorkspaceFiles.Phone(r),
                WorkspaceFiles.Field(r,"正文","body"),WorkspaceFiles.Field(r,"方向","direction"),at);
        }).ToArray();
        int n=0;if(await WorkspaceForms.Form(this,"导入历史消息","确认导入",()=>n=Store.ReceiveMessages(batch),
            new TextBlock{Text=$"{account} / {batch.Length} 条私聊记录，按会话内消息编号去重。"}))Notify($"{account} 新增 {n} 条消息。");
    }
    private async Task ModelAction(string action)
    {
        var source=ActiveEvidence()??throw new InvalidOperationException("请选择可读取的来源消息。");
        var row=Store.Query("SELECT id,body,direction,account,phone FROM message WHERE id=$p0 AND account=$p1 AND phone=$p2",
            source.MessageId,source.Account,source.Phone).Single();
        string account=row[3],phone=row[4];
        Store.CheckMessageUse(long.Parse(row[0]));
        string input=action=="会话摘要"?Store.ConversationContext(account,phone):row[1];
        if(action=="资料提取"&&row[2]!="收件")throw new ArgumentException("资料提取仅支持客户发来的私聊。");
        using var cancel=new System.Threading.CancellationTokenSource(); pendingModel=cancel;
        var cancelButton=new AppBarButton{Label="取消请求",Icon=ModuleIcon.Command(Symbol.Cancel)};
        cancelButton.Click+=(_,_)=>cancel.Cancel();
        Commands.PrimaryCommands.Add(cancelButton);
        string assistant=Store.Preference("model","");
        var cloud=action=="翻译"?CloudModel.Configured(Store,"translation"):null;
        string model=cloud?.Caption??(action=="翻译"?Store.Preference("translator",assistant):assistant);
        string language=action=="翻译"?Store.Preference("language","简体中文"):"";
        var previous=Store.Query("SELECT answer FROM model_output WHERE message_id=$p0 AND action=$p1 AND model=$p2 AND language=$p3",row[0],action,model,language);
        if(previous.Length>0 && action!="会话摘要")
        {
            pendingModel=null;Commands.PrimaryCommands.Remove(cancelButton);
            if(action=="回复建议")await UseReply(account,phone,previous[0][0]);else await WorkspaceForms.Notice(this,previous[0][0]);
            return;
        }
        string result;
        try
        {
            if(action=="会话摘要")Notify("摘要范围为此账号与 "+phone+" 最近 20 条以内的私聊。");
            ResultText.Text=action+"中…";
            var service=new WorkspaceLanguageService(model);
            result=cloud!=null?await cloud.Translate(input,language,cancel.Token):action=="翻译"?await ((ITranslationService)service).Translate(input,language,cancel.Token):
                await ((IAssistantService)service).Assist(action,input,cancel.Token);
        }
        catch(Exception ex){Store.LogService(account,row[0],action,ex is OperationCanceledException?"取消或超时":"失败 · "+ex.GetType().Name);throw;}
        finally {pendingModel=null;Commands.PrimaryCommands.Remove(cancelButton);}
        cancel.Token.ThrowIfCancellationRequested();
        Store.LogService(account,row[0],action,model==""?"演示结果":"模型返回");
        if(action=="资料提取")
        {
            var n=Store.AddModelSuggestions(long.Parse(row[0]),result,row[1]);
            Notify($"生成 {n} 条待审核建议。");return;
        }
        Store.SaveOutput(long.Parse(row[0]),action,language,model,result,row[1],action=="会话摘要"?input:null);
        if(action=="回复建议")await UseReply(account,phone,result);
        else if(action=="会话摘要")await WorkspaceForms.Notice(this,result);
    }
}
