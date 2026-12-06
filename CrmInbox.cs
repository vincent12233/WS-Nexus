using System;
using System.Linq;

namespace WSNexus;

internal sealed record ChatVisitSource(string Account,string Phone);

internal sealed partial class CrmStore
{
    // These counts cover committed local batches only. Manual input is counted in conversations.
    internal string FeedCoverage(string account)
    {
        var row=Query("""
            SELECT COALESCE(s.state,'未配置'),count(f.digest),min(f.earliest),max(f.latest)
            FROM account a LEFT JOIN feed_state s ON s.account=a.name
            LEFT JOIN ingest_file f ON f.account=a.name WHERE a.name=$p0 GROUP BY a.name
            """,account);
        if(row.Length==0)return "无此本地账号";
        var r=row[0];
        if(r[1]=="0")return "本地接收 · "+r[0]+"  ·  尚无已入库文件批次";
        string Date(string stamp)=>DateTimeOffset.TryParse(stamp,out var time)?time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):"";
        string first=Date(r[2]),last=Date(r[3]);
        return "本地接收 · "+r[0]+"  ·  已入库 "+r[1]+" 批"+(first=="" || last==""?"":"  ·  批次内记录 "+first+" 至 "+last);
    }

    private const string VisibleInboxPhone="""
        NOT EXISTS(SELECT 1 FROM excluded WHERE phone=m.phone)
        AND NOT EXISTS(SELECT 1 FROM customer c JOIN archived a ON a.customer_id=c.id WHERE c.phone=m.phone)
        """;
    internal string[][] OtherInboxActivity(string account)=>Query($"""
        SELECT m.account,COUNT(DISTINCT m.phone),COUNT(*) FROM message m
        JOIN account a ON a.name=m.account AND a.kind='普通 WS'
        WHERE m.account<>$p0 AND NOT EXISTS(SELECT 1 FROM disabled_account WHERE name=a.name)
        AND {VisibleInboxPhone} GROUP BY m.account ORDER BY MAX(m.at) DESC,m.account
        """,account);
    internal string[][] ChatChoices(string account)=>Query("""
        SELECT m.phone,COALESCE(NULLIF(c.name,''),m.phone) FROM message m LEFT JOIN current_customer c ON c.phone=m.phone
        WHERE m.account=$p0 AND
        """+" "+VisibleInboxPhone+" GROUP BY m.phone ORDER BY MAX(m.at) DESC,m.phone",account);

    internal string[][] ChatMessages(string account,string phone,bool unmatched)=>Query("""
        SELECT m.id,m.phone,m.body,m.direction,m.at,c.name,c.id FROM message m LEFT JOIN current_customer c ON c.phone=m.phone
        WHERE m.account=$p0 AND ($p1=0 OR c.id IS NULL) AND ($p2='' OR m.phone=$p2) AND
        """+" "+VisibleInboxPhone+" ORDER BY m.at DESC,m.id DESC",account,unmatched,phone);

    private const string LinkedAccountQuery="""
        SELECT DISTINCT m.account FROM message m JOIN account a ON a.name=m.account
        WHERE a.kind='普通 WS' AND a.name NOT IN(SELECT name FROM disabled_account)
          AND m.phone=$p0 AND
        """+" "+VisibleInboxPhone;

    internal string[] LinkedAccounts(string phone)=>Query(LinkedAccountQuery+" ORDER BY m.account",phone).Select(r=>r[0]).ToArray();
    internal bool CanOpenChat(string account,string phone)=>Query(LinkedAccountQuery+" AND m.account=$p1 LIMIT 1",phone,account).Length>0;

    internal string[] ChatActivity(string account,string phone,string message,System.Threading.CancellationToken token)=>Query(token,"""
        SELECT count(*),count(CASE WHEN direction='收件' THEN 1 END),count(CASE WHEN direction='发件' THEN 1 END),
            (SELECT count(*) FROM suggestion s JOIN message src ON src.id=s.message_id WHERE src.account=$p0 AND src.phone=$p1 AND s.status='待审核'),
            (SELECT CASE WHEN o.model='' THEN '本地演示摘要' ELSE '本机模型摘要' END||char(10)||o.answer
               FROM model_output o JOIN message src ON src.id=o.message_id WHERE src.account=$p0 AND src.phone=$p1
                 AND src.id=$p2 AND o.action='会话摘要' ORDER BY o.rowid DESC LIMIT 1),
            max(CASE WHEN direction='收件' THEN at END),max(CASE WHEN direction='发件' THEN at END),
            (SELECT group_concat(field,'、') FROM (SELECT DISTINCT s.field FROM suggestion s JOIN message src ON src.id=s.message_id
                WHERE src.account=$p0 AND src.phone=$p1 AND s.status='待审核' ORDER BY s.field))
        FROM message m WHERE m.account=$p0 AND m.phone=$p1 AND
        """+" "+VisibleInboxPhone,account,phone,message)[0];

    internal string[][] InboxConversations(string account,int filter,int page,int size)
    {
        if(size is <1 or >100 || page<0)throw new ArgumentOutOfRangeException();
        return Query("""
            WITH latest AS (
                SELECT m.id,m.phone,m.at,count(*) OVER(PARTITION BY m.phone) total,
                    row_number() OVER(PARTITION BY m.phone ORDER BY m.at DESC,m.id DESC) seq
                FROM message m WHERE m.account=$p0 AND
            """+" "+VisibleInboxPhone+"""
            ), pending AS (
                SELECT m.phone,count(*) n FROM message m JOIN suggestion s ON s.message_id=m.id
                WHERE m.account=$p0 AND s.status='待审核' GROUP BY m.phone
            )
            SELECT l.phone,coalesce(c.name,''),l.total,l.at,substr(m.body,1,100),
                CASE WHEN length(d.body)>0 THEN 1 ELSE 0 END,coalesce(p.n,0),c.id IS NOT NULL
            FROM latest l JOIN message m ON m.id=l.id LEFT JOIN current_customer c ON c.phone=l.phone
            LEFT JOIN pending p ON p.phone=l.phone LEFT JOIN draft d ON d.account=$p0 AND d.phone=l.phone
            WHERE l.seq=1 AND ($p1<=0 OR ($p1=1 AND p.n>0) OR ($p1=2 AND c.id IS NULL) OR ($p1=3 AND length(d.body)>0))
            ORDER BY l.at DESC,l.id DESC LIMIT $p2 OFFSET $p3
            """,account,filter,size+1,(long)size*page);
    }

    internal string[][] ReviewEvidence(bool pending,string? account,string? phone,string? field=null)=>ReadQueue(ReviewQueue(pending,account,phone,field));
}
