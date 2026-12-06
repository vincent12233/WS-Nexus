using Microsoft.Data.Sqlite;
using System;
using System.Globalization;

namespace WSNexus;

internal sealed record MasterAttribution(string Channel="", string Page="", string Assistant="");

internal sealed partial record Customer
{
    internal static readonly (string Title,int Width)[] MasterColumns =
    [
        ("客户",172),("原始号码",154),("标准号码",142),("职业",94),("所在城市",98),("年龄",52),
        ("是否股民 / 投资年限",144),("备注",188),("渠道",112),("页面",130),("助理",94),
        ("进群状态",120),("客户阶段",110),("热聊",58),("VIP",58),("群编号",184)
    ];

    internal MasterAttribution Attribution { get; init; } = new();
    internal string Stage { get; init; } = "";
    internal string GroupStatus { get; init; } = "未知";
    internal string GroupNumbers { get; init; } = "";
    internal string MasterInvestment => Years is int years && Investor!=true ? $"{Investment} · {years} 年" : Investment;

    internal string[] MasterValues() => [
        Name,RawNumber,Number,Profession??"",City??"",Age?.ToString(CultureInfo.InvariantCulture)??"",
        MasterInvestment,Notes,Attribution.Channel,Attribution.Page,Attribution.Assistant,GroupStatus,
        Stage,Active?"是":"否",Vip?"是":"否",GroupNumbers
    ];
}

internal sealed partial class CrmStore
{
    private const string MasterSchema="""
        ALTER TABLE customer_ops ADD COLUMN channel TEXT NOT NULL DEFAULT '';
        ALTER TABLE customer_ops ADD COLUMN source_page TEXT NOT NULL DEFAULT '';
        ALTER TABLE customer_ops ADD COLUMN assistant TEXT NOT NULL DEFAULT '';
        CREATE INDEX member_by_customer ON member(customer_id,account,group_id);
        """;

    private static void UpgradeMaster(SqliteConnection db)
    {
        Run(db,MasterSchema);
        Run(db,"PRAGMA user_version=4");
    }

    internal void SaveAttribution(int id,MasterAttribution before,MasterAttribution after)=>Write(db=>{
        RequireActive(db,id);
        if(Run(db,"""
            UPDATE customer_ops SET channel=$p1,source_page=$p2,assistant=$p3
            WHERE customer_id=$p0 AND channel=$p4 AND source_page=$p5 AND assistant=$p6
            """,id,after.Channel.Trim(),after.Page.Trim(),after.Assistant.Trim(),before.Channel,before.Page,before.Assistant)!=1)
            throw new InvalidOperationException("渠道、页面或助理已更新，请重新打开主档。");
        foreach(var (field,oldValue,newValue) in new[]{("渠道",before.Channel,after.Channel.Trim()),
            ("页面",before.Page,after.Page.Trim()),("助理",before.Assistant,after.Assistant.Trim())})
            if(oldValue!=newValue)RecordHistory(db,id,field,oldValue+" → "+newValue);
    });
}
