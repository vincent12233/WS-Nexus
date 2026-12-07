using System;
using System.Globalization;

namespace WSNexus;

internal sealed partial class CrmStore
{
    // Bulk queue actions keep the same per-event rules; they only remove repeated one-by-one clicks.
    internal int ConfirmNotices(string account,string group)
    {
        int changed=0;
        Write(db=>{
            RequireRole(db,account,"专用 WS");
            changed=Run(db,"UPDATE member_notice SET handled=1 WHERE account=$p0 AND group_id=$p1 AND handled=0",account,group);
            if(changed>0)Audit(db,"确认全部提醒",account+" / "+group+" / "+changed.ToString(CultureInfo.InvariantCulture));
        });
        return changed;
    }
    internal (int Recovered,int Failed) RetryGroupFailures(string account,string group)
    {
        int recovered=0,failed=0;
        foreach(var row in Query("SELECT seq FROM group_inbox WHERE account=$p0 AND group_id=$p1 AND state='异常' ORDER BY seq LIMIT 500",account,group))
        {
            if(ProcessGroupEvent(long.Parse(row[0],CultureInfo.InvariantCulture))=="已处理")recovered++;else failed++;
        }
        if(recovered>0)Write(db=>Audit(db,"重试异常事件",account+" / "+group+" / 恢复 "+recovered+" / 仍异常 "+failed));
        return(recovered,failed);
    }
}
