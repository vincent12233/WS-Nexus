using System;
using System.Globalization;
using System.Linq;

namespace WSNexus;

internal sealed record NoticeSelection(string Account="",string Group="",string Kind="",string Day="");

internal sealed partial class CrmStore
{
    internal sealed record WorkQueue(string Columns,string Source,string Order,params object?[] Args);
    internal string[][] ReadQueue(WorkQueue queue)=>Query("SELECT "+queue.Columns+" "+queue.Source+" ORDER BY "+queue.Order,queue.Args);
    internal string[] QueueCounts(params WorkQueue[] queues)
    {
        using var db=Open(readOnly:true);
        using var snapshot=db.BeginTransaction(deferred:true);
        var counts=queues.Select(queue=>{
            using var command=Command(db,"SELECT COUNT(*) "+queue.Source,queue.Args);
            command.Transaction=snapshot;
            return Convert.ToString(command.ExecuteScalar(),CultureInfo.InvariantCulture)!;
        }).ToArray();
        snapshot.Commit();
        return counts;
    }

    internal const string TaskWorkload="""
        SELECT t.id,t.customer_id,t.title,t.due,t.done,c.name,c.phone,CASE WHEN NOT EXISTS(SELECT 1 FROM excluded ex WHERE ex.phone=c.phone) THEN l.ref END ref,
            CASE WHEN t.done=1 THEN 3 WHEN t.due<$p0 THEN 0 WHEN t.due=$p0 THEN 1 ELSE 2 END period
        FROM task t JOIN current_customer c ON c.id=t.customer_id LEFT JOIN task_entry l ON l.task_id=t.id
        """;
    internal static WorkQueue TaskQueue(string today,bool done,bool dueOnly,int? period=null,string? day=null,string? phone=null,string? reference=null,long? run=null)=>
        new("id,title,due,name,phone,ref","FROM ("+TaskWorkload+
            ") WHERE done=$p1 AND ($p2=0 OR due<=$p0) AND ($p3 IS NULL OR period=$p3) AND ($p4 IS NULL OR due=$p4) AND ($p5 IS NULL OR phone=$p5) AND ($p6 IS NULL OR ref=$p6) AND ($p7 IS NULL OR (id=$p7 AND customer_id IN(SELECT id FROM reporting_customer)))",
            "due,id",today,done,dueOnly,period,day,phone,reference,run);

    internal static WorkQueue NoticeQueue(bool handled,NoticeSelection filter)=>new("n.account,n.group_id,n.event_id,e.kind,e.at,c.name,c.phone,c.id,COALESCE(x.other_groups,'')","""
        FROM member_notice n JOIN member_event e USING(account,group_id,event_id) JOIN current_customer c ON c.id=e.customer_id
        LEFT JOIN cross_join_notice x USING(account,group_id,event_id)
        WHERE n.handled=$p0 AND ($p1='' OR n.account=$p1) AND ($p2='' OR n.group_id=$p2) AND ($p3='' OR e.kind=$p3)
        AND ($p4='' OR substr(e.at,1,10)=$p4)
        ""","e.at DESC,n.account,n.group_id,n.event_id",handled,filter.Account,filter.Group,filter.Kind,filter.Day);

    private const string AccessibleEvidence="m.body<>'' AND m.account IN (SELECT name FROM account WHERE kind='普通 WS' AND name NOT IN (SELECT name FROM disabled_account)) AND "+VisibleInboxPhone;
    internal static WorkQueue ReviewQueue(bool pending,string? account=null,string? phone=null,string? field=null)=>
        new("s.id,s.field,s.value,s.status,m.account,m.phone,CASE WHEN "+AccessibleEvidence+" THEN m.body ELSE '来源内容受限' END,m.at,CASE WHEN "+AccessibleEvidence+" THEN m.id END,CASE WHEN "+AccessibleEvidence+" THEN (SELECT CASE WHEN q.at=x.question_at THEN q.body ELSE '提问原文已更新' END FROM suggestion_context x JOIN message q ON q.id=x.question_id WHERE x.suggestion_id=s.id AND q.account=m.account AND q.phone=m.phone) END",
            "FROM suggestion s JOIN message m ON m.id=s.message_id WHERE (s.status='待审核')=$p0 AND ($p1 IS NULL OR m.account=$p1) AND ($p2 IS NULL OR m.phone=$p2) AND ($p0=0 OR "+VisibleInboxPhone+") AND ($p3 IS NULL OR s.field=$p3)",
            "s.id DESC",pending,account,phone,field);

    internal static WorkQueue FeedQueue(bool failedOnly,string? account)=>new("a.name,a.kind,a.folder,COALESCE(s.state,'未配置'),s.result",
        "FROM account a LEFT JOIN feed_state s ON s.account=a.name WHERE ($p0=0 OR s.state='失败') AND ($p1 IS NULL OR a.name=$p1)",
        "a.name",failedOnly,account);
}
