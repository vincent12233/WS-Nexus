using System;
using System.Globalization;
using System.Linq;

namespace WSNexus;

/// <summary>
/// 客户主档顶部的画像统计。只统计本机已落库的事实：
/// 建档时间来自 customer_created（v29 起的新客户，历史客户不追溯），
/// 入金来自入金台账并按币种分别展示，群组关系只计在群状态。
/// </summary>
internal sealed partial class CrmStore
{
    internal readonly record struct CustomerPulseSnapshot(int NewThisWeek, int PendingTasks, string DepositText, int LiveRelations);

    internal static DateTime WeekStart(DateTime today)
    {
        int offset = ((int)today.DayOfWeek + 6) % 7;
        return today.Date.AddDays(-offset);
    }

    internal CustomerPulseSnapshot CustomerPulse(DateTime today)
    {
        string since = WeekStart(today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var row = Query("""
            SELECT
              (SELECT COUNT(*) FROM customer_created WHERE at>=substr($p0,1,10)),
              (SELECT COUNT(*) FROM task WHERE done=0),
              (SELECT COUNT(*) FROM member WHERE present=1)
            """, since)[0];
        var deposits = Query("SELECT IFNULL(currency,'CNY'),SUM(amount_minor) FROM entry WHERE kind=6 AND day>=substr($p0,1,10) GROUP BY 1 ORDER BY 1", since);
        string depositText = deposits.Length == 0
            ? "¥0"
            : string.Join(" · ", deposits.Select(part =>
            {
                string currency = part[0].Length == 0 ? "CNY" : part[0];
                string amount = (long.Parse(part[1], CultureInfo.InvariantCulture) / 100m).ToString("N0", CultureInfo.InvariantCulture);
                return currency == "CNY" ? "¥" + amount : currency + " " + amount;
            }));
        return new CustomerPulseSnapshot(
            int.Parse(row[0], CultureInfo.InvariantCulture),
            int.Parse(row[1], CultureInfo.InvariantCulture),
            depositText,
            int.Parse(row[2], CultureInfo.InvariantCulture));
    }
}
