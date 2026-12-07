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
    // 进退群事件流：成员事件、白名单跳过、待匹配退群、待核对身份、处理异常合成一份列表。
    // 搜索、筛选和分页都在这一份 SQL 上完成，界面一次只取一页。
    private const string GroupEventStream="""
        SELECT e.customer_id AS customer_id,c.name AS name,c.phone AS phone,e.kind AS kind,e.at AS at,e.event_id AS event_id,coalesce(f.profile,'历史关联')||' · '||coalesce(f.relation,'历史关系')||COALESCE(' · 跨群重复进群 · 已在群：'||x.other_groups,'')||' · '||CASE n.handled WHEN 1 THEN '通知已确认' WHEN 0 THEN '通知待确认' ELSE '无通知' END AS detail,'' AS retry_id,CASE n.handled WHEN 1 THEN '已确认提醒' WHEN 0 THEN '待确认提醒' ELSE '' END AS queue,'' AS identity_key,CASE WHEN e.kind='进群' AND EXISTS(SELECT 1 FROM member_event p WHERE p.account=e.account AND p.group_id=e.group_id AND p.customer_id=e.customer_id AND p.kind='退群' AND (p.at<e.at OR (p.at=e.at AND p.event_id<e.event_id))) THEN 1 ELSE 0 END AS reentry FROM member_event e JOIN reporting_customer c ON c.id=e.customer_id LEFT JOIN member_effect f USING(account,group_id,event_id) LEFT JOIN member_notice n USING(account,group_id,event_id) LEFT JOIN cross_join_notice x USING(account,group_id,event_id)
              WHERE e.account=$p0 AND e.group_id=$p1 AND ($p2=0 OR e.customer_id=$p2)
            UNION ALL SELECT 0,'白名单',x.phone,x.kind,x.at,x.event_id,'已保留事件 · 跳过建档','','',COALESCE((SELECT i.identity FROM identity_event i WHERE i.account=x.account AND i.group_id=x.group_id AND i.source_id=x.event_id),''),0 FROM excluded_join_event x
                WHERE x.account=$p0 AND x.group_id=$p1 AND $p2=0 AND NOT EXISTS(SELECT 1 FROM excluded z WHERE z.phone=x.phone)
                AND NOT EXISTS(SELECT 1 FROM archived a JOIN customer c ON c.id=a.customer_id WHERE c.phone=x.phone)
            UNION ALL SELECT 0,'待核对',p.phone,'退群',p.at,p.event_id,'待匹配进群记录','','待匹配退群','',0 FROM pending_departure p WHERE p.account=$p0 AND p.group_id=$p1 AND $p2=0
            UNION ALL SELECT 0,i.identity,COALESCE(m.phone,''),i.kind,i.at,i.source_id,
                CASE WHEN m.phone IS NULL THEN '尚无可靠号码' ELSE '当前绑定 '||m.phone||' · 来源报告 '||
                    (SELECT group_concat(reported) FROM identity_conflict x WHERE x.account=i.account AND x.identity=i.identity) END,
                '','待核对身份',i.identity,0 FROM identity_event i LEFT JOIN identity_map m USING(account,identity)
                WHERE i.account=$p0 AND i.group_id=$p1 AND $p2=0 AND (m.phone IS NULL OR EXISTS(
                    SELECT 1 FROM identity_conflict x WHERE x.account=i.account AND x.identity=i.identity))
                AND NOT EXISTS(SELECT 1 FROM member_event e WHERE e.account=i.account AND e.group_id=i.group_id AND e.event_id=i.source_id)
            UNION ALL SELECT 0,'待处理',member_key,type,occurred,source_id,result||' · 已尝试 '||attempts||'/3'||CASE WHEN attempts>=3 THEN ' · 已达重试上限' ELSE '' END,CASE WHEN attempts<3 THEN CAST(seq AS TEXT) ELSE '' END,'处理异常','',0 FROM group_inbox WHERE account=$p0 AND group_id=$p1 AND state='异常' AND $p2=0
        """;
    internal string[][] ReadGroupEvents(string account,string group,string search,string condition,string identity,string from,string to,int offset,int limit,int customerId=0,System.Threading.CancellationToken token=default)=>Query(token,$"""
        SELECT customer_id,name,phone,kind,at,event_id,detail,retry_id,queue,identity_key,reentry
        FROM ({GroupEventStream})
        WHERE ($p2=0 OR customer_id=$p2)
          AND ($p3='' OR instr(name,$p3)>0 OR instr(phone,$p3)>0 OR instr(detail,$p3)>0 OR instr(identity_key,$p3)>0
               OR instr(event_id,$p3)>0 OR instr(at,$p3)>0 OR instr(CASE WHEN reentry=1 THEN '重新进群' ELSE kind END,$p3)>0)
          AND ($p4='' OR identity_key=$p4) AND ($p5='' OR kind=$p5 OR queue=$p5)
          AND ($p6='' OR at>=$p6) AND ($p7='' OR at<$p7)
        ORDER BY at DESC,event_id LIMIT $p8 OFFSET $p9
        """,account,group,customerId,search,identity,condition,from,to,Math.Clamp(limit,1,201),Math.Max(offset,0));
    // 提醒可能指向任意一页：按默认视图（不限定客户、不筛筛选）算出该事件前面有多少条。
    // $p2 已被事件流用作客户过滤，这里固定传 0；目标事件用 $p3（事件号）和 $p4（客户）定位。
    internal int GroupEventPage(string account,string group,string eventId,int customerId,int pageSize)
    {
        if(pageSize<1)return -1;
        var target=Query($"""
            SELECT at,event_id FROM ({GroupEventStream}) WHERE event_id=$p3 AND customer_id=$p4 LIMIT 1
            """,account,group,0,eventId,customerId);
        if(target.Length==0)return -1;
        var before=Query($"""
            SELECT COUNT(*) FROM ({GroupEventStream}) WHERE at>$p3 OR (at=$p3 AND event_id<$p4)
            """,account,group,0,target[0][0],target[0][1]);
        return before.Length>0 && int.TryParse(before[0][0],System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out var count)?count/pageSize:-1;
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
