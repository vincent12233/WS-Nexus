using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal sealed record GroupInput(string Account,string Group,string Key,string Type,DateTimeOffset At,
        string Phone="",string Member="",string Message="",string Value="",bool Complete=false,string[]? Phones=null,string Correlation="");
    private const string GroupSchema="""
        CREATE TABLE group_inbox(seq INTEGER PRIMARY KEY,account TEXT NOT NULL REFERENCES account(name),group_id TEXT NOT NULL,
          source TEXT NOT NULL,source_id TEXT NOT NULL,type TEXT NOT NULL,member_key TEXT NOT NULL,occurred TEXT NOT NULL,received TEXT NOT NULL,
          schema_version INTEGER NOT NULL,correlation TEXT NOT NULL,payload TEXT NOT NULL,state TEXT NOT NULL,attempts INTEGER NOT NULL DEFAULT 0,
          result TEXT NOT NULL DEFAULT '',UNIQUE(account,group_id,source,source_id));
        CREATE INDEX inbox_work ON group_inbox(state,seq);
        CREATE TABLE group_lifecycle(account TEXT NOT NULL,group_id TEXT NOT NULL,enabled INTEGER NOT NULL,at TEXT NOT NULL,PRIMARY KEY(account,group_id));
        CREATE TABLE tracking_scope(account TEXT NOT NULL,group_id TEXT NOT NULL,message_id TEXT NOT NULL,label TEXT NOT NULL,
          registered TEXT NOT NULL,source TEXT NOT NULL,complete INTEGER NOT NULL,definition INTEGER NOT NULL,PRIMARY KEY(account,group_id,message_id));
        CREATE TABLE tracking_target(account TEXT NOT NULL,group_id TEXT NOT NULL,message_id TEXT NOT NULL,customer_id INTEGER NOT NULL REFERENCES customer,
          applicable INTEGER NOT NULL DEFAULT 1,PRIMARY KEY(account,group_id,message_id,customer_id),
          FOREIGN KEY(account,group_id,message_id) REFERENCES tracking_scope);
        CREATE TABLE receipt_error(id INTEGER PRIMARY KEY,account TEXT NOT NULL,group_id TEXT NOT NULL,message_id TEXT NOT NULL,
          member_key TEXT NOT NULL,reason TEXT NOT NULL,at TEXT NOT NULL,UNIQUE(account,group_id,message_id,member_key,reason));
        CREATE TABLE group_rule_run(rule_id INTEGER NOT NULL REFERENCES local_rule,account TEXT NOT NULL,group_id TEXT NOT NULL,
          event_id TEXT NOT NULL,customer_id INTEGER NOT NULL REFERENCES customer,task_id INTEGER NOT NULL REFERENCES task,at TEXT NOT NULL,
          PRIMARY KEY(rule_id,account,group_id,event_id,customer_id));
        CREATE TABLE notice_delivery(account TEXT NOT NULL,group_id TEXT NOT NULL,event_id TEXT NOT NULL,at TEXT NOT NULL,
          PRIMARY KEY(account,group_id,event_id));
        CREATE TABLE member_effect(account TEXT NOT NULL,group_id TEXT NOT NULL,event_id TEXT NOT NULL,profile TEXT NOT NULL,relation TEXT NOT NULL,
          PRIMARY KEY(account,group_id,event_id));
        CREATE TRIGGER group_inbox_role BEFORE INSERT ON group_inbox
          WHEN NOT EXISTS(SELECT 1 FROM account a WHERE a.name=NEW.account AND a.kind='专用 WS' AND a.name NOT IN (SELECT name FROM disabled_account))
          BEGIN SELECT RAISE(ABORT,'群组事件需要有效专用账号'); END;
        CREATE INDEX members_page ON member(account,group_id,present,customer_id);
        CREATE INDEX events_page ON member_event(account,group_id,at DESC,event_id);
        CREATE TRIGGER frozen_receipt_insert BEFORE INSERT ON receipt WHEN NOT EXISTS(
          SELECT 1 FROM tracking_target x WHERE x.account=NEW.account AND x.group_id=NEW.group_id AND x.message_id=NEW.message_id
            AND x.customer_id=NEW.customer_id AND x.applicable=1) BEGIN SELECT RAISE(ABORT,'成员不在登记目标中'); END;
        CREATE TRIGGER frozen_receipt_update BEFORE UPDATE ON receipt WHEN NOT EXISTS(
          SELECT 1 FROM tracking_target x WHERE x.account=NEW.account AND x.group_id=NEW.group_id AND x.message_id=NEW.message_id
            AND x.customer_id=NEW.customer_id AND x.applicable=1) BEGIN SELECT RAISE(ABORT,'成员不在登记目标中'); END;
        """;
    private static void UpgradeGroups(SqliteConnection db)
    {
        Run(db,GroupSchema);
        // Legacy targets can only be demonstrated by an existing individual receipt.
        Run(db,"""
            INSERT INTO tracking_scope SELECT account,group_id,message_id,message_id,at,'旧版可证实回执',0,1 FROM tracked;
            INSERT INTO tracking_target SELECT account,group_id,message_id,customer_id,1 FROM receipt;
            INSERT INTO notice_delivery SELECT account,group_id,event_id,'' FROM member_notice;
            PRAGMA user_version=9;
            """);
    }
    private static void ActiveGroup(SqliteConnection db,string account,string group)
    {
        RequireRole(db,account,"专用 WS");
        if(Equals(Scalar(db,"SELECT enabled FROM group_lifecycle WHERE account=$p0 AND group_id=$p1",account,group),0L))
            throw new InvalidOperationException("群组已停用。");
    }
    private static void KnownGroup(SqliteConnection db,string account,string group)
    {
        if(Scalar(db,"SELECT 1 FROM group_title WHERE account=$p0 AND group_id=$p1 UNION ALL SELECT 1 FROM member WHERE account=$p0 AND group_id=$p1 LIMIT 1",account,group)==null)
            throw new ArgumentException("群组不属于当前账号。");
    }
    private static long EnqueueGroup(SqliteConnection db,GroupInput e,string source)
    {
        RequireRole(db,e.Account,"专用 WS");
        if(string.IsNullOrWhiteSpace(e.Group)||string.IsNullOrWhiteSpace(e.Key)||e.Key.Length>256 || e.Group.Length>256 ||
           e.Type is not ("群组登记" or "群组状态" or "成员快照" or "进群" or "退群" or "身份更新" or "登记追踪" or "阅读回执" or "取消追踪" or "异常事件" or "来源状态"))
            throw new ArgumentException("群组事件缺少合法范围、来源编号或事件类型。");
        if(source is not ("合成模拟" or "授权文件") || e.Phone.Length>64 || e.Member.Length>128 || e.Message.Length>256 ||
           e.Correlation.Length>256 || e.Value.Length>200 || e.Phones is {Length:>100000} ||
           (e.Value.Length>0 && e.Type is not ("群组登记" or "群组状态" or "登记追踪" or "阅读回执" or "来源状态")) ||
           (e.Phones!=null && e.Type!="成员快照"))
            throw new InvalidDataException("事件只能包含本类型允许的来源元数据。");
        if(e.Type=="阅读回执" && e.Value is not ("已读" or "明确未读" or "已送达" or "") ||
           e.Type=="来源状态" && e.Value is not ("正常" or "暂停" or "异常") ||
           e.Type=="群组状态" && e.Value is not ("启用" or "停用"))
            throw new InvalidDataException("来源状态不是允许的枚举值。");
        if(e.Phone.Length>0)Normalize(e.Phone);
        if(e.Phones!=null)foreach(string number in e.Phones)if(number.Length>64)throw new InvalidDataException("成员号码过长。");
        if(e.Phones!=null)e=e with {Phones=Array.ConvertAll(e.Phones,phone=>{
            try{return Normalize(phone);}catch(ArgumentException){return DiagnosticToken(phone);}
        })};
        string json=JsonSerializer.Serialize(e);
        Run(db,"INSERT OR IGNORE INTO group_inbox(account,group_id,source,source_id,type,member_key,occurred,received,schema_version,correlation,payload,state) VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,1,$p8,$p9,'待处理')",
            e.Account,e.Group,source,e.Key,e.Type,e.Member.Length>0?e.Member:e.Phone,e.At.ToUniversalTime().ToString("O"),Now,e.Correlation.Length>0?e.Correlation:e.Key,json);
        using var c=Command(db,"SELECT seq,payload FROM group_inbox WHERE account=$p0 AND group_id=$p1 AND source=$p2 AND source_id=$p3",e.Account,e.Group,source,e.Key);
        using var reader=c.ExecuteReader();reader.Read();
        if(reader.GetString(1)!=json)throw new InvalidDataException("来源编号已绑定不同的事件。");
        return reader.GetInt64(0);
    }
    // Legacy commands already applied these effects inside the enclosing transaction.
    private static void RecordHandled(SqliteConnection db,GroupInput e,string source,string result)
    {
        Run(db,"""
            INSERT INTO group_inbox(account,group_id,source,source_id,type,member_key,occurred,received,schema_version,correlation,payload,state,attempts,result)
            VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,1,$p8,$p9,'已处理',1,$p10)
            ON CONFLICT(account,group_id,source,source_id) DO NOTHING
            """,e.Account,e.Group,source,e.Key,e.Type,e.Member.Length>0?e.Member:e.Phone,e.At.ToUniversalTime().ToString("O"),Now,
            e.Correlation.Length>0?e.Correlation:e.Key,JsonSerializer.Serialize(e),result);
    }
    private static GroupInput MemberInput(LocalEvent e,string identity="")=>new(e.Account,e.Group,e.Key,e.Kind,e.At,e.Raw,identity);
    private void RequireSyntheticGroupSource()
    {
        RequireDemo();
        if(CrmQaWorkspace.Root==null || !root.StartsWith(CrmQaWorkspace.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("模拟器需要独立合成工作区。");
    }
    internal long QueueSynthetic(GroupInput e)
    {
        RequireSyntheticGroupSource();
        long seq=0;Write(db=>seq=EnqueueGroup(db,e,"合成模拟"));return seq;
    }
    internal string ProcessGroupEvent(long seq)
    {
        string outcome="";
        Write(db=>outcome=ApplyQueued(db,seq));
        return outcome;
    }
    private static string ApplyQueued(SqliteConnection db,long seq)
    {
        using var c=Command(db,"SELECT payload,state,attempts FROM group_inbox WHERE seq=$p0",seq);
        using var reader=c.ExecuteReader();if(!reader.Read())throw new ArgumentException("找不到群组事件。");
        var e=JsonSerializer.Deserialize<GroupInput>(reader.GetString(0))!;
        string state=reader.GetString(1);int attempts=reader.GetInt32(2);reader.Close();
        if(state=="已处理"||attempts>=3)return state;
        Run(db,"SAVEPOINT apply_group");
        try
        {
            RequireRole(db,e.Account,"专用 WS");
            if(e.Type!="群组登记")KnownGroup(db,e.Account,e.Group);
            if(e.Type!="群组状态")ActiveGroup(db,e.Account,e.Group);
            DispatchGroup(db,e);
            state="已处理";
            string result="已应用";
            if(e.Type is "进群" or "退群"){
                result=Scalar(db,"SELECT profile||' · '||relation FROM member_effect WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",e.Account,e.Group,e.Key) as string??"待核实成员身份或排除范围";
            }
            Run(db,"UPDATE group_inbox SET state=$p0,attempts=attempts+1,result=$p2 WHERE seq=$p1",state,seq,result);
            Run(db,"RELEASE apply_group");
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidDataException or InvalidOperationException or SqliteException or FormatException)
        {
            Run(db,"ROLLBACK TO apply_group; RELEASE apply_group");state="异常";
            Run(db,"UPDATE group_inbox SET state=$p0,attempts=attempts+1,result=$p1 WHERE seq=$p2",state,ex.Message,seq);
            if(e.Type=="阅读回执")RejectReceipt(db,e.Account,e.Group,e.Message,e.Phone,ex.Message);
        }
        return state;
    }
    private static void RejectReceipt(SqliteConnection db,string account,string group,string message,string who,string why)
    {
        // Invalid identity fields can contain arbitrary text. Keep a stable diagnostic token instead.
        if(!long.TryParse(who,out _)){
            try{who=Normalize(who);}catch(ArgumentException){who=DiagnosticToken(who);}
        }
        Run(db,"INSERT OR IGNORE INTO receipt_error(account,group_id,message_id,member_key,reason,at) VALUES($p0,$p1,$p2,$p3,$p4,$p5)",account,group,message,who,why,Now);
    }
    private static string DiagnosticToken(string value)=>"未识别身份-"+Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)))[..12];
    private static void DispatchGroup(SqliteConnection db,GroupInput e)
    {
        switch(e.Type)
        {
            case "群组登记":ObserveDirectory(db,e.Account,e.Group,e.Value,e.At);break;
            case "群组状态":
                if(e.Value is not ("启用" or "停用"))throw new ArgumentException("无效群组状态。");
                Run(db,"INSERT INTO group_lifecycle VALUES($p0,$p1,$p2,$p3) ON CONFLICT(account,group_id) DO UPDATE SET enabled=excluded.enabled,at=excluded.at WHERE excluded.at>group_lifecycle.at",e.Account,e.Group,e.Value=="启用",e.At.ToUniversalTime().ToString("O"));break;
            case "进群":case "退群":Observe(db,new(e.Account,e.Group,e.Key,e.Phone,e.Type,e.At),e.Member);break;
            case "身份更新":
                if(e.Member.Length==0||e.Phone.Length==0)throw new ArgumentException("缺少可核实的来源身份。");
                string phone=Normalize(e.Phone);
                string? prior=Scalar(db,"SELECT phone FROM identity_map WHERE account=$p0 AND identity=$p1",e.Account,e.Member) as string;
                if(prior!=null&&prior!=phone)Run(db,"INSERT OR IGNORE INTO identity_conflict VALUES($p0,$p1,$p2)",e.Account,e.Member,phone);
                else {
                    Run(db,"INSERT OR IGNORE INTO identity_map VALUES($p0,$p1,$p2)",e.Account,e.Member,phone);
                    using var command=Command(db,"SELECT group_id,source_id,kind,at FROM identity_event WHERE account=$p0 AND identity=$p1 ORDER BY at,source_id LIMIT 1",e.Account,e.Member);
                    using var row=command.ExecuteReader();
                    if(row.Read()){var pending=new LocalEvent(e.Account,row.GetString(0),row.GetString(1),phone,row.GetString(2),DateTimeOffset.Parse(row.GetString(3)));row.Close();Observe(db,pending,e.Member);}
                }break;
            case "成员快照":
                var people=e.Phones??throw new ArgumentException("缺少来源名单。");
                ApplySnapshot(db,e.Account,JsonSerializer.SerializeToElement(new{type=e.Type,group=e.Group,id=e.Key,at=e.At,complete=e.Complete,count=people.Length,members=people.Select(phone=>new{phone})}),e.At);break;
            case "登记追踪":RegisterTrack(db,e.Account,e.Group,e.Message,"等待回执",null,e.Value);break;
            case "取消追踪":RegisterTrack(db,e.Account,e.Group,e.Message,"已取消",null,"");break;
            case "阅读回执":
                var id=Scalar(db,"SELECT id FROM customer WHERE phone=$p0",Normalize(e.Phone))??throw new ArgumentException("无法核实回执成员。");
                RecordReceipt(db,e.Account,e.Group,e.Message,Convert.ToInt32(id),e.Value,e.At.ToUniversalTime().ToString("O"));break;
            case "来源状态":
                if(e.Value is not ("正常" or "暂停" or "异常"))throw new ArgumentException("来源状态无效。");
                Audit(db,"来源状态",e.Account+" / "+e.Group+" / "+e.Value);break;
            case "异常事件":throw new InvalidDataException("来源报告异常事件。");
        }
    }
    public int RecoverGroupEvents(int limit=100)
    {
        int processed=0;
        foreach(var row in Query("SELECT seq FROM group_inbox WHERE state='待处理' ORDER BY seq LIMIT $p0",Math.Clamp(limit,1,1000)))
            if(ProcessGroupEvent(long.Parse(row[0]))=="已处理")processed++;
        return processed;
    }
}
