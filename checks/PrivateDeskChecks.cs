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
        Test(Refuses(()=>store.AcceptPrivateText(a,q,"wrong","outside scope",false,t)) && Refuses(()=>store.AllowPrivatePeer(special,p)),
            "unspecified peer and dedicated account blocked");
        store.SetAutoPrivate(b,true);
        Test(store.AcceptPrivateText(b,q,"new","新的会话",false,t)==1 && store.PrivateThreads().Count(x=>x.Account==b)==2 &&
            !store.PrivatePeers(a).Contains(q),"automatic discovery applies only to its owner");
        store.SetAccountEnabled(b,false);
        Test(!store.PrivateThreads().Any(x=>x.Account==b) && Refuses(()=>store.CheckPrivatePeer(b,p)),"disabled account cannot send or appear in unified inbox");
        Test(store.Query("SELECT COUNT(*) FROM suggestion WHERE value='3'")[0][0]!="0","conversation analysis consumes the same collected messages");
        var contact=new CrmStore.RemoteThread(q,"合成来信",t);
        var text=new CrmStore.RemoteText(q,"history-1","合成历史",false,t);
        store.AcceptPrivateHistory(a,[contact],[text]);
        Test(store.PrivateSyncCounts(a)[0]=="0","no directory persistence without explicit owner permission");
        store.EnableAccountHistory(a);
        store.AcceptPrivateHistory(a,[contact],[text]);store.AcceptPrivateHistory(a,[contact],[text]);
        Test(store.PrivateSyncCounts(a)[0]=="1" && store.PrivateTimeline(a,q,5).Length==1 &&
            store.PrivateThreads().Single(x=>x.Account==a && x.Phone==q).Title=="合成来信","history batch creates named account-scoped thread; replay is idempotent");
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
        return 0;
    }
}
