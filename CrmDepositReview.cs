using System;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string DepositReviewSchema = """
        CREATE TABLE deposit_review(ref TEXT PRIMARY KEY REFERENCES entry(ref),confirmed_minor INTEGER CHECK(confirmed_minor>0),
            version INTEGER NOT NULL DEFAULT 1);
        """;

    private static void UpgradeDepositReview(SqliteConnection db)
    {
        Run(db,DepositReviewSchema);
        Run(db,"""
            INSERT INTO deposit_review(ref,confirmed_minor)
            SELECT ref,CASE WHEN status='已核实' AND amount_minor>0 THEN amount_minor END FROM entry WHERE kind=6;
            PRAGMA user_version=6;
            """);
    }

    private static long? ConfirmedDeposit(string status,decimal? value)
    {
        if(status=="已核实")
        {
            if(value is null or <=0 || decimal.Round(value.Value,2)!=value)
                throw new ArgumentException("请填写已核实金额，最多两位小数。");
            return checked((long)(value.Value*100));
        }
        if(value.HasValue) throw new ArgumentException("仅已核实入金可登记核实金额。");
        return null;
    }
}
