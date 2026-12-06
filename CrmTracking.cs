using System;
using System.Threading;

namespace WSNexus;

internal sealed partial class CrmStore
{
    // Roster membership is frozen. Policy exclusions can remove a target from the effective denominator.
    private const string TargetRows="""
        SELECT x.account,x.group_id,x.message_id,x.customer_id,COALESCE(c.name,'') AS name,COALESCE(c.phone,'') AS phone,
          CASE WHEN x.applicable=0 OR c.id IS NULL THEN '不适用' WHEN r.status='已读' THEN '已读'
               WHEN r.status='明确未读' THEN '确认未读' ELSE '状态未知' END AS outcome,r.at,r.status AS receipt_status
        FROM tracking_target x LEFT JOIN reporting_customer c ON c.id=x.customer_id
        LEFT JOIN receipt r USING(account,group_id,message_id,customer_id)
        WHERE x.account=$p0 AND x.group_id=$p1
        """;
    internal string[][] TrackingSummary(string account,string group,CancellationToken token=default,string? message=null)=>Query(token,$"""
        WITH targets AS ({TargetRows} AND ($p2 IS NULL OR x.message_id=$p2)), totals AS (
          SELECT message_id,count(*) original,sum(outcome<>'不适用') effective,sum(outcome='已读') confirmed,
                 sum(outcome='确认未读') unread,sum(outcome='状态未知') unknown,sum(outcome='不适用') excluded,max(at) latest
          FROM targets GROUP BY message_id)
        SELECT s.message_id,s.label,t.state,s.registered,s.source,s.complete,s.definition,
          coalesce(z.original,0),coalesce(z.effective,0),coalesce(z.confirmed,0),coalesce(z.unread,0),
          coalesce(z.unknown,0),coalesce(z.excluded,0),coalesce(z.latest,s.registered),t.total
        FROM tracking_scope s JOIN tracked t USING(account,group_id,message_id) LEFT JOIN totals z ON z.message_id=s.message_id
        WHERE s.account=$p0 AND s.group_id=$p1 AND ($p2 IS NULL OR s.message_id=$p2) ORDER BY s.registered DESC,s.message_id
        """,account,group,message);
    internal string[][] TrackingMembers(string account,string group,string message,string search,string status,int offset,CancellationToken token=default)=>Query(token,$"""
        WITH targets AS ({TargetRows})
        SELECT CASE WHEN outcome='不适用' THEN 0 ELSE customer_id END,name,phone,outcome,at,receipt_status
        FROM targets WHERE message_id=$p2 AND ($p3='' OR instr(name,$p3)>0 OR instr(phone,$p3)>0)
          AND ($p4='' OR outcome=$p4) AND EXISTS(SELECT 1 FROM tracked t WHERE t.account=$p0 AND t.group_id=$p1 AND t.message_id=$p2 AND t.state='等待回执')
        ORDER BY CASE outcome WHEN '已读' THEN 1 WHEN '确认未读' THEN 2 WHEN '状态未知' THEN 3 ELSE 4 END,customer_id LIMIT 51 OFFSET $p5
        """,account,group,message,search,status,Math.Max(0,offset));
    internal string[][] ReceiptErrors(string account,string group,CancellationToken token=default)=>Query(token,"""
        SELECT message_id,member_key,reason,at FROM receipt_error WHERE account=$p0 AND group_id=$p1
        UNION ALL SELECT message_id,CAST(customer_id AS TEXT),reason,at FROM legacy_receipt WHERE account=$p0 AND group_id=$p1
        ORDER BY 4 DESC
        """,account,group);
}
