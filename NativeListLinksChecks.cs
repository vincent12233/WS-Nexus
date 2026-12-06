using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckListLinks(string docs)
    {
        var store=CrmStore.Current;
        if(CrmQaWorkspace.Root==null || store.WorkspaceKind!="普通" || store.DirectoryCounts()[0]!=0)
            throw new InvalidOperationException("名单往返专项需要隔离的空普通库。");
        var passed=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);passed.Add(label);}
        var day=DateTime.Today;
        int owner=store.AddCustomer("+12025550131","往返专项甲"),other=store.AddCustomer("+12025550132","往返专项乙");
        for(int i=0;i<53;i++)store.AddCustomer("+1202555"+(200+i).ToString("D4"),"名单成员"+i.ToString("D2"));
        var refs=Enumerable.Range(0,34).Select(i=>store.Register(owner,Section.Stock,"流水专项"+i,"跟进中",day.AddDays(-i),null,"")).ToArray();
        var outside=store.Register(other,Section.Stock,"其他客户的原单","跟进中",day,null,"");
        var list=(ListView)Operations.FindName("Items");
        var summary=(TextBlock)Operations.FindName("Summary");
        var bar=(CommandBar)Operations.FindName("Commands");
        ActivityItem[] Rows()=>list.Items.OfType<ActivityItem>().ToArray();
        AppBarButton Command(string label)=>bar.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
        async Task Press(string label){Invoke(Command(label));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,label);}
        async Task Open(string command,int id)
        {
            Invoke(Command(command));
            await AwaitCenterState(()=>Customers.Visibility==Visibility.Visible && Customers.DetailCustomerId==id && ReturnToGroup.Visibility==Visibility.Visible,"打开名单客户");
        }
        async Task Back()
        {
            Invoke(ReturnToGroup);
            await AwaitCenterState(()=>Operations.Visibility==Visibility.Visible && ReturnToGroup.Visibility==Visibility.Collapsed,"从档案返回名单");
            await NextPaint();
        }
        async Task<ContentDialog> Dialog(string title)
        {
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child))
                .FirstOrDefault(d=>Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
            await AwaitCenterState(()=>Find()!=null,title);return Find()!;
        }
        OpenCenterPage(CenterPage.Find("数据中心","业务流水"));
        Invoke(Command("筛选流水"));var filter=await Dialog("筛选业务流水");
        Under<TextBox>(filter).Single(b=>Equals(b.Header,"原单、业务内容、客户或号码")).Text="+1 (202) 555-0131";
        Invoke(Under<Button>(filter).Single(b=>Equals(b.Content,filter.PrimaryButtonText)));
        await AwaitCenterState(()=>!Operations.IsWorking && summary.Text.Contains("共 34 笔"),"应用流水筛选");
        Check(Rows().Length==30 && Rows().All(r=>refs.Contains(r.Key)),"四台账流水按号码筛选并限制每页读取量");
        await Press("下一页");var second=Rows();
        Check(second.Length==4 && second.All(r=>refs.Contains(r.Key)),"第二页仅包含剩余四张原单");
        list.SelectedItem=second[2];await Open("打开客户",owner);await Back();
        Check((list.SelectedItem as ActivityItem)?.Key==second[2].Key && summary.Text.Contains("第 2 页") && summary.Text.Contains("555-0131"),"流水返回保留原单、页码和号码筛选");
        var csv=Path.Combine(docs,"流水专项.csv");
        Operations.JournalDestination=_=>Task.FromResult<string?>(csv);
        try{await Press("导出当前流水");}finally{Operations.JournalDestination=WorkspaceFiles.PickCsvDestination;}
        var lines=File.ReadAllLines(csv);
        Check(lines.Length==35 && refs.All(reference=>lines.Count(l=>l.Contains(reference))==1) && !lines.Any(l=>l.Contains(outside)),"从第二页导出全部 34 张匹配原单且不混入其他客户");
        await Press("本单待办");
        Check(Operations.ActiveRoute=="跟进任务" && Rows().Length==0,"无待办原单可查看本单空名单");
        await Open("打开客户",owner);await Back();
        Check(Operations.ActiveRoute=="跟进任务" && Rows().Length==0 && summary.Text.Contains(second[2].Key),"返回空待办名单保留原单范围");
        await Press("返回业务流水");
        Check((list.SelectedItem as ActivityItem)?.Key==second[2].Key && summary.Text.Contains("第 2 页"),"从本单待办跨页定位原单");
        await CaptureCenter(Path.Combine(docs,"业务流水往返.png"));

        foreach(var city in new[]{true,false})
        {
            var route=city?"分类视图":"来源管理";
            var tab=city?"城市":"首次来源";
            OpenCenterPage(CenterPage.Find(route,tab));
            var bucket=Rows().Single(r=>r.Key==(city?"未登记":"人工建档"));
            list.SelectedItem=bucket;await Press(city?"查看名单":"查看来源明细");
            var directory=Operations.ReportDirectory??throw new InvalidOperationException("缺少报表名单");
            T Field<T>(string name) where T:FrameworkElement=>(T)directory.FindName(name);
            var search=Field<TextBox>("SearchBox");search.Text="名单成员";
            await AwaitCenterState(()=>Field<TextBlock>("CountText").Text.Contains("53"),"搜索范围内客户");
            Invoke(Field<Button>("NextPage"));
            var table=Field<ListView>("RowList");
            await AwaitCenterState(()=>table.Items.Count==3,"第二页客户");
            await ClickDirectoryRow(table,1);
            int selected=directory.DetailCustomerId!.Value;
            var toolbar=Field<Button>("TableActions");
            var menu=(MenuFlyout)toolbar.Flyout;
            menu.ShowAt(toolbar);
            await AwaitCenterState(()=>menu.IsOpen,"打开表格菜单");
            var pick=menu.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text=="选择本页");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(pick).GetPattern(PatternInterface.Invoke)).Invoke();
            menu.Hide();
            await AwaitCenterState(()=>Field<TextBlock>("SelectionSummary").Text=="已选 3 条","勾选当前页");
            var selectedCount=Field<TextBlock>("PageCount").Text;
            await Open("打开客户",selected);await Back();await directory.DirectoryReady;
            Check(ReferenceEquals(Operations.ReportDirectory,directory) && directory.DetailCustomerId==selected && search.Text=="名单成员" &&
                Field<TextBlock>("PageCount").Text==selectedCount && Field<TextBlock>("SelectionSummary").Text=="已选 3 条" && table.Items.Count==3 && Under<CheckBox>((Grid)table.Items[1]).First().IsChecked==true,
                tab+"名单往返保留搜索、页码、勾选和当前客户");
            await Press(city?"返回分类":"返回来源分析");
            Check((list.SelectedItem as ActivityItem)?.Key==bucket.Key,tab+"返回原分组并定位");
        }
        OpenCenterPage(CenterPage.Find("数据中心","客户资料"));
        await Press("下一页");var dataRow=Rows().Last();list.SelectedItem=dataRow;
        int dataId=int.Parse(dataRow.Key);await Open("打开主档",dataId);await Back();
        Check((list.SelectedItem as ActivityItem)?.Key==dataRow.Key && summary.Text.Contains("第 2 页"),"客户资料返回准确的分页和选中行");
        await Open("打开主档",dataId);store.ArchiveCustomer(dataId,"专项状态变化",false);await Back();
        Check(list.SelectedItem==null && !Rows().Any(r=>r.Key==dataRow.Key),"档案在查看期间封存后刷新名单并清除失效选择");

        var now=DateTimeOffset.UtcNow;
        store.SetGroup("专用 A","LK-A","专项群",true);
        var feed=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Root!,"list-check-input")).FullName;
        store.SetFeed("专用 A",feed);
        var batch=Path.Combine(feed,"group-events.json");
        File.WriteAllText(batch,JsonSerializer.Serialize(new[]{
            new{type="群组事件",group="LK-A",id="visit-join",@event="进群",at=now,phone="+12025550131"},
            new{type="群组事件",group="LK-A",id="visit-leave",@event="退群",at=now.AddMinutes(1),phone="+12025550131"}}));
        store.ProcessFeed("专用 A","专用 WS",feed,batch);
        OpenCenterPage(CenterPage.Find("今日工作台","待办总览"));
        var card=Under<Button>((Grid)Operations.FindName("QueueCards")).Single(b=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("群组提醒，"));
        Invoke(card);await AwaitCenterState(()=>ReturnOverview.Visibility==Visibility.Visible && Operations.ActiveTab=="待处理","进入群组提醒");
        var notice=Rows().Single(r=>r.Title.StartsWith("退群"));list.SelectedItem=notice;
        await Open("打开成员主档",owner);await Back();
        Check((list.SelectedItem as ActivityItem)?.Key==notice.Key && ReturnOverview.Visibility==Visibility.Visible,"同客户多事件返回到原退群提醒，并保留总览返回入口");
        await Open("打开成员主档",owner);NavigateModule("消息工作台");
        Check(ReturnToGroup.Visibility==Visibility.Collapsed && Customers.Visibility==Visibility.Collapsed,"主动离开后释放原名单返回入口");
        File.WriteAllText(Path.Combine(docs,"list-links.json"),JsonSerializer.Serialize(new{workspace=store.WorkspaceKind,passed}));
    }
}
