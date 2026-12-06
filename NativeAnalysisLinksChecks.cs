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
    private async Task CheckAnalysisLinks(string docs)
    {
        var store=CrmStore.Current;var results=new List<string>();
        void Check(bool value,string label){if(!value)throw new InvalidOperationException(label);results.Add(label);}
        int Customer(string phone,string name){store.AddCustomer(phone,name);return int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);}
        int a=Customer("+12025550171","分析甲"),b=Customer("+12025550172","分析乙"),excluded=Customer("+12025550173","分析排除"),archived=Customer("+12025550174","分析封存");
        var monday=DateTime.Today.AddDays(-((int)DateTime.Today.DayOfWeek+6)%7-21);
        string D(DateTime d)=>d.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        string Verified(int owner,string coin,int amount,int confirmed,string tx)=>store.Register(owner,Section.Deposit,"分析入金"+tx,"已核实",monday,amount,coin,confirmed,new(){["外部流水号"]=tx,["差异原因"]="合成到账差额"});
        string usd1=Verified(a,"USD",50,40,"AUSD1"),usd2=Verified(a,"USD",20,20,"AUSD2"),usd3=Verified(b,"USD",30,30,"BUSD"),eur=Verified(b,"EUR",18,18,"BEUR");
        store.Register(b,Section.Deposit,"未核实申报","待核实",monday,900,"USD");
        Verified(excluded,"USD",400,400,"XUSD");Verified(archived,"USD",500,500,"YUSD");
        store.SetExcluded("+12025550173",true);store.ArchiveCustomer(archived,"合成验收",false);
        for(int i=0;i<51;i++)store.Register(a,Section.Stock,"跟票"+i,"跟进中",monday.AddDays(1),null,"");
        store.Register(a,Section.Stock,"已结束标的","已结束",monday.AddDays(2),null,"");
        store.Register(a,Section.Registration,"测试活动","已确认",monday,null,"");
        store.Register(a,Section.Account,"测试平台","办理中",monday,null,"");
        var list=(ListView)Operations.FindName("Items");
        var bar=(CommandBar)Operations.FindName("Commands");
        AppBarButton Cmd(string name)=>bar.PrimaryCommands.OfType<AppBarButton>().Single(x=>x.Label==name);
        async Task Ready(){await NextPaint();await Operations.AnalysisReady;UpdateLayout();}
        async Task Press(string name){Invoke(Cmd(name));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"完成"+name);await Ready();}
        static void ClickLink(HyperlinkButton link){
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(link);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        }
        async Task ClickMetric(string title,string field){
            var row=list.Items.OfType<ActivityItem>().Single(x=>x.Title==title);
            list.ScrollIntoView(row);UpdateLayout();
            await AwaitCenterState(()=>Under<HyperlinkButton>(list).Any(x=>ReferenceEquals(x.DataContext,row) && Equals(x.Content,field)),"可点击统计数字 "+field);
            ClickLink(Under<HyperlinkButton>(list).Single(x=>ReferenceEquals(x.DataContext,row) && Equals(x.Content,field)));await Ready();
        }
        async Task<ContentDialog> Dialog(string title){
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,title) && Under<Button>(d).Any(x=>x.IsLoaded && Equals(x.Content,d.CloseButtonText)));
            await AwaitCenterState(()=>Find()!=null,title);return Find()!;
        }
        var trend=(BusinessTrendView)Operations.FindName("WeeklyTrend");
        OpenCenterPage(CenterPage.Find("数据分析","业务走势"));await NextPaint();UpdateLayout();
        var period=(ComboBox)trend.FindName("Period");var kind=(ComboBox)trend.FindName("Kind");
        period.SelectedIndex=0;kind.SelectedIndex=1;
        var plot=(Canvas)trend.FindName("Plot");
        Invoke(plot.Children.OfType<Button>().First());await NextPaint();
        var title=(TextBlock)trend.FindName("WeekTitle");
        Check(title.Text.Contains("52 笔"),"四周跟票走势按登记日统计当前选中周");
        ClickLink(Under<HyperlinkButton>(trend).Single(x=>Equals(x.Tag,"week")));await Ready();
        Check(list.Items.Count==50 && ((TextBlock)Operations.FindName("Summary")).Text.Contains(D(monday.AddDays(6))),"周合计打开完整七天的原单范围");await Press("返回统计");
        ClickLink(Under<HyperlinkButton>(trend).Single(x=>Equals(x.Tag,"period")));await Ready();
        Check(((TextBlock)Operations.FindName("Summary")).Text.Contains(D(DateTime.Today)) && list.Items.OfType<ActivityItem>().All(r=>r.Title.StartsWith("跟票")),"周期合计保留台账筛选并覆盖截至今天的日期");await Press("返回统计");
        var daily=(StackPanel)trend.FindName("WeekValues");
        ClickLink(daily.Children.OfType<HyperlinkButton>().Single(x=>Equals(x.Content,"高 51")));await Ready();
        Check(list.Items.Count==50 && list.Items.OfType<ActivityItem>().All(x=>x.Detail.Contains(D(monday.AddDays(1)))),"最高日下钻按日期与台账筛选，每页最多50笔");
        await Press("下一页");Check(list.Items.Count==1,"51笔登记的第二页只剩一笔");
        string refAtPage=((ActivityItem)list.SelectedItem).Key;
        Invoke(Cmd("打开原单"));var edit=await Dialog("更新业务状态");
        Check(Under<TextBox>(edit).Any(t=>t.Text==store.FindEntry(refAtPage)!.Detail),"翻页后打开准确原单并复用台账编辑器");
        edit.Hide();await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"关闭原单");await Ready();
        Check(((ActivityItem)list.SelectedItem).Key==refAtPage,"关闭原单保留明细页码和选中编号");
        await Press("打开客户");await Customers.DirectoryReady;
        Check(Customers.DetailCustomerId==a && ReturnToGroup.Visibility==Visibility.Visible,"明细直接定位客户主档");
        Invoke(ReturnToGroup);await Ready();
        Check(((ActivityItem)list.SelectedItem).Key==refAtPage && list.Items.Count==1,"从客户返回恢复明细筛选和第二页");
        await Press("返回统计");
        Check(trend.Visibility==Visibility.Visible && kind.SelectedIndex==1 && period.SelectedIndex==0 && title.Text.Contains("52 笔"),"返回走势保留周期、台账和所选周");
        ClickLink(daily.Children.OfType<HyperlinkButton>().Single(x=>Equals(x.Content,"低 0")));await Ready();
        Check(list.Items.Count==0 && ((TextBlock)Operations.FindName("Summary")).Text.Contains(D(monday)),"并列最低日取首日，零笔显示空明细");await Press("返回统计");
        kind.SelectedIndex=0;UpdateLayout();
        Invoke(Under<Button>(trend).Single(x=>Equals(x.Content,"该周业务转化")));await Ready();
        Check(list.Items.OfType<ActivityItem>().Select(x=>x.MetricScope!.Kind).Distinct().Count()==4,"按所选周联查四种台账的业务转化");
        await ClickMetric("跟票 · 跟进中","1 位客户");
        Check(list.Items.Count==1 && ((ActivityItem)list.SelectedItem).OwnerId==a,"去重客户数字打开唯一客户名单");
        await Press("查看该客户原单");
        Check(list.Items.Count==50 && list.Items.OfType<ActivityItem>().All(x=>x.OwnerId==a && x.Title.Contains("跟进中")),"客户关联原单保留分类与状态，不混入已结束跟票");
        await Press("返回客户名单");await Press("返回统计");
        await ClickMetric("跟票 · 已结束","1 笔登记");
        Check(list.Items.Count==1 && ((ActivityItem)list.SelectedItem).Title.Contains("已结束标的"),"同类型不同状态的笔数进入不同原单明细");
        await Press("返回统计");await Press("返回所选周");
        Invoke((Button)trend.FindName("WeekDeposits"));await Ready();
        var metrics=list.Items.OfType<ActivityItem>().ToArray();
        Check(metrics.Length==2 && metrics.Single(x=>x.Title=="USD") is {PeopleMetric:"2 位客户",CountMetric:"3 笔登记",AmountMetric:"USD 90.00"} &&
            metrics.Single(x=>x.Title=="EUR").AmountMetric=="EUR 18.00","按币种使用核实金额，并排除待核实、封存和排除号码");
        Invoke(Cmd("筛选统计"));var filter=await Dialog("筛选统计");
        Under<ComboBox>(filter).Single(x=>Equals(x.Header,"币种")).SelectedItem="USD";
        Invoke(Under<Button>(filter).Single(x=>Equals(x.Content,filter.PrimaryButtonText)));await NextPaint();await AwaitCenterState(()=>!Operations.IsWorking,"应用币种筛选");await Ready();
        await ClickMetric("USD","USD 90.00");
        Check(list.Items.OfType<ActivityItem>().Select(x=>x.Key).ToHashSet().SetEquals(new[]{usd1,usd2,usd3}) && !list.Items.OfType<ActivityItem>().Any(x=>x.Key==eur),"点击核实金额只列出构成该币种合计的原单");
        await CaptureCenter(Path.Combine(docs,"核实金额明细.png"));await Press("返回统计");
        Check(list.Items.Count==1 && ((TextBlock)Operations.FindName("Summary")).Text.Contains(D(monday)) && ((TextBlock)Operations.FindName("Summary")).Text.Contains("USD"),"返回汇总保留日期范围与币种");
        await ClickMetric("USD","2 位客户");Check(list.Items.Count==2,"分币种客户数可展开去重名单");
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(r=>r.OwnerId==a);await Press("查看该客户原单");
        Check(list.Items.OfType<ActivityItem>().Select(r=>r.Key).ToHashSet().SetEquals(new[]{usd1,usd2}),"同一客户两笔入金分别定位原单");
        await Press("返回客户名单");Check(((ActivityItem)list.SelectedItem).OwnerId==a,"逐层返回保留名单选择");
        await Press("返回统计");
        var actions=(Panel)Operations.FindName("ContextActions");
        Invoke(actions.Children.OfType<Button>().Single(x=>Equals(x.Content,"同期入金转化（全部币种）")));await Ready();
        Check(Operations.ActiveTab=="业务转化" && list.Items.OfType<ActivityItem>().All(r=>r.MetricScope!.Kind==Section.Deposit) &&
            list.Items.OfType<ActivityItem>().Single(r=>r.MetricScope!.Status=="已核实").CountMetric=="4 笔登记","同期转化保留日期并分别列出本期入金状态");
        Invoke(actions.Children.OfType<Button>().Single(x=>Equals(x.Content,"查看同期已核实入金")));await Ready();
        Check(Operations.ActiveTab=="入金汇总" && list.Items.Count==2 && ((TextBlock)Operations.FindName("Summary")).Text.Contains(D(monday)),"从转化返回同日期的分币种核实汇总");
        await Press("清除筛选");
        Check(list.Items.OfType<ActivityItem>().Any(r=>r.Title=="EUR"),"清除筛选恢复其他币种");
        await CaptureCenter(Path.Combine(docs,"分币种汇总.png"));
        var plain=Customer("+12025550175","分析丙");
        var personA=store.FindCustomer(a)!;store.SaveCustomer(personA,personA with{City="合成市甲"});
        var personB=store.FindCustomer(b)!;store.SaveCustomer(personB,personB with{City="合成市乙"});
        OpenCenterPage(CenterPage.Find("数据分析","客户分布"));await NextPaint();await Ready();
        Check(!list.Items.OfType<ActivityItem>().Any(x=>x.Title=="待补城市") && list.Items.OfType<ActivityItem>().Any(x=>x.Key=="未登记" && x.Title.StartsWith("未登记")),
            "客户分布未登记城市与分类视图同名");
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key=="合成市甲");await Press("查看本市客户");
        await AwaitCenterState(()=>Operations.ReportDirectory is{} directory && directory.ReportScope==new DirectoryScope("城市","合成市甲"),"客户分布下钻打开本市名单");
        var report=Operations.ReportDirectory!;await report.DirectoryReady;
        var residents=(ListView)report.FindName("RowList");
        Check(residents.Items.Count>0 && residents.Items.OfType<Grid>().All(g=>((DirectoryRow)g.Tag).Customer.City=="合成市甲") &&
            residents.Items.OfType<Grid>().Any(g=>((DirectoryRow)g.Tag).Customer.Id==a) && residents.Items.OfType<Grid>().All(g=>((DirectoryRow)g.Tag).Customer.Id!=b),
            "客户分布下钻只列本市客户");
        await CaptureCenter(Path.Combine(docs,"城市名单.png"));
        await Press("返回客户分布");
        Check(Operations.ActiveTab=="客户分布" && Operations.ReportDirectory==null && (list.SelectedItem as ActivityItem)?.Key=="合成市甲" &&
            list.Items.OfType<ActivityItem>().Any(x=>x.Key=="合成市乙"),"返回客户分布保留所选城市并退出名单");
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key=="未登记");await Press("查看本市客户");
        await AwaitCenterState(()=>Operations.ReportDirectory is{} unregistered && unregistered.ReportScope==new DirectoryScope("城市","未登记"),"未登记城市下钻");
        report=Operations.ReportDirectory!;await report.DirectoryReady;residents=(ListView)report.FindName("RowList");
        Check(residents.Items.Count>0 && residents.Items.OfType<Grid>().All(g=>string.IsNullOrEmpty(((DirectoryRow)g.Tag).Customer.City)) &&
            residents.Items.OfType<Grid>().Any(g=>((DirectoryRow)g.Tag).Customer.Id==plain),"未登记城市名单只列缺城市的主档");
        await Press("返回客户分布");
        Check((list.SelectedItem as ActivityItem)?.Key=="未登记" && list.Items.OfType<ActivityItem>().Any(x=>x.Key=="合成市乙"),"未登记返回保留所选城市");
        File.WriteAllText(Path.Combine(docs,"analysis-links.json"),JsonSerializer.Serialize(results));
    }
}
