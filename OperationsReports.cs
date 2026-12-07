using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;

namespace WSNexus;

public sealed partial class OperationsPage
{
    internal Func<string,Task<string?>> MasterCsvDestination { get; set; } = WorkspaceFiles.PickTableDestination;
    private string? sourceFilter,requestedSource;
    private DirectoryScope? distributionScope;
    internal CustomerCenter? ReportDirectory=>DirectoryHost.Content as CustomerCenter;
    internal event Action<CustomerCenter,string,string>? DirectoryConversationRequested;
    private void CloseReportDirectory()
    {
        if(ReportDirectory is not {} directory)return;
        directory.LeaveDirectory();
        directory.CloseAvatarViewer();
        DirectoryHost.Content=null;
    }
    private void SyncDirectoryCommands(CustomerCenter? directory)
    {
        bool ready=directory?.DetailCustomerId!=null;
        foreach(var b in rowCommands)b.IsEnabled=ready;
    }
    private void ShowReportDirectory(DirectoryScope scope)
    {
        if(ReportDirectory?.ReportScope!=scope){
            CloseReportDirectory();
            var directory=new CustomerCenter(scope,directoryTheme);
            directory.ConversationRequested+=(source,account,phone)=>DirectoryConversationRequested?.Invoke(source,account,phone);
            // The directory may auto-open the first row; keep the row commands in step with whatever
            // is actually selected, and with a narrow layout where nothing is opened until a click.
            directory.SelectionChanged+=()=>{if(ReferenceEquals(DirectoryHost.Content,directory))SyncDirectoryCommands(directory);};
            DirectoryHost.Content=directory;
        }
        int CustomerId()=>ReportDirectory?.DetailCustomerId??throw new ArgumentException("请先点击客户行。");
        ActionButton("打开客户",Symbol.Contact,()=>Done(()=>ListProfileRequested?.Invoke(CustomerId(),scope.Dimension=="首次来源"?"返回来源名单":"返回分类名单")),true);
        ActionButton("安排跟进",Symbol.Calendar,()=>WorkspaceForms.NewTask(this,CustomerId(),fixedCustomer:true),true);
        SyncDirectoryCommands(ReportDirectory);
        if(scope.Dimension=="城市"){
            ActionButton("返回客户分布",Symbol.Back,()=>Done(()=>{CloseReportDirectory();distributionScope=null;Render();SelectSourceRow(scope.Bucket);}));
            return;
        }
        if(scope.Dimension!="首次来源"){
            ActionButton("返回分类",Symbol.Back,()=>Done(()=>{CloseReportDirectory();selectedSegment=null;Render();SelectSourceRow(scope.Bucket);}));
            return;
        }
        ActionButton("返回来源分析",Symbol.Back,()=>Done(()=>{CenterPageRequested?.Invoke(CenterPage.Find("来源管理","首次来源"));SelectSourceRow(scope.Bucket);}));
        if(scope.Bucket!=null)ActionButton("全部来源",Symbol.AllApps,()=>Done(()=>sourceFilter=null));
        ActionButton("导出来源全名单",Symbol.Save,async ()=>{
            var rows=await Task.Run(()=>Store.Query("SELECT c.name,c.phone,o.origin,o.channel,o.source_page,o.assistant "+
                "FROM reporting_customer c JOIN customer_ops o ON c.id=o.customer_id WHERE $p0 IS NULL OR "+DirectoryScope.SourceBucket+"=$p0 ORDER BY c.id",scope.Bucket));
            await WorkspaceFiles.Export("来源明细",["客户","标准号码","首次来源","渠道","页面","助理"],rows);
        });
    }

    private void Analytics(List<ActivityItem> rows)
    {
        if(tab=="跟进进度")
        {
            Summary.Text="按工作区本地日期统计，完成项单独计数";
            foreach(var r in Store.Query("SELECT period,COUNT(*),COUNT(DISTINCT customer_id) FROM ("+CrmStore.TaskWorkload+") GROUP BY period ORDER BY period",TodayKey))
                rows.Add(new(r[0],TaskPeriods[int.Parse(r[0])],r[1]+" 项任务 · "+r[2]+" 位客户"));
            if(rows.Count>0)ActionButton("查看对应任务",Symbol.Forward,()=>Done(()=>OpenTasks(int.Parse(Selected().Key),null)));
        }
        else if (tab == "群组覆盖")
        {
            Summary.Text="同一账号和群内按客户去重，退出人数按当前关系状态统计";
            foreach(var r in Store.GroupCoverage())
                rows.Add(new(System.Text.Json.JsonSerializer.Serialize(r[..2]),r[0]+"  ·  "+r[1],"在群 "+r[2]+" 人   已退出 "+r[3]+" 人"));
            ActionButton("查看本群成员",Symbol.People,()=>Done(()=>{
                var key=System.Text.Json.JsonSerializer.Deserialize<string[]>(Selected().Key)!;
                GroupRequested?.Invoke(key[0],key[1],0);
            }),true);
        }
        else if (tab == "首次来源")
        {
            Summary.Text="每位客户仅计入首次建档来源，历史资料单列";
            foreach(var r in Store.Query($"""
                SELECT bucket AS first_source,COUNT(*) FROM ({new DirectoryScope("首次来源",null).Input})
                GROUP BY first_source ORDER BY COUNT(*) DESC,first_source
                """))
                rows.Add(new(r[0],r[0],r[1]+" 位客户"));
            ActionButton("查看来源明细",Symbol.Forward,()=>Done(()=>{requestedSource=Selected().Key;
                try{CenterPageRequested?.Invoke(CenterPage.Find("来源管理","来源明细"));}
                finally{requestedSource=null;}}),true);
        }
        else
        {
            Summary.Text = "按主档城市统计人数";
            foreach (var r in Store.Query("SELECT COALESCE(NULLIF(city,''),'未登记'),COUNT(*),SUM(active),SUM(vip) FROM reporting_customer GROUP BY 1 ORDER BY 2 DESC,1"))
                rows.Add(new(r[0],r[0]+"  ·  "+r[1]+" 人","热聊 "+r[2]+" 人   VIP "+r[3]+" 人"));
            if(rows.Count>0)ActionButton("查看本市客户",Symbol.People,()=>Done(()=>distributionScope=new("城市",Selected().Key)));
        }
        ActionButton("导出统计",Symbol.Save,()=>WorkspaceFiles.Export(tab,["项目","统计"],rows.Select(r=>new[]{r.Title,r.Detail}).ToArray()));
    }

    private void JournalScopeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!configuring && module=="数据中心" && tab=="业务流水"){journalPage=0;Render();}
    }
    private int journalKind,journalPage;
    private string journalSearch="";
    private static string[] JournalCsvRow(string[] e)
    {
        static string Money(string minor)=>minor.Length==0?"":(decimal.Parse(minor,System.Globalization.CultureInfo.InvariantCulture)/100)
            .ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);
        return [e[0],e[1],LedgerCatalog.Name((Section)int.Parse(e[2])),e[3],e[4],e[5],e[6],e[7],Money(e[8]),Money(e[9])];
    }
    private DateTimeOffset? journalStart,journalEnd;
    internal Func<string,Task<string?>> JournalDestination { get; set; }=WorkspaceFiles.PickTableDestination;
    private static string? DayKey(DateTimeOffset? day)=>day?.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);

    private void LedgerJournal(List<ActivityItem> rows)
    {
        var filter=new JournalFilter(journalKind,DayKey(journalStart),DayKey(journalEnd),JournalScope.SelectedIndex,TodayKey,journalSearch);
        var page=Store.ReadJournalPage(filter,journalPage,journalReturn);
        journalPage=page.Index;
        var entries=page.Rows;
        var export=entries.Select(JournalCsvRow).ToArray();
        for(int i=0;i<export.Length;i++)
        {
            var item=export[i];
            var amounts=item[8].Length>0?"  ·  申报 "+item[7]+" "+item[8]:"";
            if(item[9].Length>0)amounts+="  ·  已核实 "+item[7]+" "+item[9];
            rows.Add(new(item[0],item[2]+"  ·  "+(item[3].Length>0?item[3]:item[4])+"  ·  "+item[5],
                item[1]+"  ·  "+item[6]+amounts+"\n"+item[0]+(entries[i][10]=="0"?"":"  ·  待办 "+entries[i][10]+" 项 · 最近到期 "+entries[i][11])));
        }
        Summary.Text=(journalKind==0?"全部业务":LedgerCatalog.Name((Section)journalKind))+"  ·  "+
            (journalStart==null && journalEnd==null?"全部日期":(DayKey(journalStart)??"最早")+" 至 "+(DayKey(journalEnd)??"不限"));
        Summary.Text+=(journalSearch.Length>0?" · 搜索 "+journalSearch:"")+$" · 第 {journalPage+1} 页 · 共 {page.Total} 笔";
        RefreshBusinessPulse();
        if(journalPage>0)ActionButton("上一页",Symbol.Back,()=>Done(()=>journalPage--));
        if((long)(journalPage+1)*CrmStore.JournalPageSize<page.Total)ActionButton("下一页",Symbol.Forward,()=>Done(()=>journalPage++));
        ActionButton("业务登记",Symbol.Add,()=>WorkspaceForms.NewEntry(this,journalKind==0?Section.Stock:(Section)journalKind));
        if(rows.Count>0)
        {
            Entry SelectedEntry()=>VisibleEntry(Selected().Key);
            ActionButton("本单待办",Symbol.Calendar,()=>Done(()=>OpenEntryTasks(SelectedEntry())));
            ActionButton("查看本单历程",Symbol.Clock,()=>ShowEntryHistory(SelectedEntry()));
            ActionButton("更新此笔业务状态",Symbol.Edit,async ()=>{await WorkspaceForms.EditEntryStatus(this,SelectedEntry());});
            ActionButton("打开客户",Symbol.Contact,()=>Done(()=>ListProfileRequested?.Invoke(SelectedEntry().CustomerId,"返回业务流水")));
        }
        ActionButton("筛选流水",Symbol.Filter,async ()=>{
            var search=WorkspaceForms.Text("原单、业务内容、客户或号码",journalSearch);
            var kind=WorkspaceForms.Choice("业务类型",["全部业务",..LedgerCatalog.Names]);
            kind.SelectedIndex=journalKind==0?0:journalKind-2;
            var start=new CalendarDatePicker{Header="开始日期",Date=journalStart};
            var end=new CalendarDatePicker{Header="结束日期",Date=journalEnd};
            await WorkspaceForms.Form(this,"筛选业务流水","应用",()=>{
                if(start.Date?.Date>end.Date?.Date)throw new ArgumentException("结束日期应在开始日期当天或之后。");
                journalPage=0;journalSearch=search.Text.Trim();journalKind=kind.SelectedIndex==0?0:kind.SelectedIndex+2;
                journalStart=start.Date;journalEnd=end.Date;
            },search,kind,start,end);
        });
        if(journalKind!=0 || journalStart!=null || journalEnd!=null || journalSearch.Length>0)
            ActionButton("清除筛选",Symbol.Clear,()=>Done(()=>{journalPage=0;journalSearch="";journalKind=0;journalStart=journalEnd=null;}));
        ActionButton("导出当前流水",Symbol.Save,async ()=>await WorkspaceFiles.Export("WS Nexus 业务流水",
            ["业务编号","日期","类型","客户","号码","状态","业务内容","币种","申报金额","已核实金额"],await Task.Run(()=>Store.ExportJournal(filter).Select(JournalCsvRow).ToArray()),JournalDestination));
    }

    private int dataPage;
    private void DataCenter(List<ActivityItem> rows)
    {
        if(tab=="业务流水"){LedgerJournal(rows);return;}
        if(tab=="私聊保留"){Retention(rows);return;}
        if(tab=="封存档案")
        {
            foreach(var r in Store.Query("SELECT c.id,c.name,c.phone,a.at,a.reason FROM archived a JOIN customer c ON c.id=a.customer_id ORDER BY a.at DESC"))
                rows.Add(new(r[0],r[1]+"  "+r[2],r[3]+"   "+r[4]));
            ActionButton("恢复主档",Symbol.Undo,()=>Done(()=>Store.ArchiveCustomer(int.Parse(Selected().Key),"人工恢复",true)),true);
            return;
        }
        if (tab == "加密备份")
        {
            Summary.Text = "备份使用本机资料库密钥，还原前自动保存当前数据";
            if (Directory.Exists(Store.BackupFolder))
                foreach (var path in Directory.GetFiles(Store.BackupFolder,"*.db").OrderDescending())
                    rows.Add(new(path,Path.GetFileName(path),new FileInfo(path).Length.ToString("N0")+" 字节"));
            ActionButton("创建备份",Symbol.Save,()=>Done(()=>Notify("已校验 "+Path.GetFileName(Store.Backup()))));
            ActionButton("导出换机包",Symbol.SaveLocal,ExportPortable);
            ActionButton("恢复换机包",Symbol.Import,ImportPortable);
            if(((App)Application.Current).CanEnterMaintenance)
                ActionButton("清空全库数据…",Symbol.Clear,()=>((App)Application.Current).EnterDataMaintenance(this));
            ActionButton("还原选中备份",Symbol.Undo,async ()=>{
                var path=Selected().Key;
                var info=await Task.Run(()=>Store.InspectBackup(path));
                await WorkspaceForms.Form(this,"还原到所选备份","还原",()=>Store.Restore(path,info),
                    new TextBlock{Text=info.Summary+"\n目标："+Store.WorkspaceKind+"工作区 "+Store.WorkspaceId+"\n替换前保存安全副本。",TextWrapping=Microsoft.UI.Xaml.TextWrapping.Wrap});
            },true);
            return;
        }
        var page=Store.ReadDirectory(Section.Master,"",0,0,dataPage,50);
        dataPage=page.Index;
        foreach(var row in page.Rows){var c=row.Customer;rows.Add(new(c.Id.ToString(),c.Name.Length==0?c.Number:c.Name,c.Number+"   "+c.City));}
        Summary.Text=$"第 {dataPage+1} 页 · 共 {page.Total} 位客户";
        if(dataPage>0)ActionButton("上一页",Symbol.Back,()=>Done(()=>dataPage--));
        if((dataPage+1)*50<page.Total)ActionButton("下一页",Symbol.Forward,()=>Done(()=>dataPage++));
        ActionButton("打开主档",Symbol.Contact,()=>Done(()=>ListProfileRequested?.Invoke(int.Parse(Selected().Key),"返回客户资料")),true);
        ActionButton("导入客户",Symbol.Import,ImportProfiles);
        ActionButton("封存主档",Symbol.Folder,async ()=>{
            var row=Selected();var reason=WorkspaceForms.Text("封存原因");
            await WorkspaceForms.Form(this,"封存 · "+row.Title,"确认封存",()=>Store.ArchiveCustomer(int.Parse(row.Key),reason.Text,false),reason,
                new TextBlock{Text="可从封存档案恢复。期间保留历史并暂停该号码的新消息及成员处理。",TextWrapping=Microsoft.UI.Xaml.TextWrapping.Wrap});
        });
        ActionButton("导出主档",Symbol.Save,()=>WorkspaceFiles.Export("WS Nexus 客户主档",
            Customer.MasterColumns.Select(col=>col.Title).ToArray(),Store.Customers().Select(c=>c.MasterValues()).ToArray(),MasterCsvDestination));
    }

    private async Task ImportProfiles()
    {
        var path=await WorkspaceFiles.Pick(TabularFiles.InputTypes);
        if (path==null) return;
        var records=await Task.Run(()=>WorkspaceFiles.Read(path));
        var imports=records.Select((r,index)=>{
            try{return CrmStore.ParseProfile(r);}
            catch(ArgumentException ex){throw new ArgumentException($"第 {index+2} 行：{ex.Message}");}
        }).ToArray();
        var mode=WorkspaceForms.Choice("已有号码的处理方式","保留原档","只补全空字段");
        if(!await WorkspaceForms.Form(this,"主档导入 · "+Path.GetFileName(path),"生成预览",()=>{},mode))return;
        bool fill=mode.SelectedIndex==1;
        var result=Store.ImportProfiles(imports,fill,true);
        var preview=new TextBlock{Text=$"新建 {result.Added} 份，补全 {result.Filled} 份，跳过 {result.Skipped} 行。已有主档的热聊与 VIP 标签保留。进群状态和群编号由本地成员记录生成。\n\n"+
            string.Join("\n",imports.Take(5).Select(r=>r.Name+"   "+r.Raw)),TextWrapping=Microsoft.UI.Xaml.TextWrapping.Wrap};
        if(await WorkspaceForms.Form(this,"确认主档导入","执行导入",()=>Store.ImportProfiles(imports,fill,false,result),preview))
            Notify($"已新增 {result.Added} 份主档，补全 {result.Filled} 份。");
    }

    private void Settings(List<ActivityItem> rows)
    {
        if (tab == "账号管理")
        {
            ManagedAccountList(rows);
            ActionButton("新增账号",Symbol.Add,async ()=>{
                var name=WorkspaceForms.Text("本地账号名称");var kind=WorkspaceForms.Choice("账号类型","普通 WS","专用 WS");
                await WorkspaceForms.Form(this,"新增本地账号","创建",()=>Store.AddAccount(name.Text,WorkspaceForms.Value(kind)),name,kind);
            });
            if(rows.Count==0)return;
            ActionButton("停用账号",Symbol.Pause,()=>Done(()=>Store.SetAccountEnabled(Selected().Key,false)),true);
            ActionButton("启用账号",Symbol.Play,()=>Done(()=>Store.SetAccountEnabled(Selected().Key,true)),true);
            return;
        }
        if (tab == "排除号码")
        {
            Summary.Text="排除号码后，后续成员事件与私聊正文跳过处理";
            foreach(var r in Store.Query("SELECT phone,at FROM excluded ORDER BY at DESC")) rows.Add(new(r[0],r[0],r[1]));
            ActionButton("排除号码",Symbol.Add,async ()=>{
                var phone=WorkspaceForms.Text("国际格式号码");
                await WorkspaceForms.Form(this,"排除号码","保存",()=>Store.SetExcluded(phone.Text,true),phone);
            });
            ActionButton("解除排除",Symbol.Accept,()=>Done(()=>Store.SetExcluded(Selected().Key,false)),true);
            return;
        }
        if (tab == "操作记录")
        {
            ShowAccountLog(rows);
            return;
        }
    }
}
