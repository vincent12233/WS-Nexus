using System;
using System.Threading;

namespace WSNexus;

internal sealed record AnalysisSlice(string? From=null,string? To=null,Section? Kind=null,string? Status=null,string? Currency=null,bool Verified=false,int? Owner=null)
{
    internal object?[] Parameters=>[From,To,(int?)Kind,Status,Currency,Verified,Owner];
}

internal sealed partial class CrmStore
{
    private const string AnalysisSource="""
         FROM entry e JOIN reporting_customer c ON c.id=e.customer_id LEFT JOIN deposit_review d ON d.ref=e.ref
         WHERE ($p0 IS NULL OR e.day>=$p0) AND ($p1 IS NULL OR e.day<=$p1) AND ($p2 IS NULL OR e.kind=$p2)
           AND ($p3 IS NULL OR e.status=$p3) AND ($p4 IS NULL OR e.currency=$p4)
           AND ($p5=0 OR (e.kind=6 AND e.status='已核实' AND d.confirmed_minor IS NOT NULL))
           AND ($p6 IS NULL OR e.customer_id=$p6)
        """;

    internal string[][] AnalysisTotals(AnalysisSlice scope,CancellationToken token)
    {
        string columns=scope.Verified?"e.currency,SUM(d.confirmed_minor)":"e.kind,e.status";
        string group=scope.Verified?"e.currency":"e.kind,e.status";
        return Query(token,"SELECT "+columns+",COUNT(DISTINCT c.id),COUNT(*) "+AnalysisSource+" GROUP BY "+group+" ORDER BY "+group,scope.Parameters);
    }

    internal string[][] AnalysisRows(AnalysisSlice scope,bool people,int page,int size,CancellationToken token)
    {
        if(page<0 || size is <1 or >100)throw new ArgumentOutOfRangeException();
        string select=people?"SELECT c.id,c.name,c.phone,COUNT(*) ":"SELECT e.ref,c.id,c.name,c.phone,e.kind,e.status,e.day,e.detail,e.currency,d.confirmed_minor ";
        string order=people?" GROUP BY c.id ORDER BY c.name,c.id":" ORDER BY e.day DESC,e.ref";
        return Query(token,select+AnalysisSource+order+" LIMIT $p7 OFFSET $p8",[..scope.Parameters,size+1,(long)page*size]);
    }
}
