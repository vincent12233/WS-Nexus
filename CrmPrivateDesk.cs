using System;
using System.IO;
using System.Text;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string PrivateDeskSchema="""
        CREATE TABLE private_chat_scope(account TEXT NOT NULL REFERENCES account(name),phone TEXT NOT NULL,
          PRIMARY KEY(account,phone)) WITHOUT ROWID;
        PRAGMA user_version=16;
        """;
    private const string PrivateDirectorySchema="""
        CREATE TABLE private_chat_directory(account TEXT NOT NULL,phone TEXT NOT NULL,name TEXT NOT NULL,last_seen TEXT NOT NULL,
          PRIMARY KEY(account,phone),FOREIGN KEY(account,phone) REFERENCES private_chat_scope(account,phone)) WITHOUT ROWID;
        PRAGMA user_version=17;
        """;
    internal sealed record RemoteThread(string Phone,string Name,long At);
    internal sealed record RemoteText(string Phone,string Key,string Body,bool Outgoing,long At);
    internal bool AccountHistory(string account)=>Preference("ws.private.history/"+account,"0")=="1";
    internal void EnableAccountHistory(string account)=>Write(db=>{
        RequireRole(db,account,"普通 WS");
        foreach(var key in new[]{"ws.private.history/","ws.private.discover/"})
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,'1')",key+account);
        Audit(db,"授权同步已有一对一会话和文字",account);
    });
    internal void AcceptPrivateHistory(string account,RemoteThread[] people,RemoteText[] texts)
    {
        if(people.Length>100 || texts.Length>96)throw new InvalidDataException("会话批次过大。");
        Write(db=>{
            RequireRole(db,account,"普通 WS");
            if(!AutoPrivate(db,account) || !Equals(Scalar(db,"SELECT value FROM preference WHERE name=$p0","ws.private.history/"+account),"1"))return;
            var allowed=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach(var phone in people.Select(r=>r.Phone).Concat(texts.Select(r=>r.Phone)).Distinct()){
                if(Normalize(phone)!=phone)throw new InvalidDataException("会话号码无效。");
                if(Excluded(db,phone))continue;
                Run(db,"INSERT OR IGNORE INTO private_chat_scope VALUES($p0,$p1)",account,phone);allowed.Add(phone);
            }
            foreach(var row in people.Where(r=>allowed.Contains(r.Phone))){
                string at=row.At is >0 and <=253402300799?DateTimeOffset.FromUnixTimeSeconds(row.At).ToString("O"):"";
                Run(db,"""
                    INSERT INTO private_chat_directory VALUES($p0,$p1,$p2,$p3) ON CONFLICT(account,phone) DO UPDATE SET
                    name=CASE WHEN excluded.name<>'' THEN excluded.name ELSE name END,last_seen=MAX(last_seen,excluded.last_seen)
                    """,account,row.Phone,row.Name.Length<=160?row.Name:row.Name[..160],at);
            }
            var batch=texts.Where(r=>allowed.Contains(r.Phone)).Select(r=>{
                if(r.Key.Length is 0 or >160 || r.Body.Length is 0 or >65536)throw new InvalidDataException("消息无效。");
                return new PrivateMessage(account,"WS-CHAT/"+r.Key,r.Phone,r.Body,r.Outgoing?"发件":"收件",DateTimeOffset.FromUnixTimeSeconds(r.At));
            }).ToArray();
            if(batch.Length>0)ReceiveMessages(db,batch);
        });
    }
    internal string[] PrivateSyncCounts(string account)=>Query("""
        SELECT (SELECT COUNT(*) FROM private_chat_directory WHERE account=$p0),
          (SELECT COUNT(*) FROM message WHERE account=$p0 AND source_id LIKE 'WS-CHAT/%')
        """,account)[0];
    private const string UnfiledChatCategory="未进群";
    internal static readonly string[] ChatCategories=[UnfiledChatCategory,"在群","退群","移除","热聊",..LedgerCatalog.Names];
    private static string[] CustomerChatCategories(string states,string active,string ledgerKinds)
    {
        var labels=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach(string state in states.Split(',')){
            if(state=="在群")labels.Add("在群");
            if(state=="已退群")labels.Add("退群");
            if(state=="已移除")labels.Add("移除");
        }
        if(active=="1")labels.Add("热聊");
        foreach(string raw in ledgerKinds.Split(','))
            if(int.TryParse(raw,out var n) && n>=(int)Section.Stock && n<=(int)Section.Deposit)labels.Add(LedgerCatalog.Name((Section)n));
        return ChatCategories.Where(labels.Contains).ToArray();
    }
    internal record DeskThread(string Account,string Phone,string Name,string Preview,string At,string LastDirection,string DraftPreview,string CategoryLabel)
    {
        public int Unread {get;init;}
        public long Through {get;init;}
        public bool Pinned {get;init;}
        public long PreviewMessageId {get;init;}
        public string Translation {get;init;}="";
        public string PinAction=>Pinned?"取消置顶会话":"置顶会话";
        public string PinGlyph=>Pinned?"\uE77A":"\uE718";
        public string Assistant {get;init;}=Account;
        public int CustomerId {get;init;}
        public string PortraitVersion {get;init;}="";
        // Set by the workbench when a send from this conversation failed or is still unconfirmed.
        public bool SendWarning {get;init;}
        public bool CanTranslatePreview=>!HasDraft && PreviewMessageId>0;
        public string Title=>Name.Length>0?Name:Phone;
        public string Initial=>Name.Length==0?(Phone.Length>=2?Phone[^2..]:Phone):System.Globalization.StringInfo.GetNextTextElement(Name);
        public bool NeedsReply=>LastDirection=="收件";
        public bool Outgoing=>LastDirection=="发件";
        // Spelled out rather than a lone tick: at a glance the rail must say whose message the
        // preview is, matching Telegram's "You:" convention.
        public string PreviewPrefix=>Outgoing?"你：":"";
        public bool HasDraft=>!string.IsNullOrWhiteSpace(DraftPreview);
        public string[] Categories=>CategoryLabel.Split(" · ",StringSplitOptions.RemoveEmptyEntries);
        // The rail always shows the latest message so an incoming reply is never hidden behind a draft.
        public string Summary=>Preview.Length==0?(HasDraft?"草稿 · "+DraftPreview:"暂无本地文字"):Preview;
        public string Time=>DateTimeOffset.TryParse(At,out var date)?date.ToLocalTime().ToString(date.LocalDateTime.Date==DateTime.Today?"HH:mm":"MM-dd"):"";
    }
    internal record DeskMessage(string Key,string Body,string Direction,string At,string Kind,string Name,string Mime)
    {
        internal long Id {get;init;}
        internal bool Pinned {get;init;}
        internal string Translation {get;init;}="";
        internal string Status {get;init;}="";
        internal string ReplyTo {get;init;}="";
        internal string DeletedAt {get;init;}="";
        internal string DeletedScope {get;init;}="";
        internal string EditedAt {get;init;}="";
        internal bool Starred {get;init;}
        internal bool Forwarded {get;init;}
        internal string Reactions {get;init;}="";
        internal string MyReactions {get;init;}="";
        internal bool Deleted=>DeletedAt.Length>0;
        internal bool Edited=>EditedAt.Length>0;
    }
    private const string ThreadPinKey="'chat.pin.thread/'||quote(s.account)||'/'||quote(s.phone)";
    private const string MessagePinKey="'chat.pin.message/'||quote(m.account)||'/'||quote(m.phone)||'/'||quote(m.source_id)";
    private const string SavedTranslationSql="""
        COALESCE((SELECT language||' · '||answer FROM model_output
                  WHERE message_id=m.id AND action='翻译' AND model<>'' ORDER BY rowid DESC LIMIT 1),'')
        """;
    private const string DeskRows=$"""
        SELECT m.source_id,m.body,m.direction,m.at,COALESCE(p.kind,''),COALESCE(p.name,''),COALESCE(p.mime,''),m.id,
               pin.name IS NOT NULL,{SavedTranslationSql},m.status,m.reply_to,m.deleted_at,m.deleted_scope,m.edited_at,
               m.starred,m.forwarded,
               COALESCE((SELECT group_concat(emoji,' ') FROM reaction r WHERE r.message_id=m.id),''),
               COALESCE((SELECT group_concat(emoji,' ') FROM reaction r WHERE r.message_id=m.id AND r.author='我'),'')
        FROM message m LEFT JOIN private_media p ON p.message_id=m.id
        LEFT JOIN preference pin ON pin.name={MessagePinKey}
        WHERE m.account=$p0 AND m.phone=$p1 AND m.deleted_scope<>'仅本机'
        """+" ";
    private static DeskMessage DeskRow(string[] x)=>new(x[0],x[1],x[2],x[3],x[4],x[5],x[6]){
        Id=long.Parse(x[7]),Pinned=x[8]=="1",Translation=x[9],Status=x.Length>10?x[10]:"",
        ReplyTo=x.Length>11?x[11]:"",DeletedAt=x.Length>12?x[12]:"",DeletedScope=x.Length>13?x[13]:"",
        EditedAt=x.Length>14?x[14]:"",Starred=x.Length>15 && x[15]=="1",Forwarded=x.Length>16 && x[16]=="1",
        Reactions=x.Length>17?x[17]:"",MyReactions=x.Length>18?x[18]:""};

    internal void SetChatPin(string account,string phone,string? source,bool enabled)=>Write(db=>{
        CheckPrivatePeer(db,account,phone);
        var key=(source==null?Scalar(db,$"SELECT {ThreadPinKey} FROM private_chat_scope s WHERE s.account=$p0 AND s.phone=$p1",account,phone):
            Scalar(db,$"SELECT {MessagePinKey} FROM message m WHERE m.account=$p0 AND m.phone=$p1 AND m.source_id=$p2 AND m.body<>''",account,phone,source)) as string
            ?? throw new InvalidOperationException("这条记录已不可用。");
        if(enabled)Run(db,"INSERT OR IGNORE INTO preference(name,value) VALUES($p0,$p1)",key,source??Now);
        else Run(db,"DELETE FROM preference WHERE name=$p0",key);
    });

    internal string PrivateTranslationSource(string account,string phone,long id)
    {
        using var db=Open(readOnly:true);
        CheckPrivatePeer(db,account,phone);
        return Scalar(db,"""
            SELECT body FROM message WHERE id=$p0 AND account=$p1 AND phone=$p2 AND body<>'' AND deleted_at=''
              AND NOT EXISTS(SELECT 1 FROM private_media WHERE message_id=$p0)
            """,id,account,phone) as string ?? throw new InvalidOperationException("这条文字消息已不可用。");
    }

    internal (int Count,string Preview) PrivatePinSummary(string account,string phone)
    {
        CheckPrivatePeer(account,phone);
        var row=Query("""
            SELECT count(*) OVER(),substr(m.body,1,80) FROM preference p CROSS JOIN message m
            WHERE p.name>=('chat.pin.message/'||quote($p0)||'/'||quote($p1)||'/')
              AND p.name<('chat.pin.message/'||quote($p0)||'/'||quote($p1)||'0')
              AND m.account=$p0 AND m.phone=$p1 AND m.source_id=p.value AND m.body<>'' AND m.deleted_at=''
            ORDER BY p.rowid DESC LIMIT 1
            """,account,phone).FirstOrDefault();
        return row==null?(0,""):(int.Parse(row[0]),row[1]);
    }

    internal static bool ContainsHan(string text)
    {
        foreach(var rune in text.EnumerateRunes()){
            if(rune.Value is 0x3007 or (>=0x3400 and <=0x4DBF) or (>=0x4E00 and <=0x9FFF) or
                (>=0xF900 and <=0xFAFF) or (>=0x20000 and <=0x2FA1F) or (>=0x30000 and <=0x3347F))return true;
        }
        return false;
    }
    internal void SaveChatLanguages(string account,string incoming,string outgoing,string model)=>Write(db=>{
        RequireRole(db,account,"普通 WS");
        foreach(var (key,value) in new[]{("chat.translate.in/"+account,incoming),("chat.translate.out/"+account,outgoing),("translator",model)}){
            if(string.IsNullOrWhiteSpace(value) || value.Length>128 || value.Any(char.IsControl))
                throw new ArgumentException("请填写有效的语言和本机模型名称。");
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,value.Trim());
        }
    });
    internal bool BlocksChinese(string account)=>Preference("chat.blockHan/"+account,"0")=="1";

    internal sealed record AssistantAccount(string Key,string Label,bool ThirdParty=false)
    {
        public override string ToString()=>Label;
    }
    private const string AssistantRows="""
        SELECT a.name AS account_key,COALESCE(p.value,CASE a.name WHEN '普通 A' THEN '待命名助理 1'
            WHEN '普通 B' THEN '待命名助理 2' ELSE a.name END) AS label
        FROM account a LEFT JOIN preference p ON p.name='ws.assistant/'||a.name WHERE a.kind='普通 WS'
        """;
    internal AssistantAccount[] AssistantAccounts()=>Query("SELECT account_key,label,EXISTS(SELECT 1 FROM preference r WHERE r.name='ws.third/'||account_key AND r.value='1') FROM ("+AssistantRows+
        ") WHERE account_key NOT IN(SELECT name FROM disabled_account) ORDER BY account_key")
        .Select(r=>new AssistantAccount(r[0],r[1],r[2]=="1")).ToArray();

    internal bool IsThirdParty(string account)=>Preference("ws.third/"+account,"")=="1";
    internal string SaveAssistantName(string? account,string input,bool thirdParty=false)
    {
        string name=input.Trim();
        if(IsGroupInbox(name))throw new ArgumentException("此名称属于群聊专席，请使用独立的私聊账号名称。");
        if(name.Length is 0 or >48 || name.Any(char.IsControl))throw new ArgumentException("请填写 1 至 48 个字符的账号名称。");
        Write(db=>{
            if(Scalar(db,"SELECT 1 FROM ("+AssistantRows+") WHERE (label=$p0 COLLATE NOCASE OR account_key=$p0 COLLATE NOCASE) AND ($p1 IS NULL OR account_key<>$p1)",name,account)!=null)
                throw new ArgumentException("此名称已被其他账号使用。");
            if(account==null){
                if(Run(db,"INSERT OR IGNORE INTO account(name,kind) VALUES($p0,'普通 WS')",name)!=1)
                    throw new ArgumentException("此名称已被账号使用。");
                if(thirdParty)Run(db,"INSERT INTO preference VALUES($p0,'1')","ws.third/"+name);
            }else RequireRole(db,account,"普通 WS");
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)","ws.assistant/"+(account??name),name);
            Audit(db,account==null?(thirdParty?"添加三方账号":"添加助理账号"):"修改私聊账号名称",account==null?name:account+" / "+name);
        });
        return account??name;
    }
    internal string[] PrivateAccounts()=>Query("SELECT name FROM account WHERE kind='普通 WS' AND name NOT IN(SELECT name FROM disabled_account) ORDER BY name").Select(x=>x[0]).ToArray();
    private static bool AutoPrivate(SqliteConnection db,string account)=>
        Equals(Scalar(db,"SELECT value FROM preference WHERE name=$p0","ws.private.discover/"+account),"1");
    internal bool AutoPrivate(string account){using var db=Open(readOnly:true);return AutoPrivate(db,account);}
    internal void SetAutoPrivate(string account,bool enabled)=>Write(db=>{
        RequireRole(db,account,"普通 WS");
        Run(db,"INSERT OR REPLACE INTO preference(name,value) VALUES($p0,$p1)","ws.private.discover/"+account,enabled?"1":"0");
        Audit(db,enabled?"启用新私聊自动收录":"关闭新私聊自动收录",account);
    });
    internal void ClearSentDraft(string account,string phone,string body)=>Write(db=>
        Run(db,"DELETE FROM draft WHERE account=$p0 AND phone=$p1 AND body=$p2",account,phone,body));
    // The device echoes a delivered text under the id the client generated, so its presence proves delivery.
    // A queued bubble alone no longer proves delivery; only a confirmed state does.
    internal bool HasSentPrivateMessage(string account,string phone,string messageKey)=>Query(
        "SELECT 1 FROM message WHERE account=$p0 AND phone=$p1 AND source_id IN($p2,$p3) AND direction='发件' AND status IN('','sent','delivered','read')",
        account,phone,"WS-CHAT/"+messageKey,"WS-MEDIA/"+messageKey).Length>0;
    internal void AllowPrivatePeer(string account,string raw)=>Write(db=>{
        RequireRole(db,account,"普通 WS");
        var phone=Normalize(raw);
        if(Excluded(db,phone))throw new InvalidOperationException("此号码已排除或归档。");
        if(Run(db,"INSERT OR IGNORE INTO private_chat_scope VALUES($p0,$p1)",account,phone)>0)
            Audit(db,"启用私聊收发",account+" / "+phone);
    });
    internal string[] PrivatePeers(string account)=>Query("""
        SELECT s.phone FROM private_chat_scope s JOIN account a ON a.name=s.account
        WHERE s.account=$p0 AND a.kind='普通 WS' AND a.name NOT IN(SELECT name FROM disabled_account)
        AND s.phone NOT IN(SELECT phone FROM excluded) AND NOT EXISTS(SELECT 1 FROM customer c JOIN archived ar ON ar.customer_id=c.id WHERE c.phone=s.phone)
        """,account).Select(x=>x[0]).ToArray();
    internal void CheckPrivatePeer(string account,string phone){using var db=Open(readOnly:true);CheckPrivatePeer(db,account,phone);}
    private static void CheckPrivatePeer(SqliteConnection db,string account,string phone)
    {
        RequireRole(db,account,"普通 WS");
        if(Excluded(db,phone) || Scalar(db,"SELECT 1 FROM private_chat_scope WHERE account=$p0 AND phone=$p1",account,phone)==null)
            throw new InvalidOperationException("此会话尚未启用收发或已排除。");
    }
    internal int AcceptPrivateText(string account,string phone,string key,string text,bool outgoing,long stamp,bool notify=false)
    {
        if(key.Length is <1 or >160 || text.Length is <1 or >65536 || string.IsNullOrWhiteSpace(text))throw new InvalidDataException("消息格式无效。");
        int count=0;
        Write(db=>{
            RequireRole(db,account,"普通 WS");
            if(Normalize(phone)!=phone)throw new InvalidDataException("会话号码无效。");
            if(Excluded(db,phone))return;
            // A conversation row follows any incoming message, even before the number is a trusted customer record.
            if(!outgoing || AutoPrivate(db,account))
                Run(db,"INSERT OR IGNORE INTO private_chat_scope VALUES($p0,$p1)",account,phone);
            CheckPrivatePeer(db,account,phone);
            count=ReceiveMessages(db,[new(account,"WS-CHAT/"+key,phone,text,outgoing?"发件":"收件",DateTimeOffset.FromUnixTimeSeconds(stamp))]);
            if(count>0 && notify && !outgoing)AddPrivateUnread(db,account,phone,"WS-CHAT/"+key);
        });
        if(count>0 && notify && !outgoing)UnreadChanged?.Invoke(account,phone,true);
        return count;
    }
    internal object? PrivateAnchor(string account,string phone){
        var row=Query("SELECT substr(source_id,9),direction,at FROM message WHERE account=$p0 AND phone=$p1 AND source_id LIKE 'WS-CHAT/%' ORDER BY at,id LIMIT 1",account,phone).FirstOrDefault();
        return row==null?null:new {key=row[0],outgoing=row[1]=="发件",at=DateTimeOffset.Parse(row[2]).ToUnixTimeSeconds()};
    }
    internal sealed class InboxChanges : IDisposable
    {
        private readonly SqliteConnection connection;
        private long version;
        internal InboxChanges(CrmStore store){
            connection=store.Open(readOnly:true);version=ReadVersion();
        }
        private long ReadVersion()=>Convert.ToInt64(Scalar(connection,"PRAGMA data_version"));
        internal bool HasChanges(){
            long next=ReadVersion();
            if(next==version)return false;
            version=next;return true;
        }
        public void Dispose()=>connection.Dispose();
    }
    internal DeskThread[] PrivateThreads(bool? thirdParty=null)=>Query($"""
        WITH scoped AS (SELECT s.account,s.phone FROM private_chat_scope s WHERE $p0=-1 OR $p0=EXISTS(
            SELECT 1 FROM preference r WHERE r.name='ws.third/'||s.account AND r.value='1')),
        peers AS (SELECT DISTINCT phone FROM scoped),
        observations(phone,account,group_id,at,state) AS (
            SELECT phone,account,group_id,at,CASE present WHEN 1 THEN 1 ELSE 2 END
            FROM device_roster r WHERE phone IN peers AND NOT EXISTS(
                SELECT 1 FROM identity_conflict i WHERE i.account=r.account AND i.identity=r.identity)
            UNION ALL
            SELECT phone,account,group_id,at,CASE kind WHEN '进群' THEN 1 ELSE 2 END
            FROM excluded_join_event WHERE phone IN peers
            UNION ALL
            SELECT phone,account,group_id,at,2 FROM pending_departure WHERE phone IN peers
            UNION ALL
            SELECT i.phone,e.account,e.group_id,e.at,3 FROM group_removal r
            JOIN identity_event e USING(account,group_id,source_id)
            JOIN identity_map i ON i.account=e.account AND i.identity=e.identity
            WHERE i.phone IN peers AND NOT EXISTS(
                SELECT 1 FROM identity_conflict x WHERE x.account=i.account AND x.identity=i.identity)
        ), unlinked_groups AS (
            SELECT o.phone,o.state,row_number() OVER (
                PARTITION BY o.phone,o.account,o.group_id ORDER BY o.at DESC,o.state DESC) AS position
            FROM observations o WHERE NOT EXISTS(
                SELECT 1 FROM customer c JOIN member m ON m.customer_id=c.id
                WHERE c.phone=o.phone AND m.account=o.account AND m.group_id=o.group_id)
        ), unlinked_labels AS (
            SELECT phone,group_concat(DISTINCT CASE state WHEN 1 THEN '在群' WHEN 2 THEN '已退群' ELSE '已移除' END) AS states
            FROM unlinked_groups WHERE position=1 GROUP BY phone
        )
        SELECT s.account,s.phone,COALESCE(NULLIF(c.name,''),d.name,''),COALESCE(CASE WHEN m.deleted_at<>'' THEN '此消息已删除' ELSE substr(m.body,1,70) END,''),MAX(COALESCE(m.at,''),COALESCE(d.last_seen,'')),
               COALESCE(m.direction,''),COALESCE(substr(trim(dr.body),1,70),''),
               trim(COALESCE((SELECT group_concat(DISTINCT state) FROM customer_group_state WHERE customer_id=c.id),'')||','||COALESCE(u.states,''),','),
               COALESCE(c.active,0),COALESCE((SELECT group_concat(DISTINCT e.kind) FROM entry e WHERE e.customer_id=c.id AND NOT {RemovedLedgerPredicate}),''),
               COALESCE(c.id,0),COALESCE(photo.at,''),pin.name IS NOT NULL,
               CASE WHEN m.body<>'' AND m.deleted_at='' AND NOT EXISTS(SELECT 1 FROM private_media WHERE message_id=m.id) THEN m.id ELSE 0 END,
               {SavedTranslationSql},
               (SELECT count(*) FROM inbox_unread u WHERE u.account=s.account AND u.peer=s.phone),
               COALESCE((SELECT max(seq) FROM inbox_unread u WHERE u.account=s.account AND u.peer=s.phone),0)
        FROM scoped s JOIN account a ON a.name=s.account AND a.kind='普通 WS'
        LEFT JOIN private_chat_directory d ON d.account=s.account AND d.phone=s.phone
        LEFT JOIN draft dr ON dr.account=s.account AND dr.phone=s.phone
        LEFT JOIN current_customer c ON c.phone=s.phone
        LEFT JOIN unlinked_labels u ON u.phone=s.phone
        LEFT JOIN avatar photo ON photo.customer_id=c.id
        LEFT JOIN preference pin ON pin.name={ThreadPinKey}
        LEFT JOIN message m ON m.id=(SELECT id FROM message WHERE account=s.account AND phone=s.phone AND deleted_scope<>'仅本机' ORDER BY at DESC,id DESC LIMIT 1)
        WHERE NOT EXISTS(SELECT 1 FROM disabled_account d WHERE d.name=s.account) AND NOT EXISTS(SELECT 1 FROM excluded e WHERE e.phone=s.phone)
        AND NOT EXISTS(SELECT 1 FROM customer p JOIN archived ar ON ar.customer_id=p.id WHERE p.phone=s.phone)
        ORDER BY (pin.name IS NOT NULL) DESC,5 DESC,m.id DESC,s.account,s.phone
        """,thirdParty==null?-1:thirdParty.Value?1:0).Select(x=>new DeskThread(x[0],x[1],x[2],x[3],x[4],x[5],x[6],x[10]=="0" && x[7].Length==0?UnfiledChatCategory:string.Join(" · ",CustomerChatCategories(x[7],x[8],x[9]))){CustomerId=int.Parse(x[10]),PortraitVersion=x[11],Pinned=x[12]=="1",PreviewMessageId=long.Parse(x[13]),Translation=x[14],Unread=int.Parse(x[15]),Through=long.Parse(x[16])}).ToArray();
    internal sealed record ProfileSummary(int Id,string Name,string Basics,string Groups,string Business,string Tasks,string Photo);

    internal ProfileSummary? ConversationProfile(string account,string phone)
    {
        var row=Query("""
            SELECT c.id,c.name,c.city,c.profession,c.notes,c.vip,c.active,c.age,c.years,
              COALESCE((SELECT group_concat(label,char(10)) FROM (
                SELECT g.account||' · '||COALESCE(NULLIF(t.title,''),g.group_id)||' · '||g.state label
                FROM customer_group_state g LEFT JOIN group_title t ON t.account=g.account AND t.group_id=g.group_id
                WHERE g.customer_id=c.id ORDER BY g.at DESC LIMIT 5)), ''),
              COALESCE((SELECT group_concat(label,char(10)) FROM (
                SELECT day||' · '||CASE kind WHEN 3 THEN $p2 WHEN 4 THEN $p3 WHEN 5 THEN $p4 WHEN 6 THEN $p5 END||' · '||status label
                FROM entry WHERE customer_id=c.id ORDER BY day DESC,ref DESC LIMIT 5)), ''),
              COALESCE((SELECT group_concat(label,char(10)) FROM (
                SELECT due||' · '||title label FROM task WHERE customer_id=c.id AND done=0 ORDER BY due,id LIMIT 5)), ''),
              COALESCE((SELECT at||source FROM avatar WHERE customer_id=c.id),'')
            FROM reporting_customer c JOIN private_chat_scope s ON s.phone=c.phone
            JOIN account a ON a.name=s.account AND a.kind='普通 WS'
            WHERE c.phone=$p1 AND s.account=$p0 AND NOT EXISTS(SELECT 1 FROM disabled_account WHERE name=a.name)
            """,account,phone,LedgerCatalog.Names[0],LedgerCatalog.Names[1],LedgerCatalog.Names[2],LedgerCatalog.Names[3]).FirstOrDefault();
        if(row==null)return null;
        var facts=new[]{row[5]=="1"?"VIP":null,row[6]=="1"?"热聊":null,row[2],row[3],
            row[7].Length>0?row[7]+" 岁":null,row[8].Length>0?"投资 "+row[8]+" 年":null};
        var basics=string.Join(" · ",facts.Where(v=>!string.IsNullOrWhiteSpace(v)));
        if(row[4].Length>0)basics+=(basics.Length>0?"\n":"")+row[4];
        return new(int.Parse(row[0]),row[1],basics.Length>0?basics:"档案资料待补全",
            row[9].Length>0?row[9]:"暂无群组关系",row[10].Length>0?row[10]:"暂无业务登记",
            row[11].Length>0?row[11]:"暂无待跟进事项",row[12]);
    }

    internal sealed record ReplyPhrase(string Key,string Body);
    private static string PhrasePrefix(string account)=>$"ws.reply/{account.Length}/{account}/";
    internal ReplyPhrase[] ReplyPhrases(string account)
    {
        using var db=Open(readOnly:true);
        RequireRole(db,account,"普通 WS");
        return Query("SELECT name,value FROM preference WHERE instr(name,$p0)=1 ORDER BY value,name",PhrasePrefix(account))
            .Select(x=>new ReplyPhrase(x[0],x[1])).ToArray();
    }
    internal void AddReplyPhrase(string account,string body)=>Write(db=>{
        RequireRole(db,account,"普通 WS");
        var value=body.Trim();
        if(value.Length is 0 or >1000)throw new ArgumentException("短语需要 1 至 1000 个字符。");
        string prefix=PhrasePrefix(account);
        if(Scalar(db,"SELECT 1 FROM preference WHERE instr(name,$p0)=1 AND value=$p1",prefix,value)!=null)return;
        Run(db,"INSERT INTO preference(name,value) VALUES($p0,$p1)",prefix+Guid.NewGuid().ToString("N"),value);
    });
    internal void RemoveReplyPhrase(string account,string key)=>Write(db=>{
        RequireRole(db,account,"普通 WS");
        if(!key.StartsWith(PhrasePrefix(account),StringComparison.Ordinal))throw new InvalidOperationException("短语属于其他账号。");
        Run(db,"DELETE FROM preference WHERE name=$p0",key);
    });
    internal DeskMessage[] FindPrivateMessages(string account,string phone,string term,int limit,bool pinnedOnly=false)
    {
        CheckPrivatePeer(account,phone);
        var query=term.Trim();
        if(query.Length==0)return [];
        return Query(DeskRows+(pinnedOnly?"AND pin.name IS NOT NULL ":"")+"AND m.deleted_at='' AND instr(lower(m.body),lower($p2))>0 ORDER BY m.at DESC,m.id DESC LIMIT $p3",account,phone,query,limit).Reverse().Select(DeskRow).ToArray();
    }
    internal DeskMessage[] PrivateTimeline(string account,string phone,int limit,bool pinnedOnly=false){
        CheckPrivatePeer(account,phone);
        return Query(DeskRows+(pinnedOnly?"AND pin.name IS NOT NULL ":"")+"AND m.body<>'' ORDER BY m.at DESC,m.id DESC LIMIT $p2",account,phone,Math.Max(1,limit))
            .Reverse().Select(DeskRow).ToArray();
    }
}
