using WSNexus;
internal static class WsMembersChecks
{
    private static void CheckCrossJoins(CrmStore store,string a,DateTimeOffset t,Action<bool,string> check)
    {
        const string p="+12025550111",old="team-1",next="team-2",third="team-3",b="专用 B";
        store.ReceiveGroupDirectory(a,t,[new(old,"一群"),new(next,"二群"),new(third,"三群")]);
        void Event(string owner,string group,string source,int sec,string kind="进群")=>
            store.ReceiveMember(new(owner,group,source,p,kind,t.AddSeconds(sec)));
        int Notices(string key)=>int.Parse(store.Query("SELECT COUNT(*) FROM member_notice WHERE account=$p0 AND event_id=$p1",a,key)[0][0]);
        string[] Others(string key)=>store.Query("SELECT other_groups FROM cross_join_notice WHERE account=$p0 AND event_id=$p1",a,key).Select(x=>x[0]).ToArray();
        Event(b,third,"different-account",1);Event(a,old,"first-in-account",2);
        check(Others("first-in-account").Length==0,"another account never qualifies as an existing group");
        Event(a,next,"second-in-account",3);Event(a,next,"second-in-account",3);Event(a,next,"already-here",4);
        check(Others("second-in-account").SequenceEqual(new[]{"一群"}) && Notices("already-here")==0 &&
              store.Query("SELECT id FROM customer WHERE phone=$p0",p).Length==1,"one customer and one cross-group notice for a new relationship");
        Event(a,third,"third-in-account",5);
        check(Others("third-in-account").Single().Contains("一群") && Others("third-in-account").Single().Contains("二群"),"three simultaneous groups include both former groups");
        var sent=store.TakeMemberAlerts().Where(x=>x.Alert.Kind=="cross-join" && x.Alert.Record is "second-in-account" or "third-in-account").ToArray();
        check(sent.Length==2 && sent.Any(x=>x.Alert.Group==next && x.Alert.Label.Contains("二群") && x.Alert.Label.Contains("一群")) &&
              store.TakeMemberAlerts().Length==0,"desktop delivery keeps each flagged event and consumes it once");
        Event(a,old,"exit-one",6,"退群");Event(a,next,"exit-two",7,"退群");Event(a,third,"exit-three",8,"退群");Event(a,next,"no-active-others",9);
        check(Others("no-active-others").Length==0 && Others("second-in-account").Single()=="一群","departed groups do not trigger new warnings; past evidence stays intact");
        store.ChangeGroupExclusions(a,[p],true);
        check(!store.TakeMemberAlerts().Any(x=>x.Alert.Record=="no-active-others"),"new whitelist entry suppresses queued join banners");
        Event(a,old,"white-existing",10);
        check(Notices("white-existing")==0 && Others("white-existing").Length==0 && store.ReadRoster(a,old,p,1,0,10,false).Length==1,"whitelisted existing customer keeps relationship without a join alert");
        store.ChangeGroupExclusions(a,[p],false);
        Event(a,third,"stale-exit",12,"退群");Event(a,third,"stale-join",11);
        check(Notices("stale-join")==0 && Others("stale-join").Length==0,"late join cannot notify after a newer departure");
        var queue=store.ReadQueue(CrmStore.NoticeQueue(false,new(a,next,"进群")));
        check(queue.Single(r=>r[2]=="second-in-account")[8]=="一群","notice queue exposes recorded overlap and keeps join filtering");
    }
    internal static int Run()
    {
        var store=new CrmStore(CrmQaWorkspace.Data,false);
        const string a="专用 A", group="123456789@g.us", other="987654321@g.us";
        var pin=new CrmStore.MemberScopePin(a,group,"合成群");
        var alice=new CrmStore.DeviceMember("1001@lid","+12025550101");
        var white=new CrmStore.DeviceMember("1002@lid","+12025550102");
        var hidden=new CrmStore.DeviceMember("1003@lid","");
        var t=DateTimeOffset.UtcNow.AddHours(-1);
        store.ReceiveTargetDirectory(a,pin.Title,group,"合成目录");
        store.ChangeGroupExclusions(a,[white.Phone],true);
        int checks=0;
        void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+(++checks)+" "+label);}
        string[][] Rows()=>store.ReadRoster(a,group,"",0,0,50,false);
        int Count(string table)=>int.Parse(store.Query("SELECT COUNT(*) FROM "+table)[0][0]);
        void Event(CrmStore.DeviceMember p,int secs,string key,string kind)=>store.ReceiveDeviceMember(pin,group,p,t.AddSeconds(secs),key,kind);
        store.ReceiveDeviceRoster(pin,group,[alice,white,hidden],t,true);
        Check(Rows().Length==3 && Count("customer")==1 && int.Parse(Rows().Single(x=>x[2]==alice.Phone)[0])>0 && Count("member_event")==0 && Count("member_notice")==0,"baseline files only eligible members without inventing events or alerts");
        Check(Rows().Any(x=>x[6]=="白名单 · 跳过建档") && Rows().Any(x=>x[6]=="待核对号码"),"whitelist and unmapped LID have distinct states");
        Event(alice,10,"join","进群");Event(alice,10,"join","进群");
        Check(Count("customer")==1 && Count("member_event")==1 && int.Parse(Rows().Single(x=>x[2]==alice.Phone)[0])>0,"a join reuses the roster profile on redelivery");
        Event(white,11,"join-white","进群");Event(hidden,12,"join-lid","进群");
        Check(Count("excluded_join_event")==1 && Count("customer")==1 && Count("identity_event")==3,"whitelist and unknown identity recorded without creating profiles");
        store.ReceiveGroupDirectory(a,t,[new(other,"另一合成群")]);
        store.Observe(new(a,other,"other-join",alice.Phone,"进群",t),"");
        Event(alice,30,"leave","退群");Event(alice,25,"old-join","进群");
        store.ReceiveDeviceRoster(pin,group,[alice],t.AddSeconds(20),false);
        Check(Rows().Single(x=>x[2]==alice.Phone)[3]=="已退群" && store.ReadRoster(a,other,"",0,0,10,false)[0][3]=="在群","out-of-order events and stale snapshots cannot undo leave or affect other group");
        Event(alice,40,"rejoin","进群");
        Check(Rows().Single(x=>x[2]==alice.Phone)[3]=="在群" && Count("customer")==1,"rejoin reuses profile");
        var newMember=new CrmStore.DeviceMember("1004@lid","+12025550104");
        store.ChangeGroupExclusions(a,[newMember.Phone],true);
        store.ReceiveDeviceRoster(pin,group,[newMember],t.AddSeconds(50),false);
        store.ChangeGroupExclusions(a,[newMember.Phone],false);
        Check(Rows().Count(x=>x[3]=="在群")==4,"partial roster does not remove omitted members");
        var id=store.FileRosterCustomer(a,group,newMember.Identity);
        Check(Rows().Any(x=>x[0]==id.ToString() && x[6]=="已关联主档"),"manual filing opens existing roster identity");
        bool rejected=false;
        try{store.ReceiveDeviceRoster(pin,other,[newMember],t,true);}catch(InvalidDataException){rejected=true;}
        Check(rejected && Count("message")==0,"cross-group packet refused and private messages stay empty");
        int before=Count("member_event");
        store.ReceiveDeviceRoster(pin,group,[newMember],t.AddSeconds(55),true);
        Check(Rows().Count(x=>x[3]=="在群")==1 && Count("member_event")==before,"complete reconciliation changes only observed relationships without inventing history");
        var resolved=hidden with {Phone="+12025550103"};
        store.ReceiveDeviceRoster(pin,group,[resolved],t.AddSeconds(60),false);
        Check(Rows().Any(x=>x[2]==resolved.Phone && int.Parse(x[0])>0) && Count("member_event")==before+1,"late verified number replays the pending join once");
        var review=new CrmStore.DeviceMember("1005@lid","");
        Event(review,65,"review","进群");
        store.ConfirmIdentity(a,review.Identity,"+12025550105");
        Check(Rows().Count(x=>x[2]=="+12025550105" || x[5]==review.Identity)==1 && Rows().Any(x=>x[2]=="+12025550105" && int.Parse(x[0])>0),"verified identity becomes one linked row");
        foreach(var owner in new[]{CrmStore.SupportInbox,CrmStore.VipInbox}){
            store.EnsureGroupInbox(owner);
            store.ReceiveGroupDirectory(owner,t,[new(group,"当前群")]);
            store.SetGroupWatch(owner,group,true);
            string token=store.GroupWatches(owner).Single()[1];
            store.ReceiveGroupDirectory(owner,t.AddSeconds(-1),[]);
            store.ReceiveGroupDirectory(owner,t,[new(other,"冲突重放")]);
            Check(store.CanOpenInboxPeer(owner,group) && !store.CanOpenInboxPeer(owner,other) &&
                store.GroupWatches(owner).Single()[1]==token,"迟到目录和同批重放保留群组与监控授权 · "+owner);
            var originalPin=store.CurrentWatch(group,token,owner)!;
            store.ReceiveGroupDirectory(owner,t.AddSeconds(1),[new(group,"改名后的群")]);
            store.ReceiveDeviceRoster(originalPin,group,[alice],t.AddSeconds(2),false);
            Check(store.ReadRoster(owner,group,alice.Phone,1,0,10,false).Length==1,"群改名期间返回的已授权名册仍归原群 · "+owner);
            store.ReceiveGroupDirectory(owner,t.AddSeconds(3),[]);
            store.ReceiveGroupDirectory(owner,t,[new(group,"旧群")]);
            Check(!store.CanOpenInboxPeer(owner,group) && store.GroupWatches(owner).Length==0,
                "有效空目录之后旧数据不能复活群组 · "+owner);
        }
        CheckCrossJoins(store,a,t,Check);
        return 0;
    }
}
