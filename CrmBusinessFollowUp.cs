using System;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string BusinessLinkSchema="""
        CREATE TABLE task_entry(task_id INTEGER PRIMARY KEY REFERENCES task(id) ON DELETE CASCADE,ref TEXT NOT NULL REFERENCES entry(ref));
        CREATE INDEX task_entry_ref ON task_entry(ref,task_id);
        CREATE TABLE history_entry(history_id INTEGER PRIMARY KEY REFERENCES history(id) ON DELETE CASCADE,ref TEXT NOT NULL REFERENCES entry(ref));
        CREATE INDEX history_entry_ref ON history_entry(ref,history_id);
        INSERT INTO history_entry(history_id,ref)
            SELECT h.id,e.ref FROM history h JOIN entry e ON e.ref=substr(h.detail,1,instr(h.detail,' / ')-1) AND e.customer_id=h.customer_id
            WHERE h.action IN ('台账登记','台账修订') AND instr(h.detail,' / ')>1;
        PRAGMA user_version=11;
        """;

    private static void RequireEntryOwner(SqliteConnection db,int owner,string? reference)
    {
        if(reference!=null && Scalar(db,"SELECT 1 FROM entry WHERE ref=$p0 AND customer_id=$p1",reference,owner)==null)
            throw new InvalidOperationException("此笔业务与当前客户不匹配。");
    }
    private static void InsertFollowUpTask(SqliteConnection db,long owner,string title,DateTime due,string? reference)
    {
        Run(db,"INSERT INTO task(customer_id,title,due) VALUES($p0,$p1,$p2)",owner,title,due.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
        if(reference!=null)Run(db,"INSERT INTO task_entry(task_id,ref) VALUES(last_insert_rowid(),$p0)",reference);
    }
    internal string[][] EntryHistory(Entry entry,int page,int size)=>Query("""
        SELECT h.at,h.action,h.detail FROM history_entry link JOIN history h ON h.id=link.history_id
        JOIN entry e ON e.ref=link.ref AND e.customer_id=h.customer_id JOIN reporting_customer c ON c.id=e.customer_id
        WHERE e.ref=$p0 AND e.customer_id=$p1 ORDER BY h.id DESC LIMIT $p2 OFFSET $p3
        """,entry.Reference,entry.CustomerId,size+1,(long)page*size);
}
