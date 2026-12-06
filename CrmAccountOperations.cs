using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed record FeedAlert(string Kind,string Account,string Record,string Group,string Label);

internal sealed partial class CrmStore
{
    private static void RecordFeedAudit(SqliteConnection db,string account,string action,string? file,string reason,string? digest=null)=>
        Audit(db,action,JsonSerializer.Serialize(new{account,file,reason,digest}));

    internal bool HasManagedAccount(string account)=>Query("SELECT 1 FROM account WHERE name=$p0",account).Length>0;
    internal const string AccountStates="""
        SELECT a.name,a.kind,a.folder,COALESCE(s.state,'未配置') AS receiving,
            CASE WHEN d.name IS NOT NULL THEN '已停用' ELSE '已启用' END AS enabled,s.result
        FROM account a LEFT JOIN feed_state s ON s.account=a.name LEFT JOIN disabled_account d ON d.name=a.name
        """;
    public string[][] ManagedAccounts(string? kind,string? state,string name)=>Query(
        "SELECT * FROM ("+AccountStates+") WHERE ($p0 IS NULL OR kind=$p0) AND ($p1 IS NULL OR enabled=$p1 OR receiving=$p1) AND instr(lower(name),lower($p2))>0 ORDER BY kind,name",
        kind,state,name);

    // Only records written with explicit account ownership can appear in an account's log.
    // Older management actions stored the exact account name in detail.
    private const string AccountAuditRows="""
        SELECT id,at,action,detail,
            CASE WHEN action IN ('本地接收失败','本地批次入库') AND json_valid(detail) THEN detail END AS payload,
            CASE WHEN action IN ('新增本地账号','启用账号','停用账号','接收中','已暂停','启用本地目录接收','停止本地目录接收') THEN detail END AS owner
        FROM audit
        """;
    internal string[][] AccountAudit(string? account,bool failuresOnly=false)=>Query("""
        SELECT id,at,action,coalesce(json_extract(payload,'$.account'),owner),json_extract(payload,'$.file'),
               coalesce(json_extract(payload,'$.reason'),detail),json_extract(payload,'$.digest')
        FROM (
        """+AccountAuditRows+"""
        ) WHERE ($p0 IS NULL OR coalesce(json_extract(payload,'$.account'),owner)=$p0)
          AND ($p1=0 OR action='本地接收失败') ORDER BY id DESC
        """,account,failuresOnly);
}
