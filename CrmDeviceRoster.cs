using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string DeviceRosterSchema = """
        CREATE TABLE device_roster(account TEXT NOT NULL REFERENCES account(name),group_id TEXT NOT NULL,
            identity TEXT NOT NULL,phone TEXT NOT NULL,present INTEGER NOT NULL,at TEXT NOT NULL,priority INTEGER NOT NULL,
            PRIMARY KEY(account,group_id,identity)) WITHOUT ROWID;
        CREATE INDEX device_roster_phone ON device_roster(account,group_id,phone);
        CREATE VIEW group_roster AS
          SELECT m.account,m.group_id,c.id customer_id,c.name,c.phone label,m.present,m.at,'' identity,'已关联主档' disposition
          FROM member m JOIN reporting_customer c ON c.id=m.customer_id
          UNION ALL
          SELECT r.account,r.group_id,0,'',COALESCE(NULLIF(r.phone,''),r.identity),r.present,r.at,r.identity,
            CASE WHEN r.phone='' THEN '待核对号码' WHEN EXISTS(SELECT 1 FROM group_exclusion x WHERE x.account=r.account AND x.phone=r.phone)
              THEN '白名单 · 跳过建档' WHEN r.present=1 THEN '可建档' ELSE '未建档' END
          FROM device_roster r WHERE NOT EXISTS(SELECT 1 FROM excluded e WHERE e.phone=r.phone)
          AND NOT EXISTS(SELECT 1 FROM archived a JOIN customer c ON c.id=a.customer_id WHERE c.phone=r.phone)
          AND NOT EXISTS(SELECT 1 FROM member m JOIN customer c ON c.id=m.customer_id
            WHERE m.account=r.account AND m.group_id=r.group_id AND c.phone=r.phone);
        PRAGMA user_version=14;
        """;

    internal sealed record DeviceMember(string Identity,string Phone);
    internal sealed record MemberScopePin(string Account,string Group,string Title,string? WatchToken=null);
    private static string WatchPrefix(string account)=>"ws.groups.watch/"+account+"/";
    internal static bool RealGroupId(string jid)=>Regex.IsMatch(jid,@"\A[0-9]{5,20}(?:-[0-9]{5,20})?@g\.us\z");
    internal string[][] GroupWatches(string account="专用 A")=>Query("""
        SELECT t.group_id,p.value,t.title FROM group_title t JOIN preference p ON p.name=$p0||t.group_id
        JOIN account a ON a.name=t.account AND a.kind='专用 WS'
        WHERE t.account=$p1 AND p.value<>'' AND NOT EXISTS(SELECT 1 FROM disabled_account d WHERE d.name=t.account)
        AND NOT EXISTS(SELECT 1 FROM group_lifecycle l WHERE l.account=t.account AND l.group_id=t.group_id AND l.enabled=0)
        """,WatchPrefix(account),account);
    internal MemberScopePin? CurrentWatch(string jid,string token,string account="专用 A")
    {
        var row=Query("SELECT t.title FROM group_title t JOIN preference p ON p.name=$p0 WHERE t.account=$p1 AND t.group_id=$p2 AND p.value=$p3 AND p.value<>''",
            WatchPrefix(account)+jid,account,jid,token).FirstOrDefault();
        return row==null?null:new(account,jid,row[0],token);
    }
    internal void SetGroupWatch(string account,string jid,bool on,bool inherit=false,string? channel=null){
        Write(db=>{
            if((!MonitorSeat(db,account) && !BoundGroupInbox(db,account)) || !RealGroupId(jid))throw new InvalidDataException("请选择当前账号的已识别群。");
            ActiveGroup(db,account,jid);
            if(Scalar(db,"SELECT 1 FROM group_title WHERE account=$p0 AND group_id=$p1",account,jid)==null)throw new InvalidDataException("群目录已变更，请刷新。");
            if(on && MonitorSeat(db,account) && Scalar(db,"SELECT 1 FROM preference WHERE name=$p0","ws.monitor.full/"+account)!=null &&
               Scalar(db,"SELECT 1 FROM monitor_joined WHERE account=$p0 AND group_id=$p1",account,jid)==null)throw new InvalidDataException("该群已不在当前账号的群目录中。");
            if(channel!=null)WriteGroupChannel(db,account,jid,channel);
            var key=WatchPrefix(account)+jid;
            var value=Scalar(db,"SELECT value FROM preference WHERE name=$p0",key) as string;
            if((inherit && value!=null) || ((value?.Length>0)==on && value!=null))return;
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,on?Guid.NewGuid().ToString("N"):"");
            Audit(db,on?"开启群成员监控":"停止群成员监控",account+" / "+jid);
        });
        if(VipSeat(account))GroupDirectoryChanged?.Invoke(account);
    }
    private const string GroupChannelPrefix="crm.group.channel/";
    private static string ChannelPrefix(string account)=>GroupChannelPrefix+account.Length+"/"+account+"/";
    internal string[][] GroupChannels(string account)=>Query("""
        SELECT t.group_id,p.value FROM group_title t JOIN preference p ON p.name=$p1||t.group_id
        WHERE t.account=$p0
        """,account,ChannelPrefix(account));

    internal void SaveGroupChannel(string account,string jid,string channel)=>Write(db=>{
        ActiveGroup(db,account,jid);
        if(!RealGroupId(jid) || Scalar(db,"SELECT 1 FROM group_title WHERE account=$p0 AND group_id=$p1",account,jid)==null)
            throw new InvalidDataException("群目录已变更，请刷新。");
        WriteGroupChannel(db,account,jid,channel);
    });
    private static void WriteGroupChannel(SqliteConnection db,string account,string jid,string channel)
    {
        channel=channel.Trim();
        if(channel.Length>96 || channel.Any(char.IsControl))throw new ArgumentException("渠道最多 96 个字符，请填写单行名称。");
        var key=ChannelPrefix(account)+jid;
        if(channel.Length==0)Run(db,"DELETE FROM preference WHERE name=$p0",key);
        else Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,channel);
        Audit(db,"设置群建档渠道",account+" / "+jid+" / "+channel);
    }
    private static void FirstGroupSource(SqliteConnection db,string phone,string account,string jid,string origin)
    {
        FirstSource(db,phone,origin);
        Run(db,"""
            UPDATE customer_ops SET channel=(SELECT value FROM preference WHERE name=$p1)
            WHERE customer_id=(SELECT id FROM customer WHERE phone=$p0) AND channel=''
              AND EXISTS(SELECT 1 FROM preference WHERE name=$p1)
            """,phone,ChannelPrefix(account)+jid);
    }
    private static bool WatchStillActive(SqliteConnection db,MemberScopePin pin)=>pin.WatchToken==null ||
        Equals(Scalar(db,"SELECT value FROM preference WHERE name=$p0",WatchPrefix(pin.Account)+pin.Group),pin.WatchToken);
    private static void CheckMemberPin(SqliteConnection db,MemberScopePin pin,string group)
    {
        if((pin.Account!="专用 A" && (pin.WatchToken==null || (!MonitorSeat(db,pin.Account) && !BoundGroupInbox(db,pin.Account)))) || group!=pin.Group || !Regex.IsMatch(group,@"\A[0-9]{5,20}(?:-[0-9]{5,20})?@g\.us\z") ||
            Scalar(db,"SELECT 1 FROM group_title WHERE account=$p0 AND group_id=$p1 AND ($p2 IS NOT NULL OR title=$p3)",pin.Account,group,pin.WatchToken,pin.Title)==null)
            throw new InvalidDataException("指定群绑定不匹配。");
        ActiveGroup(db,pin.Account,group);
    }
    private static string MemberPhone(SqliteConnection db,MemberScopePin pin,DeviceMember person)
    {
        bool local=Regex.IsMatch(person.Identity,@"\A[0-9]{1,22}@lid\z");
        string phone=person.Phone.Length==0?"":Normalize(person.Phone);
        if(!local && (phone.Length==0 || person.Identity!=phone[1..]+"@s.whatsapp.net"))
            throw new InvalidDataException("成员身份无效。");
        var known=Scalar(db,"SELECT phone FROM identity_map WHERE account=$p0 AND identity=$p1",pin.Account,person.Identity) as string;
        if(phone.Length>0 && known!=null && phone!=known)
            Run(db,"INSERT OR IGNORE INTO identity_conflict VALUES($p0,$p1,$p2)",pin.Account,person.Identity,phone);
        if(Scalar(db,"SELECT 1 FROM identity_conflict WHERE account=$p0 AND identity=$p1 LIMIT 1",pin.Account,person.Identity)!=null)return "";
        if(known==null && phone.Length>0 && !Excluded(db,phone))
            Run(db,"INSERT INTO identity_map VALUES($p0,$p1,$p2)",pin.Account,person.Identity,phone);
        return known??phone;
    }
    private static void SaveObservation(SqliteConnection db,MemberScopePin pin,string identity,string phone,bool present,string at,int priority)
    {
        int written=Run(db,"""
            INSERT INTO device_roster VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)
            ON CONFLICT(account,group_id,identity) DO UPDATE SET phone=excluded.phone,present=excluded.present,at=excluded.at,priority=excluded.priority
            WHERE excluded.at>device_roster.at OR (excluded.at=device_roster.at AND excluded.priority>=device_roster.priority)
            """,pin.Account,pin.Group,identity,phone,present,at,priority);
        if(present)Run(db,"""
            INSERT INTO report_first_roster VALUES($p0,$p1,$p2,$p3)
            ON CONFLICT(account,group_id,identity) DO UPDATE SET at=excluded.at WHERE excluded.at<report_first_roster.at
            """,pin.Account,pin.Group,identity,at);
        if(written>0 && VipSeat(pin.Account) && pin.WatchToken!=null)
            Run(db,"INSERT OR REPLACE INTO inbox_vip_observation VALUES($p0,$p1,$p2,$p3)",pin.Account,pin.Group,identity,pin.WatchToken);
    }
    private static void LinkObservedProfile(SqliteConnection db,MemberScopePin pin,DeviceMember person)
    {
        Run(db,"""
            INSERT INTO member SELECT r.account,r.group_id,c.id,r.present,r.at FROM device_roster r
            JOIN reporting_customer c ON c.phone=r.phone WHERE r.account=$p0 AND r.group_id=$p1 AND r.identity=$p2
            ON CONFLICT(account,group_id,customer_id) DO UPDATE SET present=excluded.present,at=excluded.at WHERE excluded.at>member.at
            """,pin.Account,pin.Group,person.Identity);
    }
    internal void ReceiveDeviceRoster(MemberScopePin pin,string group,DeviceMember[] people,DateTimeOffset observed,bool complete)
    {
        if(people.Length>4096)throw new InvalidDataException("成员名册过大。");
        string at=observed.ToUniversalTime().ToString("O");
        Write(db=>{
            if(!WatchStillActive(db,pin))return;
            CheckMemberPin(db,pin,group);
            Run(db,"CREATE TEMP TABLE IF NOT EXISTS roster_seen(identity TEXT PRIMARY KEY);DELETE FROM roster_seen;");
            foreach(var person in people){
                if(Run(db,"INSERT OR IGNORE INTO roster_seen VALUES($p0)",person.Identity)==0)throw new InvalidDataException("重复成员。");
                string phone=MemberPhone(db,pin,person);
                if(phone.Length>0 && Excluded(db,phone))continue;
                SaveObservation(db,pin,person.Identity,phone,true,at,0);
                if(phone.Length>0){
                    ReplayIdentity(db,pin.Account,person.Identity,phone,phone,group);
                    if(Scalar(db,"SELECT 1 FROM device_roster WHERE account=$p0 AND group_id=$p1 AND identity=$p2 AND present=1",pin.Account,group,person.Identity)!=null)
                        FileObservedPhone(db,pin.Account,group,phone);
                    LinkObservedProfile(db,pin,person);
                }
            }
            if(complete){
                Run(db,"""
                    UPDATE device_roster SET present=0,at=$p2,priority=0 WHERE account=$p0 AND group_id=$p1
                    AND present=1 AND at<$p2 AND identity NOT IN(SELECT identity FROM roster_seen)
                    """,pin.Account,group,at);
                Run(db,"""
                    UPDATE member SET present=0,at=$p2 WHERE account=$p0 AND group_id=$p1 AND at<$p2 AND present=1
                    AND customer_id IN(SELECT c.id FROM customer c JOIN device_roster r ON r.phone=c.phone
                      WHERE r.account=$p0 AND r.group_id=$p1 GROUP BY c.id HAVING MAX(r.present)=0)
                    """,pin.Account,group,at);
            }
        });
        GroupDirectoryChanged?.Invoke(pin.Account);
    }
    internal void ReceiveDeviceMember(MemberScopePin pin,string group,DeviceMember person,DateTimeOffset time,string source,string kind,bool removed=false)
    {
        if(source.Length is 0 or >160 || kind is not ("进群" or "退群"))throw new InvalidDataException("成员通知无效。");
        bool changed=false;
        Write(db=>{
            if(!WatchStillActive(db,pin))return;
            CheckMemberPin(db,pin,group);
            string phone=MemberPhone(db,pin,person);
            if(phone.Length>0 && Excluded(db,phone))return;
            var key="WS/"+source+"/"+kind+"/"+person.Identity;
            if(Scalar(db,"SELECT 1 FROM identity_event WHERE account=$p0 AND group_id=$p1 AND source_id=$p2",pin.Account,group,key)!=null)return;
            var item=new LocalEvent(pin.Account,group,key,phone,kind,time);
            changed=Observe(db,item,person.Identity,group);
            if(!changed)return;
            if(removed && kind=="退群")Run(db,"INSERT OR IGNORE INTO group_removal VALUES($p0,$p1,$p2)",pin.Account,group,key);
            SaveObservation(db,pin,person.Identity,phone,kind=="进群",time.ToUniversalTime().ToString("O"),kind=="进群"?1:2);
            RecordHandled(db,MemberInput(item,person.Identity),"Baileys 指定群","已处理成员通知");
        });
        if(changed)GroupDirectoryChanged?.Invoke(pin.Account);
    }
    private static void FileObservedPhone(SqliteConnection db,string account,string group,string phone)
    {
        if(Run(db,"""
            INSERT INTO customer(name,raw,phone) SELECT '',$p0,$p0 WHERE NOT EXISTS(
                SELECT 1 FROM group_exclusion WHERE account=$p1 AND phone=$p0) ON CONFLICT(phone) DO NOTHING
            """,phone,account)>0)FirstGroupSource(db,phone,account,group,"成员名册 · "+account+" / "+group);
    }
    internal int FileRosterCustomer(string account,string group,string identity)
    {
        int id=0;
        Write(db=>{
            ActiveGroup(db,account,group);
            string phone=Scalar(db,"SELECT label FROM group_roster WHERE account=$p0 AND group_id=$p1 AND identity=$p2 AND disposition='可建档'",account,group,identity) as string
                ??throw new InvalidOperationException("成员状态已改变，请刷新名册。");
            FileObservedPhone(db,account,group,phone);
            Run(db,"""
                INSERT INTO member SELECT r.account,r.group_id,c.id,r.present,r.at FROM device_roster r JOIN customer c ON c.phone=r.phone
                WHERE r.account=$p0 AND r.group_id=$p1 AND r.identity=$p2 ON CONFLICT DO NOTHING
                """,account,group,identity);
            id=Convert.ToInt32(Scalar(db,"SELECT id FROM customer WHERE phone=$p0",phone));
            Audit(db,"从成员名册建档",account+" / "+group);
        });
        return id;
    }
}
