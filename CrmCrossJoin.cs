using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string CrossJoinSchema="""
        CREATE TABLE cross_join_notice(account TEXT NOT NULL,group_id TEXT NOT NULL,event_id TEXT NOT NULL,other_groups TEXT NOT NULL,
            PRIMARY KEY(account,group_id,event_id), FOREIGN KEY(account,group_id,event_id) REFERENCES member_notice) WITHOUT ROWID;
        CREATE INDEX member_customer_groups ON member(account,customer_id,group_id) WHERE present=1;
        CREATE INDEX device_roster_active_phone ON device_roster(account,phone,group_id) WHERE present=1 AND phone<>'';
        PRAGMA user_version=15;
        """;

    private static void RecordCrossJoin(SqliteConnection db,LocalEvent entry,string phone,long customer,string at)
    {
        // Freeze the evidence at receipt. A later departure or rename must not rewrite an existing alert.
        Run(db,"""
            WITH other_groups AS (
                SELECT group_id FROM member WHERE account=$p0 AND customer_id=$p3 AND present=1 AND at<=$p5 AND group_id<>$p1
                UNION
                SELECT r.group_id FROM device_roster r WHERE r.account=$p0 AND r.phone=$p4 AND r.present=1 AND r.at<=$p5 AND r.group_id<>$p1
                AND NOT EXISTS(SELECT 1 FROM member m WHERE m.account=r.account AND m.group_id=r.group_id AND m.customer_id=$p3)
            )
            INSERT INTO cross_join_notice
            SELECT $p0,$p1,$p2,group_concat(name,'、') FROM (
                SELECT COALESCE(NULLIF(t.title,''),o.group_id) name FROM other_groups o LEFT JOIN group_title t ON t.account=$p0 AND t.group_id=o.group_id
                WHERE NOT EXISTS(SELECT 1 FROM group_lifecycle l WHERE l.account=$p0 AND l.group_id=o.group_id AND l.enabled=0)
                ORDER BY name,o.group_id
            ) HAVING COUNT(*)>0
            """,entry.Account,entry.Group,entry.Key,customer,phone,at);
    }
}
