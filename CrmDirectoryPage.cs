using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed record DirectoryScope(string Dimension,string? Bucket)
{
    internal const string SourceBucket="CASE WHEN o.origin LIKE '成员事件 · %' THEN '群成员事件' ELSE o.origin END";
    internal string Input=>Dimension switch{
        "自定义分类"=>"SELECT customer_id id,list_id bucket FROM customer_list_member",
        "自定义名单"=>"SELECT c.id,l.name bucket FROM reporting_customer c JOIN customer_list_member m ON m.customer_id=c.id JOIN customer_list l ON l.id=m.list_id",
        "首次来源"=>"SELECT c.id,"+SourceBucket+" bucket FROM reporting_customer c JOIN customer_ops o ON o.customer_id=c.id",
        "渠道" or "运营阶段"=>"SELECT c.id,COALESCE(NULLIF(o."+(Dimension=="渠道"?"channel":"stage")+",''),'未登记') bucket FROM reporting_customer c LEFT JOIN customer_ops o ON o.customer_id=c.id",
        "城市"=>"SELECT id,COALESCE(NULLIF(city,''),'未登记') bucket FROM reporting_customer",
        "身份标签"=>"SELECT id,'VIP' bucket FROM reporting_customer WHERE vip=1 UNION ALL SELECT id,'热聊' FROM reporting_customer WHERE active=1 UNION ALL SELECT id,'未标记' FROM reporting_customer WHERE active=0 AND vip=0",
        _=>throw new ArgumentException("未知名单范围")
    };
    internal string Predicate(List<object?> values){
        var filter="";
        if(Bucket!=null){filter=" WHERE bucket=$p"+values.Count;values.Add(Bucket);}
        return "c.id IN (SELECT id FROM ("+Input+")"+filter+")";
    }
}

internal sealed partial class CrmStore
{
    internal sealed record DirectoryPage(DirectoryRow[] Rows,int Total,int People,int Index,int[] RemovedSelections){internal string[] RemovedReferences {get;init;}=[];}
    private const string ChatCategorySchema="""
        CREATE TABLE group_removal(account TEXT NOT NULL,group_id TEXT NOT NULL,source_id TEXT NOT NULL,
            PRIMARY KEY(account,group_id,source_id),FOREIGN KEY(account,group_id,source_id) REFERENCES identity_event(account,group_id,source_id)) WITHOUT ROWID;
        CREATE INDEX member_event_customer_time ON member_event(customer_id,account,group_id,at);
        CREATE VIEW customer_group_state AS
          SELECT m.*,CASE WHEN m.present=1 THEN '在群' WHEN EXISTS(
              SELECT 1 FROM member_event e JOIN group_removal r
              ON r.account=e.account AND r.group_id=e.group_id AND r.source_id=e.event_id
              WHERE e.customer_id=m.customer_id AND e.account=m.account AND e.group_id=m.group_id AND e.at=m.at AND e.kind='退群'
          ) THEN '已移除' ELSE '已退群' END AS state FROM member m;
        PRAGMA user_version=19;
        """;
    private const string CustomerProjection="""
        SELECT c.id,c.name,c.raw,c.phone,c.profession,c.city,c.age,c.investor,c.years,c.notes,c.active,c.vip,
            o.channel,o.source_page,o.assistant,o.stage,
            COALESCE((SELECT group_concat(state,'；') FROM (SELECT state FROM customer_group_state WHERE customer_id=c.id ORDER BY account,group_id)),'未知'),
            COALESCE((SELECT group_concat(label,'；') FROM (SELECT account||' / '||group_id label FROM member WHERE customer_id=c.id ORDER BY account,group_id)),'')
        """;
    internal Customer? FindCustomer(int id){
        using var db=Open(readOnly:true);
        using var cmd=Command(db,CustomerProjection+" FROM current_customer c JOIN customer_ops o ON o.customer_id=c.id WHERE c.id=$p0",id);
        using var r=cmd.ExecuteReader();return r.Read()?ReadCustomer(r):null;
    }
    public int[] DirectoryCounts(){
        var result=new int[7];
        foreach(var r in Query($"""
            SELECT 0,count(*) FROM current_customer UNION ALL SELECT 1,count(*) FROM current_customer WHERE active=1
            UNION ALL SELECT 2,count(*) FROM current_customer WHERE vip=1
            UNION ALL SELECT e.kind,count(DISTINCT c.id) FROM entry e JOIN current_customer c ON c.id=e.customer_id WHERE NOT {RemovedLedgerPredicate} GROUP BY e.kind
            """))result[int.Parse(r[0])]=int.Parse(r[1]);
        return result;
    }
    public DirectoryPage ReadDirectory(Section section,string query,int investor,int sort,int index,int limit,CancellationToken token=default,int[]? selected=null,DirectoryFilters? attribution=null,DirectoryScope? scope=null,string? ledgerState=null,string[]? selectedReferences=null,int? customerId=null)
    {
        if(limit<1 || limit>100)throw new ArgumentOutOfRangeException(nameof(limit));
        using var db=Open(readOnly:true);token.ThrowIfCancellationRequested();
        using var cancellation=token.Register(()=>SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        bool ledger=section>=Section.Stock;
        var (from,filter,order,values)=DirectoryQuery(db,new(section,query,investor,sort,attribution??DirectoryFilters.Any,scope,ledgerState),customerId);
        using var transaction=db.BeginTransaction(deferred:true);
        var removed=new HashSet<int>(selected??[]);
        foreach(var batch in (selected??[]).Chunk(100)){
            var placeholders=string.Join(",",batch.Select((_,i)=>"$p"+(values.Count+i)));
            using var selection=Command(db,"SELECT DISTINCT c.id"+from+filter+(filter.Length==0?" WHERE ":" AND ")+
                $"c.id IN ({placeholders})",values.Concat(batch.Cast<object?>()).ToArray());
            using var reader=selection.ExecuteReader();
            while(reader.Read())removed.Remove(reader.GetInt32(0));
        }
        var missingRefs=new HashSet<string>(selectedReferences??[]);
        if(ledger && selectedReferences!=null)foreach(var batch in selectedReferences.Chunk(100)){
            var ids=string.Join(",",batch.Select((_,i)=>"$p"+(values.Count+i)));
            using var cmd=Command(db,"SELECT e.ref"+from+filter+" AND e.ref IN ("+ids+")",values.Concat(batch).ToArray());
            using var r=cmd.ExecuteReader();while(r.Read())missingRefs.Remove(r.GetString(0));
        }
        int total,people;
        string sql;
        if(!ledger && query.Length>0){
            // Search each customer once. Materialize only ids and the sort key, then hydrate the visible page.
            string cte="WITH matches AS MATERIALIZED (SELECT c.id,c.phone"+from+filter+"), "+
                "numbered AS (SELECT count(*) n FROM matches), "+
                $"page AS (SELECT c.id FROM matches c ORDER BY {order} LIMIT {limit} OFFSET "+
                $"min({(long)Math.Max(0,index)*limit},max(0,((SELECT n FROM numbered)-1)/{limit})*{limit})) ";
            var ids=new List<int>();total=0;
            using(var match=Command(db,cte+"SELECT n,page.id FROM numbered LEFT JOIN page ON 1",values.ToArray()))
            using(var r=match.ExecuteReader())while(r.Read()){total=r.GetInt32(0);if(!r.IsDBNull(1))ids.Add(r.GetInt32(1));}
            people=total;index=Math.Clamp(index,0,Math.Max(0,(total-1)/limit));
            if(ids.Count==0){transaction.Commit();return new([],0,0,0,removed.ToArray());}
            values=ids.Cast<object?>().ToList();
            sql=CustomerProjection+" FROM current_customer c JOIN customer_ops o ON o.customer_id=c.id WHERE c.id IN ("+
                string.Join(",",ids.Select((_,i)=>"$p"+i))+") ORDER BY "+order;
        }else{
            using(var cmd=Command(db,"SELECT count(*)"+(ledger?",count(DISTINCT c.id)":"")+from+filter,values.ToArray())){
                using var r=cmd.ExecuteReader();r.Read();total=r.GetInt32(0);people=ledger?r.GetInt32(1):total;
            }
            index=Math.Clamp(index,0,Math.Max(0,(total-1)/limit));
            var projection=CustomerProjection+(ledger?EntryProjection:"");
            sql=projection+from+" JOIN customer_ops o ON o.customer_id=c.id"+(ledger?" LEFT JOIN deposit_review d ON d.ref=e.ref LEFT JOIN ledger_sheet sheet ON sheet.ref=e.ref":"")+filter+
                $" ORDER BY {order} LIMIT {limit} OFFSET {(long)index*limit}";
        }
        var rows=new List<DirectoryRow>();
        using(var cmd=Command(db,sql,values.ToArray()))
        using(var r=cmd.ExecuteReader())while(r.Read()){
            token.ThrowIfCancellationRequested();rows.Add(ReadDirectoryRow(r,ledger));
        }
        transaction.Commit();return new(rows.ToArray(),total,people,index,removed.ToArray()){RemovedReferences=missingRefs.ToArray()};
    }
    private static (string From,string Filter,string Order,List<object?> Values) DirectoryQuery(SqliteConnection db,DirectoryView view,int? customerId=null)
    {
        var (section,query,investor,sort,attribution,scope,ledgerState)=view;
        bool ledger=section>=Section.Stock;
        var from=ledger?" FROM entry e JOIN current_customer c ON c.id=e.customer_id":" FROM current_customer c";
        var where=new List<string>();var values=new List<object?>();
        if(customerId.HasValue){where.Add("c.id=$p"+values.Count);values.Add(customerId.Value);}
        if(scope!=null)where.Add(scope.Predicate(values));
        if(ledger){where.Add("e.kind=$p"+values.Count);values.Add((int)section);}
        if(ledger && !customerId.HasValue)where.Add(ledgerState==RemovedLedgerFilter?RemovedLedgerPredicate:"NOT "+RemovedLedgerPredicate);
        if(ledger && ledgerState!=RemovedLedgerFilter && !string.IsNullOrEmpty(ledgerState)){where.Add("e.status=$p"+values.Count);values.Add(ledgerState);}
        if(section==Section.Vip)where.Add("c.vip=1");
        if(section==Section.Active)where.Add("c.active=1");
        if(investor!=0)where.Add(investor switch {1=>"c.investor=1",2=>"c.investor=0",_=>"c.investor IS NULL"});
        if(attribution!=null && attribution!=DirectoryFilters.Any)
        {
            var terms=new List<string>{"a.customer_id=c.id"};
            foreach(var (field,value) in new[]{("channel",attribution.Channel),("owner",attribution.Owner),("assistant",attribution.Assistant)})
            {
                if(value.Length==0)continue;
                terms.Add($"a.{field}=$p{values.Count}");
                values.Add(value);
            }
            if(terms.Count>1)where.Add("EXISTS (SELECT 1 FROM customer_ops a WHERE "+string.Join(" AND ",terms)+")");
            switch(attribution.FollowUp)
            {
                case DirectoryFollowUp.Pending:
                    where.Add("c.id IN (SELECT customer_id FROM task WHERE done=0)");break;
                case DirectoryFollowUp.Overdue:
                    where.Add($"c.id IN (SELECT customer_id FROM task WHERE done=0 AND due<$p{values.Count})");
                    values.Add(DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture));break;
                case DirectoryFollowUp.Unrecorded:
                    where.Add("c.id NOT IN (SELECT customer_id FROM history WHERE action='回访记录')");break;
            }
        }
        query=query.Trim();
        if(query.Length>0){
            string term="$p"+values.Count;values.Add(query);
            db.CreateFunction("ws_contains",(string? text,string input)=>text?.Contains(input,StringComparison.OrdinalIgnoreCase)==true,isDeterministic:true);
            string Contains(string field)=>query.All(ch=>ch<=127)
                ? $"instr(lower({field}),lower({term}))>0" : $"ws_contains({field},{term})";
            var search=$"{Contains("c.name")} OR {Contains("c.city")} OR {Contains("c.profession")} OR instr(c.raw,{term})>0";
            if(ledger)search+=" OR "+Contains("e.detail")+" OR "+Contains("e.ref")+" OR "+Contains("e.status")+
                " OR EXISTS(SELECT 1 FROM ledger_sheet ls,json_each(ls.fields) f WHERE ls.ref=e.ref AND "+Contains("CAST(f.value AS TEXT)")+")";
            string digits=string.Concat(query.Where(char.IsDigit));
            if(digits.Length>0 && query.All(c=>char.IsDigit(c)||"+() -".Contains(c))){search+=" OR instr(c.phone,$p"+values.Count+")>0";values.Add(digits);}
            where.Add("("+search+")");
        }
        string filter=where.Count==0?"":" WHERE "+string.Join(" AND ",where);
        string order=sort switch {1=>"c.phone,c.id",2=>"c.phone DESC,c.id",_=>ledger?"e.day DESC":"c.id"};
        if(ledger)order+=",e.ref";
        return (from,filter,order,values);
    }
    private const string EntryProjection=",e.kind,e.ref,e.day,e.status,e.detail,e.amount_minor,e.currency,d.confirmed_minor,COALESCE(d.version,0),COALESCE("+LedgerSummarySql+",'')";
    private const string LedgerSummarySql="""
        CASE e.kind WHEN 3 THEN trim(COALESCE(json_extract(sheet.fields,'$.标的代码'),'')||' '||COALESCE(json_extract(sheet.fields,'$.申报数量'),'')||COALESCE(json_extract(sheet.fields,'$.单位'),''))
        WHEN 4 THEN json_extract(sheet.fields,'$.报名渠道')
        WHEN 5 THEN trim(COALESCE(json_extract(sheet.fields,'$.资料状态'),'')||' '||COALESCE(replace(json_extract(sheet.fields,'$.待补项目'),char(10),'、'),''))
        ELSE json_extract(sheet.fields,'$.外部流水号') END
        """;
    private static DirectoryRow ReadDirectoryRow(SqliteDataReader r,bool ledger)
    {
        var customer=ReadCustomer(r);
        return new(customer,ledger?new(customer.Id,(Section)r.GetInt32(18),r.GetString(19),r.GetString(20),r.GetString(21),r.GetString(22),
            r.IsDBNull(23)?null:r.GetInt64(23),r.IsDBNull(24)?"":r.GetString(24),r.IsDBNull(25)?null:r.GetInt64(25),r.GetInt64(26),r.GetString(27)):null);
    }

    internal DirectoryRow[] ReadTableSelection(Section section,string[] keys,int sort,DirectoryScope? report=null)
    {
        bool ledger=section>=Section.Stock;
        using var db=Open(readOnly:true);
        using var transaction=db.BeginTransaction(deferred:true);
        var rows=new List<DirectoryRow>();
        var sql=CustomerProjection+(ledger?EntryProjection:"")+" FROM current_customer c JOIN customer_ops o ON o.customer_id=c.id "+
            (ledger?" JOIN entry e ON e.customer_id=c.id LEFT JOIN deposit_review d ON d.ref=e.ref LEFT JOIN ledger_sheet sheet ON sheet.ref=e.ref":"");
        var scope=section switch{Section.Active=>"c.active=1 AND ",Section.Vip=>"c.vip=1 AND ",_=>""};
        foreach(var batch in keys.Chunk(250)){
            var args=batch.Cast<object?>().ToList();
            string key=ledger?"e.ref":"c.id";
            string filter=ledger?"e.kind="+(int)section+" AND ":scope;
            if(report!=null)filter+=report.Predicate(args)+" AND ";
            using var cmd=Command(db,sql+" WHERE "+filter+key+" IN ("+string.Join(",",batch.Select((_,i)=>"$p"+i))+")",args.ToArray());
            using var r=cmd.ExecuteReader();while(r.Read())rows.Add(ReadDirectoryRow(r,ledger));
        }
        transaction.Commit();
        var sorted=sort switch{
            1=>rows.OrderBy(r=>r.Customer.Number,StringComparer.Ordinal).ThenBy(r=>r.Customer.Id),
            2=>rows.OrderByDescending(r=>r.Customer.Number,StringComparer.Ordinal).ThenBy(r=>r.Customer.Id),
            _ when ledger=>rows.OrderByDescending(r=>r.Entry!.Date,StringComparer.Ordinal),
            _=>rows.OrderBy(r=>r.Customer.Id)
        };
        return sorted.ThenBy(r=>r.Entry?.Reference,StringComparer.Ordinal).ToArray();
    }

}
