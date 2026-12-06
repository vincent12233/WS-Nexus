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
    private async Task CheckCustomerRecords(string docs)
    {
        var verified=new List<string>();
        void Check(bool valid,string description)
        {
            if(!valid)throw new InvalidOperationException(description);
            verified.Add(description);
        }
        var store=CrmStore.Current;
        int AddClient(string phone,string name)
        {
            store.AddCustomer(phone,name);
            return int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        }
        int owner=AddClient("+12025550196","联查合成甲"),other=AddClient("+12025550197","联查合成乙");
        var day=DateTime.Today;
        for(int i=1;i<=7;i++)store.Register(owner,Section.Stock,"合成标的"+i,"跟进中",day,null,"",fields:new(){["标的代码"]="合成标的"+i});
        store.Register(other,Section.Stock,"乙专属标的","跟进中",day,null,"");
        store.Register(owner,Section.Registration,"合成活动","待确认",day,null,"");
        store.Register(owner,Section.Account,"合成平台","办理中",day,null,"");
        store.Register(owner,Section.Deposit,"入金甲","待核实",day,20m,"USD");
        store.Register(owner,Section.Deposit,"入金乙","待核实",day,30m,"USD");
        store.SetCustomerFlag(owner,Section.Active,true);store.SetCustomerFlag(owner,Section.Vip,true);
        store.AddTask(owner,"确认报名资料",day);store.AddTask(other,"乙专属回访",day);
        NavigateModule("客户运营中心");Customers.OpenMaster(owner);await Customers.DirectoryReady;
        var pulseNew=(TextBlock)Customers.FindName("PulseNewValue");
        var pulseTask=(TextBlock)Customers.FindName("PulseTaskValue");
        var pulseDeposit=(TextBlock)Customers.FindName("PulseDepositValue");
        var pulseRelation=(TextBlock)Customers.FindName("PulseRelationValue");
        string weekStart=CrmStore.WeekStart(DateTime.Today).ToString("yyyy-MM-dd");
        string[] PulseRow()=>store.Query("""
            SELECT
              (SELECT COUNT(*) FROM customer_created WHERE at>=substr($p0,1,10)),
              (SELECT COUNT(*) FROM task WHERE done=0),
              (SELECT COUNT(*) FROM member WHERE present=1)
            """,weekStart)[0];
        var pulse=PulseRow();
        var depositParts=store.Query("SELECT IFNULL(currency,'CNY'),SUM(amount_minor) FROM entry WHERE kind=6 AND day>=substr($p0,1,10) GROUP BY 1 ORDER BY 1",weekStart);
        string depositText=depositParts.Length==0?"¥0":string.Join(" · ",depositParts.Select(part
            =>(part[0]=="CNY"?"¥":part[0]+" ")+(long.Parse(part[1])/100m).ToString("N0")));
        Check(pulseNew.Text==pulse[0]&&pulseTask.Text==pulse[1]&&pulseRelation.Text==pulse[2]
            &&pulseDeposit.Text==depositText,
            "主档画像与建档、跟进、入金、在群事实一致");
        Check(int.Parse(pulse[0])>=2,"新建客户同时写入建档时间");
        int pulseBefore=int.Parse(pulse[0]);
        AddClient("+12025550198","画像合成丙");Customers.RefreshDirectory();await Customers.DirectoryReady;
        Check(int.Parse(pulseNew.Text)==pulseBefore+1,"新建客户后本周新增即时更新");
        var area=(ComboBox)Customers.FindName("RecordArea");
        var items=(StackPanel)Customers.FindName("RecordItems");
        var add=(Button)Customers.FindName("RecordAdd");
        var note=(TextBox)Customers.FindName("DetailNotes");
        var query=(TextBox)Customers.FindName("SearchBox");
        string VisibleText()=>string.Join("\n",Under<TextBlock>(items).Select(b=>b.Text));
        async Task Select(int index){area.SelectedIndex=index;await Customers.RecordsReady;}
        async Task<ContentDialog> OpenDialog(string title)
        {
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child))
                .FirstOrDefault(d=>Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.PrimaryButtonText)));
            await AwaitCenterState(()=>Find()!=null,title);return Find()!;
        }
        query.Text="+12025550196";await Customers.DirectoryReady;
        note.Text="临时备注未保存";
        Check(((TextBlock)Customers.FindName("RecordFlags")).Text=="热聊 · VIP","同一主档显示热聊、VIP双标记");
        await Select(1);string first=VisibleText();
        Check(items.Children.Count==6 && first.Contains("合成标的") && !first.Contains("乙专属"),"跟票分页只显示当前客户");
        var next=(Button)Customers.FindName("RecordNext");
        Invoke(next);await AwaitCenterState(()=>items.Children.Count==1 && VisibleText().Contains("合成标的"),"跟票下一页");
        var single=VisibleText();
        Check(!first.Contains(single.Split('\n')[0]) && !next.IsEnabled,"第七笔独立登记可访问");
        Invoke(Under<Button>(items).Single());var edit=await OpenDialog("更新业务状态");
        var code=Under<TextBox>(edit).First(b=>Equals(b.Header,"标的代码"));
        Check(single.Contains(code.Text) && code.Text.Length>0,"从翻页后的行打开对应原登记");
        Invoke(Under<Button>(edit).First(b=>Equals(b.Content,edit.PrimaryButtonText)));
        await AwaitCenterState(()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).All(p=>!Under<ContentDialog>(p.Child).Any(d=>Equals(d.Title,"更新业务状态"))),"保存翻页后的原登记");
        Check(((TextBlock)Customers.FindName("RecordCount")).Text.StartsWith("第 2 页",StringComparison.Ordinal),"保存原登记后停留在原记录页");
        await Customers.DirectoryReady;
        await Select(2);
        Check(items.Children.Count==1 && VisibleText().Contains("合成活动") && add.Visibility==Visibility.Collapsed,"报名显示唯一原单并提供编辑");
        await Select(3);
        Check(items.Children.Count==1 && VisibleText().Contains("合成平台") && add.Visibility==Visibility.Collapsed,"开户显示唯一原单并提供编辑");
        await Select(4);
        Check(items.Children.Count==2 && VisibleText().Contains("入金甲") && VisibleText().Contains("入金乙") && add.Visibility==Visibility.Visible,"入金逐笔展示并可追加");
        await CaptureCenter(Path.Combine(docs,"客户入金联查.png"));
        Invoke(add);var deposit=await OpenDialog("入金登记");deposit.Hide();await NextPaint();
        Check(store.ReadDirectory(Section.Deposit,"",0,0,0,10,customerId:owner).Total==2,"取消新增不写入入金记录");
        await Select(5);
        Check(VisibleText().Contains("确认报名资料") && !VisibleText().Contains("乙专属"),"跟进列表按当前客户隔离");
        Invoke(Under<Button>(items).Single());var visit=await OpenDialog("登记回访");
        Under<TextBox>(visit).Single(t=>Equals(t.Header,"沟通记录")).Text="已确认合成报名资料";
        Invoke(Under<Button>(visit).First(b=>Equals(b.Content,visit.PrimaryButtonText)));
        await AwaitCenterState(()=>VisibleText().Contains("已确认合成报名资料") && VisibleText().Contains("已完成"),"回访与任务状态同步");
        Check(store.History(owner).Count(r=>r[1]=="回访记录" && r[2].Contains("已确认合成报名资料"))==1 &&
            store.Query("SELECT done FROM task WHERE customer_id=$p0",other).Single()[0]=="0","回访只完成当前客户任务并生成一条历史");
        await CaptureCenter(Path.Combine(docs,"客户跟进联查.png"));
        await Select(0);
        Check(note.Text=="临时备注未保存" && query.Text=="+12025550196" && Customers.DetailCustomerId==owner,"返回档案保留备注草稿、客户与名单查询");
        area.SelectedIndex=1;Customers.OpenMaster(other);await Select(1);await Customers.DirectoryReady;
        Check(items.Children.Count==1 && VisibleText().Contains("乙专属标的") && !VisibleText().Contains("合成标的"),"快速切换客户后旧查询不能覆盖新客户");
        await Select(2);
        Check(items.Children.Count==0 && add.Visibility==Visibility.Visible,"无报名客户提供首次登记");
        foreach(var category in new[]{Section.Active,Section.Vip}){
            Customers.Navigate(category);await Customers.DirectoryReady;Customers.ShowProfile(owner);await Select(4);
            Check(Customers.CurrentCategory==(category==Section.Active?"热聊":"VIP") && items.Children.Count==2 && VisibleText().Contains("入金甲"),"在"+Customers.CurrentCategory+"名单联查同一客户的入金");
        }
        Customers.Navigate(Section.Deposit);await Customers.DirectoryReady;
        var ledgerRows=(ListView)Customers.FindName("RowList");
        // The ready task can finish before the row container is populated on a busy UI thread; wait for the
        // acceptance customer itself so the ledger assertions below always act on the intended list.
        await AwaitCenterState(()=>ledgerRows.Items.OfType<Grid>().Any(g=>g.Tag is DirectoryRow r && r.Customer.Id==owner),"入金名单包含验收客户");
        int LedgerIndex(int id){
            var rows=ledgerRows.Items.OfType<Grid>().Select((g,i)=>(Grid:g,Index:i,Row:g.Tag as DirectoryRow)).ToArray();
            var hit=rows.FirstOrDefault(p=>p.Row?.Customer.Id==id);
            if(hit.Row==null)throw new InvalidOperationException($"台账名单找不到客户 {id}：共 {ledgerRows.Items.Count} 行（"+
                string.Join("、",rows.Select(p=>p.Row==null?"非客户行":p.Row.Customer.Id+":"+p.Row.Customer.Name))+"），搜索 "+
                ((TextBox)Customers.FindName("SearchBox")).Text+"，分类 "+Customers.CurrentCategory);
            return hit.Index;
        }
        await ClickDirectoryRow(ledgerRows,LedgerIndex(owner));await Customers.RecordsReady;
        Check(area.SelectedIndex==4 && VisibleText().Contains("入金甲"),"从入金名单打开客户进入入金台账");
        Customers.Navigate(Section.Stock);await Customers.DirectoryReady;
        await ClickDirectoryRow(ledgerRows,LedgerIndex(owner));await Customers.RecordsReady;
        Check(area.SelectedIndex==1 && VisibleText().Contains("合成标的") && !VisibleText().Contains("乙专属"),"从跟票名单打开客户进入跟票台账");
        await ClickDirectoryRow(ledgerRows,LedgerIndex(other));await Customers.RecordsReady;
        Check(Customers.DetailCustomerId==other && area.SelectedIndex==1 && VisibleText().Contains("乙专属标的") && !VisibleText().Contains("合成标的"),"同一台账切换客户保持台账页签");
        NavigateModule("数据中心");
        var dataTabs=(StackPanel)Operations.FindName("Tabs");
        dataTabs.Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>().Single(x=>Equals(x.Content,"封存档案")).IsChecked=true;
        var commands=(CommandBar)Operations.FindName("Commands");
        await AwaitCenterState(()=>((ListView)Operations.FindName("Items")).Items.Count==0,"封存档案为空");
        var restore=commands.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="恢复主档");
        Check(restore.Visibility==Visibility.Visible && !restore.IsEnabled,"空名单时行操作保持可见但禁用");
        File.WriteAllText(Path.Combine(docs,"customer-records.json"),JsonSerializer.Serialize(verified));
    }
}
