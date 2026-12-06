using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckDueVisit(string docs)
    {
        var store=CrmStore.Current;
        if(CrmQaWorkspace.Root==null || store.WorkspaceKind!="普通" || store.DirectoryCounts()[0]!=0)
            throw new InvalidOperationException("到期回访专项需要隔离的空普通库。");
        var passed=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);passed.Add(label);}
        var day=DateTime.Today;
        int owner=store.AddCustomer("+12025550131","回访专项甲"),other=store.AddCustomer("+12025550132","回访专项乙");
        string reference=store.Register(owner,Section.Stock,"专项标的","跟进中",day,null,"");
        store.AddTask(owner,"同客户另一个待办",day.AddDays(-1));
        store.AddTask(other,"另一客户今天到期",day);
        store.AddTask(owner,"核对本单资料",day,reference);
        long task=long.Parse(store.Query("SELECT id FROM task WHERE title=$p0","核对本单资料").Single()[0]);
        var list=(ListView)Operations.FindName("Items");
        var bar=(CommandBar)Operations.FindName("Commands");
        var cards=(Grid)Operations.FindName("QueueCards");
        var pinned=(Button)Customers.FindName("VisitOriginAction");
        AppBarButton Cmd(string label)=>bar.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
        Button Card()=>cards.Children.OfType<Button>().Single(b=>AutomationProperties.GetName(b).StartsWith("到期跟进，"));
        ActivityItem[] Rows()=>list.Items.OfType<ActivityItem>().ToArray();
        int Count()=>int.Parse(AutomationProperties.GetName(Card()).Split('，')[1]);
        ContentDialog? Popup()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault();
        async Task<ContentDialog> WaitDialog(string title)
        {
            await AwaitCenterState(()=>Popup() is {} d && Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.CloseButtonText)),title);
            return Popup()!;
        }
        async Task Close(ContentDialog d,bool save)
        {
            Invoke(Under<Button>(d).Single(b=>Equals(b.Content,save?d.PrimaryButtonText:d.CloseButtonText)));
            await AwaitCenterState(()=>Popup()==null && !Operations.IsWorking,"关闭表单");
        }
        async Task OpenCustomer(string title,int customer)
        {
            list.SelectedItem=Rows().Single(r=>r.Title==title);
            Invoke(Cmd("打开客户"));
            await AwaitCenterState(()=>Customers.Visibility==Visibility.Visible && Customers.DetailCustomerId==customer &&
                ((TextBlock)Customers.FindName("VisitOriginLabel")).Text==title && ReturnToGroup.Visibility==Visibility.Visible,"待办定位到客户");
            await Customers.DirectoryReady;
        }
        OpenCenterPage(CenterPage.Find("今日工作台","待办总览"));
        Invoke(Cmd("筛选总览"));var filter=await WaitDialog("筛选运营总览");
        Under<ComboBox>(filter).Single(b=>Equals(b.Header,"到期跟进")).SelectedItem="今天到期";
        await Close(filter,true);Check(Count()==2,"今天到期筛选排除逾期事项");
        Invoke(Card());await AwaitCenterState(()=>Operations.ActiveTab=="已到期" && Rows().Length==2,"进入到期名单");
        await OpenCustomer("核对本单资料",owner);
        Check(((TextBlock)Customers.FindName("VisitOriginDate")).Text.Contains("#"+task),"档案显示选中待办的编号与到期日期");
        await CaptureCenter(Path.Combine(docs,"从到期待办打开客户.png"));
        Invoke(pinned);var visit=await WaitDialog("登记回访");
        Check(Under<TextBlock>(visit).Any(t=>t.Text.Contains("核对本单资料") && t.Text.Contains(reference)),"回访表单锁定原任务和原单");
        await Close(visit,false);
        Check(Customers.DetailCustomerId==owner && store.Query("SELECT done FROM task WHERE id=$p0",task).Single()[0]=="0","取消回访后任务仍待处理");
        Invoke(ReturnToGroup);await AwaitCenterState(()=>Operations.Visibility==Visibility.Visible && Operations.ActiveTab=="已到期","返回未处理名单");
        Check((list.SelectedItem as ActivityItem)?.Key==task.ToString() && Rows().Length==2 && ReturnOverview.Visibility==Visibility.Visible,"只查看后返回保留今日筛选和原选中行");
        await OpenCustomer("核对本单资料",owner);Invoke(pinned);visit=await WaitDialog("登记回访");
        var note=Under<TextBox>(visit).Single(t=>Equals(t.Header,"沟通记录"));
        note.Text="已完成资料核对";
        Under<CheckBox>(visit).Single(b=>Equals(b.Content,"安排下次跟进")).IsChecked=true;
        Under<TextBox>(visit).Single(t=>Equals(t.Header,"下次跟进事项")).Text="下次确认材料";
        Under<CalendarDatePicker>(visit).Single().Date=new DateTimeOffset(day.AddDays(2));
        await Close(visit,true);
        await AwaitCenterState(()=>Operations.Visibility==Visibility.Visible && Operations.ActiveTab=="已到期" && Rows().Length==1,"保存回访并返回名单");
        Check(Rows().Single().Title=="另一客户今天到期" && (list.SelectedItem as ActivityItem)?.Title==Rows()[0].Title,"返回同一筛选，已办移出并选中邻近待办");
        Check(store.Query("SELECT done FROM task WHERE id=$p0",task).Single()[0]=="1" &&
            store.Query("SELECT done FROM task WHERE title=$p0","同客户另一个待办").Single()[0]=="0","只完成来源任务，同客户其他待办不变");
        var next=store.Query("SELECT t.customer_id,t.due,l.ref FROM task t LEFT JOIN task_entry l ON l.task_id=t.id WHERE title=$p0 AND done=0","下次确认材料").Single();
        Check(next[0]==owner.ToString() && next[1]==day.AddDays(2).ToString("yyyy-MM-dd") && next[2]==reference,"下次待办继承客户与原单，日期正确");
        Check(store.EntryHistory(store.FindEntry(reference)!,0,20).Count(r=>r[1]=="回访记录" && r[2].Contains("已完成资料核对"))==1,"原单仅新增一条回访");
        Invoke(ReturnOverview);await AwaitCenterState(()=>Operations.ActiveTab=="待办总览","返回运营总览");
        Check(Count()==1 && AutomationProperties.GetName(Card()).Contains("今天到期"),"返回总览保留筛选并刷新数量");
        Invoke(Card());await AwaitCenterState(()=>Operations.ActiveTab=="已到期","重新进入今日名单");
        await OpenCustomer("另一客户今天到期",other);
        Invoke(pinned);visit=await WaitDialog("登记回访");
        Under<TextBox>(visit).Single(t=>Equals(t.Header,"沟通记录")).Text="已联系，无需后续";
        await Close(visit,true);
        await AwaitCenterState(()=>Operations.Visibility==Visibility.Visible && Operations.ActiveTab=="已到期" && Rows().Length==0,"完成最后一项返回空名单");
        Check(list.SelectedItem==null && store.Query("SELECT id FROM task WHERE customer_id=$p0 AND done=0",other).Length==0,"未勾选下次跟进时不生成待办，最后一项处理后原筛选可为空");
        OpenCenterPage(CenterPage.Find("今日工作台","近期跟进"));
        string nextDay=next[1];
        list.SelectedItem=Rows().Single(row=>row.Key==nextDay);
        Invoke(Cmd("查看对应任务"));
        await AwaitCenterState(()=>Operations.ActiveTab=="待跟进" && Rows().Length==1,"按选定日期查看下一次待办");
        await OpenCustomer("下次确认材料",owner);
        Invoke(pinned);visit=await WaitDialog("登记回访");
        var nextKey=long.Parse(store.Query("SELECT id FROM task WHERE title=$p0","下次确认材料").Single()[0]);
        store.FinishTask(nextKey);
        Under<TextBox>(visit).Single(t=>Equals(t.Header,"沟通记录")).Text="并发提交测试";
        Invoke(Under<Button>(visit).Single(b=>Equals(b.Content,visit.PrimaryButtonText)));
        await AwaitCenterState(()=>Under<TextBlock>(visit).Any(t=>t.Text.Contains("任务已处理")),"拒绝已处理任务的二次提交");
        Check(Popup()==visit && !store.History(owner).Any(r=>r[2].Contains("并发提交测试")),"任务在表单打开期间被处理时不会重复记回访");
        await Close(visit,false);Invoke(ReturnToGroup);
        await AwaitCenterState(()=>Operations.Visibility==Visibility.Visible && Operations.ActiveTab=="待跟进" && Rows().Length==0,"返回指定日期的空名单");
        Check(((TextBlock)Operations.FindName("Summary")).Text.Contains(nextDay) && ReturnOverview.Visibility==Visibility.Collapsed,"近期跟进保留原日期，未混入其他日期的任务");
        File.WriteAllText(Path.Combine(docs,"due-visit.json"),JsonSerializer.Serialize(new{workspace=store.WorkspaceKind,passed}));
    }
}
