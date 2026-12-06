using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckCustomerOperations(string docs)
    {
        var passed=new List<string>();var store=CrmStore.Current;
        void Check(bool valid,string name)
        {
            if(!valid)throw new InvalidOperationException(name);
            passed.Add(name);File.WriteAllText(Path.Combine(docs,"customer-operations.json"),JsonSerializer.Serialize(passed));
        }
        ContentDialog? Dialog(string title)=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
            .SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,title));
        async Task<ContentDialog> WaitDialog(string title)
        {
            await AwaitCenterState(()=>Dialog(title)!=null,"打开"+title);return Dialog(title)!;
        }
        TextBox Input(ContentDialog d,string header)=>Under<TextBox>(d).Single(t=>Equals(t.Header,header));
        void Press(ContentDialog d,string label)=>Invoke(Under<Button>(d).First(b=>Equals(b.Content,label)));
        var viewButton=(Button)Customers.FindName("ViewMenu");
        async Task<ContentDialog> ViewAction(string label,string title)
        {
            Invoke(viewButton);await NextPaint();
            var flyout=(MenuFlyout)viewButton.Flyout;
            var item=flyout.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text==label);
            var peer=new MenuFlyoutItemAutomationPeer(item);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            return await WaitDialog(title);
        }

        int id=int.Parse(store.Query("SELECT id FROM reporting_customer ORDER BY id LIMIT 1")[0][0]);
        var person=store.FindCustomer(id)!;
        store.SaveAttribution(id,person.Attribution,new("合成渠道","","合成助理"));
        var ops=store.OperationalProfile(id);
        store.SaveOperationalFields(id,ops,"合成负责人",ops.Stage,ops.Qualification);
        NavigateModule("客户运营中心");Customers.Navigate(Section.Master);await Customers.DirectoryReady;
        var filter=await ViewAction("筛选客户名单","筛选客户名单");
        Input(filter,"客户渠道").Text="合成渠道";Input(filter,"跟进助理").Text="合成助理";Input(filter,"负责人").Text="合成负责人";
        Under<ComboBox>(filter).Single(b=>Equals(b.Header,"跟进情况")).SelectedItem="尚无回访记录";
        Press(filter,"应用筛选");
        var list=(ListView)Customers.FindName("RowList");
        await AwaitCenterState(()=>list.Items.Count==1 && list.Items[0] is Grid {Tag:DirectoryRow row} && row.Customer.Id==id,"交集筛选结果");
        ((TextBox)Customers.FindName("SearchBox")).Text=person.Number;
        ((ComboBox)Customers.FindName("SortRows")).SelectedIndex=2;
        await Customers.DirectoryReady;
        var save=await ViewAction("保存当前视图","保存当前视图");Input(save,"视图名称").Text="回访名单";Press(save,"保存");
        await AwaitCenterState(()=>store.DirectoryViews().Length==1 && Dialog("保存当前视图")==null,"视图入库");
        var reopened=new CrmStore(CrmQaWorkspace.Data,true);
        var saved=reopened.DirectoryViews().Single();
        var other=new CrmStore(Path.Combine(CrmQaWorkspace.Data,"other-workspace"),false);
        bool duplicate=false;try{store.AddDirectoryView(saved.Name,saved.View);}catch(ArgumentException){duplicate=true;}
        Check(duplicate && other.DirectoryViews().Length==0 && saved.View.Attribution==new DirectoryFilters("合成渠道","合成负责人","合成助理",DirectoryFollowUp.Unrecorded) &&
            saved.View.Query==person.Number && saved.View.Sort==2,"组合筛选持久化、同名保护和工作区隔离");
        Customers.Navigate(Section.Deposit);await Customers.DirectoryReady;
        var manage=await ViewAction("已存视图","已存视图");Press(manage,"应用视图");
        await AwaitCenterState(()=>Customers.CurrentCategory=="主档案" && list.Items.Count==1 && ((Button)Customers.FindName("ViewMenu")).Content as string=="已筛选","跨分类恢复名单");
        await Customers.DirectoryReady;
        Check(list.Items[0] is Grid {Tag:DirectoryRow restored} && restored.Customer.Id==id && ((ComboBox)Customers.FindName("SortRows")).SelectedIndex==2,"跨分类应用恢复客户和排序");
        await CaptureCenter(Path.Combine(docs,"名单视图.png"));

        store.AddTask(id,"验收人工回访",DateTime.Today);
        long task=long.Parse(store.Query("SELECT id FROM task WHERE title='验收人工回访'").Single()[0]);
        OpenCenterPage(CenterPage.Find("跟进任务","待跟进"));
        var tasks=(ListView)Operations.FindName("Items");tasks.SelectedItem=tasks.Items.Cast<ActivityItem>().Single(i=>i.Key==task.ToString());
        var action=((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="登记回访");
        Invoke(action);var visit=await WaitDialog("登记回访");
        Input(visit,"沟通记录").Text="已确认下次联系时间";
        Under<CheckBox>(visit).Single(b=>Equals(b.Content,"安排下次跟进")).IsChecked=true;
        Press(visit,"保存回访");await NextPaint();
        Check(Dialog("登记回访")!=null && store.Query("SELECT done FROM task WHERE id=$p0",task)[0][0]=="0" && store.LatestFollowUp(id).Length==0,"缺少下次事项时保留任务并阻止提交");
        Input(visit,"下次跟进事项").Text="下次确认资料";var due=DateTime.Today.AddDays(3);
        Under<CalendarDatePicker>(visit).Single().Date=new DateTimeOffset(due);
        await CaptureCenter(Path.Combine(docs,"任务回访.png"));
        Press(visit,"保存回访");
        await AwaitCenterState(()=>!Operations.IsWorking && Dialog("登记回访")==null,"保存回访");
        bool refused=false;try{store.RecordFollowUp(id,task,"已沟通","重复提交","下次确认资料",due);}catch(InvalidOperationException){refused=true;}
        Check(refused && reopened.Query("SELECT done FROM task WHERE id=$p0",task)[0][0]=="1" &&
            reopened.Query("SELECT due FROM task WHERE customer_id=$p0 AND title='下次确认资料'",id).Single()[0]==due.ToString("yyyy-MM-dd") &&
            reopened.History(id).Count(r=>r[1]=="回访记录" && r[2].Contains("已确认下次联系时间"))==1,"回访、完成、下次任务同时保存且重放不重复");
        var any=DirectoryFilters.Any;
        store.AddTask(id,"逾期条件验证",DateTime.Today.AddDays(-1));
        var pending=reopened.ReadDirectory(Section.Master,person.Number,0,0,0,50,attribution:any with{FollowUp=DirectoryFollowUp.Pending});
        var overdue=reopened.ReadDirectory(Section.Master,person.Number,0,0,0,50,attribution:any with{FollowUp=DirectoryFollowUp.Overdue});
        if(pending.Total!=1 || overdue.Total!=1)throw new InvalidOperationException("待办和逾期范围未命中所选客户");
        long testTask=long.Parse(store.Query("SELECT id FROM task WHERE title='逾期条件验证'").Single()[0]);
        store.FinishTask(testTask);
        var dueIds=store.Query("SELECT customer_id FROM task WHERE done=0 AND due<$p0 AND customer_id=$p1",DateTime.Today.ToString("yyyy-MM-dd"),id);
        if(reopened.ReadDirectory(Section.Master,person.Number,0,0,0,50,attribution:any with{FollowUp=DirectoryFollowUp.Overdue}).Total!=(dueIds.Length>0?1:0))
            throw new InvalidOperationException("已完成的任务仍计入逾期条件");
        var view=saved.View;
        Check(reopened.ReadDirectory(view.Category,view.Query,view.Investor,view.Sort,0,50,attribution:view.Attribution).Total==0,
            "记录回访后自动移出尚无回访名单");
        NavigateModule("客户运营中心");await Customers.DirectoryReady;
        if(list.Items.Count!=0)throw new InvalidOperationException("回访后旧名单仍包含已回访客户");
        var reset=Under<Button>((FrameworkElement)Customers.FindName("EmptyState")).Single(b=>b.Visibility==Visibility.Visible);
        if(!Equals(reset.Content,"清除搜索和筛选"))throw new InvalidOperationException("空名单未提供清除筛选入口");
        Invoke(reset);await AwaitCenterState(()=>list.Items.Count>0,"清除名单条件");
        Customers.OpenMaster(id);
        var last=(TextBlock)Customers.FindName("LastFollowUp");
        await AwaitCenterState(()=>last.Text.Contains("已确认下次联系时间"),"主档最近回访");
        Invoke((Button)Customers.FindName("RecordVisit"));var manual=await WaitDialog("登记回访");
        Input(manual,"沟通记录").Text="主档独立回访";Press(manual,"保存回访");
        await AwaitCenterState(()=>last.Text.Contains("主档独立回访"),"更新主档回访");
        Check(reopened.History(id).Count(r=>r[1]=="回访记录")==2,"客户详情直接记录回访并保留两次历程");
        manage=await ViewAction("已存视图","已存视图");Press(manage,"移除");
        var remove=await WaitDialog("移除名单视图");Press(remove,"确认移除");
        await AwaitCenterState(()=>reopened.DirectoryViews().Length==0,"移除筛选视图");
        Check(store.FindCustomer(id)!=null && store.LatestFollowUp(id).Length==1,"移除视图保留客户和回访");
    }
}
