using WSNexus;

internal static class DeviceSwitchChecks
{
    // Run against a populated isolated workspace produced by the 1.0.7 native inbox check.
    internal static int Upgrade()
    {
        var store=new CrmStore(CrmQaWorkspace.Data,false);
        const string group="220011135@g.us";
        var old=Directory.GetFiles(store.BackupFolder,"pre-v27-*.db").Single();
        if(store.InspectBackup(old).Version!=26)throw new InvalidDataException("Expected original v26 backup.");
        foreach(var role in new[]{CrmStore.SupportInbox,CrmStore.VipInbox})
            if(store.RecentGroupTexts(role,group).Single()[1]!="群消息 "+role || store.GroupDraft(role,group)!="草稿 "+role)
                throw new InvalidDataException("Lost group history or draft");
        if(store.ClaimInboxIdentity("普通 A",new string('f',64)) || !store.ClaimInboxIdentity("普通 A",new string('a',64)))
            throw new InvalidDataException("Lost old login identity");
        CrmStore.TestReceiptDirectory=Path.Combine(CrmQaWorkspace.Root!,"receipts");
        store.Restore(old);
        if(store.InspectBackup(store.Backup()).Version!=27 || store.GroupDraft(CrmStore.VipInbox,group)!="草稿 "+CrmStore.VipInbox)
            throw new InvalidDataException("Restore did not migrate old backup");
        Console.WriteLine("PASS populated 1.0.7 upgrade, retained group history and drafts, login binding, v26 backup restore");
        return 0;
    }
    internal static int Run()
    {
        var store=new CrmStore(CrmQaWorkspace.Data,false);
        int checks=0;
        void Check(bool result,string name){
            if(!result)throw new InvalidOperationException(name);
            Console.WriteLine("PASS "+name);checks++;
        }
        const string first="专用 A",shared="91800000000@g.us",old="91800000001@g.us";
        var second=store.NewDeviceSeat("群组监控");
        var a=new string('a',64);
        var b=new string('b',64);
        var t=DateTimeOffset.UtcNow;
        Check(store.ResolveMonitorLogin(first,first,a)==first && store.ResolveMonitorLogin(second,second,b)==second &&
              store.Preference("ws.device.binding/"+first,"")=="monitor/"+a && store.Preference("ws.device.binding/"+second,"")=="monitor/"+b,"monitor login belongs to its original number");
        store.ReceiveMonitorDirectory(first,t,[new(shared,"旧号同群"),new(old,"旧群")]);
        store.SetGroupWatch(first,shared,true);
        store.ReceiveMonitorDirectory(second,t,[new(shared,"新号同群")]);
        Check(store.Groups(second,currentMonitor:true).Single()[3]=="新号同群" &&
              store.GroupWatches(second).Length==0,"new login has its own groups and watch selection");
        store.SetGroupWatch(second,shared,true);
        store.ReceiveMonitorDirectory(second,t.AddSeconds(2),[]);
        store.ReceiveMonitorDirectory(second,t.AddSeconds(1),[new(shared,"迟到的群")]);
        Check(store.Groups(second,currentMonitor:true).Length==0 && store.GroupWatches(second).Length==0 &&
              store.GroupWatches(first).Length==1,"empty and late directories cannot resurrect another login's groups");
        Check(store.Groups(second).Single()[3]=="新号同群","historical group stays available");
        store.ReceiveMonitorDirectory(second,t.AddSeconds(3),[new(shared,"重新加入")]);
        bool rejected=false;
        try{store.ReceiveMonitorDirectory(second,t.AddSeconds(4),[new(old,"无效的重复目录"),new(old,"重复")]);}
        catch(InvalidDataException){rejected=true;}
        Check(rejected && store.Groups(second,currentMonitor:true).Single()[0]==shared && store.GroupWatches(second).Length==0,"invalid directory rolls back and rejoining needs a new watch");
        foreach(string role in new[]{CrmStore.SupportInbox,CrmStore.VipInbox}){
            store.EnsureGroupInbox(role);
            var next=store.NewDeviceSeat(role);
            string stamp=new string(role==CrmStore.VipInbox?'e':'c',64),other=new string(role==CrmStore.VipInbox?'f':'d',64);
            Check(store.ClaimInboxIdentity(role,stamp) && !store.ClaimInboxIdentity(next,stamp) &&
                  store.ClaimInboxIdentity(next,other),role+" login isolation");
            foreach(string seat in new[]{role,next}){
                store.ReceiveGroupDirectory(seat,t,[new(shared,seat)]);
                store.SetGroupWatch(seat,shared,true);
                var token=store.GroupWatches(seat).Single()[1];
                store.StoreGroupText(seat,shared,token,"same-id","sender",seat,t.ToUnixTimeSeconds(),false,true);
                store.SaveGroupDraft(seat,shared,seat);
            }
            store.ReleaseInboxIdentity(role);
            Check(!store.ClaimInboxIdentity(role,b) && store.ClaimInboxIdentity(role,stamp) &&
                  store.RecentGroupTexts(next,shared).Single()[1]==next && store.GroupDraft(next,shared)==next &&
                  store.InboxGroups(next).Single()[3]=="1" && store.GroupDraft(role,shared)==role,role+" reconnect, unread, text and draft isolation");
        }
        Check(store.ClaimInboxIdentity("普通 A",a) && !store.ClaimInboxIdentity("普通 A",b),"private cannot replace owner");
        store.ReleaseInboxIdentity("普通 A");
        Check(!store.ClaimInboxIdentity("普通 A",b) && store.ClaimInboxIdentity("普通 A",a),"private cannot overwrite identity after unlink");
        CrmStore.TestReceiptDirectory=Path.Combine(CrmQaWorkspace.Root!,"receipts");
        var backup=store.Backup();
        Check(store.InspectBackup(backup).Version==27,"version 27 schema and encrypted backup");
        store.Restore(backup);
        Check(store.ResolveMonitorLogin(first,first,a)==first && store.Preference("ws.device.binding/"+first,"")=="monitor/"+a && store.GroupWatches(first).Length==1,"backup restore preserves identity and selection");
        var legacy=new CrmStore(Path.Combine(CrmQaWorkspace.Root!,"legacy-monitor"),false);
        legacy.SavePreference("ws.device.binding/"+first,"legacy/unverified");
        legacy.SavePreference("ws.groups.scope/"+first,"{\"Mode\":\"single\",\"Title\":\"原授权群\",\"Jid\":\"91800000000@g.us\",\"Members\":true}");
        legacy.AdoptLegacyMonitorDevice();
        var adopted=legacy.Preference(CrmStore.LegacyMonitorDevice,"");
        legacy.AdoptLegacyMonitorDevice();
        Check(adopted.Length>0 && legacy.Preference("ws.monitor.active","")==adopted &&
              legacy.Preference(CrmStore.LegacyMonitorDevice,"")==adopted && legacy.ResolveMonitorLogin(adopted,first,a)==adopted &&
              legacy.Preference("ws.device.binding/"+first,"")=="legacy/unverified","legacy device assigned once and old history locked");
        var scope=System.Text.Json.JsonDocument.Parse(legacy.Preference("ws.groups.scope/"+adopted,""));
        Check(scope.RootElement.GetProperty("Mode").GetString()=="single" && !scope.RootElement.GetProperty("Members").GetBoolean(),
              "legacy directory scope preserved without carrying forward member monitoring");
        var switched=store.ResolveMonitorLogin(first,first,new string('e',64));
        Check(switched!=first && store.MonitorStorageIdentity(switched)==first && store.MonitorStorageIdentity(first)!=first &&
              store.Groups(switched,currentMonitor:true).Length==0 && store.GroupWatches(switched).Length==0,
              "same QR position with a new phone opens an independent directory");
        Check(store.ResolveMonitorLogin(switched,first,new string('e',64))==switched &&
              store.ResolveMonitorLogin(switched,first,a)==first && store.GroupWatches(first).Length==1,
              "reconnecting the old phone restores its own directory without another seat");
        bool stale=false;
        try{store.ResolveMonitorLogin(switched,first,b);}catch(InvalidOperationException){stale=true;}
        Check(stale,"late login from a transferred device cannot overwrite the active phone");
        var replacement=store.BeginMonitorReplacement(first);
        Check(store.Preference("ws.paused/"+first,"0")=="0","opening QR keeps the existing monitor available");
        var paired=store.ResolveMonitorLogin(replacement,replacement,new string('9',64),out var paused);
        Check(paired==replacement && paused==first && store.Preference("ws.paused/"+first,"")=="1" &&
              store.GroupWatches(first).Length==1 && store.GroupWatches(replacement).Length==0,"only a verified replacement pauses its predecessor");
        Console.WriteLine($"{checks} account switch checks passed");
        return 0;
    }
}
