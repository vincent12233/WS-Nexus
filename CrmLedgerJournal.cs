using System;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed record JournalFilter(int Kind,string? From,string? Through,int Scope,string Today,string Search)
{
    internal object?[] Parameters => [Kind,From,Through,Scope,Today,Search,
        Search.Any(char.IsAsciiDigit) && Search.All(c=>char.IsAsciiDigit(c)||"+()- .".Contains(c))?string.Concat(Search.Where(char.IsAsciiDigit)):null];
}

internal sealed partial class CrmStore
{
    internal const int JournalPageSize=30;
    private const string JournalRows="""
        SELECT e.ref AS ref,e.day AS day,e.kind,c.name,c.phone,e.status,e.detail,e.currency,e.amount_minor,d.confirmed_minor,
            (SELECT COUNT(*) FROM task_entry l JOIN task t ON t.id=l.task_id WHERE l.ref=e.ref AND t.done=0) AS pending,
            (SELECT min(t.due) FROM task_entry l JOIN task t ON t.id=l.task_id WHERE l.ref=e.ref AND t.done=0) AS next_due
        FROM entry e JOIN reporting_customer c ON c.id=e.customer_id LEFT JOIN deposit_review d ON d.ref=e.ref
        WHERE ($p0=0 OR e.kind=$p0) AND ($p1 IS NULL OR e.day>=$p1) AND ($p2 IS NULL OR e.day<=$p2)
            AND ($p3=0 OR ($p3=1 AND e.status IN ('跟进中','待确认','待办理','办理中','待核实')) OR ($p3=2 AND pending>0) OR ($p3=3 AND next_due<=$p4))
            AND ($p5='' OR instr(lower(e.ref),lower($p5))>0 OR instr(lower(e.detail),lower($p5))>0 OR instr(lower(c.name),lower($p5))>0 OR instr(c.phone,$p5)>0
                 OR ($p6 IS NOT NULL AND instr(c.phone,$p6)>0))
        """;
    private const string JournalOrder=" ORDER BY day DESC,ref";
    internal string[][] ExportJournal(JournalFilter filter)=>Query(JournalRows+JournalOrder,filter.Parameters);

    internal (string[][] Rows,int Index,int Total) ReadJournalPage(JournalFilter filter,int page,string? locate=null)
    {
        using var db=Open(readOnly:true);
        using var snapshot=db.BeginTransaction(deferred:true);
        SqliteCommand Cmd(string sql,params object?[] args)
        {
            var cmd=Command(db,sql,args);
            cmd.Transaction=snapshot;return cmd;
        }
        var parameters=filter.Parameters;
        using var count=Cmd("SELECT count(*) FROM ("+JournalRows+")",parameters);
        int total=Convert.ToInt32(count.ExecuteScalar());
        if(locate!=null)
        {
            using var position=Cmd("SELECT pos FROM (SELECT ref,row_number() OVER("+JournalOrder+")-1 AS pos FROM ("+JournalRows+")) WHERE ref=$p7",[..parameters,locate]);
            if(position.ExecuteScalar() is long index)page=(int)(index/JournalPageSize);
        }
        page=Math.Clamp(page,0,Math.Max(0,total-1)/JournalPageSize);
        using var read=Cmd(JournalRows+JournalOrder+" LIMIT $p7 OFFSET $p8",[..parameters,JournalPageSize,(long)page*JournalPageSize]);
        var rows=ReadRows(read);
        snapshot.Commit();
        return (rows,page,total);
    }
}
