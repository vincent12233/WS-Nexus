using Microsoft.Data.Sqlite;
using System;
using System.IO;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private static readonly string[] GroupTables = ["member","member_event","member_notice","receipt","tracked","group_title","group_setting","group_observation","snapshot_event","identity_map","identity_conflict","identity_event","avatar_job"];
    private static void CreateGuards(SqliteConnection db)
    {
        Run(db,"""
            CREATE TABLE workspace_origin(singleton INTEGER PRIMARY KEY CHECK(singleton=1), id TEXT NOT NULL, kind TEXT NOT NULL CHECK(kind IN ('普通','演示')));
            CREATE TABLE pending_departure(account TEXT NOT NULL,group_id TEXT NOT NULL,event_id TEXT NOT NULL,phone TEXT NOT NULL,at TEXT NOT NULL,PRIMARY KEY(account,group_id,event_id));
            CREATE TABLE legacy_receipt AS SELECT *,CAST(NULL AS TEXT) reason FROM receipt WHERE 0;
            CREATE TABLE disabled_account(name TEXT PRIMARY KEY REFERENCES account(name));
            CREATE INDEX customer_name ON customer(name);
            CREATE INDEX customer_flags ON customer(vip,active,id);
            CREATE INDEX ledger_page ON entry(kind,day DESC,ref);
            """);
        void Scope(string table,string kind)
        {
            foreach(var operation in new[]{"INSERT","UPDATE"})
                Run(db,$"""
                    CREATE TRIGGER guard_{table}_{operation} BEFORE {operation} ON {table}
                    WHEN NOT EXISTS(SELECT 1 FROM account a WHERE a.name=NEW.account AND a.kind='{kind}' AND NOT EXISTS(SELECT 1 FROM disabled_account d WHERE d.name=a.name))
                    BEGIN SELECT RAISE(ABORT,'账号类型不匹配或账号已停用'); END
                    """);
        }
        Scope("message","普通 WS"); Scope("draft","普通 WS");
        foreach(var table in GroupTables)Scope(table,"专用 WS");
        Scope("pending_departure","专用 WS");
        foreach(var operation in new[]{"INSERT","UPDATE"})
            Run(db,$"""
                CREATE TRIGGER receipt_scope_{operation} BEFORE {operation} ON receipt
                WHEN NOT EXISTS(SELECT 1 FROM tracked t JOIN member m ON m.account=t.account AND m.group_id=t.group_id
                    WHERE t.account=NEW.account AND t.group_id=NEW.group_id AND t.message_id=NEW.message_id
                    AND t.state='等待回执' AND m.customer_id=NEW.customer_id)
                BEGIN SELECT RAISE(ABORT,'回执缺少有效追踪或成员归属'); END
                """);
        Run(db,"""
            CREATE TRIGGER retain_account BEFORE DELETE ON account BEGIN SELECT RAISE(ABORT,'有来源身份的账号请停用'); END;
            CREATE TRIGGER stable_role BEFORE UPDATE OF name,kind ON account WHEN OLD.name<>NEW.name OR OLD.kind<>NEW.kind
            BEGIN SELECT RAISE(ABORT,'账号身份与角色不可变更'); END;
            """);
    }
    private static void InstallGuards(SqliteConnection db,string id,string kind)
    {
        if(kind=="普通" && Scalar(db,"SELECT 1 FROM preference WHERE name='demo-seeded'")!=null)
            throw new InvalidDataException("工作区含演示来源标记，迁移已取消。");
        ValidateAccountRows(db);
        CreateGuards(db);
        const string orphan="NOT EXISTS(SELECT 1 FROM tracked t WHERE t.account=receipt.account AND t.group_id=receipt.group_id AND t.message_id=receipt.message_id) OR NOT EXISTS(SELECT 1 FROM member m WHERE m.account=receipt.account AND m.group_id=receipt.group_id AND m.customer_id=receipt.customer_id)";
        Run(db,"INSERT INTO legacy_receipt SELECT *, '升级前缺少追踪或成员归属' FROM receipt WHERE "+orphan);
        Run(db,"DELETE FROM receipt WHERE "+orphan);
        Run(db,"INSERT INTO workspace_origin VALUES(1,$p0,$p1)",id,kind);
        Run(db,"PRAGMA user_version=8");
    }
    private static void RequireRole(SqliteConnection db,string account,string role)
    {
        if(Scalar(db,"SELECT 1 FROM account WHERE name=$p0 AND kind=$p1 AND name NOT IN (SELECT name FROM disabled_account)",account,role)==null)
            throw new InvalidOperationException("账号不存在、已停用或业务类型不匹配。");
    }
    internal void SetAccountEnabled(string name,bool enabled)=>Write(db=>{
        if(Scalar(db,"SELECT 1 FROM account WHERE name=$p0",name)==null)throw new ArgumentException("账号不存在。");
        if(enabled)Run(db,"DELETE FROM disabled_account WHERE name=$p0",name);
        else {
            Run(db,"INSERT OR IGNORE INTO disabled_account VALUES($p0)",name);
            Run(db,"UPDATE feed_state SET state='已暂停' WHERE account=$p0",name);
        }
        Audit(db,enabled?"启用账号":"停用账号",name);
    });
    private void RequireDemo()
    {
        if(WorkspaceKind!="演示")throw new InvalidOperationException("合成头像事件仅允许在演示工作区使用。");
    }
}
