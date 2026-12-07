using Microsoft.Data.Sqlite;
using System;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;

namespace WSNexus;

internal sealed partial class CrmStore
{
    internal sealed record LocalEvent(string Account,string Group,string Key,string Raw,string Kind,DateTimeOffset At);
    public bool ReceiveMember(LocalEvent e)
    {
        bool added=false;
        Write(db=>{added=ReceiveMember(db,e);if(added)RecordHandled(db,MemberInput(e),"本地登记","成员事件已入账");});
        return added;
    }
    private static bool ReceiveMember(SqliteConnection db,LocalEvent e,string replayGroup="",bool fromSnapshot=false)
    {
        ActiveGroup(db,e.Account,e.Group);
        if(e.Kind is not ("进群" or "退群") || string.IsNullOrWhiteSpace(e.Account) || string.IsNullOrWhiteSpace(e.Group) || string.IsNullOrWhiteSpace(e.Key))
            throw new ArgumentException("成员事件需要账号、群组、事件编号和明确的进退类型。");
        string phone=Normalize(e.Raw);
            if(Excluded(db,phone) || Scalar(db,"SELECT 1 FROM member_event WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",e.Account,e.Group,e.Key)!=null) return false;
            if(Scalar(db,"SELECT 1 FROM excluded_join_event WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",e.Account,e.Group,e.Key)!=null)return false;
            bool exempt=Scalar(db,"SELECT 1 FROM group_exclusion WHERE account=$p0 AND phone=$p1",e.Account,phone)!=null;
            if(exempt && Scalar(db,"SELECT 1 FROM customer WHERE phone=$p0",phone)==null)
            {
                Run(db,"INSERT INTO excluded_join_event VALUES($p0,$p1,$p2,$p3,$p4,$p5)",e.Account,e.Group,e.Key,phone,e.Kind,e.At.ToUniversalTime().ToString("O"));
                RecordHandled(db,MemberInput(e),"建档白名单","保留成员事件，跳过新建客户");
                return true;
            }
            bool created=e.Kind=="进群" && Run(db,"INSERT INTO customer(name,raw,phone) VALUES('',$p0,$p1) ON CONFLICT(phone) DO NOTHING",e.Raw,phone)>0;
            if(created)FirstGroupSource(db,phone,e.Account,e.Group,"成员事件 · "+e.Account+" / "+e.Group+" / "+e.Key);
            var id=Scalar(db,"SELECT id FROM customer WHERE phone=$p0",phone);
            if(id==null)
            {
                int queued=Run(db,"INSERT OR IGNORE INTO pending_departure VALUES($p0,$p1,$p2,$p3,$p4)",e.Account,e.Group,e.Key,phone,e.At.ToUniversalTime().ToString("O"));
                if(queued>0)Audit(db,"退群待关联",e.Account+" / "+e.Group+" / "+e.Key);
                return queued>0;
            }
            string at=e.At.ToUniversalTime().ToString("O");
            var previous=Scalar(db,"SELECT present FROM member WHERE account=$p0 AND group_id=$p1 AND customer_id=$p2",e.Account,e.Group,id);
            string? previousTime=Scalar(db,"SELECT at FROM member WHERE account=$p0 AND group_id=$p1 AND customer_id=$p2",e.Account,e.Group,id) as string;
            // A departure wins ties when two independent sources report the same timestamp.
            bool changed=(previousTime==null || string.CompareOrdinal(at,previousTime)>0 || (previousTime==at && e.Kind=="退群"))
                && !Equals(previous,e.Kind=="进群"?1L:0L);
            Run(db,"INSERT INTO member_event VALUES($p0,$p1,$p2,$p3,$p4,$p5)",e.Account,e.Group,e.Key,id,e.Kind,at);
            Run(db,"""
                INSERT INTO member VALUES($p0,$p1,$p2,$p3,$p4) ON CONFLICT(account,group_id,customer_id)
                DO UPDATE SET present=excluded.present,at=excluded.at WHERE excluded.at>member.at OR (excluded.at=member.at AND excluded.present<member.present)
                """,e.Account,e.Group,id,e.Kind=="进群",at);
            Run(db,"INSERT INTO member_effect VALUES($p0,$p1,$p2,$p3,$p4)",e.Account,e.Group,e.Key,created?"新建主档":"关联主档",changed?"关系已变更":"保留当前状态");
            RecordHistory(db,Convert.ToInt64(id),e.Kind, e.Account+" / "+e.Group+" / "+e.Key+" / "+(created?"新建主档":"关联主档")+" / "+(changed?"关系已变更":"保留当前状态"));
            if(changed)RunEventRules(db,e.Account,e.Group,e.Key,Convert.ToInt64(id),e.Kind);
            if(changed && !(exempt && e.Kind=="进群") && !Equals(Scalar(db,"SELECT notify FROM group_setting WHERE account=$p0 AND group_id=$p1",e.Account,e.Group),0L))
            {
                Run(db,"INSERT INTO member_notice(account,group_id,event_id) VALUES($p0,$p1,$p2)",e.Account,e.Group,e.Key);
                if(e.Kind=="进群" && !fromSnapshot)RecordCrossJoin(db,e,phone,Convert.ToInt64(id),at);
            }
            if (e.Kind == "进群")
                Run(db,"INSERT OR IGNORE INTO avatar_job(customer_id,account,source_event) VALUES($p0,$p1,$p2)",id,e.Account,e.Key);
            if(e.Kind=="进群")
            {
                using var pending=Command(db,"SELECT group_id,event_id,at FROM pending_departure WHERE account=$p0 AND phone=$p1 AND ($p2='' OR group_id=$p2) ORDER BY at,event_id",e.Account,phone,replayGroup);
                using var reader=pending.ExecuteReader();
                var departures=new System.Collections.Generic.List<LocalEvent>();
                while(reader.Read())departures.Add(new(e.Account,reader.GetString(0),reader.GetString(1),phone,"退群",DateTimeOffset.Parse(reader.GetString(2))));
                reader.Close();
                foreach(var item in departures){
                    ReceiveMember(db,item,replayGroup);
                    Run(db,"DELETE FROM pending_departure WHERE account=$p0 AND group_id=$p1 AND event_id=$p2",item.Account,item.Group,item.Key);
                }
            }
            Audit(db,e.Kind,e.Account+" / "+e.Group+" / "+phone);
            return true;
    }
    public void RecordReceipt(string account,string group,string message,int customer,string status)
    {
        try{Write(db=>{
            RecordReceipt(db,account,group,message,customer,status);
            RecordHandled(db,new(account,group,"回执/"+message+"/"+customer+"/"+status,"阅读回执",DateTimeOffset.UtcNow,Member:customer.ToString(),Message:message,Value:status),"本地登记","明确本地回执");
        });}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or SqliteException)
        {
            Write(db=>RejectReceipt(db,account,group,message,customer.ToString(),ex.Message));throw;
        }
    }
    private static void RecordReceipt(SqliteConnection db,string account,string group,string message,int customer,string status,string? observed=null)
    {
        ActiveGroup(db,account,group);
        if(!Equals(Scalar(db,"SELECT state FROM tracked WHERE account=$p0 AND group_id=$p1 AND message_id=$p2",account,group,message),"等待回执"))
            throw new ArgumentException("请先在对应账号与群组登记有效的逐人追踪消息。");
        if(string.IsNullOrWhiteSpace(message)||string.IsNullOrWhiteSpace(group)||string.IsNullOrWhiteSpace(account)
            || status is not ("已读" or "已送达" or "明确未读"))throw new ArgumentException("请提供指定消息和明确回执。");
            if(Scalar(db,"SELECT 1 FROM reporting_customer WHERE id=$p0",customer)==null)throw new ArgumentException("此号码已排除。");
            if(Scalar(db,"SELECT 1 FROM member WHERE account=$p0 AND group_id=$p1 AND customer_id=$p2",account,group,customer)==null)
                throw new ArgumentException("该客户没有此账号与群组的成员关系。");
            if(Scalar(db,"SELECT 1 FROM tracking_target WHERE account=$p0 AND group_id=$p1 AND message_id=$p2 AND customer_id=$p3 AND applicable=1",account,group,message,customer)==null)
                throw new ArgumentException("成员不在登记时的有效目标名单。");
            var previous=Scalar(db,"SELECT status FROM receipt WHERE account=$p0 AND group_id=$p1 AND message_id=$p2 AND customer_id=$p3",account,group,message,customer);
            Run(db,"""
                INSERT INTO receipt VALUES($p0,$p1,$p2,$p3,$p4,$p5) ON CONFLICT(account,group_id,message_id,customer_id)
                DO UPDATE SET status=excluded.status,at=excluded.at WHERE receipt.status<>'已读' AND (excluded.status='已读' OR excluded.at>receipt.at)
                """,account,group,message,customer,status,observed??Now);
            if(status=="已读" && !Equals(previous,"已读"))
            {
                RunEventRules(db,account,group,"阅读/"+message,customer,"确认阅读");
                RecordHistory(db,customer,"确认阅读",account+" / "+group+" / "+message);
            }
    }
    internal sealed record PrivateMessage(string Account,string Key,string Raw,string Body,string Direction,DateTimeOffset At,bool IsEdit=false);
    public int ReceiveMessages(PrivateMessage[] batch)
    {
        int count=0;
        Write(db=>count=ReceiveMessages(db,batch));
        return count;
    }
    private static int ReceiveMessages(SqliteConnection db,PrivateMessage[] batch)
    {
        int count=0;
        var changed=new System.Collections.Generic.HashSet<(string Account,string Phone,string At)>();
        foreach(var m in batch)
        {
            RequireRole(db,m.Account,"普通 WS");
            if(string.IsNullOrWhiteSpace(m.Account)||string.IsNullOrWhiteSpace(m.Key)||string.IsNullOrWhiteSpace(m.Body)||
                m.Direction is not ("收件" or "发件"))throw new ArgumentException("私聊记录缺少账号、消息编号、方向或正文。");
            var phone=Normalize(m.Raw);
            if(Excluded(db,phone))continue;
            string at=m.At.ToUniversalTime().ToString("O");
            if(m.IsEdit)
            {
                var id=Scalar(db,"SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2 AND direction=$p3",m.Account,phone,m.Key,m.Direction);
                if(id==null)throw new ArgumentException("编辑事件没有对应的原消息，请先补齐历史。");
                if(Scalar(db,"SELECT 1 FROM cleared_message WHERE message_id=$p0",id)!=null)continue;
                string previous=(string)Scalar(db,"SELECT at FROM message WHERE id=$p0",id)!;
                if(Run(db,"UPDATE message SET body=$p0,at=$p1 WHERE id=$p2 AND at<$p1",m.Body,at,id)==0)continue;
                Run(db,"DELETE FROM model_output WHERE message_id=$p0",id);
                Run(db,"UPDATE suggestion SET status='原文已更新' WHERE message_id=$p0 AND status='待审核'",id);
                if(m.Direction=="收件")Propose(db,Convert.ToInt64(id),m.Body);
                changed.Add((m.Account,phone,previous));changed.Add((m.Account,phone,at));
                count++;continue;
            }
            // A device echo may carry a different id than the one this client queued (an older bridge, or a
            // retry after an unconfirmed send). Adopt the echo into the pending bubble instead of stacking a copy.
            if(m.Direction=="发件"){
                var queued=Scalar(db,"""
                    SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND direction='发件'
                    AND status=$p2 AND body=$p3 AND source_id<>$p4 ORDER BY id DESC LIMIT 1
                    """,m.Account,phone,ChatStatus.Sending,m.Body,m.Key);
                if(queued!=null){
                    string provider=m.Key.StartsWith("WS-CHAT/",StringComparison.Ordinal)?m.Key[8..]:m.Key;
                    Run(db,"UPDATE message SET source_id=$p0,status=$p1,provider_key=$p2,at=$p3 WHERE id=$p4",
                        m.Key,ChatStatus.Sent,provider,at,queued);
                    changed.Add((m.Account,phone,at));count++;
                    continue;
                }
            }
            if(Run(db,"INSERT INTO message(account,source_id,phone,body,at,direction,status) VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6) ON CONFLICT(account,phone,source_id) DO NOTHING",
                m.Account,m.Key,phone,m.Body,at,m.Direction,m.Direction=="收件"?ChatStatus.Delivered:ChatStatus.Sent)==0){
                // Our own queued bubble came back from the device: that echo is the proof WhatsApp accepted it.
                if(m.Direction=="发件")
                    Run(db,"UPDATE message SET status=CASE WHEN status IN('','sending','failed') THEN $p0 ELSE status END WHERE account=$p1 AND phone=$p2 AND source_id=$p3",
                        ChatStatus.Sent,m.Account,phone,m.Key);
                continue;
            }
            changed.Add((m.Account,phone,at));count++;
            if(m.Direction=="收件") Propose(db,Convert.ToInt64(Scalar(db,"SELECT last_insert_rowid()")),m.Body);
        }
        foreach(var point in changed)ReconcileNeighbors(db,point.Account,point.Phone,point.At);
        if(count>0)Audit(db,"处理本地私聊",count+" 条");
        return count;
    }
    private static void Propose(SqliteConnection db,long message,string body)
    {
        void Statement(string field,string value)
        {
            SaveSuggestion(db,message,field,value);
            Run(db,"DELETE FROM suggestion_context WHERE suggestion_id IN (SELECT id FROM suggestion WHERE message_id=$p0 AND field=$p1 AND value=$p2 AND status='待审核')",message,field,value);
        }
        var statement=body.Trim();
        var own=statement.Length<=40?OwnInvestment.Match(statement):Match.Empty;
        if(own.Success && ParseYears(own.Groups["n"].Value) is >=0 and <=120)
            Statement("投资年限",ParseYears(own.Groups["n"].Value).ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach(Match m in Regex.Matches(body,@"(?:^|[\s;；，,。])(?<key>城市|职业|年龄|投资年限)\s*[:：]\s*(?<value>[^\r\n;；，,。]{1,60})"))
        {
            string field=m.Groups["key"].Value, value=m.Groups["value"].Value.Trim();
            if(value.Length==0)continue;
            if(field is "年龄" or "投资年限" && (!int.TryParse(value,out var n)||n<0||n>120))continue;
            Statement(field,value);
        }
    }
    public void Review(long id,bool accept,string? correction=null,string? account=null,string? phone=null) => Write(db=>{
        if((account==null)!=(phone==null))throw new ArgumentException("缺少完整的来源会话。");
        if(account!=null)RequireRole(db,account,"普通 WS");
        using var cmd=Command(db,"""
            SELECT s.field,s.value,c.id FROM suggestion s JOIN message m ON m.id=s.message_id
            LEFT JOIN customer c ON c.phone=m.phone WHERE s.id=$p0 AND s.status='待审核'
            AND ($p1 IS NULL OR (m.account=$p1 AND m.phone=$p2))
            """,id,account,phone);
        using var r=cmd.ExecuteReader();
        if(!r.Read())throw new InvalidOperationException("建议已处理。");
        string field=r.GetString(0),value=r.GetString(1);long? customer=r.IsDBNull(2)?null:r.GetInt64(2);r.Close();
        if(accept || account!=null)CheckMessageUse(db,Convert.ToInt64(Scalar(db,"SELECT message_id FROM suggestion WHERE id=$p0",id)));
        if(accept)
        {
            if(customer==null)throw new ArgumentException("此私聊尚未匹配主档，请先建立可靠号码的档案。");
            if(correction!=null)
            {
                var revised=correction.Trim();
                if(revised.Length is 0 or >60 || field is "年龄" or "投资年限" && (!int.TryParse(revised,out int number)||number<0||number>120))
                    throw new ArgumentException("请填写有效的字段值。");
                if(revised!=value)RecordHistory(db,customer.Value,"人工修订建议 · "+field,value+" → "+revised);
                value=revised;
            }
            string column=field switch {"城市"=>"city","职业"=>"profession","年龄"=>"age","投资年限"=>"years",_=>throw new InvalidDataException("未知字段")};
            if(Run(db,$"UPDATE customer SET {column}=$p0 WHERE id=$p1 AND ({column} IS NULL OR {column}='')",value,customer)!=1)
                throw new ArgumentException("此字段已有人工资料，建议只能填补空字段。");
            RecordHistory(db,customer.Value,"审核补档 · "+field,value+" / 建议编号 "+id);
        }
        Run(db,"UPDATE suggestion SET status=$p0 WHERE id=$p1",accept?"已采纳":"已拒绝",id);
        Audit(db,accept?"采纳补档建议":"拒绝补档建议",field);
    });
    public int ImportCustomers((string Raw,string Name)[] rows)
    {
        int count=0;
        Write(db=>{
            foreach(var row in rows) count+=Run(db,"INSERT INTO customer(raw,phone,name) VALUES($p0,$p1,$p2) ON CONFLICT(phone) DO NOTHING",
                row.Raw,Normalize(row.Raw),row.Name);
            Audit(db,"导入客户",$"{count} 份新档 / {rows.Length} 行");
        });
        return count;
    }
}

