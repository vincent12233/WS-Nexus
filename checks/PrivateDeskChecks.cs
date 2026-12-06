using WSNexus;
internal static class PrivateDeskChecks
{
    internal static int Run()
    {
        var store=new CrmStore(CrmQaWorkspace.Data,false);
        const string a="普通 A",b="普通 B",special="专用 A",p="+12025550121",q="+12025550122";
        long t=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        void Test(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        bool Refuses(Action test){try{test();return false;}catch(InvalidOperationException){return true;}}
        Test(!store.AutoPrivate(a) && !store.AutoPrivate(b),"new accounts default to scoped conversations");
        store.AllowPrivatePeer(a,p);store.AllowPrivatePeer(b,p);
        Test(store.AcceptPrivateText(a,p,"shared","你投资多久了",true,t)==1 &&
             store.AcceptPrivateText(b,p,"shared","B 的消息",false,t)==1,"identical contact and ID on two accounts stay separate");
        Test(store.AcceptPrivateText(a,p,"reply","3年",false,t+1)==1 && store.AcceptPrivateText(a,p,"reply","3年",false,t+1)==0,"history and new-message overlap deduplicated");
        Test(store.PrivateThreads().Length==2 && store.PrivateTimeline(a,p,10).Select(x=>x.Body).SequenceEqual(new[]{"你投资多久了","3年"}) &&
             store.PrivateTimeline(b,p,10).Single().Body=="B 的消息","unified inbox keeps both account-specific timelines and directions");
        Test(store.PrivateAnchor(a,p)!=null && store.PrivateAnchor(b,p)!=null,"history anchor available per account and peer");
        Test(store.AcceptPrivateText(a,q,"incoming","新的来信",false,t,true)==1 &&
             store.PrivateThreads().Any(x=>x.Account==a && x.Phone==q && x.NeedsReply) &&
             store.Query("SELECT count(*) FROM customer WHERE phone=$p0",q)[0][0]=="0" &&
             Refuses(()=>store.AllowPrivatePeer(special,p)),
            "incoming from an unknown number opens a conversation row without creating a profile");
        Test(store.PrivateThreads().Single(x=>x.Account==a && x.Phone==q) is {Unread:1,Outgoing:false} &&
             store.UnreadCounts().Any(u=>u.Account==a && u.Peer==q && u.Count==1),
            "new incoming message shows one unread count for the rail");
        var seen=store.UnreadCounts().Single(u=>u.Account==a && u.Peer==q);
        var receipts=store.ReadPrivateThrough(a,q,seen.Through);
        Test(receipts.SequenceEqual(new[]{"incoming"}) &&
             store.PrivateThreads().Single(x=>x.Account==a && x.Phone==q).Unread==0 && store.UnreadCounts().All(u=>u.Peer!=q),
            "opening the conversation clears its unread and returns the WhatsApp key for the phone");
        const string many="+12025550124";
        for(int i=0;i<150;i++)store.AcceptPrivateText(a,many,"bulk"+i,"未读 "+i,false,t+i,true);
        var manySeen=store.UnreadCounts().Single(u=>u.Account==a && u.Peer==many);
        var manyKeys=store.ReadPrivateThrough(a,many,manySeen.Through);
        Test(manyKeys.Length==150 && manyKeys.Distinct().Count()==150 && manyKeys.Contains("bulk0") && manyKeys.Contains("bulk149") &&
             store.UnreadCounts().All(u=>u.Peer!=many),
            "every unread message past the first hundred returns its WhatsApp key");
        Test(store.PendingReads(a,many).SequenceEqual(manyKeys) && store.PendingReadPeers(a).Contains(many) &&
             !store.PendingReadPeers(b).Contains(many),
            "reading a conversation queues every receipt in the same commit, scoped to its account");
        store.DropPendingReads(a,many,manyKeys);
        Test(store.PendingReads(a,many).Length==0 && store.PendingReadPeers(a).All(p=>p!=many),
            "acknowledging the whole queue removes the pending receipt");
        store.AddPendingReads(a,many,new[]{"k1","k2","k2",""});
        store.AddPendingReads(a,many,new[]{"k3","k1"});
        Test(store.PendingReads(a,many).SequenceEqual(new[]{"k1","k2","k3"}) &&
             store.PendingReadPeers(a).Contains(many) && !store.PendingReadPeers(b).Contains(many),
            "pending read receipts merge, deduplicate and stay with their account");
        store.DropPendingReads(a,many,new[]{"k1","k3"});
        Test(store.PendingReads(a,many).SequenceEqual(new[]{"k2"}),"an acknowledged batch leaves the rest queued");
        store.DropPendingReads(a,many,new[]{"k2"});
        Test(store.PendingReads(a,many).Length==0 && store.PendingReadPeers(a).All(p=>p!=many),
            "an empty queue removes the pending receipt");
        // Closing and reopening the application must keep the unconfirmed receipts on disk.
        store.AddPendingReads(a,q,new[]{"restart-1","restart-2"});
        var reopened=new CrmStore(CrmQaWorkspace.Data,false);
        var persisted=reopened.PendingReads(a,q);
        Test(persisted.Contains("restart-1") && persisted.Contains("restart-2"),
            "queued receipts survive closing and reopening the application");
        reopened.DropPendingReads(a,q,persisted);
        // 250 receipts leave in three batches; the local queue only shrinks after each confirmation.
        store.AddPendingReads(a,many,Enumerable.Range(0,250).Select(i=>"r"+i).ToArray());
        var sent=new List<int>();
        int remaining=CrmStore.DrainReadQueue(
            ()=>store.PendingReads(a,many),
            batch=>{sent.Add(batch.Length);return Task.FromResult(true);},
            batch=>store.DropPendingReads(a,many,batch),
            ()=>true).GetAwaiter().GetResult();
        Test(sent.SequenceEqual(new[]{100,100,50}) && remaining==0 && store.PendingReads(a,many).Length==0,
            "250 unread receipts are sent as 100, 100 and 50 and the queue ends empty");
        // The second batch is not confirmed, so only the first hundred may be removed.
        store.AddPendingReads(a,many,Enumerable.Range(0,250).Select(i=>"f"+i).ToArray());
        int attempts=0;
        int left=CrmStore.DrainReadQueue(
            ()=>store.PendingReads(a,many),
            batch=>{attempts++;return Task.FromResult(attempts<2);},
            batch=>store.DropPendingReads(a,many,batch),
            ()=>true).GetAwaiter().GetResult();
        Test(attempts==2 && left==150 && store.PendingReads(a,many).Length==150 && store.PendingReads(a,many)[0]=="f100",
            "a failed middle batch removes only the confirmed batch and keeps the rest queued");
        store.DropPendingReads(a,many,store.PendingReads(a,many));
        // A lost confirmation must never drop the batch it belonged to.
        store.AddPendingReads(a,many,new[]{"lost1","lost2"});
        int unconfirmed=CrmStore.DrainReadQueue(
            ()=>store.PendingReads(a,many),
            _=>Task.FromResult(false),
            batch=>store.DropPendingReads(a,many,batch),
            ()=>true).GetAwaiter().GetResult();
        Test(unconfirmed==2 && store.PendingReads(a,many).SequenceEqual(new[]{"lost1","lost2"}),
            "a batch without confirmation is never removed from the queue");
        store.DropPendingReads(a,many,new[]{"lost1","lost2"});
        // The same contact under two accounts must keep two independent receipt queues.
        store.AddPendingReads(a,p,new[]{"A-only"});
        store.AddPendingReads(b,p,new[]{"B-only"});
        Test(store.PendingReads(a,p).SequenceEqual(new[]{"A-only"}) && store.PendingReads(b,p).SequenceEqual(new[]{"B-only"}),
            "the same contact under two accounts keeps separate receipt queues");
        store.DropPendingReads(a,p,new[]{"A-only"});
        Test(store.PendingReads(b,p).SequenceEqual(new[]{"B-only"}),
            "clearing one account's receipt leaves the other account untouched");
        store.DropPendingReads(b,p,new[]{"B-only"});
        // A message received after the read snapshot keeps its own unread state.
        const string live="+12025550126";
        store.AcceptPrivateText(a,live,"old","读到这里",false,t,true);
        var liveSeen=store.UnreadCounts().Single(u=>u.Account==a && u.Peer==live);
        store.ReadPrivateThrough(a,live,liveSeen.Through);
        store.AcceptPrivateText(a,live,"after","阅读时新到",false,t+5,true);
        Test(store.UnreadCounts().Single(u=>u.Account==a && u.Peer==live) is {Count:1} &&
             store.PendingReads(a,live).SequenceEqual(new[]{"old"}),
            "a message that arrives after the read snapshot keeps its unread state");
        store.DropPendingReads(a,live,new[]{"old"});
        Test(store.AcceptPrivateText(a,q,"reply","我已经收到",true,t+1)==1 &&
             store.PrivateThreads().Single(x=>x.Account==a && x.Phone==q) is {Outgoing:true,NeedsReply:false,Summary:"我已经收到"},
            "rail marks the latest message as sent by the assistant");
        store.SaveDraft(a,q,"还没发出的草稿");
        Test(store.PrivateThreads().Single(x=>x.Account==a && x.Phone==q) is {HasDraft:true,Summary:"我已经收到"},
            "a local draft never hides the latest customer message");
        const string q2="+12025550123";
        Test(Refuses(()=>store.AcceptPrivateText(b,q2,"out","主动外发",true,t)) &&
             !store.PrivateThreads().Any(x=>x.Account==b && x.Phone==q2),
            "sending to an unknown number stays blocked before automatic discovery is enabled");
        store.SetAutoPrivate(b,true);
        Test(store.AcceptPrivateText(b,q2,"out","主动外发",true,t)==1 && store.PrivateThreads().Count(x=>x.Account==b)==2 &&
            !store.PrivatePeers(a).Contains(q2),"automatic discovery opens new numbers only for its owner");
        store.SetAccountEnabled(b,false);
        Test(!store.PrivateThreads().Any(x=>x.Account==b) && Refuses(()=>store.CheckPrivatePeer(b,p)),"disabled account cannot send or appear in unified inbox");
        Test(store.Query("SELECT COUNT(*) FROM suggestion WHERE value='3'")[0][0]!="0","conversation analysis consumes the same collected messages");
        const string q3="+12025550125";
        var contact=new CrmStore.RemoteThread(q3,"合成来信",t);
        var text=new CrmStore.RemoteText(q3,"history-1","合成历史",false,t);
        store.AcceptPrivateHistory(a,[contact],[text]);
        Test(store.PrivateSyncCounts(a)[0]=="0","no directory persistence without explicit owner permission");
        store.EnableAccountHistory(a);
        store.AcceptPrivateHistory(a,[contact],[text]);store.AcceptPrivateHistory(a,[contact],[text]);
        Test(store.PrivateSyncCounts(a)[0]=="1" && store.PrivateTimeline(a,q3,5).Length==1 &&
            store.PrivateThreads().Single(x=>x.Account==a && x.Phone==q3).Title=="合成来信","history batch creates named account-scoped thread; replay is idempotent");
        store.SetAutoPrivate(a,false);
        store.AcceptPrivateHistory(a,[new("+12025550127","未授权",t)],[]);
        Test(store.PrivateSyncCounts(a)[0]=="1","turning capture off also blocks in-flight history batches");
        store.SetAccountEnabled(b,true);
        for(int i=0;i<83;i++)store.AcceptPrivateText(a,p,"search-"+i,"追加记录 "+i,true,t+10+i);
        Test(!store.PrivateTimeline(a,p,80).Any(m=>m.Body=="3年") &&
             store.FindPrivateMessages(a,p,"3年",10).Single().Body=="3年" &&
             store.FindPrivateMessages(b,p,"3年",10).Length==0,"search includes older pages and isolates identical peers");
        Test(store.FindPrivateMessages(a,p,"%",5).Length==0 && Refuses(()=>store.FindPrivateMessages(special,p,"追加",5)),
            "search handles literal characters and checks private access");
        store.SaveDraft(a,p,"待发内容");
        Test(store.PrivateThreads().Single(x=>x.Account==a && x.Phone==p) is {HasDraft:true,NeedsReply:false} &&
             store.PrivateThreads().Single(x=>x.Account==b && x.Phone==p) is {HasDraft:false,NeedsReply:true},"draft and last-incoming filters respect account and direction");
        store.AddReplyPhrase(a,"收到，谢谢。");store.AddReplyPhrase(a,"收到，谢谢。");
        var phrase=store.ReplyPhrases(a).Single();
        Test(store.ReplyPhrases(b).Length==0 && Refuses(()=>store.RemoveReplyPhrase(b,phrase.Key)) &&
             Refuses(()=>store.AddReplyPhrase(special,"不可用")),"saved replies are deduplicated and account-scoped");
        store.RemoveReplyPhrase(a,phrase.Key);
        Test(store.ReplyPhrases(a).Length==0,"remove only the selected local reply");
        long pending=store.DialoguePendingThrough(a,p);
        Test(pending>0 && store.DialogueAnalyzedThrough(a,p)==0,"automatic dialogue analysis starts from an empty watermark");
        store.MarkDialogueAnalyzed(a,p,pending);
        Test(store.DialogueAnalyzedThrough(a,p)==pending,"automatic dialogue analysis remembers the analyzed tail");
        return 0;
    }
}
