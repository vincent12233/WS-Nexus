using System;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal bool Observe(LocalEvent e,string identity)
    {
        bool changed=false;
        Write(db=>{changed=Observe(db,e,identity);if(changed)RecordHandled(db,MemberInput(e,identity),"本地登记","已记录来源身份");});
        return changed;
    }
    private static bool Observe(SqliteConnection db,LocalEvent e,string identity,string replayGroup="")
    {
        ActiveGroup(db,e.Account,e.Group);
        if(string.IsNullOrWhiteSpace(identity))return ReceiveMember(db,e);
        if(string.IsNullOrWhiteSpace(e.Key)||string.IsNullOrWhiteSpace(e.Group)||string.IsNullOrWhiteSpace(e.Account)||e.Kind is not ("进群" or "退群"))
            throw new ArgumentException("成员事件缺少来源范围或类型。");
        string? reported=string.IsNullOrWhiteSpace(e.Raw)?null:Normalize(e.Raw);
        var mapped=Scalar(db,"SELECT phone FROM identity_map WHERE account=$p0 AND identity=$p1",e.Account,identity) as string;
        if(reported!=null&&Excluded(db,reported)||mapped!=null&&Excluded(db,mapped))return false;
        bool inserted=Run(db,"INSERT OR IGNORE INTO identity_event VALUES($p0,$p1,$p2,$p3,$p4,$p5)",e.Account,e.Group,e.Key,identity,e.Kind,e.At.ToUniversalTime().ToString("O"))>0;
        if(mapped!=null&&reported!=null&&mapped!=reported)
        {
            Run(db,"INSERT OR IGNORE INTO identity_conflict VALUES($p0,$p1,$p2)",e.Account,identity,reported);
            return inserted;
        }
        if(Scalar(db,"SELECT 1 FROM identity_conflict WHERE account=$p0 AND identity=$p1",e.Account,identity)!=null)return inserted;
        if(mapped==null&&reported!=null)
        {
            Run(db,"INSERT INTO identity_map VALUES($p0,$p1,$p2)",e.Account,identity,reported);
            mapped=reported;
        }
        if(mapped==null)return inserted;
        return ReplayIdentity(db,e.Account,identity,mapped,e.Raw,replayGroup) || inserted;
    }
    private static bool ReplayIdentity(SqliteConnection db,string account,string identity,string mapped,string raw,string group="")
    {
        var pending=new System.Collections.Generic.List<LocalEvent>();
        using(var cmd=Command(db,"""
            SELECT i.group_id,i.source_id,i.kind,i.at FROM identity_event i
            WHERE i.account=$p0 AND i.identity=$p1 AND ($p2='' OR i.group_id=$p2) AND NOT EXISTS(SELECT 1 FROM excluded_join_event x WHERE x.account=i.account AND x.group_id=i.group_id AND x.event_id=i.source_id) AND NOT EXISTS(SELECT 1 FROM member_event e WHERE e.account=i.account AND e.group_id=i.group_id AND e.event_id=i.source_id)
            ORDER BY i.at,i.source_id
            """,account,identity,group))
        using(var reader=cmd.ExecuteReader())while(reader.Read())pending.Add(new(account,reader.GetString(0),reader.GetString(1),
            raw.Length==0?mapped:raw,reader.GetString(2),DateTimeOffset.Parse(reader.GetString(3))));
        foreach(var ev in pending)
        {
            if(ev.Kind=="退群" && Scalar(db,"SELECT 1 FROM customer WHERE phone=$p0 UNION ALL SELECT 1 FROM group_exclusion WHERE account=$p1 AND phone=$p0",mapped,account)==null)continue;
            ReceiveMember(db,ev,group);
        }
        return pending.Count>0;
    }
    internal void ConfirmIdentity(string account,string identity,string raw)=>Write(db=>{
        var known=Scalar(db,"SELECT phone FROM identity_map WHERE account=$p0 AND identity=$p1",account,identity) as string;
        var phone=Normalize(raw);
        if(Excluded(db,phone))throw new ArgumentException("此号码已排除。");
        if(known!=null&&known!=phone)
        {
            if(Scalar(db,"SELECT 1 FROM identity_conflict WHERE account=$p0 AND identity=$p1 AND reported=$p2",account,identity,phone)==null)
                throw new ArgumentException("请核实当前绑定或来源报告的号码。");
            Run(db,"UPDATE identity_map SET phone=$p2 WHERE account=$p0 AND identity=$p1",account,identity,phone);
        }
        using var command=Command(db,"SELECT group_id,source_id,kind,at FROM identity_event WHERE account=$p0 AND identity=$p1 ORDER BY at LIMIT 1",account,identity);
        using var r=command.ExecuteReader();
        if(!r.Read())throw new ArgumentException("没有对应身份记录。");
        var e=new LocalEvent(account,r.GetString(0),r.GetString(1),raw,r.GetString(2),DateTimeOffset.Parse(r.GetString(3)));r.Close();
        Run(db,"DELETE FROM identity_conflict WHERE account=$p0 AND identity=$p1",account,identity);
        Observe(db,e,identity);
        Run(db,"UPDATE device_roster SET phone=$p2 WHERE account=$p0 AND identity=$p1",account,identity,phone);
        if(known!=null && known!=phone)Audit(db,"更正身份绑定",account+" / "+identity+" / "+known+" → "+phone);
        Audit(db,"人工核实成员号码",account+" / "+identity);
    });
    internal void FeedState(string account,string state)=>Write(db=>{
        if(state=="接收中" && Scalar(db,"SELECT 1 FROM disabled_account WHERE name=$p0",account)!=null)throw new InvalidOperationException("账号已停用。");
        if(state is not ("已暂停" or "接收中"))throw new ArgumentException("未知任务状态。");
        if(Run(db,"UPDATE feed_state SET state=$p0,result='' WHERE account=$p1 AND (SELECT folder FROM account WHERE name=$p1)<>''",state,account)!=1)
            throw new ArgumentException("请先选择接收目录。");
        Audit(db,state,account);
    });
    internal bool FailFeed(string account,string reason,string? file=null,string? folder=null)=>
        RecordFeedFailure(account,reason,file,folder)!=null;
    public FeedAlert? RecordFeedFailure(string account,string reason,string? file,string? folder)
    {
        FeedAlert? alert=null;
        Write(db=>{
            var summary=string.IsNullOrEmpty(file)?reason:file+" · "+reason;
            if(Run(db,"""
                UPDATE feed_state SET state='失败',result=$p1 WHERE account=$p0 AND state='接收中'
                  AND ($p2 IS NULL OR EXISTS(SELECT 1 FROM account WHERE name=$p0 AND folder=$p2))
                """,account,summary,folder)==1){
                RecordFeedAudit(db,account,"本地接收失败",file,reason);
                alert=new("failure",account,Convert.ToString(Scalar(db,"SELECT last_insert_rowid()"),System.Globalization.CultureInfo.InvariantCulture)!,"",file??"");
            }
        });
        return alert;
    }
}

