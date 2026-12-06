using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string UnreadSchema="""
        CREATE TABLE inbox_unread(seq INTEGER PRIMARY KEY AUTOINCREMENT,account TEXT NOT NULL REFERENCES account(name),
          peer TEXT NOT NULL,private_id INTEGER UNIQUE REFERENCES message(id) ON DELETE CASCADE,
          group_key TEXT,author TEXT,FOREIGN KEY(account,peer,group_key,author) REFERENCES inbox_group_text(account,group_id,id,author) ON DELETE CASCADE,
          UNIQUE(account,peer,group_key,author),CHECK((private_id IS NOT NULL AND group_key IS NULL AND author IS NULL)
          OR (private_id IS NULL AND group_key IS NOT NULL AND author IS NOT NULL)));
        CREATE INDEX inbox_unread_peer ON inbox_unread(account,peer,seq);
        CREATE VIEW visible_inbox_unread AS SELECT u.* FROM inbox_unread u
          WHERE NOT EXISTS(SELECT 1 FROM disabled_account d WHERE d.name=u.account)
          AND ((u.private_id IS NOT NULL AND EXISTS(SELECT 1 FROM private_chat_scope s WHERE s.account=u.account AND s.phone=u.peer)
          AND NOT EXISTS(SELECT 1 FROM excluded x WHERE x.phone=u.peer)
          AND NOT EXISTS(SELECT 1 FROM customer c JOIN archived a ON a.customer_id=c.id WHERE c.phone=u.peer))
          OR (u.group_key IS NOT NULL AND EXISTS(SELECT 1 FROM inbox_joined j WHERE j.account=u.account AND j.group_id=u.peer)));
        PRAGMA user_version=21;
        """;
    internal event Action<string,string,bool>? UnreadChanged;
    internal record UnreadCount(string Account,string Peer,int Count,long Through);
    internal UnreadCount[] UnreadCounts()=>Query("SELECT account,peer,count(*),max(seq) FROM visible_inbox_unread GROUP BY account,peer")
        .Select(r=>new UnreadCount(r[0],r[1],int.Parse(r[2]),long.Parse(r[3]))).ToArray();
    private static void AddPrivateUnread(SqliteConnection db,string account,string phone,string source)=>
        Run(db,"INSERT INTO inbox_unread(account,peer,private_id) SELECT account,phone,id FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2 AND direction='收件'",account,phone,source);
    internal void ReadThrough(string account,string peer,long through){
        if(through<=0)return;
        int changed=0;
        Write(db=>changed=Run(db,"DELETE FROM inbox_unread WHERE account=$p0 AND peer=$p1 AND seq<=$p2",account,peer,through));
        if(changed>0)UnreadChanged?.Invoke(account,peer,false);
    }
    // Clears local unread and returns the WhatsApp message ids so the phone shows the same chat as read.
    internal string[] ReadPrivateThrough(string account,string peer,long through){
        if(through<=0)return [];
        string[] keys=[];
        Write(db=>{
            keys=ReadRows(Command(db,"""
                SELECT DISTINCT substr(m.source_id,instr(m.source_id,'/')+1) FROM inbox_unread u JOIN message m ON m.id=u.private_id
                WHERE u.account=$p0 AND u.peer=$p1 AND u.seq<=$p2 AND
                      (m.source_id LIKE 'WS-CHAT/%' OR m.source_id LIKE 'WS-MEDIA/%')
                """,account,peer,through)).Select(r=>r[0]).Where(k=>k.Length>0).Distinct().ToArray();
            // The receipt queue commits with the same transaction that removes the unread rows, so a crash
            // between the two can never lose the ids that the next open would have no way to recover.
            if(keys.Length>0){
                string key=ReadPendingKey(account,peer);
                var merged=PendingFrom(Scalar(db,"SELECT value FROM preference WHERE name=$p0",key) as string)
                    .Concat(keys).Distinct().ToArray();
                Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,JsonSerializer.Serialize(merged));
            }
            if(Run(db,"DELETE FROM inbox_unread WHERE account=$p0 AND peer=$p1 AND seq<=$p2",account,peer,through)>0)
                UnreadChanged?.Invoke(account,peer,false);
        });
        return keys;
    }
    // Receipts that could not reach WhatsApp yet are kept per account and peer, so a later open or reconnect
    // still has message ids to send even though the local unread rows are already gone.
    private const string ReadPendingPrefix="chat.read/";
    // The account name is hex encoded so a name containing "/" cannot make one account's rows look like a
    // child account's, and the prefix is plain ASCII for exact SQLite substring matching.
    private static string ReadPendingKey(string account,string peer)=>
        ReadPendingPrefix+Convert.ToHexString(Encoding.UTF8.GetBytes(account))+"/"+peer;
    private static string[] PendingFrom(string? raw)
    {
        if(string.IsNullOrEmpty(raw))return [];
        try{return (JsonSerializer.Deserialize<string[]>(raw) ?? []).Where(id=>id.Length is >0 and <=160).ToArray();}
        catch(JsonException){return [];}
    }
    internal string[] PendingReads(string account,string peer)=>
        PendingFrom(Preference(ReadPendingKey(account,peer),"")).Distinct().ToArray();
    internal void AddPendingReads(string account,string peer,IEnumerable<string> ids)
    {
        var add=ids.Where(id=>id.Length is >0 and <=160).ToArray();
        if(add.Length==0)return;
        string key=ReadPendingKey(account,peer);
        Write(db=>{
            var merged=PendingFrom(Scalar(db,"SELECT value FROM preference WHERE name=$p0",key) as string)
                .Concat(add).Distinct().ToArray();
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,JsonSerializer.Serialize(merged));
        });
    }
    internal void DropPendingReads(string account,string peer,IEnumerable<string> ids)
    {
        var drop=ids.ToHashSet(StringComparer.Ordinal);
        if(drop.Count==0)return;
        string key=ReadPendingKey(account,peer);
        Write(db=>{
            var left=PendingFrom(Scalar(db,"SELECT value FROM preference WHERE name=$p0",key) as string)
                .Where(id=>!drop.Contains(id)).ToArray();
            if(left.Length==0)Run(db,"DELETE FROM preference WHERE name=$p0",key);
            else Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,JsonSerializer.Serialize(left));
        });
    }
    internal string[] PendingReadPeers(string account)
    {
        string prefix=ReadPendingPrefix+Convert.ToHexString(Encoding.UTF8.GetBytes(account))+"/";
        return Query("SELECT name FROM preference WHERE substr(name,1,$p0)=$p1 AND value<>'[]'",prefix.Length,prefix)
            .Select(r=>r[0].Substring(prefix.Length)).Where(peer=>peer.Length>0).ToArray();
    }
    // Sends queued receipts in batches of at most 100 and drops each batch only after send confirms the bridge
    // accepted it. A failed or unconfirmed batch stops the drain and leaves everything unsent in the queue.
    internal static async Task<int> DrainReadQueue(Func<string[]> pending,Func<string[],Task<bool>> send,Action<string[]> drop,Func<bool> online)
    {
        while(online()){
            var ids=pending();
            if(ids.Length==0)return 0;
            var batch=ids.Take(100).ToArray();
            if(!await send(batch))return pending().Length;
            drop(batch);
        }
        return pending().Length;
    }
    internal string InboxPeerLabel(string account,string peer){
        if(IsGroupInbox(account))return Query("SELECT title FROM group_title WHERE account=$p0 AND group_id=$p1",account,peer).FirstOrDefault()?[0]??"群聊";
        var label=Query("""
            SELECT COALESCE(NULLIF(c.name,''),d.name,'') FROM private_chat_scope s
            LEFT JOIN current_customer c ON c.phone=s.phone LEFT JOIN private_chat_directory d ON d.account=s.account AND d.phone=s.phone
            WHERE s.account=$p0 AND s.phone=$p1
            """,account,peer).FirstOrDefault()?[0];
        return string.IsNullOrWhiteSpace(label)?"尾号 "+peer[^Math.Min(peer.Length,4)..]:label;
    }
    internal bool CanOpenInboxPeer(string account,string peer)=>IsGroupInbox(account)
        ? Query("SELECT 1 FROM inbox_joined j WHERE account=$p0 AND group_id=$p1 AND NOT EXISTS(SELECT 1 FROM disabled_account d WHERE d.name=j.account)",account,peer).Length!=0
        : Query("""
            SELECT 1 FROM private_chat_scope s JOIN account a ON a.name=s.account AND a.kind='普通 WS' WHERE s.account=$p0 AND s.phone=$p1
            AND NOT EXISTS(SELECT 1 FROM disabled_account WHERE name=s.account) AND NOT EXISTS(SELECT 1 FROM excluded WHERE phone=s.phone)
            AND NOT EXISTS(SELECT 1 FROM archived ar JOIN customer c ON c.id=ar.customer_id WHERE c.phone=s.phone)
            """,account,peer).Length!=0;
}
