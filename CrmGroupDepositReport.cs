using System;
using System.Globalization;
using System.Threading;

namespace WSNexus;

internal sealed record GroupReportFilter(string? From=null,string? To=null,string Channel="",string Tier="");
internal sealed record GroupDrill(string Group,int Metric,string Currency="",int Page=0,bool AllGroups=false);

internal sealed partial class CrmStore
{
    // A JID identifies one group even if two linked accounts observe it. Local group codes are account-scoped.
    private const string ReportGroupKey="CASE WHEN group_id LIKE '%@g.us' THEN group_id ELSE length(account)||':'||account||group_id END";
    private const string GroupReportSchema=$"""
        CREATE TABLE report_form_return(group_key TEXT NOT NULL,customer_id INTEGER NOT NULL REFERENCES customer(id),
            day TEXT NOT NULL,PRIMARY KEY(group_key,customer_id)) WITHOUT ROWID;
        CREATE TABLE report_first_roster(account TEXT NOT NULL,group_id TEXT NOT NULL,identity TEXT NOT NULL,at TEXT NOT NULL,
            PRIMARY KEY(account,group_id,identity)) WITHOUT ROWID;
        INSERT INTO report_first_roster SELECT account,group_id,identity,at FROM device_roster WHERE present=1;
        CREATE VIEW report_group_source AS
            SELECT account,group_id,{ReportGroupKey} AS g FROM ({GroupKeys} UNION SELECT account,group_id FROM device_roster
                UNION SELECT account,group_id FROM excluded_join_event);
        CREATE VIEW report_groups AS
            SELECT s.g,COALESCE(MAX(NULLIF(t.title,'')),s.group_id) title,COALESCE(MAX(NULLIF(p.value,'')),'') channel,
                   COALESCE(tier.value,'') tier
            FROM report_group_source s LEFT JOIN group_title t USING(account,group_id)
            LEFT JOIN preference p ON p.name='crm.group.channel/'||length(s.account)||'/'||s.account||'/'||s.group_id
            LEFT JOIN preference tier ON tier.name='report.group.tier/'||s.g GROUP BY s.g;
        CREATE VIEW report_group_people AS
            WITH observations(account,group_id,person,at) AS (
                SELECT m.account,m.group_id,c.phone,m.at FROM member_event m JOIN customer c ON c.id=m.customer_id WHERE m.kind='进群'
                UNION ALL SELECT m.account,m.group_id,c.phone,m.at FROM member m JOIN customer c ON c.id=m.customer_id WHERE m.present=1
                UNION ALL SELECT account,group_id,phone,at FROM excluded_join_event WHERE kind='进群'
                UNION ALL SELECT r.account,r.group_id,COALESCE(NULLIF(d.phone,''),i.phone,r.account||' / '||r.identity),r.at
                FROM report_first_roster r JOIN device_roster d USING(account,group_id,identity)
                LEFT JOIN identity_map i USING(account,identity) WHERE NOT EXISTS(
                    SELECT 1 FROM identity_conflict x WHERE x.account=r.account AND x.identity=r.identity)
            )
            SELECT {ReportGroupKey} g,person,c.id AS owner,MIN(at) AS first_at
            FROM observations o LEFT JOIN customer c ON c.phone=o.person
            WHERE NOT EXISTS(SELECT 1 FROM excluded e WHERE e.phone=o.person)
              AND NOT EXISTS(SELECT 1 FROM archived a WHERE a.customer_id=c.id)
            GROUP BY g,person;
        PRAGMA user_version=23;
        """;

    // Assign each original order once. Simultaneous first observations across groups have no reliable precedence.
    private const string ReportFacts="""
        WITH members AS MATERIALIZED (SELECT * FROM report_group_people),
        first_time AS (SELECT owner,MIN(first_at) at FROM members WHERE owner IS NOT NULL GROUP BY owner),
        origin AS (
            SELECT m.owner,CASE WHEN count(*)=1 THEN MIN(m.g) ELSE '' END g,date(f.at,'localtime') day
            FROM first_time f JOIN members m ON m.owner=f.owner AND m.first_at=f.at GROUP BY m.owner
        ), facts(g,metric,person,owner,day,ref,currency,minor) AS (
            SELECT g,0,person,owner,date(first_at,'localtime'),'','',0 FROM members
            UNION ALL SELECT COALESCE(r.group_key,o.g,''),2,c.phone,c.id,
                COALESCE(json_extract(s.fields,'$.回表日期'),r.day,e.day),e.ref,'',0
            FROM entry e JOIN reporting_customer c ON c.id=e.customer_id
            LEFT JOIN origin o ON o.owner=c.id AND o.day<=e.day
            LEFT JOIN ledger_sheet s ON s.ref=e.ref
            LEFT JOIN report_form_return r ON r.customer_id=e.customer_id AND
                (r.group_key=o.g OR r.group_key=(SELECT MIN(v.group_key) FROM report_form_return v
                    WHERE v.customer_id=e.customer_id HAVING count(*)=1))
            WHERE e.kind=4 AND e.status='已确认'
            UNION ALL SELECT COALESCE(o.g,''),CASE e.kind WHEN 4 THEN 1 WHEN 5 THEN 3 ELSE 4 END,
                c.phone,c.id,e.day,e.ref,e.currency,COALESCE(d.confirmed_minor,0)
            FROM entry e JOIN reporting_customer c ON c.id=e.customer_id
            LEFT JOIN origin o ON o.owner=c.id AND o.day<=e.day
            LEFT JOIN deposit_review d ON d.ref=e.ref
            WHERE (e.kind=4 AND e.status<>'已取消') OR (e.kind=5 AND e.status='已开户')
                OR (e.kind=6 AND e.status='已核实' AND d.confirmed_minor IS NOT NULL)
        ), period AS (
            SELECT * FROM facts WHERE ($p0 IS NULL OR day>=$p0) AND ($p1 IS NULL OR day<=$p1)
        )
        """;
    internal string[][] GroupReportTotals(GroupReportFilter f,CancellationToken token)=>Query(token,ReportFacts+"""
        ,groups AS (
            SELECT * FROM report_groups UNION ALL SELECT '','待归属','','' WHERE EXISTS(SELECT 1 FROM period WHERE g='')
        ), counts AS (
            SELECT g,metric,COUNT(DISTINCT person) n FROM period GROUP BY g,metric
        ), money AS (
            SELECT g,currency,SUM(minor) total FROM period WHERE metric=4 GROUP BY g,currency
        )
        SELECT g.g,g.title,g.channel,g.tier,
            COALESCE(MAX(CASE WHEN c.metric=0 THEN n END),0),COALESCE(MAX(CASE WHEN c.metric=1 THEN n END),0),
            COALESCE(MAX(CASE WHEN c.metric=2 THEN n END),0),COALESCE(MAX(CASE WHEN c.metric=3 THEN n END),0),
            COALESCE(MAX(CASE WHEN c.metric=4 THEN n END),0),m.currency,m.total
        FROM groups g LEFT JOIN counts c ON c.g=g.g LEFT JOIN money m ON m.g=g.g
        WHERE ($p2='' OR g.channel=$p2) AND ($p3='' OR g.tier=$p3)
        GROUP BY g.g,m.currency ORDER BY g.g='',g.title,g.g,m.currency
        """,f.From,f.To,f.Channel,f.Tier);

    internal string[][] GroupReportRows(GroupReportFilter f,GroupDrill detail,CancellationToken token)
    {
        bool orders=detail.Currency.Length>0;
        var columns=orders?"p.ref,c.name,p.person,p.owner,p.day,p.currency,p.minor":
            "'',c.name,p.person,p.owner,MIN(p.day),'',0";
        return Query(token,ReportFacts+" SELECT "+columns+",COALESCE(g.title,'待归属')"+"""
             FROM period p LEFT JOIN reporting_customer c ON c.id=p.owner
             LEFT JOIN report_groups g ON g.g=p.g
             WHERE ($p6=1 OR p.g=$p2) AND ($p7='' OR COALESCE(g.channel,'')=$p7)
               AND ($p8='' OR COALESCE(g.tier,'')=$p8) AND p.metric=$p3 AND ($p4='' OR p.currency=$p4)
            """+(orders?"":" GROUP BY p.g,p.person")+" ORDER BY 5 DESC,p.person,p.g,1 LIMIT 51 OFFSET $p5",
            f.From,f.To,detail.Group,detail.Metric,detail.Currency,checked(50*detail.Page),detail.AllGroups,f.Channel,f.Tier);
    }
}
