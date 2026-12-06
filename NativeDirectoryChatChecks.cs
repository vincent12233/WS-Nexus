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
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckDirectoryChat(string docs)
    {
        var store=CrmStore.Current;
        if(CrmQaWorkspace.Root==null || store.WorkspaceKind!="普通" || store.DirectoryCounts()[0]!=0)
            throw new InvalidOperationException("需要隔离的空普通库。");
        var passed=new List<string>();
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);passed.Add(label);}
        static T Control<T>(FrameworkElement parent,string name) where T:FrameworkElement=>(T)parent.FindName(name);
        async Task<ContentDialog> Dialog(string title){
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child))
                .FirstOrDefault(d=>Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
            await AwaitCenterState(()=>Find()!=null,title);return Find()!;
        }
        void Submit(ContentDialog d)=>Invoke(Under<Button>(d).Single(b=>Equals(b.Content,d.PrimaryButtonText)));
        for(int i=0;i<84;i++)store.AddCustomer("+1202555"+(1000+i),"名单往返"+i.ToString("D2"));
        NavigateModule("客户运营中心");
        var main=Customers;var table=Control<ListView>(main,"RowList");
        var search=Control<TextBox>(main,"SearchBox");search.Text="名单往返";
        await AwaitCenterState(()=>Control<TextBlock>(main,"CountText").Text.Contains("84") && table.Items.Count==50,"加载客户名单");
        Invoke(Control<Button>(main,"NextPage"));await AwaitCenterState(()=>table.Items.Count==34,"进入第二页");
        await ClickDirectoryRow(table,20);
        var person=((DirectoryRow)((Grid)table.Items[20]).Tag).Customer;
        var phone=person.Number;
        void Seed(string account){
            var folder=Directory.CreateDirectory(Path.Combine(CrmQaWorkspace.Root!,account)).FullName;
            store.SetFeed(account,folder);
            var path=Path.Combine(folder,"local.json");
            File.WriteAllText(path,JsonSerializer.Serialize(new[]{new{id="shared",phone,body=account+" 的合成消息",direction="收件",at=DateTimeOffset.UtcNow}}));
            store.ProcessFeed(account,"普通 WS",folder,path);
        }
        Seed("普通 A");Seed("普通 B");
        var selection=Control<TextBlock>(main,"SelectionSummary");
        var toolbar=Control<Button>(main,"TableActions");var menu=(MenuFlyout)toolbar.Flyout;
        menu.ShowAt(toolbar);await AwaitCenterState(()=>menu.IsOpen,"打开表格操作");
        var item=menu.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text=="选择本页");
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();menu.Hide();
        await AwaitCenterState(()=>selection.Text=="已选 34 条","勾选名单");
        var scroll=Under<ScrollViewer>(table).First();
        scroll.ChangeView(null,300,null,true);await AwaitCenterState(()=>Math.Abs(scroll.VerticalOffset-300)<2,"滚动名单");
        var y=scroll.VerticalOffset;
        var extended=Control<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(main,"ExtendedColumns");
        extended.IsChecked=true;await main.DirectoryReady;
        var horizontal=Control<ScrollViewer>(main,"HorizontalTable");
        await AwaitCenterState(()=>horizontal.ScrollableWidth>100,"扩展表格可横向滚动");
        horizontal.ChangeView(100,null,null,true);
        await AwaitCenterState(()=>Math.Abs(horizontal.HorizontalOffset-100)<2,"滚动到扩展列");
        scroll.ChangeView(null,y,null,true);await AwaitCenterState(()=>Math.Abs(scroll.VerticalOffset-y)<2,"定位原行");
        async Task Open(CustomerCenter directory,string account="普通 A"){
            Invoke(Control<Button>(directory,"LinkedConversation"));
            var choose=await Dialog("选择会话账号");Under<ComboBox>(choose).Single().SelectedItem=account;Submit(choose);
            await AwaitCenterState(()=>BackToDirectory.Visibility==Visibility.Visible && Operations.ActiveTab=="私聊记录" &&
                Equals(Control<ComboBox>(Operations,"AccountPicker").SelectedItem,account) && Equals(Control<ComboBox>(Operations,"Conversation").SelectedItem,phone),"打开指定普通账号会话");
        }
        async Task Back(CustomerCenter directory){
            Invoke(BackToDirectory);
            await AwaitCenterState(()=>chatExcursion==null && directory.DetailCustomerId==person.Id,"恢复来源名单");
            await DirectoryResumeReady;await NextPaint();
        }
        async Task Visit(string note,bool schedule=false){
            Invoke(Control<Button>(Operations,"ChatVisit"));
            var dialog=await Dialog("登记回访");
            Under<TextBox>(dialog).Single(t=>Equals(t.Header,"沟通记录")).Text=note;
            if(schedule){
                Under<CheckBox>(dialog).Single().IsChecked=true;
                Under<TextBox>(dialog).Single(t=>Equals(t.Header,"下次跟进事项")).Text=note+"下次";
            }
            Submit(dialog);
            await AwaitCenterState(()=>store.LatestFollowUp(person.Id).Any(r=>r[1].Contains(note)),"保存回访");
        }
        Invoke(Control<Button>(main,"LinkedConversation"));var cancelledAccount=await Dialog("选择会话账号");
        cancelledAccount.Hide();await NextPaint();
        Check(chatExcursion==null && selection.Text=="已选 34 条" && main.DetailCustomerId==person.Id,"取消账号选择留在原名单");
        await Open(main,"普通 B");
        Check(Control<ListView>(Operations,"Items").Items.Count==1 && Control<ListView>(Operations,"Items").Items.Cast<ActivityItem>().Single().Detail.Contains("普通 B"),"同号多账号只显示所选账号的消息");
        Invoke(Control<Button>(Operations,"ChatVisit"));var cancel=await Dialog("登记回访");cancel.Hide();await NextPaint();
        Check(store.LatestFollowUp(person.Id).Length==0,"取消回访不写记录");
        await Visit("主档私聊复核",true);
        await CaptureCenter(Path.Combine(docs,"关联私聊.png"));
        await Back(main);
        File.WriteAllText(Path.Combine(docs,"return-position.json"),JsonSerializer.Serialize(new{search=search.Text,selection=selection.Text,page=Control<TextBlock>(main,"PageCount").Text,expected=y,actual=scroll.VerticalOffset,id=main.DetailCustomerId,person.Id}));
        Check(search.Text=="名单往返" && selection.Text=="已选 34 条" && Control<TextBlock>(main,"PageCount").Text.StartsWith("2 /") &&
            Math.Abs(horizontal.HorizontalOffset-100)<2 && Math.Abs(scroll.VerticalOffset-y)<2 && main.DetailCustomerId==person.Id,"主档返回恢复第二页、筛选、勾选、当前客户及横纵滚动");
        Check(store.Query("SELECT customer_id FROM task WHERE title=$p0","主档私聊复核下次").Single()[0]==person.Id.ToString() &&
            store.LatestFollowUp(person.Id).Single()[1].Contains("普通 B"),"回访及下次跟进归属正确客户并保留私聊来源");
        await CaptureCenter(Path.Combine(docs,"返回原名单.png"));
        var day=DateTime.Today;
        store.SetCustomerFlag(person.Id,Section.Active,true);store.SetCustomerFlag(person.Id,Section.Vip,true);
        store.Register(person.Id,Section.Stock,"同客户跟票一","跟进中",day,null,"");
        store.Register(person.Id,Section.Stock,"同客户跟票二","跟进中",day,null,"");
        store.Register(person.Id,Section.Registration,"本地报名","待确认",day,null,"");
        store.Register(person.Id,Section.Account,"本地开户","办理中",day,null,"");
        store.Register(person.Id,Section.Deposit,"本地入金一","待核实",day,5,"USD");
        store.Register(person.Id,Section.Deposit,"本地入金二","待核实",day,8,"USD");
        foreach(var section in new[]{Section.Active,Section.Vip,Section.Stock,Section.Registration,Section.Account,Section.Deposit}){
            main.Navigate(section);await main.DirectoryReady;
            await ClickDirectoryRow(table,table.Items.Count-1);
            var entry=main.CurrentEntryReference;
            await Open(main);
            if(entry!=null){
                var note="核对 "+entry;
                await Visit(note,section==Section.Stock);
                Check(store.EntryHistory(store.FindEntry(entry)!,0,20).Any(r=>r[1]=="回访记录" && r[2].Contains(note)),main.CurrentCategory+"回访关联选中的原单");
            }
            await Back(main);Check(main.DetailCustomerId==person.Id && main.CurrentEntryReference==entry,main.CurrentCategory+"返回同一客户和记录");
        }
        foreach(bool city in new[]{true,false}){
            OpenCenterPage(CenterPage.Find(city?"分类视图":"来源管理",city?"城市":"首次来源"));
            var rows=Control<ListView>(Operations,"Items");
            rows.SelectedItem=rows.Items.Cast<ActivityItem>().Single(r=>r.Key==(city?"未登记":"人工建档"));
            var commands=Control<CommandBar>(Operations,"Commands");
            Invoke(commands.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==(city?"查看名单":"查看来源明细")));
            await AwaitCenterState(()=>Operations.ReportDirectory is {IsLoaded:true} && !Operations.IsWorking,"打开分组名单");
            var directory=Operations.ReportDirectory!;
            await directory.DirectoryReady;
            var query=Control<TextBox>(directory,"SearchBox");query.Text=phone;
            var list=Control<ListView>(directory,"RowList");
            try{await AwaitCenterState(()=>list.Items.Count==1,"筛选分组名单");}
            catch(Exception error){throw new InvalidOperationException($"{directory.ReportScope} · {query.Text} · {Control<TextBlock>(directory,"CountText").Text} · {list.Items.Count} · {phone} · {ReferenceEquals(directory,Operations.ReportDirectory)}",error);}await ClickDirectoryRow(list,0);
            await Open(directory);await Back(directory);
            Check(ReferenceEquals(Operations.ReportDirectory,directory) && query.Text==phone && list.Items.Count==1,(city?"分类":"来源")+"名单恢复原分组、搜索和客户");
        }
        var fromReport=Operations.ReportDirectory!;
        var fromCommands=Control<CommandBar>(Operations,"Commands");
        Invoke(fromCommands.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="打开客户"));
        await AwaitCenterState(()=>profileOverList && MainCustomers.DetailCustomerId==person.Id,"从名单查看主档");
        await Open(MainCustomers);await Back(MainCustomers);
        Check(profileOverList && ReturnToGroup.Visibility==Visibility.Visible,"来源名单经客户主档打开私聊后保留上一级返回路径");
        Invoke(ReturnToGroup);await AwaitCenterState(()=>ReferenceEquals(Operations.ReportDirectory,fromReport) && Operations.Visibility==Visibility.Visible,"返回嵌套来源名单");
        await fromReport.DirectoryReady;
        await Open(fromReport);InvokeDestination(CustomerDestination);
        Check(chatExcursion==null && MainCustomers.Visibility==Visibility.Visible && BackToDirectory.Visibility==Visibility.Collapsed,"主动切换业务中心释放旧名单返回入口");
        OpenCenterPage(CenterPage.Find("来源管理","首次来源"));
        var sourceRows=Control<ListView>(Operations,"Items");
        sourceRows.SelectedItem=sourceRows.Items.Cast<ActivityItem>().Single(r=>r.Key=="人工建档");
        Invoke(Control<CommandBar>(Operations,"Commands").PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="查看来源明细"));
        await AwaitCenterState(()=>Operations.ReportDirectory is {IsLoaded:true} && !Operations.IsWorking,"再次进入来源名单");
        fromReport=Operations.ReportDirectory!;await fromReport.DirectoryReady;
        var queryOther=Control<TextBox>(fromReport,"SearchBox");queryOther.Text="名单往返00";
        var otherList=Control<ListView>(fromReport,"RowList");
        await AwaitCenterState(()=>otherList.Items.Count==1 && ((DirectoryRow)((Grid)otherList.Items[0]).Tag).Customer.Name=="名单往返00","定位无私聊客户");
        await ClickDirectoryRow(otherList,0);Invoke(Control<Button>(fromReport,"LinkedConversation"));
        ContentDialog? NoChat()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,"操作提示"));
        await AwaitCenterState(()=>NoChat()!=null,"显示无私聊提示");
        Check(chatExcursion==null && Equals(NoChat()!.Content,"此客户暂无已关联的普通私聊。"),"无可用私聊时提示并保留来源名单");
        NoChat()!.Hide();await NextPaint();
        store.SetExcluded(phone,true);
        bool rejected=false;
        try{store.RecordFollowUp(person.Id,null,CrmStore.FollowUpOutcomes[0],"不应写入","",null,conversation:new("普通 A",phone));}
        catch(InvalidOperationException){rejected=true;}
        Check(rejected && store.LinkedAccounts(phone).Length==0 && !store.History(person.Id).Any(r=>r[2].Contains("不应写入")),"已排除号码不能打开私聊或写入来源回访");
        File.WriteAllText(Path.Combine(docs,"directory-chat.json"),JsonSerializer.Serialize(new{workspace=store.WorkspaceKind,passed}));
    }
}
