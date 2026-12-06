using System.Text.Json;
using Microsoft.Data.Sqlite;
using WSNexus;

internal static class GroupChecks
{
    internal static int Run()
    {
        CrmQaWorkspace.Evidence(Environment.CurrentDirectory);
        var results=new List<object>();
        void Check(string name,bool value,string observed="")
        {
            results.Add(new {name,passed=value,observed});
            File.WriteAllText("group-results.json",JsonSerializer.Serialize(results));
            if(!value)throw new InvalidOperationException(name+" "+observed);
        }
        void Refuses(string name,Action act)
        {
            try{act();}catch(Exception e){Check(name,true,e.Message);return;}Check(name,false);
        }
        var path=CrmQaWorkspace.Data;var s=new CrmStore(path,true);
        CrmStore.TestReceiptDirectory=Path.Combine(path,"proofs");
        var time=DateTimeOffset.UtcNow.AddDays(-2);
        const string a="专用 A",b="专用 B",g="P16-G",g2="P16-H",p="+12025559701",q="+12025559702",z="+12025559703";
        string V(string sql,params object[] values)=>s.Query(sql,values).Single()[0];
        CrmStore.GroupInput E(string key,string kind,string number="",int minute=0)=>new(a,g,key,kind,time.AddMinutes(minute),number);
        string Deliver(CrmStore.GroupInput e)=>s.ProcessGroupEvent(s.QueueSynthetic(e));
        foreach(string name in new[]{g,g2})Check("群目录 "+name,Deliver(E("directory","群组登记") with{Group=name,Value=name})=="已处理");
        foreach(string trigger in new[]{"进群","退群","确认阅读"}){
            s.AddLocalRule(trigger+"跟进",trigger,1);s.EnableLocalRule(long.Parse(V("SELECT id FROM local_rule WHERE segment=$p0",trigger)),true);
        }
        var join=E("join","进群",p);
        Check("首次进群",Deliver(join)=="已处理" && V("SELECT count(*) FROM customer WHERE phone=$p0",p)=="1");
        Check("可证实的新建结果",V("SELECT profile FROM member_effect WHERE event_id='join'")=="新建主档");
        long id=long.Parse(V("SELECT id FROM customer WHERE phone=$p0",p));
        Deliver(join);Check("重放不重复建档和跟进",V("SELECT count(*) FROM group_rule_run")=="1"&&V("SELECT count(*) FROM member_event WHERE event_id='join'")=="1");
        Refuses("来源编号与载荷冲突",()=>s.QueueSynthetic(join with{Phone=q}));
        Deliver(join with{Group=g2});Deliver(E("leave","退群",p,2));
        Check("多群退出只更新一群",V("SELECT present FROM member WHERE group_id=$p0 AND customer_id=$p1",g,id)=="0" && V("SELECT present FROM member WHERE group_id=$p0 AND customer_id=$p1",g2,id)=="1");
        var alerts=s.TakeDepartureAlerts();Check("退群通知有成员和群上下文",alerts.Length==1&&alerts[0].Contains(p)&&alerts[0].Contains(g));
        Check("重启后通知去重",new CrmStore(path,true).TakeDepartureAlerts().Length==0);
        s.ConfirmNotices(new[]{new[]{a,g,"leave"}});Check("通知批量确认",V("SELECT handled FROM member_notice WHERE event_id='leave'")=="1");
        Deliver(E("late","进群",p,1));Check("乱序不覆盖较新退群",V("SELECT present FROM member WHERE group_id=$p0 AND customer_id=$p1",g,id)=="0");
        Deliver(E("rejoin","进群",p,3));Check("重新进群保留同一客户",V("SELECT present FROM member WHERE group_id=$p0 AND customer_id=$p1",g,id)=="1" && V("SELECT count(*) FROM customer WHERE phone=$p0",p)=="1");
        Deliver(E("unmapped","进群") with{Member="opaque-1"});Check("无号码身份独立待核实",V("SELECT count(*) FROM identity_event WHERE identity='opaque-1'")=="1");
        Deliver(E("map","进群",q,4) with{Member="opaque-1"});Deliver(E("conflict","进群",z,5) with{Member="opaque-1"});
        Check("身份冲突不合并客户",V("SELECT count(*) FROM identity_conflict WHERE identity='opaque-1'")=="1"&&V("SELECT count(*) FROM customer WHERE phone=$p0",z)=="0");
        Check("拒绝跨账号群",Deliver(join with{Account=b,Key="foreign"})=="异常");
        Refuses("普通角色事件拒绝",()=>s.QueueSynthetic(join with{Account="普通 A"}));
        s.SetAccountEnabled(a,false);Refuses("停用账号拒绝入队",()=>s.QueueSynthetic(join with{Key="disabled"}));s.SetAccountEnabled(a,true);
        Deliver(E("pause","群组状态",minute:6) with{Value="停用"});Check("停用群拒绝成员",Deliver(E("disabled-group","进群",z,7))=="异常");
        Deliver(E("resume","群组状态",minute:8) with{Value="启用"});
        var pending=s.QueueSynthetic(E("resume-me","进群",q,9));Check("中断后已持久化待处理",V("SELECT state FROM group_inbox WHERE seq=$p0",pending)=="待处理");
        s=new CrmStore(path,true);Check("重启恢复事件",s.RecoverGroupEvents()==1&&V("SELECT state FROM group_inbox WHERE seq=$p0",pending)=="已处理");
        var snap=E("snapshot","成员快照",minute:10) with{Complete=true,Phones=new[]{p,q}};
        Deliver(snap);Deliver(E("track","登记追踪",minute:11) with{Message="msg",Value="周报"});
        string[] Summary()=>s.TrackingSummary(a,g).Single(x=>x[0]=="msg");
        Check("登记时完整目标快照",Summary()[5]=="1"&&Summary()[7]=="2"&&Summary()[11]=="2");
        Deliver(E("late-join","进群",z,12));Deliver(E("late-leave","退群",q,13));
        Check("进退不改变分母",Summary()[7]=="2"&&Summary()[8]=="2");
        CrmStore.GroupInput Receipt(string key,string number,string state,int minute)=>E(key,"阅读回执",number,minute) with{Message="msg",Value=state};
        Check("目标以外成员拒绝",Deliver(Receipt("outsider",z,"已读",13))=="异常"&&Summary()[9]=="0");
        Check("未登记追踪拒绝",Deliver(Receipt("missing",q,"已读",13) with{Message="missing"})=="异常");
        Deliver(Receipt("delivered",p,"已送达",15));Check("送达仍是未知",Summary()[11]=="2");
        Deliver(Receipt("explicit",q,"明确未读",16));Check("有明确证据的未读",Summary()[10]=="1"&&Summary()[11]=="1");
        Deliver(Receipt("read",p,"已读",17));Deliver(Receipt("repeat",p,"已送达",18));Deliver(Receipt("older",p,"明确未读",11));
        Check("重复和乱序不降低已读",Summary()[9]=="1"&&Summary()[10]=="1"&&Summary()[11]=="0");
        Check("目标成员下钻与筛选",s.TrackingMembers(a,g,"msg",q,"确认未读",0).Length==1);
        Check("阅读跟进只入账一次",V("SELECT count(*) FROM group_rule_run h JOIN local_rule r ON r.id=h.rule_id WHERE r.segment='确认阅读'")=="1");
        Check("异常与正式回执分开",s.ReceiptErrors(a,g).Length>=2&&V("SELECT count(*) FROM receipt WHERE message_id='msg'")=="2");
        Deliver(E("cancel","取消追踪",minute:20) with{Message="msg"});Check("取消后拒绝回执",Deliver(Receipt("post-cancel",q,"已读",21))=="异常"&&s.TrackingMembers(a,g,"msg","","",0).Length==0);
        var bad=E("bad-snapshot","成员快照",minute:22) with{Complete=true,Phones=new[]{"+12025559980","bad"}};
        long rejected=s.QueueSynthetic(bad);s.ProcessGroupEvent(rejected);s.ProcessGroupEvent(rejected);s.ProcessGroupEvent(rejected);s.ProcessGroupEvent(rejected);
        Check("失败不留下业务写入且重试有界",V("SELECT attempts FROM group_inbox WHERE seq=$p0",rejected)=="3"&&V("SELECT count(*) FROM customer WHERE phone='+12025559980'")=="0");
        var ordinary=new CrmStore(Path.Combine(path,"normal"),false);Refuses("普通库禁止模拟器",()=>ordinary.Simulate(a,g,"恢复待处理",p,"",1));
        Check("分类溯源",s.ExplainClassification((int)id).Length==7 && s.ExplainClassification((int)id)[0].Contains("成员事件"));
        var countsBefore=s.Query("SELECT COUNT(*) FROM customer")[0][0];
        var ordinaryPath=Path.Combine(path,"ordinary-start");
        var cold=new CrmStore(ordinaryPath,false);string before=cold.Query("SELECT COUNT(*) FROM customer")[0][0];
        var reopened=new CrmStore(ordinaryPath,false);
        Check("普通合成夹具启动不载入演示客户",before=="0"&&reopened.Query("SELECT COUNT(*) FROM customer")[0][0]=="0");
        var granted=Directory.CreateDirectory(Path.Combine(path,"group-source")).FullName;
        s.SetFeed(a,granted);
        string import=Path.Combine(granted,"batch.json");
        File.WriteAllText(import,JsonSerializer.Serialize(new[]{new{type="群组事件",group=g,id="file-1",@event="来源状态",at=time,value="正常"}}));
        s.ProcessFeed(a,"专用 WS",granted,import);s.ProcessFeed(a,"专用 WS",granted,import);
        Check("已授权文件重放及来源",V("SELECT count(*) FROM group_inbox WHERE source='授权文件' AND source_id='file-1' AND state='已处理'")=="1");
        File.WriteAllText(import,JsonSerializer.Serialize(new[]{new{type="群组事件",group=g,id="bad-file",@event="来源状态",at=time,value="正常",body="合成禁止字段"}}));
        Refuses("专用文件正文不入库",()=>s.ProcessFeed(a,"专用 WS",granted,import));
        const string invalidIdentity="合成无效身份样本";
        File.WriteAllText(import,JsonSerializer.Serialize(new[]{new{type="回执",group=g,id="missing",phone=invalidIdentity,at=time,status="已读"}}));
        Refuses("无效身份回执拒绝",()=>s.ProcessFeed(a,"专用 WS",granted,import));
        Check("异常审计只保存无效身份摘要",V("SELECT count(*) FROM receipt_error WHERE member_key LIKE '未识别身份-%'")!="0" &&
            V("SELECT count(*) FROM receipt_error WHERE member_key=$p0",invalidIdentity)=="0");
        var sim=s.Simulate(a,g,"重复进群","+12025559800","",1);
        Check("模拟重复投递去重",sim.Applied==1&&V("SELECT count(*) FROM customer WHERE phone='+12025559800'")=="1");
        Check("不完整回执单独记录",s.Simulate(a,g,"不完整回执",p,"msg",1).Failed==1);
        Check("模拟入队中断及恢复",s.Simulate(a,g,"入队后中断",z,"",1).Pending==1 && s.Simulate(a,g,"恢复待处理",z,"",1).Applied==1);
        s.Track(a,g2,"partial","等待回执",null);
        Check("未知名册不宣称完整",s.TrackingSummary(a,g2).Single(x=>x[0]=="partial")[5]=="0");
        s.SetExcluded(p,true);
        var partial=s.TrackingSummary(a,g2).Single(x=>x[0]=="partial");
        Check("不适用保留原始名单且排除有效分母",partial[7]=="1"&&partial[8]=="0"&&partial[12]=="1");
        s.SetExcluded(p,false);
        var merged=s.Simulate(a,g,"批量进群",p,"",4);
        s.TakeDepartureAlerts();
        s.Simulate(a,g,"批量退群",p,"",4);
        var mergedAlerts=s.TakeDepartureAlerts();
        Check("高频退群按账号和群组聚合",merged.Applied==4&&mergedAlerts.Length==1&&mergedAlerts[0].Contains("4 条"));
        var snapAccount=E("source-stop","来源状态") with{Value="暂停"};
        Check("来源状态有处理轨迹",Deliver(snapAccount)=="已处理");
        var back=s.Backup();Check("当前架构加密快照",s.InspectBackup(back).Version==CrmStore.CurrentVersion);s.Restore(back);
        Check("还原后事件与分母一致",s.TrackingSummary(a,g).Single(x=>x[0]=="msg")[7]=="2" && V("SELECT count(*) FROM member_effect WHERE event_id='join'")=="2");
        Console.WriteLine(results.Count+" group checks passed");return 0;
    }
}
