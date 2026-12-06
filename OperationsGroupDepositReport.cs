using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed record GroupAmount(string Group,string Currency,decimal Minor,bool Total=false)
{
    public string Label=>Currency+" "+(Minor/100m).ToString("N2");
}
public sealed record GroupDepositLine(string Key,string Title,string Channel,string Tier,int Leads,int Registrations,
    int Returns,int Accounts,int Depositors,GroupAmount[] Amounts,bool Total=false)
{
    public bool RealGroup=>!Total && Key.Length>0;
    public string TierLabel=>Tier.Length>0?Tier:RealGroup?"设置":"—";
}
public sealed record GroupReportPerson(string Ref,int Owner,string Name,string Description,bool CanReturn)
{
    public bool Filed=>Owner>0;
    public Visibility OrderAction=>Ref.Length>0?Visibility.Visible:Visibility.Collapsed;
    public Visibility ReturnAction=>CanReturn?Visibility.Visible:Visibility.Collapsed;
}

public sealed partial class OperationsPage
{
    private static readonly string[] ReportMetrics=["接粉","报名","回表","开户","入金"];
    private GroupReportFilter reportFilter=new();
    private GroupDrill? groupDrill;
    private string drillTitle="";
    private CancellationTokenSource? reportRead;

    private async Task ReadGroupReport()
    {
        reportRead?.Cancel();
        using var request=new CancellationTokenSource();
        reportRead=request;
        var level=groupDrill;
        var filter=reportFilter;
        bool summary=level==null;
        ReportTable.Visibility=GroupReportFilterButton.Visibility=summary?Visibility.Visible:Visibility.Collapsed;
        ReportDetails.Visibility=GroupReportBack.Visibility=summary?Visibility.Collapsed:Visibility.Visible;
        ReportGroups.ItemsSource=ReportDetails.ItemsSource=null;
        ReportPrev.Visibility=ReportNext.Visibility=Visibility.Collapsed;
        GroupReportCaption.Text="读取群组统计…";
        GroupReportFoot.Text="";
        try{
            var data=await Task.Run(()=>level==null?Store.GroupReportTotals(filter,request.Token):Store.GroupReportRows(filter,level,request.Token),request.Token);
            if(request.IsCancellationRequested || module!="数据分析" || tab!="群组入金明细")return;
            var period=(filter.From,filter.To)==(null,null)?"全部日期":(filter.From??"最早")+" 至 "+(filter.To??"今天");
            var scope=string.Join(" · ",new[]{period,filter.Channel,filter.Tier}.Where(x=>x.Length>0));
            if(level==null){
                var rows=data.GroupBy(r=>r[0]).Select(g=>{
                    var r=g.First();
                    return new GroupDepositLine(r[0],r[1],r[2],r[3],int.Parse(r[4]),int.Parse(r[5]),int.Parse(r[6]),int.Parse(r[7]),int.Parse(r[8]),
                        g.Where(x=>x[9].Length>0).Select(x=>new GroupAmount(g.Key,x[9],decimal.Parse(x[10],CultureInfo.InvariantCulture))).ToArray());
                }).ToArray();
                var amounts=rows.SelectMany(r=>r.Amounts).GroupBy(m=>m.Currency).OrderBy(g=>g.Key)
                    .Select(g=>new GroupAmount("",g.Key,g.Sum(m=>m.Minor),true)).ToArray();
                var total=new GroupDepositLine("","各行合计","","",rows.Sum(r=>r.Leads),rows.Sum(r=>r.Registrations),
                    rows.Sum(r=>r.Returns),rows.Sum(r=>r.Accounts),rows.Sum(r=>r.Depositors),amounts,true);
                ReportGroups.ItemsSource=rows.Length==0?rows:rows.Append(total).ToArray();
                GroupReportCaption.Text=scope+" · "+rows.Count(r=>r.RealGroup)+" 个群"+(rows.Length==0?" · 暂无符合条件的群组":"");
                GroupReportFoot.Text="接粉按本机首次记录在群的日期统计。业务原单计入登记当日已知的首个来源群；来源缺失或并列时列入「待归属」。";
            }else{
                var rows=data.Take(50).Select(r=>{
                    int owner=int.TryParse(r[3],out int id)?id:0;
                    string name=r[1].Length>0?r[1]:r[2];
                    string info=(level.AllGroups?r[7]+" · ":"")+r[2]+" · "+r[4]+(owner==0?" · 尚无主档":"");
                    if(r[0].Length>0)info+=" · "+r[0]+" · "+r[5]+" "+Money(r[6]);
                    return new GroupReportPerson(r[0],owner,name,info,owner>0 && level.Metric==1);
                }).ToArray();
                ReportDetails.ItemsSource=rows;
                GroupReportCaption.Text=drillTitle+" / "+(level.Currency.Length>0?level.Currency+" 入金原单":ReportMetrics[level.Metric]+"客户")+" · "+scope+" · 第 "+(level.Page+1)+" 页";
                GroupReportFoot.Text=rows.Length==0?"此范围暂无记录。":level.Metric==1?"收到表格后打开该客户的报名确认回表。":"";
                ReportPrev.Visibility=level.Page>0?Visibility.Visible:Visibility.Collapsed;
                ReportNext.Visibility=data.Length>50?Visibility.Visible:Visibility.Collapsed;
            }
        }catch(Exception) when(request.IsCancellationRequested){}
        catch(Exception e){GroupReportCaption.Text="读取群组入金明细失败 · "+e.GetBaseException().Message;}
        finally{if(ReferenceEquals(reportRead,request))reportRead=null;}
    }
    private void ReloadGroupReport(object sender,RoutedEventArgs e)=>AnalysisReady=ReadGroupReport();
    private void BackGroupReport(object sender,RoutedEventArgs e){groupDrill=null;AnalysisReady=ReadGroupReport();}
    private void PageGroupReport(object sender,RoutedEventArgs e)
    {
        if(groupDrill is {} d && sender is Button {Tag:string step}){
            groupDrill=d with{Page=Math.Max(0,d.Page+int.Parse(step))};AnalysisReady=ReadGroupReport();
        }
    }
    private void OpenGroupCount(object sender,RoutedEventArgs e)
    {
        if(sender is HyperlinkButton {DataContext:GroupDepositLine row,Tag:string metric}){
            drillTitle=row.Title;groupDrill=new(row.Key,int.Parse(metric),AllGroups:row.Total);AnalysisReady=ReadGroupReport();
        }
    }
    private void OpenGroupAmount(object sender,RoutedEventArgs e)
    {
        if(sender is HyperlinkButton {DataContext:GroupAmount amount} && ReportGroups.Items.OfType<GroupDepositLine>().FirstOrDefault(r=>r.Key==amount.Group && r.Total==amount.Total) is {} row){
            drillTitle=row.Title;groupDrill=new(row.Key,4,amount.Currency,AllGroups:row.Total);AnalysisReady=ReadGroupReport();
        }
    }
    private void OpenGroupProfile(object sender,RoutedEventArgs e)
    {
        if(sender is Button {DataContext:GroupReportPerson {Owner:>0} person})
            ProfileWithReturnRequested?.Invoke(person.Owner,"返回群组入金明细",drillTitle,()=>CenterPageRequested?.Invoke(CenterPage.Find("数据分析","群组入金明细")));
    }
    private async void OpenGroupOrder(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {DataContext:GroupReportPerson row} || row.Ref.Length==0)return;
        try{await WorkspaceForms.EditEntryStatus(this,VisibleEntry(row.Ref));await ReadGroupReport();}
        catch(Exception error){Notify(error.GetBaseException().Message,true);}
    }
    private async void LogGroupReturn(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {DataContext:GroupReportPerson {CanReturn:true} row})return;
        try{
            var store=CrmStore.Current;
            var registration=store.SingleLedgerRows(row.Owner,Section.Registration).SingleOrDefault();
            if(registration==null || store.FindEntry(registration[0]) is not {} entry || entry.Status=="已取消")
                throw new InvalidOperationException("该报名已变更，请刷新。");
            if(await LedgerEditor.Edit(this,row.Owner,Section.Registration,entry,"已确认"))await ReadGroupReport();
        }catch(Exception ex){Notify(ex.GetBaseException().Message,true);}
    }
    private async void EditGroupTier(object sender,RoutedEventArgs e)
    {
        if(sender is not HyperlinkButton {DataContext:GroupDepositLine {RealGroup:true} row})return;
        var tier=new TextBox{Header="梯队",MaxLength=48,Text=row.Tier};
        if(await WorkspaceForms.Form(this,"设置梯队 · "+row.Title,"保存",()=>Store.SavePreference("report.group.tier/"+row.Key,tier.Text.Trim()),tier))
            await ReadGroupReport();
    }
    private async void FilterGroupReport(object sender,RoutedEventArgs e)
    {
        static CalendarDatePicker DateBox(string label,string? value)=>new(){Header=label,Date=value==null?null:new DateTimeOffset(DateTime.ParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture))};
        var start=DateBox("开始日期",reportFilter.From);var end=DateBox("结束日期",reportFilter.To);
        var channel=new TextBox{Header="渠道",PlaceholderText="留空显示全部渠道",Text=reportFilter.Channel};
        var tier=new TextBox{Header="梯队",PlaceholderText="留空显示全部梯队",Text=reportFilter.Tier};
        if(await WorkspaceForms.Form(this,"筛选群组入金明细","应用",()=>{
            if(start.Date?.Date>end.Date?.Date)throw new ArgumentException("结束日期不能早于开始日期。");
            reportFilter=new(DayKey(start.Date),DayKey(end.Date),channel.Text.Trim(),tier.Text.Trim());
        },start,end,channel,tier))await ReadGroupReport();
    }
}
