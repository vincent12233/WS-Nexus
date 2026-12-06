using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Data.Sqlite;

namespace WSNexus;

public sealed partial class AppShell
{
    private async Task CheckLedgerRecords(string docs)
    {
        var store=CrmStore.Current;var results=new List<string>();
        void Check(bool valid,string name){
            if(!valid)throw new InvalidOperationException(name);
            results.Add(name);File.WriteAllText(Path.Combine(docs,"ledger-check.json"),JsonSerializer.Serialize(results));
        }
        void Denies(Action action,string label){
            try{action();}catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or SqliteException){Check(true,label);return;}
            throw new InvalidOperationException("错误写入："+label);
        }
        static async Task Wait(Func<bool> ready,string name){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!ready()){if(timer.Elapsed.TotalSeconds>6)throw new TimeoutException(name);await Task.Delay(20);}
        }
        ContentDialog? Dialog(string title)=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).
            SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault(d=>Equals(d.Title,title));
        async Task<ContentDialog> Open(string title){
            await Wait(()=>Dialog(title) is {} dialog && Under<Button>(dialog).Any(b=>Equals(b.Content,dialog.PrimaryButtonText)) &&
                Under<ComboBox>(dialog).Any(b=>b.Header!=null),title);
            return Dialog(title)!;
        }
        static TextBox Input(ContentDialog d,string header)=>Under<TextBox>(d).Single(t=>Equals(t.Header,header));
        static ComboBox Choice(ContentDialog d,string header)=>Under<ComboBox>(d).Single(t=>Equals(t.Header,header));
        static void Press(DependencyObject root,string label)=>Invoke(Under<Button>(root).First(b=>Equals(b.Content,label)));
        static void Submit(ContentDialog d)=>Press(d,d.PrimaryButtonText);
        int owner=1;
        async Task<ContentDialog> Start(Section kind,bool exists=false){
            Customers.Navigate(kind);await Customers.DirectoryReady;
            Invoke((Button)Customers.FindName("NewEntryButton"));
            var picker=await Open("选择登记客户");
            var clients=Choice(picker,"关联主档");
            clients.SelectedItem=clients.Items.OfType<ComboBoxItem>().Single(i=>Equals(i.Tag,owner));
            Submit(picker);var label=LedgerCatalog.Name(kind);
            if(exists){var warning=await Open("已有"+label+"登记");Submit(warning);}
            var form=await Open(exists?"更新业务状态":label+"登记");
            await Wait(()=>Under<ComboBox>(form).Any(c=>Equals(c.Header,exists?"新状态":"业务状态")) && Under<TextBox>(form).Any(),label+"字段已显示");
            return form;
        }
        async Task Save(ContentDialog d){Submit(d);await Wait(()=>Dialog(d.Title.ToString()!)==null,"保存"+d.Title);}
        var today=DateTime.Today;
        NavigateModule("客户运营中心");
        var stock=await Start(Section.Stock);
        Input(stock,"标的代码").Text="QA-ABC";await Save(stock);
        var reference=store.Query("SELECT ref FROM entry WHERE detail='QA-ABC'").Single()[0];
        var first=store.FindEntry(reference)!;
        Check(first.CustomerId==owner && !store.Sheet(reference).Fields.ContainsKey("申报数量"),"按代码登记跟票，数量可后补");
        var second=store.Register(owner,Section.Stock,"QA-ABC","跟进中",today,null,"");
        Check(second!=reference,"同一客户同一标的多笔独立");
        Denies(()=>store.SaveEntry(owner,Section.Stock,"QA-ABC","跟进中",today,null,"",null,new(){["申报数量"]="12"},null,first,1),"数量无单位拒绝");
        store.SaveEntry(owner,Section.Stock,"QA-ABC","跟进中",today,null,"",null,new(){["申报数量"]="12",["单位"]="股"},null,first,1);
        Denies(()=>store.SaveEntry(owner,Section.Stock,"QA-ABC","已结束",today,null,"",null,new(){["申报数量"]="13",["单位"]="股"},null,first,2),"更正已有数量必须说明原因");
        var corrected=new Dictionary<string,string>{{"申报数量","13"},{"单位","股"},{"数量更正原因","客户更正"}};
        store.SaveEntry(owner,Section.Stock,"QA-ABC","已结束",today,null,"",null,corrected,null,first,2);
        Denies(()=>store.SaveEntry(owner,Section.Stock,"QA-ABC","跟进中",today,null,"",null,corrected,null,first,2),"过期修订无法覆盖");
        Check(store.History(owner).Any(r=>r[2].Contains(reference) && r[2].Contains("12 → 13") && r[2].Contains("客户更正")),"本单历史保存前后值和原因");
        var reg=await Start(Section.Registration);
        Input(reg,"活动或项目名称").Text="冬季活动";await Save(reg);
        var regRef=store.SingleLedgerRows(owner,Section.Registration).Single()[0];
        reg=await Start(Section.Registration,true);Check(Input(reg,"活动或项目名称").Text=="冬季活动","重复报名提示后打开原单");
        Choice(reg,"新状态").SelectedItem="已确认";Input(reg,"审核备注").Text="已核对";await Save(reg);
        Check(store.SingleLedgerRows(owner,Section.Registration).Single()[0]==regRef && store.FindEntry(regRef)!.Status=="已确认","报名复用编号且仅一条");
        Denies(()=>store.Register(owner,Section.Registration,"另一活动","待确认",today,null,""),"不同活动也不能新增第二条报名");
        var acct=await Start(Section.Account);
        Input(acct,"开户平台").Text="平台甲";Choice(acct,"资料状态").SelectedItem="待补";
        Input(acct,"新增待补项目（每行一项）").Text="表单\n签字";await Save(acct);
        var acctRef=store.SingleLedgerRows(owner,Section.Account).Single()[0];
        Check(store.ReadDirectory(Section.Account,"签字",0,0,0,50).Rows.Any(x=>x.Entry?.Reference==acctRef),"缺件可检索");
        acct=await Start(Section.Account,true);
        await Wait(()=>Under<CheckBox>(acct).Count(c=>Equals(c.Content,"签字") || Equals(c.Content,"表单"))==2,"两项独立缺件");
        foreach(var cb in Under<CheckBox>(acct).Where(c=>Equals(c.Content,"签字")||Equals(c.Content,"表单")))cb.IsChecked=true;
        Choice(acct,"新状态").SelectedItem="已开户";await Save(acct);
        Check(store.Sheet(acctRef).Fields["资料状态"]=="齐备" && !store.Sheet(acctRef).Fields.ContainsKey("待补项目"),"原开户单逐项补齐材料");
        Denies(()=>store.Register(owner,Section.Account,"平台乙","待办理",today,null,""),"跨平台不能新增第二条开户");

        var dep=await Start(Section.Deposit);Input(dep,"客户申报金额").Text="100";
        Choice(dep,"业务状态").SelectedItem="已核实";Input(dep,"已核实金额").Text="90";Input(dep,"差异原因").Text="部分到账";
        Submit(dep);
        try{await Wait(()=>Under<TextBlock>(dep).Any(t=>t.Text.Contains("至少提供一项")),"缺依据的原生错误提示");}
        catch(TimeoutException ex){throw new InvalidOperationException(string.Join(" | ",Under<TextBlock>(dep).Select(t=>t.Text).Where(t=>t.Length>0)),ex);}
        var count=store.SingleLedgerRows(owner,Section.Deposit).Length;
        Input(dep,"外部流水号").Text="TX-TEST";await Save(dep);
        var deposit=store.SingleLedgerRows(owner,Section.Deposit).Select(r=>store.FindEntry(r[0])!).Single(e=>store.Sheet(e.Reference).Fields.GetValueOrDefault("外部流水号")=="TX-TEST");
        Check(store.Sheet(deposit.Reference).Fields.GetValueOrDefault("关联开户")==acctRef,"新入金继承同客户唯一开户单");
        Denies(()=>store.Register(2,Section.Deposit,"跨客户关联","待核实",today,10,"USD",null,new(){["关联开户"]=acctRef}),"底层拒绝关联另一客户的开户单");
        Check(deposit.ConfirmedMinor==9000 && deposit.AmountMinor==10000,"仅流水号可核实且差异独立保存");
        Denies(()=>store.Register(owner,Section.Deposit,"无依据","已核实",today,10,"USD",10),"服务层拒绝无任何依据的核实");
        Denies(()=>store.Register(owner,Section.Deposit,"差异","已核实",today,10,"USD",8,new(){["外部流水号"]="TX-2"}),"金额差异必须说明原因");
        Denies(()=>store.Register(owner,Section.Deposit,"重复","待核实",today,10,"USD",null,new(){["外部流水号"]="tx-test"}),"重复外部流水号需核对");
        var proofPath=Path.Combine(CrmQaWorkspace.Data,"测试凭证.png");
        byte[] bytes=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAEUlEQVR4nGNQKJiAFTEMLQkABmxIAWPp+JsAAAAASUVORK5CYII=");
        File.WriteAllBytes(proofPath,bytes);
        var pick=LedgerEditor.PickProof;
        try{
            LedgerEditor.PickProof=()=>Task.FromResult<string?>(proofPath);
            dep=await Start(Section.Deposit);Input(dep,"客户申报金额").Text="10";
            Choice(dep,"业务状态").SelectedItem="已核实";Input(dep,"已核实金额").Text="10";
            Press(dep,"选择本地凭证");await Wait(()=>Under<Button>(dep).Any(b=>Equals(b.Content,"查看凭证") && b.IsEnabled),"凭证已选择");
            Press(dep,"查看凭证");await Wait(()=>Under<Image>(dep).Any(i=>i.Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage),"凭证预览");
            await Save(dep);
        }finally{LedgerEditor.PickProof=pick;}
        var proofRef=store.SingleLedgerRows(owner,Section.Deposit).Single(r=>store.Sheet(r[0]).ProofName=="测试凭证.png")[0];
        Check(store.ProofBytes(proofRef).SequenceEqual(bytes) && store.SingleLedgerRows(owner,Section.Deposit).Length==count+2,"仅凭证可核实，多笔入金独立存储");
        Check(store.ReadDirectory(Section.Deposit,"tx-test",0,0,0,50,ledgerState:"已核实").Rows.Single().Entry?.Reference==deposit.Reference,"外部流水号与状态组合检索");
        Check(store.ReadDirectory(Section.Registration,"冬季活动",0,0,0,50,ledgerState:"已确认").Total==1,"活动与审核状态组合筛选计数");
        var snapshot=store.Backup();var info=store.InspectBackup(snapshot);store.Restore(snapshot,info);
        Check(info.Version==CrmStore.CurrentVersion && store.ProofBytes(proofRef).SequenceEqual(bytes),"加密快照恢复保留台账和凭证");
        var folder=Path.Combine(CrmQaWorkspace.Data,"v9-ledgers");
        var oldStore=new CrmStore(folder);
        var password=Convert.ToHexString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(folder,"workspace.key")),null,System.Security.Cryptography.DataProtectionScope.CurrentUser));
        using(var old=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=oldStore.DatabasePath,Password=password,Pooling=false}.ToString())){
            old.Open();using var cmd=old.CreateCommand();
            cmd.CommandText="DROP TRIGGER ledger_single; DROP TRIGGER ledger_owner; DROP TABLE task_entry; DROP TABLE suggestion_context; DROP INDEX msg_conversation_time; DROP TABLE history_entry; DROP TABLE ledger_proof; DROP TABLE ledger_sheet; DROP INDEX entry_owner_kind; PRAGMA user_version=9; INSERT INTO entry(ref,customer_id,kind,day,status,detail) VALUES('OLD-A',1,4,'2025-01-01','已取消','历史活动甲'),('OLD-B',1,4,'2025-02-01','待确认','历史活动乙')";
            cmd.ExecuteNonQuery();
        }
        var migrated=new CrmStore(folder);
        Check(migrated.SingleLedgerRows(1,Section.Registration).Length==2 && migrated.InspectBackup(Directory.GetFiles(migrated.BackupFolder,"pre-v10-*.db").Single()).Version==9,"v9 升级前生成加密快照并保留历史重复登记");
        Denies(()=>migrated.Register(1,Section.Registration,"新增","待确认",today,null,""),"历史重复客户禁止继续新增报名");
        bool TryAccount(){try{migrated.Register(1,Section.Account,"并发平台","待办理",today,null,"");return true;}catch(SqliteException e) when(e.SqliteErrorCode==19){return false;}}
        var attempts=await Task.WhenAll(Task.Run(TryAccount),Task.Run(TryAccount));
        Check(attempts.Count(x=>x)==1 && migrated.SingleLedgerRows(1,Section.Account).Length==1,"并发建立开户仅成功一次");
        Customers.Navigate(Section.Deposit);Customers.RefreshDirectory();await Customers.DirectoryReady;
        await CaptureCenter(Path.Combine(docs,"入金台账.png"));
    }
}
