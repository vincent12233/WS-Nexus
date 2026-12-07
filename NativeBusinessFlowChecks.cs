using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckBusinessFlow(string docs)
    {
        var passed=new List<string>();
        void Check(bool valid,string name){if(!valid)throw new InvalidOperationException(name);passed.Add(name);}
        var store=CrmStore.Current;
        int Customer(string phone,string name){
            store.AddCustomer(phone,name);return int.Parse(store.Query("SELECT id FROM customer WHERE phone=$p0",phone).Single()[0]);
        }
        int owner=Customer("+12025550191","原单联查甲"),other=Customer("+12025550192","原单联查乙");
        var day=DateTime.Today;
        var active=new[]{
            store.Register(owner,Section.Stock,"合成跟票甲","跟进中",day,null,""),
            store.Register(owner,Section.Registration,"合成报名甲","待确认",day,null,""),
            store.Register(owner,Section.Account,"合成开户甲","办理中",day,null,""),
            store.Register(owner,Section.Deposit,"合成入金甲","待核实",day,35,"USD")};
        string sibling=store.Register(owner,Section.Deposit,"合成入金乙","已核实",day,60,"USD",60,new(){["外部流水号"]="QA-BIZ-2"});
        string foreign=store.Register(other,Section.Stock,"另一客户跟票","跟进中",day,null,"");
        store.AddTask(owner,"普通客户待办",day);
        OpenCenterPage(CenterPage.Find("数据中心","业务流水"));
        string weekKey=CrmStore.WeekStart(day).ToString("yyyy-MM-dd");
        var pulseRow=store.Query("""
            SELECT
              (SELECT COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE e.day=$p0),
              (SELECT COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE e.day>=$p1),
              (SELECT COUNT(DISTINCT l.ref) FROM task_entry l JOIN task t ON t.id=l.task_id
                 JOIN entry e ON e.ref=l.ref JOIN reporting_customer c ON c.id=e.customer_id WHERE t.done=0),
              (SELECT COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE e.kind=6 AND e.status='待核实')
            """,day.ToString("yyyy-MM-dd"),weekKey)[0];
        TextBlock BizValue(string name)=>(TextBlock)Operations.FindName(name);
        Check(((Grid)Operations.FindName("BusinessPulse")).Visibility==Visibility.Visible
            && BizValue("BizTodayValue").Text==pulseRow[0] && BizValue("BizWeekValue").Text==pulseRow[1]
            && BizValue("BizPendingValue").Text==pulseRow[2] && BizValue("BizUnverifiedValue").Text==pulseRow[3],
            "业务管理画像与当日流水、待跟进原单和待核实入金一致");
        var list=(ListView)Operations.FindName("Items");
        var scope=(ComboBox)Operations.FindName("JournalScope");
        AppBarButton Cmd(string label)=>((CommandBar)Operations.FindName("Commands")).PrimaryCommands.OfType<AppBarButton>().Single(x=>x.Label==label);
        void Select(string key)=>list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key==key);
        bool Listed(string key)=>list.Items.OfType<ActivityItem>().Any(x=>x.Key==key);
        async Task Idle()=>await AwaitCenterState(()=>!Operations.IsWorking,"业务操作结束");
        async Task<ContentDialog> Dialog(string title){
            ContentDialog? Find()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child))
                .FirstOrDefault(d=>Equals(d.Title,title) && Under<Button>(d).Any(b=>b.IsLoaded && Equals(b.Content,d.CloseButtonText)));
            await AwaitCenterState(()=>Find()!=null,title);return Find()!;
        }
        static void Submit(ContentDialog dialog)=>Invoke(Under<Button>(dialog).First(b=>Equals(b.Content,dialog.PrimaryButtonText)));
        var businessTabs=(Panel)Operations.FindName("Tabs");
        Check(businessTabs.Children.OfType<ToggleButton>().Select(b=>b.Content).SequenceEqual(new[]{"业务流水","待跟进","已到期","已完成"}),"业务管理页签直接连接流水和三种任务队列");
        businessTabs.Children.OfType<ToggleButton>().Single(b=>Equals(b.Content,"已到期")).IsChecked=true;
        Check(Operations.ActiveRoute=="跟进任务" && Operations.ActiveTab=="已到期","从流水页签打开到期队列");
        businessTabs.Children.OfType<ToggleButton>().Single(b=>Equals(b.Content,"业务流水")).IsChecked=true;
        scope.SelectedIndex=1;
        Check(active.All(Listed) && !Listed(sibling),"业务待处理覆盖四类原单，已核实入金排除");
        scope.SelectedIndex=0;
        foreach(var reference in active){
            Select(reference);Invoke(Cmd("更新此笔业务状态"));
            var edit=await Dialog("更新业务状态");
            Check(Under<TextBox>(edit).Any(x=>x.Text==store.FindEntry(reference)!.Detail),"从业务流水打开"+store.FindEntry(reference)!.Detail+"原表单");
            if(reference==active[1]){
                Under<ComboBox>(edit).Single(x=>Equals(x.Header,"新状态")).SelectedItem="已确认";Submit(edit);
            }else edit.Hide();
            await Idle();
        }
        scope.SelectedIndex=1;
        Check(!Listed(active[1]) && store.SingleLedgerRows(owner,Section.Registration).Single()[0]==active[1],"状态更新复用报名原编号并移出待处理");
        scope.SelectedIndex=0;
        Select(active[3]);Invoke(Cmd("本单待办"));await Idle();
        Check(Operations.ActiveTab=="待跟进" && list.Items.Count==0,"首次进入本单待办不混入客户级任务");
        Invoke(Cmd("安排本单跟进"));var plan=await Dialog("安排跟进");
        Under<TextBox>(plan).Single(x=>Equals(x.Header,"跟进事项")).Text="合成待办核对申报";Submit(plan);await Idle();
        long task=long.Parse(store.Query("SELECT task_id FROM task_entry WHERE ref=$p0",active[3]).Single()[0]);
        Check(list.Items.Count==1 && Listed(task.ToString()),"从原单安排跟进，绑定客户和准确业务编号");
        Invoke(Cmd("打开关联原单"));var original=await Dialog("更新业务状态");
        Check(Under<TextBox>(original).Any(t=>t.Text=="合成入金甲"),"从待办打开同一客户的正确入金原单");
        original.Hide();await Idle();
        void Refuses(Action action,string name){
            try{action();}catch(InvalidOperationException){Check(true,name);return;}
            throw new InvalidOperationException(name);
        }
        Refuses(()=>store.AddTask(other,"错误归属",day,active[3]),"跨客户安排原单待办拒绝");
        Refuses(()=>store.RecordFollowUp(owner,task,"已沟通","错误原单","",null,sibling),"同一客户另一笔原单不能完成此任务");
        Check(store.Query("SELECT done FROM task WHERE id=$p0",task)[0][0]=="0","错误原单提交后待办保持未完成");
        Invoke(Cmd("登记回访"));var visit=await Dialog("登记回访");
        Under<TextBox>(visit).Single(t=>Equals(t.Header,"沟通记录")).Text="仅入金甲的回访";
        Under<CheckBox>(visit).Single(t=>Equals(t.Content,"安排下次跟进")).IsChecked=true;
        Under<TextBox>(visit).Single(t=>Equals(t.Header,"下次跟进事项")).Text="明日核对原单";
        Submit(visit);await Idle();
        Check(list.Items.Count==1 && list.Items.OfType<ActivityItem>().Single().Title=="明日核对原单" && store.Query("SELECT count(*) FROM task_entry WHERE ref=$p0",active[3])[0][0]=="2","完成本次待办，下次跟进自动沿用原单");
        Refuses(()=>store.RecordFollowUp(owner,task,"已沟通","重复回访","",null),"重复提交已处理任务拒绝");
        businessTabs.Children.OfType<ToggleButton>().Single(b=>Equals(b.Content,"已完成")).IsChecked=true;
        Check(list.Items.Count==1 && Listed(task.ToString()),"切换已完成保留当前原单范围");
        Invoke(Cmd("返回业务流水"));await Idle();
        Check(list.SelectedItem is ActivityItem selected && selected.Key==active[3],"返回流水恢复原单选择");
        scope.SelectedIndex=2;Check(Listed(active[3]) && !Listed(sibling),"有待办筛选按业务编号隔离多笔入金");
        store.AddTask(owner,"今天到期的本单事项",day,sibling);
        scope.SelectedIndex=3;Check(Listed(sibling) && !Listed(active[3]),"到期筛选按本单未完成任务日期");
        scope.SelectedIndex=0;Select(active[3]);Invoke(Cmd("查看本单历程"));var history=await Dialog("本单历程");
        Check(Under<TextBlock>(history).Any(t=>t.Text.Contains("仅入金甲的回访")) && Under<TextBlock>(history).Any(t=>t.Text.Contains("台账登记")),"本单历程同时展示登记与回访");
        await CaptureCenter(Path.Combine(docs,"本单历程.png"));Submit(history);
        var manual=await Dialog("登记回访");Under<TextBox>(manual).Single(t=>Equals(t.Header,"沟通记录")).Text="直接从本单登记的回访";Submit(manual);await Idle();
        Check(store.EntryHistory(store.FindEntry(active[3])!,0,20).Count(r=>r[1]=="回访记录")==2 &&
            store.EntryHistory(store.FindEntry(sibling)!,0,20).All(r=>r[1]!="回访记录") &&
            store.EntryHistory(store.FindEntry(foreign)!,0,20).All(r=>r[1]!="回访记录"),"独立回访与任务回访只进入对应原单历程");
        await CaptureCenter(Path.Combine(docs,"业务流水.png"));
        Invoke(Cmd("打开客户"));await Idle();await Customers.DirectoryReady;
        Check(Customers.DetailCustomerId==owner,"业务流水直接定位对应客户主档");
        Customers.ShowFollowUpRecords();await Customers.RecordsReady;
        Check(Under<TextBlock>((Panel)Customers.FindName("RecordItems")).Any(t=>t.Text.Contains(active[3]) && t.Text.Contains("直接从本单登记的回访")),"客户运营中心显示同一条回访与原单编号");
        OpenCenterPage(CenterPage.Find("跟进任务","待跟进"));
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Title=="普通客户待办");
        Check(!Cmd("打开关联原单").IsEnabled && !Cmd("查看本单历程").IsEnabled,"无原单的客户级待办不提供错误跳转");
        var backup=store.Backup();store.Restore(backup);
        Check(store.EntryHistory(store.FindEntry(active[3])!,0,20).Count(r=>r[1]=="回访记录")==2 &&
            store.Query("SELECT count(*) FROM task_entry WHERE ref=$p0",active[3])[0][0]=="2","加密备份还原保留待办与回访的原单关联");

        var path=Path.Combine(CrmQaWorkspace.Data,"business-v10");var legacy=new CrmStore(path,true);
        string legacyRef=legacy.Register(1,Section.Stock,"旧版合成原单","跟进中",day,null,"");
        legacy.AddTask(1,"旧版客户待办",day);legacy.RecordFollowUp(1,null,"已沟通",legacyRef+" 只是备注","",null);
        var key=Convert.ToHexString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(path,"workspace.key")),null,DataProtectionScope.CurrentUser));
        using(var sql=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=legacy.DatabasePath,Password=key,Pooling=false}.ToString())){
            sql.Open();DowngradeSchema(sql,10);
        }
        var upgraded=new CrmStore(path,true);
        var before=Directory.GetFiles(upgraded.BackupFolder,"pre-v11-*.db").Single();
        Check(upgraded.InspectBackup(before).Version==10 && upgraded.Query("SELECT ref FROM history_entry").Single()[0]==legacyRef &&
            upgraded.Query("SELECT * FROM task_entry").Length==0,"v10先备份，再关联明确的登记历史；旧客户待办与自由文本不推断归属");
        upgraded.Restore(before);
        Check(upgraded.Query("PRAGMA user_version")[0][0]==CrmStore.CurrentVersion.ToString() && upgraded.EntryHistory(upgraded.FindEntry(legacyRef)!,0,10).Single()[1]=="台账登记","旧版加密备份还原后按同一规则升级");
        File.WriteAllText(Path.Combine(docs,"business-flow.json"),JsonSerializer.Serialize(passed));
    }
    // Rebuild an encrypted workspace to an older released schema so the upgrade path is exercised
    // against the real definitions instead of a hand-kept list of tables added since that version.
    private static void DowngradeSchema(SqliteConnection db,int version)
    {
        static List<(string Type,string Name,string Sql)> Objects(SqliteConnection source)
        {
            using var cmd=source.CreateCommand();
            cmd.CommandText="SELECT type,name,COALESCE(sql,'') FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' AND type IN('table','index','view','trigger')";
            using var reader=cmd.ExecuteReader();var rows=new List<(string,string,string)>();
            while(reader.Read())rows.Add((reader.GetString(0),reader.GetString(1),reader.GetString(2)));
            return rows;
        }
        using var target=CrmStore.ExpectedSchema(version);
        var expected=Objects(target).ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var actual=Objects(db);
        using(var off=db.CreateCommand()){off.CommandText="PRAGMA foreign_keys=OFF";off.ExecuteNonQuery();}
        foreach(var type in new[]{"view","trigger","index","table"})
            foreach(var row in actual.Where(x=>x.Type==type && (!expected.TryGetValue(x.Name,out var want) || want.Sql!=x.Sql)))
                using(var cmd=db.CreateCommand()){cmd.CommandText="DROP "+type.ToUpperInvariant()+" "+row.Name;cmd.ExecuteNonQuery();}
        var have=Objects(db).Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
        foreach(var type in new[]{"table","index","trigger","view"})
            foreach(var row in Objects(target).Where(x=>x.Type==type && !have.Contains(x.Name)))
                using(var cmd=db.CreateCommand()){cmd.CommandText=row.Sql;cmd.ExecuteNonQuery();}
        using var stamp=db.CreateCommand();stamp.CommandText="PRAGMA user_version="+version;stamp.ExecuteNonQuery();
    }
}
