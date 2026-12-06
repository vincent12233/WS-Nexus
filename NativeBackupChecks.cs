using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WSNexus;

public sealed partial class AppShell
{
    internal static string RestoreProof(CrmStore store)
    {
        var snapshot=System.Text.Json.JsonSerializer.Serialize(new{store.WorkspaceId,store.WorkspaceKind,
            customers=store.Customers(),entries=store.Entries(),tasks=store.Query("SELECT * FROM task ORDER BY id")});
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(snapshot)));
    }
    private async Task CheckBackupScreen(Action<bool,string> check)
    {
        NavigateModule("数据中心");
        var tabs=(StackPanel)Operations.FindName("Tabs");
        tabs.Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>().Single(x=>Equals(x.Content,"加密备份")).IsChecked=true;
        var store=CrmStore.Current;
        var list=(ListView)Operations.FindName("Items");
        var bar=(CommandBar)Operations.FindName("Commands");
        var feedback=(InfoBar)Operations.FindName("Feedback");
        void Click(string label)=>Invoke(bar.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label==label));
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<ContentDialog>(p.Child)).FirstOrDefault();
        async Task Until(Func<bool> condition)
        {
            var deadline=DateTime.UtcNow.AddSeconds(10);
            while(!condition()){if(DateTime.UtcNow>deadline)throw new TimeoutException("备份界面："+feedback.Message);await Task.Delay(20);}
        }
        async Task Respond(string label)
        {
            await Until(()=>Dialog()!=null && Under<Button>(Dialog()!).Any(b=>Equals(b.Content,label)));
            Invoke(Under<Button>(Dialog()!).First(b=>Equals(b.Content,label)));
        }
        Click("创建备份");await Until(()=>!Operations.IsWorking && list.Items.Count>0);
        var selected=list.Items.OfType<ActivityItem>().First();list.SelectedItem=selected;
        check(File.Exists(selected.Key),"原生创建并选择已校验备份");
        store.AddCustomer("+12025559888","恢复后应撤销");
        Click("还原选中备份");await Until(()=>Equals(Dialog()?.Title,"还原到所选备份") && Under<TextBlock>(Dialog()!).Any(t=>t.Text.Contains("SHA-256")));
        check(Under<TextBlock>(Dialog()!).Any(t=>t.Text.Contains(store.WorkspaceId) && t.Text.Contains("SHA-256")),"确认框显示目标身份、来源和完整性指纹");
        await Respond("取消");await Until(()=>!Operations.IsWorking);
        check(store.Query("SELECT 1 FROM customer WHERE phone='+12025559888'").Length==1,"取消还原保留修改");
        list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key==selected.Key);
        Click("还原选中备份");await Respond("还原");await Until(()=>!Operations.IsWorking);
        check(store.Query("SELECT 1 FROM customer WHERE phone='+12025559888'").Length==0,"确认还原恢复备份时的数据");
        var folder=Path.GetDirectoryName(store.DatabasePath)!;
        check(new CrmStore(folder,true).Query("SELECT 1 FROM customer WHERE phone='+12025559888'").Length==0,"关闭连接并重新打开后数据一致");
        foreach(string test in new[]{"损坏","未来版本"}){
            var path=Path.Combine(store.BackupFolder,test+".db");File.Copy(selected.Key,path);
            if(test=="损坏")File.WriteAllBytes(path,new byte[]{1,2,3});
            else{
                var key=System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(folder,"workspace.key")),null,System.Security.Cryptography.DataProtectionScope.CurrentUser);
                using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Password=Convert.ToHexString(key),Pooling=false}.ToString());
                db.Open();using var command=db.CreateCommand();command.CommandText="PRAGMA user_version=999";command.ExecuteNonQuery();
            }
            Operations.Display("数据中心");
            list.SelectedItem=list.Items.OfType<ActivityItem>().Single(x=>x.Key==path);
            int before=store.Customers().Length;Click("还原选中备份");await Until(()=>!Operations.IsWorking);
            check(feedback.IsOpen && feedback.Severity==InfoBarSeverity.Error && store.Customers().Length==before,test+"备份被原生还原入口拒绝");
        }
        var ordinary=new CrmStore(Path.Combine(folder,"ordinary-fixture"),false);
        var portable=Path.Combine(folder,"普通.wsbackup");const string secret="backup-test-fixture";
        ordinary.ExportPortable(portable,secret);
        var picker=Operations.PickRestoreFile;
        try{
            Operations.PickRestoreFile=()=>Task.FromResult<string?>(portable);
            Click("恢复换机包");await Until(()=>Dialog()!=null && Under<PasswordBox>(Dialog()!).Any());
            Under<PasswordBox>(Dialog()!).Single().Password=secret;await Respond("校验来源");await Until(()=>!Operations.IsWorking);
            check(feedback.Severity==InfoBarSeverity.Error && feedback.Message.Contains("不兼容"),"原生换机入口拒绝普通包恢复到演示库");
            store.ExportPortable(portable,secret);
            store.AddCustomer("+12025559887","换机还原后应撤销");
            Click("恢复换机包");await Until(()=>Dialog()!=null && Under<PasswordBox>(Dialog()!).Any());
            Under<PasswordBox>(Dialog()!).Single().Password=secret;await Respond("校验来源");await Respond("确认恢复");await Until(()=>!Operations.IsWorking);
            check(store.Query("SELECT 1 FROM customer WHERE phone='+12025559887'").Length==0,"原生加密资料包经来源确认后恢复成功");
        }finally{Operations.PickRestoreFile=picker;}
        var normalFolder=Path.Combine(folder,"restart-ordinary");
        var normal=new CrmStore(normalFolder,false);
        normal.AddCustomer("+12025559912","普通工作区保留客户");
        store.ExportPortable(Path.Combine(normalFolder,"demo-fixture.wsbackup"),secret);
        File.WriteAllText(Path.Combine(normalFolder,"restart-proof.txt"),RestoreProof(normal));
        async Task<int> Restart(string path,string mode){
            var start=new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!){WorkingDirectory=path,UseShellExecute=false,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden};
            foreach(var argument in new[]{"--ui-check",mode,"--qa-workspace",CrmQaWorkspace.Root!,"--qa-id",CrmQaWorkspace.Identity!})start.ArgumentList.Add(argument);
            start.Environment["WSNEXUS_QA_ONLY"]="1";
            using var child=System.Diagnostics.Process.Start(start)!;
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            if(child.ExitCode!=0){
                var error=Path.Combine(path,"docs","design","preview-error.txt");
                throw new InvalidOperationException(mode+"："+(File.Exists(error)?File.ReadAllText(error):child.ExitCode.ToString()));
            }
            return child.ExitCode;
        }
        check(await Restart(normalFolder,"--verify-ordinary-restore")==0,"普通工作区原生入口拒绝演示换机包且保留原数据");
        File.WriteAllText(Path.Combine(folder,"restart-proof.txt"),RestoreProof(store));
        check(await Restart(folder,"--verify-restored-fixture")==0,"独立原生进程重启后客户、台账、任务与身份指纹一致");
    }
    internal async Task CheckOrdinaryRestore(string folder)
    {
        var store=CrmStore.Current;
        if(store.WorkspaceKind!="普通")throw new InvalidOperationException("需要普通测试库");
        NavigateModule("数据中心");
        var tabs=(StackPanel)Operations.FindName("Tabs");
        tabs.Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>().Single(x=>Equals(x.Content,"加密备份")).IsChecked=true;
        Operations.PickRestoreFile=()=>Task.FromResult<string?>(Path.Combine(folder,"demo-fixture.wsbackup"));
        var bar=(CommandBar)Operations.FindName("Commands");
        Invoke(bar.PrimaryCommands.OfType<AppBarButton>().Single(b=>b.Label=="恢复换机包"));
        var until=DateTime.UtcNow.AddSeconds(10);
        PasswordBox? pass=null;
        while(pass==null && DateTime.UtcNow<until){await NextPaint();pass=VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<PasswordBox>(p.Child)).FirstOrDefault();}
        if(pass==null)throw new TimeoutException("资料包口令界面");
        pass.Password="backup-test-fixture";
        Invoke(VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).SelectMany(p=>Under<Button>(p.Child)).Single(b=>Equals(b.Content,"校验来源")));
        while(Operations.IsWorking && DateTime.UtcNow<until)await NextPaint();
        var feedback=(InfoBar)Operations.FindName("Feedback");
        if(Operations.IsWorking || !feedback.IsOpen || feedback.Severity!=InfoBarSeverity.Error || !feedback.Message.Contains("不兼容") ||
            RestoreProof(store)!=File.ReadAllText(Path.Combine(folder,"restart-proof.txt")))throw new InvalidOperationException("跨类型原生拒绝验证："+feedback.Message);
    }
}
