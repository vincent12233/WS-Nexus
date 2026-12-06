using System;
using System.Globalization;

namespace WSNexus;

/// <summary>
/// 群组监控顶部的当日画像。只聚合已经落地的事实：
/// 进群/退群来自 member_event 的事件时间（按本机日期），
/// 待确认提醒来自 member_notice 未处理队列，在群关系来自 member 当前状态。
/// 账号为空时统计全部专用账号。
/// </summary>
internal sealed partial class CrmStore
{
    internal readonly record struct GroupPulseSnapshot(int JoinsToday, int LeavesToday, int PendingNotices, int LiveRelations);

    internal GroupPulseSnapshot GroupPulse(string account, DateTime today)
    {
        string day = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var row = Query("""
            SELECT
              (SELECT COUNT(*) FROM member_event WHERE kind='进群' AND date(at,'localtime')=$p0 AND ($p1='' OR account=$p1)),
              (SELECT COUNT(*) FROM member_event WHERE kind='退群' AND date(at,'localtime')=$p0 AND ($p1='' OR account=$p1)),
              (SELECT COUNT(*) FROM member_notice WHERE handled=0 AND ($p1='' OR account=$p1)),
              (SELECT COUNT(*) FROM member WHERE present=1 AND ($p1='' OR account=$p1))
            """, day, account)[0];
        return new GroupPulseSnapshot(
            int.Parse(row[0], CultureInfo.InvariantCulture),
            int.Parse(row[1], CultureInfo.InvariantCulture),
            int.Parse(row[2], CultureInfo.InvariantCulture),
            int.Parse(row[3], CultureInfo.InvariantCulture));
    }
}
