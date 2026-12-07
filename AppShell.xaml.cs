using System;
using System.Linq;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal enum ThemeId { FluentAurora, ChromaticPro, GradientTheme }
internal enum NavigationLayout { Top, Left, Compact }

public sealed partial class AppShell : UserControl
{
    private readonly LocalFeed feed=new(CrmStore.Current,CrmStore.Current,CrmStore.Current);
    private int theme;
    private bool ready;
    private NavigationLayout navigationLayout;
    private static T ReadSetting<T>(string key, T fallback) where T : struct, Enum =>
        Enum.TryParse<T>(CrmStore.Current.Preference(key, fallback.ToString()), out var value) &&
        Enum.IsDefined(value) ? value : fallback;
    private NavigationLayout PreferredLayout(ThemeId style)
    {
        var fallback = style switch
        {
            ThemeId.FluentAurora => NavigationLayout.Left,
            ThemeId.ChromaticPro => NavigationLayout.Top,
            _ => ReadSetting("shell.navigation", NavigationLayout.Top)
        };
        return ReadSetting("shell.navigation." + style, fallback);
    }
    // Preferences saved before the rename still resolve to the same slot.
    private ThemeId ReadTheme()
    {
        var saved=CrmStore.Current.Preference("shell.theme",ThemeId.ChromaticPro.ToString());
        if(saved=="MidnightIntelligence")return ThemeId.GradientTheme;
        return Enum.TryParse<ThemeId>(saved,out var value)&&Enum.IsDefined(value)?value:ThemeId.ChromaticPro;
    }
    private sealed record SearchResult(string Label,string Route,int? CustomerId=null,CenterPage? Page=null)
    { public override string ToString()=>Label; }

    public AppShell()
    {
        InitializeComponent();
        BuildRail();
        DemoLabel.Text = CrmStore.DemoMode ? "合成数据 · 本地演示" : "本地工作区";
        MoreTools.Visibility = CrmStore.DemoMode ? Visibility.Visible : Visibility.Collapsed;
        AccountA.Visibility=AccountB.Visibility=CrmStore.DemoMode?Visibility.Visible:Visibility.Collapsed;
        Customers.SetAccountCaption(CrmStore.DemoMode?"A":"");
        ConnectWorkspaces(Customers,Operations);
        GroupDesk.AccountDisplayed+=ShowAccount;
        GroupDesk.PageChanged+=QueueWindowTitle;
        PrimaryNav.ItemInvoked+=(_,args)=>{
            ReturnOverview.Visibility=Visibility.Collapsed;
            if(args.InvokedItemContainer is NavigationViewItem item)InvokeDestination(item);
        };
        GroupDesk.ProfileRequested+=location=>{
            if(location.Selected is {} row)OpenProfileWithReturn(row.CustomerId,GroupDesk.ReturnLabel,location.Account+" / "+location.Group,async ()=>{
                NavigateModule("群组监控");
                await GroupDesk.Restore(location);
            });
        };
        Operations.GroupRequested+=async (account,group,tab)=>{NavigateModule("群组监控");await GroupDesk.OpenGroup(account,group,tab);};
        Operations.NoticeEventRequested+=async notice=>{NavigateModule("群组监控");await GroupDesk.OpenNotice(notice);};
        GroupDesk.NoticesRequested+=Operations.ReturnToNotices;
        feed.Update += (notice,error) => {
            FeedNotice.Message=error?"本地接收遇到问题。可在系统管理中查看对应账号的失败批次和原因。":notice;
            FeedNotice.Severity=error?InfoBarSeverity.Warning:InfoBarSeverity.Informational;
            if(notice.Length>0)FeedNotice.ShowBriefly();else FeedNotice.IsOpen=false;
            if(error && Operations.Visibility==Visibility.Visible && Operations.ActiveTab is ("待办总览" or "接收失败" or "账号管理" or "操作记录" or "接收范围" or "处理批次"))Operations.RefreshAfterFeed();
            if (!error)
            {
                if(Customers.Visibility==Visibility.Visible)Customers.RefreshDirectory();
                else if(GroupDesk.Visibility==Visibility.Visible)GroupDesk.RefreshWhenReady();
                else Operations.RefreshAfterFeed();
            }
        };
        Loaded += (_,_)=>feed.Start();
        Unloaded += (_,_)=>{feed.Stop(); GroupDesk.Leave(); Operations.LeaveWorkspace(); Customers.CloseAvatarViewer();};
        PrimaryNav.SelectedItem = CustomerDestination;
        theme = (int)ReadTheme();
        WorkspaceAppearance.Dark = CrmStore.Current.Preference("shell.appearance.dark","light")=="dark";
        navigationLayout = PreferredLayout((ThemeId)theme);
        LayoutPicker.SelectedIndex = (int)navigationLayout;
        StylePicker.SelectedIndex = theme;
        ready = true;
        ApplyTheme();
        WorkspaceAppearance.Remember((ThemeId)theme);
        var startPage=CrmStore.Current.Preference("shell.start","客户运营中心");
        if(startPage!="客户运营中心") NavigateModule(startPage);

    }

    private Window? titleWindow;
    private bool titleQueued;

    internal void BindWindowTitle(Window window)
    {
        titleWindow=window;
        window.Closed+=(_,_)=>titleWindow=null;
        window.AppWindow.Closing+=(_,args)=>{if(!args.Cancel)Operations.MessageInbox.SaveBeforeClose();};
        LocationText.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_)=>QueueWindowTitle());
        ReturnToGroup.RegisterPropertyChangedCallback(VisibilityProperty,(_,_)=>QueueWindowTitle());
        Loaded+=(_,_)=>QueueWindowTitle();
        QueueWindowTitle();
    }

    internal void SaveInboxBeforeExit()=>Operations.MessageInbox.SaveBeforeClose();

    private void QueueWindowTitle()
    {
        if(titleWindow==null || titleQueued)return;
        titleQueued=true;
        DispatcherQueue.TryEnqueue(()=>{
            titleQueued=false;
            // Unload can queue a title refresh just before WinUI destroys the window.
            if(titleWindow is not { } window || window.Content!=this)return;
            string page;
            if(Customers.Visibility==Visibility.Visible)
                page="客户运营中心 / "+(profileOverList || returnFromProfile!=null?"客户档案":Customers.CurrentCategory);
            else if(GroupDesk.Visibility==Visibility.Visible)
                page="群组监控 / "+GroupDesk.CurrentPageTitle;
            else if(chatAreaOpen)page=Operations.InboxTitle;
            else page=Operations.CurrentPageTitle;
            if(page.Length==0)return;
            string title="WS Nexus · "+page+(CrmStore.DemoMode?" · 合成数据演示":"");
            if(window.Title!=title)window.Title=title;
        });
    }

    private void ConnectWorkspaces(CustomerCenter customers,OperationsPage operations)
    {
        operations.SettingsCenter.AppearanceRequested += (style,layout) => {
            if (style.HasValue) StylePicker.SelectedIndex=style.Value;
            if (layout.HasValue) LayoutPicker.SelectedIndex=layout.Value;
        };
        customers.CategoryChanged+=title=>LocationText.Text="客户运营中心   /   "+title;
        operations.AccountDisplayed+=name=>ShowAccount(name);
        operations.PageChanged+=QueueWindowTitle;
        operations.ChatAreaChanged+=shown=>{
            chatAreaOpen=shown;
            QueueWindowTitle();
            ArrangeShell(ActualWidth);
        };
        operations.ListProfileRequested+=OpenListProfile;
        operations.CreatedProfileRequested += id => { NavigateModule("客户运营中心"); Customers.OpenMaster(id); };
        customers.ThirdChatRequested+=(account,phone)=>{NavigateModule("消息工作台");Operations.MessageInbox.OpenPeer(account,phone);};
        customers.ConversationRequested+=OpenDirectoryConversation;
        operations.DirectoryConversationRequested+=OpenDirectoryConversation;
        operations.ModuleRequested += NavigateModule;
        operations.CenterPageRequested += OpenCenterPage;
        operations.OverviewDetailOpened+=()=>ReturnOverview.Visibility=Visibility.Visible;
        operations.DepositRequested+=()=>{NavigateModule("客户运营中心");Customers.Navigate(Section.Deposit);};
        operations.TaskProfileRequested+=(visit,finished,label,restore)=>{
            OpenProfileWithReturn(visit.CustomerId,label,visit.Title,()=>{restore(false);return System.Threading.Tasks.Task.CompletedTask;});
            ReturnOverview.Visibility=Visibility.Collapsed;
            if(Customers.DetailCustomerId!=visit.CustomerId)return;
            if(finished)Customers.ShowFollowUpRecords();else Customers.SetPendingVisit(visit,()=>restore(true));
        };
        operations.ProfileWithReturnRequested+=(id,label,hint,restore)=>
            OpenProfileWithReturn(id,label,hint,()=>{restore();return System.Threading.Tasks.Task.CompletedTask;});
    }

    private void InvokeDestination(NavigationViewItem item)
    {
        if(chatExcursion!=null){EndDirectoryChat();NavigateModule((string)item.Tag);}
        else if(ReferenceEquals(PrimaryNav.SelectedItem,item) && pageDrilled)ShowDestination((string)item.Tag,(string)item.Content);
    }

    private void PrimaryChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem destination || Customers is null) return;
        RailList.SelectedItem=RailList.Items.OfType<ListViewItem>().FirstOrDefault(i=>ReferenceEquals(i.Tag,destination));
        if(restoringDirectory)return;
        ShowDestination(destination.Tag.ToString()!,destination.Content.ToString()!);
    }

    internal void OpenLedgerDemo(bool business=false,bool analysis=false)
    {
        var store=CrmStore.Current;
        store.AddCustomer("+12025550198","台账演示客户");
        int owner=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0","+12025550198").Single()[0]);
        var today=DateTime.Today;
        store.Register(owner,Section.Stock,"示例标的甲","跟进中",today,null,"",fields:new(){["标的代码"]="DEMO-A",["申报数量"]="100",["单位"]="股"});
        store.Register(owner,Section.Stock,"示例标的乙","跟进中",today,null,"",fields:new(){["标的代码"]="DEMO-B"});
        store.Register(owner,Section.Registration,"产品体验交流会","待确认",today,null,"",fields:new(){["报名渠道"]="演示邀请"});
        store.Register(owner,Section.Account,"演示平台","办理中",today,null,"",fields:new(){["资料状态"]="待补",["待补项目"]="申请表"});
        var declared=store.Register(owner,Section.Deposit,"演示申报","待核实",today,100m,"USD");
        store.Register(owner,Section.Deposit,"演示到账","已核实",today,60m,"USD",60m,new(){["外部流水号"]="DEMO-TX-01"});
        store.SetCustomerFlag(owner,Section.Active,true);
        store.SetCustomerFlag(owner,Section.Vip,true);
        store.AddTask(owner,"确认报名资料",today.AddDays(1));
        store.RecordFollowUp(owner,null,"已沟通","已发送活动资料，约定下次核对报名信息。","",null);
        if(analysis){
            store.Register(owner,Section.Deposit,"演示欧元到账","已核实",today,45m,"EUR",45m,new(){["外部流水号"]="DEMO-EUR-01"});
            store.Register(owner,Section.Deposit,"第二笔美元到账","已核实",today,30m,"USD",30m,new(){["外部流水号"]="DEMO-USD-02"});
            OpenCenterPage(CenterPage.Find("数据分析","入金汇总"));
        }else if(business){
            store.AddTask(owner,"核对这笔申报的本地凭证",today,declared);
            store.RecordFollowUp(owner,null,"待回复","客户约定补交本地凭证。","",null,declared);
            OpenCenterPage(CenterPage.Find("数据中心","业务流水"));
            Operations.SelectBusinessEntry(declared);
        }else{
            NavigateModule("客户运营中心");Customers.OpenMaster(owner);Customers.ShowFollowUpRecords();
        }
    }
    internal void OpenDistributionDemo()
    {
        var store=CrmStore.Current;
        foreach(var (phone,name,city) in new[]{("+12025550181","城市演示甲","上海"),("+12025550182","城市演示乙","上海"),("+12025550183","城市演示丙","深圳")})
        {
            store.AddCustomer(phone,name);
            int id=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
            var profile=store.FindCustomer(id)!;
            store.SaveCustomer(profile,profile with{City=city});
            if(city=="上海")store.SetCustomerFlag(id,Section.Active,true);
            else store.SetCustomerFlag(id,Section.Vip,true);
        }
        OpenCenterPage(CenterPage.Find("数据分析","客户分布"));
    }
    internal void OpenMaintenanceDemo()
    {
        // The archive is left empty on purpose so the set of row commands shows as visible but
        // disabled; clicking them no longer fails with "请先选择一条记录。".
        OpenCenterPage(CenterPage.Find("数据中心","封存档案"));
    }
    internal void OpenBridgeDemo()
    {
        OpenCenterPage(CenterPage.Find("系统管理","工作区设置"));
        // The settings list restores its own selection after the page lands; ask for the group once
        // the list has settled so the demo opens on the bridge form itself.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            ()=>Operations.SettingsCenter.SelectSettings("接入方式"));
    }
    internal void OpenReadingDemo()
    {
        const string account="专用 A",group="SG-01",message="DEMO-READ-02";
        var store=CrmStore.Current;
        var now=DateTimeOffset.UtcNow;
        store.ApplySyntheticBatch([
            new(account,group,"read-demo-join-2","进群",now,"+12065550102"),
            new(account,group,"read-demo-join-3","进群",now,"+12125550103"),
            new(account,group,"read-demo-track","登记追踪",now,Message:message,Value:"周三交流安排"),
            new(account,group,"read-demo-read","阅读回执",now,"+14155550101",Message:message,Value:"已读"),
            new(account,group,"read-demo-unread","阅读回执",now,"+12065550102",Message:message,Value:"明确未读"),
            new(account,group,"read-demo-delivered","阅读回执",now,"+12125550103",Message:message,Value:"已送达")]);
        OpenGroupReview();
        GroupDesk.SelectTab(2);
    }
    internal System.Threading.Tasks.Task ShowDeviceLogin()=>GroupDesk.ShowDeviceLogin();
    internal void OpenWebGroup()=>NavigateModule("群组监控");
    internal void OpenGroupReview(){StylePicker.SelectedIndex=(int)ThemeId.FluentAurora;NavigateModule("群组监控");}
    internal void OpenSidebarDemo()
    {
        StylePicker.SelectedIndex=(int)ThemeId.FluentAurora;
        LayoutPicker.SelectedIndex=(int)NavigationLayout.Left;
        NavigateModule(CrmStore.Current.Preference("shell.start","分类视图"));
    }
    internal void OpenWorkboard()=>NavigateModule(CrmStore.Current.Preference("shell.start","今日工作台"));

    private void NavigateModule(string route)
    {
        var shortcut=route switch
        {
            "手机号登记"=>CenterPage.Find("手机号登记","号码台账"),
            "分类视图"=>CenterPage.Find("分类视图","运营阶段"),
            "GPT 运营助手" or "GPT 助手"=>CenterPage.Find("GPT 助手","运营问答"),
            "系统设置"=>CenterPage.Find("系统管理","工作区设置"),
            "本地自动化"=>CenterPage.Find("本地自动化","规则"),
            _=>null
        };
        if(shortcut!=null){OpenCenterPage(shortcut);return;}
        var item=PrimaryNav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(n=>Equals(n.Tag,route)||Equals(n.Content,route));
        if(item!=null){if(ReferenceEquals(PrimaryNav.SelectedItem,item))ShowDestination(item.Tag.ToString()!,item.Content.ToString()!);else PrimaryNav.SelectedItem=item;return;}
        PrimaryNav.SelectedItem=null;
        ShowDestination(route,route);
    }

    private Func<System.Threading.Tasks.Task>? returnFromProfile;
    private object? noticeOriginNav;
    private CenterPage? noticeOriginPage;
    private bool noticeOriginDrilled,openingNoticeChat,restoringNoticeOrigin;
    private Func<System.Threading.Tasks.Task>? noticeOriginProfileReturn;
    private object? noticeOriginGroupLabel,noticeOriginGroupHint;
    private Visibility noticeOriginGroupVisibility;
    private void CaptureNoticeOrigin()
    {
        noticeOriginNav=null;noticeOriginPage=null;noticeOriginProfileReturn=null;
        if(PrimaryNav.SelectedItem is not NavigationViewItem item)return;
        string route=(string?)item.Tag??"";
        if(route.Length==0 || route=="消息工作台")return;
        noticeOriginNav=item;
        noticeOriginDrilled=pageDrilled;
        noticeOriginPage=Operations.Visibility==Visibility.Visible
            ?CenterPage.All.FirstOrDefault(p=>p.Route==Operations.ActiveRoute && p.Tab==Operations.ActiveTab)
            :null;
        noticeOriginProfileReturn=returnFromProfile;
        noticeOriginGroupLabel=ReturnToGroup.Content;
        noticeOriginGroupHint=ToolTipService.GetToolTip(ReturnToGroup);
        noticeOriginGroupVisibility=ReturnToGroup.Visibility;
    }
    private void ShowNoticeOrigin()
    {
        if(noticeOriginNav is not NavigationViewItem item){ReturnNoticeOrigin.Visibility=Visibility.Collapsed;return;}
        ReturnNoticeOrigin.Content="返回 "+(noticeOriginPage?.Label??item.Content.ToString()??"原位置");
        ReturnNoticeOrigin.Visibility=Visibility.Visible;
    }
    private void ClearNoticeOrigin()
    {
        noticeOriginNav=null;noticeOriginPage=null;noticeOriginProfileReturn=null;ReturnNoticeOrigin.Visibility=Visibility.Collapsed;
    }
    private void ReturnNoticeOriginClick(object sender,RoutedEventArgs e)
    {
        if(noticeOriginNav is not NavigationViewItem item)return;
        var page=noticeOriginPage;var drilled=noticeOriginDrilled;
        var profileReturn=noticeOriginProfileReturn;var groupLabel=noticeOriginGroupLabel;
        var groupHint=noticeOriginGroupHint;var groupVisibility=noticeOriginGroupVisibility;
        restoringNoticeOrigin=true;
        try{
            ClearNoticeOrigin();
            if(page!=null)OpenCenterPage(page);else NavigateModule((string)item.Tag);
            pageDrilled=drilled;
            if(profileReturn!=null){returnFromProfile=profileReturn;ReturnToGroup.Content=groupLabel;}
            ToolTipService.SetToolTip(ReturnToGroup,groupHint);
            ReturnToGroup.Visibility=groupVisibility;
        }finally{restoringNoticeOrigin=false;}
    }
    private void OpenProfileWithReturn(int customer,string label,string hint,Func<System.Threading.Tasks.Task> restore)
    {
        NavigateModule("客户运营中心");Customers.OpenMaster(customer);
        returnFromProfile=restore;ReturnToGroup.Content=label;
        ToolTipService.SetToolTip(ReturnToGroup,hint);
        ReturnToGroup.Visibility=Visibility.Visible;
    }
    private void ClearProfileOrigin()
    {
        if(profileOverList){profileOverList=false;Operations.LeaveWorkspace();}
        Customers.SetPendingVisit();
        returnFromProfile=null;ReturnToGroup.Visibility=Visibility.Collapsed;
    }
    private async void ReturnToGroupClick(object sender,RoutedEventArgs e)
    {
        if(returnFromProfile is {} restore)await restore();
    }

    private void ShowDestination(string route,string title)
    {
        if(!openingNoticeChat && !restoringNoticeOrigin)ClearNoticeOrigin();
        ClearProfileOrigin();
        UpdateLinks(route);
        bool master=route=="客户运营中心";
        bool groups=route=="群组监控";
        GroupDesk.Leave();
        GroupDesk.Visibility=groups?Visibility.Visible:Visibility.Collapsed;
        if (!master) Customers.CloseAvatarViewer();
        Customers.Visibility=master?Visibility.Visible:Visibility.Collapsed;
        Operations.Visibility=master||groups?Visibility.Collapsed:Visibility.Visible;
        LocationText.Text=master?"客户运营中心   /   "+Customers.CurrentCategory:title;
        if(master){Operations.LeaveWorkspace();Customers.RefreshDirectory();}
        else if(groups){Customers.LeaveDirectory();Operations.LeaveWorkspace();GroupDesk.Enter(AccountB.IsChecked==true?"专用 B":"专用 A");}
        else{
            Customers.LeaveDirectory();
            if(route!="消息工作台" || !openingMessageRecord)Operations.OpenDestination(route,title);
        }
    }

    private bool quickIntakeOpen;
    private async void QuickIntakeClick(object sender,RoutedEventArgs e)
    {
        if(quickIntakeOpen || Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .Any(p=>Under<ContentDialog>(p.Child).Any()))return;
        quickIntakeOpen=true;
        try{
            if(await WorkspaceForms.NewCustomer(this) is int id){
                NavigateModule("客户运营中心");
                Customers.OpenMaster(id);
            }
        }finally{quickIntakeOpen=false;}
    }

    private void OpenTool(object sender,RoutedEventArgs e)=>NavigateModule(((FrameworkElement)sender).Tag.ToString()!);
    private void ToggleDark(object sender,RoutedEventArgs e)
    {
        if(theme==(int)ThemeId.GradientTheme)
        {
            WorkspaceAppearance.Dark=!WorkspaceAppearance.Dark;
            CrmStore.Current.SavePreference("shell.appearance.dark",WorkspaceAppearance.Dark?"dark":"light");
            ApplyTheme();
            return;
        }
        // Gradient Theme carries the only dark variant; the moon opens it dark from a light-only theme.
        WorkspaceAppearance.Dark=true;
        CrmStore.Current.SavePreference("shell.appearance.dark","dark");
        StylePicker.SelectedIndex=(int)ThemeId.GradientTheme;
    }
    private void OpenOtherWorkspace(object sender, RoutedEventArgs e)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("无法定位桌面程序。");
        var start = new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = true };
        if (!CrmStore.DemoMode) return;
        System.Diagnostics.Process.Start(start)?.Dispose();
    }

    private void PickAccount(object sender,RoutedEventArgs e)
    {
        if(profileOverList)NavigateModule("客户运营中心");
        ClearProfileOrigin();
        var slot=((FrameworkElement)sender).Tag.ToString()!;
        Customers.CloseAvatarViewer();
        Operations.SelectDemoSlot(slot);
        if(GroupDesk.Visibility==Visibility.Visible)GroupDesk.SelectAccount("专用 "+slot);
        ShowAccount("普通 "+slot);
    }
    private void ShowAccount(string name)
    {
        var slot=name.Split(' ').Last();
        AccountA.IsChecked=slot=="A";AccountB.IsChecked=slot=="B";
        Customers.SetAccountCaption(CrmStore.DemoMode?(slot is "A" or "B"?slot:name):
            CrmStore.Current.AssistantAccounts().FirstOrDefault(a=>a.Key==name)?.Label??name);
    }
    private void FocusSearch(KeyboardAccelerator sender,KeyboardAcceleratorInvokedEventArgs args)
    {GlobalSearch.Focus(FocusState.Programmatic);args.Handled=true;}
    private System.Threading.CancellationTokenSource? searchRequest;
    private async void SearchChanged(AutoSuggestBox sender,AutoSuggestBoxTextChangedEventArgs args)
    {
        if(args.Reason!=AutoSuggestionBoxTextChangeReason.UserInput)return;
        var query=sender.Text.Trim();
        var modules=FindFunctions(query).ToArray();
        searchRequest?.Cancel();
        using var request=new System.Threading.CancellationTokenSource();searchRequest=request;
        sender.ItemsSource=modules.Take(20).ToArray();
        try{
            if(query.Length==0)return;
            await System.Threading.Tasks.Task.Delay(140,request.Token);
            var directory=await System.Threading.Tasks.Task.Run(()=>CrmStore.Current.ReadDirectory(Section.Master,query,0,0,0,20,request.Token),request.Token);
            if(request.IsCancellationRequested)return;
            sender.ItemsSource=modules
            .Concat(directory.Rows.Select(r=>r.Customer)
                .Select(c=>new SearchResult(c.Name+"  "+c.Number,"客户运营中心",c.Id))).Take(20).ToArray();
        }catch(Exception) when(request.IsCancellationRequested){}finally{if(ReferenceEquals(searchRequest,request))searchRequest=null;}
    }
    private System.Collections.Generic.IEnumerable<SearchResult> FindFunctions(string query)
    {
        string term=query.Replace(" ","");
        bool Matches(string value)=>value.Replace(" ","").Contains(term,StringComparison.OrdinalIgnoreCase);
        foreach(var item in PrimaryNav.MenuItems.OfType<NavigationViewItem>())
        {
            string name=item.Content.ToString()!;
            if(Matches(name) || name=="数据分析" && Matches("统计分析"))
                yield return new SearchResult(name,item.Tag.ToString()!);
        }
        if(term.Length==0)yield break;
        foreach(var aliases in CenterPage.All.GroupBy(p=>p.Destination))
        {
            if(!aliases.Any(p=>Matches(p.Label) || Matches(p.Route) || Matches(p.Tab)))continue;
            var page=aliases.Key;
            yield return new SearchResult(page.Center+" / "+page.Label,page.CenterRoute,Page:page);
        }
    }

    private void SearchSubmitted(AutoSuggestBox sender,AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var match=args.ChosenSuggestion as SearchResult??(sender.ItemsSource as SearchResult[])?.FirstOrDefault();
        if(match==null)return;
        if(match.Page is {} page)OpenCenterPage(page);else NavigateModule(match.Route);
        if(match.CustomerId is int id)Customers.OpenMaster(id);
        sender.Text="";
    }

    private void PickStyle(object sender, RoutedEventArgs e) =>
        StylePicker.SelectedIndex = int.Parse((string)((Button)sender).Tag);

    private void StyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || StylePicker.SelectedIndex < 0) return;
        theme = StylePicker.SelectedIndex;
        navigationLayout = PreferredLayout((ThemeId)theme);
        LayoutPicker.SelectedIndex = (int)navigationLayout;
        ApplyTheme();
        CrmStore.Current.SavePreference("shell.theme", ((ThemeId)theme).ToString());
        WorkspaceAppearance.Remember((ThemeId)theme);
    }

    private void LayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || LayoutPicker.SelectedIndex < 0) return;
        var requested = (NavigationLayout)LayoutPicker.SelectedIndex;
        if (navigationLayout == requested) return;
        navigationLayout = requested;
        ArrangeShell(ActualWidth);
        Operations.SettingsCenter.ReflectAppearance(theme,(int)navigationLayout);
        CrmStore.Current.SavePreference("shell.navigation." + (ThemeId)theme, navigationLayout.ToString());
    }

    private void ApplyTheme()
    {
        WorkspaceAppearance.Apply(this,(ThemeId)theme);
        var resources=Application.Current.Resources;
        var colors = CustomerCenter.Palettes[theme];
        TopBar.Background=(Microsoft.UI.Xaml.Media.Brush)resources["NexusGlassBrush"];
        SideRail.Background=(Microsoft.UI.Xaml.Media.Brush)resources["NexusNavigationBrush"];
        ShellRoot.Background=(Microsoft.UI.Xaml.Media.Brush)resources["NexusCanvasGradientBrush"];
        foreach (var button in StyleStrip.Children.OfType<Button>())
        {
            bool selected = int.Parse((string)button.Tag) == theme;
            button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
            button.Background = CustomerCenter.Brush(selected ? colors.Accent : colors.Surface);
            button.Foreground = CustomerCenter.Brush(selected ? 0xFFFFFFu : 0x222D42u);
            button.BorderThickness = new Thickness(1);
            button.Padding=new Thickness(7,2,7,2);button.MinHeight=24;button.FontSize=12;
        }
        ArrangeShell(ActualWidth);
        Customers.ApplyStyle(theme);
        Operations.ApplyStyle(theme);
        Operations.SettingsCenter.ReflectAppearance(theme,(int)navigationLayout);
    }

    private void ShellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ready) ArrangeShell(e.NewSize.Width);
    }

    private bool chatAreaOpen;
    private void ArrangeShell(double width)
    {
        bool narrow = width > 0 && width < 700;
        StyleStrip.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        StylePicker.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        DemoLabel.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        var mode = navigationLayout switch
        {
            NavigationLayout.Top => NavigationViewPaneDisplayMode.Top,
            NavigationLayout.Left when !narrow => NavigationViewPaneDisplayMode.Left,
            _ => NavigationViewPaneDisplayMode.LeftCompact
        };
        LayoutRail(mode);
        TopBar.Visibility=WorkspaceToolbar.Visibility=chatAreaOpen?Visibility.Collapsed:Visibility.Visible;
    }
}
