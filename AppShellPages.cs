using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Linq;

namespace WSNexus;

public sealed partial class AppShell
{
    private bool pageDrilled;
    private void UpdateLinks(string route)
    {
        pageDrilled=false;
        var center=route switch
        {
            "客户运营中心"=>"客户运营","自动化中心"=>"自动化",_=>route
        };
        var links=CenterPage.All.Where(p=>p.Center==center).ToArray();
        if(links.Length==0)links=CenterPage.All.Where(p=>p.Route==route).ToArray();
        PageLinks.Items.Clear();
        foreach(var page in links.Select(p=>p.Destination).Distinct())
        {
            var item=new MenuFlyoutItem{Text=page.Label,Tag=page};
            item.Click+=(_,_)=>{ReturnOverview.Visibility=Visibility.Collapsed;if(page.Center!=center)OpenCenterPage(page);else VisitPage(page);};PageLinks.Items.Add(item);
        }
        PageMenu.Visibility=links.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    internal void OpenBannerDemo()
    {
        // Start the delivery cursor after the initial synthetic fixtures.
        CrmStore.Current.TakeMemberAlerts();
        BannerDemoActions.Visibility=Visibility.Visible;
        OpenCenterPage(CenterPage.Find("系统管理","账号管理"));
    }
    private int bannerBatch;
    private void DemoFailureBanner(object sender,RoutedEventArgs e)
    {
        if(BannerDemoActions.Visibility!=Visibility.Visible || CrmQaWorkspace.Root==null)return;
        try{
            string name="提醒演示-"+(++bannerBatch).ToString("D2");
            var folder=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(CrmQaWorkspace.Data,name)).FullName;
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder,name+".json"),"[");
            CrmStore.Current.SetFeed("普通 B",folder);
            FeedNotice.Message="合成批次已放入普通 B 的接收目录，等待本地接收器检查。";FeedNotice.ShowBriefly();
        }catch(System.Exception error){FeedNotice.Message=error.Message;FeedNotice.ShowBriefly();}
    }
    private void DemoGroupBanner(object sender,RoutedEventArgs e)
    {
        if(BannerDemoActions.Visibility!=Visibility.Visible || CrmQaWorkspace.Root==null)return;
        try{
            const string account="专用 B",group="BANNER-DEMO",phone="+12025550172";
            var store=CrmStore.Current;
            store.SetGroup(account,group,"周三交流小组",true);
            string kind=store.Query("SELECT present FROM member JOIN customer ON customer.id=member.customer_id WHERE account=$p0 AND group_id=$p1 AND phone=$p2",account,group,phone).FirstOrDefault()?[0]=="1"?"退群":"进群";
            store.ApplySyntheticBatch([new(account,group,System.Guid.NewGuid().ToString("N"),kind,System.DateTimeOffset.UtcNow,phone)]);
            FeedNotice.Message="已登记专用 B 的合成"+kind+"事件，等待群组提醒。";FeedNotice.ShowBriefly();
        }catch(System.Exception error){FeedNotice.Message=error.Message;FeedNotice.ShowBriefly();}
    }

    internal void OpenSystemFlowDemo()
    {
        var store=CrmStore.Current;
        const string account="普通 B";
        var folder=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(CrmQaWorkspace.Data,"接收演示")).FullName;
        store.SetFeed(account,folder);
        var file=System.IO.Path.Combine(folder,"报名客户.json");
        System.IO.File.WriteAllText(file,"[");
        void PrepareRetry(FeedAlert alert){
            if(alert.Kind!="failure" || alert.Account!=account)return;
            feed.DesktopAlert-=PrepareRetry;
            System.IO.File.WriteAllText(file,System.Text.Json.JsonSerializer.Serialize(new[]{new{
                account,id="system-demo-retry",phone="+12025550173",body="已收到报名资料。",direction="收件",at=System.DateTimeOffset.UtcNow}}));
            FeedNotice.Message+="\n演示文件已更正，可以恢复或重试。";FeedNotice.ShowBriefly();
        }
        feed.DesktopAlert+=PrepareRetry;
        OpenCenterPage(CenterPage.Find("系统管理","账号管理"));
        var list=(ListView)Operations.FindName("Items");
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(r=>r.Key==account);
    }

    internal void OpenAiReviewDemo()
    {
        const string phone="+12025550167";
        var store=CrmStore.Current;
        store.AddCustomer(phone,"陈安");
        var now=System.DateTimeOffset.UtcNow;
        store.ReceiveMessages([
            new("普通 B","review-01",phone,"年龄：31","收件",now.AddMinutes(-4)),
            new("普通 A","review-02",phone,"Certainly. I will confirm the time this afternoon.","发件",now.AddMinutes(-2)),
            new("普通 A","review-01",phone,"I work as a designer. 职业：设计师","收件",now)]);
        long id=long.Parse(store.Query("SELECT id FROM message WHERE account='普通 A' AND source_id='review-01' AND phone=$p0",phone).Single()[0]);
        store.SaveOutput(id,"翻译","简体中文","","我是设计师。职业：设计师。");
        OpenCenterPage(CenterPage.Find("AI 智能中心","待审核"));
    }

    internal void OpenOverviewDemo()
    {
        var store=CrmStore.Current;
        const string phone="+12025550164",account="普通 B";
        store.AddCustomer(phone,"许宁");
        int owner=int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        store.AddTask(owner,"确认交流会报名资料",System.DateTime.Today);
        store.ReceiveMessages([new(account,"OV-DEMO-SOURCE",phone,"职业：设计师","收件",System.DateTimeOffset.UtcNow)]);
        store.SetGroup("专用 B","SG-DEMO","交流会报名群",true);
        store.ApplySyntheticBatch([new("专用 B","SG-DEMO","OV-DEMO-JOIN","进群",System.DateTimeOffset.UtcNow,phone)]);
        var directory=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(CrmQaWorkspace.Data,"接收演示")).FullName;
        store.SetFeed(account,directory);
        var file=System.IO.Path.Combine(directory,"retry.json");
        System.IO.File.WriteAllText(file,"[");
        try{store.ProcessFeed(account,"普通 WS",directory,file);}
        catch(System.Text.Json.JsonException){store.FailFeed(account,"retry.json · JSON 格式错误。演示文件已更正，可重试。");}
        System.IO.File.WriteAllText(file,System.Text.Json.JsonSerializer.Serialize(
            new[]{new{account,id="OV-DEMO-RETRY",phone,body="已收到活动说明。",direction="收件",at=System.DateTimeOffset.UtcNow}}));
        OpenCenterPage(CenterPage.Find("今日工作台","待办总览"));
    }

    internal void OpenAutomationDemo()
    {
        var store=CrmStore.Current;
        const string phone="+12025550182",title="核对新成员的报名资料";
        store.AddLocalRule(title,"进群",1);
        var rule=store.LocalRules().Single(r=>r.Title==title);
        store.EnableLocalRule(rule.Id,true);
        store.AddCustomer(phone,"许宁");
        store.ApplySyntheticBatch([new("专用 A","SG-01","AUTO-DEMO-JOIN","进群",System.DateTimeOffset.UtcNow,phone)]);
        var run=store.RuleHistory(new(rule.Id),0,10).Single();
        var reference=store.Register(run.Customer,Section.Registration,"本地产品交流会","待确认",System.DateTime.Today,null,"");
        store.LinkRuleTask(run.Task,run.Customer,reference);
        OpenCenterPage(CenterPage.Find("本地自动化","执行记录"));
    }

    internal void OpenPrivateInbox()=>NavigateModule("消息工作台");
    internal void OpenInboxDemo()
    {
        const string phone="+12025550155";
        var store=CrmStore.Current;
        var at=System.DateTimeOffset.UtcNow;
        store.AddCustomer(phone,"顾宁");
        store.ReceiveMessages([
            new("普通 A","demo-workbench-in",phone,"城市：苏州；职业：设计师","收件",at.AddMinutes(-3)),
            new("普通 A","demo-workbench-out",phone,"已记下，周五再联系。","发件",at),
            new("普通 B","demo-workbench-in",phone,"年龄：32","收件",at.AddMinutes(-1))]);
        OpenCenterPage(CenterPage.Find("普通 WS","私聊记录"));
        Operations.OpenConversation("普通 A",phone);
    }

    private void ReturnOverviewClick(object sender,RoutedEventArgs e)
    {
        ReturnOverview.Visibility=Visibility.Collapsed;
        OpenCenterPage(CenterPage.Find("今日工作台","待办总览"));
        Operations.FocusOverviewCard();
    }
    private bool openingMessageRecord;
    private void OpenCenterPage(CenterPage page)
    {
        if(PrimaryNav.SelectedItem is not NavigationViewItem selected || !Equals(selected.Tag,page.Destination.CenterRoute)){
            openingMessageRecord=page.Destination.Route=="普通 WS";
            try{NavigateModule(page.Destination.CenterRoute);}
            finally{openingMessageRecord=false;}
        }
        VisitPage(page);
    }

    private void VisitPage(CenterPage page)
    {
        ClearProfileOrigin();
        page=page.Destination;
        if(page.Route=="今日工作台" && page.Tab=="待办总览")ReturnOverview.Visibility=Visibility.Collapsed;
        if(page.Route=="专用 WS" && page.Tab!="身份核对")
        {
            if(GroupDesk.Visibility!=Visibility.Visible)NavigateModule("群组监控");
            GroupDesk.SelectTab(page.Tab switch {"群发言"=>3,"阅读统计"=>2,"进退动态"=>1,_=>0});
            if(page.Tab=="群目录")GroupDesk.FocusCatalog();
        }
        else
        {
            var account=GroupDesk.Account;
            GroupDesk.Leave();GroupDesk.Visibility=Visibility.Collapsed;
            Customers.LeaveDirectory();Customers.CloseAvatarViewer();Customers.Visibility=Visibility.Collapsed;
            Operations.Visibility=Visibility.Visible;
            Operations.OpenPage(page);
            if(page.Route=="专用 WS" && account.Length>0)Operations.UseGroupAccount(account);
        }
        pageDrilled=true;
        LocationText.Text=page.Center+"  /  "+page.Label;
    }
}
