using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string GroupSpeechSchema="""
        CREATE TABLE group_speech(seq INTEGER PRIMARY KEY,account TEXT NOT NULL REFERENCES account(name),
            group_id TEXT NOT NULL,source_id TEXT NOT NULL,customer_id INTEGER NOT NULL REFERENCES customer(id),
            phone TEXT NOT NULL,body TEXT NOT NULL,at TEXT NOT NULL,UNIQUE(account,group_id,source_id));
        CREATE INDEX group_speech_page ON group_speech(account,group_id,seq DESC);
        PRAGMA user_version=25;
        """;
    internal event Action<string,string,long>? GroupSpeechReceived;

    internal bool ReceiveGroupSpeech(MemberScopePin pin,string source,DeviceMember author,string body,DateTimeOffset at)
    {
        if(IsGroupInbox(pin.Account) || string.IsNullOrEmpty(pin.WatchToken) || source.Length is 0 or >160 ||
            !RealGroupId(pin.Group) || string.IsNullOrWhiteSpace(body) || body.Length>65536)return false;
        string? number=null;
        if(Regex.IsMatch(author.Identity,@"\A[1-9][0-9]{6,14}@s\.whatsapp\.net\z"))
            number="+"+author.Identity.Split('@')[0];
        else if(!Regex.IsMatch(author.Identity,@"\A[0-9]{1,22}@lid\z"))return false;
        if(author.Phone.Length>0 && (!Regex.IsMatch(author.Phone,@"\A\+[1-9][0-9]{6,14}\z") ||
            number!=null && number!=author.Phone))return false;
        number??=author.Phone.Length==0?null:author.Phone;
        long seq=0;
        Write(db=>{
            if(!MonitorSeat(db,pin.Account) || !WatchStillActive(db,pin))return;
            // Resolve an LID only within this account. Ambiguous or excluded identities never acquire a speech record.
            var mapped=Scalar(db,"SELECT phone FROM identity_map WHERE account=$p0 AND identity=$p1",pin.Account,author.Identity) as string;
            if(mapped!=null && number!=null && number!=mapped)return;
            var phone=number??mapped;
            if(phone==null)return;
            int written=Run(db,"""
                INSERT INTO group_speech(account,group_id,source_id,customer_id,phone,body,at)
                SELECT $p0,$p1,$p2,c.id,c.phone,$p3,$p4 FROM reporting_customer c
                JOIN account a ON a.name=$p0 AND a.kind='专用 WS' JOIN group_title t ON t.account=a.name AND t.group_id=$p1
                WHERE c.phone=$p5 AND NOT EXISTS(SELECT 1 FROM disabled_account WHERE name=a.name)
                AND NOT EXISTS(SELECT 1 FROM group_lifecycle WHERE account=a.name AND group_id=$p1 AND enabled=0)
                AND NOT EXISTS(SELECT 1 FROM group_exclusion WHERE account=a.name AND phone=c.phone)
                AND NOT EXISTS(SELECT 1 FROM identity_conflict WHERE account=a.name AND identity=$p6)
                ON CONFLICT(account,group_id,source_id) DO NOTHING
                """,pin.Account,pin.Group,source,body,at.ToUniversalTime().ToString("O"),phone,author.Identity);
            if(written==1)seq=Convert.ToInt64(Scalar(db,"SELECT last_insert_rowid()"));
        });
        if(seq>0)GroupSpeechReceived?.Invoke(pin.Account,pin.Group,seq);
        return seq>0;
    }
    // This dedicated device is the one whose monitored groups are selected in the group workspace.
    internal const string SpeechMonitorAccount="专用 A";
    private const string VisibleSpeech="""
         FROM group_speech s JOIN reporting_customer c ON c.id=s.customer_id AND c.phone=s.phone
         WHERE s.account=$p0 AND s.group_id=$p1 AND NOT EXISTS(
             SELECT 1 FROM group_exclusion x WHERE x.account=s.account AND x.phone=s.phone)
         AND NOT EXISTS(SELECT 1 FROM disabled_account a WHERE a.name=s.account)
        """;
    internal string[][] ReadGroupSpeech(string account,string group,string query,int offset,int size,CancellationToken token)=>
        Query(token,"SELECT s.seq,c.id,c.name,s.phone,s.at,s.body "+VisibleSpeech+
            " AND ($p2='' OR instr(lower(c.name),lower($p2)) OR instr(s.phone,$p2) OR instr(lower(s.body),lower($p2))) ORDER BY s.seq DESC LIMIT $p3 OFFSET $p4",
            account,group,query,size,offset);
    internal FeedAlert? SpeechAlert(string account,string group,long seq)
    {
        // Keep message text out of notification payloads and activation arguments.
        var row=Query("SELECT COALESCE(NULLIF(c.name,''),s.phone),COALESCE((SELECT title FROM group_title WHERE account=s.account AND group_id=s.group_id),s.group_id)"+
            VisibleSpeech+" AND s.seq=$p2",account,group,seq);
        return row.Length==0?null:new("speech",account,seq.ToString(CultureInfo.InvariantCulture),group,row[0][0]+" · "+row[0][1]);
    }
    internal int SpeechOffset(string account,string group,long seq,int pageSize)=>
        int.Parse(Query("SELECT COUNT(*) "+VisibleSpeech+" AND s.seq>$p2",account,group,seq)[0][0])/pageSize*pageSize;
}
