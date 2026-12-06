using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

internal sealed record AnalysisLevel(AnalysisSlice Scope,bool People,string Label,AnalysisLevel? Parent=null,int Page=0,string? Key=null);
internal sealed record AnalysisOrigin(string Tab,AnalysisLevel Level,string? SummaryKey);

public sealed partial class OperationsPage
{
    private const int AnalysisPageSize=50;
    private readonly Dictionary<string,AnalysisSlice> analysisFilters=new();
    private readonly Dictionary<string,(int Period,int Kind,DateOnly Week)> weeklyReports=new();
    private AnalysisLevel? analysisLevel;
    private string? analysisKey;
    private CancellationTokenSource? analysisRequest;
    internal Task AnalysisReady {get;private set;}=Task.CompletedTask;

    private AnalysisSlice FilterFor(string report)=>analysisFilters.GetValueOrDefault(report)??new(Verified:report=="入金汇总");
    private static string Describe(AnalysisSlice scope)
    {
        var parts=new List<string>{scope.From==null && scope.To==null?"全部日期":(scope.From??"最早")+" 至 "+(scope.To??"不限")};
        if(scope.Kind is {} kind)parts.Add(LedgerCatalog.Name(kind));
        if(scope.Status!=null)parts.Add(scope.Status);
        if(scope.Currency!=null)parts.Add(scope.Currency);
        if(scope.Verified)parts.Add("已核实");
        return string.Join(" · ",parts);
    }
    private void VisitWeeklyReport(AnalysisSlice week,string report)
    {
        analysisFilters[report]=week with{Verified=report=="入金汇总"};
        weeklyReports[report]=WeeklyTrend.Location;
        CenterPageRequested?.Invoke(CenterPage.Find("数据分析",report));
    }
    private void OpenRelatedAnalysis(string target)
    {
        var source=analysisLevel?.Scope??FilterFor(tab);
        analysisFilters[target]=new(source.From,source.To,Section.Deposit,Verified:target=="入金汇总");
        if(weeklyReports.TryGetValue(tab,out var week))weeklyReports[target]=week;
        else weeklyReports.Remove(target);
        CenterPageRequested?.Invoke(CenterPage.Find("数据分析",target));
    }
    private void MetricClick(object sender,RoutedEventArgs e)
    {
        if(sender is not HyperlinkButton {DataContext:ActivityItem row} link || row.MetricScope==null)return;
        Items.SelectedItem=row;analysisKey=row.Key;
        OpenAnalysisDetail(row.MetricScope,Equals(link.Tag,"people"),row.Title);
    }
    private void OpenAnalysisDetail(AnalysisSlice slice,bool people,string label)
    {
        if(analysisLevel==null && Items.SelectedItem is ActivityItem row)analysisKey=row.Key;
        var parent=analysisLevel==null?null:analysisLevel with{Key=Selected().Key};
        analysisLevel=new(slice,people,label,parent);
        Render();
    }
    internal void RestoreAnalysis(AnalysisOrigin origin)
    {
        CenterPageRequested?.Invoke(CenterPage.Find("数据分析",origin.Tab));
        analysisKey=origin.SummaryKey;analysisLevel=origin.Level;
        Render();
    }
    private Task OpenAnalysisProfile()
    {
        var row=Selected();
        var origin=new AnalysisOrigin(tab,analysisLevel! with{Key=row.Key},analysisKey);
        ProfileWithReturnRequested?.Invoke(row.OwnerId!.Value,"返回统计明细",tab+" / "+origin.Level.Label,()=>RestoreAnalysis(origin));
        return Task.CompletedTask;
    }

    private async Task FilterAnalysis(string report)
    {
        var original=FilterFor(report);
        static DateTimeOffset? Date(string? value)=>value==null?null:new DateTimeOffset(DateTime.ParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture));
        var start=new CalendarDatePicker{Header="开始日期",Date=Date(original.From)};
        var end=new CalendarDatePicker{Header="结束日期",Date=Date(original.To)};
        var kind=WorkspaceForms.Choice("业务类型",["全部业务",..LedgerCatalog.Names]);
        kind.SelectedIndex=original.Kind is {} k?(int)k-2:0;
        var currencies=report=="入金汇总"?Store.Query("SELECT DISTINCT e.currency FROM entry e JOIN reporting_customer c ON c.id=e.customer_id JOIN deposit_review d ON d.ref=e.ref WHERE e.kind=6 AND e.status='已核实' AND d.confirmed_minor IS NOT NULL ORDER BY e.currency").Select(r=>r[0]).ToList():[];
        if(original.Currency!=null && !currencies.Contains(original.Currency))currencies.Add(original.Currency);
        var currency=WorkspaceForms.Choice("币种",["全部币种",..currencies]);
        currency.SelectedIndex=original.Currency==null?0:currencies.IndexOf(original.Currency)+1;
        await WorkspaceForms.Form(this,"筛选统计","应用",()=>{
            if(start.Date?.Date>end.Date?.Date)throw new ArgumentException("结束日期不能早于开始日期。");
            analysisFilters[report]=new(DayKey(start.Date),DayKey(end.Date),report=="业务转化" && kind.SelectedIndex>0?(Section)(kind.SelectedIndex+2):null,
                Currency:report=="入金汇总" && currency.SelectedIndex>0?(string)currency.SelectedItem:null,Verified:report=="入金汇总");
            analysisKey=null;weeklyReports.Remove(report);
        },start,end,report=="入金汇总"?currency:kind);
    }
    private static string Money(string minor)=>(decimal.Parse(minor,CultureInfo.InvariantCulture)/100).ToString("N2");
    private static ActivityItem MetricRow(AnalysisSlice scope,string[] r)
    {
        var slice=scope.Verified?scope with{Currency=r[0]}:scope with{Kind=(Section)int.Parse(r[0]),Status=r[1]};
        var title=scope.Verified?r[0]:LedgerCatalog.Name(slice.Kind!.Value)+" · "+r[1];
        var amount=scope.Verified?r[0]+" "+Money(r[1]):"";
        return new(title,title,r[2]+" 位客户 / "+r[3]+" 笔登记"+(amount.Length==0?"":" / "+amount)){
            MetricScope=slice,PeopleMetric=r[2]+" 位客户",CountMetric=r[3]+" 笔登记",AmountMetric=amount};
    }
    private static ActivityItem DetailRow(bool people,string[] r)
    {
        if(people)return new(r[0],r[1].Length==0?r[2]:r[1],r[2]+" · "+r[3]+" 笔登记"){OwnerId=int.Parse(r[0])};
        return new(r[0],LedgerCatalog.Name((Section)int.Parse(r[4]))+" · "+r[7]+" · "+r[5],
            (r[2].Length==0?r[3]:r[2])+" · "+r[6]+" · "+r[0]+(r[9].Length==0?"":" · 核实 "+r[8]+" "+Money(r[9]))){EntryReference=r[0],OwnerId=int.Parse(r[1])};
    }
    private async Task RenderAnalysis()
    {
        analysisRequest?.Cancel();
        if(Visibility!=Visibility.Visible)return;
        using var request=new CancellationTokenSource();
        analysisRequest=request;
        var level=analysisLevel;
        var report=tab;
        var scope=level?.Scope??FilterFor(report);
        string? selectedKey=level?.Key??analysisKey;
        Items.ItemsSource=null;
        Items.ItemTemplate=level==null?(DataTemplate)Resources["LedgerMetrics"]:defaultRecordTemplate;
        Summary.Text="正在读取统计…";
        try{
            var data=await Task.Run(()=>level==null?Store.AnalysisTotals(scope,request.Token):
                Store.AnalysisRows(scope,level.People,level.Page,AnalysisPageSize,request.Token),request.Token);
            if(request.IsCancellationRequested || module!="数据分析" || tab!=report || analysisLevel!=level)return;
            if(level is {Page:>0} && data.Length==0){analysisLevel=level with{Page=level.Page-1,Key=null};Render();return;}
            var rows=level==null?data.Select(r=>MetricRow(scope,r)).ToArray():data.Take(AnalysisPageSize).Select(r=>DetailRow(level.People,r)).ToArray();
            Items.ItemsSource=rows;
            Items.SelectedItem=rows.FirstOrDefault(r=>r.Key==selectedKey)??rows.FirstOrDefault();
            if(Items.SelectedItem!=null)Items.ScrollIntoView(Items.SelectedItem);
            if(level==null){
                Summary.Text=Describe(scope)+(rows.Length==0?" · 暂无符合条件的登记":"");
                ActionButton("筛选统计",Symbol.Filter,()=>FilterAnalysis(report));
                if(scope!=new AnalysisSlice(Verified:report=="入金汇总"))ActionButton("清除筛选",Symbol.Clear,()=>Done(()=>{
                    analysisFilters.Remove(report);analysisKey=null;weeklyReports.Remove(report);
                }));
                if(weeklyReports.TryGetValue(report,out var week))ActionButton("返回所选周",Symbol.Back,()=>Done(()=>{
                    CenterPageRequested?.Invoke(CenterPage.Find("数据分析","业务走势"));
                    WeeklyTrend.RestoreWeek(week);
                }));
                ActionButton("导出统计",Symbol.Save,()=>WorkspaceFiles.Export(report,["项目","统计"],rows.Select(r=>r.MetricScope!.Verified?new[]{r.AmountMetric,r.PeopleMetric+" · "+r.CountMetric.Replace("笔登记","笔已核实入金")}:new[]{r.Title,r.Detail}).ToArray()));
            }else{
                Summary.Text=level.Label+" / "+(level.People?"去重客户":"原单明细")+" · "+Describe(scope)+$" · 第 {level.Page+1} 页"+(rows.Length==0?" · 暂无登记":"");
                ActionButton(level.Parent==null?"返回统计":"返回客户名单",Symbol.Back,()=>Done(()=>analysisLevel=level.Parent));
                if(rows.Length>0){
                    if(level.People)ActionButton("查看该客户原单",Symbol.OpenFile,()=>Done(()=>{
                        var row=Selected();OpenAnalysisDetail(scope with{Owner=row.OwnerId},false,row.Title);
                    }));
                    else ActionButton("打开原单",Symbol.OpenFile,async ()=>{
                        var row=Selected();analysisLevel=level with{Key=row.Key};
                        await WorkspaceForms.EditEntryStatus(this,VisibleEntry(row.Key));
                    });
                    ActionButton("打开客户",Symbol.Contact,OpenAnalysisProfile);
                }
                if(level.Page>0)ActionButton("上一页",Symbol.Back,()=>Done(()=>analysisLevel=level with{Page=level.Page-1,Key=null}));
                if(data.Length>AnalysisPageSize)ActionButton("下一页",Symbol.Forward,()=>Done(()=>analysisLevel=level with{Page=level.Page+1,Key=null}));
            }
        }
        catch(Exception) when(request.IsCancellationRequested){}
        catch(Exception error){Summary.Text="读取统计失败 · "+error.GetBaseException().Message;}
        finally{if(ReferenceEquals(analysisRequest,request))analysisRequest=null;}
    }
}
