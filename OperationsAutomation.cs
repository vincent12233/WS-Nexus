using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WSNexus;

public sealed partial class OperationsPage
{
    private sealed record RunLocation(RuleFilter Filter,int Page,long Task);
    private RuleFilter runFilter=new();
    private int runPage;
    private RuleRun[] visibleRuns=[];
    private RunLocation? taskRun,requestedRun,sourceRun,requestedSourceRun;
    private AppBarButton? linkRunEntry;
    private const int RunsPerPage=50;
    private RuleRun? SelectedRun()=>Items.SelectedItem is ActivityItem item?visibleRuns.FirstOrDefault(r=>r.Task.ToString()==item.Key):null;
    private RuleRun CurrentRun()=>SelectedRun() is {} selected?Store.GetRuleRun(selected.Task):throw new InvalidOperationException("请先选择执行记录。");
    private RunLocation LocationOf(RuleRun run)=>new(runFilter,runPage,run.Task);

    private void OpenRunHistory(RuleFilter filter,int page=0)
    {
        runFilter=filter;runPage=page;
        CenterPageRequested?.Invoke(CenterPage.Find("本地自动化","执行记录"));
    }
    private void RestoreRun(RunLocation location)
    {
        OpenRunHistory(location.Filter,location.Page);
        var row=Items.Items.OfType<ActivityItem>().FirstOrDefault(i=>i.Key==location.Task.ToString());
        Items.SelectedItem=row;
        if(row!=null)Items.ScrollIntoView(row);
        else Notify("任务状态已变化，这条记录已移出当前筛选。");
    }
    private void OpenRunProfile(int owner,RunLocation location)=>
        ProfileWithReturnRequested?.Invoke(owner,"返回执行记录","自动化任务 #"+location.Task,()=>RestoreRun(location));

    private void AutomationRows(List<ActivityItem> rows)
    {
        if(tab=="接收范围"){FeedJobs(rows);return;}
        var rules=Store.LocalRules();
        if(tab=="执行记录"){RunHistoryRows(rows,rules);return;}
        RecordEmpty.Visibility=Visibility.Collapsed;
        Summary.Text=(Store.Preference("automation.background","on")=="on"?"后台执行已开启":"后台执行已暂停")+" · 客户条件按客户去重，群事件按来源事件去重";
        foreach(var rule in rules)
            rows.Add(new(rule.Id.ToString(),rule.Title,(rule.Enabled?"已启用":"已暂停")+" · "+rule.Condition+" · "+rule.Days+" 天后到期"));
        ActionButton("新建规则",Symbol.Add,async ()=>{
            var title=WorkspaceForms.Text("跟进事项");
            var segment=WorkspaceForms.Choice("匹配条件",CrmStore.RuleConditions);
            var days=WorkspaceForms.Text("几天后到期","1");
            await WorkspaceForms.Form(this,"新建本地规则","保存为暂停",()=>Store.AddLocalRule(title.Text,WorkspaceForms.Value(segment),
                int.TryParse(days.Text,out int n)?n:-1),segment,title,days);
        });
        if(sourceRun is {} source)ActionButton("返回执行记录",Symbol.Back,()=>Done(()=>RestoreRun(source)));
        if(rules.Length==0){ShowRuleEmpty();return;}
        LocalRule SelectedRule()=>rules.Single(r=>r.Id.ToString()==Selected().Key);
        ActionButton("本规则执行记录",Symbol.Clock,()=>Done(()=>OpenRunHistory(new(SelectedRule().Id))));
        ActionButton("预览命中",Symbol.Preview,async ()=>{
            var rule=SelectedRule();
            if(CrmStore.IsEventCondition(rule.Condition)){await WorkspaceForms.Notice(this,"触发条件："+rule.Condition+"。确认的群事件入账后生成跟进。");return;}
            var matches=await Task.Run(()=>Store.PreviewLocalRule(rule.Id));
            await WorkspaceForms.Notice(this,"待创建 "+matches.Length+" 项跟进"+Environment.NewLine+
                string.Join(Environment.NewLine,matches.Take(20).Select(m=>m[0]+"  "+m[1]))+(matches.Length>20?"\n仅显示前 20 位":""));
        });
        ActionButton("启用",Symbol.Play,()=>Done(()=>Store.EnableLocalRule(SelectedRule().Id,true)));
        ActionButton("暂停",Symbol.Pause,()=>Done(()=>Store.EnableLocalRule(SelectedRule().Id,false)));
        ActionButton("立即执行",Symbol.Sync,async ()=>{
            var rule=SelectedRule();
            if(!rule.Enabled)throw new ArgumentException("请先启用所选规则。");
            if(CrmStore.IsEventCondition(rule.Condition))throw new ArgumentException("此规则在收到新的有效群事件时执行。");
            int created=await Task.Run(()=>Store.RunAutomaticRules(rule.Id));
            Notify("本次创建 "+created+" 项跟进。");
        });
    }

    private void ShowRuleEmpty()
    {
        RecordAccountLinks.Children.Clear();
        RecordEmpty.Visibility=Visibility.Visible;
        RecordEmptyTitle.Text="还没有本地规则";
        RecordEmptyHint.Text="规则把已登记的业务和群事件变成跟进任务。"+Environment.NewLine+
            "新建规则时先保持暂停，用「预览命中」确认会影响哪些客户，再启用并按需立即执行。"+Environment.NewLine+
            "到期日从匹配当天起算；同一客户的条件只创建一条任务。";
    }

    private void RunHistoryRows(List<ActivityItem> rows,LocalRule[] rules)
    {
        visibleRuns=Store.RuleHistory(runFilter,runPage,RunsPerPage);
        if(runPage>0 && visibleRuns.Length==0){runPage=0;visibleRuns=Store.RuleHistory(runFilter,0,RunsPerPage);}
        foreach(var run in visibleRuns.Take(RunsPerPage)){
            string source=run.Account.Length==0?run.Condition:run.Condition+" · "+run.Account+" / "+run.Group+" · 事件 "+run.Event;
            string at=DateTimeOffset.Parse(run.At).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            rows.Add(new(run.Task.ToString(),run.Title+" · "+(run.Person.Length==0?run.Phone:run.Person),
                source+" · "+at+"\n任务 #"+run.Task+" · 到期 "+run.Due+(run.Done?" · 已完成":" · 待跟进")+
                (run.Reference==null?"":" · 原单 "+run.Reference)){EntryReference=run.Reference,OwnerId=run.Customer});
        }
        string ruleName=rules.FirstOrDefault(r=>r.Id==runFilter.Rule)?.Title??"全部规则";
        Summary.Text=ruleName+" · "+(runFilter.Condition??"全部条件")+" · "+(runFilter.Done switch{1=>"已完成",0=>"待跟进",_=>"全部任务"})+" · 第 "+(runPage+1)+" 页";
        ActionButton("筛选执行记录",Symbol.Filter,()=>FilterRuns(rules));
        if(runFilter!=new RuleFilter())ActionButton("清除筛选",Symbol.Clear,()=>Done(()=>{runFilter=new();runPage=0;}));
        if(rows.Count>0){
            ActionButton("打开跟进任务",Symbol.Forward,()=>Done(OpenRuleTask));
            ActionButton("打开客户",Symbol.Contact,()=>Done(()=>{var run=CurrentRun();OpenRunProfile(run.Customer,LocationOf(run));}));
            taskOriginal=ActionButton("打开关联原单",Symbol.OpenFile,()=>WorkspaceForms.EditEntryStatus(this,SelectedTaskEntry()));
            linkRunEntry=ActionButton("关联原单",Symbol.Link,()=>LinkRunEntry(CurrentRun()));
            ActionButton("查看触发规则",Symbol.List,()=>Done(()=>{
                var run=CurrentRun();requestedSourceRun=LocationOf(run);
                try{CenterPageRequested?.Invoke(CenterPage.Find("本地自动化","规则"));}
                finally{requestedSourceRun=null;}
                var row=Items.Items.OfType<ActivityItem>().Single(x=>x.Key==run.Rule.ToString());
                Items.SelectedItem=row;Items.ScrollIntoView(row);
            }));
        }
        if(runPage>0)ActionButton("上一页",Symbol.Back,()=>Done(()=>runPage--));
        if(visibleRuns.Length>RunsPerPage)ActionButton("下一页",Symbol.Forward,()=>Done(()=>runPage++));
    }
    private async Task FilterRuns(LocalRule[] rules)
    {
        var rule=WorkspaceForms.Choice("规则",["全部规则",..rules.Select(r=>r.Title+" · #"+r.Id)]);
        rule.SelectedIndex=Array.FindIndex(rules,r=>r.Id==runFilter.Rule)+1;
        var condition=WorkspaceForms.Choice("触发条件",["全部条件",..CrmStore.RuleConditions]);
        condition.SelectedIndex=Array.IndexOf(CrmStore.RuleConditions,runFilter.Condition)+1;
        var state=WorkspaceForms.Choice("任务状态","全部任务","待跟进","已完成");
        state.SelectedIndex=runFilter.Done+1??0;
        await WorkspaceForms.Form(this,"筛选执行记录","应用",()=>{
            runFilter=new(rule.SelectedIndex==0?null:rules[rule.SelectedIndex-1].Id,condition.SelectedIndex==0?null:WorkspaceForms.Value(condition),
                state.SelectedIndex==0?null:state.SelectedIndex-1);
            runPage=0;
        },rule,condition,state);
    }
    private void OpenRuleTask()
    {
        var run=CurrentRun();
        requestedRun=LocationOf(run);
        try{CenterPageRequested?.Invoke(CenterPage.Find("跟进任务",run.Done?"已完成":"待跟进"));}
        finally{requestedRun=null;}
    }
    private async Task LinkRunEntry(RuleRun run)
    {
        // The customer can own multiple entries of the same type. Bind only the chosen reference.
        int page=0;
        const int size=12;
        while(true){
            var data=await Task.Run(()=>Store.Query("""
                SELECT e.ref,e.kind,e.detail,e.status,e.day FROM entry e JOIN reporting_customer c ON c.id=e.customer_id
                WHERE c.id=$p0 ORDER BY e.day DESC,e.ref LIMIT $p1 OFFSET $p2
                """,run.Customer,size+1,(long)page*size));
            if(data.Length==0){await WorkspaceForms.Notice(this,"此客户暂无可关联的业务登记。");return;}
            var choices=WorkspaceForms.Choice("客户原单",data.Take(size).Select(r=>LedgerCatalog.Name((Section)int.Parse(r[1]))+" · "+r[2]+" · "+r[3]+" · "+r[4]+" · "+r[0]).ToArray());
            choices.SelectedIndex=-1;
            var panel=new StackPanel{Spacing=8};
            panel.Children.Add(new TextBlock{Text=run.Person+" "+run.Phone+" · 任务 #"+run.Task});panel.Children.Add(choices);
            var nav=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};panel.Children.Add(nav);
            var dialog=new ContentDialog{Title="关联业务原单",PrimaryButtonText="确认关联",CloseButtonText="取消",Content=panel,
                IsPrimaryButtonEnabled=false,XamlRoot=XamlRoot,RequestedTheme=ActualTheme};
            choices.SelectionChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=choices.SelectedIndex>=0;
            int step=0;
            void PageButton(string label,int delta){
                var button=new Button{Content=label};button.Click+=(_,_)=>{step=delta;dialog.Hide();};nav.Children.Add(button);
            }
            if(page>0)PageButton("上一页",-1);
            if(data.Length>size)PageButton("下一页",1);
            if(await dialog.ShowAsync()==ContentDialogResult.Primary){Store.LinkRuleTask(run.Task,run.Customer,data[choices.SelectedIndex][0]);return;}
            if(step==0)return;
            page+=step;
        }
    }
}
