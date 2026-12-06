using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace WSNexus;

internal sealed partial class CrmStore
{
    private const string OperationsSchema="""
        CREATE TABLE avatar(customer_id INTEGER PRIMARY KEY REFERENCES customer,image BLOB NOT NULL,source TEXT NOT NULL,width INTEGER NOT NULL,height INTEGER NOT NULL,at TEXT NOT NULL);
        CREATE TABLE model_output(message_id INTEGER NOT NULL REFERENCES message,action TEXT NOT NULL,language TEXT NOT NULL,model TEXT NOT NULL,answer TEXT NOT NULL,
            PRIMARY KEY(message_id,action,language,model));
        CREATE TABLE account(name TEXT NOT NULL PRIMARY KEY,kind TEXT NOT NULL,folder TEXT NOT NULL DEFAULT '');
        INSERT INTO account(name,kind) VALUES('普通 A','普通 WS'),('普通 B','普通 WS'),('专用 A','专用 WS'),('专用 B','专用 WS');
        CREATE TABLE ingest_file(account TEXT NOT NULL REFERENCES account(name),digest TEXT NOT NULL,at TEXT NOT NULL,received INTEGER NOT NULL,added INTEGER NOT NULL,earliest TEXT,latest TEXT,PRIMARY KEY(account,digest));
        CREATE TABLE feed_state(account TEXT PRIMARY KEY REFERENCES account(name),state TEXT NOT NULL,result TEXT NOT NULL DEFAULT '');
        CREATE TABLE excluded(phone TEXT PRIMARY KEY,at TEXT NOT NULL);
        CREATE TABLE history(id INTEGER PRIMARY KEY,customer_id INTEGER NOT NULL REFERENCES customer,at TEXT NOT NULL,action TEXT NOT NULL,detail TEXT NOT NULL);
        CREATE TABLE draft(account TEXT NOT NULL,phone TEXT NOT NULL,body TEXT NOT NULL,PRIMARY KEY(account,phone));
        CREATE TABLE member_notice(account TEXT NOT NULL,group_id TEXT NOT NULL,event_id TEXT NOT NULL,handled INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY(account,group_id,event_id),FOREIGN KEY(account,group_id,event_id) REFERENCES member_event);
        CREATE TABLE group_setting(account TEXT NOT NULL,group_id TEXT NOT NULL,notify INTEGER NOT NULL DEFAULT 1,PRIMARY KEY(account,group_id));
        CREATE TABLE identity_event(account TEXT NOT NULL,group_id TEXT NOT NULL,source_id TEXT NOT NULL,identity TEXT NOT NULL,kind TEXT NOT NULL,at TEXT NOT NULL,
            PRIMARY KEY(account,group_id,source_id));
        CREATE TABLE identity_map(account TEXT NOT NULL,identity TEXT NOT NULL,phone TEXT NOT NULL,PRIMARY KEY(account,identity));
        CREATE TABLE identity_conflict(account TEXT NOT NULL,identity TEXT NOT NULL,reported TEXT NOT NULL,PRIMARY KEY(account,identity,reported));
        CREATE TABLE group_title(account TEXT NOT NULL,group_id TEXT NOT NULL,title TEXT NOT NULL,PRIMARY KEY(account,group_id));
        CREATE TABLE tracked(account TEXT NOT NULL,group_id TEXT NOT NULL,message_id TEXT NOT NULL,state TEXT NOT NULL,total INTEGER CHECK(total>=0),at TEXT NOT NULL,PRIMARY KEY(account,group_id,message_id));
        """;
    internal void AddAccount(string name,string kind)
    {
        if(string.IsNullOrWhiteSpace(name)||kind is not ("普通 WS" or "专用 WS"))throw new ArgumentException("请选择账号类型并填写名称。");
        Write(db=>{
            if(Run(db,"INSERT INTO account(name,kind) VALUES($p0,$p1) ON CONFLICT DO NOTHING",name.Trim(),kind)==0)throw new ArgumentException("该账号名称已有记录。");
            Audit(db,"新增本地账号",name.Trim());
        });
    }
    internal void SaveAvatar(int id,byte[] original,string source,uint width,uint height,byte[]? thumbnail=null) => Write(db=>{
        if(original.Length==0)throw new ArgumentException("图片为空。");
        Run(db,"INSERT OR REPLACE INTO avatar VALUES($p0,$p1,$p2,$p3,$p4,$p5)",id,original,source,(long)width,(long)height,Now);
        if (thumbnail != null) Run(db,"INSERT OR REPLACE INTO avatar_thumbnail VALUES($p0,$p1,$p2)",id,thumbnail,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)));
        Audit(db,"导入获准头像",id.ToString());
    });
    internal byte[]? Avatar(int id)
    {
        using var db=Open();
        return Scalar(db,"SELECT image FROM avatar JOIN reporting_customer c ON c.id=customer_id WHERE c.id=$p0",id) as byte[];
    }
    internal HashSet<int> PageAvatarIds(int[] ids)
    {
        if(ids.Length==0)return new();
        var parameters=string.Join(",",Enumerable.Range(0,ids.Length).Select(i=>"$p"+i));
        return Query($"SELECT customer_id FROM avatar JOIN reporting_customer c ON c.id=customer_id WHERE customer_id IN ({parameters})",
            ids.Cast<object?>().ToArray()).Select(x=>int.Parse(x[0])).ToHashSet();
    }
    internal void SaveOutput(long id,string action,string language,string model,string answer,string? source=null,string? context=null)=>Write(db=>{
        CheckMessageUse(db,id);
        if(context!=null)
        {
            using var cmd=Command(db,"SELECT account,phone FROM message WHERE id=$p0",id);using var r=cmd.ExecuteReader();
            r.Read();string account=r.GetString(0),phone=r.GetString(1);r.Close();
            if(ConversationContext(db,account,phone)!=context)throw new InvalidOperationException("会话范围已变化，请重新生成摘要。");
        }
        if(source!=null&&!Equals(Scalar(db,"SELECT body FROM message WHERE id=$p0",id),source))throw new InvalidOperationException("原文已变更，请重新处理。");
        Run(db,"INSERT OR REPLACE INTO model_output VALUES($p0,$p1,$p2,$p3,$p4)",id,action,language,model,answer);
    });
    internal string[][] History(int id)=>Query("""
        SELECT * FROM (
          SELECT day AS at,'业务登记' AS kind,detail||'  '||status||'  '||ref AS info FROM entry WHERE customer_id=$p0
          UNION ALL SELECT at,kind,account||' / '||group_id FROM member_event WHERE customer_id=$p0
          UNION ALL SELECT due,'跟进任务',title||'  '||CASE done WHEN 1 THEN '已完成' ELSE '待跟进' END FROM task WHERE customer_id=$p0
          UNION ALL SELECT at,action,detail FROM history WHERE customer_id=$p0
          UNION ALL SELECT m.at,'普通私聊',m.account||' / '||m.direction FROM message m JOIN customer c ON c.phone=m.phone WHERE c.id=$p0
          UNION ALL SELECT at,'指定消息回执',group_id||' / '||message_id||'  '||status FROM receipt WHERE customer_id=$p0
        ) ORDER BY at DESC
        """,id);
    internal void SetExcluded(string raw,bool exclude)=>Write(db=>{
        string number=Normalize(raw);
        if(exclude)Run(db,"INSERT OR IGNORE INTO excluded VALUES($p0,$p1)",number,Now);
        else Run(db,"DELETE FROM excluded WHERE phone=$p0",number);
        Audit(db,exclude?"排除后续自动处理":"解除号码排除",number);
    });
    private static bool Excluded(SqliteConnection db,string phone)=>Scalar(db,"SELECT 1 FROM excluded WHERE phone=$p0 UNION ALL SELECT 1 FROM archived a JOIN customer c ON c.id=a.customer_id WHERE c.phone=$p0",phone)!=null;
}

