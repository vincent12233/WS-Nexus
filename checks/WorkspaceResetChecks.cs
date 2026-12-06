using WSNexus;

internal static class WorkspaceResetChecks
{
    internal static int PrepareUi(){
        if(File.Exists(Path.Combine(CrmQaWorkspace.Data,"workspace.db")))return 1;
        var db=new CrmStore(CrmQaWorkspace.Data,false);
        db.AddCustomer("+12025550134","待清空");
        db.AllowPrivatePeer("普通 A","+12025550134");
        db.AcceptPrivateText("普通 A","+12025550134","ui","合成消息",false,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
        return 0;
    }

    internal static int VerifyUi(string expected){
        var db=new CrmStore(CrmQaWorkspace.Data,false);
        var names=db.Customers();
        bool full=names.Any(c=>c.Name=="待清空") && db.PrivateTimeline("普通 A","+12025550134",5).Length==1;
        bool empty=names.Length==0 && db.Query("SELECT count(*) FROM message")[0][0]=="0" && db.PrivatePeers("普通 A").Length==0;
        return (expected=="full"?full:empty)?0:1;
    }

    internal static int Run(){
        var root=CrmQaWorkspace.Root??throw new InvalidOperationException();
        CrmStore.TestReceiptDirectory=Path.Combine(root,"test-receipts");
        var store=new CrmStore(CrmQaWorkspace.Data,false);
        var stale=new CrmStore(CrmQaWorkspace.Data,false);
        var other=new CrmStore(Path.Combine(root,"other"),false);
        const string p="+12025550134",a="普通 A",g="220033333@g.us";
        other.AddCustomer(p,"其他工作区");
        store.AddCustomer(p,"待清空");
        store.AllowPrivatePeer(a,p);store.AcceptPrivateText(a,p,"test","合成消息",false,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),true);
        store.SaveDraft(a,p,"草稿");
        store.ReceiveMonitorDirectory("专用 A",DateTimeOffset.UtcNow,[new(g,"合成群")]);
        store.SetGroupWatch("专用 A",g,true);
        var backup=store.Backup();var digest=store.InspectBackup(backup).Digest;
        string before=store.RuntimeIdentity;
        void Check(bool ok,string name){if(!ok)throw new InvalidDataException(name);Console.WriteLine("PASS "+name);}
        bool Reject(Action action){try{action();return false;}catch(InvalidOperationException){return true;}catch(IOException){return true;}}
        Check(Reject(()=>store.ResetWorkspace(before,"删除")) && Reject(()=>store.ResetWorkspace(other.RuntimeIdentity,CrmStore.ResetPhrase)) &&
              store.PrivateTimeline(a,p,5).Length==1,"wrong phrase and wrong workspace preserve data");
        using(var open=File.Open(store.DatabasePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            Check(Reject(()=>store.ResetWorkspace(before,CrmStore.ResetPhrase)),"in-use database refuses replacement");
        }
        var oldBackups=Directory.GetFiles(store.BackupFolder);
        store.ResetWorkspace(before,CrmStore.ResetPhrase,true);
        Check(Directory.GetFiles(store.BackupFolder).Except(oldBackups).Count()==1,"optional backup created on confirmation");
        var reopened=new CrmStore(CrmQaWorkspace.Data,false);
        var clean=new CrmStore(Path.Combine(root,"baseline"),false);
        var names=clean.Query("SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name");
        foreach(var r in names){
            if(r[0]=="workspace_origin")continue;
            var sql="SELECT * FROM \""+r[0].Replace("\"","\"\"")+"\""+(r[0]=="preference"?" WHERE name<>'workspace.reset.generation'":"");
            Check(reopened.Query(sql).Select(x=>System.Text.Json.JsonSerializer.Serialize(x)).Order().SequenceEqual(
                clean.Query(sql).Select(x=>System.Text.Json.JsonSerializer.Serialize(x)).Order()),r[0]+" matches empty workspace");
        }
        Check(reopened.WorkspaceId==store.WorkspaceId && reopened.RuntimeIdentity==store.RuntimeIdentity && before!=reopened.RuntimeIdentity,"fresh runtime identity persists");
        Check(other.Customers().Single().Name=="其他工作区" && reopened.InspectBackup(backup).Digest==digest,"other workspace and backup retained");
        Check(Reject(()=>stale.SavePreference("stale","1")) && Reject(()=>store.ResetWorkspace(before,CrmStore.ResetPhrase)),"stale writer and repeated confirmation rejected");
        reopened.Restore(backup);
        Check(reopened.PrivateTimeline(a,p,5).Length==1 && reopened.RuntimeIdentity==new CrmStore(CrmQaWorkspace.Data,false).RuntimeIdentity,"explicit backup restore works after reset");
        return 0;
    }
}
