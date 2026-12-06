using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed record LocalRule(long Id,string Title,string Condition,int Days,bool Enabled);
internal sealed record RuleFilter(long? Rule=null,string? Condition=null,int? Done=null);
internal sealed record RuleRun(long Task,int Customer,long Rule,string Title,string Person,string Phone,string At,string Due,
    bool Done,string Condition,string Account,string Group,string Event,string? Reference);

internal sealed partial class CrmStore
{
    private const string AutomationSchema="""
        CREATE TABLE local_rule(id INTEGER PRIMARY KEY,title TEXT NOT NULL,segment TEXT NOT NULL,
            due_days INTEGER NOT NULL CHECK(due_days BETWEEN 0 AND 90),enabled INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE rule_run(rule_id INTEGER NOT NULL REFERENCES local_rule(id),customer_id INTEGER NOT NULL REFERENCES customer(id),
            task_id INTEGER NOT NULL REFERENCES task(id),at TEXT NOT NULL,PRIMARY KEY(rule_id,customer_id));
        """;
    private static void UpgradeAutomation(SqliteConnection db)
    {
        Run(db,AutomationSchema);
        Run(db,"PRAGMA user_version=7");
    }
    private const string VisibleRuleRuns="""
        FROM (SELECT rule_id,customer_id,task_id,at,'' AS account,'' AS group_id,'' AS event_id FROM rule_run
              UNION ALL SELECT rule_id,customer_id,task_id,at,account,group_id,event_id FROM group_rule_run) h
        JOIN local_rule r ON r.id=h.rule_id
        JOIN reporting_customer c ON c.id=h.customer_id
        JOIN task t ON t.id=h.task_id AND t.customer_id=h.customer_id
        """;
    internal string VisibleRuleRunCount()=>Query("SELECT COUNT(*) "+VisibleRuleRuns)[0][0];
    internal static readonly string[] RuleConditions=["VIP","热聊","待补城市","进群","退群","确认阅读"];
    internal static bool IsEventCondition(string condition)=>condition is "进群" or "退群" or "确认阅读";
    internal LocalRule[] LocalRules()=>Array.ConvertAll(Query("SELECT id,title,segment,due_days,enabled FROM local_rule ORDER BY id DESC"),
        r=>new LocalRule(long.Parse(r[0]),r[1],r[2],int.Parse(r[3]),r[4]=="1"));
    internal RuleRun[] RuleHistory(RuleFilter filter,int page,int limit)
    {
        if(page<0 || limit is <1 or >100)throw new ArgumentOutOfRangeException();
        return ReadRuleRuns("WHERE ($p0 IS NULL OR r.id=$p0) AND ($p1 IS NULL OR r.segment=$p1) AND ($p2 IS NULL OR t.done=$p2) "+
            "ORDER BY h.at DESC,h.task_id DESC LIMIT $p3 OFFSET $p4",filter.Rule,filter.Condition,filter.Done,limit+1,(long)page*limit);
    }
    internal RuleRun GetRuleRun(long task)=>ReadRuleRuns("WHERE h.task_id=$p0",task) is [var run]?run:
        throw new InvalidOperationException("此执行记录已不在当前可见范围。");
    private RuleRun[] ReadRuleRuns(string where,params object?[] args)
    {
        var rows=Query("SELECT h.task_id,c.id,r.id,r.title,c.name,c.phone,h.at,t.due,t.done,r.segment,h.account,h.group_id,h.event_id,l.ref "+
            VisibleRuleRuns+" LEFT JOIN task_entry l ON l.task_id=h.task_id "+where,args);
        return Array.ConvertAll(rows,r=>new RuleRun(long.Parse(r[0]),int.Parse(r[1]),long.Parse(r[2]),r[3],r[4],r[5],r[6],r[7],r[8]=="1",r[9],r[10],r[11],r[12],r[13].Length==0?null:r[13]));
    }
    internal void LinkRuleTask(long task,int owner,string reference)=>Write(db=>{
        if(Scalar(db,"SELECT 1 "+VisibleRuleRuns+" WHERE h.task_id=$p0 AND h.customer_id=$p1 AND t.done=0",task,owner)==null)
            throw new InvalidOperationException("请选择可见且尚未完成的规则待办。");
        RequireEntryOwner(db,owner,reference);
        var existing=Scalar(db,"SELECT ref FROM task_entry WHERE task_id=$p0",task) as string;
        if(existing==reference)return;
        if(existing!=null)throw new InvalidOperationException("此待办已关联其他原单，请刷新。");
        Run(db,"INSERT INTO task_entry(task_id,ref) VALUES($p0,$p1)",task,reference);
        Audit(db,"规则待办关联原单",task+" / "+reference);
    });

    private const string RuleMatches="""
        FROM local_rule r JOIN reporting_customer c ON
            ((r.segment='VIP' AND c.vip=1) OR (r.segment='热聊' AND c.active=1) OR
             (r.segment='待补城市' AND COALESCE(TRIM(c.city),'')=''))
        WHERE NOT EXISTS(SELECT 1 FROM rule_run h WHERE h.rule_id=r.id AND h.customer_id=c.id)
        """;
    private static void RunEventRules(SqliteConnection db,string account,string group,string key,long customer,string kind)
    {
        if(Equals(Scalar(db,"SELECT value FROM preference WHERE name='automation.background'"),"off"))return;
        var rules=new List<(long Id,string Title,int Days)>();
        using(var cmd=Command(db,"SELECT id,title,due_days FROM local_rule WHERE enabled=1 AND segment=$p0",kind))
        using(var reader=cmd.ExecuteReader())while(reader.Read())rules.Add((reader.GetInt64(0),reader.GetString(1),reader.GetInt32(2)));
        foreach(var rule in rules)
        {
            if(Scalar(db,"SELECT 1 FROM group_rule_run WHERE rule_id=$p0 AND account=$p1 AND group_id=$p2 AND event_id=$p3 AND customer_id=$p4",rule.Id,account,group,key,customer)!=null)continue;
            InsertFollowUpTask(db,customer,rule.Title,DateTime.Today.AddDays(rule.Days),null);
            Run(db,"INSERT INTO group_rule_run VALUES($p0,$p1,$p2,$p3,$p4,last_insert_rowid(),$p5)",rule.Id,account,group,key,customer,Now);
        }
    }
    internal string[] ExplainClassification(int id)
    {
        var rows=Query("""
            SELECT c.vip,c.active,o.origin FROM current_customer c JOIN customer_ops o ON o.customer_id=c.id WHERE c.id=$p0
            """,id);
        if(rows.Length==0)throw new ArgumentException("当前主档不可用。");
        var result=new List<string>{"主档案 · 已登记，首次来源 "+(rows[0][2].Length>0?rows[0][2]:"历史未登记"),
            "热聊 · 标记"+(rows[0][1]=="1"?"已开启":"未开启"),"VIP · 标记"+(rows[0][0]=="1"?"已开启":"未开启")};
        for(var kind=Section.Stock;kind<=Section.Deposit;kind++){
            string label=LedgerCatalog.Name(kind);
            var entries=Query("SELECT ref,day,status FROM entry WHERE customer_id=$p0 AND kind=$p1 ORDER BY day DESC,ref",id,(int)kind);
            result.Add(label+" · "+(entries.Length==0?"没有登记":string.Join("；",Array.ConvertAll(entries,x=>x[1]+" "+x[2]+" #"+x[0]))));
        }
        return result.ToArray();
    }
    internal void SaveModelProvider(string purpose,string provider,string model)=>Write(db=>
        Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1),($p2,$p3)",purpose+".provider",provider,purpose+"."+provider+".model",model));
    internal void SaveStartupSettings(string page,bool background)=>Write(db=>{
        Run(db,"INSERT OR REPLACE INTO preference VALUES('shell.start',$p0),('automation.background',$p1)",page,background?"on":"off");
    });
    internal void AddLocalRule(string title,string segment,int days)
    {
        if(string.IsNullOrWhiteSpace(title) || title.Trim().Length>120 || Array.IndexOf(RuleConditions,segment)<0 || days is <0 or >90)
            throw new ArgumentException("请填写 1 至 120 字的跟进事项、有效条件及 0 至 90 天的期限。");
        Write(db=>{Run(db,"INSERT INTO local_rule(title,segment,due_days) VALUES($p0,$p1,$p2)",title.Trim(),segment,days);Audit(db,"新建自动化规则",title.Trim());});
    }
    internal void EnableLocalRule(long id,bool enable)=>Write(db=>{
        if(Run(db,"UPDATE local_rule SET enabled=$p1 WHERE id=$p0 AND enabled<>$p1",id,enable)>0)
            Audit(db,enable?"启用自动化规则":"暂停自动化规则",id.ToString());
    });
    internal string[][] PreviewLocalRule(long id)=>Query("SELECT c.name,c.phone "+RuleMatches+" AND r.id=$p0 ORDER BY c.id",id);
    public int RunAutomaticRules(long? onlyRule=null)
    {
        if(Preference("automation.background","on")!="on" && onlyRule==null)return 0;
        if(Query("SELECT 1 FROM local_rule WHERE enabled=1 AND ($p0 IS NULL OR id=$p0) LIMIT 1",onlyRule).Length==0)return 0;
        int count=0;
        Write(db=>{
            if(onlyRule==null && Equals(Scalar(db,"SELECT value FROM preference WHERE name='automation.background'"),"off"))return;
            var work=new List<(long Rule,long Customer,string Title,int Days)>();
            using(var cmd=Command(db,"SELECT r.id,c.id,r.title,r.due_days "+RuleMatches+" AND r.enabled=1 AND ($p0 IS NULL OR r.id=$p0) ORDER BY r.id,c.id",onlyRule))
            using(var reader=cmd.ExecuteReader())
                while(reader.Read())work.Add((reader.GetInt64(0),reader.GetInt64(1),reader.GetString(2),reader.GetInt32(3)));
            foreach(var item in work)
            {
                InsertFollowUpTask(db,item.Customer,item.Title,DateTime.Today.AddDays(item.Days),null);
                Run(db,"INSERT INTO rule_run VALUES($p0,$p1,last_insert_rowid(),$p2)",item.Rule,item.Customer,Now);
            }
            count=work.Count;
            if(count>0)Audit(db,"执行本地自动化",count+" 项跟进");
        });
        return count;
    }
}
