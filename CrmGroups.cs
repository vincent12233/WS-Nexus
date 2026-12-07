using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private static void AllowedFields(JsonElement value,params string[] allowed)
    {
        if(value.ValueKind!=JsonValueKind.Object||value.EnumerateObject().Any(p=>!allowed.Contains(p.Name,StringComparer.Ordinal)))
            throw new InvalidDataException("专用账号仅接收约定的群、成员及回执元数据。");
    }
    private static bool ObserveDirectory(SqliteConnection db,string account,string group,string title,DateTimeOffset time)
    {
        if(string.IsNullOrWhiteSpace(group)||string.IsNullOrWhiteSpace(title))throw new InvalidDataException("群目录缺少稳定标识或名称。");
        var utc=time.ToUniversalTime().ToString("O");
        if(Run(db,"""
            INSERT INTO group_observation VALUES($p0,$p1,$p2) ON CONFLICT(account,group_id) DO UPDATE SET at=excluded.at
            WHERE excluded.at>group_observation.at
            """,account,group,utc)==0)return false;
        Run(db,"INSERT OR REPLACE INTO group_title VALUES($p0,$p1,$p2)",account,group,title);
        return true;
    }
    internal event Action<string>? GroupDirectoryChanged;
    internal sealed record DirectoryGroup(string Id,string Title);
    internal int ReceiveGroupDirectory(string account,DateTimeOffset at,DirectoryGroup[] groups)
    {
        int changed=0;
        bool applied=false;
        Write(db=>{
            if(IsGroupInbox(account)){
                RequireRole(db,account,"专用 WS");
                if(!BoundGroupInbox(db,account))throw new InvalidDataException("群聊账号尚未绑定。");
                // Include empty snapshots in the ordering. For older databases use their last known observation.
                string key="ws.inbox.directory.at/"+account;
                string timestamp=at.ToUniversalTime().ToString("O");
                var previous=Scalar(db,"SELECT COALESCE((SELECT value FROM preference WHERE name=$p0),(SELECT MAX(at) FROM group_observation WHERE account=$p1))",key,account) as string;
                if(previous!=null && string.CompareOrdinal(timestamp,previous)<=0)return;
                Run(db,"INSERT OR REPLACE INTO preference VALUES($p0,$p1)",key,timestamp);
            }
            changed=MergeGroupDirectory(db,account,at,groups,"本地会话目录");
            applied=true;
            if(!BoundGroupInbox(db,account))return;
            Run(db,"DELETE FROM inbox_joined WHERE account=$p0",account);
            foreach(var group in groups)Run(db,"INSERT INTO inbox_joined VALUES($p0,$p1)",account,group.Id);
            Run(db,"UPDATE preference SET value='' WHERE name IN(SELECT $p1||t.group_id FROM group_title t WHERE t.account=$p0 AND NOT EXISTS(SELECT 1 FROM inbox_joined j WHERE j.account=t.account AND j.group_id=t.group_id))",account,WatchPrefix(account));
        });
        if(applied && (changed>0 || IsGroupInbox(account)))GroupDirectoryChanged?.Invoke(account);
        return changed;
    }
    internal void ReceiveTargetDirectory(string account,string title,string jid,string source)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(jid,@"\A[0-9]{5,20}(?:-[0-9]{5,20})?@g\.us\z"))
            throw new InvalidDataException("无效的群 JID。");
        int changed=0;
        Write(db=>{
            if(Scalar(db,"SELECT 1 FROM group_title WHERE account=$p0 AND title=$p1 AND group_id<>$p2 LIMIT 1",account,title,jid)!=null)
                throw new InvalidDataException("同名群已绑定其他编号。");
            changed=MergeGroupDirectory(db,account,DateTimeOffset.UtcNow,[new(jid,title)],source);
            if(source=="Baileys 群目录")
                Run(db,"INSERT OR IGNORE INTO monitor_joined(account,group_id) VALUES($p0,$p1)",account,jid);
        });
        if(changed>0)GroupDirectoryChanged?.Invoke(account);
    }
    private static int MergeGroupDirectory(SqliteConnection db,string account,DateTimeOffset at,DirectoryGroup[] groups,string source)
    {
        RequireRole(db,account,"专用 WS");
        if(groups.Length>5000)throw new InvalidDataException("请分批接收群目录，每页最多 5000 个群。");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        int changed=0;
        foreach(var group in groups){
            if(string.IsNullOrWhiteSpace(group.Id) || group.Id.Length>256 || string.IsNullOrWhiteSpace(group.Title) || group.Title.Length>256 || !seen.Add(group.Id))
                throw new InvalidDataException("群目录需要唯一的稳定编号和群名。");
            var title=group.Title.Trim();
            var previous=Scalar(db,"SELECT title FROM group_title WHERE account=$p0 AND group_id=$p1",account,group.Id) as string;
            if(!ObserveDirectory(db,account,group.Id,title,at) || title==previous)continue;
            RecordHandled(db,new(account,group.Id,"目录/"+at.ToUniversalTime().ToString("O"),"群组登记",at,Value:title),source,"已识别群目录");
            changed++;
        }
        if(changed>0)Audit(db,"自动识别群目录",account+" / "+changed);
        return changed;
    }
    private static bool ApplySnapshot(SqliteConnection db,string account,JsonElement row,DateTimeOffset time)
    {
        AllowedFields(row,"type","group","id","at","complete","count","members");
        string group=row.GetProperty("group").GetString()??"",key=row.GetProperty("id").GetString()??"";
        if(group.Length==0||key.Length==0)throw new InvalidDataException("快照缺少群组标识或来源编号。");
        bool complete=row.GetProperty("complete").GetBoolean();
        var people=new Dictionary<string,string>();
        foreach(var member in row.GetProperty("members").EnumerateArray())
        {
            AllowedFields(member,"phone");
            var raw=member.GetProperty("phone").GetString()??"";
            if(!people.TryAdd(Normalize(raw),raw))throw new InvalidDataException("快照中有重复号码。");
        }
        if(complete&&(!row.TryGetProperty("count",out var total)||total.GetInt32()!=people.Count))
            throw new InvalidDataException("完整快照需要与去重人数一致的来源总数。");
        string at=time.ToUniversalTime().ToString("O");
        if(Run(db,"INSERT OR IGNORE INTO snapshot_event VALUES($p0,$p1,$p2,$p3,$p4)",account,group,key,at,complete)==0)return false;
        var latestComplete=Scalar(db,"SELECT MAX(at) FROM snapshot_event WHERE account=$p0 AND group_id=$p1 AND complete=1 AND source_id<>$p2",account,group,key) as string;
        if(latestComplete!=null&&string.CompareOrdinal(at,latestComplete)<=0)return true;
        var known=new Dictionary<string,(bool Present,string At)>();
        using(var cmd=Command(db,"SELECT c.phone,m.present,m.at FROM member m JOIN customer c ON c.id=m.customer_id WHERE m.account=$p0 AND m.group_id=$p1",account,group))
        using(var r=cmd.ExecuteReader())while(r.Read())known[r.GetString(0)]=(r.GetBoolean(1),r.GetString(2));
        void Apply(string phone,string raw,bool present)
        {
            if(Excluded(db,phone))return;
            if(known.TryGetValue(phone,out var prior))
            {
                if(string.CompareOrdinal(prior.At,at)>=0)return;
                if(present==prior.Present)
                {
                    Run(db,"UPDATE member SET at=$p0 WHERE account=$p1 AND group_id=$p2 AND customer_id=(SELECT id FROM customer WHERE phone=$p3)",at,account,group,phone);
                    return;
                }
            }
            ReceiveMember(db,new(account,group,"快照/"+key+"/"+phone,raw,present?"进群":"退群",time),fromSnapshot:true);
        }
        foreach(var p in people)Apply(p.Key,p.Value,true);
        if(complete)foreach(var p in known.Where(p=>p.Value.Present&&!people.ContainsKey(p.Key)))Apply(p.Key,p.Key,false);
        Audit(db,complete?"完整成员快照":"部分成员快照",account+" / "+group+" / "+key+" / "+people.Count);
        return true;
    }
    internal string[] TakeDepartureAlerts()=>TakeMemberAlerts(true).Select(item=>item.Summary).ToArray();
    public (string Summary,FeedAlert Alert)[] TakeMemberAlerts(bool departuresOnly=false)
    {
        var result=new List<(string,FeedAlert)>();
        Write(db=>{
            var pending=new List<(string Account,string Group,string Key,string Name,string Member,string At,string Kind,string OtherGroups)>();
            using(var cmd=Command(db,"""
                SELECT n.account,n.group_id,n.event_id,COALESCE(g.title,n.group_id),COALESCE(NULLIF(c.name,''),c.phone),e.at,e.kind,COALESCE(x.other_groups,'')
                FROM member_notice n JOIN member_event e USING(account,group_id,event_id) JOIN current_customer c ON c.id=e.customer_id
                LEFT JOIN group_title g ON g.account=n.account AND g.group_id=n.group_id
                LEFT JOIN cross_join_notice x USING(account,group_id,event_id)
                LEFT JOIN notice_delivery d ON d.account=n.account AND d.group_id=n.group_id AND d.event_id=n.event_id
                WHERE n.handled=0 AND ($p0=0 OR e.kind='退群') AND d.event_id IS NULL AND n.account NOT IN (SELECT name FROM disabled_account)
                ORDER BY e.at,n.rowid LIMIT 200
                """,departuresOnly))
            using(var reader=cmd.ExecuteReader())while(reader.Read())pending.Add((reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5),reader.GetString(6),reader.GetString(7)));
            foreach(var item in pending)Run(db,"INSERT INTO notice_delivery VALUES($p0,$p1,$p2,$p3)",item.Account,item.Group,item.Key,Now);
            foreach(var item in pending.Where(x=>x.OtherGroups.Length>0)){
                string detail="已在「"+item.OtherGroups+"」，又加入「"+item.Name+"」";
                result.Add(($"跨群重复进群 · {item.Account} · {item.Member} · {detail}",new("cross-join",item.Account,item.Key,item.Group,detail)));
            }
            foreach(var group in pending.Where(x=>x.OtherGroups.Length==0).GroupBy(x=>(x.Account,x.Group,x.Name,x.Kind))){
                var last=group.Last();result.Add(($"{last.Account} / {last.Name} · {last.Member} {last.Kind} · {last.At}（本批 {group.Count()} 条）",new("groups",last.Account,last.Key,last.Group,last.Name)));
            }
        });
        return result.ToArray();
    }
    internal void ConfirmNotices(string[][] keys)=>Write(db=>{
        foreach(var key in keys)Run(db,"UPDATE member_notice SET handled=1 WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",key[0],key[1],key[2]);
    });
    internal string[][] ReadRoster(string account,string group,string search,int status,int offset,int limit,bool descending,System.Threading.CancellationToken token=default,int customerId=0,string identity="",int vip=0)
    {
        string direction=descending?"DESC":"ASC";
        return Query(token,$"""
            SELECT m.customer_id,m.name,m.label,COALESCE(g.state,CASE m.present WHEN 1 THEN '在群' ELSE '已退群' END),m.at,m.identity,m.disposition,COALESCE(c.vip,0)
            FROM group_roster m LEFT JOIN customer_group_state g ON g.customer_id=m.customer_id AND g.account=m.account AND g.group_id=m.group_id
            LEFT JOIN current_customer c ON c.id=m.customer_id
            WHERE m.account=$p0 AND m.group_id=$p1 AND ($p2='' OR instr(m.name,$p2)>0 OR instr(m.label,$p2)>0)
              AND ($p7='' OR m.identity=$p7) AND ($p6=0 OR m.customer_id=$p6) AND ($p3<1 OR ($p3=1 AND m.present=1) OR ($p3=2 AND m.present=0))
              AND ($p8=0 OR ($p8=1 AND COALESCE(c.vip,0)>0) OR ($p8=2 AND COALESCE(c.vip,0)=0))
            ORDER BY m.present DESC,m.name {direction},m.customer_id,m.label,m.identity LIMIT $p4 OFFSET $p5
            """,account,group,search,status,Math.Clamp(limit,1,201),Math.Max(offset,0),customerId,identity,vip);
    }
    private const string GroupKeys="""
        SELECT account,group_id FROM group_title UNION SELECT account,group_id FROM member
        UNION SELECT account,group_id FROM tracked UNION SELECT account,group_id FROM pending_departure
        UNION SELECT account,group_id FROM identity_event UNION SELECT account,group_id FROM snapshot_event
        """;
    internal string[][] GroupCoverage()=>Query($"""
        WITH groups AS ({GroupKeys}), counts AS (
            SELECT account,group_id,SUM(present) active,COUNT(*) total FROM group_roster GROUP BY account,group_id)
        SELECT g.account,g.group_id,COALESCE(active,0),COALESCE(total-active,0)
        FROM groups g LEFT JOIN counts USING(account,group_id) ORDER BY g.account,g.group_id
        """);
    internal string[][] Groups(string account,System.Threading.CancellationToken token=default,bool currentMonitor=false)=>Query(token,$"""
        WITH keys AS (SELECT group_id FROM ({(currentMonitor?"SELECT account,group_id FROM monitor_joined":GroupKeys)}) WHERE account=$p0)
        SELECT k.group_id,COALESCE(SUM(m.present),0),COUNT(m.customer_id),COALESCE(t.title,k.group_id),
          MAX(COALESCE(MAX(m.at),''),COALESCE(o.at,''),COALESCE((SELECT MAX(s.at) FROM snapshot_event s WHERE s.account=$p0 AND s.group_id=k.group_id),'')),
          (SELECT COUNT(*) FROM member_notice n WHERE n.account=$p0 AND n.group_id=k.group_id AND n.handled=0),
          (SELECT COUNT(*) FROM identity_event i LEFT JOIN identity_map im ON im.account=i.account AND im.identity=i.identity
             WHERE i.account=$p0 AND i.group_id=k.group_id AND (im.phone IS NULL OR EXISTS(SELECT 1 FROM identity_conflict x WHERE x.account=i.account AND x.identity=i.identity))
             AND NOT EXISTS(SELECT 1 FROM member_event e WHERE e.account=i.account AND e.group_id=i.group_id AND e.event_id=i.source_id)),
          (SELECT COUNT(*) FROM group_inbox g WHERE g.account=$p0 AND g.group_id=k.group_id AND g.state='异常')
        FROM keys k LEFT JOIN group_title t ON t.account=$p0 AND t.group_id=k.group_id
        LEFT JOIN group_observation o ON o.account=$p0 AND o.group_id=k.group_id
        LEFT JOIN group_roster m ON m.account=$p0 AND m.group_id=k.group_id
        GROUP BY k.group_id ORDER BY k.group_id
        """,account);
}
