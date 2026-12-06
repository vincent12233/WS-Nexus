using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal const string SupportInbox="客服群专席", VipInbox="VIP群专席";
    internal static bool IsGroupInbox(string account)=>SeatOf(account,SupportInbox) || VipSeat(account);

    private const string GroupInboxSchema="""
        CREATE TABLE inbox_group_account(account TEXT PRIMARY KEY REFERENCES account(name),role TEXT NOT NULL UNIQUE CHECK(role IN('support','vip')));
        CREATE TABLE inbox_joined(account TEXT NOT NULL REFERENCES inbox_group_account,group_id TEXT NOT NULL,
            PRIMARY KEY(account,group_id)) WITHOUT ROWID;
        CREATE TABLE inbox_group_text(account TEXT NOT NULL REFERENCES inbox_group_account,group_id TEXT NOT NULL,id TEXT NOT NULL,
            author TEXT NOT NULL,body TEXT NOT NULL,at INTEGER NOT NULL,outgoing INTEGER NOT NULL,
            PRIMARY KEY(account,group_id,id,author)) WITHOUT ROWID;
        CREATE INDEX inbox_group_time ON inbox_group_text(account,group_id,at);
        CREATE TABLE inbox_vip_observation(account TEXT NOT NULL REFERENCES inbox_group_account,group_id TEXT NOT NULL,identity TEXT NOT NULL,
            token TEXT NOT NULL,PRIMARY KEY(account,group_id,identity)) WITHOUT ROWID;
        CREATE INDEX inbox_roster_contact ON device_roster(phone,account,group_id) WHERE present=1 AND phone<>'';
        DROP VIEW current_customer;
        CREATE VIEW current_customer AS SELECT c.id,c.name,c.raw,c.phone,c.profession,c.city,c.age,c.investor,c.years,c.notes,c.active,
            (c.vip<>0 OR EXISTS(SELECT 1 FROM device_roster r JOIN inbox_vip_observation v
                ON v.account=r.account AND v.group_id=r.group_id AND v.identity=r.identity
                JOIN inbox_group_account a ON a.account=v.account AND a.role='vip'
                JOIN inbox_joined j ON j.account=v.account AND j.group_id=v.group_id
                JOIN preference p ON p.name='ws.groups.watch/'||v.account||'/'||v.group_id AND p.value=v.token
                WHERE r.phone=c.phone AND r.phone<>'' AND r.present=1
                AND NOT EXISTS(SELECT 1 FROM identity_conflict i WHERE i.account=r.account AND i.identity=r.identity)
                AND NOT EXISTS(SELECT 1 FROM group_exclusion x WHERE x.account=r.account AND x.phone=c.phone))) vip
            FROM customer c WHERE NOT EXISTS(SELECT 1 FROM archived a WHERE a.customer_id=c.id);
        PRAGMA user_version=20;
        """;

    internal void EnsureGroupInbox(string name)=>Write(db=>{
        if(!IsGroupInbox(name) || DemoMode)throw new InvalidOperationException("请在本地工作区打开群聊。");
        if(!BoundGroupInbox(db,name)){
            if(Scalar(db,"SELECT 1 FROM account WHERE name=$p0",name)!=null)
                throw new InvalidOperationException("此专席名称已被已有账号使用。");
            Run(db,"INSERT INTO account(name,kind) VALUES($p0,'专用 WS')",name);
            Run(db,"INSERT INTO inbox_group_account VALUES($p0,$p1)",name,VipSeat(name)?"vip":"support");
        }
        RequireRole(db,name,"专用 WS");
    });
    private static bool BoundGroupInbox(SqliteConnection db,string name)=>IsGroupInbox(name) &&
        Scalar(db,"SELECT 1 FROM inbox_group_account WHERE account=$p0 AND role=$p1",name,VipSeat(name)?"vip":"support")!=null;

    private const string GroupDraftSchema="""
        CREATE TABLE group_chat_draft(account TEXT NOT NULL REFERENCES inbox_group_account,group_id TEXT NOT NULL,
            body TEXT NOT NULL CHECK(length(body)>0),PRIMARY KEY(account,group_id)) WITHOUT ROWID;
        PRAGMA user_version=22;
        """;
    // Group messages live outside the private message table, so their translations are stored beside the text.
    private const string GroupOutputSchema="""
        CREATE TABLE inbox_group_output(account TEXT NOT NULL,group_id TEXT NOT NULL,id TEXT NOT NULL,author TEXT NOT NULL,
            language TEXT NOT NULL,model TEXT NOT NULL,answer TEXT NOT NULL,source TEXT NOT NULL,
            PRIMARY KEY(account,group_id,id,author)) WITHOUT ROWID;
        PRAGMA user_version=28;
        """;
    internal string GroupDraft(string account,string jid)=>
        Query("SELECT body FROM group_chat_draft WHERE account=$p0 AND group_id=$p1",account,jid).FirstOrDefault()?[0]??"";
    internal void SaveGroupDraft(string account,string jid,string body)=>Write(db=>{
        if(!BoundGroupInbox(db,account) || !RealGroupId(jid) || body.Length>16000)throw new InvalidOperationException("群草稿范围无效。");
        if(body.Length==0)Run(db,"DELETE FROM group_chat_draft WHERE account=$p0 AND group_id=$p1",account,jid);
        else Run(db,"INSERT INTO group_chat_draft VALUES($p0,$p1,$p2) ON CONFLICT(account,group_id) DO UPDATE SET body=excluded.body WHERE body<>excluded.body",account,jid,body);
    });
    internal void ClearSentGroupDraft(string account,string jid,string sent)=>Write(db=>
        Run(db,"DELETE FROM group_chat_draft WHERE account=$p0 AND group_id=$p1 AND body=$p2",account,jid,sent));

    internal string[][] InboxGroups(string account)=>Query("""
        SELECT j.group_id,t.title,COALESCE(p.value,''),
            (SELECT count(*) FROM inbox_unread u WHERE u.account=j.account AND u.peer=j.group_id),
            COALESCE((SELECT max(seq) FROM inbox_unread u WHERE u.account=j.account AND u.peer=j.group_id),0),
            EXISTS(SELECT 1 FROM group_chat_draft d WHERE d.account=j.account AND d.group_id=j.group_id)
        FROM inbox_joined j JOIN group_title t
        ON t.account=j.account AND t.group_id=j.group_id LEFT JOIN preference p ON p.name=$p1||j.group_id
        WHERE j.account=$p0 ORDER BY t.title COLLATE NOCASE,j.group_id
        """,account,WatchPrefix(account));
    internal sealed record GroupCursor(long At,string Id,string Author);
    internal const int GroupPageSize=200;
    internal string[][] RecentGroupTexts(string account,string jid,GroupCursor? before=null,string term="",System.Threading.CancellationToken token=default){
        const string query="""
            SELECT t.author,t.body,t.at,t.outgoing,t.id,
                COALESCE((SELECT language||' · '||answer FROM inbox_group_output o
                          WHERE o.account=t.account AND o.group_id=t.group_id AND o.id=t.id AND o.author=t.author),'')
            FROM inbox_group_text t WHERE t.account=$p0 AND t.group_id=$p1
            """;
        const string order=" ORDER BY t.at DESC,t.id DESC,t.author DESC LIMIT 201";
        var sql=query;
        var args=new System.Collections.Generic.List<object?>{account,jid};
        if(before!=null){
            sql+=" AND (t.at,t.id,t.author)<($p2,$p3,$p4)";
            args.AddRange([before.At,before.Id,before.Author]);
        }
        if(term.Length>0){
            sql+=" AND instr(lower(t.body),lower($p"+args.Count+"))>0";
            args.Add(term);
        }
        return Query(token,sql+order,args.ToArray());
    }
    internal bool GroupMessageSent(string account,string jid,string id)=>Query(
        "SELECT 1 FROM inbox_group_text WHERE account=$p0 AND group_id=$p1 AND id=$p2 AND outgoing=1",account,jid,id).Length>0;
    internal string GroupTranslationSource(string account,string jid,string id,string author)=>
        Query("SELECT body FROM inbox_group_text WHERE account=$p0 AND group_id=$p1 AND id=$p2 AND author=$p3 AND body<>''",
            account,jid,id,author).FirstOrDefault()?[0] ?? throw new InvalidOperationException("这条群消息已不可用。");
    internal void SaveGroupTranslation(string account,string jid,string id,string author,string language,string model,string answer,string source)=>Write(db=>{
        if(!BoundGroupInbox(db,account))throw new InvalidOperationException("群聊范围无效。");
        if(!Equals(Scalar(db,"SELECT body FROM inbox_group_text WHERE account=$p0 AND group_id=$p1 AND id=$p2 AND author=$p3",
            account,jid,id,author),source))throw new InvalidOperationException("原文已变更，请重新翻译。");
        Run(db,"INSERT OR REPLACE INTO inbox_group_output VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7)",
            account,jid,id,author,language,model,answer,source);
    });
    internal bool StoreGroupText(string account,string jid,string token,string id,string author,string body,long at,bool outgoing,bool notify=false){
        bool accepted=false,unread=false;
        Write(db=>{
            if(!BoundGroupInbox(db,account) || token.Length!=32 || !RealGroupId(jid))throw new InvalidOperationException("群聊范围无效。");
            ActiveGroup(db,account,jid);
            if(Scalar(db,"SELECT 1 FROM inbox_joined WHERE account=$p0 AND group_id=$p1",account,jid)==null ||
                !Equals(Scalar(db,"SELECT value FROM preference WHERE name=$p0",WatchPrefix(account)+jid),token))return;
            if(id.Length is 0 or >160 || author.Length is 0 or >160 || string.IsNullOrWhiteSpace(body) || body.Length>65536)
                throw new InvalidDataException("群消息格式无效。");
            _=DateTimeOffset.FromUnixTimeSeconds(at);
            int added=Run(db,"INSERT OR IGNORE INTO inbox_group_text VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)",account,jid,id,author,body,at,outgoing);
            unread=added>0 && notify && !outgoing;
            if(unread)Run(db,"INSERT INTO inbox_unread(account,peer,group_key,author) VALUES($p0,$p1,$p2,$p3)",account,jid,id,author);
            accepted=true;
        });
        if(unread)UnreadChanged?.Invoke(account,jid,true);
        return accepted;
    }
}
