using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace WSNexus;

public sealed partial class AppShell
{
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    private async Task CheckTableActions(string docs)
    {
        var results=new List<string>();
        static async Task WaitFor(Func<bool> condition,string label){
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            while(!condition()){
                if(elapsed.Elapsed>TimeSpan.FromSeconds(5))throw new TimeoutException(label);
                await Task.Delay(16);
            }
        }
        void Check(bool valid,string name){
            if(!valid)throw new InvalidOperationException(name);
            results.Add(name);
            File.WriteAllText(Path.Combine(docs,"table-actions.json"),JsonSerializer.Serialize(results));
        }
        var store=CrmStore.Current;
        store.ImportCustomers(Enumerable.Range(0,53).Select(i=>("+1202445"+i.ToString("D4"),"表格验收"+i.ToString("D2"))).ToArray());
        NavigateModule("客户运营中心");
        Customers.Navigate(Section.Master);
        var list=(ListView)Customers.FindName("RowList");
        var search=(TextBox)Customers.FindName("SearchBox");
        search.Text="表格验收";
        await Customers.DirectoryReady;
        await WaitFor(()=>list.Items.Count==50 && ((DirectoryRow)((Grid)list.Items[0]).Tag).Customer.Name=="表格验收00","合成名单首屏已显示");
        var toolbar=(Button)Customers.FindName("TableActions");
        var numbers=(Button)Customers.FindName("CopyNumbers");
        async Task<TextBlock> Cell(int index,string value){
            var grid=(Grid)list.Items[index];
            list.ScrollIntoView(grid);list.UpdateLayout();
            await WaitFor(()=>grid.IsLoaded && grid.Children.Count>0,"显示数据行");
            return Under<TextBlock>(grid).First(t=>t.Text==value && t.ContextFlyout is MenuFlyout);
        }
        async Task ClickMenu(MenuFlyout menu,string label){
            await WaitFor(()=>menu.IsOpen,"打开菜单 "+label);
            var item=menu.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text==label);
            if(!item.IsEnabled)throw new InvalidOperationException("不可操作："+label);
            var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Closed(object? sender,object e)=>closed.TrySetResult();
            menu.Closed+=Closed;
            try{
                ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
                menu.Hide();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }finally{menu.Closed-=Closed;}
        }
        async Task Command(string label){
            Invoke(toolbar);
            await ClickMenu((MenuFlyout)toolbar.Flyout,label);
        }
        async Task Context(TextBlock cell,string label){
            var menu=(MenuFlyout)cell.ContextFlyout;
            menu.ShowAt(cell);
            await ClickMenu(menu,label);
        }

        var originalClipboard=new DataPackage();
        var original=Clipboard.GetContent();
        foreach(var format in original.AvailableFormats)
            originalClipboard.SetData(format,await original.GetDataAsync(format));
        bool hadContent=original.AvailableFormats.Count>0;
        uint lastWritten=0;
        async Task<string> Copy(Func<Task> action){
            uint before=GetClipboardSequenceNumber();
            await action();
            await WaitFor(()=>before!=GetClipboardSequenceNumber(),"剪贴板写入");
            lastWritten=GetClipboardSequenceNumber();
            return await Clipboard.GetContent().GetTextAsync();
        }
        try{
            var first=((DirectoryRow)((Grid)list.Items[0]).Tag).Customer;
            var field=await Cell(0,first.RawNumber);
            Check(await Copy(()=>Context(field,"复制单元格"))==first.RawNumber,"单元格复制保留原始号码");
            field=await Cell(0,first.RawNumber);
            var rowText=await Copy(()=>Context(field,"复制这行"));
            Check(rowText.Split('\t')[0]==first.Name && Clipboard.GetContent().Contains(StandardDataFormats.Html),"单行含客户姓名且提供表格粘贴格式");
            await Command("选择本页");
            Invoke((Button)Customers.FindName("NextPage"));
            await WaitFor(()=>list.Items.Count==3,"第二页");
            await Command("选择本页");
            var all=await Copy(()=>Command("复制选中行（含表头）"));
            var lines=all.Split("\r\n");
            Check(lines.Length==54 && lines[0].StartsWith("客户\t原始号码\t标准号码") && lines[^1].StartsWith("表格验收52\t") &&
                lines.Skip(1).Distinct().Count()==53,"两页勾选共53条，表头、顺序与数量正确");
            await Command("清除全部勾选");
            Check(!numbers.IsEnabled,"清除跨页勾选后复制按钮禁用");
            store.Register(first.Id,Section.Stock,"表格登记甲","跟进中",DateTime.Today,null,"");
            store.Register(first.Id,Section.Stock,"表格登记乙","跟进中",DateTime.Today,null,"");
            Customers.Navigate(Section.Stock);
            search.Text=first.Number;await Customers.DirectoryReady;
            await WaitFor(()=>list.Items.Count==2 && ((DirectoryRow)((Grid)list.Items[0]).Tag).Entry?.Section==Section.Stock,"跟票筛选完成");
            Check(list.Items.Count==2,"同一客户有两笔独立跟票记录");
            var record=(DirectoryRow)((Grid)list.Items[0]).Tag;
            var detail=await Cell(0,record.Entry!.Detail);
            await Context(detail,"勾选这行");
            var copied=await Copy(()=>Command("复制选中行（含表头）"));
            var other=(DirectoryRow)((Grid)list.Items[1]).Tag;
            Check(copied.Split("\r\n").Length==2 && copied.Contains(record.Entry.Reference) && !copied.Contains(other.Entry!.Reference),"单独勾选跟票只复制对应业务编号");
            await Command("选择本页");
            Check(await Copy(()=>{Invoke(numbers);return Task.CompletedTask;})==first.Number,"多条业务的相同标准号码只复制一次");
            foreach(var category in new[]{Section.Active,Section.Vip,Section.Registration,Section.Account,Section.Deposit}){
                Customers.Navigate(category);await Customers.DirectoryReady;
                Check(!numbers.IsEnabled,"分类勾选隔离 "+category);
            }
            Customers.Navigate(Section.Master);await Customers.DirectoryReady;
            await CaptureCenter(Path.Combine(docs,"客户表格操作.png"));

            store.SetExcluded(first.Number,true);
            var summary=(ListView)Operations.FindName("Items");
            AppBarButton Operation(string label)=>((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label);
            foreach(string dimension in new[]{"城市","首次来源"}){
                bool city=dimension=="城市";
                OpenCenterPage(CenterPage.Find(city?"分类视图":"来源管理",dimension));
                var group=city?summary.Items.Cast<ActivityItem>().Single(x=>x.Key=="未登记"):
                    summary.Items.Cast<ActivityItem>().Single(x=>int.Parse(x.Detail.Split(' ')[0])>50);
                summary.SelectedItem=group;
                Invoke(Operation(city?"查看名单":"查看来源明细"));
                await WaitFor(()=>Operations.ReportDirectory!=null,"切换到共享名单");
                var directory=Operations.ReportDirectory!;
                await directory.DirectoryReady;
                Check(((TextBlock)directory.FindName("CountText")).Text==group.Detail,dimension+"汇总与名单人数一致");
                list=(ListView)directory.FindName("RowList");
                toolbar=(Button)directory.FindName("TableActions");
                await WaitFor(()=>directory.IsLoaded && directory.Visibility==Microsoft.UI.Xaml.Visibility.Visible && directory.ActualWidth>0,
                    dimension+"原生名单已显示");
                var query=(TextBox)directory.FindName("SearchBox");
                query.Text="表格验收";
                var conditions=(StackPanel)directory.FindName("FilterSummary");
                try{await WaitFor(()=>conditions.Children.OfType<Button>().Any(b=>b.Content.ToString()!.Contains("表格验收")),dimension+"搜索条件生效");}
                catch(TimeoutException ex){throw new InvalidOperationException($"名单 {Operations.ActiveRoute}/{Operations.ActiveTab}，当前控件 {ReferenceEquals(directory,Operations.ReportDirectory)}，可见 {directory.IsLoaded}，搜索 {query.Text}",ex);}
                await directory.DirectoryReady;
                Check(((TextBlock)directory.FindName("CountText")).Text=="52 位客户",dimension+"搜索结果排除一个号码");
                Check(conditions.Children.OfType<Button>().Any(b=>b.Content.ToString()!.Contains("表格验收")) &&
                    conditions.Children.OfType<TextBlock>().Any(t=>t.Text.Contains(group.Key)),dimension+"同时显示组别与搜索条件");
                await Command("选择本页");
                Invoke((Button)directory.FindName("NextPage"));
                await WaitFor(()=>list.Items.Count==2,"共享表格翻页");
                await Command("选择本页");
                Check(((TextBlock)directory.FindName("SelectionSummary")).Text=="已选 52 条",dimension+"跨页选择数量正确");
                var text=await Copy(()=>{Invoke((Button)directory.FindName("QuickCopy"));return Task.CompletedTask;});
                Check(text.Split("\r\n").Length==53 && !text.Contains(first.Number),dimension+"复制52条及表头且排除号码不外泄");
                await ClickDirectoryRow(list,0);
                var dataRow=(Grid)list.Items[0];
                var customer=((DirectoryRow)dataRow.Tag).Customer;
                var flags=((StackPanel)directory.FindName("FlagRows")).Children.OfType<Grid>().First(g=>Equals(g.Tag,customer.Id));
                var vip=flags.Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>().Single(b=>Equals(b.Tag,Section.Vip));
                var viewport=(Grid)directory.FindName("RowsViewport");
                Check(directory.DetailCustomerId==customer.Id && Math.Abs(list.ActualHeight-viewport.ActualHeight)<2 &&
                    Math.Abs(ControlCenter(dataRow).Y-ControlCenter(vip).Y)<3,dimension+"详情打开时表格铺满可视区且固定标记对齐");
                var flagPeer=FrameworkElementAutomationPeer.CreatePeerForElement(vip);
                ((IToggleProvider)flagPeer.GetPattern(PatternInterface.Toggle)).Toggle();
                await WaitFor(()=>store.FindCustomer(customer.Id)!.Vip!=customer.Vip,"固定VIP保存");
                Check(vip.IsChecked!=customer.Vip,dimension+"固定VIP点击刷新");
                Invoke((Button)directory.FindName("QuickClear"));
                await WaitFor(()=>((TextBlock)directory.FindName("SelectionSummary")).Text=="已选 0 条","清除勾选");
                Invoke(conditions.Children.OfType<Button>().First());
                await WaitFor(()=>query.Text=="" && ((TextBlock)directory.FindName("CountText")).Text==group.Detail,"清除搜索保留组别");
                await CaptureCenter(Path.Combine(docs,dimension+"共享表格.png"));
                Invoke(Operation(city?"返回分类":"返回来源分析"));
                await WaitFor(()=>Operations.ReportDirectory==null && summary.Items.Cast<ActivityItem>().Any(x=>x.Key==group.Key),"返回原分组");
                Check(true,dimension+"清除附加条件并返回原分组");
            }
        }catch(Exception ex){
            File.WriteAllText(Path.Combine(docs,"table-action-failure.txt"),ex.ToString());
            throw;
        }finally{
            if(lastWritten!=0 && lastWritten==GetClipboardSequenceNumber()){
                if(hadContent){Clipboard.SetContent(originalClipboard);Clipboard.Flush();}
                else Clipboard.Clear();
            }
        }
    }
}
