using System;
using System.Globalization;

namespace WSNexus;

internal readonly record struct BusinessPulseSnapshot(int TodayEntries,int WeekEntries,int PendingEntries,int UnverifiedDeposits);

internal sealed partial class CrmStore
{
    // Only aggregates of facts already recorded: journal entries visible through the reporting customer view,
    // open follow-up links to an entry, and deposit declarations whose status is still 待核实.
    internal BusinessPulseSnapshot BusinessPulse(DateTime today)
    {
        string day=today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        string week=WeekStart(today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var row=Query("""
            SELECT
              (SELECT COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE e.day=$p0),
              (SELECT COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE e.day>=$p1),
              (SELECT COUNT(DISTINCT l.ref) FROM task_entry l JOIN task t ON t.id=l.task_id
                 JOIN entry e ON e.ref=l.ref JOIN reporting_customer c ON c.id=e.customer_id WHERE t.done=0),
              (SELECT COUNT(*) FROM entry e JOIN reporting_customer c ON c.id=e.customer_id WHERE e.kind=6 AND e.status='待核实')
            """,day,week)[0];
        int Int(string value)=>int.Parse(value,CultureInfo.InvariantCulture);
        return new(Int(row[0]),Int(row[1]),Int(row[2]),Int(row[3]));
    }
}
