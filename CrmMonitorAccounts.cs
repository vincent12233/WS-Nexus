using System;
using System.Linq;
using System.IO;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    // The four child tables reference the parent by name. Replace only the role uniqueness
    // constraint, then validate every FK before committing the migration.
    private static void UpgradeDeviceSeats(SqliteConnection db){
        Run(db,"PRAGMA foreign_keys=OFF; PRAGMA legacy_alter_table=ON");
        try{
            using var transaction=db.BeginTransaction(deferred:false);
            Run(db,"""
                CREATE TABLE inbox_account_new(account TEXT PRIMARY KEY REFERENCES account(name),role TEXT NOT NULL CHECK(role IN('support','vip')));
                INSERT INTO inbox_account_new SELECT account,role FROM inbox_group_account;
                DROP TABLE inbox_group_account;
                ALTER TABLE inbox_account_new RENAME TO inbox_group_account;
                CREATE TABLE monitor_joined(account TEXT NOT NULL REFERENCES account(name),group_id TEXT NOT NULL,PRIMARY KEY(account,group_id)) WITHOUT ROWID;
                INSERT INTO preference(name,value)
                    SELECT 'ws.device.binding/'||substr(name,length('ws.inbox.source/')+1),value
                    FROM preference WHERE substr(name,1,length('ws.inbox.source/'))='ws.inbox.source/';
                PRAGMA user_version=27;
                """);
            Run(db,"""
                INSERT OR IGNORE INTO preference(name,value)
                  SELECT 'ws.device.binding/'||account,'legacy/unverified' FROM (
                    SELECT account FROM group_title WHERE group_id LIKE '%@g.us'
                    UNION SELECT account FROM private_chat_directory
                    UNION SELECT account FROM private_chat_scope
                    UNION SELECT account FROM inbox_group_text
                  );
                """);
            if(Scalar(db,"PRAGMA foreign_key_check")!=null)throw new InvalidDataException("设备账号升级未通过关系校验。");
            transaction.Commit();
        }finally{Run(db,"PRAGMA legacy_alter_table=OFF; PRAGMA foreign_keys=ON");}
    }
    internal static bool VipSeat(string name)=>SeatOf(name,VipInbox);
    private static bool SeatOf(string name,string role)=>name==role ||
        (name.StartsWith(role+" #",StringComparison.Ordinal) && int.TryParse(name.AsSpan(role.Length+2),out int n) && n>=2 && name==role+" #"+n);
    internal string[] MonitorAccounts()=>Query("SELECT name FROM account WHERE kind='专用 WS' AND name NOT IN(SELECT account FROM inbox_group_account) AND name NOT IN(SELECT name FROM disabled_account) ORDER BY name").Select(r=>r[0]).Where(n=>!IsGroupInbox(n)).ToArray();
    internal string[] GroupSeats(string role)=>Query("SELECT account FROM inbox_group_account WHERE role=$p0 AND account NOT IN(SELECT name FROM disabled_account) ORDER BY rowid",VipSeat(role)?"vip":"support").Select(r=>r[0]).ToArray();
    internal string CurrentGroupSeat(string role){
        string selected=Preference("ws.group.seat/"+role,role);
        return selected!=role && GroupSeats(role).Contains(selected)?selected:role;
    }
    internal string NewDeviceSeat(string role){
        bool group=role==SupportInbox || role==VipInbox;
        if(!group && role!="群组监控")throw new ArgumentException("未知设备用途。");
        string seat="";
        Write(db=>seat=InsertDeviceSeat(db,role,group));
        return seat;
    }
    private static string InsertDeviceSeat(SqliteConnection db,string role,bool group){
        for(int i=2;;i++){
            string seat=role+" #"+i;
            if(Run(db,"INSERT OR IGNORE INTO account(name,kind) VALUES($p0,'专用 WS')",seat)!=1)continue;
            if(group)Run(db,"INSERT INTO inbox_group_account VALUES($p0,$p1)",seat,role==VipInbox?"vip":"support");
            Audit(db,"新增独立设备账号",seat);
            return seat;
        }
    }
    internal const string LegacyMonitorDevice="ws.monitor.legacy-device";
    internal void AdoptLegacyMonitorDevice(){
        Write(db=>{
            if(!MonitorSeat(db,SpeechMonitorAccount) ||
                !Equals(Scalar(db,"SELECT value FROM preference WHERE name=$p0","ws.device.binding/"+SpeechMonitorAccount),"legacy/unverified") ||
                Scalar(db,"SELECT value FROM preference WHERE name=$p0",LegacyMonitorDevice)!=null)return;
            var seat=InsertDeviceSeat(db,"群组监控",false);
            Run(db,"INSERT INTO preference VALUES($p0,$p1)",LegacyMonitorDevice,seat);
            Run(db,"INSERT OR REPLACE INTO preference VALUES('ws.monitor.active',$p0)",seat);
            Run(db,"INSERT INTO preference SELECT $p0,CASE WHEN json_valid(value) THEN json_set(value,'$.Members',json('false')) ELSE value END FROM preference WHERE name=$p1","ws.groups.scope/"+seat,"ws.groups.scope/"+SpeechMonitorAccount);
        });
    }
    private static bool MonitorSeat(SqliteConnection db,string account)=>!IsGroupInbox(account) &&
        Scalar(db,"SELECT 1 FROM account WHERE name=$p0 AND kind='专用 WS' AND name NOT IN(SELECT name FROM disabled_account)",account)!=null;
    internal string BeginMonitorReplacement(string current){
        string next="";
        Write(db=>{
            if(!MonitorSeat(db,current))throw new InvalidOperationException("监控账号不可用。");
            next=InsertDeviceSeat(db,"群组监控",false);
            Run(db,"INSERT INTO preference VALUES($p0,$p1)","ws.monitor.replaces/"+next,current);
        });
        return next;
    }
    private const string MonitorStoragePrefix="ws.monitor.storage/";
    private static string MonitorStorageIdentity(SqliteConnection db,string account){
        if(Scalar(db,"SELECT value FROM preference WHERE name=$p0",MonitorStoragePrefix+account) is string physical)return physical;
        var legacy=Scalar(db,"SELECT value FROM preference WHERE name=$p0",LegacyMonitorDevice) as string;
        if(legacy==null)return account;
        if(legacy==account)return SpeechMonitorAccount;
        return account==SpeechMonitorAccount?"legacy-monitor-history":account;
    }
    internal string MonitorStorageIdentity(string account){
        using var db=Open();return MonitorStorageIdentity(db,account);
    }
    // A QR login belongs to a physical device folder. The groups and events belong to the verified phone.
    internal string ResolveMonitorLogin(string account,string physical,string fingerprint)=>ResolveMonitorLogin(account,physical,fingerprint,out _);
    internal string ResolveMonitorLogin(string account,string physical,string fingerprint,out string? paused){
        string? replaced=null;
        if(!System.Text.RegularExpressions.Regex.IsMatch(fingerprint,@"\A[0-9a-f]{64}\z"))throw new InvalidDataException("无法确认监控号码。");
        string result=account;
        Write(db=>{
            if(!MonitorSeat(db,account) || MonitorStorageIdentity(db,account)!=physical)
                throw new InvalidOperationException("设备归属已改变。");
            const string prefix="ws.device.binding/";
            string source="monitor/"+fingerprint;
            var bound=Scalar(db,"SELECT value FROM preference WHERE name=$p0",prefix+account) as string;
            void CompleteReplacement(string selected){
                string pending="ws.monitor.replaces/"+account;
                if(Scalar(db,"SELECT value FROM preference WHERE name=$p0",pending) is not string old)return;
                Run(db,"DELETE FROM preference WHERE name=$p0",pending);
                if(old!=selected && MonitorSeat(db,old)){
                    Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,'1')","ws.paused/"+old);
                    replaced=old;
                }
                Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,'0')","ws.paused/"+selected);
            }
            if(bound==source){CompleteReplacement(account);return;}
            var previous=Scalar(db,"SELECT substr(name,length($p0)+1) FROM preference WHERE substr(name,1,length($p0))=$p0 AND value=$p1",prefix,source) as string;
            if(previous!=null && !MonitorSeat(db,previous))throw new InvalidOperationException("此号码的监控账号已停用。");
            if(previous==null && bound==null){
                Run(db,"INSERT INTO preference VALUES($p0,$p1)",prefix+account,source);
                CompleteReplacement(account);return;
            }
            result=previous??InsertDeviceSeat(db,"群组监控",false);
            if(previous==null)Run(db,"INSERT INTO preference VALUES($p0,$p1)",prefix+result,source);
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1),($p2,$p3)",MonitorStoragePrefix+account,"detached-"+Guid.NewGuid().ToString("N"),MonitorStoragePrefix+result,physical);
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)","ws.groups.scope/"+result,"{\"Mode\":\"all\"}");
            var active=Scalar(db,"SELECT value FROM preference WHERE name='ws.monitor.active'") as string??SpeechMonitorAccount;
            if(active==account)Run(db,"INSERT OR REPLACE INTO preference VALUES('ws.monitor.active',$p0)",result);
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,'0')","ws.paused/"+result);
            CompleteReplacement(result);
            Audit(db,"按登录号码切换监控群目录",account+" → "+result);
        });
        paused=replaced;
        return result;
    }
    internal int ReceiveMonitorDirectory(string account,DateTimeOffset at,DirectoryGroup[] groups){
        int changed=0;bool applied=false;
        Write(db=>{
            if(!MonitorSeat(db,account) || groups.Any(g=>!RealGroupId(g.Id)))throw new InvalidDataException("当前群目录或专用账号无效。");
            var checkpoint="ws.monitor.snapshot/"+account;
            var stamp=at.ToUniversalTime().ToString("O");
            if(string.CompareOrdinal(Scalar(db,"SELECT value FROM preference WHERE name=$p0",checkpoint) as string,stamp)>=0)return;
            changed=MergeGroupDirectory(db,account,at,groups,"已登录设备群目录");
            Run(db,"DELETE FROM monitor_joined WHERE account=$p0",account);
            foreach(var g in groups)Run(db,"INSERT INTO monitor_joined VALUES($p0,$p1)",account,g.Id);
            Run(db,"UPDATE preference SET value='' WHERE name IN(SELECT $p1||group_id FROM group_title t WHERE account=$p0 AND NOT EXISTS(SELECT 1 FROM monitor_joined j WHERE j.account=t.account AND j.group_id=t.group_id))",account,WatchPrefix(account));
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",checkpoint,stamp);
            Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,'1')","ws.monitor.full/"+account);
            applied=true;
        });
        if(applied)GroupDirectoryChanged?.Invoke(account);
        return changed;
    }
}
