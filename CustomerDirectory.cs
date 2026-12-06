using System;
using System.Collections.Generic;
using System.Linq;

namespace WSNexus;

internal enum Section { Master, Active, Vip, Stock, Registration, Account, Deposit }

internal static class LedgerCatalog
{
    internal static readonly string[] Names=["跟票","报名","开户","入金"];
    private static readonly string[][] States=[
        ["跟进中","已结束"],["待确认","已确认","已取消"],["待办理","办理中","已开户","已取消"],["待核实","已核实","已撤销"]
    ];
    internal static string Name(Section kind)=>Names[(int)kind-(int)Section.Stock];
    internal static string[] Statuses(Section kind)=>States[(int)kind-(int)Section.Stock];
}

internal sealed partial record Customer(int Id, string Name, string RawNumber, string Number,
    string? Profession, string? City, int? Age, bool? Investor, int? Years,
    string Notes, bool Active = false, bool Vip = false)
{
    public string Investment => Investor switch
    {
        true => Years is int y ? $"是 · {y} 年" : "是 · 年限未知",
        false => "否",
        null => "未知"
    };

    public bool Matches(string query)
    {
        if (Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (City?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (Profession?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            RawNumber.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        var digits = string.Concat(query.Where(char.IsDigit));
        return digits.Length > 0 && query.All(c => char.IsDigit(c) || "+() -".Contains(c)) &&
            Number.Contains(digits, StringComparison.Ordinal);
    }
}

internal sealed record Entry(int CustomerId, Section Section, string Reference, string Date, string Status, string Detail="", long? AmountMinor=null, string Currency="", long? ConfirmedMinor=null, long ReviewVersion=0,string LedgerSummary="");
internal sealed record DirectoryRow(Customer Customer, Entry? Entry);

internal static class CustomerDirectory
{
    // Fictional NANP 555-01xx numbers. The preview never loads an address book.
    internal static readonly Customer[] SeedCustomers =
    [
        new(1,"林澈","+1 (415) 555-0101","+14155550101","建筑师","旧金山",34,true,6,"偏好下午沟通",true,true),
        new(2,"周宁","+1 (206) 555-0102","+12065550102","产品经理","西雅图",29,true,3,"周五安排跟进",true),
        new(3,"许知远","+1 (212) 555-0103","+12125550103","工程师","纽约",42,true,12,"关注长期配置",false,true),
        new(4,"沈禾","+1 (617) 555-0104","+16175550104","教师","波士顿",36,false,null,"首次联系"),
        new(5,"陆遥","+1 (312) 555-0105","+13125550105","设计师","芝加哥",31,null,null,"待补充投资经历",true),
        new(6,"程明","+1 (415) 555-0106","+14155550106",null,"旧金山",null,null,null,"等待客户确认资料"),
        new(7,"苏晴","+1 (206) 555-0107","+12065550107","会计师","西雅图",38,true,8,"已确认报名",false,true),
        new(8,"江屿","+1 (512) 555-0108","+15125550108","研究员","奥斯汀",27,false,null,"偏好文字沟通"),
        new(9,"叶嘉","+1 (212) 555-0109","+12125550109","编辑","纽约",33,true,4,"下周回访",true)
    ];

    internal static readonly Entry[] SeedEntries =
    [
        new(1,Section.Stock,"GT-001","2026-12-01","跟进中"),
        new(1,Section.Stock,"GT-002","2026-12-03","已结束"),
        new(3,Section.Stock,"GT-003","2026-12-04","跟进中"),
        new(7,Section.Registration,"BM-001","2026-12-02","已确认"),
        new(2,Section.Registration,"BM-002","2026-12-03","待确认"),
        new(3,Section.Account,"KH-001","2026-12-02","已开户"),
        new(3,Section.Deposit,"RJ-001","2026-12-04","待核实")
    ];

}
