using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckTaskDesk(string docs)
    {
        var store=CrmStore.Current;
        if(CrmQaWorkspace.Root==null || store.WorkspaceKind!="普通" || store.DirectoryCounts()[0]!=0)
            throw new InvalidOperationException("跟进工作台专项需要独立的空普通库。");
        var passed=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);passed.Add(name);}
        var day=DateTime.Today;
        string Day(DateTime date)=>date.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        int owner=store.AddCustomer("+12025550175","名单合成甲"),other=store.AddCustomer("+12025550176","名单合成乙");
        var reference=store.Register(owner,Section.Stock,"批次标的","跟进中",day,null,"");
        for(int i=0;i<34;i++)store.AddTask(owner,$"核对材料 {i:D2}",day.AddDays(-i%4),i==3?reference:null);
        store.AddTask(owner,"日期范围外",day.AddDays(-12));store.AddTask(other,"符号 %_ 项",day);
        var list=(ListView)Operations.FindName("Items");
        var commands=(CommandBar)Operations.FindName("Commands");
        Button Button(string name)=>(Button)Operations.FindName(name);
        ActivityItem[] Rows()=>list.Items.OfType<ActivityItem>().ToArray();
        AppBarButton Command(string label)=>commands.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
        ContentDialog? Popup()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault();
        async Task<ContentDialog> Dialog(string title){
            await AwaitCenterState(()=>Popup() is {} d && Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.CloseButtonText)),title);
            return Popup()!;
        }
        async Task Close(ContentDialog d,bool submit){
            Invoke(Under<Button>(d).Single(b=>Equals(b.Content,submit?d.PrimaryButtonText:d.CloseButtonText)));
            await AwaitCenterState(()=>Popup()==null && !Operations.IsWorking,"名单操作完成");
            await Operations.TaskListReady;
        }
        async Task Filter(string text,DateTime? start=null,DateTime? end=null,bool newest=false){
            Invoke(Button("TaskFilters"));var d=await Dialog("筛选跟进名单");
            Under<TextBox>(d).Single(b=>Equals(b.Header,"任务、客户、号码或原单")).Text=text;
            var dates=Under<CalendarDatePicker>(d).ToArray();
            dates[0].Date=start.HasValue?new DateTimeOffset(start.Value):null;
            dates[1].Date=end.HasValue?new DateTimeOffset(end.Value):null;
            Under<ComboBox>(d).Single(b=>Equals(b.Header,"排序")).SelectedIndex=newest?1:0;
            await Close(d,true);
            await AwaitCenterState(()=>!Operations.IsWorking && ((TextBlock)Operations.FindName("Summary")).Text.Contains(text) &&
                Button("TaskClear").Visibility==Visibility.Visible,"已应用筛选："+text);
        }
        string Due(string key)=>store.Query("SELECT due FROM task WHERE id=$p0",key).Single()[0];
        OpenCenterPage(CenterPage.Find("跟进任务","已到期"));await Operations.TaskListReady;
        Check(Rows().Length==CrmStore.TaskPageSize && Button("TaskNext").IsEnabled,"到期名单限制首屏读取条数");
        await Filter("%_");Check(Rows().Single().Title=="符号 %_ 项","搜索按字面匹配特殊符号");
        await Filter("+1 (202) 555-0176");Check(Rows().Single().Title=="符号 %_ 项","带格式的号码定位客户待办");
        await Filter(reference);Check(Rows().Single().EntryReference==reference,"原单编号定位关联任务");
        await Filter("名单合成甲",day.AddDays(-3),day,true);
        Check(Rows().Length==30 && Rows().First().DueDay==Day(day),"姓名、起止日期与倒序组合生效");
        var firstPage=Rows().Select(r=>r.Key).ToHashSet();
        Invoke(Button("TaskNext"));await AwaitCenterState(()=>Rows().Length==4 && !Operations.IsWorking,"显示第二页");
        var second=Rows();Check(second.All(r=>!firstPage.Contains(r.Key)) && second.All(r=>r.Title.StartsWith("核对材料")),"翻页命中剩余四项，无重叠或范围外任务");
        await CaptureCenter(Path.Combine(docs,"跟进工作台.png"));
        list.SelectedItem=second[2];Invoke(Command("打开客户"));
        await AwaitCenterState(()=>Customers.Visibility==Visibility.Visible && Customers.DetailCustomerId==owner,"定位第二页客户");
        Invoke(ReturnToGroup);
        await AwaitCenterState(()=>Operations.Visibility==Visibility.Visible && (list.SelectedItem as ActivityItem)?.Key==second[2].Key && !Operations.IsWorking,"恢复第二页选中项");
        Check(Rows().Select(r=>r.Key).SequenceEqual(second.Select(r=>r.Key)) && Button("TaskPrevious").IsEnabled,"从档案返回保留页码、条件、排序与选中待办");
        async Task<ContentDialog> Choose(int amount)
        {
            Invoke(Command("批量改期"));var d=await Dialog("批量调整本页待办日期");
            var choices=Under<CheckBox>(d).Where(c=>c.Tag is TaskDateChange).ToArray();
            Check(choices.Length==Rows().Length && !d.IsPrimaryButtonEnabled,"改期必须明确选择本页任务及日期");
            foreach(var choice in choices.Take(amount))choice.IsChecked=true;
            Under<CalendarDatePicker>(d).Single().Date=new DateTimeOffset(day.AddDays(4));
            await AwaitCenterState(()=>d.IsPrimaryButtonEnabled,"确认改期");
            return d;
        }
        var batch=await Choose(2);await Close(batch,false);
        Check(second.All(r=>Due(r.Key)==r.DueDay),"取消批量改期未写入");
        batch=await Choose(2);
        store.RescheduleTask(long.Parse(second[1].Key),second[1].DueDay!,day.AddDays(1));
        Invoke(Under<Button>(batch).Single(b=>Equals(b.Content,batch.PrimaryButtonText)));
        await AwaitCenterState(()=>Under<TextBlock>(batch).Any(t=>t.Text.Contains("本次调整未保存")),"并发冲突提示");
        Check(Due(second[0].Key)==second[0].DueDay && Due(second[1].Key)==Day(day.AddDays(1)),"其中一项已变化时整批回滚");
        await Close(batch,false);
        await AwaitCenterState(()=>Rows().Length==3 && !Operations.IsWorking,"刷新外部改期后的名单");
        batch=await Choose(3);await Close(batch,true);
        await AwaitCenterState(()=>Rows().Length==30 && !Operations.IsWorking,"末页消失回到有效页");
        Check(!Button("TaskPrevious").IsEnabled && !Button("TaskNext").IsEnabled && Rows().All(r=>firstPage.Contains(r.Key)),"成功改期后自动收回不存在的末页");
        Check(second.Where((r,i)=>i!=1).All(r=>Due(r.Key)==Day(day.AddDays(4))) && firstPage.All(id=>Due(id)!=Day(day.AddDays(4))),"仅勾选任务改期，其他名单记录不变");
        Invoke(Button("TaskClear"));await AwaitCenterState(()=>Button("TaskNext").IsEnabled,"清除自定义筛选");
        Check(Rows().All(r=>string.CompareOrdinal(r.DueDay,Day(day))<=0),"清除名单筛选后仍保留已到期入口范围");
        var doneId=long.Parse(second[0].Key);
        store.RecordFollowUp(owner,doneId,"已沟通","工作台专项回访","",null);
        OpenCenterPage(CenterPage.Find("跟进任务","已完成"));
        await Filter("名单合成甲");
        Check(Rows().Single().Key==doneId.ToString() && !commands.PrimaryCommands.OfType<AppBarButton>().Any(b=>b.Label=="批量改期"),"已完成名单按条件查询且无批量改期入口");
        Invoke(Command("打开客户"));await AwaitCenterState(()=>Customers.DetailCustomerId==owner && Customers.Visibility==Visibility.Visible,"完成项打开客户记录");
        await Customers.RecordsReady;
        Check(((ComboBox)Customers.FindName("RecordArea")).SelectedIndex==5 && ((FrameworkElement)Customers.FindName("VisitOrigin")).Visibility==Visibility.Collapsed,"已完成项进入客户跟进记录");
        Invoke(ReturnToGroup);await AwaitCenterState(()=>Operations.Visibility==Visibility.Visible && (list.SelectedItem as ActivityItem)?.Key==doneId.ToString() && !Operations.IsWorking,"返回已完成名单");
        Check(Operations.ActiveTab=="已完成" && ((TextBlock)Operations.FindName("Summary")).Text.Contains("名单合成甲"),"已完成名单往返保留筛选和任务");
        File.WriteAllText(Path.Combine(docs,"task-desk.json"),JsonSerializer.Serialize(new{workspace=store.WorkspaceKind,passed}));
    }
}
