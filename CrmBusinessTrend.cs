using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WSNexus;

internal sealed record BusinessWeek(DateOnly Start,DateOnly End,int Open,int High,int Low,int Close,int Total)
{
    internal DateOnly HighDay {get;init;}
    internal DateOnly LowDay {get;init;}
}

internal sealed partial class CrmStore
{
    internal BusinessWeek[] BusinessTrend(DateOnly today,int weeks,Section? kind=null)
    {
        if(weeks<1 || weeks>52)throw new ArgumentOutOfRangeException(nameof(weeks));
        if(kind.HasValue && (kind<Section.Stock || kind>Section.Deposit))throw new ArgumentOutOfRangeException(nameof(kind));
        int weekday=((int)today.DayOfWeek+6)%7;
        var start=today.AddDays(-weekday-7*(weeks-1));
        var daily=Query("""
            SELECT e.day,COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id
            WHERE e.day BETWEEN $p0 AND $p1 AND ($p2=0 OR e.kind=$p2) GROUP BY e.day
            """,start.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),(int?)kind??0)
            .ToDictionary(r=>r[0],r=>int.Parse(r[1],CultureInfo.InvariantCulture));
        var result=new BusinessWeek[weeks];
        for(int i=0;i<weeks;i++)
        {
            var monday=start.AddDays(i*7);
            int days=Math.Min(7,today.DayNumber-monday.DayNumber+1);
            var counts=Enumerable.Range(0,days).Select(day=>daily.GetValueOrDefault(monday.AddDays(day)
                .ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))).ToArray();
            result[i]=new(monday,monday.AddDays(days-1),counts[0],counts.Max(),counts.Min(),counts[^1],counts.Sum()){
                HighDay=monday.AddDays(Array.IndexOf(counts,counts.Max())),LowDay=monday.AddDays(Array.IndexOf(counts,counts.Min()))};
        }
        return result;
    }
}